using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.InteropServices;

namespace LiveMeter;

// GUI-only derived images: Pillow 12.3.0 RGBA -> default BICUBIC resize -> RGBA PNG.
// Original portrait resources and the legacy/report/overlay Portraits implementation stay intact.
static class GuiPortraits
{
    sealed record Pixels(int Size,byte[] Bgra);
    static readonly Dictionary<(string,int),Pixels> cache=new();
    static readonly object gate=new();
    static readonly Dictionary<string,(Bitmap Bitmap,LinkedListNode<string> Node)> originals=new(StringComparer.Ordinal);
    static readonly LinkedList<string> originalAge=new();
    static long originalBytes;
    const int OriginalCount=64,OriginalBytes=32*1024*1024;
    // The lock covers drawing as well as lookup: an eviction must never dispose an
    // image while another paint is using it. Only full-resolution originals live here.
    static bool DrawNative(Graphics g,string key,int logicalSize,PointF origin,float scale)
    {
        lock(gate){
            if(!originals.TryGetValue(key,out var item)){
                using var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream($"portrait.{key}.png");
                if(stream==null)return false;
                using var decoded=new Bitmap(stream);
                var bitmap=new Bitmap(decoded);long bytes=(long)bitmap.Width*bitmap.Height*4;
                if(bytes>OriginalBytes){using(bitmap){Paint(bitmap);}return true;}
                while(originals.Count>=OriginalCount||originalBytes+bytes>OriginalBytes){
                    string oldest=originalAge.First.Value;var old=originals[oldest];
                    originalAge.RemoveFirst();originals.Remove(oldest);
                    originalBytes-=(long)old.Bitmap.Width*old.Bitmap.Height*4;old.Bitmap.Dispose();
                }
                item=(bitmap,originalAge.AddLast(key));originals.Add(key,item);originalBytes+=bytes;
            }else{originalAge.Remove(item.Node);originalAge.AddLast(item.Node);}
            Paint(item.Bitmap);return true;
        }
        void Paint(Bitmap bitmap){
            var state=g.Save();
            try{
                g.CompositingMode=CompositingMode.SourceOver;g.CompositingQuality=CompositingQuality.HighQuality;
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                using var attributes=new ImageAttributes();attributes.SetWrapMode(WrapMode.TileFlipXY);
                float size=logicalSize*scale;
                g.DrawImage(bitmap,new PointF[]{origin,new(origin.X+size,origin.Y),new(origin.X,origin.Y+size)},new RectangleF(0,0,bitmap.Width,bitmap.Height),GraphicsUnit.Pixel,attributes);
            }finally{g.Restore(state);}
        }
    }
    static Pixels Load(string key,int size)
    {
        if(size is not (30 or 42 or 86))throw new ArgumentOutOfRangeException(nameof(size));
        lock(gate){
            if(cache.TryGetValue((key,size),out var found))return found;
            using var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream($"gui.portrait.{key}-{size}.png");
            if(stream==null)return null;
            using var bitmap=new Bitmap(stream);
            if(bitmap.Width!=size||bitmap.Height!=size)throw new InvalidOperationException("Invalid derived GUI portrait dimensions: "+key);
            byte[] bgra=new byte[size*size*4];
            var data=bitmap.LockBits(new(0,0,size,size),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
            try{for(int y=0;y<size;y++)Marshal.Copy(IntPtr.Add(data.Scan0,y*data.Stride),bgra,y*size*4,size*4);}
            finally{bitmap.UnlockBits(data);}
            return cache[(key,size)]=new Pixels(size,bgra);
        }
    }
    public static bool Agent(Graphics g,string name,int logicalSize,PointF deviceOrigin,int dpi)
    {
        int id=ReportData.AgentIdByName(name);return id!=0&&Draw(g,id.ToString(),logicalSize,deviceOrigin,dpi);
    }
    public static bool Draw(Graphics g,string key,int logicalSize,PointF deviceOrigin,int dpi)
    {
        if(string.IsNullOrWhiteSpace(key))return false;
        if(logicalSize is not (30 or 42 or 86))throw new ArgumentOutOfRangeException(nameof(logicalSize));
        var context=GuiRaster.SurfaceInfo(g);float scale=context.Scale>0?context.Scale:dpi/96f;
        if(scale<=0)throw new ArgumentOutOfRangeException(nameof(dpi));
        using var transform=g.Transform;if(!transform.IsIdentity)throw new InvalidOperationException("GUI portraits require device coordinates and an identity Graphics transform.");
        if(scale!=1f)return DrawNative(g,key,logicalSize,deviceOrigin,scale);
        var source=Load(key,logicalSize);if(source==null)return false;
        int logicalX=context.OriginLogical.X+(int)Math.Truncate(deviceOrigin.X/scale),logicalY=context.OriginLogical.Y+(int)Math.Truncate(deviceOrigin.Y/scale);
        int Edge(int logical,int physicalOrigin)=>(int)Math.Ceiling(logical*scale-.5)-physicalOrigin;
        var area=Rectangle.FromLTRB(Edge(logicalX,context.OriginDevice.X),Edge(logicalY,context.OriginDevice.Y),Edge(logicalX+logicalSize,context.OriginDevice.X),Edge(logicalY+logicalSize,context.OriginDevice.Y));
        var visible=Rectangle.Intersect(area,Rectangle.Ceiling(g.VisibleClipBounds));if(visible.Width<=0||visible.Height<=0)return true;
        using var region=g.Clip.Clone();g.Flush(FlushIntention.Sync);
        using var bitmap=context.Bitmap.Clone(visible,PixelFormat.Format32bppRgb);
        var bits=bitmap.LockBits(new(0,0,visible.Width,visible.Height),ImageLockMode.ReadWrite,PixelFormat.Format32bppRgb);
        try{
            byte[] row=new byte[bits.Stride];
            for(int y=0;y<visible.Height;y++){
                var ptr=IntPtr.Add(bits.Scan0,y*bits.Stride);Marshal.Copy(ptr,row,0,row.Length);
                int dy=visible.Y+y,my=(int)Math.Floor((context.OriginDevice.Y+dy+.5)/scale)-logicalY;
                for(int x=0;x<visible.Width;x++){
                    int dx=visible.X+x,mx=(int)Math.Floor((context.OriginDevice.X+dx+.5)/scale)-logicalX;
                    if(mx<0||my<0||mx>=logicalSize||my>=logicalSize||!region.IsVisible(dx+.5f,dy+.5f))continue;
                    int at=(my*logicalSize+mx)*4,alpha=source.Bgra[at+3];if(alpha==0)continue;
                    row[x*4]=Blend(row[x*4],source.Bgra[at],alpha);row[x*4+1]=Blend(row[x*4+1],source.Bgra[at+1],alpha);row[x*4+2]=Blend(row[x*4+2],source.Bgra[at+2],alpha);
                }
                Marshal.Copy(row,0,ptr,row.Length);
            }
        }finally{bitmap.UnlockBits(bits);}
        var state=g.Save();
        try{g.CompositingMode=CompositingMode.SourceCopy;g.SmoothingMode=SmoothingMode.None;g.InterpolationMode=InterpolationMode.NearestNeighbor;g.PixelOffsetMode=PixelOffsetMode.Half;g.DrawImageUnscaled(bitmap,visible.X,visible.Y);}
        finally{g.Restore(state);}
        return true;
    }
    static byte Blend(byte background,byte foreground,int alpha){int t=background*(255-alpha)+foreground*alpha+128;return(byte)(((t>>8)+t)>>8);}
}
