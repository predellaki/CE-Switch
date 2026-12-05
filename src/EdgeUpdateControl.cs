using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.Principal;
using System.Threading;
using System.Xml;
using Microsoft.Win32;
using DISPPARAMS = System.Runtime.InteropServices.ComTypes.DISPPARAMS;
using EXCEPINFO = System.Runtime.InteropServices.ComTypes.EXCEPINFO;

namespace SearchToChrome
{
    internal sealed class UpdateBlockStatus
    {
        public bool Blocked, CanRestore;
        public string Message, ReadError;
    }

    internal static class EdgeUpdateControl
    {
        internal const string PolicyPath = @"SOFTWARE\Policies\Microsoft\EdgeUpdate";
        internal const string DevPath = @"SOFTWARE\Microsoft\EdgeUpdateDev";
        internal const string EdgeId = "{56EB18F8-B008-4CBD-B6D2-8C97FE7E9062}";
        internal const string WebViewId = "{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
        internal const string EdgeValue = "Update" + EdgeId;
        internal const string DomainValue = "IsEnrolledToDomain";
        internal const string EcsValue = "UpdaterExperimentationAndConfigurationServiceControl";
        private const string StatePath = @"Software\TaskbarWebSearch\UpdateBlock";
        private const int MaximumStateLength = 1024 * 1024;
        private const int VerifyAttempts = 18;

        internal sealed class EffectivePolicy
        {
            public uint Edge, WebView2, CheckPeriod;
            public bool Ecs;
        }

        // Production and isolated tests run the same transaction and validation code.
        internal interface IBackend
        {
            string CurrentSid { get; }
            bool IsAdministrator { get; }
            IDisposable EnterOperation();
            RegistryKey OpenHive(string hive);
            void WriteDesired(RegistryKey hive, Installation.ValueSnapshot value);
            void RestoreValue(RegistryKey hive, Installation.ValueSnapshot value);
            string ReadState();
            void WriteState(string expected, string value);
            EffectivePolicy ReadEffective();
            void WaitForPolicy();
        }

        private sealed class CreatedKey { public string Hive, Path; }
        private sealed class State
        {
            public string Id, Sid, Phase, Error, Persisted;
            public bool ManageDomain, ManageEcs;
            public EffectivePolicy Original;
            public List<Installation.ValueSnapshot> Values = new List<Installation.ValueSnapshot>();
            public List<CreatedKey> Keys = new List<CreatedKey>();
        }
        private sealed class Mutation
        {
            public Installation.ValueSnapshot Before, After;
            public bool AfterDesired;
        }

        public static UpdateBlockStatus GetStatus(string sid) { return GetStatus(sid, new WindowsBackend()); }
        public static void Apply(string sid, bool blocked) { Apply(sid, blocked, new WindowsBackend()); }
        public static void Restore(string sid) { Restore(sid, new WindowsBackend()); }

        internal static UpdateBlockStatus GetStatus(string sid, IBackend backend)
        {
            State s = null;
            try
            {
                ValidateUser(sid, backend);
                s = Load(sid, backend);
                if (s == null || s.Phase == "Restored")
                    return Status(false, false, Text("현재: Edge 업데이트 원래 설정", "Current: original Edge update settings."), null);
                if (s.Phase != "Active")
                    throw new InvalidOperationException(Text("Edge 업데이트 설정 작업이 끝나지 않았습니다. 원래대로 복구를 다시 실행해 주세요.",
                        "The Edge update operation is incomplete. Run Restore original again.") + Detail(s.Error));
                // Active is committed only after a fresh effective-policy verification.
                // UI polling checks its registry ownership without starting a COM server.
                VerifyValues(s, backend, true);
                return Status(true, true, Text("현재: Edge 자동·수동 업데이트 차단", "Current: Edge automatic and manual updates blocked."), null);
            }
            catch (Exception ex)
            {
                string error = AppText.Translate(ex.Message);
                return Status(false, s != null && s.Phase != "Restored",
                    Text("Edge 업데이트 상태 확인 필요: ", "Edge update status needs attention: ") + error, error);
            }
        }

