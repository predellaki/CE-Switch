#if UI_DRAFT_TESTS
// Isolated form harness: compile with MainForm.cs, AppText.cs and SearchRouting.cs only.
// The fake backends below have no registry or worker mutation capabilities.
using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace SearchToChrome {
    internal sealed class PreferencesSnapshot { public bool UseGoogle; public string Language; public string ReadError=null; }
    internal static class AppPreferences {
        public static PreferencesSnapshot Saved=new PreferencesSnapshot {Language="ko"};
        public static int LanguageWrites;
        public static PreferencesSnapshot Load(){return Saved;}
        public static PreferencesSnapshot Defaults(CultureInfo culture){return new PreferencesSnapshot {Language="en"};}
        public static void SetLanguage(string value){LanguageWrites++;Saved.Language=value;}
    }
    internal sealed class InstallStatus { public bool Applied, CanApply, CanRestore; public string Message; }
    internal static class Installation {
        public static InstallStatus Status;
        public static InstallStatus GetStatus(string sid){return Status;}
    }
    internal sealed class UpdateBlockStatus { public bool Blocked, CanRestore; public string Message, ReadError; }
    internal static class EdgeUpdateControl {
        public static UpdateBlockStatus Status;
        public static int Reads;
        public static UpdateBlockStatus GetStatus(string sid){Reads++;return Status;}
    }
    internal static class BrowserPaths { public static string Chrome=@"C:\Test Chrome\chrome.exe"; public static string FindChrome(){return Chrome;} }
    internal static class Program { public static string UserSid="S-1-5-21-isolated-test"; }

    internal static class UiDraftTests {
        static int passed;
        static readonly BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
        static string output;
        static T Field<T>(MainForm f,string name){return (T)typeof(MainForm).GetField(name,Private).GetValue(f);}
        static void Set(MainForm f,string name,object value){typeof(MainForm).GetField(name,Private).SetValue(f,value);}
        static object Call(MainForm f,string name,params object[] args){return typeof(MainForm).GetMethod(name,Private).Invoke(f,args);}
        static void Check(bool value,string name){if(!value)throw new Exception("FAIL "+name);passed++;Console.WriteLine("PASS "+name);}
        static void Reset(bool applied,bool google,bool blocked) {
            AppPreferences.Saved=new PreferencesSnapshot {Language="ko",UseGoogle=google};AppPreferences.LanguageWrites=0;
            Installation.Status=new InstallStatus {Applied=applied,CanApply=!applied,CanRestore=applied,Message="현재: 원래 연결 · Chrome로 연결할 수 있습니다."};
            EdgeUpdateControl.Status=new UpdateBlockStatus {Blocked=blocked,CanRestore=blocked};EdgeUpdateControl.Reads=0;
            BrowserPaths.Chrome=@"C:\Test Chrome\chrome.exe";
        }
        static MainForm Form(){MainForm f=new MainForm();f.StartPosition=FormStartPosition.Manual;f.Location=new Point(-32000,-32000);f.ShowInTaskbar=false;f.Show();Call(f,"RefreshStatus");Layout(f);return f;}
        static void Layout(Control c){c.PerformLayout();foreach(Control child in c.Controls)Layout(child);}
        static void Shot(MainForm f,string name) {
            Layout(f);
            using(Bitmap bitmap=new Bitmap(f.ClientSize.Width,f.ClientSize.Height)) {
                // Render the actual root panel of this offscreen, fake-backed test form.
                f.Controls[0].DrawToBitmap(bitmap,new Rectangle(Point.Empty,bitmap.Size));
                bitmap.Save(Path.Combine(output,name+".png"),System.Drawing.Imaging.ImageFormat.Png);
            }
        }
        static void Drafts(MainForm f,bool google,bool block,string name){Check(Field<bool>(f,"useGoogle")==google && Field<bool>(f,"blockEdgeUpdates")==block,name);}
        [STAThread] public static int Main(string[] args) {
            try {
                output=Path.GetFullPath(args.Length>0?args[0]:"artifacts/ui-r7-tests");Directory.CreateDirectory(output);
                Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
                TestDrafts();TestRestoration();TestLayout();TestArguments();
                Console.WriteLine("TOTAL "+passed+" PASS; isolated fake backends; no OS changes or worker launches");return 0;
            } catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
        }
        static void TestDrafts() {
            Reset(true,false,false);
            using(MainForm f=Form()) {
                Check(!Field<bool>(f,"pendingChoice") && !Field<Button>(f,"chromeButton").Enabled,"applied state starts with no draft and Connect disabled");
                CheckBox google=Field<CheckBox>(f,"googleCheckBox"),update=Field<CheckBox>(f,"updateCheckBox");
                update.Checked=true;
                Check(Field<bool>(f,"pendingChoice") && Field<Button>(f,"chromeButton").Enabled,"update-only draft enables Connect");
                Check(!EdgeUpdateControl.Status.Blocked && !AppPreferences.Saved.UseGoogle && AppPreferences.LanguageWrites==0,"checkboxes leave all applied settings untouched");
                Check(Field<Label>(f,"statusLabel").Text.Contains("차단 미적용") && Field<Label>(f,"resultLabel").Text.Contains("차단 (자동·수동)"),"status separates applied update setting from pending block choice");
                google.Checked=true;update.Checked=false;
                Check(Field<bool>(f,"pendingChoice"),"Google draft keeps pending OR true when update draft is reverted");
                google.Checked=false;
                Check(!Field<bool>(f,"pendingChoice"),"reverting both choices clears pending state");
                google.Checked=true;update.Checked=true;
                for(int i=0;i<6;i++) {
                    Field<ComboBox>(f,"languageComboBox").SelectedIndex=i%2;
                    typeof(MainForm).GetMethod("OnActivated",Private).Invoke(f,new object[]{EventArgs.Empty});
                }
                Drafts(f,true,true,"language changes and activation preserve both drafts");
                Check(!AppPreferences.Saved.UseGoogle && !EdgeUpdateControl.Status.Blocked,"language changes do not persist drafts");
                Check(update.Text=="Block Edge automatic updates (&U)" && update.AccessibleDescription.Contains("automatic and manual"),"English checkbox polarity and accessible explanation");
                Call(f,"CompleteWorker",true,1);Call(f,"RefreshStatus");
                Drafts(f,true,true,"failed apply preserves both drafts");
                FieldInfo result=typeof(MainForm).GetField("result",Private);result.SetValue(f,Enum.Parse(result.FieldType,"Cancelled"));Call(f,"RefreshStatus");
                Drafts(f,true,true,"cancelled-result refresh preserves both drafts");
                Set(f,"busy",true);Call(f,"RenderState");
                Check(!google.Enabled && !update.Enabled && !Field<Button>(f,"chromeButton").Enabled && !Field<Button>(f,"restoreButton").Enabled && Field<ComboBox>(f,"languageComboBox").Enabled,"busy disables actions and both choices while language remains usable");
                Set(f,"busy",false);
                AppPreferences.Saved.UseGoogle=true;EdgeUpdateControl.Status.Blocked=true;EdgeUpdateControl.Status.CanRestore=true;
                Call(f,"CompleteWorker",true,0);Call(f,"RefreshStatus");
                Drafts(f,true,true,"successful apply synchronizes both applied choices");
                Check(!Field<bool>(f,"pendingChoice"),"successful apply clears pending differences");
                update.Checked=false;
                Check(Field<Label>(f,"resultLabel").Text.Contains("Restore pre-block"),"unchecked pending update choice clearly restores prior configuration");
            }
        }
        static void TestRestoration() {
            Reset(false,false,false);EdgeUpdateControl.Status.CanRestore=true;EdgeUpdateControl.Status.Message="Partial block requires restore";
            using(MainForm f=Form()) {
                Check(Field<Button>(f,"restoreButton").Enabled,"owned partial update state enables Restore without installed connection");
                Check(Field<Label>(f,"statusLabel").Text.Contains("Partial block requires restore"),"incomplete update state is visible");
                Field<CheckBox>(f,"googleCheckBox").Checked=true;Field<CheckBox>(f,"updateCheckBox").Checked=true;
                Field<ComboBox>(f,"languageComboBox").SelectedIndex=1;
                Call(f,"CompleteWorker",false,1);Call(f,"RefreshStatus");
                Drafts(f,true,true,"failed Restore preserves drafts");
                Check(Field<bool>(f,"restoreRetryRequired"),"failed Restore marks retry needed");
                EdgeUpdateControl.Status.CanRestore=false;
                Field<CheckBox>(f,"googleCheckBox").Checked=false;Field<CheckBox>(f,"updateCheckBox").Checked=false;
                Check(Field<Button>(f,"restoreButton").Enabled,"Restore retry remains enabled after other restore reasons disappear");
                Field<CheckBox>(f,"googleCheckBox").Checked=true;Field<CheckBox>(f,"updateCheckBox").Checked=true;
                Call(f,"CompleteWorker",false,0);Call(f,"RefreshStatus");
                Drafts(f,false,false,"successful Restore resets both drafts from restored settings");
                Check(AppPreferences.Saved.Language=="en" && Field<ComboBox>(f,"languageComboBox").SelectedIndex==1,"Restore success preserves selected language");
                Check(!Field<bool>(f,"pendingChoice") && !Field<bool>(f,"restoreRetryRequired"),"successful Restore clears pending and retry state");
                EdgeUpdateControl.Status.ReadError="test update read failure";Call(f,"RefreshStatus");
                Check(Field<Label>(f,"statusLabel").Text.Contains("status check failed") && Field<Label>(f,"statusLabel").Text.Contains("test update read failure"),"update read failure shown as unknown instead of applied success");
                Installation.Status.CanApply=true;Installation.Status.CanRestore=true;Call(f,"RefreshStatus");
                Check(Field<Button>(f,"chromeButton").Enabled,"repairable connection can reconnect without checkbox changes");
                BrowserPaths.Chrome=null;Call(f,"RefreshStatus");
                Check(!Field<Button>(f,"chromeButton").Enabled && Field<Button>(f,"restoreButton").Enabled,"missing Chrome prevents apply but allows restoration");
            }
        }
        static void TestLayout() {
            Reset(true,false,false);
            using(MainForm f=Form()) {
                float dpiScale=f.CurrentAutoScaleDimensions.Width/96F;
                Check(Math.Abs(f.ClientSize.Width-600*dpiScale)<=1 && Math.Abs(f.ClientSize.Height-450*dpiScale)<=1,"client size follows 600 by 450 logical pixels at "+f.CurrentAutoScaleDimensions.Width+" DPI");
                Control google=Field<CheckBox>(f,"googleCheckBox"),update=Field<CheckBox>(f,"updateCheckBox");
                Check(update.Top>=google.Bottom && update.Parent==google.Parent,"update checkbox occupies distinct row below Google");
                Check(Field<Button>(f,"chromeButton").TabIndex==0 && Field<Button>(f,"restoreButton").TabIndex==1 && google.TabIndex==1 && update.TabIndex==2 && Field<Panel>(f,"bodyPanel").TabIndex<Field<TableLayoutPanel>(f,"footerLayout").TabIndex,"tab hierarchy orders Connect Restore Google Update then language");
                Check(CountButtons(f)==2,"only two primary buttons remain");
                Shot(f,"ko-applied");
                Field<CheckBox>(f,"googleCheckBox").Checked=true;Field<CheckBox>(f,"updateCheckBox").Checked=true;
                Shot(f,"ko-pending");Field<ComboBox>(f,"languageComboBox").SelectedIndex=1;Shot(f,"en-pending");
                ComboBox language=Field<ComboBox>(f,"languageComboBox");TableLayoutPanel footer=Field<TableLayoutPanel>(f,"footerLayout");
                Check(language.Right<=footer.ClientSize.Width && language.Right>=footer.ClientSize.Width-2,"language selector stays at footer right edge");
                Console.WriteLine("LAYOUT footer="+footer.Bounds+" language="+language.Bounds+" body="+Field<Panel>(f,"bodyPanel").Bounds+" content="+Field<TableLayoutPanel>(f,"contentLayout").Bounds+" scroll="+Field<Panel>(f,"bodyPanel").AutoScrollPosition);
                Check(language.Bottom<=footer.ClientSize.Height,"language selector remains within footer");
                f.Scale(new SizeF(1.5F,1.5F));Layout(f);Shot(f,"en-pending-scale150");
                Check(update.Top>=google.Bottom,"150 percent control scaling preserves checkbox row separation");
                Check(Field<Panel>(f,"bodyPanel").AutoScroll,"overflow remains scrollable without moving footer");
            }
        }
        static int CountButtons(Control root){int n=root is Button?1:0;foreach(Control child in root.Controls)n+=CountButtons(child);return n;}
        static void TestArguments() {
            MethodInfo build=typeof(MainForm).GetMethod("BuildWorkerArguments",BindingFlags.Static|BindingFlags.NonPublic);
            foreach(bool google in new[]{false,true})foreach(bool block in new[]{false,true}) {
                string args=(string)build.Invoke(null,new object[]{true,@"C:\Test Chrome\chrome.exe",google,block});
                Check(args=="--apply "+SearchRouting.QuoteArgument(Program.UserSid)+" "+SearchRouting.QuoteArgument(@"C:\Test Chrome\chrome.exe")+" "+google.ToString().ToLowerInvariant()+" "+block.ToString().ToLowerInvariant(),"worker arguments capture Google="+google+" block="+block);
                string restore=(string)build.Invoke(null,new object[]{false,null,google,block});
                Check(restore=="--restore "+SearchRouting.QuoteArgument(Program.UserSid),"Restore arguments ignore both drafts "+google+"/"+block);
            }
        }
    }
}
#endif
