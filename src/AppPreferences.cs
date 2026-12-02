using System;
using System.Globalization;
using Microsoft.Win32;

namespace SearchToChrome
{
    internal sealed class PreferencesSnapshot
    {
        public bool UseGoogle;
        public string Language;
        public string ReadError;
    }

    internal static class AppPreferences
    {
        internal const string RegistryPath = @"Software\TaskbarWebSearch\Preferences";

        public static PreferencesSnapshot Load()
        {
            CultureInfo culture = CultureInfo.CurrentUICulture;
            try
            {
                using (RegistryKey hive = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64))
                    return Load(hive, RegistryPath, culture);
            }
            catch (Exception ex) { return FailedRead(culture, ex); }
        }

        public static void SetUseGoogle(bool value)
        {
            using (RegistryKey hive = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64))
                SetUseGoogle(hive, RegistryPath, value);
        }

        public static void SetLanguage(string value)
        {
            ValidateLanguage(value);
            using (RegistryKey hive = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64))
                SetLanguage(hive, RegistryPath, value);
        }

        // Internal overloads allow isolated tests without a production storage override.
        internal static PreferencesSnapshot Load(RegistryKey hive, string path, CultureInfo culture)
        {
            try
            {
                PreferencesSnapshot result = Defaults(culture);
                using (RegistryKey key = hive.OpenSubKey(path, false))
                {
                    if (key == null) return result;
                    if (HasValue(key, "UseGoogle"))
                    {
                        if (key.GetValueKind("UseGoogle") != RegistryValueKind.DWord)
                            throw new InvalidOperationException("UseGoogle 설정은 DWORD 형식이어야 합니다.");
                        object raw = key.GetValue("UseGoogle", null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                        if (!(raw is int) || ((int)raw != 0 && (int)raw != 1))
                            throw new InvalidOperationException("UseGoogle 설정은 0 또는 1이어야 합니다.");
                        result.UseGoogle = (int)raw == 1;
                    }
                    if (HasValue(key, "Language"))
                    {
                        if (key.GetValueKind("Language") != RegistryValueKind.String)
                            throw new InvalidOperationException("Language 설정은 문자열 형식이어야 합니다.");
                        string language = key.GetValue("Language", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
                        ValidateLanguage(language);
                        result.Language = language;
                    }
                }
                return result;
            }
            catch (Exception ex) { return FailedRead(culture, ex); }
        }

        internal static void SetUseGoogle(RegistryKey hive, string path, bool value)
        { WriteAndVerify(hive, path, "UseGoogle", value ? 1 : 0, RegistryValueKind.DWord); }

        internal static void SetLanguage(RegistryKey hive, string path, string value)
        {
            ValidateLanguage(value);
            WriteAndVerify(hive, path, "Language", value, RegistryValueKind.String);
        }

        internal static PreferencesSnapshot Defaults(CultureInfo culture)
        {
            return new PreferencesSnapshot { UseGoogle = false, Language = culture != null && String.Equals(culture.TwoLetterISOLanguageName, "ko", StringComparison.OrdinalIgnoreCase) ? "ko" : "en", ReadError = null };
        }

        private static PreferencesSnapshot FailedRead(CultureInfo culture, Exception error)
        {
            PreferencesSnapshot result = Defaults(culture);
            result.ReadError = "설정을 읽지 못해 기본값을 사용합니다. " + error.Message;
            return result;
        }

        private static void ValidateLanguage(string value)
        {
            if (value != "ko" && value != "en")
                throw new ArgumentException("Language 설정은 ko 또는 en이어야 합니다.");
        }

        private static void WriteAndVerify(RegistryKey hive, string path, string name, object value, RegistryValueKind kind)
        {
            using (RegistryKey key = hive.CreateSubKey(path, RegistryKeyPermissionCheck.ReadWriteSubTree))
            {
                if (key == null) throw new InvalidOperationException("설정 저장 위치를 열지 못했습니다.");
                key.SetValue(name, value, kind);
                key.Flush();
            }
            using (RegistryKey check = hive.OpenSubKey(path, false))
            {
                if (check == null || !HasValue(check, name) || check.GetValueKind(name) != kind || !Object.Equals(check.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames), value))
                    throw new InvalidOperationException("저장한 설정을 다시 확인하지 못했습니다: " + name);
            }
        }

        private static bool HasValue(RegistryKey key, string name)
        {
            foreach (string existing in key.GetValueNames())
                if (String.Equals(existing, name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }
}