        internal static void Apply(string sid, bool blocked, IBackend backend)
        {
            if (!blocked) { Restore(sid, backend); return; }
            ValidateUser(sid, backend); RequireAdministrator(backend);
            using (backend.EnterOperation())
            {
                State s = Load(sid, backend);
                bool fresh = s == null || s.Phase == "Restored";
                if (!fresh && s.Phase != "Active")
                    throw new InvalidOperationException(Text("이전 Edge 업데이트 설정을 먼저 원래대로 복구해 주세요.",
                        "Restore the previous Edge update operation before applying another block."));
                EffectivePolicy beforePolicy = ReadEffective(backend);
                if (fresh)
                {
                    string previous = s == null ? null : s.Persisted;
                    s = Capture(sid, beforePolicy, backend); s.Persisted = previous;
                    VerifyValues(s, backend, false);
                    Persist(s, backend); // Original snapshot is durable before any machine write.
                }
                else Preflight(s, backend);

                string previousPhase = fresh ? "Restored" : s.Phase;
                bool previousHealthy = !fresh && ValuesMatch(s, backend, true);
                List<Installation.ValueSnapshot> beforeValues = CaptureCurrent(s, backend);
                List<CreatedKey> operationKeys = CaptureMissingKeys(s.Values, backend);
                List<Mutation> mutations = new List<Mutation>();
                try
                {
                    s.Phase = "Applying"; s.Error = null; Persist(s, backend);
                    ApplyValue(s.Values[0], backend, mutations);
                    if (fresh)
                    {
                        // Observe enforcement first. A managed updater needs no enrollment override.
                        EffectivePolicy first = ReadEffective(backend);
                        if (first.Edge != 0)
                        {
                            s.ManageDomain = true;
                            s.ManageEcs = !s.Values[2].Existed && s.Original.Ecs;
                            Persist(s, backend); // Recovery knows the optional writes before they occur.
                        }
                    }
                    // Preserve the old ECS default before changing the updater's managed status.
                    if (s.ManageEcs) ApplyValue(s.Values[2], backend, mutations);
                    if (s.ManageDomain) ApplyValue(s.Values[1], backend, mutations);
                    VerifyEffective(s, backend, true);
                    s.Phase = "Active"; s.Error = null; Persist(s, backend);
                }
                catch (Exception failure)
                {
                    Rollback(s, backend, mutations, operationKeys, beforeValues, beforePolicy,
                        previousPhase, previousHealthy, failure);
                }
            }
        }

        internal static void Restore(string sid, IBackend backend)
        {
            ValidateUser(sid, backend); RequireAdministrator(backend);
            using (backend.EnterOperation())
            {
                State s = Load(sid, backend);
                if (s == null || s.Phase == "Restored") return;
                Preflight(s, backend);
                EffectivePolicy beforePolicy = ReadEffective(backend);
                List<Installation.ValueSnapshot> beforeValues = CaptureCurrent(s, backend);
                string previousPhase = s.Phase;
                bool previousHealthy = previousPhase == "Active" && ValuesMatch(s, backend, true);
                List<Mutation> mutations = new List<Mutation>();
                try
                {
                    s.Phase = "Restoring"; s.Error = null; Persist(s, backend);
                    // Disable the enrollment override before removing its ECS preservation value.
                    if (s.ManageDomain) RestoreValue(s.Values[1], backend, mutations);
                    if (s.ManageEcs) RestoreValue(s.Values[2], backend, mutations);
                    RestoreValue(s.Values[0], backend, mutations);
                    RemoveEmptyKeys(s.Keys, backend);
                    VerifyEffective(s, backend, false);
                    s.Phase = "Restored"; s.Error = null; Persist(s, backend);
                }
                catch (Exception failure)
                {
                    Rollback(s, backend, mutations, new List<CreatedKey>(), beforeValues, beforePolicy,
                        previousPhase, previousHealthy, failure);
                }
            }
        }

        private static void ApplyValue(Installation.ValueSnapshot original, IBackend backend, List<Mutation> mutations)
        {
            using (RegistryKey hive = backend.OpenHive(original.Hive))
            {
                if (Installation.Matches(hive, original, true)) return;
                if (!Installation.Matches(hive, original, false)) throw Changed();
                Installation.ValueSnapshot before = Installation.CaptureValue(hive, original.Path, original.Name,
                    Installation.Decode(original.DesiredKind, original.DesiredData), original.DesiredKind);
                before.Hive = original.Hive;
                if (before.Existed != original.Existed || (before.Existed && (before.Kind != original.Kind || before.Data != original.Data))) throw Changed();
                // Record the attempt before SetValue: Flush or readback may fail after a write.
                mutations.Add(new Mutation { Before = before, After = original, AfterDesired = true });
                backend.WriteDesired(hive, before);
            }
        }

