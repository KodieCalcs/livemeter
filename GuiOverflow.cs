using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.CompilerServices;

namespace LiveMeter;

// GUI shapes only: retain Pillow's inclusive last edge without enlarging child
// controls or moving their text. All coordinates stored here are relative to
// the root Form's client origin; the supplied draw callback converts them.
static class GuiOverflow
{
    sealed record Entry(GuiShapes.Mask Mask,int X,int Y,int Dpi,Color Color,Rectangle Bounds);
    sealed class State
    {
        public List<Entry> Current=new(),Pending=new();
        public WeakReference<Control> Parent;
        public bool Painting;
        public Rectangle ClientBounds;
        public readonly List<WeakReference<Control>> EdgeOwners=new();
    }
    static readonly ConditionalWeakTable<Control,State> states=new();

    // Call once before painting an owner's shapes, even if it paints none.
    public static void Begin(Control owner)
    {
        if(owner.IsDisposed||owner.Disposing)return;
        var state=states.GetValue(owner,_=>new State());
        state.Pending.Clear();state.Painting=true;
    }

    static Control Root(Control owner)=>owner.FindForm()??Top(owner);
    static Control Top(Control owner){while(owner.Parent!=null)owner=owner.Parent;return owner;}
    static Rectangle RootClientBounds(Control owner)
    {
        var root=Root(owner);
        Point origin=owner==root?Point.Empty:root.PointToClient(owner.PointToScreen(Point.Empty));
        return new Rectangle(origin,owner.ClientSize);
    }
    static bool Same(Entry a,Entry b)=>ReferenceEquals(a.Mask,b.Mask)&&a.X==b.X&&a.Y==b.Y&&a.Dpi==b.Dpi&&a.Color.ToArgb()==b.Color.ToArgb()&&a.Bounds==b.Bounds;

    // Bounds are physical pixels in the root client coordinate system; X/Y are
    // the original global logical mask origin. Do not pass a clipped shape's
    // bounding box: that would accidentally retain distant scrolled rows.
    public static void Record(Control owner,GuiShapes.Mask mask,int globalLogicalX,int globalLogicalY,int dpi,Color color,Rectangle globalPhysicalShapeBounds)
    {
        if(owner.IsDisposed||owner.Disposing||!owner.Visible||owner.Parent==null||dpi<=0||color.A==0||mask.Width<=0||mask.Height<=0)return;
        if(!states.TryGetValue(owner,out var state)||!state.Painting)return;
        Rectangle client=RootClientBounds(owner),shape=globalPhysicalShapeBounds;
        if(client.Width<=0||client.Height<=0||shape.Width<=0||shape.Height<=0||client.Contains(shape))return;
        // At least part of the original shape must belong to this client.
        // Each overflowing side may extend by at most one scaled logical pixel.
        if(!client.IntersectsWith(shape))return;
        int edge=(int)Math.Ceiling(dpi/96d);
        if((long)client.Left-shape.Left>edge||(long)client.Top-shape.Top>edge||
           (long)shape.Right-client.Right>edge||(long)shape.Bottom-client.Bottom>edge)return;
        var entry=new Entry(mask,globalLogicalX,globalLogicalY,dpi,color,shape);
        // Fill followed by outline stays in that order. Suppress only truly
        // identical calls, not masks sharing geometry or differently colored layers.
        if(state.Pending.Count>0&&Same(state.Pending[^1],entry))return;
        state.Pending.Add(entry);
    }

    // Finish after PaintChildren. A changed list schedules one parent repaint;
    // an identical list does not start a child/parent invalidation loop.
    public static void End(Control owner)
    {
        if(!states.TryGetValue(owner,out var state)||!state.Painting)return;
        state.Painting=false;
        var parent=owner.Parent;
        Control previous=null;
        bool sameParent=state.Parent!=null&&state.Parent.TryGetTarget(out previous)&&ReferenceEquals(previous,parent);
        var bounds=owner.IsDisposed?Rectangle.Empty:RootClientBounds(owner);
        bool changed=!sameParent||state.ClientBounds!=bounds||state.Current.Count!=state.Pending.Count;
        if(!changed)for(int i=0;i<state.Current.Count;i++)if(!Same(state.Current[i],state.Pending[i])){changed=true;break;}
        bool had=state.Current.Count>0,has=state.Pending.Count>0;
        (state.Current,state.Pending)=(state.Pending,state.Current);state.Pending.Clear();
        state.Parent=parent==null?null:new WeakReference<Control>(parent);state.ClientBounds=bounds;
        if(!sameParent&&had&&previous!=null&&!previous.IsDisposed&&!previous.Disposing)previous.Invalidate();
        if(has)for(var ancestor=parent;ancestor!=null;ancestor=ancestor.Parent){
            var branch=states.GetValue(ancestor,_=>new State());
            if(!branch.EdgeOwners.Any(w=>w.TryGetTarget(out var target)&&ReferenceEquals(target,owner)))branch.EdgeOwners.Add(new WeakReference<Control>(owner));
        }
        if(changed&&(had||has)&&parent!=null&&!parent.IsDisposed&&!parent.Disposing)parent.Invalidate();
    }

