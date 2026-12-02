using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Principal;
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
