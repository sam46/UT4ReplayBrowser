using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

// Display names are literal. Keep checked names even when the visible suggestions change.
sealed class NamePicker : Panel {
    readonly CheckedListBox values=new CheckedListBox {CheckOnClick=true,IntegralHeight=false,HorizontalScrollbar=true};
    readonly TextBox query=new TextBox {MaxLength=128};
    readonly Label heading=new Label {TextAlign=ContentAlignment.MiddleLeft,Font=new Font("Segoe UI",11,FontStyle.Bold)};
    readonly HashSet<string> selected=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    string[] names=new string[0];
    bool drawing;
    readonly string title;
    public Action Changed=delegate {};
    public string[] Names {get{return selected.OrderBy(s=>s,StringComparer.OrdinalIgnoreCase).ToArray();}}
    public NamePicker(string label) {
        title=label;Size=new Size(440,196);
        var add=new Button {Text="Add exact"};
        var clear=new Button {Text="Clear"};
        heading.SetBounds(0,0,300,30);
        clear.SetBounds(360,0,80,29);clear.Anchor=AnchorStyles.Top|AnchorStyles.Right;
        query.SetBounds(0,36,324,27);query.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
        add.SetBounds(332,32,108,32);add.Anchor=AnchorStyles.Top|AnchorStyles.Right;
        values.SetBounds(0,70,440,125);values.Anchor=AnchorStyles.Top|AnchorStyles.Bottom|AnchorStyles.Left|AnchorStyles.Right;
        Controls.AddRange(new Control[]{heading,clear,query,add,values});
        query.TextChanged+=delegate {RefreshNames();};
        query.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;add.PerformClick();}};
        clear.Click+=delegate {Reset(new string[0]);Changed();};
        add.Click+=delegate {
            string text=query.Text.Trim();
            if(text.Length>0) {selected.Add(text);query.Clear();RefreshNames();Changed();}
        };
        values.ItemCheck+=(s,e)=>{
            if(drawing)return;
            var text=(string)values.Items[e.Index];
            if(e.NewValue==CheckState.Checked) selected.Add(text);else selected.Remove(text);
            Caption();Changed();
        };
        Caption();
    }
    void Caption() {heading.Text=title+"   ·   "+selected.Count+" selected";}
    public void Reset(IEnumerable<string> items) {
        selected.Clear();selected.UnionWith(items);query.Clear();RefreshNames();
    }
    public void Suggest(IEnumerable<string> items) {
        var next=items.Where(s=>!String.IsNullOrWhiteSpace(s)).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(s=>s,StringComparer.OrdinalIgnoreCase).ToArray();
        if(!next.SequenceEqual(names)) {names=next;RefreshNames();}
    }
    void RefreshNames() {
        drawing=true;values.BeginUpdate();
        try {
            values.Items.Clear();
            foreach(var item in Names) values.Items.Add(item,true);
            foreach(var item in names) if(!selected.Contains(item) && item.IndexOf(query.Text.Trim(),StringComparison.OrdinalIgnoreCase)>=0)
                values.Items.Add(item,false);
            Caption();
        } finally {values.EndUpdate();drawing=false;}
    }
}

