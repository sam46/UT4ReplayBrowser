using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal static class LauncherTheme {
    internal static readonly Color Background=Color.FromArgb(13,15,21), Card=Color.FromArgb(17,23,34),
        Field=Color.FromArgb(23,29,41), Line=Color.FromArgb(45,53,69), Hover=Color.FromArgb(35,43,57),
        Ink=Color.FromArgb(238,242,249), Muted=Color.FromArgb(164,177,197), Dim=Color.FromArgb(126,140,162),
        Amber=Color.FromArgb(255,164,25), Blue=Color.FromArgb(40,102,223), Link=Color.FromArgb(121,174,255),
        Green=Color.FromArgb(82,212,154), Red=Color.FromArgb(255,133,111);
    internal static readonly Font Strong=new Font("Segoe UI",10,FontStyle.Bold);
    internal static readonly Font Small=new Font("Segoe UI",9,FontStyle.Bold);

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd,int key,ref int value,int length);
    [DllImport("uxtheme.dll",CharSet=CharSet.Unicode)]
    static extern int SetWindowTheme(IntPtr handle,string theme,string id);
    internal static void DarkFrame(Form window) {
        if(!Platform.Windows || SystemInformation.HighContrast)return;
        window.HandleCreated+=delegate {
            try {
                int on=1;
                if(DwmSetWindowAttribute(window.Handle,20,ref on,4)!=0)DwmSetWindowAttribute(window.Handle,19,ref on,4);
            } catch(DllNotFoundException) {}catch(EntryPointNotFoundException){}
        };
    }
    internal static void Scrollbars(Control c) {
        if(Platform.Windows && !SystemInformation.HighContrast)
            c.HandleCreated+=delegate {SetWindowTheme(c.Handle,"DarkMode_Explorer",null);};
    }
    internal static void Apply(Control root) {
        if(root is Form) {root.BackColor=Background;root.ForeColor=Ink;DarkFrame((Form)root);}
        foreach(Control c in root.Controls) {
            if(c is LinkLabel) {
                var link=(LinkLabel)c;
                link.LinkColor=Link;link.ActiveLinkColor=Amber;link.VisitedLinkColor=Link;
                link.LinkBehavior=LinkBehavior.HoverUnderline;
            } else if(c is TextBox) {
                var text=(TextBox)c;
                text.BackColor=Field;text.ForeColor=Ink;
                text.BorderStyle=BorderStyle.FixedSingle;
            } else if(c is ComboBox) {
                var combo=(ComboBox)c;
                combo.FlatStyle=Platform.Windows?FlatStyle.Standard:FlatStyle.Flat;
                combo.BackColor=Field;combo.ForeColor=Ink;
                Scrollbars(combo);
                combo.DrawMode=DrawMode.OwnerDrawFixed;
                combo.ItemHeight=combo.Font.Height+6;
                combo.DrawItem+=(s,e)=>{
                    bool selected=(e.State&DrawItemState.Selected)!=0 && (e.State&DrawItemState.ComboBoxEdit)==0;
                    using(var fill=new SolidBrush(selected?Blue:Field)) e.Graphics.FillRectangle(fill,e.Bounds);
                    if(e.Index<0 || e.Index>=combo.Items.Count)return;
                    var rect=e.Bounds;rect.Inflate(-4,0);
                    TextRenderer.DrawText(e.Graphics,combo.GetItemText(combo.Items[e.Index]),e.Font,rect,combo.Enabled?Ink:Dim,
                        TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine);
                };
            } else if(c is ListBox) {
                var box=(ListBox)c;
                box.BackColor=Card;box.ForeColor=Ink;box.BorderStyle=BorderStyle.None;
                Scrollbars(box);
            }
            if(c.HasChildren) Apply(c);
        }
    }
    internal static void Surface(Graphics g,Rectangle box,Color fill,Color border,int radius) {
        if(box.Width<=radius*2 || box.Height<=radius*2)return;
        var smoothing=g.SmoothingMode;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        int d=radius*2,x=box.X,y=box.Y,r=box.Right-d-1,b=box.Bottom-d-1;
        using(var path=new GraphicsPath())
        using(var brush=new SolidBrush(fill))
        using(var pen=new Pen(border)) {
            path.AddArc(x,y,d,d,180,90);path.AddArc(r,y,d,d,270,90);
            path.AddArc(r,b,d,d,0,90);path.AddArc(x,b,d,d,90,90);
            path.CloseFigure();g.FillPath(brush,path);g.DrawPath(pen,path);
        }
        g.SmoothingMode=smoothing;
    }
}

