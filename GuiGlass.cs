using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace LiveMeter;

/// <summary>
/// Liquid glass for the GUI. Two layers:
///  1. An ambient mesh fixed to the window: soft off-screen glows (violet, pink, cyan) over a near-black base.
///     Every GUI surface starts from its own slice of this mesh, so glass always has something to show through it.
///  2. Glass panels: a colorless tint (the hue arrives from the mesh behind it) and a polished rim that is bright
///     where the light hits (top left) and faint elsewhere.
/// The tint is uniform on purpose. A control sitting inside a card repaints its background as mesh + the same
/// tint, so it lines up with the card around it pixel for pixel and never paints a surface of its own.
/// </summary>
static class GuiGlass
{
    // Base of the mesh and the glows. Positions are fractions of the window; most sit off-screen so only the
    // soft falloff reaches the content.
    static readonly (float x,float y,float radius,float strength,Color color)[] Glows={
        (0.02f,-0.18f,0.80f,0.34f,Color.FromArgb(64,110,255)),    // blue, above the top left
        (1.10f,0.30f,0.62f,0.24f,Color.FromArgb(150,100,255)),    // violet, off the right edge
        (0.55f,1.20f,0.75f,0.22f,Color.FromArgb(20,190,200)),     // teal, below the bottom edge
    };
    static readonly Color Base=Color.FromArgb(9,11,18);

    sealed class MeshCache { public Size Size; public Bitmap Bitmap; }
    static readonly ConditionalWeakTable<Form,MeshCache> meshes=new();

    /// <summary>The window's mesh at device resolution, rebuilt only when the window size changes.</summary>
    public static Bitmap Mesh(Form form)
    {
        var size=form.ClientSize;if(size.Width<2||size.Height<2)return null;
        var cache=meshes.GetOrCreateValue(form);
        if(cache.Bitmap!=null&&cache.Size==size)return cache.Bitmap;
        var old=cache.Bitmap;cache.Bitmap=Build(size.Width,size.Height);cache.Size=size;old?.Dispose();
        return cache.Bitmap;
    }
    static Bitmap Build(int w,int h)
    {
        var bmp=new Bitmap(w,h,PixelFormat.Format32bppRgb);
        var bits=bmp.LockBits(new Rectangle(0,0,w,h),ImageLockMode.WriteOnly,PixelFormat.Format32bppRgb);
        try{
            float diag=MathF.Sqrt(w*(float)w+h*(float)h);var row=new byte[bits.Stride];
            uint seed=0x9E3779B9;
            for(int y=0;y<h;y++){
                for(int x=0;x<w;x++){
                    float r=Base.R,g=Base.G,b=Base.B;
                    foreach(var glow in Glows){
                        float dx=x-glow.x*w,dy=y-glow.y*h,t=MathF.Sqrt(dx*dx+dy*dy)/(glow.radius*diag);
                        if(t>=1)continue;float k=(1-t)*(1-t)*(1-t*.35f)*glow.strength;
                        r+=glow.color.R*k;g+=glow.color.G*k;b+=glow.color.B*k;
                    }
                    // a little noise so the long gradients do not band on 8-bit panels
                    seed^=seed<<13;seed^=seed>>17;seed^=seed<<5;float n=(seed&0xFF)/255f-.5f;
                    int i=x*4;row[i]=Clamp(b+n);row[i+1]=Clamp(g+n);row[i+2]=Clamp(r+n);row[i+3]=255;
                }
                Marshal.Copy(row,0,IntPtr.Add(bits.Scan0,y*bits.Stride),row.Length);
            }
        }finally{bmp.UnlockBits(bits);}
        return bmp;
    }
    static byte Clamp(float v)=>(byte)Math.Clamp((int)MathF.Round(v),0,255);

