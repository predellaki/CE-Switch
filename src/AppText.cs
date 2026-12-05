using System;
using System.Globalization;

namespace SearchToChrome
{
    internal static class AppText
    {
        private static string language = AppPreferences.Defaults(CultureInfo.CurrentUICulture).Language;

        public static string Language
        {
            get { return language; }
            set
            {
                if (value != "ko" && value != "en") throw new ArgumentException("Language must be ko or en.");
                language = value;
            }
        }

        public static string Text(string korean, string english)
        { return language == "ko" ? korean : english; }

        private sealed class Translation
        {
            internal string Korean, English;
            // 0: keep appended technical data verbatim; 1: appended app diagnostic;
            // 2: known installer failure + optional rollback diagnostic;
            // 3: migration backup path + failure and optional file rollback diagnostics.
            internal int Tail;
            internal Translation(string korean, string english, int tail)
            { Korean = korean; English = english; Tail = tail; }
        }

        private static readonly Translation[] Diagnostics = new Translation[]
        {
            new Translation("현재: 원래 연결 · Chrome로 연결할 수 있습니다.", "Current: original connection · Ready to connect to Chrome.", 0),
            new Translation("현재: Windows 웹 검색 → Chrome", "Current: Windows web search → Chrome", 0),
            new Translation("현재: Chrome 연결 복구 필요 · Chrome로 연결을 눌러 연결을 다시 적용해 주세요.", "Current: Chrome connection needs repair. Click Connect to Chrome to reapply it.", 0),
            new Translation("Chrome 연결 설정은 보존되어 있지만 다른 프로그램이 연결 값을 변경했습니다. 변경된 값을 확인해 주세요.", "The Chrome configuration is preserved, but another program changed an association. Review the changed value.", 0),
            new Translation("연결 복구 결과를 확인하지 못했습니다.", "The repaired connection could not be verified.", 0),
            new Translation("Chrome 연결을 다시 적용하지 못했고 이번 변경의 복구가 끝나지 않았습니다. 최초 백업과 다른 프로그램의 값은 보존했습니다. ", "Reapplying Chrome failed and rollback is incomplete. The original backup and values owned by other programs were preserved. ", 2),
            new Translation("Chrome 연결을 다시 적용하지 못해 이번 변경을 이전 상태로 되돌렸습니다. ", "Reapplying Chrome failed. This operation's changes were rolled back. ", 1),
            new Translation("다른 프로그램이 연결 값을 변경했습니다. 기존 값을 덮어쓰지 않습니다.", "Another program changed an association. The existing value will not be overwritten.", 0),
            new Translation("현재: 원래 연결로 복구됨", "Current: original connection restored", 0),
            new Translation("설정이 완전히 끝나지 않았습니다. 원래대로 복구해 주세요.", "Setup is incomplete. Please restore the original connection.", 2),
            new Translation("상태 확인 필요: ", "Status needs attention: ", 1),
            new Translation("Chrome 실행 파일을 찾을 수 없습니다.", "The Chrome executable could not be found.", 0),
            new Translation("다른 버전의 실행 파일이 이미 보관되어 있습니다. 이 버전은 기존 파일을 덮어쓰지 않습니다.", "A different version is already stored. This version will not overwrite the existing files.", 0),
            new Translation("새 버전의 연결 구성요소가 기존 설치와 다릅니다. 자동 업그레이드를 중단했습니다.", "The new connection component differs from the installed one. Automatic upgrade was stopped.", 0),
            new Translation("자동 업그레이드가 지원되는 기존 CE Switch 버전이 아닙니다. 기존 파일을 보존했습니다.", "This installed CE Switch version cannot be upgraded automatically. Existing files were preserved.", 0),
            new Translation("업그레이드 백업 폴더가 이미 존재합니다.", "The upgrade backup folder already exists.", 0),
            new Translation("자동 업그레이드와 이전 파일 복구를 완료하지 못했습니다. 보존된 백업: ", "Automatic upgrade and file rollback are incomplete. Preserved backup: ", 3),
            new Translation("자동 업그레이드를 완료하지 못해 이전 파일로 되돌렸습니다. 보존된 백업: ", "Automatic upgrade failed and the previous files were restored. Preserved backup: ", 3),
            new Translation("설치 파일을 교체할 수 없습니다. 실행 중인 이전 CE Switch를 닫고 다시 눌러 주세요. ", "An installation file could not be replaced. Close the running older CE Switch and try again. ", 0),
            new Translation("업그레이드 파일의 지문을 확인하지 못했습니다.", "The upgrade file fingerprint could not be verified.", 0),
            new Translation("업그레이드 준비 중 기존 설정이 달라졌습니다. 설치 파일을 보존했습니다.", "Existing settings changed while preparing the upgrade. Installation files were preserved.", 0),
            new Translation("이전 설정이 끝나지 않았습니다. 먼저 원래대로 복구해 주세요.", "The previous setup is incomplete. Restore the original connection first.", 0),
            new Translation("연결 적용 중 문제가 발생했고 복구가 끝나지 않았습니다. 백업은 보존되어 있습니다. ", "Applying the connection failed, and rollback is incomplete. The backup has been preserved. ", 2),
            new Translation("연결을 적용하지 못해 Windows 설정을 원래 상태로 되돌렸습니다. ", "The connection could not be applied. Windows settings were restored to their original state. ", 1),
            new Translation("복구를 완료하지 못했습니다. 다른 프로그램이 바꾼 값과 백업은 그대로 보존했습니다. ", "Restoration could not be completed. Values changed by other programs and the backup have been preserved. ", 1),
            new Translation(" / 복구: ", " / Restore: ", 1),
            new Translation("적용 직전에 설정이 변경되었습니다: ", "A setting changed immediately before applying: ", 0),
            new Translation("설정 기록을 확인하지 못했습니다: ", "The written setting could not be verified: ", 0),
            new Translation("다른 프로그램이 값을 변경했습니다: ", "Another program changed a value: ", 0),
            new Translation("복구할 키를 찾을 수 없습니다: ", "The registry key to restore could not be found: ", 0),
            new Translation("복구 값 확인에 실패했습니다: ", "The restored value could not be verified: ", 0),
            new Translation("이후 추가된 다른 IFEO 필터가 있어 공용 UseFilter 값을 복구할 수 없습니다.", "Another IFEO filter was added after setup. The shared UseFilter value cannot be restored.", 0),
            new Translation("저장된 상태와 Windows 설정이 다릅니다: ", "Windows settings do not match the saved state: ", 0),
            new Translation("원래 사용자의 레지스트리가 열려 있지 않습니다.", "The original user's registry hive is not loaded.", 0),
            new Translation("기존 ie_to_edge_stub Debugger 설정과 충돌합니다.", "The existing ie_to_edge_stub Debugger setting conflicts with this setup.", 0),
            new Translation("기존 ie_to_edge_stub UseFilter 설정과 충돌합니다.", "The existing ie_to_edge_stub UseFilter setting conflicts with this setup.", 0),
            new Translation("같은 이름의 TaskbarWebSearch 필터가 이미 있습니다.", "A TaskbarWebSearch filter with the same name already exists.", 0),
            new Translation("다른 프로그램이 공용 ie_to_edge_stub Debugger 설정을 추가했습니다.", "Another program added a shared ie_to_edge_stub Debugger setting.", 0),
            new Translation("보관된 실행 파일이 없거나 파일 종류가 변경되었습니다.", "A stored executable is missing or its file type has changed.", 0),
            new Translation("보관된 실행 파일의 지문이 변경되었습니다.", "A stored executable's fingerprint has changed.", 0),
            new Translation("설치 위치가 다른 폴더로 연결되어 있습니다.", "The installation location is a link to another folder.", 0),
            new Translation("설치 폴더에 이 도구가 소유하지 않은 파일이 있습니다: ", "The installation folder contains a file not owned by this tool: ", 0),
            new Translation("설치 파일의 종류가 예상과 다릅니다: ", "An installation file has an unexpected type: ", 0),
            new Translation("최초 백업과 현재 상태 파일이 일치하지 않습니다.", "The original backup does not match the current state file.", 0),
            new Translation("이 설정은 다른 Windows 사용자에게 속해 있습니다.", "This configuration belongs to another Windows user.", 0),
            new Translation("상태 파일의 형식을 확인할 수 없습니다.", "The state file format could not be verified.", 0),
            new Translation("상태 파일의 설정 대상이 이 도구와 다릅니다.", "The state file targets do not match this tool.", 0),
            new Translation("상태 파일의 생성 키 목록이 잘못되었습니다.", "The state file's list of created registry keys is invalid.", 0),
            new Translation("기존 설치 폴더의 소유권과 백업을 확인할 수 없습니다.", "Ownership and backup of the existing installation folder could not be verified.", 0),
            new Translation("최초 백업 파일은 덮어쓸 수 없습니다.", "The original backup file cannot be overwritten.", 0),
            new Translation("지원하지 않는 백업 형식입니다.", "This backup format is not supported.", 0),
            new Translation("백업에 알 수 없는 항목이 있습니다.", "The backup contains an unknown entry.", 0),
            new Translation("지원하지 않는 기존 레지스트리 값 형식입니다.", "An existing registry value has an unsupported type.", 0),
            new Translation("지원하지 않는 백업 값 형식입니다.", "A backed-up value has an unsupported type.", 0),
            new Translation("지원하지 않는 레지스트리 하이브입니다.", "This registry hive is not supported.", 0),
            new Translation("Windows 사용자 식별자가 잘못되었습니다.", "The Windows user identifier is invalid.", 0),
            new Translation("설정 변경에는 관리자 권한이 필요합니다.", "Administrator access is required to change these settings.", 0),
            new Translation("실행 파일에 연결 구성요소가 포함되어 있지 않습니다.", "The executable does not contain the connection component.", 0),
            new Translation("다른 연결 또는 복구 작업이 진행 중입니다.", "Another connection or restore operation is in progress.", 0),
            new Translation("설정을 읽지 못해 기본값을 사용합니다. ", "Preferences could not be read. Default values are being used. ", 1),
            new Translation("UseGoogle 설정은 DWORD 형식이어야 합니다.", "The UseGoogle preference must be a DWORD.", 0),
            new Translation("UseGoogle 설정은 0 또는 1이어야 합니다.", "The UseGoogle preference must be 0 or 1.", 0),
            new Translation("Language 설정은 문자열 형식이어야 합니다.", "The Language preference must be a string.", 0),
            new Translation("Language 설정은 ko 또는 en이어야 합니다.", "The Language preference must be ko or en.", 0),
            new Translation("설정 저장 위치를 열지 못했습니다.", "The preferences storage location could not be opened.", 0),
            new Translation("저장한 설정을 다시 확인하지 못했습니다: ", "The saved preference could not be verified: ", 0)
        };