internal sealed class LauncherCombo : ComboBox {
    internal LauncherCombo() {
        DropDownStyle=ComboBoxStyle.DropDownList;
        if(Platform.Windows)SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
    }
    protected override void OnSelectedIndexChanged(EventArgs e) {base.OnSelectedIndexChanged(e);Invalidate();}
    protected override void OnPaint(PaintEventArgs e) {
        if(!Platform.Windows){base.OnPaint(e);return;}
        var g=e.Graphics;
        g.Clear(Parent.BackColor);
        LauncherTheme.Surface(g,ClientRectangle,LauncherTheme.Field,Focused?LauncherTheme.Link:LauncherTheme.Line,4);
        TextRenderer.DrawText(g,Text,Font,new Rectangle(7,0,Width-32,Height),Enabled?LauncherTheme.Ink:LauncherTheme.Dim,
            TextFormatFlags.Left|TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis);
        int x=Width-15,y=Height/2;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using(var pen=new Pen(LauncherTheme.Muted,1.5f))
            g.DrawLines(pen,new[]{new Point(x-4,y-2),new Point(x,y+2),new Point(x+4,y-2)});
    }
}

internal sealed class FilterCheck : CheckBox {
    internal FilterCheck() {Cursor=Cursors.Hand;FlatStyle=FlatStyle.Flat;DoubleBuffered=true;}
    protected override void OnPaint(PaintEventArgs e) {
        var g=e.Graphics;
        g.Clear(Parent.BackColor);
        int top=(Height-17)/2;
        var color=Checked && Enabled?LauncherTheme.Blue:LauncherTheme.Field;
        var border=Focused && ShowFocusCues?LauncherTheme.Amber:!Enabled?LauncherTheme.Line:Checked?color:LauncherTheme.Dim;
        LauncherTheme.Surface(g,new Rectangle(0,top,17,17),color,border,3);
        if(Checked) {
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var pen=new Pen(Enabled?LauncherTheme.Ink:LauncherTheme.Dim,2f))
                g.DrawLines(pen,new[]{new Point(4,top+8),new Point(7,top+11),new Point(13,top+5)});
        }
        TextRenderer.DrawText(g,Text,Font,new Rectangle(22,0,Width-22,Height),Enabled?LauncherTheme.Ink:LauncherTheme.Dim,
            TextFormatFlags.VerticalCenter|TextFormatFlags.Left|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis);
    }
}

internal sealed class ActionButton : Button {
    internal enum Style { Normal, Primary, Secondary, Icon }
    Style style;
    internal Style Kind {get{return style;}set{style=value;Invalidate();}}
    bool over,pressed;
    internal ActionButton() {
        FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;
        UseVisualStyleBackColor=false;Cursor=Cursors.Hand;
        SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
    }
    protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);over=true;Invalidate();}
    protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);over=false;Invalidate();}
    protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);pressed=true;Invalidate();}
    protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);pressed=false;Invalidate();}
    protected override void OnMouseCaptureChanged(EventArgs e){base.OnMouseCaptureChanged(e);pressed=false;Invalidate();}
    protected override void OnPaint(PaintEventArgs e) {
        bool primary=style==Style.Primary,secondary=style==Style.Secondary,icon=style==Style.Icon;
        Color fill=primary?LauncherTheme.Amber:secondary?LauncherTheme.Blue:icon?Parent.BackColor:LauncherTheme.Field;
        Color ink=primary?LauncherTheme.Background:icon?ForeColor:LauncherTheme.Ink;
        if(!Enabled){fill=LauncherTheme.Card;ink=LauncherTheme.Dim;}
        else if(pressed)fill=ControlPaint.Dark(fill,0.12f);
        else if(over)fill=primary?Color.FromArgb(255,184,64):secondary?Color.FromArgb(60,128,250):LauncherTheme.Hover;
        Color border=(Focused && ShowFocusCues)?LauncherTheme.Link:icon || (Enabled && (primary || secondary))?fill:LauncherTheme.Line;
        e.Graphics.Clear(Parent.BackColor);
        LauncherTheme.Surface(e.Graphics,ClientRectangle,fill,border,5);
        var area=ClientRectangle;
        var flags=TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine;
        if(TextAlign==ContentAlignment.MiddleLeft){area.Inflate(-9,0);flags|=TextFormatFlags.Left;}
        else flags|=TextFormatFlags.HorizontalCenter;
        TextRenderer.DrawText(e.Graphics,Text,primary?LauncherTheme.Strong:Font,area,ink,flags);
    }
}