    // ---- surface tokens --------------------------------------------------------------------------------------
    // Each GUI surface token becomes "mesh + this overlay". Alpha 0 means the bare mesh.
    public static Color Overlay(Color token)
    {
        int argb=token.ToArgb();
        if(argb==GuiTheme.Bg.ToArgb())return Color.Empty;
        if(argb==GuiTheme.Sidebar.ToArgb())return Color.FromArgb(10,255,255,255);
        if(argb==GuiTheme.Surface.ToArgb())return Color.FromArgb(15,255,255,255);
        if(argb==GuiTheme.Control.ToArgb())return Color.FromArgb(18,255,255,255);
        if(argb==GuiTheme.Hover.ToArgb())return Color.FromArgb(24,255,255,255);
        if(argb==GuiTheme.Field.ToArgb())return Color.FromArgb(12,255,255,255);
        if(argb==GuiTheme.Selected.ToArgb())return Color.FromArgb(46,193,162,255);
        return token; // not a surface token: an ordinary opaque fill
    }
    public static bool IsSurface(Color token)=>Overlay(token)!=token;
    /// <summary>Card tint for the report view, which paints with GDI+ outside the raster surfaces.</summary>
    public static readonly Color ReportCard=Color.FromArgb(15,255,255,255);

    /// <summary>Paints a surface's background: its slice of the window mesh, then the token's tint.</summary>
    public static bool PaintBackground(Graphics g,Control owner,Point originDevice,Size size,Color token)
    {
        // a text box inside a glass field: whatever is under the field, then the field's own tint
        if(owner is GuiTextBox&&owner.Parent is Field field&&field.Modern&&!field.GuiPlain&&token.ToArgb()==GuiTheme.Field.ToArgb()){
            if(!PaintBackground(g,field,originDevice,size,field.GuiBackColor))return false;
            using var b=new SolidBrush(Overlay(GuiTheme.Field));g.FillRectangle(b,0,0,size.Width,size.Height);return true;
        }
        if(!IsSurface(token))return false;
        var form=owner?.FindForm();var mesh=form==null?null:Mesh(form);if(mesh==null)return false;
        var state=g.Save();
        try{
            g.CompositingMode=CompositingMode.SourceCopy;g.InterpolationMode=InterpolationMode.NearestNeighbor;g.PixelOffsetMode=PixelOffsetMode.Half;
            g.Clear(Base);
            g.DrawImage(mesh,new Rectangle(0,0,size.Width,size.Height),originDevice.X,originDevice.Y,size.Width,size.Height,GraphicsUnit.Pixel);
            var tint=Overlay(token);
            if(tint.A>0){g.CompositingMode=CompositingMode.SourceOver;using var b=new SolidBrush(tint);g.FillRectangle(b,0,0,size.Width,size.Height);}
        }finally{g.Restore(state);}
        return true;
    }

    /// <summary>
    /// The single color a stock control that cannot be transparent should use (a focused native text box):
    /// the mesh at the control's center with the tints stacked on it. The mesh is smooth, so one color is close.
    /// </summary>
    public static Color SolidAt(Control control,params Color[] tokens)
    {
        var form=control.FindForm();var mesh=form==null?null:Mesh(form);if(mesh==null||!control.IsHandleCreated)return tokens.Length>0?tokens[^1]:Base;
        var at=form.PointToClient(control.PointToScreen(new Point(control.Width/2,control.Height/2)));
        var c=mesh.GetPixel(Math.Clamp(at.X,0,mesh.Width-1),Math.Clamp(at.Y,0,mesh.Height-1));
        float r=c.R,g=c.G,b=c.B;
        foreach(var token in tokens){var o=Overlay(token);if(o.A==0||o==token)continue;float a=o.A/255f;r+=(o.R-r)*a;g+=(o.G-g)*a;b+=(o.B-b)*a;}
        return Color.FromArgb((int)r,(int)g,(int)b);
    }

    /// <summary>For stock WinForms controls (PictureBox and friends) that paint outside GuiRaster.WithSurface.</summary>
    public static bool PaintControlBackground(Graphics g,Control control,Color token)
    {
        var form=control.FindForm();if(form==null||!control.IsHandleCreated)return false;
        var at=form.PointToClient(control.PointToScreen(Point.Empty));
        return PaintBackground(g,control,at,control.ClientSize,token);
    }

