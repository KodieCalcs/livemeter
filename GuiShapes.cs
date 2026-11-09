using System.Drawing;
using System.Runtime.CompilerServices;

namespace LiveMeter;

// GUI-only binary raster primitives, derived from Pillow 12.3.0 libImaging/Draw.c.
// Copyright (c) 1996-2006 Fredrik Lundh; (c) 1997-2006 Secret Labs AB.
// Redistribution must retain the accompanying Pillow-LICENSE. No reports/overlay callers.
static class GuiShapes
{
    internal sealed record Mask(int Width,int Height,byte[] Pixels);
    readonly record struct RoundKey(int Width,int Height,double Radius,bool Outline,int Kind=0);
    static readonly object cacheGate=new();
    static readonly Dictionary<RoundKey,(Mask Mask,LinkedListNode<RoundKey> Node)> rounded=new();
    static readonly LinkedList<RoundKey> age=new();static int cachedBytes;
    // Cached masks are immutable to callers; colors are applied separately by GuiRaster.
    const int CacheLimit=8*1024*1024,CacheCount=128;
    sealed class Quarter
    {
        int cx,cy,ex,ey;long a2,b2,a2b2;bool finished;
        public Quarter(int a,int b)
        {
            if(a<0||b<0){finished=true;return;}
            cx=a;cy=b%2;ex=a%2;ey=b;a2=(long)a*a;b2=(long)b*b;a2b2=a2*b2;
        }
        long Delta(int x,int y)=>Math.Abs(a2*y*y+b2*x*x-a2b2);
        public bool Next(out int x,out int y)
        {
            x=cx;y=cy;if(finished)return false;
            if(cx==ex&&cy==ey){finished=true;return true;}
            int nx=cx,ny=cy+2;long delta=Delta(nx,ny);
            if(nx>1){long next=Delta(cx-2,cy+2);if(delta>next){nx=cx-2;ny=cy+2;delta=next;}
                next=Delta(cx-2,cy);if(delta>next){nx=cx-2;ny=cy;}}
            cx=nx;cy=ny;return true;
        }
    }
    sealed class EllipseState
    {
        readonly Quarter outer,inner;readonly int leftmost;int py,pl,pr,count;bool finished;
        readonly int[] xs=new int[4],ys=new int[4],ends=new int[4];
        public EllipseState(int a,int b,int width)
        {
            leftmost=a%2;outer=new(a,b);inner=new(a-2*(width-1),b-2*(width-1));
            if(width<1||!outer.Next(out pr,out py))finished=true;
            pl=leftmost;
        }
        void Push(int x,int y,int end){xs[count]=x;ys[count]=y;ends[count++]=end;}
        public bool Next(out int x,out int y,out int end)
        {
            x=y=end=0;
            if(count==0){
                if(finished)return false;
                int row=py,left=pl,right=pr,cx=0,cy=0;bool has;
                while((has=outer.Next(out cx,out cy))&&cy<=row){}
                if(!has)finished=true;else{pr=cx;py=cy;}
                while((has=inner.Next(out cx,out cy))&&cy<=row)left=cx;
                pl=has?cx:leftmost;
                if((left>0||left<right)&&row>0)Push(left==0?2:left,row,right);
                if(row>0)Push(-right,row,-left);
                if(left>0||left<right)Push(left==0?2:left,-row,right);
                Push(-right,-row,-left);
            }
            --count;x=xs[count];y=ys[count];end=ends[count];return true;
        }
    }
    static void Span(Mask mask,int x,int y,int end)
    {
        if(y<0||y>=mask.Height)return;x=Math.Max(0,x);end=Math.Min(mask.Width-1,end);
        if(end>=x)Array.Fill(mask.Pixels,(byte)255,y*mask.Width+x,end-x+1);
    }
    static void Rect(Mask mask,int x0,int y0,int x1,int y1)
    {
        // Pillow's rectangle primitive swaps reversed vertical endpoints.
        if(y0>y1)(y0,y1)=(y1,y0);
        for(int y=Math.Max(0,y0);y<=Math.Min(mask.Height-1,y1);y++)Span(mask,x0,y,x1);
    }
    static void EllipseInto(Mask target,int x0,int y0,int x1,int y1,bool fill,Rectangle? clip=null)
    {
        int a=x1-x0,b=y1-y0;if(a<0||b<0)return;
        var ellipse=new EllipseState(a,b,fill?a+b:1);
        while(ellipse.Next(out int lx,out int ly,out int rx)){
            int x=x0+(lx+a)/2,y=y0+(ly+b)/2,end=x0+(rx+a)/2;
            if(clip is Rectangle r){if(y<r.Top||y>=r.Bottom)continue;x=Math.Max(x,r.Left);end=Math.Min(end,r.Right-1);}
            Span(target,x,y,end);
        }
    }
    // Width/height are endpoint spans: Pillow (0,0,width,height) includes both endpoints.
    public static Mask Round(int width,int height,double radius,bool outline=false)
        =>Cached(width,height,radius,outline,0);
    public static Mask Ellipse(int width,int height,bool outline=false)
        =>Cached(width,height,0,outline,1);
    public static Mask RectangleMask(int width,int height,bool outline=false)
        =>Cached(width,height,0,outline,2);
    static Mask Cached(int width,int height,double radius,bool outline,int kind)
    {
        var key=new RoundKey(width,height,radius,outline,kind);
        lock(cacheGate){
            if(rounded.TryGetValue(key,out var found)){age.Remove(found.Node);age.AddLast(found.Node);return found.Mask;}
            Mask mask;
            if(kind!=0){
                if(width<0||height<0||width>16384||height>16384||(long)(width+1)*(height+1)>32*1024*1024)throw new ArgumentOutOfRangeException(nameof(width));
                mask=new Mask(width+1,height+1,new byte[(width+1)*(height+1)]);
                if(kind==1)EllipseInto(mask,0,0,width,height,!outline);
                else if(!outline)Rect(mask,0,0,width,height);
                else{Rect(mask,0,0,width,0);Rect(mask,0,height,width,height);Rect(mask,0,0,0,height);Rect(mask,width,0,width,height);}
            }else mask=RoundCore(width,height,radius,outline);
            if(mask.Pixels.Length<=CacheLimit){
                while(age.Count>0&&(rounded.Count>=CacheCount||cachedBytes+mask.Pixels.Length>CacheLimit)){
                    var first=age.First;cachedBytes-=rounded[first.Value].Mask.Pixels.Length;rounded.Remove(first.Value);age.RemoveFirst();
                }
                var node=age.AddLast(key);rounded.Add(key,(mask,node));cachedBytes+=mask.Pixels.Length;
            }
            return mask;
        }
    }
    static Mask RoundCore(int width,int height,double radius,bool outline)
    {
        if(width<0||height<0||!double.IsFinite(radius)||radius<0||width>16384||height>16384)
            throw new ArgumentOutOfRangeException(nameof(width));
        if((long)(width+1)*(height+1)>32*1024*1024)throw new ArgumentOutOfRangeException(nameof(width));
        var target=new Mask(width+1,height+1,new byte[(width+1)*(height+1)]);
        double d=Math.Min(Math.Min(width,height),2*radius);bool fullX=d>=width-1;if(fullX)d=width;
        bool fullY=d>=height-1;if(fullY)d=height;
        if(fullX&&fullY){EllipseInto(target,0,0,width,height,!outline);return target;}
        if(d==0){
            if(!outline)Rect(target,0,0,width,height);
            else{Rect(target,0,0,width,0);Rect(target,0,height,width,height);Rect(target,0,0,0,height);Rect(target,width,0,width,height);}
            return target;
        }
        int r=(int)Math.Floor(d/2);
        // These axis-aligned quadrant clips reproduce 0/90/180/270-degree pie/arc slices.
        foreach(var (bx,by,left,top) in new[]{(0d,0d,true,true),(width-d,0d,false,true),(width-d,height-d,false,false),(0d,height-d,true,false)}){
            int x0=(int)bx,y0=(int)by,x1=(int)(bx+d),y1=(int)(by+d);
            int cx0=left?x0:x1-r,cy0=top?y0:y1-r,cx1=left?x0+r:x1,cy1=top?y0+r:y1;
            EllipseInto(target,x0,y0,x1,y1,!outline,Rectangle.FromLTRB(cx0,cy0,cx1+1,cy1+1));
        }
        if(!outline){
            if(fullX)Rect(target,0,r+1,width,height-r-1);
            else if(width-r-1>=r+1)Rect(target,r+1,0,width-r-1,height);
            if(!fullX&&!fullY){Rect(target,0,r+1,r,height-r-1);Rect(target,width-r,r+1,width,height-r-1);}
        }else{
            if(!fullX){Rect(target,r+1,0,width-r-1,0);Rect(target,r+1,height,width-r-1,height);}
            if(!fullY){Rect(target,0,r+1,0,height-r-1);Rect(target,width,r+1,width,height-r-1);}
        }
        return target;
    }
    sealed class Edge
    {
        public int X0,Y0,XMin,YMin,XMax,YMax;public float Dx;
        public Edge(int x0,int y0,int x1,int y1){X0=x0;Y0=y0;XMin=Math.Min(x0,x1);XMax=Math.Max(x0,x1);YMin=Math.Min(y0,y1);YMax=Math.Max(y0,y1);Dx=y0==y1?0:(float)(x1-x0)/(y1-y0);}
    }
    // Explicit call boundaries prevent JIT FMA contraction, matching Pillow's float32 scanline math.
    [MethodImpl(MethodImplOptions.NoInlining)] static float Multiply(float a,float b)=>a*b;
    [MethodImpl(MethodImplOptions.NoInlining)] static float Add(float a,float b)=>a+b;
    static float At(Edge e,int y)=>Add(Multiply(y-e.Y0,e.Dx),e.X0);
    static float RoundFloat(float v)=>MathF.Round(v,MidpointRounding.AwayFromZero);
    static int RoundUp(double v)=>(int)(v>=0?Math.Floor(v+.5):-Math.Floor(Math.Abs(v)+.5));
    static int RoundDown(double v)=>(int)(v>=0?Math.Ceiling(v-.5):-Math.Ceiling(Math.Abs(v)-.5));
    static void Polygon(Mask mask,Edge[] edges)
    {
        int ymin=mask.Height-1,ymax=0;var table=new List<Edge>(edges.Length);
        foreach(var e in edges){ymin=Math.Min(ymin,e.YMin);ymax=Math.Max(ymax,e.YMax);
            if(e.YMin==e.YMax)Span(mask,e.XMin,e.YMin,e.XMax);else table.Add(e);}
        ymin=Math.Max(0,ymin);ymax=Math.Min(mask.Height,ymax);var xx=new float[table.Count*2];
        for(int y=ymin;y<=ymax;y++){
            int count=0;
            for(int i=0;i<table.Count;i++){
                var current=table[i];if(y<current.YMin||y>current.YMax)continue;
                xx[count++]=At(current,y);
                if(y==current.YMax&&y<ymax){xx[count]=xx[count-1];count++;}
                else if((y==current.YMin||y==current.YMax)&&current.Dx!=0){
                    for(int k=0;k<i;k++){
                        var other=table[k];if((y!=other.YMin&&y!=other.YMax)||other.Dx==0)continue;
                        if(RoundFloat(xx[count-1])!=RoundFloat(At(other,y)))continue;
                        int offset=y==current.YMax?-1:1;float adjacent=At(current,y+offset);
                        if(y+offset>=other.YMin&&y+offset<=other.YMax){
                            float adjacentOther=At(other,y+offset);
                            if(xx[count-1]>Add(adjacent,1)&&xx[count-1]>Add(adjacentOther,1))xx[count-1]=Add(RoundFloat(MathF.Max(adjacent,adjacentOther)),1);
                            else if(xx[count-1]<Add(adjacent,-1)&&xx[count-1]<Add(adjacentOther,-1))xx[count-1]=Add(RoundFloat(MathF.Min(adjacent,adjacentOther)),-1);
                            break;
                        }
                    }
                }
            }
            Array.Sort(xx,0,count);
            for(int i=1;i<count;i+=2)Span(mask,RoundUp(xx[i-1]),y,RoundDown(xx[i]));
        }
    }
    public static Mask Line((double X,double Y)[] points,int width,int height,int stroke=3)
    {
        ArgumentNullException.ThrowIfNull(points);
        foreach(var p in points)if(!double.IsFinite(p.X)||!double.IsFinite(p.Y)||Math.Abs(p.X)>1000000||Math.Abs(p.Y)>1000000)throw new ArgumentOutOfRangeException(nameof(points));
        // Pillow truncates its double coordinates before drawing. Do this before converting to
        // PointF: e.g. 803.999999974 rounds to 804f, losing the required endpoint row 803.
        return Line(points.Select(p=>new PointF((int)p.X,(int)p.Y)).ToArray(),width,height,stroke);
    }
    public static Mask Line(PointF[] points,int width,int height,int stroke=3)
    {
        ArgumentNullException.ThrowIfNull(points);
        if(width<=0||height<=0||width>16384||height>16384||(long)width*height>32*1024*1024||stroke<1||stroke>512)
            throw new ArgumentOutOfRangeException(nameof(width));
        var mask=new Mask(width,height,new byte[width*height]);
        foreach(var p in points)if(!float.IsFinite(p.X)||!float.IsFinite(p.Y)||Math.Abs(p.X)>1000000||Math.Abs(p.Y)>1000000)throw new ArgumentOutOfRangeException(nameof(points));
        for(int i=0;i<points.Length-1;i++){
            int x0=(int)points[i].X,y0=(int)points[i].Y,x1=(int)points[i+1].X,y1=(int)points[i+1].Y;
            int dx=x1-x0,dy=y1-y0;
            if(dx==0&&dy==0){Span(mask,x0,y0,x0);continue;}
            if(stroke==1){ThinLine(mask,x0,y0,x1,y1,i==points.Length-2);continue;}
            double big=Math.Sqrt((double)dx*dx+(double)dy*dy),small=(stroke-1)/2d;
            double ratioMax=RoundUp(small)/big,ratioMin=RoundDown(small)/big;
            int dxmin=RoundDown(ratioMin*dy),dxmax=RoundDown(ratioMax*dy),dymin=RoundDown(ratioMin*dx),dymax=RoundDown(ratioMax*dx);
            var v=new[]{new Point(x0-dxmin,y0+dymax),new Point(x1-dxmin,y1+dymax),new Point(x1+dxmax,y1-dymin),new Point(x0+dxmax,y0-dymin)};
            Polygon(mask,Enumerable.Range(0,4).Select(k=>new Edge(v[k].X,v[k].Y,v[(k+1)%4].X,v[(k+1)%4].Y)).ToArray());
        }
        return mask;
    }
    static void ThinLine(Mask mask,int x,int y,int x1,int y1,bool final)
    {
        int dx=Math.Abs(x1-x),dy=Math.Abs(y1-y),xs=x1<x?-1:1,ys=y1<y?-1:1;
        if(dx>dy){int error=dy*2-dx;for(int i=0;i<dx;i++){Span(mask,x,y,x);if(error>=0){y+=ys;error-=dx*2;}error+=dy*2;x+=xs;}}
        else{int error=dx*2-dy;for(int i=0;i<dy;i++){Span(mask,x,y,x);if(error>=0){x+=xs;error-=dy*2;}error+=dx*2;y+=ys;}}
        if(final)Span(mask,x1,y1,x1);
    }
}
