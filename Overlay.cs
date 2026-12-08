using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace LiveMeter;

sealed class BuffOverlay : IDisposable
{
    readonly OverlayPreferences prefs;
    readonly Overlay buffs,summary;
    bool closed,shown;
    public Overlay Preview=>buffs;
    public event Action Closed2;
    public BuffOverlay(Func<Engine> source,Rectangle area,OverlayPreferences prefs)
    {
        this.prefs=prefs;buffs=new(source,area,prefs,OverlayModule.Buffs);summary=new(source,area,prefs,OverlayModule.Summary);
        buffs.FormClosed+=(_,_)=>Close();summary.FormClosed+=(_,_)=>Close();prefs.Changed+=Refresh;
    }
    void Refresh(){if(!shown||closed)return;foreach(var p in new[]{buffs,summary}){p.RefreshSettings();if(p.EnabledModule&&(p!=summary||prefs.SplitBuffs||!prefs[OverlayModule.Buffs].Enabled))p.Show();else p.Hide();}}
    public void Show(){shown=true;Refresh();}
    public void Close()=>Dispose();
    public void Dispose(){if(closed)return;closed=true;prefs.Changed-=Refresh;foreach(var p in new[]{buffs,summary}){p.Close();p.Dispose();}Closed2?.Invoke();}
}

