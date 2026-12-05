using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace SearchToChrome
{
    internal static class PreferencesTests
    {
        private static int passed;
        private static void Check(bool condition, string name)
        { if (!condition) throw new Exception("FAIL " + name); passed++; Console.WriteLine("PASS " + name); }

        public static int Main(string[] args)
        {
            string sandbox = @"Software\TaskbarWebSearch-PreferencesTests\" + Guid.NewGuid().ToString("N");
            try
            {
                TestDefaults();
                using (RegistryKey hive = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64))
                {
                    using (RegistryKey key = hive.CreateSubKey(sandbox)) { }
                    try
                    {
                        TestMissing(hive, sandbox + @"\Missing");
                        TestIndependentWrites(hive, sandbox + @"\Writes");
                        TestCorruption(hive, sandbox + @"\Corrupt");
                        TestFailedAccess(hive, sandbox + @"\Access");
                    }
                    finally
                    {
                        if (!sandbox.StartsWith(@"Software\TaskbarWebSearch-PreferencesTests\", StringComparison.Ordinal)) throw new Exception("Unsafe test cleanup");
                        hive.DeleteSubKeyTree(sandbox, false);
                        using (RegistryKey key = hive.OpenSubKey(sandbox)) Check(key == null, "isolated preferences sandbox removed");
                        using (RegistryKey parent = hive.OpenSubKey(@"Software\TaskbarWebSearch-PreferencesTests"))
                            if (parent != null && parent.SubKeyCount == 0 && parent.ValueCount == 0)
                            { parent.Close(); hive.DeleteSubKey(@"Software\TaskbarWebSearch-PreferencesTests", false); }
                    }
                }
                TestTranslations();
                string source = args.Length == 1 ? args[0] : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), @"..\..\src\Installation.cs"));
                AuditInstallerTranslations(source);
                Console.WriteLine("TOTAL " + passed + " PASS"); return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
            finally { AppText.Language = "ko"; }
        }

        private static void TestDefaults()
        {
            Check(!AppPreferences.Defaults(new CultureInfo("ko-KR")).UseGoogle, "default search engine preference is off");
            Check(AppPreferences.Defaults(new CultureInfo("ko-KR")).Language == "ko", "Korean UI culture defaults to Korean");
            Check(AppPreferences.Defaults(new CultureInfo("ko")).Language == "ko", "neutral Korean culture defaults to Korean");
            Check(AppPreferences.Defaults(new CultureInfo("en-US")).Language == "en", "English UI culture defaults to English");
            Check(AppPreferences.Defaults(new CultureInfo("ja-JP")).Language == "en", "other UI culture defaults to English");
            Check(AppPreferences.Defaults(CultureInfo.InvariantCulture).Language == "en", "invariant culture defaults to English");
        }

        private static void TestMissing(RegistryKey hive, string path)
        {
            PreferencesSnapshot snapshot = AppPreferences.Load(hive, path, new CultureInfo("ko-KR"));
            Check(!snapshot.UseGoogle && snapshot.Language == "ko" && snapshot.ReadError == null, "missing key returns culture defaults without error");
            using (RegistryKey key = hive.OpenSubKey(path)) Check(key == null, "loading preferences never creates the key");
            using (RegistryKey key = hive.CreateSubKey(path)) { }
            snapshot = AppPreferences.Load(hive, path, new CultureInfo("en-US"));
            Check(!snapshot.UseGoogle && snapshot.Language == "en" && snapshot.ReadError == null, "empty key returns defaults");
        }

        private static void TestIndependentWrites(RegistryKey hive, string path)
        {
            AppPreferences.SetLanguage(hive, path, "en");
            using (RegistryKey key = hive.OpenSubKey(path))
            {
                Check(key.GetValueKind("Language") == RegistryValueKind.String && (string)key.GetValue("Language") == "en", "language persists with exact string type");
                Check(key.GetValue("UseGoogle") == null, "language write does not create UseGoogle");
            }
            using (RegistryKey key = hive.OpenSubKey(path, true)) key.SetValue("Unrelated", "%USERPROFILE%\\keep", RegistryValueKind.ExpandString);
            AppPreferences.SetUseGoogle(hive, path, true);
            PreferencesSnapshot snapshot = AppPreferences.Load(hive, path, new CultureInfo("ko-KR"));
            Check(snapshot.UseGoogle && snapshot.Language == "en" && snapshot.ReadError == null, "reload preserves saved language across culture changes");
            using (RegistryKey key = hive.OpenSubKey(path)) Check(key.GetValueKind("UseGoogle") == RegistryValueKind.DWord && (int)key.GetValue("UseGoogle") == 1, "checkbox persists as DWORD one");
            AppPreferences.SetLanguage(hive, path, "ko");
            snapshot = AppPreferences.Load(hive, path, new CultureInfo("en-US"));
            Check(snapshot.UseGoogle && snapshot.Language == "ko", "language write preserves enabled checkbox");
            AppPreferences.SetUseGoogle(hive, path, false);
            snapshot = AppPreferences.Load(hive, path, new CultureInfo("en-US"));
            Check(!snapshot.UseGoogle && snapshot.Language == "ko", "checkbox write preserves language");
            using (RegistryKey key = hive.OpenSubKey(path))
                Check(key.GetValueKind("Unrelated") == RegistryValueKind.ExpandString && (string)key.GetValue("Unrelated", null, RegistryValueOptions.DoNotExpandEnvironmentNames) == "%USERPROFILE%\\keep", "unrelated values retain type and unexpanded data");
            foreach (string invalid in new string[] { null, "", "fr", "EN", "ko-KR", " en " })
            {
                bool refused = false; try { AppPreferences.SetLanguage(hive, path, invalid); } catch (ArgumentException) { refused = true; }
                Check(refused && AppPreferences.Load(hive, path, new CultureInfo("en-US")).Language == "ko", "invalid language rejected without changing persisted value: " + (invalid ?? "null"));
            }
        }

        private static void TestCorruption(RegistryKey hive, string path)
        {
            Corrupt(hive, path, "UseGoogle", "1", RegistryValueKind.String, "string UseGoogle rejected");
            Corrupt(hive, path, "UseGoogle", (long)1, RegistryValueKind.QWord, "QWORD UseGoogle rejected");
            Corrupt(hive, path, "UseGoogle", 2, RegistryValueKind.DWord, "out-of-range UseGoogle rejected");
            Corrupt(hive, path, "UseGoogle", -1, RegistryValueKind.DWord, "negative UseGoogle rejected");
            Corrupt(hive, path, "Language", "en", RegistryValueKind.ExpandString, "expand-string language rejected");
            Corrupt(hive, path, "Language", 1, RegistryValueKind.DWord, "numeric language rejected");
            Corrupt(hive, path, "Language", "ja", RegistryValueKind.String, "unsupported stored language rejected");
            Corrupt(hive, path, "Language", "", RegistryValueKind.String, "empty stored language rejected");
            using (RegistryKey key = hive.OpenSubKey(path, true))
            { key.SetValue("UseGoogle", "broken", RegistryValueKind.String); key.SetValue("Language", "en", RegistryValueKind.String); }
            AppPreferences.SetLanguage(hive, path, "ko");
            using (RegistryKey key = hive.OpenSubKey(path)) Check(key.GetValueKind("UseGoogle") == RegistryValueKind.String && (string)key.GetValue("UseGoogle") == "broken", "partial language write does not rewrite corrupt sibling");
            AppPreferences.SetUseGoogle(hive, path, true);
            PreferencesSnapshot repaired = AppPreferences.Load(hive, path, new CultureInfo("en-US"));
            Check(repaired.UseGoogle && repaired.Language == "ko" && repaired.ReadError == null, "explicit checkbox write repairs only checkbox and reload succeeds");
        }

        private static void Corrupt(RegistryKey hive, string path, string name, object value, RegistryValueKind kind, string description)
        {
            using (RegistryKey key = hive.CreateSubKey(path))
            {
                key.SetValue("UseGoogle", 1, RegistryValueKind.DWord); key.SetValue("Language", "en", RegistryValueKind.String);
                key.SetValue(name, value, kind);
            }
            PreferencesSnapshot snapshot = AppPreferences.Load(hive, path, new CultureInfo("ko-KR"));
            Check(!snapshot.UseGoogle && snapshot.Language == "ko" && !String.IsNullOrEmpty(snapshot.ReadError), description + " with safe defaults and error");
            AppText.Language = "en";
            Check(!Regex.IsMatch(AppText.Translate(snapshot.ReadError), "[가-힣]"), description + " produces a translated preference diagnostic");
            using (RegistryKey key = hive.OpenSubKey(path)) Check(key.GetValueKind(name) == kind, description + " is not silently rewritten");
        }

        private static void TestFailedAccess(RegistryKey hive, string path)
        {
            AppPreferences.SetUseGoogle(hive, path, true); AppPreferences.SetLanguage(hive, path, "en");
            RegistryKey closed = hive.OpenSubKey(path); closed.Close();
            PreferencesSnapshot snapshot = AppPreferences.Load(closed, "Child", new CultureInfo("ko-KR"));
            Check(!snapshot.UseGoogle && snapshot.Language == "ko" && snapshot.ReadError != null, "read access failure never throws and returns safe defaults");
            bool threw = false; try { AppPreferences.SetUseGoogle(closed, "Child", false); } catch (Exception) { threw = true; }
            Check(threw, "write access failure is propagated");
            snapshot = AppPreferences.Load(hive, path, new CultureInfo("ko-KR"));
            Check(snapshot.UseGoogle && snapshot.Language == "en", "failed write does not report or persist a new setting");
        }

        private static void TestTranslations()
        {
            AppText.Language = "ko";
            Check(AppText.Text("한국어", "English") == "한국어", "Korean selection is immediate");
            Check(AppText.Translate("현재: 원래 연결로 복구됨") == "현재: 원래 연결로 복구됨", "Korean diagnostic retained");
            AppText.Language = "en";
            Check(AppText.Text("한국어", "English") == "English", "English selection is immediate");
            Check(AppText.Translate(null) == null && AppText.Translate("") == "", "null and empty diagnostics preserved");
            string path = @"C:\검증\Chrome 실행 파일을 찾을 수 없습니다.\자료.xml";
            string prefix = "설치 폴더에 이 도구가 소유하지 않은 파일이 있습니다: ";
            Check(AppText.Translate(prefix + path) == "The installation folder contains a file not owned by this tool: " + path, "translated diagnostic preserves Korean path verbatim");
            string nested = "상태 확인 필요: " + prefix + path;
            Check(AppText.Translate(nested) == "Status needs attention: The installation folder contains a file not owned by this tool: " + path, "nested app diagnostic translated without rewriting path");
            string systemDetail = "액세스가 거부되었습니다: C:\\문서\\파일.xml";
            Check(AppText.Translate("상태 확인 필요: " + systemDetail) == "Status needs attention: " + systemDetail, "OS error details remain unchanged");
            string failure = "연결 적용 중 문제가 발생했고 복구가 끝나지 않았습니다. 백업은 보존되어 있습니다. " + "Chrome 실행 파일을 찾을 수 없습니다." + " / 복구: " + prefix + path;
            Check(AppText.Translate(failure) == "Applying the connection failed, and rollback is incomplete. The backup has been preserved. The Chrome executable could not be found. / Restore: The installation folder contains a file not owned by this tool: " + path, "nested failure and rollback diagnostics both translated");
            string incomplete = "설정이 완전히 끝나지 않았습니다. 원래대로 복구해 주세요. Chrome 실행 파일을 찾을 수 없습니다.";
            Check(AppText.Translate(incomplete) == "Setup is incomplete. Please restore the original connection. The Chrome executable could not be found.", "stored incomplete-state diagnostic translated recursively");
            string migrationPath = @"C:\보관된 실행 파일의 지문이 변경되었습니다.\migration";
            string migration = "자동 업그레이드를 완료하지 못해 이전 파일로 되돌렸습니다. 보존된 백업: " + migrationPath + " / 보관된 실행 파일의 지문이 변경되었습니다.";
            Check(AppText.Translate(migration) == "Automatic upgrade failed and the previous files were restored. Preserved backup: " + migrationPath + " / A stored executable's fingerprint has changed.", "migration failure translates nested app diagnostic and preserves Korean backup path");
            migration = "자동 업그레이드와 이전 파일 복구를 완료하지 못했습니다. 보존된 백업: " + migrationPath + " / 보관된 실행 파일의 지문이 변경되었습니다. / 복구: state.xml: 최초 백업과 현재 상태 파일이 일치하지 않습니다. / " + systemDetail;
            Check(AppText.Translate(migration) == "Automatic upgrade and file rollback are incomplete. Preserved backup: " + migrationPath + " / A stored executable's fingerprint has changed. / Restore: state.xml: The original backup does not match the current state file. / " + systemDetail, "migration rollback translates filename diagnostics and preserves external OS details");
            Check(AppText.Translate("external " + prefix + path) == "external " + prefix + path, "unknown external message is never globally replaced");
            bool refused = false; try { AppText.Language = "fr"; } catch (ArgumentException) { refused = true; }
            Check(refused && AppText.Language == "en", "unsupported UI language does not change active language");
        }

        private static void AuditInstallerTranslations(string sourcePath)
        {
            AppText.Language = "en";
            string source = File.ReadAllText(sourcePath);
            HashSet<string> literals = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match match in Regex.Matches(source, "\"(?:\\\\.|[^\"\\\\])*\""))
            {
                string raw = match.Value.Substring(1, match.Value.Length - 2);
                // Nonlocalized verbatim registry paths are not C# escaped strings.
                if (Regex.IsMatch(raw, "[가-힣]")) literals.Add(Regex.Unescape(raw));
            }
            Check(literals.Count >= 40, "installer diagnostics discovered from owning source");
            foreach (string literal in literals)
            {
                string english = AppText.Translate(literal);
                Check(english != literal && !Regex.IsMatch(english, "[가-힣]"), "legacy diagnostic translated: " + literal);
            }
        }
    }
}