public sealed partial class Browser {
    readonly TabPage retentionPage=new TabPage("Retention");
    readonly NamePicker serverNames=new NamePicker("Servers"),playerNames=new NamePicker("Players");
    readonly ComboBox logic=new ComboBox {DropDownStyle=ComboBoxStyle.DropDownList};
    readonly ComboBox grace=new ComboBox {DropDownStyle=ComboBoxStyle.DropDownList};
    readonly Button ruleButton=new Button {Text="Player / server rules…"};
    readonly Button applyRule=new Button {Text="Enable retention"};
    readonly Button disableRule=new Button {Text="Disable retention"};
    readonly Label ruleState=new Label {AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft};
    readonly Label previewCounts=new Label {TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};
    readonly ListView preview=new ListView {View=View.Details,FullRowSelect=true,ShowItemToolTips=true,HideSelection=false};
    readonly Dictionary<string,string> retentionNotes=new Dictionary<string,string>();
    MatchRule searchRule;
    Retention policy;
    void BuildRetention() {
        const AnchorStyles L=AnchorStyles.Left|AnchorStyles.Top,R=AnchorStyles.Top|AnchorStyles.Right,W=L|R,
            B=AnchorStyles.Bottom|AnchorStyles.Right;
        int w=retentionPage.ClientSize.Width,h=retentionPage.ClientSize.Height;
        Action<Control,int,int,int,int,AnchorStyles> put=(c,x,y,width,height,anchors)=>{
            c.SetBounds(x,y,width,height);c.Anchor=anchors;retentionPage.Controls.Add(c);
        };
        put(new Label {Text="Search and retention",Font=new Font("Segoe UI",18,FontStyle.Bold)},20,12,400,40,L);
        put(ruleState,22,53,w-44,26,W);
        put(new Label {Text="Check names or type to find them. Add exact includes a name you haven’t seen yet. Any checked name within a list can match."},22,85,w-44,28,W);
        put(serverNames,22,112,400,190,L);
        put(playerNames,448,112,500,190,L);
        Action resize=delegate {
            int width=retentionPage.ClientSize.Width;
            serverNames.Width=(width-64)*2/5;
            playerNames.Left=serverNames.Right+20;playerNames.Width=width-22-playerNames.Left;
            preview.Columns[4].Width=Math.Max(100,preview.ClientSize.Width-770);
        };
        logic.Items.AddRange(new object[]{"Match server OR player","Match server AND player"});logic.SelectedIndex=0;
        grace.Items.AddRange(new object[]{"After 24 hours","After 7 days","Immediately"});grace.SelectedIndex=0;
        put(logic,22,315,239,30,L);
        var use=new Button {Text="Search saved"};
        var current=new Button {Text="Search current list"};
        put(use,274,311,147,35,L);
        put(current,431,311,168,35,L);
        put(new Label {Text="Delete other matches",TextAlign=ContentAlignment.MiddleRight},w-387,311,179,34,R);
        put(grace,w-198,315,176,30,R);
        put(previewCounts,22,352,w-44,30,W);
        put(preview,22,386,w-44,h-464,W|AnchorStyles.Bottom);
        preview.Columns.Add("Preview",100);preview.Columns.Add("Local start",133);preview.Columns.Add("Map",202);
        preview.Columns.Add("Server",155);preview.Columns.Add("Players",180);preview.Columns.Add("Active policy",155);
        resize();
        retentionPage.SizeChanged+=delegate {resize();};
        put(new Label {Text="Unknown details stay safe. Search never changes what you keep.",TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true},22,h-66,w-461,48,AnchorStyles.Left|AnchorStyles.Bottom|AnchorStyles.Right);
        put(disableRule,w-426,h-62,182,40,B);
        put(applyRule,w-232,h-62,210,40,B);
        applyRule.FlatStyle=FlatStyle.Flat;
        applyRule.EnabledChanged+=delegate {
            applyRule.BackColor=applyRule.Enabled?Color.FromArgb(24,77,153):Color.FromArgb(222,229,238);
            applyRule.ForeColor=applyRule.Enabled?Color.White:ForeColor;
        };
        applyRule.Enabled=false;
        serverNames.Changed=playerNames.Changed=DrawPreview;
        logic.SelectedIndexChanged+=delegate {DrawPreview();};
        use.Click+=delegate {SearchWithRule(true);};current.Click+=delegate {SearchWithRule(false);};
        applyRule.Click+=delegate {SavePolicy(true);};disableRule.Click+=delegate {SavePolicy(false);};
        tabs.SelectedIndexChanged+=delegate {if(tabs.SelectedTab==retentionPage) RefreshPreview();};
        tips.SetToolTip(logic,"If only one list has selections, that list decides.");
        tips.SetToolTip(ruleButton,"Choose several players or servers. Search works with retention disabled.");
    }
    MatchRule Draft() {
        return new MatchRule {Players=playerNames.Names,Servers=serverNames.Names,RequireBoth=logic.SelectedIndex==1,
            GraceHours=grace.SelectedIndex==0?24:grace.SelectedIndex==1?168:0};
    }
    void LoadRetention() {
        policy=new Retention(archive);
        retentionNotes.Clear();
        var rule=policy.Active??new MatchRule();
        serverNames.Reset(rule.Servers);playerNames.Reset(rule.Players);
        logic.SelectedIndex=rule.RequireBoth?1:0;grace.SelectedIndex=rule.GraceHours==24?0:rule.GraceHours==168?1:2;
        PolicyLabel();
    }
    void PolicyLabel() {
        var active=policy.Active;
        ruleState.Text=active==null?(policy.LoadError?"Could not read policy. Retention is off.":"Retention is off. All saved matches are kept.") :
            "Keeping "+active.Summary()+"   ·   Remove others "+(active.GraceHours==0?"immediately":"after "+active.GraceHours+" hours");
        tips.SetToolTip(ruleState,ruleState.Text+"   ·   "+archive);
        ruleState.ForeColor=active==null?ForeColor:Color.FromArgb(149,63,12);
        applyRule.Text=active==null?"Enable retention…":"Update retention…";disableRule.Enabled=active!=null;
    }
    void RefreshPreview() {
        var all=localDetails.Values.Concat(details.Values).ToArray();
        serverNames.Suggest(all.Select(d=>d.Host));
        playerNames.Suggest(all.SelectMany(d=>d.Players));
        DrawPreview();
    }
    void DrawPreview() {
        var draft=Draft();
        int keep=0,remove=0,unknown=0;
        applyRule.Enabled=!draft.Empty && libraryLoaded && !libraryUnavailable;
        preview.BeginUpdate();
        try {
            preview.Items.Clear();
            foreach(var row in localRows) {
                MatchDetails d;localDetails.TryGetValue(row.sessionName,out d);
                var verdict=draft.Evaluate(d);
                if(verdict==Verdict.Keep)keep++;else if(verdict==Verdict.Exclude)remove++;else unknown++;
                string note;retentionNotes.TryGetValue(row.sessionName,out note);
                var item=new ListViewItem(new[]{verdict==Verdict.Keep?"Keep":verdict==Verdict.Exclude?"Remove":"Unknown",
                    row.LocalTime.ToString("MMM d  HH:mm"),row.friendlyName,d==null?"":d.Host,
                    d==null?"":String.Join(", ",d.Players),note??""});
                item.ToolTipText=item.SubItems[4].Text+"  "+row.sessionName;
                if(verdict==Verdict.Exclude)item.ForeColor=Color.FromArgb(163,54,13);
                preview.Items.Add(item);
            }
            previewCounts.Text=String.Format("Saved preview    ·    {0} keep    ·    {1} remove    ·    {2} unknown (kept)       {3}",keep,remove,unknown,LibraryStatus());
        } finally {preview.EndUpdate();}
    }
    void SetSearchRule(MatchRule rule) {
        searchRule=rule==null || rule.Empty?null:rule;
        ruleButton.Text=searchRule==null?"Player / server rules…":"Clear active rule  ×";
        tips.SetToolTip(ruleButton,searchRule==null?"Choose players and servers.":searchRule.Summary());
    }
    void SearchWithRule(bool savedOnly) {
        if(savedOnly && !showingSaved)ReadArchive();
        SetSearchRule(Draft());
        drawing=true;
        try {search.Clear();hostFilter.SelectedIndex=0;if(playerFilter.Items.Count>0)playerFilter.SelectedIndex=0;}
        finally {drawing=false;}
        tabs.SelectedTab=browsePage;
        RenderRows();
    }
    void SavePolicy(bool enabled) {
        var rule=enabled?Draft():null;
        if(enabled) {
            if(rule.Empty || !libraryLoaded || libraryUnavailable) return;
            int n=localRows.Count(r=>localDetails.ContainsKey(r.sessionName) && rule.Evaluate(localDetails[r.sessionName])==Verdict.Exclude);
            string prompt="Keep matches matching "+rule.Summary()+"\r\n\r\n"+n+" saved matches currently fall outside the rule. "+
                "This also applies to future and newly indexed matches in "+archive+".\r\n\r\n"+
                "Other recordings will be permanently deleted "+grace.Text.ToLowerInvariant()+". Unknown details are kept. "+
                "Player detection can miss names. Changing the policy resets the waiting period.\r\n\r\nApply this retention policy?";
            if(MessageBox.Show(this,prompt,"Confirm automatic deletion",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        }
        try {
            policy.Set(rule);retentionNotes.Clear();PolicyLabel();DrawPreview();library.Refresh();
        } catch(Exception ex) {MessageBox.Show(this,ex.Message,"Could not save policy");}
    }
}
