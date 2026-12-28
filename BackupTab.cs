using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Web.Script.Serialization;

public sealed partial class Browser {
    readonly TabControl tabs = new TabControl { Dock=DockStyle.Fill, Padding=new Point(22,7) };
    readonly TabPage browsePage = new TabPage("Replays");
    readonly TabPage backupPage = new TabPage("Backup");
    readonly Button once = new ActionButton {Text="Back up once"};
    readonly Button backup = new ActionButton {Text="Enable automatic backups"};
    readonly Button folder = new ActionButton {Text="Open archive"};
    readonly Button choose = new ActionButton {Text="Change folder…"};
    readonly Button hide = new ActionButton {Text="Hide to tray"};
    readonly Label progress = new Label { TextAlign=ContentAlignment.MiddleLeft, AutoEllipsis=true };
    readonly Label pathLabel = new Label { TextAlign=ContentAlignment.MiddleLeft, AutoEllipsis=true };
    readonly Label badge = new Label { TextAlign=ContentAlignment.MiddleLeft, Font=new Font("Segoe UI",12,FontStyle.Bold) };
    readonly PictureBox indicator = new PictureBox {SizeMode=PictureBoxSizeMode.CenterImage};
    readonly NotifyIcon tray = new NotifyIcon();
    readonly ToolStripMenuItem trayToggle = new ToolStripMenuItem("Enable automatic backups");
    readonly ToolStripMenuItem trayOnce = new ToolStripMenuItem("Back up once");
    readonly ToolStripMenuItem trayStatus = new ToolStripMenuItem { Enabled=false };
    readonly string settings = Path.ChangeExtension(Cache,"archive-settings");
    string archive = Platform.Windows && Directory.Exists(@"E:\") ? @"E:\UT4ReplayArchive" :
        Path.Combine(Platform.LocalData,"UT4ReplayArchive");
    CancellationTokenSource cancellation;
    bool exiting, resume, single;
    bool AutomaticBackupsActive {
        get {return !single && cancellation!=null && !cancellation.IsCancellationRequested;}
    }
    readonly Icon[] symbols = new Icon[4];
    int symbol = -1;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool DestroyIcon(IntPtr icon);
    static Icon StatusIcon(int state) {
        var colors = new[] {Color.SlateGray,Color.SeaGreen,Color.RoyalBlue,Color.DarkOrange};
        using (var image=new Bitmap(32,32))
        using (var g=Graphics.FromImage(image))
        using (var fill=new SolidBrush(colors[state]))
        using (var pen=new Pen(Color.White,3.6f)) {
            g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.FillEllipse(fill,1,1,30,30);
            if (state==0) g.DrawLine(pen,8,16,24,16);
            if (state==1) g.DrawLines(pen,new[]{new Point(7,16),new Point(13,22),new Point(25,10)});
            if (state==2) {
                g.DrawLine(pen,16,6,16,23);
                g.DrawLines(pen,new[]{new Point(8,15),new Point(16,23),new Point(24,15)});
            }
            if (state==3) { g.DrawLine(pen,16,6,16,18); g.FillEllipse(Brushes.White,14,21,4,4); }
            var handle=image.GetHicon();
            try { using(var icon=Icon.FromHandle(handle)) return (Icon)icon.Clone(); }
            finally { DestroyIcon(handle); }
        }
    }
    void State(int mode,string message) {
        if (symbol!=mode) {
            symbol=mode;
            if(Platform.Windows) tray.Icon=symbols[mode];
            var old=indicator.Image;
            indicator.Image=symbols[mode].ToBitmap();
            if (old!=null) old.Dispose();
        }
        string title = mode==0 ? "Automatic backups off" : mode==1 ? "Automatic backups enabled"
            : mode==2 ? "One-time backup running" : "Automatic backups enabled · waiting";
        trayStatus.Text=badge.Text=title;
        serviceState.Text=title;
        serviceState.ForeColor=mode==1?LauncherTheme.Green:mode==0?LauncherTheme.Muted:LauncherTheme.Amber;
        progress.Text=message;
        string tooltip="UT4 • "+title+" • "+message;
        tray.Text=tooltip.Substring(0,Math.Min(tooltip.Length,62));
    }
    void SetupBackups() {
        try {
            var lines=File.ReadAllLines(settings);
            if ((lines.Length==2 || lines.Length==3) && Platform.LocalFolder(lines[1])) {
                archive=lines[1]; resume=lines[0]=="enabled";
                if(lines.Length==3) {
                    var filters=new JavaScriptSerializer().Deserialize<BackupFilters>(lines[2]);
                    filters.Validate(true);preferences=filters;
                }
            }
        } catch (Exception) {resume=false;preferenceError=File.Exists(settings);}
        pathLabel.Text=archive;
        const AnchorStyles L=AnchorStyles.Left|AnchorStyles.Top, R=AnchorStyles.Right|AnchorStyles.Top, W=L|R;
        Action<Control,int,int,int,int,AnchorStyles> put=(control,x,y,w,h,anchors)=>{
            control.SetBounds(x,y,w,h); control.Anchor=anchors; backupPage.Controls.Add(control);
        };
        Func<string,float,Label> label=(text,size)=>new Label { Text=text, TextAlign=ContentAlignment.MiddleLeft,
            Font=new Font("Segoe UI",size,size>10 ? FontStyle.Bold : FontStyle.Regular),AutoEllipsis=true };
        const AnchorStyles B=AnchorStyles.Bottom|AnchorStyles.Left,BR=AnchorStyles.Bottom|AnchorStyles.Right,BW=B|BR;
        int width=backupPage.ClientSize.Width,height=backupPage.ClientSize.Height;
        put(label("Match Backups",18),22,5,255,41,L);
        put(indicator,283,9,34,34,L);
        put(badge,325,5,width-503,41,W);
        put(hide,width-165,8,143,35,R);
        put(progress,24,47,width-48,27,W);
        progress.ForeColor=LauncherTheme.Muted;
        BuildBackupFilters(put);
        BuildBackupPreview(put,width,height);
        put(once,width-459,height-132,165,39,BR);
        put(backup,width-284,height-132,262,39,BR);
        ((ActionButton)backup).Kind=ActionButton.Style.Primary;
        put(new Label {BackColor=LauncherTheme.Line},22,height-83,width-44,1,BW);
        put(label("Archive folder",11),23,height-77,145,30,B);
        put(sizeLabel,170,height-77,width-200,30,BW);
        put(pathLabel,23,height-44,width-401,34,BW);
        put(choose,width-370,height-48,174,36,BR);
        put(folder,width-185,height-48,163,36,BR);
        tips.SetToolTip(hide,Platform.Windows?"Right-click the tray icon for controls or Exit.":"Exit the browser without changing your automatic backup preference.");
        tips.SetToolTip(backup,"Check every five minutes. Downloads pause when only 10 GiB are free.");
        if(Platform.Windows) {
            for (int i=0;i<symbols.Length;i++) symbols[i]=StatusIcon(i);
        } else {
            hide.Text="Exit";
            var icons=new[]{SystemIcons.Application,SystemIcons.Information,SystemIcons.Asterisk,SystemIcons.Warning};
            for(int i=0;i<symbols.Length;i++) symbols[i]=(Icon)icons[i].Clone();
        }
        State(0,preferenceError?"Could not load saved filters. Automatic backups paused. Review filters before starting.":"Both backup modes use the filters below. Every checked category must match.");
        var menu=new ContextMenuStrip();
        menu.Items.Add(trayStatus);
        menu.Items.Add("Show replay browser",null,delegate { RestoreWindow(); });
        var playbackItem=menu.Items.Add("Playback controls…",null,delegate {if(playbackWindow!=null)ShowPlayback();});
        menu.Opening+=delegate {playbackItem.Visible=playbackWindow!=null;};
        menu.Items.Add("Backup settings",null,delegate { tabs.SelectedTab=backupPage; RestoreWindow(); });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(trayOnce);
        menu.Items.Add(trayToggle);
        menu.Items.Add("Open archive",null,delegate { OpenArchive(); });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit",null,delegate {ExitBrowser();});
        tray.ContextMenuStrip=menu;
        tray.DoubleClick+=delegate {RestoreWindow();};
        Shown+=delegate {if(Platform.Windows) tray.Visible=true;};
        trayToggle.Click+=delegate {ToggleBackup(false);};
        trayOnce.Click+=delegate {ToggleBackup(true);};
        backup.Click+=delegate {ToggleBackup(false);};
        once.Click+=delegate {ToggleBackup(true);};
        hide.Click+=delegate {if(Platform.Windows) Hide();else ExitBrowser();};
        folder.Click+=delegate {OpenArchive();};
        choose.Click+=delegate {
            using (var picker=new FolderBrowserDialog {Description="Choose a drive or folder. Backups go in a UT4ReplayArchive subfolder."}) {
                if (picker.ShowDialog(this)!=DialogResult.OK) return;
                string path=picker.SelectedPath;
                if (!Platform.LocalFolder(path)) {progress.Text="Select a local folder.";return;}
                if (!String.Equals(Path.GetFileName(path),"UT4ReplayArchive",StringComparison.OrdinalIgnoreCase))
                    path=Path.Combine(path,"UT4ReplayArchive");
                archive=pathLabel.Text=path;
                Remember(false);
                State(0,"Archive location updated. Existing files stayed in the previous folder.");
                StartLibrary();
            }
        };
        Resize+=delegate {
            if(WindowState==FormWindowState.Minimized && tray.Visible && !AutomaticBackupsActive)Hide();
        };
        FormClosing+=delegate(object sender,FormClosingEventArgs e) {
            if(restarting && !exiting) {e.Cancel=true;return;}
            if(!exiting && e.CloseReason==CloseReason.UserClosing && AutomaticBackupsActive) {
                e.Cancel=true;
                WindowState=FormWindowState.Minimized;
                return;
            }
            if(playbackWindow!=null && e.CloseReason==CloseReason.UserClosing) {
                e.Cancel=true;
                if(Platform.Windows && !exiting)Hide();
                else {exiting=false;ShowPlayback();}
                return;
            }
            if (Platform.Windows && !exiting && e.CloseReason==CloseReason.UserClosing && single && cancellation!=null) {
                e.Cancel=true; Hide(); return;
            }
            exiting=true;
            if (cancellation!=null) cancellation.Cancel();
        };
        Disposed+=delegate {
            tray.Visible=false;tray.Dispose();menu.Dispose();
            if (indicator.Image!=null) indicator.Image.Dispose();
            foreach (var icon in symbols) if (icon!=null) icon.Dispose();
        };
    }
    void ExitBrowser() {exiting=true;Close();}
    void RestoreWindow() {Show();WindowState=FormWindowState.Normal;Activate();}
    void OpenArchive() {
        try {
            Directory.CreateDirectory(archive);
            Process.Start(new ProcessStartInfo {FileName=archive,UseShellExecute=true});
        } catch (Exception ex) {progress.Text="Cannot open archive. "+ex.Message;tabs.SelectedTab=backupPage;RestoreWindow();}
    }
    void Remember(bool enabled) {
        try {ReplayArchive.Atomic(settings,Encoding.UTF8.GetBytes((enabled?"enabled":"paused")+"\n"+archive+"\n"+new JavaScriptSerializer().Serialize(preferences)));}
        catch (Exception) {progress.Text="Could not save backup preferences. Check write access to the app data folder.";}
    }
    void SyncButtons() {
        bool running=cancellation!=null, stopping=running && cancellation.IsCancellationRequested;
        choose.Enabled=!running;
        LockFilters(running);
        if(running) StopPreviewCheck();
        UpdateBackupAction();
        backup.Enabled=trayToggle.Enabled=!stopping && (!running || !single);
        once.Enabled=trayOnce.Enabled=!stopping && (!running || single);
        backup.Text=trayToggle.Text=running && !single ? "Disable automatic backups" : "Enable automatic backups";
        once.Text=trayOnce.Text=running && single ? "Stop one-time backup" : "Back up once";
        DrawBackupPreview();
    }
    async void ToggleBackup(bool onceOnly,Replay selected=null) {
        if (cancellation!=null) {
            if (single!=onceOnly) return;
            if (!single) Remember(false);
            progress.Text="Stopping after the current write…";
            cancellation.Cancel();
            SyncButtons();
            return;
        }
        string personalID=null;
        if(selected==null && !PrepareFilters(out personalID)) return;
        single=onceOnly;
        var active=cancellation=new CancellationTokenSource();
        SyncButtons();
        State(single?2:1,selected!=null?"Saving "+selected.friendlyName+"…":"Checking the archive and replay list…");
        var notices=new Progress<string>(text=>{
            if (exiting || cancellation!=active || active.IsCancellationRequested) return;
            bool waiting=text.Contains("Low space") || text.Contains("retry") || text.Contains("Retrying") ||
                         text.Contains("Server busy") || text.Contains("unavailable");
            State(single?2:waiting?3:1,text);
        });
        var worker=runningWorker=new ReplayArchive(archive,((IProgress<string>)notices).Report,active.Token);
        worker.Filters=preferences;worker.PersonalID=personalID;
        AttachWorker(worker);
        worker.Policy=policy;
        if(library!=null) worker.Saved=library.Enqueue;
        worker.Started=()=>BeginInvoke(new Action(delegate {
            if (!exiting && active==cancellation && !active.IsCancellationRequested) Remember(!onceOnly);
        }));
        string result="Stopped. Unfinished downloads can resume on the next run.";
        try {
            await Task.Run(()=>worker.Run(Cache,onceOnly,selected));
            result=worker.Result ?? result;
        } catch (OperationCanceledException) {
            if (!active.IsCancellationRequested) result="Connection timed out. Try again later.";
        } catch (Exception ex) {
            result="Backup stopped. "+ex.Message;
        } finally {
            active.Dispose(); cancellation=null;runningWorker=null;
            if (!exiting) {
                if(selected!=null || manualID!=null) {manualID=null;status.Text=result;}
                SyncButtons(); State(0,result);RefreshSize();
            }
        }
    }
}
