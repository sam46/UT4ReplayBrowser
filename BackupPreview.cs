using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

public sealed partial class Browser {
    sealed class ListingSnapshot {
        public List<Replay> Rows;
        public DateTime Time;
        public string Account;
    }
    ListingSnapshot publicFeed,personalFeed;
    readonly Label backupSummary=new Label {BackColor=Color.FromArgb(224,236,250),ForeColor=Color.FromArgb(22,63,113),
        TextAlign=ContentAlignment.MiddleLeft,Padding=new Padding(10,0,10,0),AutoEllipsis=true,UseMnemonic=false,Font=new Font("Segoe UI",10,FontStyle.Bold)};
    readonly Label backupCounts=new Label {TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};
    readonly Label previewScope=new Label {TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};
    readonly Button refreshPreview=new Button {Text="Refresh list"};
    readonly Button checkPreview=new Button {Text="Check details"};
    readonly ListView backupList=new ListView {View=View.Details,FullRowSelect=true,HideSelection=false,ShowItemToolTips=true,
        HeaderStyle=ColumnHeaderStyle.Nonclickable,MultiSelect=false};
    readonly Dictionary<string,MatchDetails> backupDetails=new Dictionary<string,MatchDetails>(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> suppressed=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    readonly List<Replay> uncheckedRows=new List<Replay>();
    CancellationTokenSource previewCheck;
    int previewGeneration;
    bool readingPreview,fetchingPreview;
    string previewError;
    ListingSnapshot PreviewSource() {
        if(!onlyMine.Checked) return publicFeed;
        return personalFeed!=null && personalFeed.Account==accountKey?personalFeed:null;
    }
    void BuildBackupPreview(Action<Control,int,int,int,int,AnchorStyles> put,int w,int h) {
        const AnchorStyles R=AnchorStyles.Top|AnchorStyles.Right,W=R|AnchorStyles.Left,B=AnchorStyles.Bottom|AnchorStyles.Left|AnchorStyles.Right;
        put(backupSummary,22,163,w-44,48,W);
        put(backupCounts,23,216,w-342,39,W);
        put(refreshPreview,w-307,218,130,34,R);
        put(checkPreview,w-168,218,146,34,R);
        put(backupList,22,259,w-44,h-401,B|AnchorStyles.Top);
        put(previewScope,23,h-139,w-493,52,B);
        previewScope.ForeColor=Color.FromArgb(65,88,115);
        backupList.Columns.Add("Preview",126);
        backupList.Columns.Add("Reason",225);
        backupList.Columns.Add("Local start",123);
        backupList.Columns.Add("Map",160);
        backupList.Columns.Add("Server",146);
        backupList.Columns.Add("Mode",140);
        backupList.Columns.Add("Players",170);
        Action resize=delegate {
            int width=backupList.ClientSize.Width;
            backupList.Columns[1].Width=width>1040?202:177;
            backupList.Columns[3].Width=width>1040?174:135;
            backupList.Columns[4].Width=width>1040?145:119;
            backupList.Columns[5].Width=width>1040?128:103;
            backupList.Columns[6].Width=Math.Max(115,width-23-backupList.Columns.Cast<ColumnHeader>().Take(6).Sum(c=>c.Width));
        };
        resize();backupList.SizeChanged+=delegate {resize();};
        tips.SetToolTip(refreshPreview,"Refresh the selected public or personal listing without backing up any files.");
        tips.SetToolTip(checkPreview,"Read opening and checkpoint samples for uncertain matches. This uses bandwidth and caches details without saving recordings.");
        refreshPreview.Click+=async delegate {await FetchBackupPreview();};
        checkPreview.Click+=async delegate {if(previewCheck!=null) StopPreviewCheck();else await CheckBackupPreview();};
        Disposed+=delegate {StopPreviewCheck();};
    }
    void PreviewFeed(List<Replay> feed,string id,DateTime when) {
        FinishFavorites(feed);
        var snapshot=new ListingSnapshot {Rows=feed,Time=when,Account=id==null?null:BackupFilters.AccountKey(id)};
        if(id==null) {publicFeed=snapshot;PublicListingChanged();}else personalFeed=snapshot;
        if(PreviewSource()==snapshot && tabs.SelectedTab==backupPage) LoadBackupPreview();
    }
    void PreviewDetail(Replay row,MatchDetails d) {
        if(tabs.SelectedTab!=backupPage) return;
        backupDetails[row.sessionName]=d;
        DrawBackupPreview();
    }
    void StopPreviewCheck() {
        if(previewCheck!=null) {
            previewCheck.Cancel();
            if(!IsDisposed && !exiting && cancellation==null) progress.Text="Preview check stopped. No recordings were backed up.";
        }
    }
    async void LoadBackupPreview() {
        StopPreviewCheck();
        int generation=++previewGeneration;
        var source=PreviewSource();var currentPolicy=policy;
        previewError=null;readingPreview=source!=null;
        suppressed.Clear();backupDetails.Clear();DrawBackupPreview();
        if(source==null) return;
        var cached=new Dictionary<string,MatchDetails>();
        var removed=new List<string>();
        try {
            await Task.Run(()=>{
                foreach(var row in source.Rows) {
                    if(row.bIsLive) continue;
                    var d=MatchReader.Cached(row);
                    if(d!=null) cached[row.sessionName]=d;
                    if(currentPolicy!=null && currentPolicy.Skipped(row.sessionName)) removed.Add(row.sessionName);
                }
            });
            if(generation!=previewGeneration || IsDisposed) return;
            foreach(var item in cached) if(!backupDetails.ContainsKey(item.Key)) backupDetails[item.Key]=item.Value;
            suppressed.UnionWith(removed);
        } catch(Exception) {
            if(generation==previewGeneration) previewError="Cannot read the preview. Check the archive and refresh.";
        } finally {
            if(generation==previewGeneration && !IsDisposed) {readingPreview=false;DrawBackupPreview();}
        }
    }
    async Task FetchBackupPreview() {
        if(fetchingPreview || offlineTest)return;
        string id=onlyMine.Checked?LocalAccount():null;
        if(onlyMine.Checked && (id==null || BackupFilters.AccountKey(id)!=accountKey)) {
            previewError="Account missing or changed. Verify Only my games again.";DrawBackupPreview();return;
        }
        fetchingPreview=true;DrawBackupPreview();
        try {
            var feed=Replay.Parse(await Client.GetStringAsync(Endpoint+(id==null?"":"&user="+id)));
            if(id==null && feed.Count==0) throw new InvalidOperationException();
            if(!IsDisposed) PreviewFeed(feed,id,DateTime.Now);
        } catch(Exception) {
            if(!IsDisposed && onlyMine.Checked==(id!=null)) previewError="Refresh failed. Retry when the replay service is available.";
        } finally {fetchingPreview=false;if(!IsDisposed)DrawBackupPreview();}
    }
    async Task CheckBackupPreview() {
        if(offlineTest || uncheckedRows.Count==0 || cancellation!=null) return;
        var cts=previewCheck=new CancellationTokenSource();
        var batch=uncheckedRows.ToArray();
        var reader=new ReplayArchive(archive,null,cts.Token) {Filters=DraftFilters()};
        MatchDetails result=null;
        reader.Inspected=(r,d)=>result=d;
        checkPreview.Text="Stop checking";DrawBackupPreview();
        try {
            for(int i=0;i<batch.Length;i++) {
                if(cts.IsCancellationRequested) break;
                var row=batch[i];
                progress.Text="Checking match "+(i+1)+" of "+batch.Length+"   ·   "+row.friendlyName;
                await Task.Run(()=>reader.Eligible(row));
                if(cts.IsCancellationRequested || IsDisposed)break;
                if(!showingSaved && rows.Any(r=>r.sessionName==row.sessionName)) RememberDetails(row,result);
                else PreviewDetail(row,result);
            }
            if(!IsDisposed && !cts.IsCancellationRequested) progress.Text="Preview checked. No recordings were backed up.";
        } catch(Exception) {
            if(!IsDisposed && !cts.IsCancellationRequested) progress.Text="Could not finish checking details. Unchecked matches will be checked during backup.";
        } finally {
            previewCheck=null;cts.Dispose();
            if(!IsDisposed) {checkPreview.Text="Check details";DrawBackupPreview();}
        }
    }
    void DrawBackupPreview() {
        if(tabs.SelectedTab!=backupPage || IsDisposed || exiting) return;
        var filters=DraftFilters();
        var source=PreviewSource();
        string missing=filters.MissingSelection();
        backupSummary.Text=filters.Summary();
        tips.SetToolTip(backupSummary,backupSummary.Text);
        backupSummary.ForeColor=missing==null?Color.FromArgb(22,63,113):Color.FromArgb(158,62,10);
        previewScope.Text=(source==null?"":(filters.Mine?"Personal list":"Public list")+" · "+source.Time.ToString("g")+"   ·   ")+
            "Auto checks every 5 min.\r\n"+(policy!=null && policy.Active!=null?"Retention also applies after download.":"Already saved and live games are skipped.");
        string blocked=missing!=null?"Complete the filters to preview matches.":fetchingPreview?"Refreshing the match list…":previewError;
        if(blocked==null && source==null) blocked=filters.Mine?"Click Refresh list to preview your games.":"Click Refresh list to load recent public games.";
        if(blocked==null && (readingPreview || !libraryLoaded)) blocked="Checking cached details and saved matches…";
        if(blocked==null && libraryUnavailable) blocked="Archive unavailable. Cannot check saved matches.";
        uncheckedRows.Clear();
        int eligible=0,savedCount=0,live=0,skipped=0;
        int top=backupList.Items.Count==0 || backupList.TopItem==null?0:backupList.TopItem.Index;
        backupList.BeginUpdate();
        try {
            backupList.Items.Clear();
            if(blocked==null) {
                var savedIDs=new HashSet<string>(localRows.Select(r=>r.sessionName),StringComparer.OrdinalIgnoreCase);
                foreach(var row in source.Rows) {
                    string id=row.sessionName;
                    MatchDetails d;
                    if(!localDetails.TryGetValue(id,out d) && !backupDetails.TryGetValue(id,out d)) d=Find(id);
                    string action,reason;
                    Color color=Color.FromArgb(83,99,117);
                    if(row.bIsLive) {action="Live";reason="Still playing";live++;}
                    else if(savedIDs.Contains(id)) {action="Saved";reason="Already in archive";savedCount++;}
                    else if(suppressed.Contains(id)) {action="Skip";reason="Removed by retention";skipped++;}
                    else if(filters.Matches(d)) {
                        action="Back up";reason=filters.NeedsDetails?"Matches all filters":filters.Mine?"Your finished game":"Finished public game";
                        color=Color.FromArgb(18,111,69);eligible++;
                    } else if(filters.NeedsCheck(d)) {
                        action="Needs check";reason=d==null?"Details not indexed":filters.Servers.Length>0 && d.Host==""?"Check server":
                            filters.Modes.Length>0 && d.Mode==""?"Check mode":"Check player list";
                        color=Color.FromArgb(152,86,6);uncheckedRows.Add(row);
                    } else {action="Skip";reason=filters.Exclusion(d);skipped++;}
                    var item=new ListViewItem(new[]{action,reason,row.LocalTime.ToString("MMM d  HH:mm"),row.friendlyName,
                        d==null?"":d.Host,d==null?"":d.Mode,d==null?"":String.Join(", ",d.Players)}) {Name=id,UseItemStyleForSubItems=false};
                    item.ForeColor=color;
                    item.ToolTipText=row.friendlyName+"   ·   "+reason+(d==null?"":"\r\n"+d.Host+"   "+d.Mode+"\r\n"+String.Join(", ",d.Players));
                    backupList.Items.Add(item);
                }
            }
            if(top>0 && top<backupList.Items.Count) backupList.TopItem=backupList.Items[top];
        } finally {backupList.EndUpdate();}
        backupCounts.Text=blocked??String.Format("Preview    ·    {0} to back up    ·    {1} to check    ·    {2} saved    ·    {3} skipped    ·    {4} live",
            eligible,uncheckedRows.Count,savedCount,skipped,live);
        tips.SetToolTip(backupCounts,backupCounts.Text+"   ·   Latest listing only. Automatic backups also retry queued matches.");
        refreshPreview.Enabled=!fetchingPreview && previewCheck==null && cancellation==null;
        checkPreview.Enabled=cancellation==null && (previewCheck!=null || (blocked==null && uncheckedRows.Count>0));
        if(cancellation==null) once.Enabled=backup.Enabled=trayOnce.Enabled=trayToggle.Enabled=missing==null;
    }
}