    // Draw inside the parent's paint transaction, after its normal background.
    // Only the child's exterior is available to this callback. The ordinary
    // child paint remains solely responsible for the child's actual client.
    // A callback using GuiRaster.PaintShape may itself Record an inclusive edge
    // on this parent; End(parent) then propagates it one level further.
    static bool IsDescendant(Control control,Control ancestor){for(var p=control.Parent;p!=null;p=p.Parent)if(p==ancestor)return true;return false;}
    static int ComparePaintOrder(Control a,Control b,Control root)
    {
        List<Control> Path(Control c){var path=new List<Control>();for(;c!=root&&c.Parent!=null;c=c.Parent)path.Add(c);path.Reverse();return path;}
        var left=Path(a);var right=Path(b);int count=Math.Min(left.Count,right.Count);
        for(int i=0;i<count;i++)if(left[i]!=right[i])return right[i].Parent.Controls.GetChildIndex(right[i]).CompareTo(left[i].Parent.Controls.GetChildIndex(left[i]));
        return left.Count.CompareTo(right.Count);
    }
    static bool CrossesEdge(Entry entry,Rectangle client)
    {
        var shape=entry.Bounds;if(client.Contains(shape)||!client.IntersectsWith(shape))return false;
        int edge=(int)Math.Ceiling(entry.Dpi/96d);
        return (long)client.Left-shape.Left<=edge&&(long)client.Top-shape.Top<=edge&&(long)shape.Right-client.Right<=edge&&(long)shape.Bottom-client.Bottom<=edge;
    }
    public static void PaintChildren(Graphics g,Control parent,Action<GuiShapes.Mask,int,int,int,Color> draw)
    {
        if(parent.IsDisposed||parent.Disposing)return;
        foreach(var child in parent.Controls.Cast<Control>().Reverse().ToArray())
        {
            if(child.IsDisposed||child.Disposing||!child.Visible||child.Parent!=parent||!states.TryGetValue(child,out var branch))continue;
            var owners=new List<Control>{child};
            // Only owners that have actually retained edge records register here;
            // no per-frame walk of the descendant control tree is necessary.
            for(int i=branch.EdgeOwners.Count-1;i>=0;i--){
                if(!branch.EdgeOwners[i].TryGetTarget(out var candidate)||candidate.IsDisposed||candidate.Disposing||!IsDescendant(candidate,child)||!states.TryGetValue(candidate,out var candidateState)||candidateState.Current.Count==0){branch.EdgeOwners.RemoveAt(i);continue;}
                if(candidate.Visible)owners.Add(candidate);
            }
            owners.Sort((a,b)=>ComparePaintOrder(a,b,child));
            Rectangle boundary=RootClientBounds(child);var entries=new List<Entry>();var emitted=new List<(Entry Entry,Control Owner)>();
            foreach(var owner in owners){
                if(!states.TryGetValue(owner,out var state)||state.Current.Count==0)continue;
                if(state.ClientBounds!=RootClientBounds(owner)){state.Current.Clear();owner.Invalidate();continue;}
                if(state.Parent==null||!state.Parent.TryGetTarget(out var recordedParent)||!ReferenceEquals(recordedParent,owner.Parent))continue;
                var mirrored=emitted.Where(p=>IsDescendant(owner,p.Owner)).Select(p=>p.Entry).ToArray();
                foreach(var entry in state.Current){
                    if(!CrossesEdge(entry,boundary))continue;
                    // Intermediate owners may mirror the same ordered mask. Its
                    // descendant's current record is already sufficient on the
                    // very first ancestor frame, before that mirror has painted.
                    if(!mirrored.Any(old=>Same(old,entry))){entries.Add(entry);emitted.Add((entry,owner));}
                }
            }
            if(entries.Count==0)continue;
            Point at=parent.PointToClient(child.PointToScreen(Point.Empty));var saved=g.Save();
            try{using var outside=g.Clip.Clone();outside.Exclude(new Rectangle(at,child.ClientSize));g.SetClip(outside,CombineMode.Replace);
                foreach(var entry in entries)draw(entry.Mask,entry.X,entry.Y,entry.Dpi,entry.Color);
            }finally{g.Restore(saved);}
        }
    }
}
