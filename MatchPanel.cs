using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

public sealed partial class Browser {
    readonly Dictionary<string,MatchDetails> details=new Dictionary<string,MatchDetails>(StringComparer.OrdinalIgnoreCase);
    readonly ComboBox hostFilter=new ComboBox {DropDownStyle=ComboBoxStyle.DropDownList};
    readonly Button indexButton=new Button {Text="Index list"};
    readonly Button more=new Button {Text="Scan checkpoints",Enabled=false};
    readonly Button rosterCopy=new Button {Text="Copy names",Enabled=false};
    readonly Label indexInfo=new Label {TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};
    readonly Label matchTitle=new Label {Font=new Font("Segoe UI",13,FontStyle.Bold),AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft};
    readonly Label matchHost=new Label {Font=new Font("Segoe UI",10,FontStyle.Bold),AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft};
    readonly Label matchMode=new Label {AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft};
    readonly Label rosterTitle=new Label {Font=new Font("Segoe UI",10,FontStyle.Bold),TextAlign=ContentAlignment.MiddleLeft};
    readonly Label coverage=new Label {AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft};
    readonly ListBox people=new ListBox {BorderStyle=BorderStyle.None,IntegralHeight=false,ItemHeight=23,HorizontalScrollbar=true};
    readonly ToolTip tips=new ToolTip();
    CancellationTokenSource selection, indexing;
    List<Replay> detailRows;
    bool drawing, offlineTest=false;
    int order=-1;
    bool descending;
    string selectedID;

    sealed class ViewState {
        public string Query="",Host,Selection;
        public int Filter,Order=-1;
        public bool Descending;
        public MatchRule Rule;
    }
    readonly Dictionary<ReplayView,ViewState> viewStates=new Dictionary<ReplayView,ViewState>();
    List<Replay> lastPublic,lastPersonal;