        public static string Translate(string message)
        { return language == "ko" || message == null ? message : TranslateEnglish(message, 0); }

        private static string TranslateEnglish(string message, int depth)
        {
            if (depth > 32 || String.IsNullOrEmpty(message)) return message;
            // Preserve whitespace used before a nested stored diagnostic.
            int start = 0;
            while (start < message.Length && Char.IsWhiteSpace(message[start])) start++;
            if (start != 0 && !message.StartsWith(" / 복구: ", StringComparison.Ordinal))
                return message.Substring(0, start) + TranslateEnglish(message.Substring(start), depth + 1);
            foreach (Translation entry in Diagnostics)
            {
                if (!message.StartsWith(entry.Korean, StringComparison.Ordinal)) continue;
                string remainder = message.Substring(entry.Korean.Length);
                if (entry.Tail == 1) remainder = TranslateEnglish(remainder, depth + 1);
                else if (entry.Tail == 2) remainder = TranslateRecoveryDetails(remainder, depth + 1);
                else if (entry.Tail == 3) remainder = TranslateMigrationDetails(remainder, depth + 1);
                return entry.English + remainder;
            }
            // Unknown messages are OS/external details. Never rewrite their paths or text.
            return message;
        }

        private static string TranslateRecoveryDetails(string message, int depth)
        {
            const string separator = " / 복구: ";
            int split = message.LastIndexOf(separator, StringComparison.Ordinal);
            if (split < 0) return TranslateEnglish(message, depth + 1);
            return TranslateEnglish(message.Substring(0, split), depth + 1) + " / Restore: " + TranslateEnglish(message.Substring(split + separator.Length), depth + 1);
        }

