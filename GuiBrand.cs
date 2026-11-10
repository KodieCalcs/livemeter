using System.Drawing.Drawing2D;
using System.Reflection;

namespace LiveMeter;

static class GuiBrand
{
    static readonly Bitmap portrait=Load();
    static Bitmap Load()
    {
        using var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("gui.brand.png")
            ?? throw new InvalidOperationException("Missing embedded sidebar portrait.");
        using var source=new Bitmap(stream);
        // Face-focused square from the original user-supplied image.
        return source.Clone(new Rectangle(78,92,240,240),System.Drawing.Imaging.PixelFormat.Format32bppArgb);
    }
    public static void Draw(Graphics g,RectangleF box)
    {
        var state=g.Save();
        try{
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.InterpolationMode=InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode=PixelOffsetMode.HighQuality;
            float d=box.Width*20/34;
            using var path=new GraphicsPath();
            path.AddArc(box.X,box.Y,d,d,180,90);
            path.AddArc(box.Right-d,box.Y,d,d,270,90);
            path.AddArc(box.Right-d,box.Bottom-d,d,d,0,90);
            path.AddArc(box.X,box.Bottom-d,d,d,90,90);path.CloseFigure();
            using var brush=new TextureBrush(portrait,WrapMode.TileFlipXY);
            using var transform=new Matrix(box.Width/portrait.Width,0,0,box.Height/portrait.Height,box.X,box.Y);
            brush.Transform=transform;g.FillPath(brush,path);
        }finally{g.Restore(state);}
    }
}
