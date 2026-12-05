using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Xml;
using Microsoft.Win32;

namespace SearchToChrome
{
    internal static class InstallationTests
    {
        private static int passed;
        private static void Check(bool condition, string name) { if (!condition) throw new Exception("FAIL " + name); passed++; Console.WriteLine("PASS " + name); }
        public static int Main()
        {
            string sandbox = @"Software\TaskbarWebSearch-InstallerTests\" + Guid.NewGuid().ToString("N");
            try
            {
                using (RegistryKey hive = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64))
                {
                    try
                    {
                        TestMissing(hive, sandbox + @"\Missing");
                        RoundTrip(hive, sandbox + @"\String", RegistryValueKind.String, "기존 \"%1\" & 문장");
                        RoundTrip(hive, sandbox + @"\Expand", RegistryValueKind.ExpandString, "%USERPROFILE%\\기존.exe \"%1\"");
                        RoundTrip(hive, sandbox + @"\DWord", RegistryValueKind.DWord, -1);
                        RoundTrip(hive, sandbox + @"\QWord", RegistryValueKind.QWord, Int64.MinValue);
                        RoundTrip(hive, sandbox + @"\Binary", RegistryValueKind.Binary, new byte[] { 0, 255, 17 });
                        RoundTrip(hive, sandbox + @"\None", RegistryValueKind.None, new byte[] { 12, 0, 90 });
                        RoundTrip(hive, sandbox + @"\Multi", RegistryValueKind.MultiString, new string[] { "first", "한글 & < > \"", "last" });
                        TestForeign(hive, sandbox + @"\Foreign");
                        TestApplyRace(hive, sandbox + @"\Race");
                        TestActiveRepair(hive, sandbox + @"\ActiveRepair");
                        TestRepairOwnership(hive, sandbox + @"\RepairOwnership");
                        TestRepairRollback(hive, sandbox + @"\RepairRollback");
                        TestRepairPersistence(hive, sandbox + @"\RepairPersistence");
                    }
                    finally
                    {
                        if (!sandbox.StartsWith(@"Software\TaskbarWebSearch-InstallerTests\", StringComparison.Ordinal)) throw new Exception("Unsafe test cleanup");
                        hive.DeleteSubKeyTree(sandbox, false);
                        using (RegistryKey key = hive.OpenSubKey(sandbox)) Check(key == null, "isolated sandbox removed");
                        using (RegistryKey parent = hive.OpenSubKey(@"Software\TaskbarWebSearch-InstallerTests"))
                            if (parent != null && parent.ValueCount == 0 && parent.SubKeyCount == 0) { parent.Close(); hive.DeleteSubKey(@"Software\TaskbarWebSearch-InstallerTests", false); }
                    }
                }
                TestXml();
                TestMissingAssets();
                TestMigration();
                TestMigrationRollback();
                TestMigrationRejection();
                Console.WriteLine("TOTAL " + passed + " PASS"); return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
        private static void TestMissing(RegistryKey hive, string path)
        {
            Installation.ValueSnapshot value = Installation.CaptureValue(hive, path, "", "redirect", RegistryValueKind.String);
            Check(!value.Existed && Installation.Matches(hive, value, false), "missing value captured");
            Installation.WriteDesired(hive, value);
            Check(Installation.Matches(hive, value, true), "missing value applied");
            Installation.RestoreValue(hive, value);
            Check(Installation.Matches(hive, value, false), "missing value restored to absence");
            Installation.RestoreValue(hive, value);
            Check(Installation.Matches(hive, value, false), "restore is idempotent");
        }
        private static void RoundTrip(RegistryKey hive, string path, RegistryValueKind kind, object original)
        {
            using (RegistryKey key = hive.CreateSubKey(path)) { key.SetValue("", original, kind); key.SetValue("Unrelated", "keep", RegistryValueKind.String); }
            Installation.ValueSnapshot value = Installation.CaptureValue(hive, path, "", "redirect", RegistryValueKind.String);
            Check(value.Existed && value.Kind == kind, kind + " snapshot kind");
            Check(Installation.Encode(kind, Installation.Decode(kind, value.Data)) == value.Data, kind + " serialization round-trip");
            Installation.WriteDesired(hive, value); Installation.RestoreValue(hive, value);
            Check(Installation.Matches(hive, value, false), kind + " original bytes/kind restored");
            using (RegistryKey key = hive.OpenSubKey(path)) Check((string)key.GetValue("Unrelated") == "keep", kind + " unrelated value preserved");
        }
        private static void TestForeign(RegistryKey hive, string path)
        {
            Installation.ValueSnapshot value = Installation.CaptureValue(hive, path, "", "ours", RegistryValueKind.String);
            Installation.WriteDesired(hive, value);
            using (RegistryKey key = hive.OpenSubKey(path, true)) key.SetValue("", "external", RegistryValueKind.String);
            bool refused = false; try { Installation.RestoreValue(hive, value); } catch (InvalidOperationException) { refused = true; }
            Check(refused, "external modification refuses restore");
            using (RegistryKey key = hive.OpenSubKey(path)) Check((string)key.GetValue("") == "external", "external modification survives restore");
        }
        private static void TestApplyRace(RegistryKey hive, string path)
        {
            Installation.ValueSnapshot value = Installation.CaptureValue(hive, path, "", "ours", RegistryValueKind.String);
            using (RegistryKey key = hive.CreateSubKey(path)) key.SetValue("", "external", RegistryValueKind.String);
            bool refused = false; try { Installation.WriteDesired(hive, value); } catch (InvalidOperationException) { refused = true; }
            Check(refused, "apply rechecks captured value before write");
            using (RegistryKey key = hive.OpenSubKey(path)) Check((string)key.GetValue("") == "external", "apply race preserves external value");
        }

        private static RegistryKey OpenSandboxHive(string name)
        {
            if (name != "TEST-HKCU") throw new Exception("Unsafe repair test hive");
            return RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
        }

        private static List<Installation.ValueSnapshot> ActiveValues(RegistryKey hive, string path, string originalAssociation)
        {
            List<Installation.ValueSnapshot> values = new List<Installation.ValueSnapshot>();
            for (int i = 0; i < 5; i++)
            {
                string keyPath = path + "\\Value" + i;
                if (i < 2 && originalAssociation != null)
                    using (RegistryKey key = hive.CreateSubKey(keyPath)) key.SetValue("", originalAssociation, RegistryValueKind.String);
                object desired = i == 2 ? (object)1 : "owned-" + i;
                Installation.ValueSnapshot value = Installation.CaptureValue(hive, keyPath, "", desired, i == 2 ? RegistryValueKind.DWord : RegistryValueKind.String);
                value.Hive = "TEST-HKCU"; values.Add(value); Installation.WriteDesired(hive, value);
            }
            return values;
        }

        private static void DeleteValue(RegistryKey hive, Installation.ValueSnapshot value)
        { using (RegistryKey key = hive.OpenSubKey(value.Path, true)) key.DeleteValue(value.Name, false); }

        private static void SetForeign(RegistryKey hive, Installation.ValueSnapshot value)
        { using (RegistryKey key = hive.CreateSubKey(value.Path)) key.SetValue(value.Name, "\"C:\\Edge\\msedge.exe\" --single-argument %1", RegistryValueKind.String); }

        private static void TestActiveRepair(RegistryKey hive, string path)
        {
            List<Installation.ValueSnapshot> values = ActiveValues(hive, path, null);
            InstallStatus status = Installation.InspectActiveValues(values, OpenSandboxHive);
            Check(status.Applied && status.Configured && !status.NeedsRepair && !status.CanApply && status.CanRestore, "healthy Active intent classified");
            int saves = 0, notices = 0; string chrome = "original-chrome";
            Action<string> save = delegate(string value) { saves++; chrome = value; };
            Action notify = delegate { notices++; };
            Installation.ReapplyActive(values, chrome, "new-chrome", OpenSandboxHive, save, delegate { }, notify);
            Check(saves == 1 && notices == 0 && chrome == "new-chrome", "normal Active reapply saves Chrome without association changes");
            DeleteValue(hive, values[1]);
            status = Installation.InspectActiveValues(values, OpenSandboxHive);
            Check(!status.Applied && status.Configured && status.NeedsRepair && status.CanApply && status.CanRestore, "deleted MSEdgeHTM remains configured and repairable");
            Check(Installation.ConfiguredChrome(chrome, status) == "new-chrome", "routed request keeps configured Chrome after association deletion");
            Installation.ReapplyActive(values, chrome, chrome, OpenSandboxHive, save, delegate { }, notify);
            Check(Installation.InspectActiveValues(values, OpenSandboxHive).Applied && notices == 1, "one deleted association repaired");
            DeleteValue(hive, values[0]); DeleteValue(hive, values[1]);
            status = Installation.InspectActiveValues(values, OpenSandboxHive);
            Check(status.Configured && status.NeedsRepair && status.CanApply, "both deleted associations remain repairable");
            Installation.ReapplyActive(values, chrome, chrome, OpenSandboxHive, save, delegate { }, notify);
            Check(Installation.InspectActiveValues(values, OpenSandboxHive).Applied && notices == 2, "both deleted associations repaired");
            Installation.ReapplyActive(values, chrome, chrome, OpenSandboxHive, save, delegate { }, notify);
            Check(notices == 2 && Installation.InspectActiveValues(values, OpenSandboxHive).Applied, "repeated repair is idempotent");
            Check(Installation.ConfiguredChrome(chrome, new InstallStatus()) == null && Installation.ConfiguredChrome(chrome, null) == null, "unconfigured intent never routes through stored Chrome");
        }

        private static void TestRepairOwnership(RegistryKey hive, string path)
        {
            List<Installation.ValueSnapshot> values = ActiveValues(hive, path + "\\Foreign", null);
            DeleteValue(hive, values[0]); SetForeign(hive, values[1]);
            InstallStatus status = Installation.InspectActiveValues(values, OpenSandboxHive);
            Check(status.Configured && status.NeedsRepair && !status.Applied && !status.CanApply, "foreign association retains intent but blocks apply");
            Check(Installation.ConfiguredChrome("owned-chrome", status) == "owned-chrome", "foreign association does not disable a validated routed request");
            bool refused = false; int saves = 0;
            try { Installation.ReapplyActive(values, "old", "new", OpenSandboxHive, delegate { saves++; }, delegate { }, delegate { }); }
            catch (InvalidOperationException) { refused = true; }
            Check(refused && saves == 0 && Installation.Matches(hive, values[0], false), "all values preflighted before first repair write");
            using (RegistryKey key = hive.OpenSubKey(values[1].Path)) Check(((string)key.GetValue("")).Contains("msedge.exe"), "canonical-looking foreign Edge command is preserved");
            values = ActiveValues(hive, path + "\\KnownOriginal", "\"C:\\Edge\\msedge.exe\" --single-argument %1");
            Installation.RestoreValue(hive, values[0]); Installation.RestoreValue(hive, values[1]);
            Check(Installation.InspectActiveValues(values, OpenSandboxHive).CanApply, "Edge command matching initial snapshot is repairable");
            Installation.ReapplyActive(values, "old", "new", OpenSandboxHive, delegate { }, delegate { }, delegate { });
            Check(Installation.InspectActiveValues(values, OpenSandboxHive).Applied, "recorded original associations repaired");
            DeleteValue(hive, values[0]);
            string initialData = values[0].Data;
            Check(Installation.InspectActiveValues(values, OpenSandboxHive).CanApply, "deleted association is repairable when initial snapshot contained a value");
            Installation.ReapplyActive(values, "old", "new", OpenSandboxHive, delegate { }, delegate { }, delegate { });
            Check(Installation.InspectActiveValues(values, OpenSandboxHive).Applied && values[0].Existed && values[0].Data == initialData, "deleted originally-present association repairs without changing initial snapshot");
            for (int i = 2; i < 5; i++)
            {
                List<Installation.ValueSnapshot> critical = ActiveValues(hive, path + "\\Critical" + i, null);
                DeleteValue(hive, critical[i]); refused = false;
                try { Installation.InspectActiveValues(critical, OpenSandboxHive); } catch (InvalidOperationException) { refused = true; }
                Check(refused, "missing critical IFEO value blocks configured validation " + i);
            }
            values = ActiveValues(hive, path + "\\AssetFailure", null); DeleteValue(hive, values[0]);
            refused = false;
            try { Installation.ReapplyActive(values, "old", "new", OpenSandboxHive, delegate { saves++; }, delegate { throw new InvalidOperationException("changed owned asset"); }, delegate { }); }
            catch (InvalidOperationException) { refused = true; }
            Check(refused && Installation.Matches(hive, values[0], false), "owned asset verification failure blocks repair before writes");
        }

        private static void TestRepairRollback(RegistryKey hive, string path)
        {
            List<Installation.ValueSnapshot> values = ActiveValues(hive, path + "\\SecondFailure", null);
            DeleteValue(hive, values[0]); DeleteValue(hive, values[1]);
            using (RegistryKey key = hive.OpenSubKey(values[0].Path, true)) key.SetValue("Unrelated", "keep", RegistryValueKind.String);
            int guards = 0, saves = 0; bool refused = false;
            try
            {
                Installation.ReapplyActive(values, "old", "new", OpenSandboxHive, delegate { saves++; }, delegate
                {
                    guards++;
                    if (guards == 3) throw new IOException("second association preparation failed");
                }, delegate { });
            }
            catch (InvalidOperationException) { refused = true; }
            Check(refused && saves == 0 && Installation.Matches(hive, values[0], false) && Installation.Matches(hive, values[1], false), "second repair failure rolls back only first changed value");
            Check(Installation.Matches(hive, values[2], true) && Installation.Matches(hive, values[3], true) && Installation.Matches(hive, values[4], true), "repair failure preserves active IFEO rather than restoring install baseline");
            using (RegistryKey key = hive.OpenSubKey(values[0].Path)) Check((string)key.GetValue("Unrelated") == "keep", "repair rollback preserves unrelated registry values");

            values = ActiveValues(hive, path + "\\ReadbackFailure", null);
            DeleteValue(hive, values[0]); DeleteValue(hive, values[1]); guards = 0; refused = false;
            try
            {
                Installation.ReapplyActive(values, "old", "new", OpenSandboxHive, delegate { saves++; }, delegate
                {
                    if (++guards == 4) SetForeign(hive, values[0]);
                }, delegate { });
            }
            catch (InvalidOperationException ex) { refused = ex.Message.Contains("복구가 끝나지 않았습니다"); }
            Check(refused && Installation.Matches(hive, values[1], false), "foreign change during final readback preserves foreign value and rolls back other repair");
            using (RegistryKey key = hive.OpenSubKey(values[0].Path)) Check(((string)key.GetValue("")).Contains("msedge.exe"), "foreign value appearing during repair survives rollback");

            values = ActiveValues(hive, path + "\\SaveFailure", null); DeleteValue(hive, values[1]);
            string chrome = "old"; saves = 0; refused = false;
            try
            {
                Installation.ReapplyActive(values, chrome, "new", OpenSandboxHive, delegate(string value)
                { chrome = value; if (++saves == 1) throw new IOException("state save failed after commit"); }, delegate { }, delegate { });
            }
            catch (InvalidOperationException) { refused = true; }
            Check(refused && saves == 2 && chrome == "old", "failed state save restores prior Chrome even after commit");
            Check(Installation.Matches(hive, values[0], true) && Installation.Matches(hive, values[1], false), "save failure restores operation start and preserves previously desired association");

            values = ActiveValues(hive, path + "\\OriginallyPresentSaveFailure", "pre-install command"); DeleteValue(hive, values[1]);
            Installation.ValueSnapshot absentBefore = Installation.CaptureValue(hive, values[1].Path, values[1].Name, "owned-1", RegistryValueKind.String);
            saves = 0; refused = false;
            try
            {
                Installation.ReapplyActive(values, "old", "new", OpenSandboxHive, delegate
                { if (++saves == 1) throw new IOException("save failed after repairing a deleted original"); }, delegate { }, delegate { });
            }
            catch (InvalidOperationException) { refused = true; }
            Check(refused && Installation.Matches(hive, absentBefore, false) && values[1].Existed, "failed repair restores operation-start absence instead of pre-install original");
            Check(Installation.Matches(hive, values[0], true) && Installation.InspectActiveValues(values, OpenSandboxHive).CanApply, "failed originally-present repair remains configured and retryable");

            for (int missing = 0; missing < 2; missing++)
            {
                values = ActiveValues(hive, path + "\\MixedBefore" + missing, "pre-install command");
                Installation.RestoreValue(hive, values[1 - missing]); DeleteValue(hive, values[missing]);
                Installation.ValueSnapshot firstBefore = Installation.CaptureValue(hive, values[0].Path, "", "owned-0", RegistryValueKind.String);
                Installation.ValueSnapshot secondBefore = Installation.CaptureValue(hive, values[1].Path, "", "owned-1", RegistryValueKind.String);
                guards = 0; refused = false;
                try
                {
                    Installation.ReapplyActive(values, "old", "new", OpenSandboxHive, delegate { }, delegate
                    { if (++guards == 3) throw new IOException("second repair failed with mixed original and absent values"); }, delegate { });
                }
                catch (InvalidOperationException) { refused = true; }
                Check(refused && Installation.Matches(hive, firstBefore, false) && Installation.Matches(hive, secondBefore, false), "second repair failure restores mixed operation-start values, missing index " + missing);
                Check(values[0].Existed && values[1].Existed && values[0].Data == values[1].Data, "mixed rollback preserves immutable initial snapshots, missing index " + missing);
            }

            values = ActiveValues(hive, path + "\\ConcurrentOriginalReturn", "pre-install command"); DeleteValue(hive, values[0]);
            guards = 0; refused = false;
            try
            {
                Installation.ReapplyActive(values, "old", "new", OpenSandboxHive, delegate { }, delegate
                {
                    if (++guards == 2)
                        using (RegistryKey key = hive.OpenSubKey(values[0].Path, true)) key.SetValue("", "pre-install command", RegistryValueKind.String);
                }, delegate { });
            }
            catch (InvalidOperationException) { refused = true; }
            Check(refused && Installation.Matches(hive, values[0], false), "repair rechecks operation snapshot and preserves a concurrent original-value restoration");
        }

        private static void TestRepairPersistence(RegistryKey hive, string path)
        {
            List<Installation.ValueSnapshot> values = ActiveValues(hive, path, "pre-install command");
            string directory = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "repair-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            string backupPath = Path.Combine(directory, "backup.xml"), statePath = Path.Combine(directory, "state.xml");
            Type stateType = typeof(Installation).GetNestedType("State", BindingFlags.NonPublic);
            object state = Activator.CreateInstance(stateType, true);
            foreach (KeyValuePair<string, object> item in new Dictionary<string, object>
            {
                { "Id", Guid.NewGuid().ToString("D") }, { "Sid", "S-1-5-21-1-2-3-4" }, { "Chrome", "old" },
                { "BinaryHash", new string('A', 64) }, { "StubHash", new string('B', 64) }, { "Phase", "Active" }, { "Values", values }
            }) stateType.GetField(item.Key).SetValue(state, item.Value);
            Call("SaveXml", state, backupPath, false); Call("SaveXml", state, statePath, true);
            string backupHash = Hash(File.ReadAllBytes(backupPath)), signature = (string)Call("BackupSignature", state);
            DeleteValue(hive, values[0]); DeleteValue(hive, values[1]);
            Installation.ReapplyActive(values, "old", "new", OpenSandboxHive, delegate(string chrome)
            { stateType.GetField("Chrome").SetValue(state, chrome); Call("SaveXml", state, statePath, true); }, delegate { }, delegate { });
            Check(Hash(File.ReadAllBytes(backupPath)) == backupHash && signature == (string)Call("BackupSignature", state), "repair preserves initial backup bytes and original snapshot signature");
            object saved = Call("ReadXml", statePath);
            Check((string)stateType.GetField("Chrome").GetValue(saved) == "new" && (string)stateType.GetField("Phase").GetValue(saved) == "Active", "successful repair persists Chrome and Active phase");
            Check(((List<Installation.ValueSnapshot>)stateType.GetField("Values").GetValue(saved)).Count == 5, "repair preserves five-value XML schema");
        }

        private sealed class MigrationFixture
        {
            public string Directory, Source, Sid, OriginalHash, StubHash;
            public readonly Dictionary<string, string> Hashes = new Dictionary<string, string>();
        }

        private static MigrationFixture CreateMigration(string label, string phase)
        {
            string parent = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "migration-" + label + "-" + Guid.NewGuid().ToString("N"));
            MigrationFixture fixture = new MigrationFixture
            {
                Directory = Path.Combine(parent, "Installed"), Source = Path.Combine(parent, "new.exe"),
                Sid = "S-1-5-21-1-2-3-4", OriginalHash = Hash(new byte[] { 1, 2, 3, 4 }), StubHash = Hash(new byte[] { 9, 8, 7 })
            };
            Directory.CreateDirectory(fixture.Directory);
            File.WriteAllBytes(fixture.Source, new byte[] { 5, 6, 7, 8, 9 });
            File.WriteAllBytes(Path.Combine(fixture.Directory, "SearchToChrome.exe"), new byte[] { 1, 2, 3, 4 });
            File.WriteAllBytes(Path.Combine(fixture.Directory, "ie_to_edge_stub.exe"), new byte[] { 9, 8, 7 });
            Type stateType = typeof(Installation).GetNestedType("State", BindingFlags.NonPublic);
            object state = Activator.CreateInstance(stateType, true);
            List<Installation.ValueSnapshot> values = (List<Installation.ValueSnapshot>)Call("Targets", fixture.Sid);
            values[0].Existed = true; values[0].Kind = RegistryValueKind.ExpandString;
            values[0].Data = Installation.Encode(RegistryValueKind.ExpandString, "%USERPROFILE%\\original.exe \"%1\"");
            foreach (KeyValuePair<string, object> item in new Dictionary<string, object>
            {
                { "Id", Guid.NewGuid().ToString("D") }, { "Sid", fixture.Sid }, { "Chrome", @"C:\Original\chrome.exe" },
                { "BinaryHash", fixture.OriginalHash }, { "StubHash", fixture.StubHash }, { "Phase", "Preparing" },
                { "Values", values }, { "ExistingFilters", new List<string> { "unrelated-original-filter" } }
            }) stateType.GetField(item.Key).SetValue(state, item.Value);
            Call("SaveXml", state, Path.Combine(fixture.Directory, "backup.xml"), false);
            stateType.GetField("Phase").SetValue(state, phase); stateType.GetField("Chrome").SetValue(state, @"C:\Saved\chrome.exe");
            stateType.GetField("Error").SetValue(state, "preserve state details & <history>");
            Call("SaveXml", state, Path.Combine(fixture.Directory, "state.xml"), true);
            foreach (string name in new string[] { "SearchToChrome.exe", "ie_to_edge_stub.exe", "state.xml", "backup.xml" })
                fixture.Hashes.Add(name, Hash(File.ReadAllBytes(Path.Combine(fixture.Directory, name))));
            return fixture;
        }

        private static string Migrate(MigrationFixture fixture, Action<int> beforeReplace)
        {
            return Installation.UpgradeFiles(fixture.Directory, fixture.Source, fixture.StubHash, fixture.Sid,
                fixture.OriginalHash, delegate { }, beforeReplace);
        }

        private static bool OriginalFilesMatch(MigrationFixture fixture)
        {
            foreach (KeyValuePair<string, string> item in fixture.Hashes)
                if (Hash(File.ReadAllBytes(Path.Combine(fixture.Directory, item.Key))) != item.Value) return false;
            return true;
        }

        private static XmlDocument ReadTestXml(string path)
        { XmlDocument doc = new XmlDocument(); doc.XmlResolver = null; doc.Load(path); return doc; }

        private static void TestMigration()
        {
            MigrationFixture fixture = CreateMigration("active", "Active");
            int registryGuards = 0;
            string migration = Installation.UpgradeFiles(fixture.Directory, fixture.Source, fixture.StubHash, fixture.Sid,
                fixture.OriginalHash, delegate { registryGuards++; }, null);
            string nextHash = Hash(File.ReadAllBytes(fixture.Source));
            Check(registryGuards == 2 && Hash(File.ReadAllBytes(Path.Combine(fixture.Directory, "SearchToChrome.exe"))) == nextHash, "migration guards ownership and installs new executable");
            Check(Directory.GetFiles(fixture.Directory).Length == 4 && Directory.GetDirectories(fixture.Directory).Length == 0, "migration retains strict four-file installation layout");
            Check(Hash(File.ReadAllBytes(Path.Combine(fixture.Directory, "ie_to_edge_stub.exe"))) == fixture.StubHash, "migration leaves installed URL stub unchanged");
            foreach (KeyValuePair<string, string> item in fixture.Hashes)
                Check(Hash(File.ReadAllBytes(Path.Combine(migration, "original", item.Key))) == item.Value, "migration retains byte-exact original " + item.Key);
            foreach (string name in new string[] { "state.xml", "backup.xml" })
            {
                XmlDocument before = ReadTestXml(Path.Combine(migration, "original", name)), after = ReadTestXml(Path.Combine(fixture.Directory, name));
                Check(after.DocumentElement.GetAttribute("BinaryHash") == nextHash, "migration updates executable fingerprint in " + name);
                after.DocumentElement.SetAttribute("BinaryHash", before.DocumentElement.GetAttribute("BinaryHash"));
                Check(after.DocumentElement.OuterXml == before.DocumentElement.OuterXml, "migration preserves every other XML field in " + name);
            }
            Check(Directory.GetFiles(Path.Combine(migration, "staged")).Length == 3, "migration retains verified stages outside installation");
            registryGuards = 0;
            string noChange = Installation.UpgradeFiles(fixture.Directory, fixture.Source, fixture.StubHash, fixture.Sid,
                fixture.OriginalHash, delegate { registryGuards++; }, null);
            Check(noChange == null && registryGuards == 1 && Directory.GetDirectories(Path.GetDirectoryName(fixture.Directory), "Installed-migration-*").Length == 1, "same-version apply verifies ownership without another migration");
            fixture = CreateMigration("restored", "Restored"); Migrate(fixture, null);
            Check(ReadTestXml(Path.Combine(fixture.Directory, "state.xml")).DocumentElement.GetAttribute("Phase") == "Restored", "migration preserves Restored intent for subsequent Connect");
            File.Delete(Path.Combine(fixture.Directory, "SearchToChrome.exe")); File.Delete(Path.Combine(fixture.Directory, "ie_to_edge_stub.exe"));
            Check(Migrate(fixture, null) == null && Directory.GetFiles(fixture.Directory).Length == 2, "same-version Restored no-op permits Apply to recreate missing owned assets");
        }

        private static void TestMigrationRollback()
        {
            MigrationFixture fixture = CreateMigration("second-failure", "Active"); bool refused = false;
            try { Migrate(fixture, delegate(int index) { if (index == 1) throw new IOException("simulated second replacement failure"); }); }
            catch (InvalidOperationException ex) { refused = ex.Message.Contains("이전 파일로 되돌렸습니다"); }
            Check(refused && OriginalFilesMatch(fixture), "second replacement failure restores all original file hashes");

            fixture = CreateMigration("third-locked", "Active"); FileStream held = null; refused = false;
            try
            {
                Migrate(fixture, delegate(int index)
                { if (index == 2) held = new FileStream(Path.Combine(fixture.Directory, "backup.xml"), FileMode.Open, FileAccess.Read, FileShare.Read); });
            }
            catch (InvalidOperationException ex) { refused = ex.Message.Contains("이전 파일로 되돌렸습니다"); }
            finally { if (held != null) held.Dispose(); }
            Check(refused && OriginalFilesMatch(fixture), "actual third-file sharing failure rolls back two committed replacements");
            string[] preserved = Directory.GetDirectories(Path.GetDirectoryName(fixture.Directory), "Installed-migration-*");
            Check(preserved.Length == 1 && Directory.GetFiles(Path.Combine(preserved[0], "original")).Length == 4, "failed migration retains complete recovery backup");

            fixture = CreateMigration("foreign-during-commit", "Active"); refused = false;
            byte[] foreign = new byte[] { 88, 99, 77 };
            try { Migrate(fixture, delegate(int index) { if (index == 2) File.WriteAllBytes(Path.Combine(fixture.Directory, "SearchToChrome.exe"), foreign); }); }
            catch (InvalidOperationException ex) { refused = ex.Message.Contains("이전 파일 복구를 완료하지 못했습니다"); }
            Check(refused && Hash(File.ReadAllBytes(Path.Combine(fixture.Directory, "SearchToChrome.exe"))) == Hash(foreign), "foreign replacement is preserved and incomplete rollback clearly reported");
            Check(Hash(File.ReadAllBytes(Path.Combine(fixture.Directory, "state.xml"))) == fixture.Hashes["state.xml"], "incomplete rollback still restores other committed owned file");

            fixture = CreateMigration("in-use", "Active"); refused = false;
            using (FileStream inUse = new FileStream(Path.Combine(fixture.Directory, "SearchToChrome.exe"), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                try { Migrate(fixture, null); } catch (InvalidOperationException ex) { refused = ex.Message.Contains("실행 중인 이전 CE Switch"); }
            }
            Check(refused && OriginalFilesMatch(fixture) && Directory.GetDirectories(Path.GetDirectoryName(fixture.Directory), "Installed-migration-*").Length == 0, "in-use executable blocks before staging without terminating any process");
        }

        private static void TestMigrationRejection()
        {
            MigrationFixture fixture = CreateMigration("unsupported", "Active"); bool refused = false;
            try { Installation.UpgradeFiles(fixture.Directory, fixture.Source, fixture.StubHash, fixture.Sid, new string('F', 64), delegate { }, null); }
            catch (InvalidOperationException) { refused = true; }
            Check(refused && OriginalFilesMatch(fixture), "unsupported predecessor fingerprint refuses migration");
            fixture = CreateMigration("different-stub", "Active"); refused = false;
            try { Installation.UpgradeFiles(fixture.Directory, fixture.Source, new string('E', 64), fixture.Sid, fixture.OriginalHash, delegate { }, null); }
            catch (InvalidOperationException) { refused = true; }
            Check(refused && OriginalFilesMatch(fixture), "different embedded URL stub refuses migration");
            fixture = CreateMigration("different-sid", "Active"); refused = false;
            try { Installation.UpgradeFiles(fixture.Directory, fixture.Source, fixture.StubHash, "S-1-5-21-4-3-2-1", fixture.OriginalHash, delegate { }, null); }
            catch (InvalidOperationException) { refused = true; }
            Check(refused && OriginalFilesMatch(fixture), "different Windows user refuses migration");
            fixture = CreateMigration("unknown-file", "Active"); File.WriteAllText(Path.Combine(fixture.Directory, "foreign.txt"), "keep"); refused = false;
            try { Migrate(fixture, null); } catch (InvalidOperationException) { refused = true; }
            Check(refused && OriginalFilesMatch(fixture) && File.ReadAllText(Path.Combine(fixture.Directory, "foreign.txt")) == "keep", "unknown installed file refuses migration without deleting it");
            fixture = CreateMigration("malformed", "Active"); File.WriteAllText(Path.Combine(fixture.Directory, "state.xml"), "<broken"); refused = false;
            try { Migrate(fixture, null); } catch (XmlException) { refused = true; }
            Check(refused && Hash(File.ReadAllBytes(Path.Combine(fixture.Directory, "SearchToChrome.exe"))) == fixture.OriginalHash, "malformed state refuses migration before binary replacement");
            fixture = CreateMigration("inconsistent", "Active");
            XmlDocument backup = ReadTestXml(Path.Combine(fixture.Directory, "backup.xml")); backup.DocumentElement.SetAttribute("Id", Guid.NewGuid().ToString("D")); backup.Save(Path.Combine(fixture.Directory, "backup.xml")); refused = false;
            try { Migrate(fixture, null); } catch (InvalidOperationException) { refused = true; }
            Check(refused && Hash(File.ReadAllBytes(Path.Combine(fixture.Directory, "SearchToChrome.exe"))) == fixture.OriginalHash, "inconsistent initial backup refuses migration");
            fixture = CreateMigration("changed-binary", "Active"); File.WriteAllBytes(Path.Combine(fixture.Directory, "SearchToChrome.exe"), new byte[] { 42, 43 }); refused = false;
            try { Migrate(fixture, null); } catch (InvalidOperationException) { refused = true; }
            Check(refused && Hash(File.ReadAllBytes(Path.Combine(fixture.Directory, "SearchToChrome.exe"))) == Hash(new byte[] { 42, 43 }), "foreign installed executable is preserved");
            fixture = CreateMigration("incomplete", "Applying"); refused = false;
            try { Migrate(fixture, null); } catch (InvalidOperationException) { refused = true; }
            Check(refused && OriginalFilesMatch(fixture), "unfinished installation requires recovery before migration");
            fixture = CreateMigration("registry-ownership", "Active"); refused = false;
            try { Installation.UpgradeFiles(fixture.Directory, fixture.Source, fixture.StubHash, fixture.Sid, fixture.OriginalHash, delegate { throw new InvalidOperationException("IFEO ownership changed"); }, null); }
            catch (InvalidOperationException) { refused = true; }
            Check(refused && OriginalFilesMatch(fixture), "registry ownership failure blocks migration before changes");
            fixture = CreateMigration("missing-predecessor-asset", "Restored"); File.Delete(Path.Combine(fixture.Directory, "ie_to_edge_stub.exe")); refused = false;
            try { Migrate(fixture, null); } catch (InvalidOperationException) { refused = true; }
            Check(refused && Hash(File.ReadAllBytes(Path.Combine(fixture.Directory, "SearchToChrome.exe"))) == fixture.OriginalHash, "predecessor migration still requires all four verified original files");
        }
        private static object Call(string name, params object[] arguments)
        {
            try { return typeof(Installation).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, arguments); }
            catch (TargetInvocationException ex) { throw ex.InnerException; }
        }
        private static void TestXml()
        {
            string directory = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            string path = Path.Combine(directory, "snapshot-test.xml");
            string sid; using (WindowsIdentity identity = WindowsIdentity.GetCurrent()) sid = identity.User.Value;
            object state = Call("CaptureState", sid, @"C:\Chrome\chrome.exe", new string('A', 64), new string('B', 64));
            Call("SaveXml", state, path, true);
            object decoded = Call("ReadXml", path);
            Call("ValidateState", decoded, sid);
            Check((string)Call("BackupSignature", state) == (string)Call("BackupSignature", decoded), "XML backup preserves snapshots and created key list");
            File.WriteAllText(path + ".writing", "foreign temporary file");
            bool refused = false; try { Call("SaveXml", state, path, true); } catch (IOException) { refused = true; }
            Check(refused, "unknown temporary file blocks save");
            Check(File.ReadAllText(path + ".writing") == "foreign temporary file", "unknown temporary file is never deleted");
            File.Delete(path + ".writing");
        }

        private static string Hash(byte[] bytes)
        { using (SHA256 hash = SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", ""); }

        private static void TestMissingAssets()
        {
            string directory = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "asset-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            string source = Path.Combine(directory, "source.exe"), installed = Path.Combine(directory, "owned.exe"), stubPath = Path.Combine(directory, "owned-stub.exe");
            byte[] binary = new byte[] { 0x4d, 0x5a, 1, 2 }, stub = new byte[] { 0x4d, 0x5a, 3, 4 };
            File.WriteAllBytes(source, binary);
            Installation.VerifyOwnedAsset(installed, Hash(binary), true);
            Check(!File.Exists(installed), "restored preflight allows a missing owned file without writing");
            bool refused = false;
            try { Installation.VerifyOwnedAsset(installed, Hash(binary), false); } catch (InvalidOperationException) { refused = true; }
            Check(refused, "active preflight still rejects a missing owned file");
            Installation.RecreateMissingAssets(source, installed, stub, stubPath);
            Check(Hash(File.ReadAllBytes(installed)) == Hash(binary) && Hash(File.ReadAllBytes(stubPath)) == Hash(stub), "same-version missing files recreated");
            Installation.VerifyOwnedAsset(installed, Hash(binary), true);
            Installation.VerifyOwnedAsset(stubPath, Hash(stub), true);
            Check(true, "restored preflight accepts existing matching files");
            File.Delete(stubPath);
            Installation.RecreateMissingAssets(source, installed, stub, stubPath);
            Check(Hash(File.ReadAllBytes(installed)) == Hash(binary) && Hash(File.ReadAllBytes(stubPath)) == Hash(stub), "one missing asset recreated while matching asset preserved");
            byte[] external = new byte[] { 8, 9, 10 };
            File.WriteAllBytes(installed, external);
            refused = false;
            try { Installation.VerifyOwnedAsset(installed, Hash(binary), true); } catch (InvalidOperationException) { refused = true; }
            Check(refused, "restored preflight rejects an existing different file");
            Installation.RecreateMissingAssets(source, installed, stub, stubPath);
            Check(Hash(File.ReadAllBytes(installed)) == Hash(external), "recreation never overwrites an existing different file");
            string directoryAsFile = Path.Combine(directory, "not-a-file.exe"); Directory.CreateDirectory(directoryAsFile);
            refused = false;
            try { Installation.VerifyOwnedAsset(directoryAsFile, Hash(binary), true); } catch (InvalidOperationException) { refused = true; }
            Check(refused, "restored preflight rejects a directory at the asset path");
        }
    }
}
