using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

// A bookmark needs enough listing data to survive a cloud refresh. No account
// ID, player roster or recording is written here.
internal sealed class Favorites {
    readonly string path;
    Dictionary<string,Replay> matches=new Dictionary<string,Replay>(StringComparer.OrdinalIgnoreCase);
    internal Favorites(string path) {this.path=path;}
    internal int Count {get{return matches.Count;}}
    internal bool Contains(string id) {return id!=null && matches.ContainsKey(id);}
    internal List<Replay> Rows() {return matches.Values.OrderByDescending(r=>r.LocalTime).ToList();}
    Dictionary<string,Replay> Read() {
        if(!File.Exists(path))return new Dictionary<string,Replay>(StringComparer.OrdinalIgnoreCase);
        return Replay.Parse(File.ReadAllText(path),true).ToDictionary(r=>r.sessionName,StringComparer.OrdinalIgnoreCase);
    }
    internal void Load() {matches=Read();}
    void Write(Dictionary<string,Replay> next) {
        var json=new JavaScriptSerializer {MaxJsonLength=Int32.MaxValue};
        ReplayArchive.Atomic(path,Encoding.UTF8.GetBytes(json.Serialize(new ReplayList {replays=next.Values.ToList()})));
        matches=next;
    }
    internal void Set(Replay row,bool add) {
        if(!Replay.ValidID(row.sessionName))throw new InvalidDataException("Invalid replay ID.");
        // Re-read before editing so another browser's stars are preserved.
        var next=Read();
        if(!add)next.Remove(row.sessionName);
        else next[row.sessionName]=row;
        Write(next);
    }
    // A live favorite can later finish in the cloud or the backup worker.
    // Never replace a finished bookmark with an older live snapshot.
    internal bool Finish(IEnumerable<Replay> feed) {
        if(!matches.Values.Any(r=>r.bIsLive))return false;
        Dictionary<string,Replay> next=null;
        foreach(var row in feed) {
            Replay old;
            if(row.bIsLive || !matches.TryGetValue(row.sessionName,out old) || !old.bIsLive)continue;
            if(next==null)next=Read();
            if(next.ContainsKey(row.sessionName))next[row.sessionName]=row;
        }
        if(next==null)return false;
        Write(next);
        return true;
    }
}

public sealed partial class Browser {
    const int StarColumn=7;
    readonly RadioButton favoritesButton=new RadioButton();
    readonly Button favoriteAction=new Button {FlatStyle=FlatStyle.Flat,TabStop=true};
    Favorites favorites=new Favorites(Path.Combine(Platform.Data,"favorites.json"));
    bool starClick;
    static readonly Color StarGold=Color.FromArgb(176,106,0);

    void BuildFavorites() {
        try {favorites.Load();UpdateFavoriteButton();}
        catch(Exception ex) {FavoriteError(ex);}
        favoritesButton.Click+=delegate {ToggleFavorites();};
        favoriteAction.Font=new Font(Font.FontFamily,17);
        favoriteAction.FlatAppearance.BorderSize=0;
        favoriteAction.FlatAppearance.MouseOverBackColor=Color.FromArgb(255,244,209);
        favoriteAction.Click+=delegate {ToggleFavorite(CurrentReplay());};
        list.MouseDown+=(s,e)=>{
            var hit=list.HitTest(e.Location);
            starClick=hit.Item!=null && hit.SubItem==hit.Item.SubItems[StarColumn];
        };
        list.MouseClick+=(s,e)=>{
            if(starClick && e.Button==MouseButtons.Left) {
                var hit=list.HitTest(e.Location);
                if(hit.Item!=null && hit.SubItem==hit.Item.SubItems[StarColumn])ToggleFavorite((Replay)hit.Item.Tag);
            }
        };
        list.KeyDown+=(s,e)=>{
            starClick=false;
            if(e.KeyData==(Keys.Control|Keys.D)) {e.SuppressKeyPress=true;ToggleFavorite(CurrentReplay());}
        };
    }
    void FavoriteError(Exception error) {
        UpdateFavoriteButton();
        status.Text="Could not update favorites. "+error.Message;
        tips.SetToolTip(favoritesButton,status.Text);
    }
    void UpdateFavoriteButton() {
        tips.SetToolTip(favoritesButton,showingFavorites?"Click again to return to the previous list.":"Show all favorites ("+favorites.Count+"), including matches outside the recent list.");
    }
    void ShowStar(Replay row) {
        bool starred=row!=null && favorites.Contains(row.sessionName);
        favoriteAction.Enabled=row!=null;
        favoriteAction.Text=starred?"★":"☆";
        favoriteAction.ForeColor=starred?StarGold:Color.FromArgb(65,88,115);
        favoriteAction.AccessibleName=starred?"Remove from favorites":"Add to favorites";
        tips.SetToolTip(favoriteAction,favoriteAction.AccessibleName+" (Ctrl+D in the match list)");
    }
    void PaintStar(ListViewItem item) {
        bool starred=favorites.Contains(item.Name);
        var star=item.SubItems[StarColumn];
        star.Text=starred?"★":"☆";
        star.ForeColor=starred?StarGold:Color.FromArgb(109,127,149);
    }
    void ToggleFavorite(Replay row) {
        if(row==null)return;
        bool add=!favorites.Contains(row.sessionName);
        try {favorites.Set(row,add);}
        catch(Exception ex) {FavoriteError(ex);return;}
        if(showingFavorites) {
            int position=list.SelectedIndices.Count>0?list.SelectedIndices[0]:-1;
            rows.RemoveAll(r=>!favorites.Contains(r.sessionName));
            details.Remove(row.sessionName);
            RenderRows();
            if(position>=0 && list.Items.Count>0 && list.SelectedItems.Count==0) {
                var next=list.Items[Math.Min(position,list.Items.Count-1)];
                next.Selected=next.Focused=true;
                next.EnsureVisible();
            }
        } else if(order==StarColumn)RenderRows();
        else {
            var item=list.Items[row.sessionName];
            if(item!=null)PaintStar(item);
        }
        ShowStar(CurrentReplay());
        UpdateFavoriteButton();
        status.Text=add?(IsSaved(row)?"Added to Favorites. Retention still applies.":
            "Added to Favorites. Back up the match to keep a local copy."):"Removed from Favorites.";
    }
    void FinishFavorites(IEnumerable<Replay> feed) {
        try {
            if(!favorites.Finish(feed) || !showingFavorites)return;
            rows=favorites.Rows();
            DrawMatchRows(hostFilter.Text);
        } catch(Exception ex) {FavoriteError(ex);}
    }
    void ToggleFavorites() {
        if(showingFavorites) {SwitchView(beforeFavorites);return;}
        try {favorites.Load();}catch(Exception ex) {FavoriteError(ex);return;}
        beforeFavorites=currentView;
        SwitchView(ReplayView.Favorites,favorites.Rows());
    }
}
