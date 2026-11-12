using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace LiveMeter;

/// <summary>Bottom-center damage and disc-buff HUD sharing V2's rendering and capture behavior.</summary>
sealed class Overlay : Form
{
    readonly Func<Engine> source;
    readonly System.Windows.Forms.Timer timer=new(){Interval=100};
    readonly Rectangle initialArea;
    List<Engine.SetPart> sets=new();
    double teamDps,teamDamage;
    bool dragging,moved,hover;
    Point dragFrom;
    int scroll;
    string lastFrameKey;
    const int BaseWidth=600,RowHeight=44;
    Screen Display=>moved?Screen.FromControl(this):Screen.FromRectangle(initialArea);
    float HudScale=>Display.Bounds.Width/2048f;
    Rectangle Area=>Display.WorkingArea;
    int VisibleBuffRows=>Math.Max(1,Math.Min((sets.Count+1)/2,(int)(Area.Height/HudScale*.65-60)/RowHeight));
    internal static Point BottomCenter(Rectangle area,Size size,int margin)=>new(area.Left+(area.Width-size.Width)/2,Math.Max(area.Top,area.Bottom-size.Height-margin));
    public event Action Closed2;
    public Overlay(Func<Engine> source,Rectangle? area=null)
    {
        this.source=source;initialArea=area??Screen.PrimaryScreen.WorkingArea;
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
    void Tick(bool present=true)
    {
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
        sets=engine.SetUptimes();teamDps=team?.Dps??0;teamDamage=team?.Damage??0;
        int height=60+Math.Max(1,VisibleBuffRows)*RowHeight;
        Size=new((int)(BaseWidth*HudScale),(int)(height*HudScale));
        if(!moved)Location=BottomCenter(Area,Size,(int)(28*HudScale));
        else Location=new(Math.Clamp(Left,Area.Left,Math.Max(Area.Left,Area.Right-Width)),Math.Clamp(Top,Area.Top,Math.Max(Area.Top,Area.Bottom-Height)));
        scroll=Math.Clamp(scroll,0,Math.Max(0,(sets.Count+1)/2-VisibleBuffRows));
        string key=$"{Size}|{hover}|{scroll}|{N(teamDps)}|{N(teamDamage)}|"+string.Join(';',sets.Select(b=>$"{b.Agent}:{b.Set}:{b.Part}:{b.Active}:{b.Stacks}:{b.Peak}:{b.Remaining?.ToString("F1",System.Globalization.CultureInfo.InvariantCulture)}"));
        if(present&&!IsDisposed&&key!=lastFrameKey){using var frame=RenderFrame(sets,teamDps,teamDamage,HudScale,Size,hover,scroll,VisibleBuffRows);if(OverlayV2.PresentFrame(this,frame))lastFrameKey=key;else timer.Stop();}
    }
    internal static Bitmap RenderFrame(IReadOnlyList<Engine.SetPart> sets,double dps,double damage,float scale,Size size,bool controls,int scroll=0,int visibleRows=99)
    {
        var bitmap=new Bitmap(size.Width,size.Height,PixelFormat.Format32bppPArgb);
        using var g=Graphics.FromImage(bitmap);g.SmoothingMode=SmoothingMode.AntiAlias;g.ScaleTransform(scale,scale);
        var cyan=Color.FromArgb(108,202,255);var dim=Color.FromArgb(160,166,180);
        void Label(string text,float pt,Color color,RectangleF box,bool right=false,bool display=true)=>OverlayV2.DrawHudLabel(g,text,pt,color,box,right,display);
        void Card(RectangleF box){using var path=Theme.Round(box,10);using var bg=new LinearGradientBrush(box,Color.FromArgb(165,20,19,21),Color.FromArgb(145,20,19,21),LinearGradientMode.Horizontal);g.FillPath(bg,path);}
        if(controls){Card(new(0,0,BaseWidth,23));Label("BUFFS · drag · wheel to scroll",8,Color.Silver,new(12,0,420,23),display:false);Label("×",14,Color.White,new(BaseWidth-30,0,24,23),display:false);}
        const float headerWidth=360,headerX=(BaseWidth-headerWidth)/2f;
        Card(new(headerX,24,headerWidth,28));Label("TEAM DPS",9,dim,new(headerX+10,24,65,28));Label(N(dps),16,cyan,new(headerX+78,24,95,28));Label("TOTAL",9,dim,new(headerX+190,24,45,28));Label(N(damage),16,cyan,new(headerX+240,24,110,28),true);
        if(sets.Count==0){Card(new(0,60,BaseWidth,40));Label("Waiting for disc set buffs",11,dim,new(12,60,BaseWidth-24,40));}
        for(int i=scroll*2;i<Math.Min(sets.Count,(scroll+visibleRows)*2);i++){
            var buff=sets[i];float x=(i%2)*304,y=60+(i/2-scroll)*RowHeight;Card(new(x,y,296,40));
            Portrait(g,buff.Agent,new(x+6,y+6,28,28));
            Label(buff.Agent+" � "+buff.Set,8,dim,new(x+42,y+1,192,16),display:false);
            // Timers get their own stable position instead of lengthening the effect description.
            Label(BuffEffect(buff.Part),10,buff.Active?cyan:dim,new(x+42,y+16,buff.Peak>1?196:246,23));
            if(buff.Active && buff.Remaining is double remaining)
                Label(remaining.ToString("0.0",System.Globalization.CultureInfo.InvariantCulture)+"s",10,cyan,new(x+239,y,49,21),true);
            else {using var dot=new SolidBrush(buff.Active?Color.FromArgb(103,232,190):Color.FromArgb(100,105,115));g.FillEllipse(dot,x+279,y+6,5,5);}
            if(buff.Peak>1)Label($"�{buff.Stacks}/{buff.Peak}",12,buff.Active?cyan:dim,new(x+242,y+17,46,21),true);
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
    protected override void OnMouseDown(MouseEventArgs e){if(e.Button==MouseButtons.Right||(e.Button==MouseButtons.Left&&e.Y<23*HudScale&&e.X>(BaseWidth-32)*HudScale)){Close();return;}if(e.Button==MouseButtons.Left){dragging=true;dragFrom=e.Location;Capture=true;}}
    protected override void OnMouseMove(MouseEventArgs e){if(dragging&&e.Location!=dragFrom){moved=true;Location=new(Left+e.X-dragFrom.X,Top+e.Y-dragFrom.Y);}base.OnMouseMove(e);}
    protected override void OnMouseUp(MouseEventArgs e){dragging=false;Capture=false;base.OnMouseUp(e);}
    protected override void OnMouseCaptureChanged(EventArgs e){if(!Capture)dragging=false;base.OnMouseCaptureChanged(e);}
    protected override void OnMouseWheel(MouseEventArgs e){scroll=Math.Clamp(scroll-Math.Sign(e.Delta),0,Math.Max(0,(sets.Count+1)/2-VisibleBuffRows));Tick();base.OnMouseWheel(e);}
    protected override void Dispose(bool disposing){if(disposing)timer.Dispose();base.Dispose(disposing);}
    [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")]static extern IntPtr GetWindowLongPtr(IntPtr hwnd,int index);
    [DllImport("user32.dll",EntryPoint="SetWindowLongPtrW")]static extern IntPtr SetWindowLongPtr(IntPtr hwnd,int index,IntPtr value);
}
