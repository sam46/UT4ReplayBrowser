using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

public sealed class ReplayList {
    public List<Replay> replays { get; set; }
}

public sealed class Replay {
    public string app { get; set; }
    public int changelist { get; set; }
    public string friendlyName { get; set; }
    public string sessionName { get; set; }
    public string timestamp { get; set; }
    public long demoTimeInMs { get; set; }
    public bool bIsLive { get; set; }
    [ScriptIgnore] public DateTime LocalTime { get; private set; }

    public static bool ValidID(string id) {
        return id != null && Regex.IsMatch(id, @"\A[0-9A-Fa-f]{32}\z");
    }
    public string Command() {
        if (!ValidID(sessionName)) throw new InvalidDataException("Invalid replay ID.");
        return "demoplay " + sessionName;
    }
    public static List<Replay> Parse(string json) {return Parse(json,false);}
    internal static List<Replay> Parse(string json,bool favorites) {
        var serializer=new JavaScriptSerializer();
        if(favorites)serializer.MaxJsonLength=Int32.MaxValue;
        var data = serializer.Deserialize<ReplayList>(json);
        if (data == null || data.replays == null) throw new InvalidDataException("Unexpected replay list.");
        var rows = new List<Replay>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in data.replays) {
            DateTimeOffset time;
            if (row == null || row.app != "UnrealTournament" || row.changelist != 3525360 ||
                !ValidID(row.sessionName) || row.demoTimeInMs < 0 || row.demoTimeInMs > 86400000 ||
                !DateTimeOffset.TryParse(row.timestamp, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out time) || !seen.Add(row.sessionName)) continue;
            row.LocalTime = time.LocalDateTime;
            row.friendlyName = Regex.Replace(row.friendlyName ?? "", @"\p{C}", " ").Trim();
            if (row.friendlyName.Length == 0) row.friendlyName = "(untitled)";
            rows.Add(row);
        }
        if(favorites && rows.Count!=data.replays.Count)throw new InvalidDataException("Invalid entries in favorites.json. The file was left unchanged.");
        if (rows.Count == 0 && data.replays.Count > 0) throw new InvalidDataException("No compatible replay records.");
        return rows.OrderByDescending(r => r.LocalTime).ToList();
    }
}

