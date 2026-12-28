using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

// A rolling listing only tells us which replays were advertised at the time.
internal sealed class CloudCheck {
    internal readonly string Label;
    internal readonly string Reason;
    internal readonly DateTime Checked=DateTime.Now;
    internal CloudCheck(string label,string reason) {Label=label;Reason=reason;}
    internal static async Task<CloudCheck> Probe(HttpClient client,string id,CancellationToken token) {
        if(!Replay.ValidID(id)) throw new ArgumentException("Invalid replay ID");
        using(var response=await client.GetAsync(ReplayArchive.Host+"replay/"+id+"/file/replay.header",token).ConfigureAwait(false)) {
            int status=(int)response.StatusCode;
            if(status==404 || status==410)
                return new CloudCheck("Not found","Replay header unavailable (HTTP "+status+"). Your local files are unchanged.");
            if(response.StatusCode==HttpStatusCode.OK) {
                var data=await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                if(data.Length>=24 && BitConverter.ToUInt32(data,0)==0x2CF5A13D)
                    return new CloudCheck("Online","Replay header found. Full playback has not been tested.");
            }
            return new CloudCheck("Unknown","No valid replay header (HTTP "+status+"). Try again later.");
        }
    }
}

public sealed partial class Browser {
    const string ComboHint="Highest count of damaging shock combos by one player. A blast counts once if it damages at least one other player.";
    readonly Button disconnect=new ActionButton {Text="Copy disconnect"};
    readonly HashSet<string> savedIDs=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> listedIDs=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,CloudCheck> cloudResults=new Dictionary<string,CloudCheck>(StringComparer.OrdinalIgnoreCase);
    CancellationTokenSource cloudScan;
    string checkingID;
    Form StatusLegend() {
        var dialog=new Form {Text="Replay status legend",Font=Font,ForeColor=ForeColor,BackColor=LauncherTheme.Background,
            StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,
            MinimizeBox=false,MaximizeBox=false,ShowInTaskbar=false,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink};
        var table=new TableLayoutPanel {ColumnCount=2,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Padding=new Padding(16)};
        dialog.Controls.Add(table);
        Action<string,string> row=(label,meaning)=>{
            table.Controls.Add(new Label {Text=label,AutoSize=true,Margin=new Padding(4,6,18,6),ForeColor=LauncherTheme.Link});
            table.Controls.Add(new Label {Text=meaning,AutoSize=true,MaximumSize=new Size(460,0),Margin=new Padding(4,6,4,6)});
        };
        row("On disk","Yes means the match is in the selected backup folder. No means it’s absent. Checking means a scan is running. Unknown means the folder is unavailable.");
        row("Cloud","Every match in Saved matches is local. Check cloud requests one replay header. Check cloud list checks the filtered matches.");
        row("Listed","The match appeared in the latest public list loaded by the app.");
        row("Not listed","The match was absent from that list. It may still be online.");
        row("Checking","The app is requesting the replay header.");
        row("Online","The server returned a valid replay header. Full playback is unverified.");
        row("Not found","The server reported the replay header missing (HTTP 404 or 410).");
        row("Unknown","No public list is loaded, or the check was inconclusive.");
        row("Max combos",ComboHint+" A dash means the full recording hasn’t been indexed or its damage data is unavailable.");
        var close=new ActionButton {Text="Close",DialogResult=DialogResult.OK,Anchor=AnchorStyles.Right,Size=new Size(94,34),Margin=new Padding(4,12,4,4)};
        table.Controls.Add(close,1,9);
        dialog.AcceptButton=dialog.CancelButton=close;
        LauncherTheme.Apply(dialog);return dialog;
    }
    void PublicListingChanged() {
        listedIDs.Clear();
        foreach(var row in publicFeed.Rows) listedIDs.Add(row.sessionName);
        if(showingSaved) RefreshAvailability();
    }
    string Availability(string id) {
        if(!showingSaved) {
            if(libraryUnavailable) return "Unknown";
            if(!libraryLoaded) return "Checking";
            return savedIDs.Contains(id)?"Yes":"No";
        }
        if(checkingID==id) return "Checking";
        CloudCheck result;
        if(cloudResults.TryGetValue(id,out result)) return result.Label;
        if(publicFeed==null) return "Unknown";
        return listedIDs.Contains(id)?"Listed":"Not listed";
    }
    string AvailabilityHint(string id) {
        if(!showingSaved) return "On disk in the selected archive · "+Availability(id);
        if(checkingID==id) return "Checking the cloud replay header…";
        CloudCheck result;
        if(cloudResults.TryGetValue(id,out result))
            return result.Checked.ToString("g")+" · "+result.Reason;
        if(publicFeed==null) return "No public listing loaded. Use Check cloud to check this replay.";
        return (listedIDs.Contains(id)?"In the public list":"Outside the recent list")+" as of "+publicFeed.Time.ToString("g")+
            ". Use Check cloud to verify the replay header.";
    }
    void PaintAvailability(ListViewItem item) {
        var state=Availability(item.Name);
        var cell=item.SubItems[6];
        cell.Text=state;
        item.UseItemStyleForSubItems=false;
        cell.ForeColor=state=="Yes" || state=="Online"?LauncherTheme.Green:
            state=="Not found"?LauncherTheme.Red:state=="Listed"?LauncherTheme.Link:LauncherTheme.Muted;
        var d=Find(item.Name);
        item.ToolTipText=AvailabilityHint(item.Name)+(d==null?"":"\r\n"+d.Coverage+"   ·   "+d.Players.Count+" player names, "+d.Bots.Count+" bots")+
            "\r\n"+(d!=null && d.MaxShockCombos.HasValue?ComboHint:
                d!=null && d.Coverage=="Full recording" && d.StatsVersion==ShockCombos.Version?
                "Max combos unavailable for this recording.":"Max combos requires a fully indexed backup.");
    }
    void AvailabilityActions() {
        if(!showingSaved) {
            disconnect.Text="Copy disconnect";disconnect.Enabled=true;
            tips.SetToolTip(disconnect,"Copy the console command to leave a replay or match.");
            return;
        }
        disconnect.Text=cloudScan==null?"Check cloud list":"Stop checking";
        disconnect.Enabled=cloudScan!=null || list.Items.Count>0;
        tips.SetToolTip(disconnect,"Check the replay header for each filtered row. Only headers are requested.");
        detailAction.Enabled=selectedID!=null && cloudScan==null;
        if(cloudScan!=null)return;
        if(selectedID!=null && (!sourcePlugin || cloudResults.ContainsKey(selectedID)))hint.Text=AvailabilityHint(selectedID);
        else if(sourcePlugin)hint.Text="Double-click to copy a local command. Paste in UT4 with ~ and Ctrl+V, then press Enter. Keep the browser running.";
        else hint.Text=Platform.Windows?"Install ReplaySource above to use an open UT4 session, or double-click a match to launch UT4 separately.":
            "Double-click a match to play its local backup. Unlisted matches may still be online.";
    }
    void RefreshAvailability() {
        if(order==6 && cloudScan==null) {RenderRows();return;}
        list.BeginUpdate();
        try {foreach(ListViewItem item in list.Items) PaintAvailability(item);}
        finally {list.EndUpdate();}
        AvailabilityActions();
    }
    async void CheckCloud(bool all) {
        if(cloudScan!=null) {cloudScan.Cancel();return;}
        if(!showingSaved || offlineTest)return;
        var ids=(all?list.Items.Cast<ListViewItem>():list.SelectedItems.Cast<ListViewItem>()).Select(item=>item.Name).ToArray();
        if(ids.Length==0) return;
        var cts=cloudScan=new CancellationTokenSource();
        int completed=0,missing=0;
        AvailabilityActions();
        string finished=null;
        try {
            foreach(string id in ids) {
                cts.Token.ThrowIfCancellationRequested();
                if(completed!=0) await Task.Delay(500,cts.Token);
                checkingID=id;
                var item=list.Items[id];
                if(item!=null) PaintAvailability(item);
                hint.Text="Checking cloud header "+(completed+1)+" of "+ids.Length+"…";
                CloudCheck result;
                try {result=await CloudCheck.Probe(Client,id,cts.Token);}
                catch(Exception ex) {
                    cts.Token.ThrowIfCancellationRequested();
                    if(!(ex is HttpRequestException || ex is OperationCanceledException || ex is System.IO.IOException)) throw;
                    result=new CloudCheck("Unknown","Could not reach the replay server. Try again later.");
                }
                cts.Token.ThrowIfCancellationRequested();
                cloudResults[id]=result;completed++;
                if(result.Label=="Not found") missing++;
                checkingID=null;
                item=list.Items[id];
                if(item!=null) PaintAvailability(item);
                if(result.Label=="Unknown") {finished=result.Reason;break;}
            }
        } catch(OperationCanceledException) {finished="Cloud check stopped.";}
        finally {
            checkingID=null;cloudScan=null;cts.Dispose();
            if(!IsDisposed && !exiting && showingSaved) {
                if(finished==null && all) finished=completed+" checked · "+missing+" not found online.";
                RefreshAvailability();
                status.Text=finished??archive;
            }
        }
    }
}
