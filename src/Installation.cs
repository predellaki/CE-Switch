using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Xml;
using Microsoft.Win32;

namespace SearchToChrome
{
    internal class InstallStatus
    {
        public bool Applied;
        public bool Configured;
        public bool NeedsRepair;
        public bool CanApply;
        public bool CanRestore;
        public string Message;
    }

    internal static class Installation
    {
        public static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "TaskbarWebSearch");
        public static readonly string ExePath = Path.Combine(Root, "SearchToChrome.exe");
        public static readonly string StubPath = Path.Combine(Root, "ie_to_edge_stub.exe");
        private static readonly string StatePath = Path.Combine(Root, "state.xml");
        private static readonly string BackupPath = Path.Combine(Root, "backup.xml");
        private const string IfeoPath = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\ie_to_edge_stub.exe";
        private const string FilterName = "TaskbarWebSearch";
        private const string SupportedPredecessorHash = "14058C7AD58FE013B1DC1DEA892B48EC5322566E9DE0B420298F1B922092335B";

        internal sealed class ValueSnapshot
        {
            public string Hive, Path, Name;
            public bool Existed;
            public RegistryValueKind Kind;
            public string Data;
            public RegistryValueKind DesiredKind;
            public string DesiredData;
        }
        private sealed class CreatedKey { public string Hive, Path; }
        private sealed class State
        {
            public string Id, Sid, Chrome, BinaryHash, StubHash, Phase, Error;
            public List<ValueSnapshot> Values = new List<ValueSnapshot>();
            public List<CreatedKey> Keys = new List<CreatedKey>();
            public List<string> ExistingFilters = new List<string>();
        }

        public static InstallStatus GetStatus(string sid)
        {
            try
            {
                ValidateSid(sid);
                if (!Directory.Exists(Root))
                {
                    CheckNewInstall(sid);
                    return Status(false, true, false, "현재: 원래 연결 · Chrome로 연결할 수 있습니다.");
                }
                State s = LoadState();
                ValidateState(s, sid);
                if (s.Phase == "Active")
                {
                    CheckNoRootDebugger();
                    VerifyAssets(s);
                    return InspectActiveValues(s.Values, OpenHive);
                }
                if (s.Phase == "Restored")
                {
                    VerifyValues(s, false);
                    VerifyAssets(s, true);
                    CheckOwnedFilterAbsent();
                    return Status(false, true, false, "현재: 원래 연결로 복구됨");
                }
                return Status(false, false, true, "설정이 완전히 끝나지 않았습니다. 원래대로 복구해 주세요." + ShortError(s.Error));
            }
            catch (Exception ex)
            {
                bool recoverable = false;
                try { State s = LoadState(); ValidateState(s, sid); recoverable = s.Phase != "Restored"; } catch { }
                return Status(false, false, recoverable, "상태 확인 필요: " + ex.Message);
            }
        }

        public static string GetConfiguredChrome(string sid)
        {
            try
            {
                ValidateSid(sid);
                State s = LoadState(); ValidateState(s, sid);
                if (s.Phase != "Active") return null;
                CheckNoRootDebugger(); VerifyAssets(s);
                return ConfiguredChrome(s.Chrome, InspectActiveValues(s.Values, OpenHive));
            }
            catch { return null; }
        }

        internal static string ConfiguredChrome(string chrome, InstallStatus status)
        { return status != null && status.Configured ? chrome : null; }

        public static void UpgradeIfNeeded(string sid)
        {
            ValidateSid(sid); RequireAdministrator();
            using (OperationLock operation = new OperationLock())
            {
                if (!Directory.Exists(Root)) return;
                UpgradeFiles(Root, Assembly.GetExecutingAssembly().Location, HashBytes(ReadStub()), sid,
                    SupportedPredecessorHash, delegate
                    {
                        State state = ReadXml(StatePath); ValidateState(state, sid);
                        if (state.Phase == "Active") { CheckNoRootDebugger(); InspectActiveValues(state.Values, OpenHive); }
                        else if (state.Phase == "Restored") { VerifyValues(state, false); CheckOwnedFilterAbsent(); }
                        else throw new InvalidOperationException("이전 설정이 끝나지 않았습니다. 먼저 원래대로 복구해 주세요.");
                    }, null);
            }
        }