        private static string TranslateMigrationDetails(string message, int depth)
        {
            // UpgradeFiles produces a normalized Windows path first. Preserve it verbatim.
            int pathEnd = message.IndexOf(" / ", StringComparison.Ordinal);
            if (pathEnd < 0) return message;
            string path = message.Substring(0, pathEnd + 3);
            string details = message.Substring(pathEnd + 3);
            const string separator = " / 복구: ";
            int split = details.IndexOf(separator, StringComparison.Ordinal);
            if (split < 0) return path + TranslateEnglish(details, depth + 1);
            string[] rollbacks = details.Substring(split + separator.Length).Split(new[] { " / " }, StringSplitOptions.None);
            string[] files = { "SearchToChrome.exe", "state.xml", "backup.xml", "ie_to_edge_stub.exe" };
            for (int i = 0; i < rollbacks.Length; i++)
            {
                string prefix = "";
                foreach (string file in files)
                    if (rollbacks[i].StartsWith(file + ": ", StringComparison.Ordinal)) { prefix = file + ": "; break; }
                rollbacks[i] = prefix + TranslateEnglish(rollbacks[i].Substring(prefix.Length), depth + 1);
            }
            return path + TranslateEnglish(details.Substring(0, split), depth + 1) + " / Restore: " + String.Join(" / ", rollbacks);
        }
    }
}