// Keep native ListView selection, keyboard navigation, column dragging and accessibility.
internal sealed class ReplayTable : ListView {
    readonly ImageList height=new ImageList();
    internal ReplayTable() {
        DoubleBuffered=true;
        BackColor=LauncherTheme.Card;ForeColor=LauncherTheme.Ink;
        BorderStyle=BorderStyle.None;
        height.ImageSize=new Size(1,30);SmallImageList=height;
        OwnerDraw=true;
        LauncherTheme.Scrollbars(this);
    }
    protected override void Dispose(bool disposing) {
        base.Dispose(disposing);
        if(disposing)height.Dispose();
    }
    static void Cell(Graphics g,string text,Font font,Rectangle bounds,Color ink,HorizontalAlignment align) {
        var flags=TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding;
        if(align==HorizontalAlignment.Center)flags|=TextFormatFlags.HorizontalCenter;
        if(align==HorizontalAlignment.Right)flags|=TextFormatFlags.Right;
        bounds.Inflate(align==HorizontalAlignment.Center?-1:-6,0);
        if(bounds.Width>0)TextRenderer.DrawText(g,text,font,bounds,ink,flags);
    }
    protected override void OnDrawColumnHeader(DrawListViewColumnHeaderEventArgs e) {
        using(var brush=new SolidBrush(LauncherTheme.Hover))e.Graphics.FillRectangle(brush,e.Bounds);
        Cell(e.Graphics,e.Header.Text,LauncherTheme.Small,e.Bounds,LauncherTheme.Muted,e.Header.TextAlign);
    }
    protected override void OnDrawItem(DrawListViewItemEventArgs e) {
        if(View!=View.Details)e.DrawDefault=true;
    }
    protected override void OnDrawSubItem(DrawListViewSubItemEventArgs e) {
        var area=e.Bounds;
        // Win32 reports the whole row for the first logical column, even
        // if the star was moved ahead of it in display order.
        if(Platform.Windows && e.ColumnIndex==0 && e.Header.DisplayIndex>0)
            foreach(ColumnHeader column in Columns)if(column.DisplayIndex<e.Header.DisplayIndex)area.X+=column.Width;
        area.Width=e.Header.Width;
        var color=e.Item.Selected?Color.FromArgb(29,55,96):e.ItemIndex%2==0?LauncherTheme.Card:Color.FromArgb(21,28,40);
        using(var brush=new SolidBrush(color))e.Graphics.FillRectangle(brush,area);
        if(e.Item.Selected && e.Header.DisplayIndex==0)
            using(var brush=new SolidBrush(LauncherTheme.Link))e.Graphics.FillRectangle(brush,area.Left,area.Top,3,area.Height);
        var ink=e.Item.UseItemStyleForSubItems?e.Item.ForeColor:e.SubItem.ForeColor;
        if(e.Item.UseItemStyleForSubItems && e.ColumnIndex!=0)ink=LauncherTheme.Ink;
        if(ink.IsEmpty || ink==SystemColors.WindowText)ink=LauncherTheme.Ink;
        string text=e.SubItem.Text;
        if(e.Header.Text=="Start time" && area.Width<118 && text.Length>3)text=text.Substring(0,text.Length-3).Replace("  "," ");
        Cell(e.Graphics,text,e.Header.Text=="★"?LauncherTheme.Strong:Font,area,ink,e.Header.TextAlign);
    }
}

