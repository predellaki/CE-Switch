using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SearchToChrome {
    internal sealed class MainForm : Form {
        readonly Button chromeButton = new Button();
        readonly Button restoreButton = new Button();
        readonly CheckBox googleCheckBox = new CheckBox();
        readonly ComboBox languageComboBox = new ComboBox();
        readonly Label titleLabel = new Label();
        readonly Label descriptionLabel = new Label();
        readonly Label statusLabel = new Label();
        readonly Label resultLabel = new Label();
        readonly Label adminLabel = new Label();
        readonly Panel bodyPanel = new Panel();
        readonly TableLayoutPanel contentLayout = new TableLayoutPanel();
        readonly TableLayoutPanel footerLayout = new TableLayoutPanel();
        bool busy, applying, closeAfterWork, updatingControls, readyForWrap;
        bool useGoogle, appliedUseGoogle, pendingChoice, choiceInitialized, restoreRetryRequired;
        string language;
        InstallStatus installation;
        ResultKind result;
        string resultDetail;
        enum ResultKind { None, Applied, Restored, Cancelled, Incomplete, Error, LanguageSaveError, PreferenceReadError }

        public MainForm() {
            SuspendLayout();
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(typeof(MainForm).Assembly.Location);
            Font = new Font("Malgun Gothic",10F);
            ClientSize = new Size(600,410);
            MinimumSize = new Size(616,449);
            StartPosition = FormStartPosition.CenterScreen;
            MaximizeBox = false;
            BackColor = SystemColors.Window;
            ForeColor = SystemColors.WindowText;
            var root = new TableLayoutPanel { Dock=DockStyle.Fill, Padding=new Padding(24), ColumnCount=1, RowCount=2 };
            root.SuspendLayout();
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            root.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            bodyPanel.Dock=DockStyle.Fill; bodyPanel.AutoScroll=true; bodyPanel.Margin=Padding.Empty; bodyPanel.TabIndex=0;
            contentLayout.SuspendLayout();
            contentLayout.Dock=DockStyle.Top; contentLayout.AutoSize=true; contentLayout.AutoSizeMode=AutoSizeMode.GrowAndShrink;
            contentLayout.ColumnCount=1; contentLayout.RowCount=6; contentLayout.Margin=Padding.Empty;
            contentLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            for(int i=0;i<6;i++) contentLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            titleLabel.AutoSize=true; titleLabel.Font=new Font(Font.FontFamily,17F,FontStyle.Bold); titleLabel.Margin=new Padding(0,0,0,6);
            descriptionLabel.AutoSize=true; descriptionLabel.Margin=new Padding(0,0,0,14);
            statusLabel.AutoSize=true; statusLabel.Dock=DockStyle.Top; statusLabel.Padding=new Padding(12); statusLabel.MinimumSize=new Size(0,54); statusLabel.Margin=new Padding(0,0,0,14); statusLabel.BackColor=SystemColors.Control;
            contentLayout.Controls.Add(titleLabel,0,0); contentLayout.Controls.Add(descriptionLabel,0,1); contentLayout.Controls.Add(statusLabel,0,2);
            var buttons=new TableLayoutPanel { Dock=DockStyle.Top, AutoSize=true, ColumnCount=2, RowCount=1, Margin=new Padding(0,0,0,14), TabIndex=0 };
            buttons.SuspendLayout();
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50)); buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
            chromeButton.Dock=restoreButton.Dock=DockStyle.Fill; chromeButton.Height=restoreButton.Height=48;
            chromeButton.Margin=new Padding(0,0,6,0); restoreButton.Margin=new Padding(6,0,0,0);
            chromeButton.UseVisualStyleBackColor=restoreButton.UseVisualStyleBackColor=true;
            chromeButton.TabIndex=0; restoreButton.TabIndex=1;
            buttons.Controls.Add(chromeButton,0,0); buttons.Controls.Add(restoreButton,1,0); contentLayout.Controls.Add(buttons,0,3);
            googleCheckBox.AutoSize=true; googleCheckBox.MinimumSize=new Size(0,26); googleCheckBox.Margin=new Padding(0,0,0,6); googleCheckBox.TabIndex=1; googleCheckBox.UseVisualStyleBackColor=true;
            contentLayout.Controls.Add(googleCheckBox,0,4);
            resultLabel.AutoSize=true; resultLabel.Dock=DockStyle.Top; resultLabel.MinimumSize=new Size(0,24); resultLabel.Margin=new Padding(0,0,0,8);
            contentLayout.Controls.Add(resultLabel,0,5);
            bodyPanel.Controls.Add(contentLayout); root.Controls.Add(bodyPanel,0,0);
            footerLayout.SuspendLayout();
            footerLayout.Dock=DockStyle.Fill; footerLayout.AutoSize=true; footerLayout.ColumnCount=2; footerLayout.RowCount=1; footerLayout.Margin=new Padding(0,8,0,0); footerLayout.TabIndex=1;
            footerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100)); footerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,148));
            adminLabel.AutoSize=true; adminLabel.ForeColor=SystemColors.GrayText; adminLabel.Anchor=AnchorStyles.Left|AnchorStyles.Bottom; adminLabel.Margin=Padding.Empty;
            languageComboBox.DropDownStyle=ComboBoxStyle.DropDownList; languageComboBox.Items.AddRange(new object[]{"한국어","English"});
            languageComboBox.Width=136; languageComboBox.Anchor=AnchorStyles.Right|AnchorStyles.Bottom; languageComboBox.Margin=new Padding(12,0,0,0); languageComboBox.TabIndex=0;
            footerLayout.Controls.Add(adminLabel,0,0); footerLayout.Controls.Add(languageComboBox,1,0); root.Controls.Add(footerLayout,0,1);
            Controls.Add(root);
            chromeButton.Click+=async delegate{await Change(true);}; restoreButton.Click+=async delegate{await Change(false);};
            googleCheckBox.CheckedChanged+=delegate{SelectSearchOption();}; languageComboBox.SelectedIndexChanged+=delegate{SaveLanguagePreference();};
            Shown+=delegate{RefreshStatus();}; Activated+=delegate{if(!busy)RefreshStatus();};
            FormClosing+=delegate(object sender,FormClosingEventArgs e){if(busy){e.Cancel=true;closeAfterWork=true;}};
            KeyPreview=true; KeyDown+=delegate(object sender,KeyEventArgs e){if(e.KeyCode==Keys.Escape){Close();e.Handled=true;}};
            bodyPanel.SizeChanged+=delegate{UpdateWrapping();};contentLayout.SizeChanged+=delegate{UpdateWrapping();};footerLayout.SizeChanged+=delegate{UpdateWrapping();};
            AutoScaleDimensions=new SizeF(96F,96F); AutoScaleMode=AutoScaleMode.Dpi;
            buttons.ResumeLayout(false); contentLayout.ResumeLayout(false); footerLayout.ResumeLayout(false); root.ResumeLayout(false); ResumeLayout(false);
            ReadPreferences(); PerformLayout(); readyForWrap=true; UpdateWrapping();
        }

        static string T(string korean,string english) { return AppText.Text(korean,english); }

        void ReadPreferences() {
            PreferencesSnapshot saved=AppPreferences.Load();
            appliedUseGoogle=saved.UseGoogle;
            if(!choiceInitialized){useGoogle=appliedUseGoogle;choiceInitialized=true;}
            pendingChoice=useGoogle!=appliedUseGoogle;
            language=saved.Language; AppText.Language=language;
            if(saved.ReadError!=null){result=ResultKind.PreferenceReadError;resultDetail=saved.ReadError;}
            else if(result==ResultKind.PreferenceReadError){result=ResultKind.None;resultDetail=null;}
            SyncPreferenceControls(); RenderText();
        }

        void SyncPreferenceControls() {
            updatingControls=true;
            try {googleCheckBox.Checked=useGoogle;languageComboBox.SelectedIndex=language=="en"?1:0;}
            finally {updatingControls=false;}
        }

        void SelectSearchOption() {
            if(updatingControls || busy)return;
            useGoogle=googleCheckBox.Checked;
            pendingChoice=useGoogle!=appliedUseGoogle;
            result=ResultKind.None;resultDetail=null;
            RefreshStatus();
        }

        void SaveLanguagePreference() {
            if(updatingControls || languageComboBox.SelectedIndex<0)return;
            string selected=languageComboBox.SelectedIndex==1?"en":"ko";
            try {
                AppPreferences.SetLanguage(selected);language=selected;AppText.Language=language;
                if(result==ResultKind.LanguageSaveError){result=ResultKind.None;resultDetail=null;}
            }
            catch(Exception ex){result=ResultKind.LanguageSaveError;resultDetail=ex.Message;SyncPreferenceControls();}
            RenderText();
        }

        void RefreshStatus() {
            ReadPreferences();
            try {installation=Installation.GetStatus(Program.UserSid);}
            catch(Exception ex){installation=null;result=ResultKind.Error;resultDetail=ex.Message;}
            RenderState();
        }

        void RenderState() {
            chromeButton.Enabled=!busy && installation!=null && (installation.CanApply || (installation.Applied && pendingChoice)) && BrowserPaths.FindChrome()!=null;
            restoreButton.Enabled=!busy && installation!=null && (installation.CanRestore || appliedUseGoogle || pendingChoice || restoreRetryRequired);
            googleCheckBox.Enabled=!busy;
            RenderText();
        }

        void RenderText() {
            Text=T("Windows 검색 브라우저","Windows Search Browser");
            titleLabel.Text=T("Windows 검색을 Chrome으로","Windows Search in Chrome");
            descriptionLabel.Text=T("작업표시줄의 웹 검색을 Chrome에서 여세요.","Open taskbar web search results in Chrome.");
            chromeButton.Text=T("Chrome로 연결 (&C)","Connect to Chrome (&C)");
            restoreButton.Text=T("원래대로 복구 (&R)","Restore previous settings (&R)");
            chromeButton.AccessibleName=T("Chrome로 연결","Connect to Chrome");restoreButton.AccessibleName=T("원래대로 복구","Restore previous settings");
            googleCheckBox.Text=T("Bing to Google 검색 스위치 (&G)","Switch Bing searches to Google (&G)");
            googleCheckBox.AccessibleName=T("Bing to Google 검색 스위치","Switch Bing searches to Google");
            googleCheckBox.AccessibleDescription=T("체크 선택은 Google, 해제는 Bing입니다. Chrome로 연결을 눌러 적용합니다.","Checked selects Google; unchecked selects Bing. Click Connect to Chrome to apply.");
            languageComboBox.AccessibleName=T("언어 / Language","Language / 언어");
            adminLabel.Text=T("연결 적용·복구 때 Windows 관리자 확인이 표시됩니다.","Windows asks for administrator approval when applying or restoring.");
            string engine=appliedUseGoogle?"Google":"Bing";
            if(busy)statusLabel.Text=applying?T("Chrome 연결을 적용하고 있습니다…","Connecting Windows search to Chrome…"):T("이전 연결 상태로 복구하고 있습니다…","Restoring the previous connection…");
            else if(installation!=null && installation.Applied)statusLabel.Text=T("현재: Windows 웹 검색 → Chrome · ","Current: Windows web search → Chrome · ")+engine;
            else if(installation!=null && installation.CanApply && !installation.CanRestore)statusLabel.Text=T("현재: Chrome 연결 미적용","Current: Chrome connection not applied");
            else statusLabel.Text=installation!=null?AppText.Translate(installation.Message):T("현재 상태를 확인하지 못했습니다.","Could not check the current connection.");
            if(!busy && installation!=null && !installation.Applied && BrowserPaths.FindChrome()==null)statusLabel.Text=T("Chrome을 찾지 못했습니다.","Chrome could not be found.");
            string message="";
            switch(result) {
                case ResultKind.Applied: message=T("Chrome 연결과 검색 설정을 적용했습니다.","Chrome connection and search settings applied.");break;
                case ResultKind.Restored: message=T("원래 Windows 연결로 복구하고 Google 전환을 해제했습니다.","Restored the original Windows connection and turned off Google redirection.");break;
                case ResultKind.Cancelled: message=T("관리자 확인을 취소했습니다. 선택한 옵션은 아직 적용되지 않았습니다.","Administrator approval was cancelled. Your selected option has not been applied.");break;
                case ResultKind.Incomplete: message=T("작업이 완료되지 않았습니다. 현재 상태를 확인해 주세요.","The operation did not finish. Check the current status.");break;
                case ResultKind.LanguageSaveError: message=T("언어 설정을 저장하지 못했습니다.","Could not save the language setting.");break;
                case ResultKind.PreferenceReadError: message=T("저장한 환경설정을 읽지 못해 기본값을 사용합니다.","Saved preferences could not be read. Defaults are being used.");break;
                case ResultKind.Error: message=T("작업 중 문제가 발생했습니다.","The operation could not be completed.");break;
            }
            if(!String.IsNullOrEmpty(resultDetail))message+="\n"+AppText.Translate(resultDetail);
            if(restoreRetryRequired && !busy) {
                if(message.Length>0)message+="\n";
                message+=T("전체 복구 완료를 확인하지 못했습니다. 원래대로 복구를 다시 눌러 주세요.","Full restoration could not be confirmed. Click Restore previous settings to retry.");
            }
            if(pendingChoice && !busy) {
                if(message.Length>0)message+="\n";
                message+=T("선택: ","Selected: ")+(useGoogle?"Google":"Bing")+T(" · 아직 적용하지 않았습니다.\nChrome로 연결을 눌러 적용하세요."," · Not applied yet.\nClick Connect to Chrome to apply.");
            }
            resultLabel.Text=message;
            UpdateWrapping();
        }

        protected override void OnSizeChanged(EventArgs e) {base.OnSizeChanged(e);UpdateWrapping();}
        void UpdateWrapping() {
            if(!readyForWrap || contentLayout==null || bodyPanel==null || footerLayout==null || footerLayout.ColumnStyles.Count<2 || bodyPanel.ClientSize.Width<30)return;
            int width=Math.Max(1,contentLayout.ClientSize.Width);
            foreach(Label label in new[]{titleLabel,descriptionLabel,statusLabel,resultLabel}) {
                Size limit=new Size(width,0); if(label.MaximumSize!=limit)label.MaximumSize=limit;
            }
            int footerWidth=Math.Max(1,footerLayout.ClientSize.Width-(int)footerLayout.ColumnStyles[1].Width);
            if(adminLabel.MaximumSize.Width!=footerWidth)adminLabel.MaximumSize=new Size(footerWidth,0);
        }

        async Task Change(bool apply) {
            string chrome=apply?BrowserPaths.FindChrome():null;
            if(apply && chrome==null){RefreshStatus();return;}
            bool requestedGoogle=useGoogle;
            busy=true;applying=apply;chromeButton.Enabled=restoreButton.Enabled=googleCheckBox.Enabled=false;result=ResultKind.None;resultDetail=null;RenderText();
            try {
                string args=(apply?"--apply ":"--restore ")+SearchRouting.QuoteArgument(Program.UserSid);
                if(apply)args+=" "+SearchRouting.QuoteArgument(chrome)+" "+(requestedGoogle?"true":"false");
                using(Process worker=Process.Start(new ProcessStartInfo(Application.ExecutablePath,args){UseShellExecute=true,Verb="runas"})) {
                    if(worker==null)throw new InvalidOperationException(T("설정 작업을 시작하지 못했습니다.","The settings operation could not be started."));
                    await Task.Run(delegate{worker.WaitForExit();});
                    CompleteWorker(apply,worker.ExitCode);
                }
            }catch(Win32Exception ex){result=ex.NativeErrorCode==1223?ResultKind.Cancelled:ResultKind.Error;if(ex.NativeErrorCode!=1223)resultDetail=ex.Message;}
             catch(Exception ex){result=ResultKind.Error;resultDetail=ex.Message;}
            finally{busy=false;RefreshStatus();if(closeAfterWork)Close();}
        }

        void CompleteWorker(bool apply,int exitCode) {
            result=exitCode==0?(apply?ResultKind.Applied:ResultKind.Restored):ResultKind.Incomplete;
            if(exitCode==0){choiceInitialized=false;restoreRetryRequired=false;ReadPreferences();}
            else if(!apply)restoreRetryRequired=true;
        }
    }
}