        // The production wrapper supplies the fixed release fingerprint and registry guard.
        // Tests use the same file transaction with isolated files and simulated failures.
        internal static string UpgradeFiles(string directory, string source, string embeddedStubHash, string sid,
            string predecessorHash, Action verifyRegistry, Action<int> beforeReplace)
        {
            directory = Path.GetFullPath(directory); source = Path.GetFullPath(source);
            CheckKnownFiles(directory);
            State state = ReadXml(Path.Combine(directory, "state.xml")); ValidateState(state, sid);
            VerifyBackup(state, Path.Combine(directory, "backup.xml"));
            if (state.Phase != "Active" && state.Phase != "Restored")
                throw new InvalidOperationException("이전 설정이 끝나지 않았습니다. 먼저 원래대로 복구해 주세요.");
            if (embeddedStubHash != state.StubHash)
                throw new InvalidOperationException("새 버전의 연결 구성요소가 기존 설치와 다릅니다. 자동 업그레이드를 중단했습니다.");
            string sourceHash = HashFile(source);
            VerifyOwnedAsset(source, sourceHash, false);
            // Same-version Apply already recreates missing assets after a completed Restore.
            // A predecessor migration still requires all four originals for its durable backup.
            bool allowMissing = sourceHash == state.BinaryHash && state.Phase == "Restored";
            VerifyOwnedAsset(Path.Combine(directory, "SearchToChrome.exe"), state.BinaryHash, allowMissing);
            VerifyOwnedAsset(Path.Combine(directory, "ie_to_edge_stub.exe"), state.StubHash, allowMissing);
            verifyRegistry();
            if (sourceHash == state.BinaryHash) return null;
            if (state.BinaryHash != predecessorHash)
                throw new InvalidOperationException("자동 업그레이드가 지원되는 기존 CE Switch 버전이 아닙니다. 기존 파일을 보존했습니다.");

            string[] names = { "SearchToChrome.exe", "state.xml", "backup.xml", "ie_to_edge_stub.exe" };
            Dictionary<string, string> originalHashes = new Dictionary<string, string>();
            foreach (string name in names) originalHashes.Add(name, HashFile(Path.Combine(directory, name)));
            for (int i = 0; i < 3; i++) CheckReplaceable(Path.Combine(directory, names[i]));

            string migration = Path.Combine(Path.GetDirectoryName(directory), Path.GetFileName(directory) + "-migration-" + Guid.NewGuid().ToString("N"));
            if (Directory.Exists(migration) || File.Exists(migration)) throw new IOException("업그레이드 백업 폴더가 이미 존재합니다.");
            Directory.CreateDirectory(migration);
            string original = Path.Combine(migration, "original"), staged = Path.Combine(migration, "staged"), pending = Path.Combine(migration, "pending");
            Directory.CreateDirectory(original); Directory.CreateDirectory(staged); Directory.CreateDirectory(pending);
            foreach (string name in names)
            {
                CopyDurable(Path.Combine(directory, name), Path.Combine(original, name));
                VerifyOwnedAsset(Path.Combine(original, name), originalHashes[name], false);
            }
            CopyDurable(source, Path.Combine(staged, names[0]));
            VerifyOwnedAsset(Path.Combine(staged, names[0]), sourceHash, false);
            for (int i = 1; i < 3; i++) StageBinaryHash(Path.Combine(original, names[i]), Path.Combine(staged, names[i]), sourceHash);
            State stagedState = ReadXml(Path.Combine(staged, "state.xml")); ValidateState(stagedState, sid);
            VerifyBackup(stagedState, Path.Combine(staged, "backup.xml"));
            Dictionary<string, string> nextHashes = new Dictionary<string, string>(originalHashes);
            for (int i = 0; i < 3; i++)
            {
                nextHashes[names[i]] = HashFile(Path.Combine(staged, names[i]));
                CopyDurable(Path.Combine(staged, names[i]), Path.Combine(pending, names[i]));
                VerifyOwnedAsset(Path.Combine(pending, names[i]), nextHashes[names[i]], false);
            }

            List<string> committed = new List<string>();
            Dictionary<string, string> currentHashes = new Dictionary<string, string>(originalHashes);
            try
            {
                verifyRegistry();
                for (int i = 0; i < 3; i++)
                {
                    if (beforeReplace != null) beforeReplace(i);
                    VerifyMigrationFiles(directory, currentHashes);
                    string name = names[i];
                    VerifyOwnedAsset(Path.Combine(original, name), originalHashes[name], false);
                    VerifyOwnedAsset(Path.Combine(pending, name), nextHashes[name], false);
                    File.Replace(Path.Combine(pending, name), Path.Combine(directory, name), null);
                    committed.Add(name); currentHashes[name] = nextHashes[name];
                    VerifyOwnedAsset(Path.Combine(directory, name), nextHashes[name], false);
                }
                VerifyMigrationFiles(directory, nextHashes);
                return migration;
            }
            catch (Exception failure)
            {
                List<string> rollbackErrors = new List<string>();
                for (int i = committed.Count - 1; i >= 0; i--)
                {
                    string name = committed[i];
                    try
                    {
                        VerifyOwnedAsset(Path.Combine(directory, name), nextHashes[name], false);
                        VerifyOwnedAsset(Path.Combine(original, name), originalHashes[name], false);
                        string rollback = Path.Combine(migration, "rollback-" + name);
                        CopyDurable(Path.Combine(original, name), rollback);
                        VerifyOwnedAsset(rollback, originalHashes[name], false);
                        File.Replace(rollback, Path.Combine(directory, name), null);
                        VerifyOwnedAsset(Path.Combine(directory, name), originalHashes[name], false);
                    }
                    catch (Exception ex) { rollbackErrors.Add(name + ": " + ex.Message); }
                }
                try { VerifyMigrationFiles(directory, originalHashes); }
                catch (Exception ex) { rollbackErrors.Add(ex.Message); }
                if (rollbackErrors.Count != 0)
                    throw new InvalidOperationException("자동 업그레이드와 이전 파일 복구를 완료하지 못했습니다. 보존된 백업: " + migration + " / " + failure.Message + " / 복구: " + String.Join(" / ", rollbackErrors.ToArray()), failure);
                throw new InvalidOperationException("자동 업그레이드를 완료하지 못해 이전 파일로 되돌렸습니다. 보존된 백업: " + migration + " / " + failure.Message, failure);
            }
        }

        private static void VerifyMigrationFiles(string directory, IDictionary<string, string> hashes)
        {
            CheckKnownFiles(directory);
            foreach (KeyValuePair<string, string> item in hashes) VerifyOwnedAsset(Path.Combine(directory, item.Key), item.Value, false);
        }

        private static void CheckReplaceable(string path)
        {
            try { using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { } }
            catch (IOException ex) { throw new InvalidOperationException("설치 파일을 교체할 수 없습니다. 실행 중인 이전 CE Switch를 닫고 다시 눌러 주세요. " + path, ex); }
        }

        private static void CopyDurable(string source, string destination)
        {
            using (FileStream input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (FileStream output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { input.CopyTo(output); output.Flush(true); }
        }

        private static XmlDocument ReadMigrationXml(string path)
        {
            XmlDocument doc = new XmlDocument(); doc.XmlResolver = null;
            using (XmlReader reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 1024 * 1024 })) doc.Load(reader);
            return doc;
        }

