using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

public sealed partial class Browser {
    readonly TabControl tabs = new TabControl { Dock=DockStyle.Fill, Padding=new Point(22,7) };
    readonly TabPage browsePage = new TabPage("Replays");
    readonly TabPage backupPage = new TabPage("Backup");
    readonly Button once = new Button {Text="Back up once"};
    readonly Button backup = new Button {Text="Enable automatic backups"};
    readonly Button folder = new Button {Text="Open archive"};
    readonly Button choose = new Button {Text="Change folder…"};
    readonly Button hide = new Button {Text="Hide to tray"};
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
        progress.Text=message;
        string tooltip="UT4 • "+title+" • "+message;
        tray.Text=tooltip.Substring(0,Math.Min(tooltip.Length,62));
    }
    void SetupBackups() {
        try {
            var lines=File.ReadAllLines(settings);
            if (lines.Length==2 && Platform.LocalFolder(lines[1])) {
                archive=lines[1]; resume=lines[0]=="enabled";
            }
        } catch (Exception) {resume=false;}
        pathLabel.Text=archive;
        const AnchorStyles L=AnchorStyles.Left|AnchorStyles.Top, R=AnchorStyles.Right|AnchorStyles.Top, W=L|R;
        Action<Control,int,int,int,int,AnchorStyles> put=(control,x,y,w,h,anchors)=>{
            control.SetBounds(x,y,w,h); control.Anchor=anchors; backupPage.Controls.Add(control);
        };
        Func<string,float,Label> label=(text,size)=>new Label { Text=text, TextAlign=ContentAlignment.MiddleLeft,
            Font=new Font("Segoe UI",size,size>10 ? FontStyle.Bold : FontStyle.Regular),AutoEllipsis=true };
        put(label("Replay backups",18),24,12,460,44,L);
        put(hide,726,18,140,36,R);
        put(label("Archive finished public matches for UT4 build 3525360, regardless of the filters on the Replays tab.",10),26,58,840,32,W);
        var box=new Panel { BackColor=Color.FromArgb(227,236,247) };
        put(box,24,104,842,84,W);
        indicator.SetBounds(14,24,36,36);
        badge.SetBounds(64,8,box.Width-76,32); badge.Anchor=W;
        progress.SetBounds(64,41,box.Width-76,30); progress.Anchor=W;
        box.Controls.AddRange(new Control[]{indicator,badge,progress});
        put(label("One-time backup",12),26,208,360,32,L);
        put(label("Save the current list once, skip completed matches, then stop.",10),26,241,575,43,W);
        put(once,620,223,246,42,R);
        put(new Label {BackColor=Color.FromArgb(207,216,229)},24,296,842,1,W);
        put(label("Automatic backups",12),26,310,360,32,L);
        put(label("Check every 5 minutes while the app runs. Resume unfinished downloads and retry failures in the background.",10),26,342,575,60,W);
        put(backup,620,334,246,42,R);
        backup.ForeColor=Color.White; backup.BackColor=Color.FromArgb(24,77,153); backup.FlatStyle=FlatStyle.Flat;
        put(new Label {BackColor=Color.FromArgb(207,216,229)},24,414,842,1,W);
        put(label("Archive folder",12),26,429,360,32,L);
        put(pathLabel,26,464,485,32,W);
        put(choose,528,458,170,38,R);
        put(folder,708,458,158,38,R);
        put(label("Downloads pause with 10 GiB free. Use Retention to choose which finished matches to keep.",10),26,507,838,36,W);
        put(label(Platform.Windows?"Minimize to the tray. Right-click the tray icon for controls or Exit. Reopen the app after a restart.":
            "Minimize to keep backups running. Closing the window stops the app. Reopen it to resume.",10),26,547,838,42,W);
        if(Platform.Windows) {
            for (int i=0;i<symbols.Length;i++) symbols[i]=StatusIcon(i);
        } else {
            hide.Text="Minimize";
            var icons=new[]{SystemIcons.Application,SystemIcons.Information,SystemIcons.Asterisk,SystemIcons.Warning};
            for(int i=0;i<symbols.Length;i++) symbols[i]=(Icon)icons[i].Clone();
        }
        State(0,"Ready. Choose a backup mode below.");
        var menu=new ContextMenuStrip();
        menu.Items.Add(trayStatus);
        menu.Items.Add("Show replay browser",null,delegate { RestoreWindow(); });
        menu.Items.Add("Backup settings",null,delegate { tabs.SelectedTab=backupPage; RestoreWindow(); });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(trayOnce);
        menu.Items.Add(trayToggle);
        menu.Items.Add("Open archive",null,delegate { OpenArchive(); });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit",null,delegate {exiting=true;Close();});
        tray.ContextMenuStrip=menu;
        tray.DoubleClick+=delegate {RestoreWindow();};
        Shown+=delegate {if(Platform.Windows) tray.Visible=true;};
        trayToggle.Click+=delegate {ToggleBackup(false);};
        trayOnce.Click+=delegate {ToggleBackup(true);};
        backup.Click+=delegate {ToggleBackup(false);};
        once.Click+=delegate {ToggleBackup(true);};
        hide.Click+=delegate {if(Platform.Windows) Hide();else WindowState=FormWindowState.Minimized;};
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
        Resize+=delegate {if (WindowState==FormWindowState.Minimized && tray.Visible) Hide();};
        FormClosing+=delegate(object sender,FormClosingEventArgs e) {
            if (Platform.Windows && !exiting && e.CloseReason==CloseReason.UserClosing && cancellation!=null) {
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
    void RestoreWindow() {Show();WindowState=FormWindowState.Normal;Activate();}
    void OpenArchive() {
        try {
            Directory.CreateDirectory(archive);
            Process.Start(new ProcessStartInfo {FileName=archive,UseShellExecute=true});
        } catch (Exception ex) {progress.Text="Cannot open archive. "+ex.Message;tabs.SelectedTab=backupPage;RestoreWindow();}
    }
    void Remember(bool enabled) {
        try {ReplayArchive.Atomic(settings,Encoding.UTF8.GetBytes((enabled?"enabled":"paused")+"\n"+archive));}
        catch (Exception) {pathLabel.Text=archive+" (could not save preference)";}
    }
    void SyncButtons() {
        bool running=cancellation!=null, stopping=running && cancellation.IsCancellationRequested;
        choose.Enabled=!running;
        backup.Enabled=trayToggle.Enabled=!stopping && (!running || !single);
        once.Enabled=trayOnce.Enabled=!stopping && (!running || single);
        backup.Text=trayToggle.Text=running && !single ? "Disable automatic backups" : "Enable automatic backups";
        once.Text=trayOnce.Text=running && single ? "Stop one-time backup" : "Back up once";
    }
    async void ToggleBackup(bool onceOnly) {
        if (cancellation!=null) {
            if (single!=onceOnly) return;
            if (!single) Remember(false);
            progress.Text="Stopping after the current write…";
            cancellation.Cancel();
            SyncButtons();
            return;
        }
        single=onceOnly;
        var active=cancellation=new CancellationTokenSource();
        SyncButtons();
        State(single?2:1,"Checking the archive and public replay list…");
        var notices=new Progress<string>(text=>{
            if (exiting || cancellation!=active || active.IsCancellationRequested) return;
            bool waiting=text.Contains("Low space") || text.Contains("retry") || text.Contains("Retrying") ||
                         text.Contains("Server busy") || text.Contains("unavailable");
            State(single?2:waiting?3:1,text);
        });
        var worker=new ReplayArchive(archive,((IProgress<string>)notices).Report,active.Token);
        worker.Policy=policy;
        if(library!=null) worker.Saved=library.Enqueue;
        worker.Started=()=>BeginInvoke(new Action(delegate {
            if (!exiting && active==cancellation && !active.IsCancellationRequested) Remember(!onceOnly);
        }));
        string result="Stopped. Unfinished downloads can resume on the next run.";
        try {
            await Task.Run(()=>worker.Run(Cache,onceOnly));
            result=worker.Result ?? result;
        } catch (OperationCanceledException) {
            if (!active.IsCancellationRequested) result="Connection timed out. Try again later.";
        } catch (Exception ex) {
            result="Backup stopped. "+ex.Message;
        } finally {
            active.Dispose(); cancellation=null;
            if (!exiting) { SyncButtons(); State(0,result); }
        }
    }
}