internal sealed class RailButton : Button {
    readonly int index;
    bool over;
    internal bool Active;
    internal RailButton(int page,string caption) {
        index=page;
        Text=caption.ToUpperInvariant();AccessibleName=caption;
        FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;Cursor=Cursors.Hand;
        Font=LauncherTheme.Strong;
        SetStyle(ControlStyles.UserPaint|ControlStyles.ResizeRedraw|ControlStyles.OptimizedDoubleBuffer,true);
    }
    protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);over=true;Invalidate();}
    protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);over=false;Invalidate();}
    protected override void OnPaint(PaintEventArgs e) {
        var g=e.Graphics;
        g.Clear(LauncherTheme.Background);
        var bg=Active?LauncherTheme.Hover:over?LauncherTheme.Field:LauncherTheme.Background;
        var ink=Active || over?LauncherTheme.Ink:LauncherTheme.Muted;
        LauncherTheme.Surface(g,ClientRectangle,bg,Focused && ShowFocusCues?LauncherTheme.Link:bg,6);
        bool compact=Width<100;
        var state=g.Save();
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.TranslateTransform(compact?(Width-20)/2:13,(Height-20)/2);
        using(var pen=new Pen(Active?LauncherTheme.Amber:ink,1.7f)) {
            pen.StartCap=pen.EndCap=LineCap.Round;pen.LineJoin=LineJoin.Round;
            if(index==0) {
                g.DrawEllipse(pen,1,1,18,18);
                g.DrawPolygon(pen,new[]{new Point(8,6),new Point(14,10),new Point(8,14)});
            } else if(index==1) {
                g.DrawLine(pen,10,1,10,12);g.DrawLines(pen,new[]{new Point(5,8),new Point(10,13),new Point(15,8)});
                g.DrawLines(pen,new[]{new Point(2,13),new Point(2,18),new Point(18,18),new Point(18,13)});
            } else if(index==2) {
                g.DrawPolygon(pen,new[]{new Point(1,3),new Point(19,3),new Point(12,11),new Point(12,16),new Point(8,18),new Point(8,11)});
            } else {
                g.DrawArc(pen,2,2,16,16,208,127);g.DrawArc(pen,2,2,16,16,28,127);
                g.DrawLines(pen,new[]{new Point(13,7),new Point(18,7),new Point(18,2)});
                g.DrawLines(pen,new[]{new Point(7,13),new Point(2,13),new Point(2,18)});
            }
        }
        g.Restore(state);
        if(!compact)TextRenderer.DrawText(g,Text,Font,new Rectangle(43,0,Width-45,Height),ink,
            TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine);
    }
}