        private static void RestoreValue(Installation.ValueSnapshot original, IBackend backend, List<Mutation> mutations)
        {
            using (RegistryKey hive = backend.OpenHive(original.Hive))
            {
                if (Installation.Matches(hive, original, false)) return;
                if (!Installation.Matches(hive, original, true)) throw Changed();
                Installation.ValueSnapshot before = Installation.CaptureValue(hive, original.Path, original.Name,
                    Installation.Decode(original.DesiredKind, original.DesiredData), original.DesiredKind);
                before.Hive = original.Hive;
                if (!before.Existed || before.Kind != original.DesiredKind || before.Data != original.DesiredData) throw Changed();
                mutations.Add(new Mutation { Before = before, After = original, AfterDesired = false });
                backend.RestoreValue(hive, original);
            }
        }

        private static void Undo(Mutation m, IBackend backend)
        {
            using (RegistryKey hive = backend.OpenHive(m.Before.Hive))
            {
                if (Installation.Matches(hive, m.Before, false)) return;
                if (!Installation.Matches(hive, m.After, m.AfterDesired)) throw Changed();
                if (!m.Before.Existed)
                {
                    backend.RestoreValue(hive, m.Before);
                    return;
                }
                Installation.ValueSnapshot reverse = new Installation.ValueSnapshot {
                    Hive = m.Before.Hive, Path = m.Before.Path, Name = m.Before.Name,
                    Existed = m.AfterDesired || m.After.Existed,
                    Kind = m.AfterDesired ? m.After.DesiredKind : m.After.Kind,
                    Data = m.AfterDesired ? m.After.DesiredData : m.After.Data,
                    DesiredKind = m.Before.Kind, DesiredData = m.Before.Data
                };
                backend.WriteDesired(hive, reverse);
            }
        }

        private static void Rollback(State s, IBackend backend, List<Mutation> mutations,
            List<CreatedKey> operationKeys, List<Installation.ValueSnapshot> beforeValues,
            EffectivePolicy beforePolicy, string previousPhase, bool previousHealthy, Exception failure)
        {
            List<string> errors = new List<string>();
            for (int i = mutations.Count - 1; i >= 0; i--)
                try { Undo(mutations[i], backend); } catch (Exception ex) { errors.Add(AppText.Translate(ex.Message)); }
            try { RemoveEmptyKeys(operationKeys, backend); } catch (Exception ex) { errors.Add(AppText.Translate(ex.Message)); }
            try
            {
                foreach (Installation.ValueSnapshot v in beforeValues)
                    using (RegistryKey hive = backend.OpenHive(v.Hive))
                        if (!Installation.Matches(hive, v, false)) throw Changed();
                VerifyPolicy(beforePolicy, backend, null);
            }
            catch (Exception ex) { errors.Add(AppText.Translate(ex.Message)); }
            s.Phase = errors.Count == 0 && previousPhase == "Restored" ? "Restored" :
                errors.Count == 0 && previousHealthy ? "Active" : "RecoveryRequired";
            s.Error = AppText.Translate(failure.Message);
            if (errors.Count != 0) s.Error += " / " + String.Join(" / ", errors.ToArray());
            try { Persist(s, backend); }
            catch (Exception ex)
            {
                errors.Add(AppText.Translate(ex.Message)); s.Phase = "RecoveryRequired";
                s.Error += " / " + AppText.Translate(ex.Message);
                try { Persist(s, backend); } catch { }
            }
            if (errors.Count != 0 || s.Phase == "RecoveryRequired")
                throw new InvalidOperationException(Text(
                    "Edge 업데이트 설정을 완료하지 못했고 복구가 남아 있습니다. 최초 백업은 보존했습니다. 원래대로 복구를 다시 실행해 주세요. ",
                    "The Edge update operation failed and recovery is incomplete. The original backup is preserved. Run Restore original again. ") + s.Error, failure);
            throw new InvalidOperationException(Text(
                "Edge 업데이트 설정을 완료하지 못해 이번 변경을 이전 상태로 되돌렸습니다. ",
                "The Edge update operation failed. Changes from this operation were rolled back. ") + s.Error, failure);
        }