        private static void StageBinaryHash(string original, string staged, string binaryHash)
        {
            XmlDocument doc = ReadMigrationXml(original);
            doc.DocumentElement.SetAttribute("BinaryHash", binaryHash);
            using (FileStream output = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                using (XmlWriter writer = XmlWriter.Create(output, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true, CloseOutput = false })) doc.Save(writer);
                output.Flush(true);
            }
            XmlDocument recorded = ReadMigrationXml(original), changed = ReadMigrationXml(staged);
            if (changed.DocumentElement.GetAttribute("BinaryHash") != binaryHash) throw new InvalidOperationException("업그레이드 파일의 지문을 확인하지 못했습니다.");
            changed.DocumentElement.SetAttribute("BinaryHash", recorded.DocumentElement.GetAttribute("BinaryHash"));
            if (changed.DocumentElement.OuterXml != recorded.DocumentElement.OuterXml)
                throw new InvalidOperationException("업그레이드 준비 중 기존 설정이 달라졌습니다. 설치 파일을 보존했습니다.");
        }

        public static void Apply(string sid, string chromePath)
        {
            ValidateSid(sid); RequireAdministrator();
            chromePath = Path.GetFullPath(chromePath);
            if (!File.Exists(chromePath) || !String.Equals(Path.GetFileName(chromePath), "chrome.exe", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Chrome 실행 파일을 찾을 수 없습니다.");
            using (OperationLock operation = new OperationLock())
            {
                string source = Assembly.GetExecutingAssembly().Location;
                byte[] stub = ReadStub();
                string binaryHash = HashFile(source), stubHash = HashBytes(stub);
                State s;
                bool fresh = !Directory.Exists(Root);
                if (fresh)
                {
                    CheckNewInstall(sid);
                    s = CaptureState(sid, chromePath, binaryHash, stubHash);
                    Directory.CreateDirectory(Root);
                    // Both copies are durable before registry mutation. backup.xml is never overwritten.
                    SaveXml(s, BackupPath, false);
                    SaveState(s);
                }
                else
                {
                    s = LoadState(); ValidateState(s, sid); CheckKnownFiles();
                    if (!String.Equals(s.BinaryHash, binaryHash, StringComparison.OrdinalIgnoreCase) || !String.Equals(s.StubHash, stubHash, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("다른 버전의 실행 파일이 이미 보관되어 있습니다. 이 버전은 기존 파일을 덮어쓰지 않습니다.");
                    VerifyBackup(s);
                    VerifyAssets(s, s.Phase == "Restored");
                    if (s.Phase == "Active")
                    {
                        CheckNoRootDebugger();
                        ReapplyActive(s.Values, s.Chrome, chromePath, OpenHive,
                            delegate(string chrome) { s.Chrome = chrome; SaveState(s); },
                            delegate { CheckNoRootDebugger(); VerifyAssets(s); }, NotifyAssociations);
                        return;
                    }
                    if (s.Phase != "Restored") throw new InvalidOperationException("이전 설정이 끝나지 않았습니다. 먼저 원래대로 복구해 주세요.");
                    VerifyValues(s, false); CheckNewInstall(sid);
                    s.Chrome = chromePath;
                }
                try
                {
                    // Fresh installs and a restored, same-version partial install may lack files.
                    // Existing files were checked above and must never be overwritten.
                    RecreateMissingAssets(source, ExePath, stub, StubPath);
                    VerifyAssets(s);
                    s.Phase = "Applying"; s.Error = null; SaveState(s);
                    // Recheck after file preparation, before touching Windows associations.
                    VerifyValues(s, false); CheckNewInstall(sid);
                    foreach (ValueSnapshot value in s.Values)
                        using (RegistryKey hive = OpenHive(value.Hive)) { WriteDesired(hive, value); }
                    VerifyValues(s, true);
                    s.Phase = "Active"; SaveState(s); NotifyAssociations();
                }
                catch (Exception ex)
                {
                    string failure = ex.Message;
                    try
                    {
                        RestoreRegistry(s);
                        s.Phase = "Restored"; s.Error = failure; SaveState(s); NotifyAssociations();
                    }
                    catch (Exception rollback)
                    {
                        s.Phase = "RecoveryRequired"; s.Error = failure + " / 복구: " + rollback.Message;
                        try { SaveState(s); } catch { }
                        throw new InvalidOperationException("연결 적용 중 문제가 발생했고 복구가 끝나지 않았습니다. 백업은 보존되어 있습니다. " + s.Error, ex);
                    }
                    throw new InvalidOperationException("연결을 적용하지 못해 Windows 설정을 원래 상태로 되돌렸습니다. " + failure, ex);
                }
            }
        }

        public static void Restore(string sid)
        {
            ValidateSid(sid); RequireAdministrator();
            using (OperationLock operation = new OperationLock())
            {
                if (!Directory.Exists(Root)) return;
                State s = LoadState(); ValidateState(s, sid);
                try
                {
                    VerifyBackup(s);
                    PreflightRestore(s);
                    s.Phase = "Restoring"; s.Error = null; SaveState(s);
                    RestoreRegistry(s);
                    s.Phase = "Restored"; s.Error = null; SaveState(s); NotifyAssociations();
                }
                catch (Exception ex)
                {
                    s.Phase = "RecoveryRequired"; s.Error = ex.Message;
                    try { SaveState(s); } catch { }
                    throw new InvalidOperationException("복구를 완료하지 못했습니다. 다른 프로그램이 바꾼 값과 백업은 그대로 보존했습니다. " + ex.Message, ex);
                }
            }
        }

        private static State CaptureState(string sid, string chrome, string binaryHash, string stubHash)
        {
            State s = new State { Id = Guid.NewGuid().ToString("D"), Sid = sid, Chrome = chrome, BinaryHash = binaryHash, StubHash = stubHash, Phase = "Preparing" };
            foreach (ValueSnapshot target in Targets(sid))
            {
                using (RegistryKey hive = OpenHive(target.Hive))
                {
                    ValueSnapshot value = CaptureValue(hive, target.Path, target.Name, Decode(target.DesiredKind, target.DesiredData), target.DesiredKind);
                    value.Hive = target.Hive; s.Values.Add(value);
                    string path = "";
                    foreach (string part in target.Path.Split('\\'))
                    {
                        path = path.Length == 0 ? part : path + "\\" + part;
                        using (RegistryKey key = hive.OpenSubKey(path))
                        {
                            if (key == null && !s.Keys.Exists(delegate(CreatedKey k) { return k.Hive == target.Hive && String.Equals(k.Path, path, StringComparison.OrdinalIgnoreCase); }))
                                s.Keys.Add(new CreatedKey { Hive = target.Hive, Path = path });
                        }
                    }
                }
            }
            using (RegistryKey hive = OpenHive("HKLM"))
            using (RegistryKey key = hive.OpenSubKey(IfeoPath))
                if (key != null) s.ExistingFilters.AddRange(key.GetSubKeyNames());
            return s;
        }

        private static List<ValueSnapshot> Targets(string sid)
        {
            string command = "\"" + StubPath + "\" \"%1\"";
            List<ValueSnapshot> targets = new List<ValueSnapshot>();
            targets.Add(Target("HKU", sid + @"\Software\Classes\microsoft-edge\shell\open\command", "", command, RegistryValueKind.String));
            targets.Add(Target("HKU", sid + @"\Software\Classes\MSEdgeHTM\shell\open\command", "", command, RegistryValueKind.String));
            targets.Add(Target("HKLM", IfeoPath, "UseFilter", 1, RegistryValueKind.DWord));
            targets.Add(Target("HKLM", IfeoPath + "\\" + FilterName, "FilterFullPath", StubPath, RegistryValueKind.String));
            targets.Add(Target("HKLM", IfeoPath + "\\" + FilterName, "Debugger", "\"" + ExePath + "\" --route", RegistryValueKind.String));
            return targets;
        }

        private static ValueSnapshot Target(string hive, string path, string name, object desired, RegistryValueKind kind)
        { return new ValueSnapshot { Hive = hive, Path = path, Name = name, DesiredKind = kind, DesiredData = Encode(kind, desired) }; }

        internal static ValueSnapshot CaptureValue(RegistryKey hive, string path, string name, object desired, RegistryValueKind kind)
        {
            ValueSnapshot s = Target(null, path, name, desired, kind);
            using (RegistryKey key = hive.OpenSubKey(path))
            {
                s.Existed = HasValue(key, name);
                if (s.Existed) { s.Kind = key.GetValueKind(name); s.Data = Encode(s.Kind, key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames)); }
            }
            return s;
        }

        internal static void WriteDesired(RegistryKey hive, ValueSnapshot s)
        { WriteDesired(hive, s, null); }

        private static void WriteDesired(RegistryKey hive, ValueSnapshot s, Action written)
        {
            if (!Matches(hive, s, false)) throw new InvalidOperationException("적용 직전에 설정이 변경되었습니다: " + s.Path);
            using (RegistryKey key = hive.CreateSubKey(s.Path))
            {
                key.SetValue(s.Name, Decode(s.DesiredKind, s.DesiredData), s.DesiredKind);
                // Record the successful mutation before Flush/readback can fail.
                if (written != null) written();
                key.Flush();
            }
            if (!Matches(hive, s, true)) throw new InvalidOperationException("설정 기록을 확인하지 못했습니다: " + s.Path);
        }

        internal static InstallStatus InspectActiveValues(IList<ValueSnapshot> values, Func<string, RegistryKey> openHive)
        {
            if (values == null || values.Count != 5) throw new InvalidOperationException("상태 파일의 형식을 확인할 수 없습니다.");
            bool needsRepair = false, foreignAssociation = false;
            for (int i = 0; i < values.Count; i++)
                using (RegistryKey hive = openHive(values[i].Hive))
                {
                    ValueSnapshot value = values[i];
                    ValueSnapshot current = CaptureValue(hive, value.Path, value.Name, Decode(value.DesiredKind, value.DesiredData), value.DesiredKind);
                    if (CapturedMatches(current, value, true)) continue;
                    if (i >= 2) throw new InvalidOperationException("저장된 상태와 Windows 설정이 다릅니다: " + value.Path + " [" + value.Name + "]");
                    needsRepair = true;
                    if (current.Existed && !CapturedMatches(current, value, false)) foreignAssociation = true;
                }
            InstallStatus status = Status(!needsRepair, needsRepair && !foreignAssociation, true,
                foreignAssociation ? "Chrome 연결 설정은 보존되어 있지만 다른 프로그램이 연결 값을 변경했습니다. 변경된 값을 확인해 주세요." :
                needsRepair ? "현재: Chrome 연결 복구 필요 · Chrome로 연결을 눌러 연결을 다시 적용해 주세요." :
                "현재: Windows 웹 검색 → Chrome");
            status.Configured = true; status.NeedsRepair = needsRepair;
            return status;
        }

        private static bool CapturedMatches(ValueSnapshot current, ValueSnapshot expected, bool desired)
        {
            if (!desired && !expected.Existed) return !current.Existed;
            return current.Existed && current.Kind == (desired ? expected.DesiredKind : expected.Kind) &&
                current.Data == (desired ? expected.DesiredData : expected.Data);
        }

        // Active intent and its original snapshot remain intact throughout repair.
        // Test callers provide an isolated registry hive and state persistence boundary.
        internal static void ReapplyActive(IList<ValueSnapshot> values, string previousChrome, string chrome,
            Func<string, RegistryKey> openHive, Action<string> saveChrome, Action verifyOwnedState, Action notify)
        {
            verifyOwnedState();
            EnsureReapplyAllowed(values, openHive);
            List<ValueSnapshot> operationStart = new List<ValueSnapshot>();
            // A deleted value is repairable even when it existed before installation.
            // Preserve that current absence separately from the immutable initial backup.
            for (int i = 0; i < 2; i++)
                using (RegistryKey hive = openHive(values[i].Hive))
                {
                    ValueSnapshot target = values[i];
                    ValueSnapshot before = CaptureValue(hive, target.Path, target.Name, Decode(target.DesiredKind, target.DesiredData), target.DesiredKind);
                    before.Hive = target.Hive;
                    if (before.Existed && !CapturedMatches(before, target, true) && !CapturedMatches(before, target, false))
                        throw new InvalidOperationException("다른 프로그램이 연결 값을 변경했습니다. 기존 값을 덮어쓰지 않습니다.");
                    operationStart.Add(before);
                }
            List<ValueSnapshot> changed = new List<ValueSnapshot>();
            bool saveAttempted = false;
            try
            {
                for (int i = 0; i < 2; i++)
                {
                    verifyOwnedState();
                    EnsureReapplyAllowed(values, openHive);
                    ValueSnapshot value = operationStart[i];
                    using (RegistryKey hive = openHive(value.Hive))
                    {
                        if (CapturedMatches(value, value, true)) continue;
                        WriteDesired(hive, value, delegate { changed.Add(value); });
                    }
                }
                verifyOwnedState();
                if (!InspectActiveValues(values, openHive).Applied)
                    throw new InvalidOperationException("연결 복구 결과를 확인하지 못했습니다.");
                saveAttempted = true; saveChrome(chrome);
                if (changed.Count != 0) notify();
            }
            catch (Exception failure)
            {
                List<string> errors = new List<string>();
                for (int i = changed.Count - 1; i >= 0; i--)
                    try { using (RegistryKey hive = openHive(changed[i].Hive)) RestoreValue(hive, changed[i]); }
                    catch (Exception ex) { errors.Add(ex.Message); }
                if (saveAttempted)
                    try { saveChrome(previousChrome); } catch (Exception ex) { errors.Add(ex.Message); }
                if (changed.Count != 0)
                    try { notify(); } catch (Exception ex) { errors.Add(ex.Message); }
                if (errors.Count != 0)
                    throw new InvalidOperationException("Chrome 연결을 다시 적용하지 못했고 이번 변경의 복구가 끝나지 않았습니다. 최초 백업과 다른 프로그램의 값은 보존했습니다. " + failure.Message + " / 복구: " + String.Join(" / ", errors.ToArray()), failure);
                throw new InvalidOperationException("Chrome 연결을 다시 적용하지 못해 이번 변경을 이전 상태로 되돌렸습니다. " + failure.Message, failure);
            }
        }

        private static void EnsureReapplyAllowed(IList<ValueSnapshot> values, Func<string, RegistryKey> openHive)
        {
            InstallStatus status = InspectActiveValues(values, openHive);
            if (!status.Applied && !status.CanApply)
                throw new InvalidOperationException("다른 프로그램이 연결 값을 변경했습니다. 기존 값을 덮어쓰지 않습니다.");
        }

        internal static void RestoreValue(RegistryKey hive, ValueSnapshot s)
        {
            if (Matches(hive, s, false)) return;
            if (!Matches(hive, s, true)) throw new InvalidOperationException("다른 프로그램이 값을 변경했습니다: " + s.Path + " [" + s.Name + "]");
            using (RegistryKey key = hive.OpenSubKey(s.Path, true))
            {
                if (key == null) throw new InvalidOperationException("복구할 키를 찾을 수 없습니다: " + s.Path);
                if (s.Existed) key.SetValue(s.Name, Decode(s.Kind, s.Data), s.Kind);
                else key.DeleteValue(s.Name, false);
                key.Flush();
            }
            if (!Matches(hive, s, false)) throw new InvalidOperationException("복구 값 확인에 실패했습니다: " + s.Path);
        }

        internal static bool Matches(RegistryKey hive, ValueSnapshot s, bool desired)
        {
            using (RegistryKey key = hive.OpenSubKey(s.Path))
            {
                bool exists = HasValue(key, s.Name);
                if (!desired && !s.Existed) return !exists;
                if (!exists) return false;
                RegistryValueKind kind = desired ? s.DesiredKind : s.Kind;
                return key.GetValueKind(s.Name) == kind && Encode(kind, key.GetValue(s.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames)) == (desired ? s.DesiredData : s.Data);
            }
        }

        private static bool HasValue(RegistryKey key, string name)
        {
            if (key == null) return false;
            foreach (string n in key.GetValueNames()) if (String.Equals(n, name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static void PreflightRestore(State s)
        {
            foreach (ValueSnapshot value in s.Values)
                using (RegistryKey hive = OpenHive(value.Hive))
                    if (!Matches(hive, value, false) && !Matches(hive, value, true))
                        throw new InvalidOperationException("다른 프로그램이 값을 변경했습니다: " + value.Path + " [" + value.Name + "]");
            ValueSnapshot useFilter = s.Values[2];
            if (!useFilter.Existed)
            {
                using (RegistryKey hive = OpenHive("HKLM"))
                using (RegistryKey key = hive.OpenSubKey(IfeoPath))
                {
                    if (key != null)
                        foreach (string child in key.GetSubKeyNames())
                            if (!String.Equals(child, FilterName, StringComparison.OrdinalIgnoreCase) && !s.ExistingFilters.Exists(delegate(string x) { return String.Equals(x, child, StringComparison.OrdinalIgnoreCase); }))
                                throw new InvalidOperationException("이후 추가된 다른 IFEO 필터가 있어 공용 UseFilter 값을 복구할 수 없습니다.");
                }
            }
        }

        private static void RestoreRegistry(State s)
        {
            PreflightRestore(s);
            for (int i = s.Values.Count - 1; i >= 0; i--)
                using (RegistryKey hive = OpenHive(s.Values[i].Hive)) { RestoreValue(hive, s.Values[i]); }
            List<CreatedKey> keys = new List<CreatedKey>(s.Keys);
            keys.Sort(delegate(CreatedKey a, CreatedKey b) { return b.Path.Length.CompareTo(a.Path.Length); });
            foreach (CreatedKey created in keys)
                using (RegistryKey hive = OpenHive(created.Hive))
                {
                    bool empty;
                    using (RegistryKey key = hive.OpenSubKey(created.Path)) { empty = key != null && key.ValueCount == 0 && key.SubKeyCount == 0; }
                    if (empty) hive.DeleteSubKey(created.Path, false);
                }
            VerifyValues(s, false);
        }

        private static void VerifyValues(State s, bool desired)
        {
            foreach (ValueSnapshot value in s.Values)
                using (RegistryKey hive = OpenHive(value.Hive))
                    if (!Matches(hive, value, desired)) throw new InvalidOperationException("저장된 상태와 Windows 설정이 다릅니다: " + value.Path + " [" + value.Name + "]");
        }

        private static void CheckNewInstall(string sid)
        {
            using (RegistryKey hive = OpenHive("HKU"))
            using (RegistryKey key = hive.OpenSubKey(sid))
                if (key == null) throw new InvalidOperationException("원래 사용자의 레지스트리가 열려 있지 않습니다.");
            using (RegistryKey hive = OpenHive("HKLM"))
            using (RegistryKey key = hive.OpenSubKey(IfeoPath))
            {
                if (HasValue(key, "Debugger")) throw new InvalidOperationException("기존 ie_to_edge_stub Debugger 설정과 충돌합니다.");
                if (HasValue(key, "UseFilter") && (key.GetValueKind("UseFilter") != RegistryValueKind.DWord || (int)key.GetValue("UseFilter") != 1))
                    throw new InvalidOperationException("기존 ie_to_edge_stub UseFilter 설정과 충돌합니다.");
            }
            CheckOwnedFilterAbsent();
        }

        private static void CheckOwnedFilterAbsent()
        {
            using (RegistryKey hive = OpenHive("HKLM"))
            using (RegistryKey key = hive.OpenSubKey(IfeoPath + "\\" + FilterName))
                if (key != null) throw new InvalidOperationException("같은 이름의 TaskbarWebSearch 필터가 이미 있습니다.");
        }

        private static void CheckNoRootDebugger()
        {
            using (RegistryKey hive = OpenHive("HKLM"))
            using (RegistryKey key = hive.OpenSubKey(IfeoPath))
                if (HasValue(key, "Debugger")) throw new InvalidOperationException("다른 프로그램이 공용 ie_to_edge_stub Debugger 설정을 추가했습니다.");
        }

        private static void VerifyAssets(State s)
        {
            VerifyAssets(s, false);
        }

        private static void VerifyAssets(State s, bool allowMissing)
        {
            CheckKnownFiles();
            VerifyOwnedAsset(ExePath, s.BinaryHash, allowMissing);
            VerifyOwnedAsset(StubPath, s.StubHash, allowMissing);
            VerifyBackup(s);
        }

        internal static void VerifyOwnedAsset(string path, string expectedHash, bool allowMissing)
        {
            if (!File.Exists(path))
            {
                if (allowMissing && !Directory.Exists(path)) return;
                throw new InvalidOperationException("보관된 실행 파일이 없거나 파일 종류가 변경되었습니다.");
            }
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0 || HashFile(path) != expectedHash)
                throw new InvalidOperationException("보관된 실행 파일의 지문이 변경되었습니다.");
        }

        internal static void RecreateMissingAssets(string source, string executablePath, byte[] stub, string stubPath)
        {
            if (!File.Exists(executablePath)) File.Copy(source, executablePath, false);
            if (!File.Exists(stubPath))
                using (FileStream fs = new FileStream(stubPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                { fs.Write(stub, 0, stub.Length); fs.Flush(true); }
        }

        private static void CheckKnownFiles()
        { CheckKnownFiles(Root); }

        private static void CheckKnownFiles(string directory)
        {
            if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0) throw new InvalidOperationException("설치 위치가 다른 폴더로 연결되어 있습니다.");
            foreach (string path in Directory.GetFileSystemEntries(directory))
            {
                string n = Path.GetFileName(path);
                if (n != "SearchToChrome.exe" && n != "ie_to_edge_stub.exe" && n != "state.xml" && n != "backup.xml")
                    throw new InvalidOperationException("설치 폴더에 이 도구가 소유하지 않은 파일이 있습니다: " + n);
                if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                    throw new InvalidOperationException("설치 파일의 종류가 예상과 다릅니다: " + n);
            }
        }

        private static void VerifyBackup(State s)
        { VerifyBackup(s, BackupPath); }

        private static void VerifyBackup(State s, string backupPath)
        {
            State backup = ReadXml(backupPath); ValidateState(backup, s.Sid);
            if (backup.Id != s.Id || backup.BinaryHash != s.BinaryHash || backup.StubHash != s.StubHash || BackupSignature(backup) != BackupSignature(s))
                throw new InvalidOperationException("최초 백업과 현재 상태 파일이 일치하지 않습니다.");
        }

        private static string BackupSignature(State s)
        {
            StringBuilder b = new StringBuilder();
            foreach (ValueSnapshot v in s.Values) b.Append(v.Hive).Append('|').Append(v.Path).Append('|').Append(v.Name).Append('|').Append(v.Existed).Append('|').Append((int)v.Kind).Append('|').Append(v.Data).Append('\n');
            foreach (CreatedKey k in s.Keys) b.Append(k.Hive).Append('|').Append(k.Path).Append('\n');
            foreach (string f in s.ExistingFilters) b.Append(f).Append('\n');
            return HashBytes(Encoding.UTF8.GetBytes(b.ToString()));
        }

        private static void ValidateState(State s, string sid)
        {
            if (s.Sid != sid) throw new InvalidOperationException("이 설정은 다른 Windows 사용자에게 속해 있습니다.");
            Guid id;
            if (!Guid.TryParse(s.Id, out id) || !IsHash(s.BinaryHash) || !IsHash(s.StubHash) || s.Values.Count != 5)
                throw new InvalidOperationException("상태 파일의 형식을 확인할 수 없습니다.");
            List<ValueSnapshot> targets = Targets(sid);
            for (int i = 0; i < targets.Count; i++)
            {
                ValueSnapshot a = s.Values[i], b = targets[i];
                if (a.Hive != b.Hive || a.Path != b.Path || a.Name != b.Name || a.DesiredKind != b.DesiredKind || a.DesiredData != b.DesiredData)
                    throw new InvalidOperationException("상태 파일의 설정 대상이 이 도구와 다릅니다.");
                if (a.Existed) Decode(a.Kind, a.Data);
            }
            foreach (CreatedKey k in s.Keys)
                if (!targets.Exists(delegate(ValueSnapshot v) { return v.Hive == k.Hive && (v.Path == k.Path || v.Path.StartsWith(k.Path + "\\", StringComparison.Ordinal)); }) || k.Path == sid || k.Path.Length == 0)
                    throw new InvalidOperationException("상태 파일의 생성 키 목록이 잘못되었습니다.");
        }

        private static State LoadState()
        {
            if (File.Exists(StatePath)) return ReadXml(StatePath);
            if (File.Exists(BackupPath)) { State s = ReadXml(BackupPath); s.Phase = "RecoveryRequired"; return s; }
            throw new InvalidOperationException("기존 설치 폴더의 소유권과 백업을 확인할 수 없습니다.");
        }
        private static void SaveState(State s) { SaveXml(s, StatePath, true); }

        private static void SaveXml(State s, string path, bool replace)
        {
            XmlDocument doc = new XmlDocument(); XmlElement root = doc.CreateElement("TaskbarWebSearch"); doc.AppendChild(root);
            root.SetAttribute("Version", "1"); root.SetAttribute("Id", s.Id); root.SetAttribute("Sid", s.Sid); root.SetAttribute("Chrome", s.Chrome);
            root.SetAttribute("BinaryHash", s.BinaryHash); root.SetAttribute("StubHash", s.StubHash); root.SetAttribute("Phase", s.Phase); root.SetAttribute("Error", s.Error ?? "");
            foreach (ValueSnapshot v in s.Values)
            {
                XmlElement e = doc.CreateElement("Value"); root.AppendChild(e);
                e.SetAttribute("Hive", v.Hive); e.SetAttribute("Path", v.Path); e.SetAttribute("Name", v.Name); e.SetAttribute("Existed", v.Existed ? "1" : "0");
                e.SetAttribute("Kind", ((int)v.Kind).ToString(CultureInfo.InvariantCulture)); e.SetAttribute("Data", v.Data ?? "");
                e.SetAttribute("DesiredKind", ((int)v.DesiredKind).ToString(CultureInfo.InvariantCulture)); e.SetAttribute("DesiredData", v.DesiredData);
            }
            foreach (CreatedKey k in s.Keys) { XmlElement e = doc.CreateElement("CreatedKey"); root.AppendChild(e); e.SetAttribute("Hive", k.Hive); e.SetAttribute("Path", k.Path); }
            foreach (string f in s.ExistingFilters) { XmlElement e = doc.CreateElement("ExistingFilter"); root.AppendChild(e); e.SetAttribute("Name", f); }
            string temporary = path + ".writing";
            bool createdTemporary = false;
            try
            {
                using (FileStream fs = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                { createdTemporary = true; using (XmlWriter writer = XmlWriter.Create(fs, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true, CloseOutput = false })) doc.Save(writer); fs.Flush(true); }
                if (File.Exists(path))
                {
                    if (!replace) throw new IOException("최초 백업 파일은 덮어쓸 수 없습니다.");
                    File.Replace(temporary, path, null);
                }
                else File.Move(temporary, path);
            }
            finally { if (createdTemporary && File.Exists(temporary)) File.Delete(temporary); }
        }

        private static State ReadXml(string path)
        {
            XmlDocument doc = new XmlDocument(); doc.XmlResolver = null;
            using (XmlReader reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 1024 * 1024 })) doc.Load(reader);
            XmlElement r = doc.DocumentElement;
            if (r == null || r.Name != "TaskbarWebSearch" || r.GetAttribute("Version") != "1") throw new InvalidOperationException("지원하지 않는 백업 형식입니다.");
            State s = new State { Id = r.GetAttribute("Id"), Sid = r.GetAttribute("Sid"), Chrome = r.GetAttribute("Chrome"), BinaryHash = r.GetAttribute("BinaryHash"), StubHash = r.GetAttribute("StubHash"), Phase = r.GetAttribute("Phase"), Error = r.GetAttribute("Error") };
            foreach (XmlNode node in r.ChildNodes)
            {
                XmlElement e = node as XmlElement; if (e == null) continue;
                if (e.Name == "Value") s.Values.Add(new ValueSnapshot { Hive = e.GetAttribute("Hive"), Path = e.GetAttribute("Path"), Name = e.GetAttribute("Name"), Existed = e.GetAttribute("Existed") == "1", Kind = (RegistryValueKind)Int32.Parse(e.GetAttribute("Kind"), CultureInfo.InvariantCulture), Data = e.GetAttribute("Data"), DesiredKind = (RegistryValueKind)Int32.Parse(e.GetAttribute("DesiredKind"), CultureInfo.InvariantCulture), DesiredData = e.GetAttribute("DesiredData") });
                else if (e.Name == "CreatedKey") s.Keys.Add(new CreatedKey { Hive = e.GetAttribute("Hive"), Path = e.GetAttribute("Path") });
                else if (e.Name == "ExistingFilter") s.ExistingFilters.Add(e.GetAttribute("Name"));
                else throw new InvalidOperationException("백업에 알 수 없는 항목이 있습니다.");
            }
            return s;
        }

        internal static string Encode(RegistryValueKind kind, object value)
        {
            switch (kind)
            {
                case RegistryValueKind.String: case RegistryValueKind.ExpandString: return Convert.ToBase64String(Encoding.Unicode.GetBytes((string)value));
                case RegistryValueKind.DWord: return ((int)value).ToString(CultureInfo.InvariantCulture);
                case RegistryValueKind.QWord: return ((long)value).ToString(CultureInfo.InvariantCulture);
                case RegistryValueKind.Binary: case RegistryValueKind.None: return Convert.ToBase64String((byte[])value);
                case RegistryValueKind.MultiString:
                    using (MemoryStream ms = new MemoryStream()) using (BinaryWriter w = new BinaryWriter(ms, Encoding.Unicode))
                    { string[] strings = (string[])value; w.Write(strings.Length); foreach (string text in strings) w.Write(text); w.Flush(); return Convert.ToBase64String(ms.ToArray()); }
                default: throw new InvalidOperationException("지원하지 않는 기존 레지스트리 값 형식입니다.");
            }
        }
        internal static object Decode(RegistryValueKind kind, string data)
        {
            switch (kind)
            {
                case RegistryValueKind.String: case RegistryValueKind.ExpandString: return Encoding.Unicode.GetString(Convert.FromBase64String(data));
                case RegistryValueKind.DWord: return Int32.Parse(data, CultureInfo.InvariantCulture);
                case RegistryValueKind.QWord: return Int64.Parse(data, CultureInfo.InvariantCulture);
                case RegistryValueKind.Binary: case RegistryValueKind.None: return Convert.FromBase64String(data);
                case RegistryValueKind.MultiString:
                    using (MemoryStream ms = new MemoryStream(Convert.FromBase64String(data))) using (BinaryReader r = new BinaryReader(ms, Encoding.Unicode))
                    { int count = r.ReadInt32(); if (count < 0 || count > 10000) throw new InvalidDataException(); string[] result = new string[count]; for (int i = 0; i < count; i++) result[i] = r.ReadString(); if (ms.Position != ms.Length) throw new InvalidDataException(); return result; }
                default: throw new InvalidOperationException("지원하지 않는 백업 값 형식입니다.");
            }
        }

        private static RegistryKey OpenHive(string hive)
        { return RegistryKey.OpenBaseKey(hive == "HKU" ? RegistryHive.Users : hive == "HKLM" ? RegistryHive.LocalMachine : throwHive(), RegistryView.Registry64); }
        private static RegistryHive throwHive() { throw new InvalidOperationException("지원하지 않는 레지스트리 하이브입니다."); }
        private static void ValidateSid(string sid)
        { if (String.IsNullOrEmpty(sid) || new SecurityIdentifier(sid).Value != sid) throw new InvalidOperationException("Windows 사용자 식별자가 잘못되었습니다."); }
        private static void RequireAdministrator()
        { using (WindowsIdentity identity = WindowsIdentity.GetCurrent()) if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) throw new InvalidOperationException("설정 변경에는 관리자 권한이 필요합니다."); }
        private static byte[] ReadStub()
        {
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("EdgeStub"))
            {
                if (stream == null) throw new InvalidOperationException("실행 파일에 연결 구성요소가 포함되어 있지 않습니다.");
                using (MemoryStream memory = new MemoryStream()) { stream.CopyTo(memory); return memory.ToArray(); }
            }
        }
        private static string HashFile(string path) { using (FileStream stream = File.OpenRead(path)) using (SHA256 hash = SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", ""); }
        private static string HashBytes(byte[] bytes) { using (SHA256 hash = SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", ""); }
        private static bool IsHash(string text) { if (text == null || text.Length != 64) return false; foreach (char c in text) if (!Uri.IsHexDigit(c)) return false; return true; }
        private static InstallStatus Status(bool applied, bool apply, bool restore, string message) { return new InstallStatus { Applied = applied, CanApply = apply, CanRestore = restore, Message = message }; }
        private static string ShortError(string error) { return String.IsNullOrEmpty(error) ? "" : " " + error; }
        [DllImport("shell32.dll")] private static extern void SHChangeNotify(uint eventId, uint flags, IntPtr item1, IntPtr item2);
        private static void NotifyAssociations() { SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); }
        private sealed class OperationLock : IDisposable
        {
            private readonly Mutex mutex; private bool held;
            public OperationLock()
            {
                mutex = new Mutex(false, @"Global\TaskbarWebSearch.Install.v1");
                try { held = mutex.WaitOne(0); } catch (AbandonedMutexException) { held = true; }
                if (!held) { mutex.Dispose(); throw new InvalidOperationException("다른 연결 또는 복구 작업이 진행 중입니다."); }
            }
            public void Dispose() { if (held) { mutex.ReleaseMutex(); held = false; } mutex.Dispose(); }
        }
    }
}