    void UpdateViewButtons() {
        SetViewButton(publicMatches,ReplayView.Public,"Public matches");
        string total=libraryLoaded && !libraryUnavailable && !showingSaved?" ("+localRows.Count+")":"";
        SetViewButton(saved,ReplayView.Saved,"Saved matches"+total);
        SetViewButton(favoritesButton,ReplayView.Favorites,"★ Favorites");
        SetViewButton(mine,ReplayView.Mine,"My replays…");
        UpdateFavoriteButton();
    }
    void SetViewButton(RadioButton button,ReplayView view,string name) {
        bool active=currentView==view;
        Color blue=Color.FromArgb(24,77,153);
        button.Checked=active;
        button.AccessibleName=name;
        button.Text=(active && view!=ReplayView.Favorites?"✓  ":"")+name;
        button.BackColor=active?blue:Color.White;
        button.ForeColor=active?Color.White:ForeColor;
        button.FlatAppearance.BorderColor=active?blue:Color.FromArgb(185,198,216);
        button.FlatAppearance.CheckedBackColor=blue;
        button.FlatAppearance.MouseOverBackColor=active?blue:Color.FromArgb(228,238,252);
        button.FlatAppearance.MouseDownBackColor=active?blue:Color.FromArgb(210,226,249);
    }
    void SwitchView(ReplayView target,List<Replay> incoming=null) {
        // Public responses may update the cache in any view. A delayed personal
        // request must never take over a list the user just selected.
        if(requestingMine) {++refreshRequest;requestingMine=false;recent.Enabled=mine.Enabled=true;}
        if(currentView==ReplayView.Public)lastPublic=rows;
        if(currentView==ReplayView.Mine)lastPersonal=rows;
        viewStates[currentView]=new ViewState {Query=search.Text,Host=hostFilter.Text,Filter=filter.SelectedIndex,
            Selection=selectedID,Order=order,Descending=descending,Rule=searchRule};
        ViewState state;
        if(!viewStates.TryGetValue(target,out state))state=new ViewState {Filter=target==ReplayView.Favorites?2:0};
        CancelReads();
        if(cloudScan!=null)cloudScan.Cancel();
        currentView=target;
        if(incoming!=null)rows=incoming;
        else if(showingSaved)rows=localRows;
        else if(target==ReplayView.Mine)rows=lastPersonal;
        else rows=publicFeed!=null?publicFeed.Rows:lastPublic??new List<Replay>();
        drawing=true;
        try {
            filter.Visible=indexButton.Visible=!showingSaved;
            playerFilter.Visible=showingSaved;
            if(showingSaved)PopulatePlayers();
            copy.Text=showingSaved?"Open match folder":"Copy play command";
            hint.Text=PlayHint;
            filter.SelectedIndex=state.Filter;search.Text=state.Query;
            order=state.Order;descending=state.Descending;
            selectedID=state.Selection!=null && rows.Any(r=>r.sessionName==state.Selection)?state.Selection:null;
            SetSearchRule(state.Rule);
            detailRows=null;
        } finally {drawing=false;}
        UpdateViewButtons();
        DrawMatchRows(state.Host);
        if(list.SelectedItems.Count==1)list.SelectedItems[0].EnsureVisible();
        if(showingSaved)status.Text=archive;
        else if(showingFavorites)status.Text="Stars are stored on this computer. Backup and retention rules are unchanged.";
        else if(target==ReplayView.Mine)status.Text="Showing your replays.";
        else status.Text=publicFeed!=null?"Public list updated "+publicFeed.Time.ToString("g"):
            !recent.Enabled?"Loading public matches…":"No public list loaded. Click Refresh public.";
    }
    void BuildBrowser() {
        const AnchorStyles l=AnchorStyles.Left,r=AnchorStyles.Right,t=AnchorStyles.Top,b=AnchorStyles.Bottom;
        int w=browsePage.ClientSize.Width, h=browsePage.ClientSize.Height;
        int panelX=w-330, grid=panelX-34;
        filter.Items.AddRange(new object[]{"Finished","Live","All matches"});filter.SelectedIndex=0;
        hostFilter.Items.Add("All servers");hostFilter.SelectedIndex=0;
        hint.Text=PlayHint;
        copy.BackColor=Color.FromArgb(24,77,153);copy.ForeColor=Color.White;copy.FlatStyle=FlatStyle.Flat;
        foreach(var button in new[]{publicMatches,saved,favoritesButton,mine}) {
            button.Appearance=Appearance.Button;
            button.AutoCheck=false;button.TabStop=true;
            button.UseVisualStyleBackColor=false;button.FlatStyle=FlatStyle.Flat;
            button.TextAlign=ContentAlignment.MiddleCenter;
            button.Font=new Font(Font.FontFamily,button==saved || button==publicMatches?11f:10f,FontStyle.Bold);
        }
        Place(publicMatches,20,10,184,44,l|t);
        Place(saved,204,10,216,44,l|t);
        count.AutoEllipsis=true;
        count.ForeColor=Color.FromArgb(65,88,115);
        Place(count,437,12,w-890,40,l|r|t);
        Place(favoritesButton,w-442,12,126,40,r|t);
        Place(mine,w-316,12,138,40,r|t);
        Place(recent,w-164,12,144,40,r|t);
        UpdateViewButtons();
        tips.SetToolTip(publicMatches,"Show the latest public list already loaded on this computer.");
        tips.SetToolTip(recent,"Fetch the latest public matches without switching views.");
        Place(new Label {Text="Search",TextAlign=ContentAlignment.MiddleLeft},22,64,62,30,l|t);
        Place(search,85,67,w-642,28,l|r|t);
        Place(hostFilter,w-545,67,210,28,r|t);
        Place(filter,w-323,67,146,28,r|t);
        Place(indexButton,w-164,62,144,36,r|t);
        playerFilter.Visible=false;
        Place(playerFilter,w-323,67,303,28,r|t);
        tips.SetToolTip(playerFilter,"Pick a player or type the start of their name to filter the local archive.");
        playerFilter.SelectedIndexChanged+=delegate {if(!drawing && showingSaved) RenderRows();};
        Place(indexInfo,21,103,w-366,28,l|r|t);
        var legend=new LinkLabel {Text="Status legend",TextAlign=ContentAlignment.MiddleCenter,LinkColor=Color.FromArgb(24,77,153)};
        Place(legend,w-340,103,120,28,r|t);
        legend.LinkClicked+=delegate {
            using(var dialog=StatusLegend()) dialog.ShowDialog(this);
        };
        Place(ruleButton,w-214,101,194,32,r|t);
        ruleButton.Click+=delegate {
            if(searchRule==null) tabs.SelectedTab=retentionPage;
            else {SetSearchRule(null);RenderRows();}
        };
        Place(list,20,140,grid,h-248,t|b|l|r);
        Place(hint,20,h-103,grid,42,l|b|r);
        Place(status,20,h-56,grid-364,42,l|b|r);
        Place(disconnect,panelX-368,h-55,158,38,b|r);
        Place(copy,panelX-202,h-55,188,38,b|r);
        var panel=new Panel {BackColor=Color.White,BorderStyle=BorderStyle.FixedSingle};
        Place(panel,panelX,140,310,h-157,r|t|b);
        int ph=panel.ClientSize.Height;
        Action<Control,int,int,int,int,AnchorStyles> put=(c,x,y,width,height,anc)=>{
            c.SetBounds(x,y,width,height); c.Anchor=anc; panel.Controls.Add(c);
        };
        put(matchTitle,14,10,234,36,l|t);
        put(favoriteAction,253,7,44,42,l|t);
        put(matchHost,16,48,278,26,l|t);
        put(matchMode,16,74,278,25,l|t);
        put(new Label{BackColor=Color.FromArgb(210,220,233)},15,107,278,1,l|t);
        put(rosterTitle,16,114,278,29,l|t);
        put(people,16,149,277,ph-332,l|t|b);
        put(coverage,16,ph-179,278,78,l|b);
        put(more,12,ph-92,157,36,l|b);
        put(rosterCopy,175,ph-92,121,36,l|b);
        put(saveMatch,12,ph-49,284,36,l|b);
        saveMatch.Click+=delegate {if(IsSaved(CurrentReplay()))PlayLocal();else BackupSelection();};
        coverage.ForeColor=indexInfo.ForeColor=Color.FromArgb(65,88,115);
        people.ForeColor=ForeColor;
        people.Font=new Font("Segoe UI",10.5f);
        matchHost.ForeColor=Color.FromArgb(24,77,153);
        tips.SetToolTip(search,"Filter loaded matches by map, player, server, mode or replay ID.");
        tips.SetToolTip(people,"Double-click a name to search this list for that player.");
        tips.SetToolTip(indexButton,"Fetch opening data and the latest checkpoint for unindexed matches. Results stay on this PC.");
        list.HeaderStyle=ColumnHeaderStyle.Clickable;
        list.ShowItemToolTips=true;
        list.Columns.Add("Start time",128);
        list.Columns.Add("Map",210);
        list.Columns.Add("Server",144);
        list.Columns.Add("Mode",135);
        list.Columns.Add("Players",72,HorizontalAlignment.Center);
        list.Columns.Add("Length",70,HorizontalAlignment.Right);
        list.Columns.Add("On disk",91,HorizontalAlignment.Center).DisplayIndex=2;
        list.Columns.Add("★",36,HorizontalAlignment.Center).DisplayIndex=0;
        BuildFavorites();
        Action resize=delegate {
            if(list.Columns.Count!=8) return;
            int width=list.ClientSize.Width;
            bool compact=width<770;
            list.Columns[0].Width=compact?108:128;
            list.Columns[2].Width=compact?95:132;
            list.Columns[3].Width=compact?81:116;
            list.Columns[4].Width=compact?59:72;
            list.Columns[5].Width=compact?55:70;
            list.Columns[6].Width=compact?76:95;
            list.Columns[1].Width=Math.Max(94,width-22-list.Columns.Cast<ColumnHeader>().Where(c=>c.Index!=1).Sum(c=>c.Width));
        };
        resize();
        list.SizeChanged+=delegate {resize();};
        list.ColumnClick+=(s,e)=>{descending=order==e.Column?!descending:e.Column==0 || e.Column>=4;order=e.Column; RenderRows();};
        search.TextChanged+=delegate {RenderRows();};
        filter.SelectedIndexChanged+=delegate {RenderRows();};
        hostFilter.SelectedIndexChanged+=delegate {if(!drawing) RenderRows();};
        list.SelectedIndexChanged+=delegate {if(!drawing) SelectMatch();};
        list.ItemActivate+=delegate {
            if(starClick)return;
            if(showingSaved || (showingFavorites && IsSaved(CurrentReplay())))PlayLocal();else CopySelection();
        };
        copy.Click+=delegate {CopySelection();};
        disconnect.Click+=delegate {if(showingSaved) CheckCloud(true);else CopyText("disconnect");};
        recent.Click+=async delegate {await RefreshList(null);};
        publicMatches.Click+=delegate {if(currentView!=ReplayView.Public || requestingMine)SwitchView(ReplayView.Public);};
        saved.Click+=delegate {if(!showingSaved || requestingMine)ReadArchive();};
        mine.Click+=async delegate {await MyMatches();};
        indexButton.Click+=delegate {IndexList();};
        more.Click+=delegate {if(showingSaved) CheckCloud(false);else SelectMatch(true);};
        rosterCopy.Click+=delegate {
            var d=Find(selectedID);
            if(d==null || d.Players.Count==0) return;
            try { Clipboard.SetText(String.Join(Environment.NewLine,d.Players));status.Text="Player names copied."; }
            catch(System.Runtime.InteropServices.ExternalException) {status.Text="Clipboard busy. Try again.";}
        };
        people.DoubleClick+=delegate {
            var d=Find(selectedID);
            if(d!=null && people.SelectedIndex>=0 && people.SelectedIndex<d.Players.Count)
                search.Text=d.Players[people.SelectedIndex];
        };
        Disposed+=delegate { CancelReads(); if(cloudScan!=null)cloudScan.Cancel(); tips.Dispose(); };
        ShowMatch(null,null);
    }
    void CancelReads() {
        if(selection!=null) selection.Cancel();
        if(indexing!=null) indexing.Cancel();
    }
    MatchDetails Find(string id) {
        MatchDetails d;return id!=null && details.TryGetValue(id,out d)?d:null;
    }
    void ResetIndex() {
        CancelReads();
        detailRows=rows; details.Clear();
        foreach(var row in rows) {
            MatchDetails d;
            if(!localDetails.TryGetValue(row.sessionName,out d) && !showingSaved) d=MatchReader.Cached(row);
            if(d!=null) details[row.sessionName]=d;
        }
        hostFilter.Items.Clear();hostFilter.Items.Add("All servers");hostFilter.SelectedIndex=0;
        foreach(var host in details.Values.Select(d=>d.Host).Where(h=>h.Length>0).Distinct().OrderBy(h=>h))
            hostFilter.Items.Add(host);
    }
    void IndexLabel() {
        if(showingFavorites && indexing==null)
            indexInfo.Text=favorites.Count==0?"No favorites yet. Click the star beside a match to add it here.":
                "All starred matches    •    Play local copies or back up available matches.";
        else if(showingSaved)
            indexInfo.Text=LibraryStatus()+"    •    All matches here are saved locally.";
        else if(indexing==null)
            indexInfo.Text=details.Count+" of "+rows.Count+" indexed    •    Search by map, player, server or mode. Select a match for details.";
    }
    void ShowMatch(Replay row,MatchDetails d) {
        people.Items.Clear();
        ShowStar(row);
        matchTitle.Text=row==null?"Match details":row.friendlyName;
        tips.SetToolTip(matchTitle,matchTitle.Text);
        matchHost.Text=d==null?"":d.Host.Length>0?d.Host:"Server unknown";
        tips.SetToolTip(matchHost,d==null?"":d.Evidence+"   "+d.Host);
        matchMode.Text=d==null?"":(d.Mode.Length>0?d.Mode:"Mode unknown")+"   ·   "+row.LocalTime.ToString("MMM d, HH:mm");
        rosterTitle.Text=d==null?"":"Players  "+d.Players.Count+"      Bots  "+d.Bots.Count;
        rosterCopy.Enabled=d!=null && d.Players.Count>0;
        more.Text="Scan checkpoints";
        more.Enabled=d!=null && !showingSaved && d.Coverage!="Full recording" && d.Coverage!="All checkpoints";
        tips.SetToolTip(more,showingSaved?"Request only the selected match’s replay header from the server.":"Check intermediate snapshots for players who joined and left between samples.");
        AvailabilityActions();
        if(d==null) {coverage.Text=row==null?"Select a match to see the server and roster.":"Reading replay data…";return;}
        foreach(string name in d.Players) people.Items.Add(name);
        foreach(string name in d.Bots) people.Items.Add("[Bot]  "+name);
        coverage.Text=d.Coverage+"   ·   "+(d.Host==""?"Host unavailable":d.Evidence)+"\r\n"+
            (d.Coverage=="Full recording"?"Names detected in the saved replay.":"Snapshots can miss short visits.")+
            "\r\nDouble-click a player to search.";
    }
    void UpdateRow(ListViewItem item,MatchDetails d) {
        if(d==null) return;
        item.SubItems[2].Text=d.Host==""?"Unknown":d.Host;
        item.SubItems[3].Text=d.Mode==""?"Unknown":d.Mode;
        item.SubItems[4].Text=d.Players.Count.ToString();
        PaintAvailability(item);
    }
    void RememberDetails(Replay row,MatchDetails d) {
        MatchDetails local;
        if(localDetails.TryGetValue(row.sessionName,out local)) d=local;
        details[row.sessionName]=d;
        if(tabs.SelectedTab==backupPage) PreviewDetail(row,d);
        if(d.Host.Length>0 && !hostFilter.Items.Contains(d.Host)) hostFilter.Items.Add(d.Host);
        if(!String.IsNullOrWhiteSpace(search.Text) || hostFilter.SelectedIndex>0 || searchRule!=null) {
            RenderRows();
        } else {
            var item=list.Items[row.sessionName];
            if(item!=null) UpdateRow(item,d);
        }
        if(row.sessionName==selectedID) ShowMatch(row,d);
        IndexLabel();
    }
    async void SelectMatch(bool deep=false) {
        var row=list.SelectedItems.Count==1?(Replay)list.SelectedItems[0].Tag:null;
        copy.Enabled=row!=null;
        UpdateBackupAction();
        string id=row==null?null:row.sessionName;
        if(!deep && selectedID==id && id!=null) return;
        if(selection!=null) selection.Cancel();
        selectedID=id;
        var d=Find(id);
        ShowMatch(row,d);
        if(showingSaved) {
            if(row!=null && d==null) coverage.Text="Waiting for the background index. Results appear automatically.";
            return;
        }
        if(row==null || offlineTest || (!deep && d!=null && d.Coverage!="Opening sample")) return;
        bool local=showingSaved;
        string folderPath=archive;
        var cts=selection=new CancellationTokenSource();
        if(deep) {coverage.Text="Reading checkpoints… Select another match to cancel.";more.Enabled=false;}
        try {
            await Task.Delay(170,cts.Token);
            var result=await Task.Run(()=>MatchReader.Read(row,folderPath,local,deep,cts.Token));
            if(!IsDisposed && !cts.IsCancellationRequested) RememberDetails(row,result);
        } catch(Exception) {
            if(!IsDisposed && !cts.IsCancellationRequested) {
                coverage.Text="Could not read this replay. It may have expired or the service may be busy.";
                more.Enabled=true; more.Text="Retry";
            }
        } finally {if(selection==cts)selection=null;cts.Dispose();}
    }
    async void IndexList() {
        if(indexing!=null) {indexing.Cancel();return;}
        var cts=indexing=new CancellationTokenSource();
        var local=showingSaved;
        var path=archive;
        var batch=rows.Where(r=>Find(r.sessionName)==null || Find(r.sessionName).Coverage=="Opening sample" ||
            (local && Find(r.sessionName).Coverage!="Full recording")).ToList();
        indexButton.Text="Stop indexing";
        int failed=0, next=0, completed=0;
        bool halted=false;
        // Both workers take the next row and publish results on the UI thread.
        // Only the read and decoding run off-thread.
        Func<Task> worker=async delegate {
            while(!cts.IsCancellationRequested && !IsDisposed && next<batch.Count && !halted) {
                var row=batch[next++];
                indexInfo.Text=String.Format("Indexing    •    {0} of {1} checked    •    {2} unavailable",completed,batch.Count,failed);
                try {
                    var d=await Task.Run(()=>MatchReader.Read(row,path,local,false,cts.Token));
                    if(!cts.IsCancellationRequested && !IsDisposed) RememberDetails(row,d);
                } catch(Exception ex) {
                    if(cts.IsCancellationRequested) return;
                    failed++;
                    if(ex is IOException || failed>=5) halted=true;
                }
                completed++;
            }
        };
        try {
            await Task.WhenAll(worker(),worker());
        } finally {
            bool canceled=cts.IsCancellationRequested;
            indexing=null;cts.Dispose();
            if(!IsDisposed) {
                indexButton.Text="Index list";
                if(canceled) IndexLabel();
                else {
                    RenderRows();
                    if(failed>0) status.Text=failed+" unavailable. Retry indexing later.";
                }
            }
        }
    }
    object SortValue(Replay r) {
        var d=Find(r.sessionName);
        switch(order) {
            case 0:return r.LocalTime;
            case 1:return r.friendlyName;
            case 2:return d==null?"":d.Host;
            case 3:return d==null?"":d.Mode;
            case 4:return d==null?-1:d.Players.Count;
            case 6:return Availability(r.sessionName);
            case StarColumn:return favorites.Contains(r.sessionName);
            default:return r.demoTimeInMs;
        }
    }
    void RenderRows() {DrawMatchRows(null);}
    void DrawMatchRows(string restoreHost) {
        if(drawing) return;
        drawing=true;
        string old=selectedID;
        list.BeginUpdate();
        try {
            if(detailRows!=rows) {
                ResetIndex();selectedID=null;
                if(restoreHost!=null && hostFilter.Items.Contains(restoreHost))hostFilter.SelectedItem=restoreHost;
            }
            list.Columns[6].Text=showingSaved?"Cloud":"On disk";
            string[] terms=search.Text.Split(new[]{' ','\t'},StringSplitOptions.RemoveEmptyEntries);
            list.Items.Clear();
            var items=order<0?rows.AsEnumerable():descending?rows.OrderByDescending(SortValue):rows.OrderBy(SortValue);
            foreach(var r in items) {
                if((filter.SelectedIndex==0 && r.bIsLive) || (filter.SelectedIndex==1 && !r.bIsLive)) continue;
                var d=Find(r.sessionName);
                if(searchRule!=null && searchRule.Evaluate(d)!=Verdict.Keep) continue;
                if(hostFilter.SelectedIndex>0 && (d==null || d.Host!=hostFilter.Text)) continue;
                if(showingSaved && playerFilter.SelectedIndex>0 &&
                   (d==null || !d.Players.Contains(playerFilter.Text,StringComparer.OrdinalIgnoreCase))) continue;
                if(terms.Any(term=>r.friendlyName.IndexOf(term,StringComparison.OrdinalIgnoreCase)<0 &&
                   r.sessionName.IndexOf(term,StringComparison.OrdinalIgnoreCase)<0 && (d==null || !d.Contains(term)))) continue;
                var duration=TimeSpan.FromMilliseconds(r.demoTimeInMs);
                var item=new ListViewItem(new[]{r.LocalTime.ToString("MMM d  HH:mm:ss"),r.friendlyName,"—","—","—",
                    r.bIsLive?"LIVE":((int)duration.TotalMinutes)+":"+duration.Seconds.ToString("00"),"",""}) {Tag=r,Name=r.sessionName};
                if(d==null) PaintAvailability(item);else UpdateRow(item,d);
                PaintStar(item);
                if(list.Items.Count%2==1) foreach(ListViewItem.ListViewSubItem cell in item.SubItems) cell.BackColor=Color.FromArgb(237,243,251);
                list.Items.Add(item);
                if(r.sessionName==old)item.Selected=true;
            }
            count.Text=(list.Items.Count==rows.Count?"":list.Items.Count+" of ")+rows.Count+(rows.Count==1?" match":" matches");
            IndexLabel();
        } finally {list.EndUpdate();drawing=false;}
        if (old==null && list.IsHandleCreated && list.Items.Count>0 && list.SelectedItems.Count==0 &&
            detailRows==rows && String.IsNullOrWhiteSpace(search.Text) && !offlineTest && Visible)
            list.Items[0].Selected=true;
        SelectMatch();
        AvailabilityActions();
        if(showingFavorites)hint.Text=favorites.Count==0?"Choose Public matches or Saved matches and click ☆ to favorite a match.":
            list.Items.Count==0?"No favorites match these filters.":"Double-click a local favorite to play it or an online favorite to copy its command.";
    }
}
