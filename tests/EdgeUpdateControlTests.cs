using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Principal;
using System.Xml;
using Microsoft.Win32;

namespace SearchToChrome
{
    internal static class EdgeUpdateControlTests
    {
        private static int passed;
        private static readonly string Sid = WindowsIdentity.GetCurrent().User.Value;
        private static void Check(bool condition, string name)
        { if (!condition) throw new Exception("FAIL " + name); passed++; Console.WriteLine("PASS " + name); }
        private static void Fails(Action action, string name)
        { bool failed = false; try { action(); } catch (Exception) { failed = true; } Check(failed, name); }

        public static int Main()
        {
            AppText.Language = "en";
            try
            {
                TestStatusAndIdentity();
                TestUnmanagedRoundTrip();
                TestManagedAndExistingValues();
                TestKinds();
                TestFailureRollback();
                TestRestoreRollback();
                TestInterruptedAndForeignState();
                TestValidation();
                TestPolicyRetryAndLanguage();
                Console.WriteLine("TOTAL " + passed + " PASS"); return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }

        private static void TestStatusAndIdentity()
        {
            using (FakeBackend b = new FakeBackend())
            {
                UpdateBlockStatus status = EdgeUpdateControl.GetStatus(Sid, b);
                Check(!status.Blocked && !status.CanRestore && status.ReadError == null, "no owned state has original status");
                Check(b.PolicyReads == 0 && b.StateWrites == 0, "UI status performs no COM call or write");
                EdgeUpdateControl.Apply(Sid, false, b); EdgeUpdateControl.Restore(Sid, b);
                Check(b.StateWrites == 0 && b.PolicyReads == 0, "unchecked and restore without ownership are no-ops");
                string otherSid = "S-1-5-21-111-222-333-1001";
                Fails(delegate { EdgeUpdateControl.Apply(otherSid, true, b); }, "mismatched current user refused before mutation");
                Check(EdgeUpdateControl.GetStatus(otherSid, b).ReadError != null, "invalid status identity reported");
                b.Administrator = false;
                Fails(delegate { EdgeUpdateControl.Apply(Sid, true, b); }, "non-administrator mutation refused");
                Check(b.StateWrites == 0 && !b.Exists("HKLM64", EdgeUpdateControl.PolicyPath), "identity and privilege failures leave registry untouched");
            }
        }

        private static void TestUnmanagedRoundTrip()
        {
            using (FakeBackend b = new FakeBackend())
            {
                EdgeUpdateControl.Apply(Sid, true, b);
                Check(b.DWord("HKLM64", EdgeUpdateControl.PolicyPath, EdgeUpdateControl.EdgeValue) == 0, "Stable-only block written to 64-bit policy view");
                Check(b.DWord("HKLM32", EdgeUpdateControl.DevPath, EdgeUpdateControl.DomainValue) == 1, "unmanaged enforcement uses 32-bit override view");
                Check(b.DWord("HKLM64", EdgeUpdateControl.PolicyPath, EdgeUpdateControl.EcsValue) == 1, "original enabled ECS default explicitly preserved");
                Check(!b.Exists("HKLM64", EdgeUpdateControl.DevPath), "64-bit Dev path remains absent");
                EdgeUpdateControl.EffectivePolicy p = b.ReadEffective();
                Check(p.Edge == 0 && p.WebView2 == 1 && p.CheckPeriod == 595 && p.Ecs, "effective block preserves shared updater behavior");
                int reads = b.PolicyReads;
                UpdateBlockStatus status = EdgeUpdateControl.GetStatus(Sid, b);
                Check(status.Blocked && status.CanRestore && status.ReadError == null, "verified owned block status");
                Check(b.PolicyReads == reads, "active UI polling does not activate COM");
                string id = Attribute(b.StateText, "Id"), originals = OriginalValues(b.StateText);
                EdgeUpdateControl.Apply(Sid, true, b);
                Check(Attribute(b.StateText, "Id") == id && OriginalValues(b.StateText) == originals, "repeated block preserves first snapshot");
                EdgeUpdateControl.Apply(Sid, false, b);
                p = b.ReadEffective();
                Check(p.Edge == 1 && p.WebView2 == 1 && p.CheckPeriod == 595 && p.Ecs, "unchecked restores original effective policies");
                Check(!b.Exists("HKLM64", EdgeUpdateControl.PolicyPath) && !b.Exists("HKLM32", EdgeUpdateControl.DevPath), "original target key absence restored");
                Check(!b.Exists("HKLM64", "SOFTWARE") && !b.Exists("HKLM32", "SOFTWARE"), "newly created empty ancestors removed");
                Check(Attribute(b.StateText, "Phase") == "Restored" && !EdgeUpdateControl.GetStatus(Sid, b).CanRestore, "completed restoration retained as inactive history");
                int writes = b.StateWrites;
                EdgeUpdateControl.Restore(Sid, b);
                Check(b.StateWrites == writes, "repeated restoration is a no-op");
                b.Set("HKLM64", EdgeUpdateControl.PolicyPath, EdgeUpdateControl.EdgeValue, 2, RegistryValueKind.DWord);
                EdgeUpdateControl.Apply(Sid, true, b);
                Check(Attribute(b.StateText, "Id") != id, "new cycle after restoration captures new original");
                EdgeUpdateControl.Restore(Sid, b);
                Check(b.DWord("HKLM64", EdgeUpdateControl.PolicyPath, EdgeUpdateControl.EdgeValue) == 2, "new cycle restores then-current original value");
            }
        }

        private static void TestManagedAndExistingValues()
        {
            using (FakeBackend b = new FakeBackend())
            {
                b.NativeManaged = true;
                b.Set("HKLM64", EdgeUpdateControl.PolicyPath, "UnrelatedPolicy", "retain", RegistryValueKind.String);
                EdgeUpdateControl.Apply(Sid, true, b);
                Check(Attribute(b.StateText, "ManageDomain") == "0" && Attribute(b.StateText, "ManageEcs") == "0", "managed policy enforcement needs no override or ECS change");
                Check(!b.Exists("HKLM32", EdgeUpdateControl.DevPath) && !b.Has("HKLM64", EdgeUpdateControl.PolicyPath, EdgeUpdateControl.EcsValue), "managed machine leaves optional values absent");
                Check(!b.ReadEffective().Ecs, "managed disabled ECS default unchanged");
                EdgeUpdateControl.Restore(Sid, b);
                Check(b.Exists("HKLM64", EdgeUpdateControl.PolicyPath) && (string)b.Value("HKLM64", EdgeUpdateControl.PolicyPath, "UnrelatedPolicy") == "retain", "existing policy key and unrelated value retained");
            }
            using (FakeBackend b = new FakeBackend())
            {
                b.Set("HKLM64", EdgeUpdateControl.PolicyPath, EdgeUpdateControl.EcsValue, 0, RegistryValueKind.DWord);
                b.Set("HKLM32", EdgeUpdateControl.DevPath, EdgeUpdateControl.DomainValue, 0, RegistryValueKind.DWord);
                b.Set("HKLM64", EdgeUpdateControl.PolicyPath, "Update" + EdgeUpdateControl.WebViewId, 1, RegistryValueKind.DWord);
                EdgeUpdateControl.Apply(Sid, true, b);
                Check(Attribute(b.StateText, "ManageEcs") == "0" && !b.ReadEffective().Ecs, "explicit original ECS disabled value retained");
                EdgeUpdateControl.Restore(Sid, b);
                Check(b.DWord("HKLM32", EdgeUpdateControl.DevPath, EdgeUpdateControl.DomainValue) == 0 && b.DWord("HKLM64", EdgeUpdateControl.PolicyPath, EdgeUpdateControl.EcsValue) == 0, "explicit original override and ECS restored");
                Check(b.DWord("HKLM64", EdgeUpdateControl.PolicyPath, "Update" + EdgeUpdateControl.WebViewId) == 1, "WebView2 policy never modified");
            }
            using (FakeBackend b = new FakeBackend())
            {
                EdgeUpdateControl.Apply(Sid, true, b);
                b.Set("HKLM64", EdgeUpdateControl.PolicyPath, "NewForeignValue", "keep", RegistryValueKind.String);
                EdgeUpdateControl.Restore(Sid, b);
                Check(b.Exists("HKLM64", EdgeUpdateControl.PolicyPath) && (string)b.Value("HKLM64", EdgeUpdateControl.PolicyPath, "NewForeignValue") == "keep", "new foreign content prevents empty-key deletion without being removed");
            }
        }

        private static void TestKinds()
        {
            RegistryValueKind[] kinds = { RegistryValueKind.String, RegistryValueKind.ExpandString, RegistryValueKind.DWord,
                RegistryValueKind.QWord, RegistryValueKind.Binary, RegistryValueKind.None, RegistryValueKind.MultiString };
            object[] data = { "original <&> 정책", "%USERPROFILE%\\original", -1, Int64.MinValue,
                new byte[] { 0, 127, 255 }, new byte[] { 9, 0, 8 }, new string[] { "one", "둘", "<&>" } };
            for (int i = 0; i < kinds.Length; i++)
                using (FakeBackend b = new FakeBackend())
                {
                    b.Set("HKLM64", EdgeUpdateControl.PolicyPath, EdgeUpdateControl.EdgeValue, data[i], kinds[i]);
                    b.Set("HKLM32", EdgeUpdateControl.DevPath, EdgeUpdateControl.DomainValue, data[i], kinds[i]);
                    string expected = Installation.Encode(kinds[i], data[i]);
                    EdgeUpdateControl.Apply(Sid, true, b); EdgeUpdateControl.Restore(Sid, b);
                    Check(b.Kind("HKLM64", EdgeUpdateControl.PolicyPath, EdgeUpdateControl.EdgeValue) == kinds[i] &&
                        Installation.Encode(kinds[i], b.Value("HKLM64", EdgeUpdateControl.PolicyPath, EdgeUpdateControl.EdgeValue)) == expected, kinds[i] + " Stable original kind/data restored");
                    Check(b.Kind("HKLM32", EdgeUpdateControl.DevPath, EdgeUpdateControl.DomainValue) == kinds[i] &&
                        Installation.Encode(kinds[i], b.Value("HKLM32", EdgeUpdateControl.DevPath, EdgeUpdateControl.DomainValue)) == expected, kinds[i] + " domain override original kind/data restored");
                }
        }

        private static void TestFailureRollback()
        {
            using (FakeBackend b = new FakeBackend())
            {
                b.FailSavePhase = "Preparing";
                Fails(delegate { EdgeUpdateControl.Apply(Sid, true, b); }, "initial snapshot persistence failure stops mutation");
                Check(!b.Exists("HKLM64", "SOFTWARE") && !b.Exists("HKLM32", "SOFTWARE"), "no machine writes before durable snapshot");
            }
            using (FakeBackend b = new FakeBackend())
            {
                b.FailDomainWrites = true;
                Fails(delegate { EdgeUpdateControl.Apply(Sid, true, b); }, "partial policy write failure reported");
                Check(Attribute(b.StateText, "Phase") == "Restored" && b.ReadEffective().Edge == 1, "earlier writes rolled back after domain write failure");
                Check(!b.Exists("HKLM64", "SOFTWARE") && !b.Exists("HKLM32", "SOFTWARE"), "partial apply restores key absence");
            }
            for (int mode = 0; mode < 3; mode++)
                using (FakeBackend b = new FakeBackend())
                {
                    int selected = mode;
                    b.Transform = delegate(EdgeUpdateControl.EffectivePolicy p) {
                        if (p.Edge == 0) { if (selected == 0) p.WebView2 = 0; else if (selected == 1) p.CheckPeriod++; else p.Ecs = !p.Ecs; }
                        return p;
                    };
                    Fails(delegate { EdgeUpdateControl.Apply(Sid, true, b); }, "shared updater change " + mode + " rejects block");
                    Check(Attribute(b.StateText, "Phase") == "Restored" && !b.Exists("HKLM64", EdgeUpdateControl.PolicyPath), "shared change " + mode + " rolls back original settings");
                }
            foreach (bool afterCommit in new bool[] { false, true })
                using (FakeBackend b = new FakeBackend())
                {
                    b.FailSavePhase = "Active"; b.FailSaveAfterCommit = afterCommit;
                    Fails(delegate { EdgeUpdateControl.Apply(Sid, true, b); }, "active-state persistence failure " + afterCommit + " reported");
                    Check(Attribute(b.StateText, "Phase") == "Restored" && b.ReadEffective().Edge == 1, "committed or uncommitted active save rolls policies back " + afterCommit);
                }
            using (FakeBackend b = new FakeBackend())
            {
                b.Transform = delegate(EdgeUpdateControl.EffectivePolicy p) {
                    if (p.Edge == 0 && b.DWord("HKLM32", EdgeUpdateControl.DevPath, EdgeUpdateControl.DomainValue) == 1)
                    { b.Set("HKLM64", EdgeUpdateControl.PolicyPath, EdgeUpdateControl.EdgeValue, 3, RegistryValueKind.DWord); p.WebView2 = 0; }
                    return p;
                };
                Fails(delegate { EdgeUpdateControl.Apply(Sid, true, b); }, "foreign modification during apply prevents destructive rollback");
                Check(b.DWord("HKLM64", EdgeUpdateControl.PolicyPath, EdgeUpdateControl.EdgeValue) == 3, "foreign changed value retained");
                UpdateBlockStatus status = EdgeUpdateControl.GetStatus(Sid, b);
                Check(!status.Blocked && status.CanRestore && status.ReadError != null, "failed rollback keeps recoverable original snapshot");
                b.Transform = null;
                b.Delete("HKLM64", EdgeUpdateControl.PolicyPath, EdgeUpdateControl.EdgeValue);
                EdgeUpdateControl.Restore(Sid, b);
                Check(Attribute(b.StateText, "Phase") == "Restored", "recovery can finish after external conflict is resolved");
            }
        }

        private static void TestRestoreRollback()
        {
            using (FakeBackend b = new FakeBackend())
            {
                EdgeUpdateControl.Apply(Sid, true, b);
                string original = OriginalValues(b.StateText);
                b.FailRestorePolicyWrites = true;
                Fails(delegate { EdgeUpdateControl.Restore(Sid, b); }, "partial restore write failure reported");
                UpdateBlockStatus rolledBack = EdgeUpdateControl.GetStatus(Sid, b);
                Check(rolledBack.Blocked && b.ReadEffective().Edge == 0, "partial restore rolls back to previous active block: " + (rolledBack.ReadError ?? "verified"));
                Check(OriginalValues(b.StateText) == original, "restore rollback preserves original backup");
                b.FailRestorePolicyWrites = false;
                EdgeUpdateControl.Restore(Sid, b);
                Check(!EdgeUpdateControl.GetStatus(Sid, b).CanRestore && b.ReadEffective().Edge == 1, "explicit restore retry completes");
            }
            using (FakeBackend b = new FakeBackend())
            {
                EdgeUpdateControl.Apply(Sid, true, b);
                b.FailSavePhase = "Restored"; b.FailSaveAfterCommit = true;
                Fails(delegate { EdgeUpdateControl.Restore(Sid, b); }, "restored-state commit failure reported");
                Check(EdgeUpdateControl.GetStatus(Sid, b).Blocked && b.ReadEffective().Edge == 0, "restore commit failure reapplies exact previous block");
                EdgeUpdateControl.Restore(Sid, b);
                Check(Attribute(b.StateText, "Phase") == "Restored", "restore after persistence retry succeeds");
            }
        }

        private static void TestInterruptedAndForeignState()
        {
            using (FakeBackend b = new FakeBackend())
            {
                EdgeUpdateControl.Apply(Sid, true, b);
                b.StateText = ReplaceAttribute(b.StateText, "Phase", "Applying");
                b.Delete("HKLM32", EdgeUpdateControl.DevPath, EdgeUpdateControl.DomainValue);
                UpdateBlockStatus status = EdgeUpdateControl.GetStatus(Sid, b);
                Check(!status.Blocked && status.CanRestore && status.ReadError != null, "interrupted apply is never reported as blocked success");
                Fails(delegate { EdgeUpdateControl.Apply(Sid, true, b); }, "interrupted cycle requires recovery before a new block");
                EdgeUpdateControl.Restore(Sid, b);
                Check(Attribute(b.StateText, "Phase") == "Restored" && !b.Exists("HKLM64", EdgeUpdateControl.PolicyPath), "interrupted mixed state restores from durable snapshot");
            }
            using (FakeBackend b = new FakeBackend())
            {
                EdgeUpdateControl.Apply(Sid, true, b);
                b.Set("HKLM64", EdgeUpdateControl.PolicyPath, EdgeUpdateControl.EdgeValue, 3, RegistryValueKind.DWord);
                string before = b.StateText;
                Check(EdgeUpdateControl.GetStatus(Sid, b).ReadError != null, "active registry drift exposed by quick status");
                Fails(delegate { EdgeUpdateControl.Restore(Sid, b); }, "restore refuses foreign target value");
                Fails(delegate { EdgeUpdateControl.Apply(Sid, true, b); }, "reapply refuses foreign target value");
                Check(b.StateText == before && b.DWord("HKLM64", EdgeUpdateControl.PolicyPath, EdgeUpdateControl.EdgeValue) == 3, "foreign preflight failure makes no state or policy write");
            }
        }

        private static void TestValidation()
        {
            using (FakeBackend b = new FakeBackend())
            {
                EdgeUpdateControl.Apply(Sid, true, b);
                string good = b.StateText;
                List<string> invalid = new List<string>();
                invalid.Add(ReplaceAttribute(good, "Sid", "S-1-5-21-111-222-333-1001"));
                invalid.Add(ReplaceAttribute(good, "Phase", "Unknown"));
                invalid.Add(ReplaceAttribute(good, "ManageDomain", "true"));
                invalid.Add(ReplaceAttribute(good, "Version", "2"));
                invalid.Add(good.Replace("HKLM64", "HKCU"));
                invalid.Add(good.Replace(EdgeUpdateControl.EdgeValue, "UpdateDefault"));
                invalid.Add(good.Replace("DesiredData=\"0\"", "DesiredData=\"1\""));
                invalid.Add(good.Replace("<Value ", "<Value Extra=\"unknown\" "));
                invalid.Add(good.Replace("</EdgeUpdateBlock>", "<Unknown /></EdgeUpdateBlock>"));
                invalid.Add(good.Replace("<EdgeUpdateBlock ", "<!DOCTYPE EdgeUpdateBlock [<!ENTITY external SYSTEM 'file:///invalid'>]><EdgeUpdateBlock "));
                invalid.Add(good.Replace("<CreatedKey ", "<CreatedKey Extra=\"unknown\" "));
                for (int i = 0; i < invalid.Count; i++)
                {
                    b.StateText = invalid[i]; int writes = b.StateWrites;
                    UpdateBlockStatus status = EdgeUpdateControl.GetStatus(Sid, b);
                    Check(!status.Blocked && !status.CanRestore && status.ReadError != null, "malformed state " + i + " cannot claim ownership");
                    Fails(delegate { EdgeUpdateControl.Restore(Sid, b); }, "malformed state " + i + " cannot mutate machine");
                    Check(b.StateWrites == writes && b.DWord("HKLM64", EdgeUpdateControl.PolicyPath, EdgeUpdateControl.EdgeValue) == 0, "malformed state " + i + " preserves current settings");
                }
                b.StateText = good; EdgeUpdateControl.Restore(Sid, b);
            }
        }

        private static void TestPolicyRetryAndLanguage()
        {
            using (FakeBackend b = new FakeBackend())
            {
                int delayed = 0;
                b.Transform = delegate(EdgeUpdateControl.EffectivePolicy p) {
                    if (p.Edge == 0 && delayed++ < 2) p.Edge = 1;
                    return p;
                };
                EdgeUpdateControl.Apply(Sid, true, b);
                Check(b.Waits == 2 && EdgeUpdateControl.GetStatus(Sid, b).Blocked, "bounded fresh policy retry handles stale snapshots");
                AppText.Language = "ko";
                Check(EdgeUpdateControl.GetStatus(Sid, b).Message.Contains("차단"), "Korean applied state localized at read time");
                AppText.Language = "en";
                Check(EdgeUpdateControl.GetStatus(Sid, b).Message.Contains("blocked"), "English applied state localized at read time");
                EdgeUpdateControl.Restore(Sid, b);
            }
        }

        private static string Attribute(string xml, string name)
        { XmlDocument d = new XmlDocument(); d.LoadXml(xml); return d.DocumentElement.GetAttribute(name); }
        private static string ReplaceAttribute(string xml, string name, string value)
        { XmlDocument d = new XmlDocument(); d.LoadXml(xml); d.DocumentElement.SetAttribute(name, value); return d.OuterXml; }
        private static string OriginalValues(string xml)
        {
            XmlDocument d = new XmlDocument(); d.LoadXml(xml); string result = "";
            foreach (XmlNode n in d.DocumentElement.SelectNodes("Value")) result += n.OuterXml;
            return result;
        }

        private sealed class EmptyLock : IDisposable { public void Dispose() { } }
        private sealed class FakeBackend : EdgeUpdateControl.IBackend, IDisposable
        {
            private readonly string sandbox = @"Software\TaskbarWebSearch-UpdateTests\" + Guid.NewGuid().ToString("N");
            private readonly RegistryKey user = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
            internal string StateText, FailSavePhase;
            internal bool Administrator = true, NativeManaged, FailDomainWrites, FailRestorePolicyWrites, FailSaveAfterCommit;
            internal int StateWrites, PolicyReads, Waits;
            internal Func<EdgeUpdateControl.EffectivePolicy, EdgeUpdateControl.EffectivePolicy> Transform;

            internal FakeBackend()
            {
                using (RegistryKey first = user.CreateSubKey(sandbox + "\\HKLM64")) { }
                using (RegistryKey second = user.CreateSubKey(sandbox + "\\HKLM32")) { }
            }
            public string CurrentSid { get { return Sid; } }
            public bool IsAdministrator { get { return Administrator; } }
            public IDisposable EnterOperation() { return new EmptyLock(); }
            public RegistryKey OpenHive(string hive)
            {
                if (hive != "HKLM64" && hive != "HKLM32") throw new Exception("Unexpected test hive");
                return user.OpenSubKey(sandbox + "\\" + hive, true);
            }
            public void WriteDesired(RegistryKey hive, Installation.ValueSnapshot value)
            {
                if (FailDomainWrites && value.Hive == "HKLM32")
                { FailDomainWrites = false; throw new IOException("Injected domain write failure"); }
                Installation.WriteDesired(hive, value);
            }
            public void RestoreValue(RegistryKey hive, Installation.ValueSnapshot value)
            {
                if (FailRestorePolicyWrites && value.Name == EdgeUpdateControl.EcsValue)
                { FailRestorePolicyWrites = false; throw new IOException("Injected ECS restore failure"); }
                Installation.RestoreValue(hive, value);
            }
            public string ReadState() { return StateText; }
            public void WriteState(string expected, string value)
            {
                if (expected != StateText) throw new IOException("State changed before persistence");
                bool fail = FailSavePhase != null && Attribute(value, "Phase") == FailSavePhase;
                if (fail) FailSavePhase = null;
                if (fail && !FailSaveAfterCommit) throw new IOException("Injected state write failure");
                StateText = value; StateWrites++;
                if (fail) throw new IOException("Injected state flush failure after commit");
            }
            public EdgeUpdateControl.EffectivePolicy ReadEffective()
            {
                PolicyReads++;
                int? domain = DWord("HKLM32", EdgeUpdateControl.DevPath, EdgeUpdateControl.DomainValue);
                bool managed = domain.HasValue ? domain.Value != 0 : NativeManaged;
                int? edge = DWord("HKLM64", EdgeUpdateControl.PolicyPath, EdgeUpdateControl.EdgeValue);
                int? ecs = DWord("HKLM64", EdgeUpdateControl.PolicyPath, EdgeUpdateControl.EcsValue);
                EdgeUpdateControl.EffectivePolicy p = new EdgeUpdateControl.EffectivePolicy {
                    Edge = managed && edge.HasValue && edge.Value >= 0 && edge.Value <= 3 ? (uint)edge.Value : 1,
                    WebView2 = 1, CheckPeriod = 595, Ecs = ecs.HasValue ? ecs.Value != 0 : !managed
                };
                return Transform == null ? p : Transform(p);
            }
            public void WaitForPolicy() { Waits++; }
            internal bool Exists(string hive, string path)
            { using (RegistryKey key = user.OpenSubKey(sandbox + "\\" + hive + "\\" + path)) return key != null; }
            internal bool Has(string hive, string path, string name)
            {
                using (RegistryKey key = user.OpenSubKey(sandbox + "\\" + hive + "\\" + path))
                    return key != null && Array.IndexOf(key.GetValueNames(), name) >= 0;
            }
            internal object Value(string hive, string path, string name)
            {
                using (RegistryKey key = user.OpenSubKey(sandbox + "\\" + hive + "\\" + path))
                    return key == null ? null : key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            }
            internal RegistryValueKind Kind(string hive, string path, string name)
            { using (RegistryKey key = user.OpenSubKey(sandbox + "\\" + hive + "\\" + path)) return key.GetValueKind(name); }
            internal int? DWord(string hive, string path, string name)
            { return Has(hive, path, name) && Kind(hive, path, name) == RegistryValueKind.DWord ? (int?)Value(hive, path, name) : null; }
            internal void Set(string hive, string path, string name, object value, RegistryValueKind kind)
            { using (RegistryKey key = user.CreateSubKey(sandbox + "\\" + hive + "\\" + path)) key.SetValue(name, value, kind); }
            internal void Delete(string hive, string path, string name)
            { using (RegistryKey key = user.OpenSubKey(sandbox + "\\" + hive + "\\" + path, true)) if (key != null) key.DeleteValue(name, false); }
            public void Dispose()
            {
                if (!sandbox.StartsWith(@"Software\TaskbarWebSearch-UpdateTests\", StringComparison.Ordinal)) throw new Exception("Unsafe test cleanup");
                user.DeleteSubKeyTree(sandbox, false);
                using (RegistryKey removed = user.OpenSubKey(sandbox)) Check(removed == null, "isolated update registry removed");
                using (RegistryKey parent = user.OpenSubKey(@"Software\TaskbarWebSearch-UpdateTests"))
                    if (parent != null && parent.ValueCount == 0 && parent.SubKeyCount == 0)
                    { parent.Close(); user.DeleteSubKey(@"Software\TaskbarWebSearch-UpdateTests", false); }
                user.Dispose();
            }
        }
    }
}