/// <summary>Bottom-center damage and disc-buff HUD sharing V2's rendering and capture behavior.</summary>
sealed class Overlay : Form
{
    readonly Func<Engine> source;
    readonly System.Windows.Forms.Timer timer=new(){Interval=100};
    readonly Rectangle initialArea;
    readonly OverlayWindowState placement;
    readonly OverlayPreferences preferences;
    readonly OverlayModule module;
    OverlayOptions Options=>placement?.Options??new OverlayOptions();
    public bool EnabledModule=>Options.Enabled;
    bool Modular=>placement!=null;
    bool SummaryOnly=>Modular&&module==OverlayModule.Summary;
    int Columns=>Modular?Options.Columns:2;
    bool IncludeSummary=>!Modular||SummaryOnly||(!preferences.SplitBuffs&&preferences[OverlayModule.Summary].Enabled);
    int LogicalWidth=>SummaryOnly?360:Columns==1?(IncludeSummary?360:296):600;
    List<Engine.SetPart> sets=new();
    double teamDps,teamDamage;
    bool dragging,moved,hover;
    Point dragFrom;
    int scroll;
    string lastFrameKey;
    const int BaseWidth=600,RowHeight=44;
    Screen Display=>moved?Screen.FromControl(this):Screen.FromRectangle(initialArea);
    float HudScale=>placement?.Scale(LogicalWidth)??Display.Bounds.Width/2048f;
    Rectangle Area=>placement?.Area??Display.WorkingArea;
    int VisibleBuffRows=>Modular?Math.Min(Options.MaxRows==0?Math.Max(1,(int)(Area.Height/HudScale*.65-60)/RowHeight):Options.MaxRows,Math.Max(0,(int)((placement.HeightAvailable/HudScale-(IncludeSummary?60:24))/RowHeight))):Math.Max(1,Math.Min((sets.Count+1)/2,(int)(Area.Height/HudScale*.65-60)/RowHeight));
    internal static Point BottomCenter(Rectangle area,Size size,int margin)=>new(area.Left+(area.Width-size.Width)/2,Math.Max(area.Top,area.Bottom-size.Height-margin));
    public event Action Closed2;
    public Overlay(Func<Engine> source,Rectangle? area=null,OverlayPreferences prefs=null,OverlayModule module=OverlayModule.Buffs)
    {
        this.source=source;initialArea=area??Screen.PrimaryScreen.WorkingArea;this.module=module;preferences=prefs;
        // Content starts under the 24 px hover bar; buff rows leave 4 px under the last card.
        if(prefs!=null)placement=new(this,prefs,module,initialArea,()=>{float k=HudScale;return new Padding(0,(int)(24*k),0,(int)((SummaryOnly?0:4)*k));});
        FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;StartPosition=FormStartPosition.Manual;AutoScaleMode=AutoScaleMode.None;
        Text="LiveMeter — damage and buff overlay";
        timer.Tick+=(_,_)=>Tick();
        FormClosed+=(_,_)=>{timer.Stop();Closed2?.Invoke();};
        Tick(false);
    }
    protected override bool ShowWithoutActivation=>true;
    protected override CreateParams CreateParams {get{var p=base.CreateParams;p.ExStyle|=0x80000|0x08000000;p.ExStyle&=~0x80;return p;}}
    protected override void OnShown(EventArgs e)
    {
        SetWindowLongPtr(Handle,-20,(IntPtr)(GetWindowLongPtr(Handle,-20).ToInt64()&~0x08000000L));
        base.OnShown(e);Tick();timer.Start();
    }
    protected override void WndProc(ref Message m){if(m.Msg==0x21){m.Result=(IntPtr)3;return;}base.WndProc(ref m);}
    public void RefreshSettings(){Text=SummaryOnly?"LiveMeter — team summary":IncludeSummary?"LiveMeter — damage and buff overlay":"LiveMeter — buff overlay";lastFrameKey=null;Tick();}
    void Tick(bool present=true)
    {
        if(!EnabledModule)return;
        var engine=source();
        if (!engine.LiveBuffsActive)
        {
            // Clear the layered surface, while keeping the timer/window ready for the next fight.
            if (present && !IsDisposed && lastFrameKey != "inactive")
            {
                using var blank=new Bitmap(Math.Max(1,Width),Math.Max(1,Height),PixelFormat.Format32bppPArgb);
                if(OverlayV2.PresentFrame(this,blank))lastFrameKey="inactive";else timer.Stop();
            }
            return;
        }
        var (_,_,all)=engine.Damage(recordedClockOnly:true);var team=all.FirstOrDefault(r=>r.Name=="Team");
        sets=engine.SetUptimes().Where(b=>(!Options.ActiveOnly||b.Active)&&!Options.Hidden.Contains("agent:"+b.Agent)&&!Options.Hidden.Contains(b.Agent+":"+b.Set+":"+b.Part)).ToList();teamDps=team?.Dps??0;teamDamage=team?.Damage??0;
        int shownRows=Math.Min(VisibleBuffRows,Math.Max(1,(sets.Count+Columns-1)/Columns));
        int height=Modular?(SummaryOnly?52:(IncludeSummary?60:24)+(Options.FixedHeight?VisibleBuffRows:shownRows)*RowHeight):60+Math.Max(1,VisibleBuffRows)*RowHeight;
        Size=new(Math.Max(1,(int)(LogicalWidth*HudScale)),Math.Max(1,(int)(height*HudScale)));
        if(Modular)placement.Apply(Size);
        if(!Modular&&!moved)Location=BottomCenter(Area,Size,(int)(28*HudScale));
        else if(!Modular)Location=new(Math.Clamp(Left,Area.Left,Math.Max(Area.Left,Area.Right-Width)),Math.Clamp(Top,Area.Top,Math.Max(Area.Top,Area.Bottom-Height)));
        scroll=Math.Clamp(scroll,0,Math.Max(0,(sets.Count+Columns-1)/Columns-VisibleBuffRows));
        string key=$"{Size}|{hover}|{scroll}|{N(teamDps)}|{N(teamDamage)}|"+string.Join(';',sets.Select(b=>$"{b.Agent}:{b.Set}:{b.Part}:{b.Active}:{b.Stacks}:{b.Peak}:{b.Remaining?.ToString("F1",System.Globalization.CultureInfo.InvariantCulture)}"));
        if(present&&!IsDisposed&&key!=lastFrameKey){using var frame=RenderFrame(sets,teamDps,teamDamage,HudScale,Size,hover&&!Options.Locked&&!Options.ClickThrough,scroll,VisibleBuffRows,IncludeSummary,!SummaryOnly,Columns,Options.ShowPortraits,Options.ShowCounts);if(OverlayV2.PresentFrame(this,frame,Options.Opacity))lastFrameKey=key;else timer.Stop();}
    }
    internal static Bitmap RenderFrame(IReadOnlyList<Engine.SetPart> sets,double dps,double damage,float scale,Size size,bool controls,int scroll=0,int visibleRows=99,bool summary=true,bool buffs=true,int columns=2,bool portraits=true,bool stacks=true)
    {
        var bitmap=new Bitmap(size.Width,size.Height,PixelFormat.Format32bppPArgb);
        using var g=Graphics.FromImage(bitmap);g.SmoothingMode=SmoothingMode.AntiAlias;g.ScaleTransform(scale,scale);
        var cyan=Color.FromArgb(108,202,255);var dim=Color.FromArgb(160,166,180);
        void Label(string text,float pt,Color color,RectangleF box,bool right=false,bool display=true)=>OverlayV2.DrawHudLabel(g,text,pt,color,box,right,display);
        void Card(RectangleF box){using var path=Theme.Round(box,10);using var bg=new LinearGradientBrush(box,Color.FromArgb(165,20,19,21),Color.FromArgb(145,20,19,21),LinearGradientMode.Horizontal);g.FillPath(bg,path);}
        if(controls){Card(new(0,0,size.Width/scale,23));Label("BUFFS · drag · wheel to scroll",8,Color.Silver,new(12,0,420,23),display:false);Label("×",14,Color.White,new(size.Width/scale-30,0,24,23),display:false);}
        float logicalWidth=size.Width/scale;
        const float headerWidth=360;float headerX=(logicalWidth-headerWidth)/2f;
        if(summary){
        Card(new(headerX,24,headerWidth,28));Label("TEAM DPS",9,dim,new(headerX+10,24,65,28));Label(N(dps),16,cyan,new(headerX+78,24,95,28));Label("TOTAL",9,dim,new(headerX+190,24,45,28));Label(N(damage),16,cyan,new(headerX+240,24,110,28),true);
        }
        float rowTop=summary?60:24;
        if(buffs&&sets.Count==0){Card(new(0,rowTop,logicalWidth,40));Label("Waiting for disc set buffs",11,dim,new(12,rowTop,logicalWidth-24,40));}
        for(int i=scroll*columns;buffs&&i<Math.Min(sets.Count,(scroll+visibleRows)*columns);i++){
            var buff=sets[i];float x=(i%columns)*304,y=rowTop+(i/columns-scroll)*RowHeight;Card(new(x,y,296,40));
            if(portraits)Portrait(g,buff.Agent,new(x+6,y+6,28,28));
            Label(buff.Agent+" · "+buff.Set,8,dim,new(x+42,y+1,192,16),display:false);
            // Timers get their own stable position instead of lengthening the effect description.
            Label(BuffEffect(buff.Part),10,buff.Active?cyan:dim,new(x+42,y+16,buff.Peak>1?196:246,23));
            if(buff.Active && buff.Remaining is double remaining)
                Label(remaining.ToString("0.0",System.Globalization.CultureInfo.InvariantCulture)+"s",10,cyan,new(x+239,y,49,21),true);
            else {using var dot=new SolidBrush(buff.Active?Color.FromArgb(103,232,190):Color.FromArgb(100,105,115));g.FillEllipse(dot,x+279,y+6,5,5);}
            if(stacks&&buff.Peak>1)Label($"×{buff.Stacks}/{buff.Peak}",12,buff.Active?cyan:dim,new(x+242,y+17,46,21),true);
        }
        return bitmap;
    }
    internal static string BuffEffect(string description)
    {
        var label=System.Text.RegularExpressions.Regex.Replace(description,@"(?:, )?\b\d+(?:\.\d+)? s(?=\))","");
        return System.Text.RegularExpressions.Regex.Replace(label,@"\s*\(\s*\)","");
    }
    static void Portrait(Graphics g,string agent,RectangleF box)
    {
        using var shape=new GraphicsPath();shape.AddEllipse(box);var state=g.Save();g.SetClip(shape);
        var image=Portraits.For(agent);if(image!=null)g.DrawImage(image,box);else{using var fill=new SolidBrush(Color.FromArgb(55,51,60));g.FillEllipse(fill,box);}
        g.Restore(state);using var rim=new Pen(Color.FromArgb(75,68,80),2);g.DrawEllipse(rim,box);
    }
    static string N(double value)=>value>=1e6?(value/1e6).ToString("0.00")+"M":value>=1e4?(value/1e3).ToString("0.0")+"K":value.ToString("N0");
    protected override void OnMouseEnter(EventArgs e){hover=true;Tick();base.OnMouseEnter(e);}
    protected override void OnMouseLeave(EventArgs e){if(!dragging)hover=false;Tick();base.OnMouseLeave(e);}
    protected override void OnMouseDown(MouseEventArgs e){if(Options.Locked||Options.ClickThrough)return;if(e.Button==MouseButtons.Right||(e.Button==MouseButtons.Left&&e.Y<23*HudScale&&e.X>(LogicalWidth-32)*HudScale)){Close();return;}if(e.Button==MouseButtons.Left){dragging=true;dragFrom=e.Location;Capture=true;}}
    protected override void OnMouseMove(MouseEventArgs e){if(dragging&&e.Location!=dragFrom){moved=true;var point=new Point(Left+e.X-dragFrom.X,Top+e.Y-dragFrom.Y);if(Modular)placement.Drag(point);else Location=point;}base.OnMouseMove(e);}
    protected override void OnMouseUp(MouseEventArgs e){bool save=dragging;dragging=false;Capture=false;if(save)placement?.Save();base.OnMouseUp(e);}
    protected override void OnMouseCaptureChanged(EventArgs e){if(!Capture&&dragging){dragging=false;placement?.Save();}base.OnMouseCaptureChanged(e);}
    protected override void OnMouseWheel(MouseEventArgs e){scroll=Math.Clamp(scroll-Math.Sign(e.Delta),0,Math.Max(0,(sets.Count+Columns-1)/Columns-VisibleBuffRows));Tick();base.OnMouseWheel(e);}
    protected override void Dispose(bool disposing){if(disposing)timer.Dispose();base.Dispose(disposing);}
    [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")]static extern IntPtr GetWindowLongPtr(IntPtr hwnd,int index);
    [DllImport("user32.dll",EntryPoint="SetWindowLongPtrW")]static extern IntPtr SetWindowLongPtr(IntPtr hwnd,int index,IntPtr value);
}