    /// <summary>
    /// A glass panel: the token's colorless tint plus the rim. No top sheen: the tint stays uniform so controls
    /// placed on the panel match it exactly.
    /// </summary>
    public static void Panel(Graphics g,RectangleF r,Color token,float radius,bool rim=true)
    {
        if(r.Width<1||r.Height<1)return;
        var tint=Overlay(token);
        if(tint.A>0)GuiRaster.RoundRect(g,r,tint,radius,false);
        if(rim)Rim(g,r,radius,token.ToArgb()==GuiTheme.Field.ToArgb());
    }

    /// <summary>A branded glass surface (primary buttons): the accent replaces the colorless tint; rim unchanged.</summary>
    public static void Branded(Graphics g,RectangleF r,float radius,bool hot=false)
    {
        GuiRaster.RoundRect(g,r,Color.FromArgb(hot?235:212,GuiTheme.Accent),radius,false);
        Rim(g,r,radius);
    }

    /// <summary>Glass with its own colored tint (chips, knobs, the close button): the tint, then the rim.</summary>
    public static void Tinted(Graphics g,RectangleF r,Color tint,float radius,bool rim=true)
    {
        if(r.Width<1||r.Height<1)return;
        GuiRaster.RoundRect(g,r,tint,radius,false);
        if(rim)Rim(g,r,radius);
    }

    /// <summary>A glass pill raised off a glass track: brighter tint, a faint violet cast from the accent, full rim.</summary>
    public static void Raised(Graphics g,RectangleF r,float radius)
    {
        if(r.Width<1||r.Height<1)return;
        GuiRaster.RoundRect(g,r,Color.FromArgb(30,255,255,255),radius,false);
        GuiRaster.RoundRect(g,r,Color.FromArgb(34,GuiTheme.Accent),radius,false);
        Rim(g,r,radius);
    }

    /// <summary>Accent ring for the focused control, inside the rim.</summary>
    public static void Focus(Graphics g,RectangleF r,float radius)
    {
        float s=GuiRaster.Scale(g);var state=g.Save();
        try{g.SmoothingMode=SmoothingMode.AntiAlias;g.PixelOffsetMode=PixelOffsetMode.HighQuality;var box=r;box.Inflate(-s,-s);
            using var path=Theme.Round(box,Math.Max(0,radius-s));using var pen=new Pen(Color.FromArgb(150,GuiTheme.Accent),1.5f*s);g.DrawPath(pen,path);}
        finally{g.Restore(state);}
    }

    /// <summary>Three layered highlights that read as a polished edge: a bright top-left catch, a faint full rim, a soft lower-right return.</summary>
    public static void Rim(Graphics g,RectangleF r,float radius,bool inset=false)
    {
        float s=GuiRaster.Scale(g);var state=g.Save();
        try{
            g.SmoothingMode=SmoothingMode.AntiAlias;g.PixelOffsetMode=PixelOffsetMode.HighQuality;
            var box=r;box.Inflate(-s/2,-s/2);if(box.Width<=1||box.Height<=1)return;
            using var path=Theme.Round(box,Math.Max(0,radius-s/2));
            // faint full rim so the panel edge exists everywhere
            using(var pen=new Pen(Color.FromArgb(inset?20:26,255,255,255),s))g.DrawPath(pen,path);
            // light from the top left: bright at that corner, gone by the middle
            using(var lg=new LinearGradientBrush(new RectangleF(box.X-1,box.Y-1,box.Width+2,box.Height+2),Color.FromArgb(inset?40:96,255,255,255),Color.FromArgb(0,255,255,255),LinearGradientMode.ForwardDiagonal)
                {Blend=new Blend{Positions=new[]{0f,.45f,1f},Factors=new[]{0f,1f,1f}}})
            using(var pen=new Pen(lg,s))g.DrawPath(pen,path);
            // a softer return where the light exits at the bottom right
            if(!inset)using(var lg=new LinearGradientBrush(new RectangleF(box.X-1,box.Y-1,box.Width+2,box.Height+2),Color.FromArgb(0,255,255,255),Color.FromArgb(40,255,255,255),LinearGradientMode.ForwardDiagonal)
                {Blend=new Blend{Positions=new[]{0f,.7f,1f},Factors=new[]{0f,0f,1f}}})
            using(var pen=new Pen(lg,s))g.DrawPath(pen,path);
        }finally{g.Restore(state);}
    }
}