public sealed partial class Browser {
    const int HeaderHeight=58;
    readonly Panel headerBar=new Panel(),rail=new Panel(),viewport=new Panel();
    readonly Label serviceState=new Label {TextAlign=ContentAlignment.MiddleRight};
    readonly RailButton[] nav=new RailButton[4];
    void SetupShell() {
        LauncherTheme.DarkFrame(this);
        var mark=new Label {Text="UT",AutoSize=false,TextAlign=ContentAlignment.MiddleLeft,Font=new Font("Segoe UI",18,FontStyle.Bold)};
        var title=new Label {Text="REPLAY BROWSER",AutoSize=false,TextAlign=ContentAlignment.MiddleLeft,Font=new Font("Segoe UI",11,FontStyle.Bold)};
        var version=new Label {Text="v"+AppRelease.Current,TextAlign=ContentAlignment.MiddleLeft,ForeColor=LauncherTheme.Muted};
        headerBar.Controls.AddRange(new Control[]{mark,title,version,headerUpdate,serviceState});
        if(Platform.Windows)headerBar.Controls.Add(headerPlugin);
        mark.SetBounds(15,0,47,HeaderHeight-1);
        title.SetBounds(61,0,150,HeaderHeight-1);
        version.SetBounds(211,0,TextRenderer.MeasureText(version.Text,Font).Width+6,HeaderHeight-1);
        headerUpdate.SetBounds(version.Right+12,11,184,36);
        headerBar.Paint+=(s,e)=>{
            using(var pen=new Pen(LauncherTheme.Line)) {
                e.Graphics.DrawLine(pen,0,HeaderHeight-1,headerBar.Width,HeaderHeight-1);
                e.Graphics.DrawLine(pen,headerBar.Width-208,14,headerBar.Width-208,HeaderHeight-14);
            }
        };
        rail.Paint+=(s,e)=>{
            using(var pen=new Pen(LauncherTheme.Line))e.Graphics.DrawLine(pen,rail.Width-1,0,rail.Width-1,rail.Height);
        };
        for(int i=0;i<nav.Length;i++) {
            int page=i;
            var link=nav[i]=new RailButton(i,tabs.TabPages[i].Text);
            link.Click+=delegate {tabs.SelectedIndex=page;};
            tips.SetToolTip(link,tabs.TabPages[i].Text);
            rail.Controls.Add(link);
        }
        tabs.SelectedIndexChanged+=delegate {HighlightPage();};
        HighlightPage();
        Controls.AddRange(new Control[]{headerBar,rail,viewport});
        tabs.Dock=DockStyle.None;
        viewport.Controls.Add(tabs);
        tabs.CreateControl();
        LayoutShell();
        ClientSizeChanged+=delegate {LayoutShell();};
        Shown+=delegate {LayoutShell();};
    }
    void HighlightPage() {
        for(int i=0;i<nav.Length;i++) {
            nav[i].Active=i==tabs.SelectedIndex;
            nav[i].AccessibleDescription=nav[i].Active?"Current page":"Open page";
            nav[i].Invalidate();
        }
    }
    void LayoutHeaderActions() {
        int w=headerBar.Width;
        int left=w-484;
        if(Platform.Windows) {
            // Keep the installer centered except when a release is also offered
            // at the narrowest window sizes. Leave room for the live status.
            bool updating=headerUpdate.Text.Length!=0;
            headerUpdate.Width=w<1130?164:184;
            int width=sourcePlugin?190:212;
            int x=Math.Max((w-width)/2,updating?headerUpdate.Right+12:headerUpdate.Left);
            headerPlugin.SetBounds(x,10,width,38);
            headerPlugin.Kind=sourcePlugin?ActionButton.Style.Normal:
                updating?ActionButton.Style.Secondary:ActionButton.Style.Primary;
            left=Math.Max(left,headerPlugin.Right+12);
        }
        serviceState.SetBounds(left,0,Math.Max(0,w-232-left),HeaderHeight-1);
        ShowBackupStatus();
    }
    void LayoutShell() {
        int w=ClientSize.Width,h=ClientSize.Height;
        if(w<500 || h<380)return;
        bool compact=w<1176;
        int width=compact?56:174,margin=compact?6:11;
        headerBar.SetBounds(0,0,w,HeaderHeight);
        LayoutHeaderActions();
        rail.SetBounds(0,HeaderHeight,width,h-HeaderHeight);
        for(int i=0;i<nav.Length;i++) nav[i].SetBounds(margin,i==3?rail.Height-61:17+i*50,width-2*margin,44);
        viewport.SetBounds(width,HeaderHeight,w-width,h-HeaderHeight);
        // Clip the native tab strip while keeping Ctrl+Tab and page selection intact.
        var page=tabs.DisplayRectangle;
        int extraWidth=tabs.Width-page.Width,extraHeight=tabs.Height-page.Height;
        tabs.SetBounds(-page.X,-page.Y,viewport.Width+extraWidth,viewport.Height+extraHeight);
        rail.Invalidate();headerBar.Invalidate();
    }
}
