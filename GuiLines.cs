using System.Globalization;
namespace LiveMeter;
// GUI-only Pillow polyline masks. Integer endpoints are chosen in the global logical grid.
static class GuiLines
{
    static readonly Dictionary<string,GuiShapes.Mask> cache=new();
    static readonly Queue<string> age=new();static long bytes;
    public static void Draw(Graphics g,(double X,double Y)[] points,Color color,int stroke=1)
    {
        if(points.Length<2)return;
        var origin=GuiRaster.LogicalOrigin(g);float scale=GuiRaster.Dpi(g)/96f;
        if(Math.Abs(scale-1)>0.0001f){
            var state=g.Save();try{
                g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.PixelOffsetMode=System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                using var pen=new Pen(color,stroke*scale){LineJoin=System.Drawing.Drawing2D.LineJoin.Round};
                g.DrawLines(pen,points.Select(p=>new PointF((float)(p.X*scale),(float)(p.Y*scale))).ToArray());
            }finally{g.Restore(state);}return;
        }
        var global=points.Select(p=>((int)(origin.X+p.X),(int)(origin.Y+p.Y))).ToArray();
        int margin=stroke==1?0:stroke+2,left=global.Min(p=>p.Item1)-margin,top=global.Min(p=>p.Item2)-margin;
        int width=global.Max(p=>p.Item1)-left+margin+1,height=global.Max(p=>p.Item2)-top+margin+1;
        var local=global.Select(p=>((double)(p.Item1-left),(double)(p.Item2-top))).ToArray();
        string key=stroke.ToString(CultureInfo.InvariantCulture)+":"+string.Join(";",local.Select(p=>$"{p.Item1},{p.Item2}"));
        if(!cache.TryGetValue(key,out var mask)){
            mask=GuiShapes.Line(local,width,height,stroke);long size=mask.Pixels.Length;
            if(size<=8*1024*1024){while(age.Count>0&&(bytes+size>8*1024*1024||age.Count>=64)){var first=age.Dequeue();bytes-=cache[first].Pixels.Length;cache.Remove(first);}cache.Add(key,mask);age.Enqueue(key);bytes+=size;}
        }
        GuiRaster.PaintShape(g,mask,new((left-origin.X)*scale,(top-origin.Y)*scale),GuiRaster.Dpi(g),color);
    }
}