        private static void Preflight(State s, IBackend backend)
        {
            for (int i = 0; i < s.Values.Count; i++)
                using (RegistryKey hive = backend.OpenHive(s.Values[i].Hive))
                    if (!Installation.Matches(hive, s.Values[i], false) &&
                        (!Managed(s, i) || !Installation.Matches(hive, s.Values[i], true))) throw Changed();
        }
        private static bool Managed(State s, int index) { return index == 0 || (index == 1 ? s.ManageDomain : s.ManageEcs); }
        private static bool ValuesMatch(State s, IBackend backend, bool blocked)
        {
            for (int i = 0; i < s.Values.Count; i++)
                using (RegistryKey hive = backend.OpenHive(s.Values[i].Hive))
                    if (!Installation.Matches(hive, s.Values[i], blocked && Managed(s, i))) return false;
            return true;
        }
        private static void VerifyValues(State s, IBackend backend, bool blocked)
        { if (!ValuesMatch(s, backend, blocked)) throw Changed(); }
        private static void VerifyEffective(State s, IBackend backend, bool blocked)
        {
            EffectivePolicy expected = new EffectivePolicy { Edge = blocked ? 0 : s.Original.Edge,
                WebView2 = s.Original.WebView2, CheckPeriod = s.Original.CheckPeriod, Ecs = s.Original.Ecs };
            VerifyPolicy(expected, backend, delegate { VerifyValues(s, backend, blocked); });
        }
        private static void VerifyPolicy(EffectivePolicy expected, IBackend backend, Action verifyValues)
        {
            Exception last = null;
            for (int i = 0; i < VerifyAttempts; i++)
            {
                if (verifyValues != null) verifyValues();
                try
                {
                    EffectivePolicy actual = ReadEffective(backend);
                    if (SamePolicy(actual, expected)) { if (verifyValues != null) verifyValues(); return; }
                    last = new InvalidOperationException(Text(
                        "Edge, WebView2, 검사 주기 또는 공유 설정 서비스의 실제 업데이트 정책이 예상과 다릅니다.",
                        "Effective policy for Edge, WebView2, the check interval, or the shared configuration service differs from the expected state."));
                }
                catch (Exception ex) { last = ex; }
                if (i + 1 < VerifyAttempts) backend.WaitForPolicy();
            }
            throw new InvalidOperationException(Text("실제 Edge 업데이트 정책을 확인하지 못했습니다. ",
                "The effective Edge update policy could not be verified. ") + AppText.Translate(last.Message), last);
        }
        private static EffectivePolicy ReadEffective(IBackend backend)
        {
            EffectivePolicy p = backend.ReadEffective();
            if (p == null || p.Edge > 3 || p.WebView2 > 3) throw InvalidState();
            return p;
        }
        private static bool SamePolicy(EffectivePolicy a, EffectivePolicy b)
        { return a.Edge == b.Edge && a.WebView2 == b.WebView2 && a.CheckPeriod == b.CheckPeriod && a.Ecs == b.Ecs; }

