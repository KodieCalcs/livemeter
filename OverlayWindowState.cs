using System.Runtime.InteropServices;

namespace LiveMeter;

// Shared placement rules for every module. Full monitor bounds deliberately
// include the taskbar area, so users can place a HUD against any screen edge.
sealed class OverlayWindowState
{
    readonly Form form;
    readonly OverlayPreferences prefs;
    readonly OverlayModule module;
    readonly Rectangle fallback;
    public OverlayOptions Options=>prefs[module];
    public OverlayWindowState(Form form,OverlayPreferences prefs,OverlayModule module,Rectangle area)
    {this.form=form;this.prefs=prefs;this.module=module;fallback=area;InitializePosition();}
    void InitializePosition()
    {
        if(Options.Positioned)return;
        var display=Display;var area=display.WorkingArea;var bounds=display.Bounds;double scale=bounds.Width/2048d;
        if(module is OverlayModule.Actions or OverlayModule.Skills){
            Options.Align="Left";Options.X=(area.Left-bounds.Left+(module==OverlayModule.Actions?48*scale:area.Width-448*scale))/bounds.Width;
            Options.Y=(area.Top-bounds.Top+293*scale)/bounds.Height;
        }else if(module==OverlayModule.Buffs){
            Options.X=(area.Left-bounds.Left+area.Width/2d)/bounds.Width;Options.Y=(area.Bottom-bounds.Top-28*scale)/bounds.Height;
        }
        Options.Normalize();Options.Positioned=true;
    }
    public Screen Display=>Screen.AllScreens.FirstOrDefault(s=>s.DeviceName==Options.Screen)??Screen.FromRectangle(fallback);
    public Rectangle Area=>Display.Bounds;
    public float Scale(int width)=>(float)Math.Min(Display.Bounds.Width/2048d*Options.Scale,Area.Width/(double)width);
    public int HeightAvailable=>OverlayLayout.AvailableHeight(Options,Area);
    public void Apply(Size size)
    {
        InitializePosition();
        form.Bounds=OverlayLayout.Bounds(Options,Area,size);
        // Apply runs every frame; only touch the window style when click-through actually changes.
        if(form.IsHandleCreated){long style=GetWindowLongPtr(form.Handle,-20).ToInt64(),next=Options.ClickThrough?style|0x20:style&~0x20;
            if(next!=style)SetWindowLongPtr(form.Handle,-20,(IntPtr)next);}
    }
    public void Drag(Point location)
    {
        if(Options.Locked||Options.ClickThrough)return;
        var area=Screen.FromPoint(new Point(location.X+form.Width/2,location.Y+form.Height/2)).Bounds;
        int x=Math.Clamp(location.X,area.Left,Math.Max(area.Left,area.Right-form.Width));
        int y=Math.Clamp(location.Y,area.Top,Math.Max(area.Top,area.Bottom-form.Height));
        const int snap=12;
        if(Math.Abs(x-area.Left)<snap)x=area.Left;if(Math.Abs(area.Right-x-form.Width)<snap)x=area.Right-form.Width;
        if(Math.Abs(y-area.Top)<snap)y=area.Top;if(Math.Abs(area.Bottom-y-form.Height)<snap)y=area.Bottom-form.Height;
        form.Location=new(x,y);
        Options.Screen=Screen.FromRectangle(new Rectangle(form.Location,form.Size)).DeviceName;
        OverlayLayout.Remember(Options,area,form.Bounds);
    }
    public void Save()=>prefs.Save();
    // Gives every module that has never been placed its legacy default position, without a window.
    public static void PlaceUnpositioned(OverlayPreferences prefs,Rectangle area)
    {foreach(var module in Enum.GetValues<OverlayModule>())if(!prefs[module].Positioned)_=new OverlayWindowState(null,prefs,module,area);}
    [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")]static extern IntPtr GetWindowLongPtr(IntPtr h,int n);
    [DllImport("user32.dll",EntryPoint="SetWindowLongPtrW")]static extern IntPtr SetWindowLongPtr(IntPtr h,int n,IntPtr v);
}
