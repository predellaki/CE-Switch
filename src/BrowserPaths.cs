using System;
using System.IO;
using Microsoft.Win32;

namespace SearchToChrome {
    internal static class BrowserPaths {
        public static string FindChrome() {
            return Find("chrome.exe", new string[] {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Google\Chrome\Application\chrome.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Google\Chrome\Application\chrome.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Google\Chrome\Application\chrome.exe")
            });
        }
        public static string FindEdge() {
            return Find("msedge.exe", new string[] {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft\Edge\Application\msedge.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Microsoft\Edge\Application\msedge.exe")
            });
        }
        static string Find(string name, string[] alternatives) {
            foreach (RegistryHive hive in new RegistryHive[] {RegistryHive.CurrentUser, RegistryHive.LocalMachine}) {
                foreach (RegistryView view in new RegistryView[] {RegistryView.Registry64, RegistryView.Registry32}) {
                    using (RegistryKey root = RegistryKey.OpenBaseKey(hive, view))
                    using (RegistryKey key = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + name)) {
                        string path = key == null ? null : key.GetValue(null) as string;
                        if (!String.IsNullOrWhiteSpace(path)) {
                            path = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
                            if (File.Exists(path) && String.Equals(Path.GetFileName(path), name, StringComparison.OrdinalIgnoreCase)) return path;
                        }
                    }
                }
            }
            foreach (string path in alternatives) if (File.Exists(path)) return path;
            return null;
        }
    }
}