        private static List<Installation.ValueSnapshot> Targets()
        {
            return new List<Installation.ValueSnapshot> {
                Target("HKLM64", PolicyPath, EdgeValue, 0),
                Target("HKLM32", DevPath, DomainValue, 1),
                Target("HKLM64", PolicyPath, EcsValue, 1)
            };
        }
        private static Installation.ValueSnapshot Target(string hive, string path, string name, int desired)
        { return new Installation.ValueSnapshot { Hive = hive, Path = path, Name = name,
            DesiredKind = RegistryValueKind.DWord, DesiredData = Installation.Encode(RegistryValueKind.DWord, desired) }; }
        private static State Capture(string sid, EffectivePolicy original, IBackend backend)
        {
            State s = new State { Id = Guid.NewGuid().ToString("D"), Sid = sid, Phase = "Preparing", Original = original };
            s.Values = CaptureValues(Targets(), backend); s.Keys = CaptureMissingKeys(s.Values, backend); return s;
        }
        private static List<Installation.ValueSnapshot> CaptureCurrent(State s, IBackend backend)
        { return CaptureValues(s.Values, backend); }
        private static List<Installation.ValueSnapshot> CaptureValues(IList<Installation.ValueSnapshot> targets, IBackend backend)
        {
            List<Installation.ValueSnapshot> values = new List<Installation.ValueSnapshot>();
            foreach (Installation.ValueSnapshot t in targets)
                using (RegistryKey hive = backend.OpenHive(t.Hive))
                {
                    Installation.ValueSnapshot v = Installation.CaptureValue(hive, t.Path, t.Name,
                        Installation.Decode(t.DesiredKind, t.DesiredData), t.DesiredKind);
                    v.Hive = t.Hive; values.Add(v);
                }
            return values;
        }
        private static List<CreatedKey> CaptureMissingKeys(IList<Installation.ValueSnapshot> values, IBackend backend)
        {
            List<CreatedKey> keys = new List<CreatedKey>();
            foreach (Installation.ValueSnapshot v in values)
                using (RegistryKey hive = backend.OpenHive(v.Hive))
                {
                    string path = "";
                    foreach (string part in v.Path.Split('\\'))
                    {
                        path = path.Length == 0 ? part : path + "\\" + part;
                        string candidate = path;
                        using (RegistryKey key = hive.OpenSubKey(path))
                            if (key == null && !keys.Exists(delegate(CreatedKey k) { return k.Hive == v.Hive && k.Path == candidate; }))
                                keys.Add(new CreatedKey { Hive = v.Hive, Path = path });
                    }
                }
            return keys;
        }
        private static void RemoveEmptyKeys(List<CreatedKey> keys, IBackend backend)
        {
            List<CreatedKey> ordered = new List<CreatedKey>(keys);
            ordered.Sort(delegate(CreatedKey a, CreatedKey b) { return b.Path.Length.CompareTo(a.Path.Length); });
            foreach (CreatedKey k in ordered)
                using (RegistryKey hive = backend.OpenHive(k.Hive))
                {
                    bool empty;
                    using (RegistryKey key = hive.OpenSubKey(k.Path)) empty = key != null && key.ValueCount == 0 && key.SubKeyCount == 0;
                    if (empty) hive.DeleteSubKey(k.Path, false); // Never recursive; foreign content stays intact.
                }
        }

