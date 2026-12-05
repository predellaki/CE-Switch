using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Principal;
using System.Text;
using System.Windows.Forms;

[assembly: AssemblyTitle("Windows 검색 브라우저")]
[assembly: AssemblyDescription("Windows 웹 검색을 Chrome과 선택한 검색 엔진으로 연결하고 전체 연결을 원래대로 복구합니다.")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]

namespace SearchToChrome {
    internal static class Program {
        internal static string UserSid { get { return WindowsIdentity.GetCurrent().User.Value; } }
        [STAThread] static int Main(string[] args) {
            try {
                AppText.Language = AppPreferences.Load().Language;
                if (args.Length > 0 && args[0] == "--route") return Route(args.Skip(1).ToArray());
                if (args.Length > 0 && (args[0] == "--apply" || args[0] == "--restore")) {
                    bool apply=args[0]=="--apply";
                    bool useGoogle=false,blockEdgeUpdates=false;
                    if ((apply?(args.Length<3 || args.Length>5):args.Length!=2) || args[1] != UserSid)
                        throw new InvalidOperationException(AppText.Text("설정을 시작한 Windows 계정으로 관리자 확인을 진행해 주세요.", "Approve administrator access using the Windows account that started this operation."));
                    if(apply && args.Length>=4 && !Boolean.TryParse(args[3],out useGoogle))
                        throw new InvalidOperationException(AppText.Text("Google 검색 옵션을 확인하지 못했습니다.", "The Google search option is invalid."));
                    if(apply && args.Length==5 && !Boolean.TryParse(args[4],out blockEdgeUpdates))
                        throw new InvalidOperationException(AppText.Text("Edge 업데이트 차단 옵션을 확인하지 못했습니다.", "The Edge update blocking option is invalid."));
                    if (!(new WindowsPrincipal(WindowsIdentity.GetCurrent())).IsInRole(WindowsBuiltInRole.Administrator))
                        throw new InvalidOperationException(AppText.Text("이 작업에는 관리자 권한이 필요합니다.", "Administrator access is required for this operation."));
                    if (apply) {
                        Installation.UpgradeIfNeeded(args[1]);
                        ConnectionSettings.Apply(args[1], args[2],useGoogle,blockEdgeUpdates);
                    }
                    else ConnectionSettings.Restore(args[1]);
                    return 0;
                }
                if (args.Length != 0) return 2;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MainForm());
                return 0;
            } catch (Exception ex) {
                MessageBox.Show(AppText.Translate(ex.Message), AppText.Text("Windows 검색 브라우저", "Windows Search Browser"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }
        static int Route(string[] args) {
            // This IFEO hook belongs only to our private Microsoft-signed URL stub.
            if (args.Length < 2 || !String.Equals(Path.GetFullPath(args[0]), Installation.StubPath, StringComparison.OrdinalIgnoreCase)) return 2;
            string[] original = args.Skip(1).ToArray();
            string searchUrl;
            string chrome = null;
            try { chrome = Installation.GetConfiguredChrome(UserSid); } catch { /* Still allow ordinary Edge fallback. */ }
            if (chrome != null && File.Exists(chrome) && SearchRouting.TryGetWebSearchUrl(original, AppPreferences.Load().UseGoogle, out searchUrl)) {
                try { Launch(chrome, SearchRouting.QuoteArgument(searchUrl)); return 0; }
                catch { /* A failed Chrome launch must not swallow the original request. */ }
            }
            string edge = BrowserPaths.FindEdge();
            if (edge == null) throw new FileNotFoundException(AppText.Text("Microsoft Edge 실행 파일을 찾을 수 없습니다. 도구에서 원래대로 복구를 선택해 주세요.", "Microsoft Edge could not be found. Choose Restore original in the tool."));
            // Edge's --single-argument reads the RAW remainder, unlike CRT argv parsing.
            // Its own Windows registration leaves %1 unquoted. Re-quoting opens a blank tab.
            // The stub registration passes exactly one URI/file; CreateProcess uses no shell.
            if (original.Length != 1) throw new InvalidOperationException(AppText.Text("원래 링크를 확인하지 못했습니다.", "The original link could not be identified."));
            Launch(edge, "--single-argument " + original[0]);
            return 0;
        }
        static void Launch(string path, string arguments) {
            using (Process p = Process.Start(new ProcessStartInfo(path, arguments) {
                UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(path)
            })) { if (p == null) throw new InvalidOperationException(AppText.Text("브라우저를 실행하지 못했습니다.", "The browser could not be started.")); }
        }
    }
}