public sealed partial class Browser : Form {
    const string Endpoint = ReplayArchive.Listing;
    static readonly string Cache = Path.Combine(Platform.Data, "replay-list.cache.json");
    static readonly HttpClient Client = NetworkActivity.Client(25,2);
    readonly TextBox search = new TextBox();
    readonly ComboBox filter = new LauncherCombo();
    readonly ListView list = new ReplayTable { View = View.Details, FullRowSelect = true, MultiSelect = false,
        HideSelection = false, HeaderStyle = ColumnHeaderStyle.Nonclickable, BorderStyle = BorderStyle.None };
    readonly Label count = new Label { TextAlign = ContentAlignment.MiddleLeft };
    readonly Label status = new Label { TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    readonly Button copy = new ActionButton { Text = "Copy play command", Enabled = false };
    readonly Button recent = new ActionButton { Text = "Refresh public" };
    readonly RadioButton publicMatches = new RadioButton();
    readonly RadioButton saved = new RadioButton();
    readonly RadioButton mine = new RadioButton();
    readonly Label hint = new Label { TextAlign = ContentAlignment.MiddleLeft };
    const string PlayHint = "Select a match, copy the command, then press ~ in UT4, paste and press Enter.";
    enum ReplayView { Public, Saved, Favorites, Mine }
    ReplayView currentView, beforeFavorites;
    bool showingSaved {get{return currentView==ReplayView.Saved;}}
    bool showingFavorites {get{return currentView==ReplayView.Favorites;}}
    bool requestingMine;
    int refreshRequest;
    List<Replay> rows = new List<Replay>();

    [STAThread]
    public static void Main(string[] args) {
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        AppRelease.WaitForRestart(args);
        try {Platform.PrepareData();}
        catch(Exception ex) {
            MessageBox.Show("Could not prepare your replay browser settings. Your previous files are unchanged.\r\n\r\n"+ex.Message,
                "UT4 Replay Browser",MessageBoxButtons.OK,MessageBoxIcon.Error);
            return;
        }
        using (var browser = new Browser()) {
            if(args.Length==1 && args[0]=="--smoke-test") {
                if(!Platform.Windows && !File.Exists(AppRelease.Executable()))throw new IOException("Bundled executable unavailable.");
                browser.offlineTest=true;browser.resume=false;
                browser.archive=Path.Combine(Platform.Data,"empty-smoke-archive");
                browser.Show();
                for(int i=0;i<browser.tabs.TabCount;i++) {
                    browser.tabs.SelectedIndex=i;
                    Application.DoEvents();
                    if(!browser.tabs.SelectedTab.Visible) throw new InvalidOperationException("Tab did not open");
                }
                browser.ReadArchive();
                if(Replay.Parse("{\"replays\":[]}").Count!=0 || System.Text.Encoding.GetEncoding(1252).GetString(new byte[]{65})!="A")
                    throw new InvalidOperationException("Replay reader unavailable");
                if(Platform.Available(Platform.Data)<0) throw new IOException("No free space information");
                Console.WriteLine("Offline desktop smoke test passed.");
                return;
            }
            Application.Run(browser);
        }
    }
    public Browser() {
        Text = "UT4  /  Replay browser";
        Font = new Font("Segoe UI", 10);
        AutoScaleMode = AutoScaleMode.Font;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor=LauncherTheme.Background;
        ForeColor=LauncherTheme.Ink;
        MinimumSize=new Size(1024,675);
        var work=Screen.FromControl(this).WorkingArea;
        ClientSize=new Size(Math.Min(1390,work.Width-28),Math.Min(820,work.Height-54));
        browsePage.BackColor = backupPage.BackColor = updatesPage.BackColor = BackColor;
        retentionPage.BackColor=BackColor;
        tabs.TabPages.AddRange(new[] { browsePage, backupPage, retentionPage, updatesPage });
        SetupShell();
        backupPage.Bounds = browsePage.Bounds = tabs.DisplayRectangle;
        SetupBackups();
        SetupConsolePlayback();
        PerformLayout();
        BuildBrowser();
        retentionPage.Bounds=tabs.DisplayRectangle;
        BuildRetention();
        BuildUpdates();
        LauncherTheme.Apply(tabs);
        SetupNetwork();
        Disposed+=delegate { if(library!=null) library.Dispose(); };
        Shown += async delegate {
            StartLibrary();
            if (resume) ToggleBackup(false);
            try {
                if (File.Exists(Cache)) {
                    rows = Replay.Parse(File.ReadAllText(Cache));
                    PreviewFeed(rows,null,File.GetLastWriteTime(Cache));
                    status.Text = "Public list saved " + File.GetLastWriteTime(Cache).ToString("g");
                    RenderRows();
                }
            } catch (Exception) { status.Text = "Could not read the saved list."; }
            if (!offlineTest && (rows.Count == 0 || DateTime.UtcNow - File.GetLastWriteTimeUtc(Cache) > TimeSpan.FromMinutes(5)))
                await RefreshList(null);
        };
    }
    void Place(Control c, int x, int y, int width, int height, AnchorStyles anchor) {
        c.SetBounds(x,y,width,height);
        c.Anchor = anchor;
        browsePage.Controls.Add(c);
    }
    void CopySelection() {
        if (list.SelectedItems.Count != 1) return;
        Replay r=(Replay)list.SelectedItems[0].Tag;
        if (UseSourceCommand(r)) {
            if ((ModifierKeys&Keys.Shift)==0) {CopyLocalCommand(r);return;}
        } else if (!showingSaved) { CopyText(r.Command()); return; }
        try {
            string path=Path.Combine(archive,"Matches",r.sessionName);
            if (!Directory.Exists(path)) throw new DirectoryNotFoundException("Backup folder unavailable.");
            Process.Start(new ProcessStartInfo { FileName=path,UseShellExecute=true });
        } catch (Exception ex) { status.Text=ex.Message; }
    }
    void CopyText(string text) {
        try {
            Clipboard.SetText(text);
            status.Text = "Copied   " + text + "    ·    Paste in the UT4 console.";
        } catch (System.Runtime.InteropServices.ExternalException) {
            status.Text = "Clipboard busy. Try copying again.";
        }
    }
    static string LocalAccount() {
        try {
            var cloud = Platform.Windows
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"UnrealTournament","Saved","Cloud")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"Epic","UnrealTournament","Saved","Cloud");
            var ids = Directory.GetDirectories(cloud).Select(p => Path.GetFileName(p)).Where(Replay.ValidID).ToArray();
            return ids.Length==1?ids[0]:null;
        } catch (Exception) { return null; }
    }
    async Task MyMatches() {
        string id=LocalAccount();
        if(id==null) {status.Text="No single UT4 account found. Use the public list instead.";return;}
        if (MessageBox.Show(this, "Send the UT4 account ID from your Saved\\Cloud folder to replayserver.azurewebsites.net to filter matches? The list stays in memory. Individual favorites are saved locally.",
            "My replays", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
            await RefreshList(id);
    }
    async Task RefreshList(string id) {
        recent.Enabled = mine.Enabled = false;
        requestingMine=id!=null;
        int request=++refreshRequest;
        status.Text = "Loading " + (id == null ? "public matches" : "your matches") + "…  You can still use the current list.";
        try {
            var timer = Stopwatch.StartNew();
            string json = await Client.GetStringAsync(Endpoint + (id == null ? "" : "&user=" + id));
            if (IsDisposed || Disposing || request!=refreshRequest) return;
            var next = Replay.Parse(json);
            if (id == null && next.Count == 0 && publicFeed!=null && publicFeed.Rows.Count>0) {
                status.Text = "Server returned no matches. Keeping the current list.";
                return;
            }
            PreviewFeed(next,id,DateTime.Now);
            requestingMine=false;
            if(id!=null)SwitchView(ReplayView.Mine,next);
            else if(currentView==ReplayView.Public)SwitchView(ReplayView.Public,next);
            status.Text = String.Format("{0} {1} received in {2:0.00} s   ·   {3:t} local time",next.Count,
                id==null?"public matches":"personal matches",timer.Elapsed.TotalSeconds,DateTime.Now);
            if (id == null && next.Count > 0) {
                try {
                    string temp = Cache + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    try {
                        File.WriteAllText(temp, json);
                        if (File.Exists(Cache)) File.Replace(temp,Cache,null);
                        else File.Move(temp,Cache);
                    } finally { if (File.Exists(temp)) File.Delete(temp); }
                } catch (Exception) { status.Text += "   ·   Could not save cache."; }
            }
        } catch (Exception ex) {
            if (!IsDisposed && request==refreshRequest) status.Text = "Refresh failed. List unchanged. " +
                (ex is TaskCanceledException ? "Request timed out." : "Check your connection or try again later.");
        } finally {
            if (!IsDisposed && request==refreshRequest) {requestingMine=false;recent.Enabled=mine.Enabled=true;}
        }
    }
}