        private static void Persist(State s, IBackend backend)
        {
            string xml = Serialize(s);
            // Validate our output with the same strict reader used by elevated operations.
            Parse(xml, s.Sid);
            try { backend.WriteState(s.Persisted, xml); s.Persisted = xml; }
            catch
            {
                // A durable SetValue can succeed before Flush/readback reports a failure.
                try { if (backend.ReadState() == xml) s.Persisted = xml; } catch { }
                throw;
            }
        }
        private static State Load(string sid, IBackend backend)
        { string xml = backend.ReadState(); return xml == null ? null : Parse(xml, sid); }
        private static string Serialize(State s)
        {
            XmlDocument d = new XmlDocument(); XmlElement r = d.CreateElement("EdgeUpdateBlock"); d.AppendChild(r);
            r.SetAttribute("Version", "1"); r.SetAttribute("Id", s.Id); r.SetAttribute("Sid", s.Sid); r.SetAttribute("Phase", s.Phase);
            r.SetAttribute("Error", s.Error ?? ""); r.SetAttribute("ManageDomain", Bit(s.ManageDomain)); r.SetAttribute("ManageEcs", Bit(s.ManageEcs));
            r.SetAttribute("Edge", Number(s.Original.Edge)); r.SetAttribute("WebView2", Number(s.Original.WebView2));
            r.SetAttribute("CheckPeriod", Number(s.Original.CheckPeriod)); r.SetAttribute("Ecs", Bit(s.Original.Ecs));
            foreach (Installation.ValueSnapshot v in s.Values)
            {
                XmlElement e = d.CreateElement("Value"); r.AppendChild(e);
                e.SetAttribute("Hive", v.Hive); e.SetAttribute("Path", v.Path); e.SetAttribute("Name", v.Name);
                e.SetAttribute("Existed", Bit(v.Existed)); e.SetAttribute("Kind", ((int)v.Kind).ToString(CultureInfo.InvariantCulture)); e.SetAttribute("Data", v.Data ?? "");
                e.SetAttribute("DesiredKind", ((int)v.DesiredKind).ToString(CultureInfo.InvariantCulture)); e.SetAttribute("DesiredData", v.DesiredData);
            }
            foreach (CreatedKey key in s.Keys)
            { XmlElement e = d.CreateElement("CreatedKey"); r.AppendChild(e); e.SetAttribute("Hive", key.Hive); e.SetAttribute("Path", key.Path); }
            return d.OuterXml;
        }
        private static State Parse(string xml, string sid)
        {
            if (xml.Length > MaximumStateLength) throw InvalidState();
            XmlDocument d = new XmlDocument(); d.XmlResolver = null;
            using (StringReader text = new StringReader(xml))
            using (XmlReader reader = XmlReader.Create(text, new XmlReaderSettings {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaximumStateLength })) d.Load(reader);
            XmlElement r = d.DocumentElement;
            if (r == null || r.Name != "EdgeUpdateBlock") throw InvalidState();
            Attributes(r, "Version", "Id", "Sid", "Phase", "Error", "ManageDomain", "ManageEcs", "Edge", "WebView2", "CheckPeriod", "Ecs");
            Guid id;
            if (r.GetAttribute("Version") != "1" || !Guid.TryParseExact(r.GetAttribute("Id"), "D", out id) || r.GetAttribute("Sid") != sid) throw InvalidState();
            State s = new State { Id = id.ToString("D"), Sid = sid, Phase = r.GetAttribute("Phase"), Error = r.GetAttribute("Error"),
                ManageDomain = Boolean(r, "ManageDomain"), ManageEcs = Boolean(r, "ManageEcs"), Persisted = xml,
                Original = new EffectivePolicy { Edge = Unsigned(r, "Edge"), WebView2 = Unsigned(r, "WebView2"), CheckPeriod = Unsigned(r, "CheckPeriod"), Ecs = Boolean(r, "Ecs") } };
            if (s.Original.Edge > 3 || s.Original.WebView2 > 3 ||
                (s.Phase != "Preparing" && s.Phase != "Applying" && s.Phase != "Active" && s.Phase != "Restoring" && s.Phase != "RecoveryRequired" && s.Phase != "Restored")) throw InvalidState();
            List<Installation.ValueSnapshot> targets = Targets();
            foreach (XmlNode node in r.ChildNodes)
            {
                XmlElement e = node as XmlElement;
                if (e == null || e.HasChildNodes) throw InvalidState();
                if (e.Name == "Value")
                {
                    Attributes(e, "Hive", "Path", "Name", "Existed", "Kind", "Data", "DesiredKind", "DesiredData");
                    if (s.Values.Count >= targets.Count) throw InvalidState();
                    Installation.ValueSnapshot v = new Installation.ValueSnapshot { Hive = e.GetAttribute("Hive"), Path = e.GetAttribute("Path"), Name = e.GetAttribute("Name"),
                        Existed = Boolean(e, "Existed"), Kind = (RegistryValueKind)Int32.Parse(e.GetAttribute("Kind"), CultureInfo.InvariantCulture), Data = e.GetAttribute("Data"),
                        DesiredKind = (RegistryValueKind)Int32.Parse(e.GetAttribute("DesiredKind"), CultureInfo.InvariantCulture), DesiredData = e.GetAttribute("DesiredData") };
                    Installation.ValueSnapshot t = targets[s.Values.Count];
                    if (v.Hive != t.Hive || v.Path != t.Path || v.Name != t.Name || v.DesiredKind != t.DesiredKind || v.DesiredData != t.DesiredData) throw InvalidState();
                    if (v.Existed)
                    { if (Installation.Encode(v.Kind, Installation.Decode(v.Kind, v.Data)) != v.Data) throw InvalidState(); }
                    else if (v.Kind != RegistryValueKind.Unknown || v.Data != "") throw InvalidState();
                    s.Values.Add(v);
                }
                else if (e.Name == "CreatedKey")
                {
                    Attributes(e, "Hive", "Path"); CreatedKey key = new CreatedKey { Hive = e.GetAttribute("Hive"), Path = e.GetAttribute("Path") };
                    if (key.Path.Length == 0 || !targets.Exists(delegate(Installation.ValueSnapshot v) { return v.Hive == key.Hive &&
                        (v.Path == key.Path || v.Path.StartsWith(key.Path + "\\", StringComparison.Ordinal)); }) ||
                        s.Keys.Exists(delegate(CreatedKey k) { return k.Hive == key.Hive && k.Path == key.Path; })) throw InvalidState();
                    s.Keys.Add(key);
                }
                else throw InvalidState();
            }
            if (s.Values.Count != 3 || (s.ManageEcs && (!s.ManageDomain || s.Values[2].Existed || !s.Original.Ecs))) throw InvalidState();
            foreach (Installation.ValueSnapshot v in s.Values)
                if (v.Existed && s.Keys.Exists(delegate(CreatedKey k) { return k.Hive == v.Hive && (k.Path == v.Path || v.Path.StartsWith(k.Path + "\\", StringComparison.Ordinal)); })) throw InvalidState();
            return s;
        }
        private static void Attributes(XmlElement e, params string[] names)
        {
            if (e.Attributes.Count != names.Length) throw InvalidState();
            foreach (string name in names) if (!e.HasAttribute(name)) throw InvalidState();
        }
        private static bool Boolean(XmlElement e, string name)
        { string v = e.GetAttribute(name); if (v != "0" && v != "1") throw InvalidState(); return v == "1"; }
        private static uint Unsigned(XmlElement e, string name)
        { uint v; if (!UInt32.TryParse(e.GetAttribute(name), NumberStyles.None, CultureInfo.InvariantCulture, out v)) throw InvalidState(); return v; }
        private static string Number(uint value) { return value.ToString(CultureInfo.InvariantCulture); }
        private static string Bit(bool value) { return value ? "1" : "0"; }
        private static string Text(string ko, string en) { return AppText.Text(ko, en); }
        private static string Detail(string error) { return String.IsNullOrEmpty(error) ? "" : " " + AppText.Translate(error); }
        private static InvalidOperationException InvalidState()
        { return new InvalidOperationException(Text("Edge 업데이트 백업의 소유권 또는 형식을 확인할 수 없습니다.", "Ownership or format of the Edge update backup could not be verified.")); }
        private static InvalidOperationException Changed()
        { return new InvalidOperationException(Text("Edge 업데이트 설정이 저장된 원본 또는 이 도구의 값과 다릅니다. 변경된 값은 보존했습니다.",
            "Edge update settings differ from the saved original or this tool's values. Changed values were preserved.")); }
        private static UpdateBlockStatus Status(bool blocked, bool restore, string message, string error)
        { return new UpdateBlockStatus { Blocked = blocked, CanRestore = restore, Message = message, ReadError = error }; }
        private static void ValidateUser(string sid, IBackend backend)
        {
            if (backend == null) throw new ArgumentNullException("backend");
            if (String.IsNullOrEmpty(sid) || new SecurityIdentifier(sid).Value != sid || sid != backend.CurrentSid)
                throw new InvalidOperationException(Text("Edge 업데이트 설정은 실행 중인 Windows 사용자에게만 적용할 수 있습니다.",
                    "Edge update settings can only be changed for the current Windows user."));
        }
        private static void RequireAdministrator(IBackend backend)
        { if (!backend.IsAdministrator) throw new InvalidOperationException(Text("Edge 업데이트 설정 변경에는 관리자 권한이 필요합니다.", "Administrator access is required to change Edge update settings.")); }

        private sealed class WindowsBackend : IBackend
        {
            public string CurrentSid { get { using (WindowsIdentity id = WindowsIdentity.GetCurrent()) return id.User.Value; } }
            public bool IsAdministrator { get { using (WindowsIdentity id = WindowsIdentity.GetCurrent()) return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator); } }
            public IDisposable EnterOperation() { return new ConnectionSettings.OperationLock(); }
            public RegistryKey OpenHive(string hive)
            {
                if (hive != "HKLM64" && hive != "HKLM32") throw InvalidState();
                return RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, hive == "HKLM64" ? RegistryView.Registry64 : RegistryView.Registry32);
            }
            public void WriteDesired(RegistryKey hive, Installation.ValueSnapshot value) { Installation.WriteDesired(hive, value); }
            public void RestoreValue(RegistryKey hive, Installation.ValueSnapshot value) { Installation.RestoreValue(hive, value); }
            public string ReadState()
            {
                using (RegistryKey user = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64))
                using (RegistryKey key = user.OpenSubKey(StatePath))
                {
                    if (key == null || (key.ValueCount == 0 && key.SubKeyCount == 0)) return null;
                    if (key.ValueCount != 1 || key.SubKeyCount != 0 || key.GetValueKind("State") != RegistryValueKind.String) throw InvalidState();
                    string xml = key.GetValue("State", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
                    if (xml == null || xml.Length > MaximumStateLength) throw InvalidState();
                    return xml;
                }
            }
            public void WriteState(string expected, string value)
            {
                if (ReadState() != expected) throw Changed();
                using (RegistryKey user = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64))
                using (RegistryKey key = user.CreateSubKey(StatePath))
                { key.SetValue("State", value, RegistryValueKind.String); key.Flush(); }
                if (ReadState() != value) throw InvalidState();
            }
            public EffectivePolicy ReadEffective() { return ReadComPolicy(); }
            public void WaitForPolicy() { Thread.Sleep(2000); }
        }

        // Edge Update 1.3.323.19: interfaces read from the installed type information.
        // No refreshPolicies call: it contacts a DM server rather than refreshing this local snapshot.
        [ComImport, Guid("FEA2518F-758F-4B95-A59F-97FCEEF1F5D0"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
        private interface IPolicyStatus
        {
            uint get_lastCheckPeriodMinutes();
            void get_updatesSuppressedTimes(out uint hour, out uint minute, out uint duration, [MarshalAs(UnmanagedType.VariantBool)] out bool suppressed);
            [return: MarshalAs(UnmanagedType.BStr)] string get_downloadPreferenceGroupPolicy();
            uint get_packageCacheSizeLimitMBytes();
            uint get_packageCacheExpirationTimeDays();
            uint get_effectivePolicyForAppInstalls([MarshalAs(UnmanagedType.BStr)] string appId);
            uint get_effectivePolicyForAppUpdates([MarshalAs(UnmanagedType.BStr)] string appId);
        }
        [ComImport, Guid("F7B3738C-9BCA-4B14-90B7-89D0F3A3E497"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPolicyStatus4Dispatch
        {
            [PreserveSig] int GetTypeInfoCount(out uint count);
            [PreserveSig] int GetTypeInfo(uint index, uint lcid, out ITypeInfo info);
            [PreserveSig] int GetIDsOfNames(ref Guid riid,
                [MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPWStr, SizeParamIndex = 2)] string[] names,
                uint count, uint lcid, [Out, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.I4, SizeParamIndex = 2)] int[] ids);
            [PreserveSig] int Invoke(int id, ref Guid riid, uint lcid, ushort flags, ref DISPPARAMS parameters,
                [MarshalAs(UnmanagedType.Struct)] out object result, ref EXCEPINFO exception, out uint argError);
        }
        [ComImport, Guid("7584D24A-E056-4EB1-8E7B-632F2B0ADC69"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
        private interface IPolicyStatusValue
        {
            [return: MarshalAs(UnmanagedType.BStr)] string get_source();
            [return: MarshalAs(UnmanagedType.BStr)] string get_value();
        }
        private static EffectivePolicy ReadComPolicy()
        {
            object instance = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("B5977F34-9264-4AC3-9B31-1224827FF6E8"), true));
            object ecsValue = null;
            try
            {
                IPolicyStatus p = (IPolicyStatus)instance;
                EffectivePolicy result = new EffectivePolicy { Edge = p.get_effectivePolicyForAppUpdates(EdgeId),
                    WebView2 = p.get_effectivePolicyForAppUpdates(WebViewId), CheckPeriod = p.get_lastCheckPeriodMinutes() };
                IPolicyStatus4Dispatch dispatch = (IPolicyStatus4Dispatch)instance;
                Guid none = Guid.Empty; int[] id = new int[1];
                Marshal.ThrowExceptionForHR(dispatch.GetIDsOfNames(ref none,
                    new string[] { "isExperimentationAndConfigurationServiceControlAllowed" }, 1, 0, id));
                DISPPARAMS args = new DISPPARAMS(); EXCEPINFO exception = new EXCEPINFO(); uint argError;
                Marshal.ThrowExceptionForHR(dispatch.Invoke(id[0], ref none, 0, 2, ref args, out ecsValue, ref exception, out argError));
                string value = ((IPolicyStatusValue)ecsValue).get_value();
                if (value == "true" || value == "1") result.Ecs = true;
                else if (value == "false" || value == "0") result.Ecs = false;
                else throw InvalidState();
                return result;
            }
            finally
            {
                if (ecsValue != null && Marshal.IsComObject(ecsValue)) Marshal.FinalReleaseComObject(ecsValue);
                if (instance != null && Marshal.IsComObject(instance)) Marshal.FinalReleaseComObject(instance);
            }
        }
    }
}
