using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace LiveMeter;

/// <summary>Configurable action, skill and anomaly HUD modules. No game injection or input hooks.</summary>
sealed class OverlayV2 : IDisposable
{
    internal static void DrawHudLabel(Graphics g,string text,float size,Color color,RectangleF box,bool right=false,bool gameFont=true)=>HudPanel.DrawLabel(g,text,size,color,box,right,gameFont);
    internal static bool PresentFrame(Form window,Bitmap bitmap,double opacity=1)=>HudPanel.PresentWindow(window,bitmap,opacity);
    readonly List<HudPanel> panels = new();
    readonly OverlayPreferences preferences;
    bool closing, shown;
    public event Action Closed;
    public OverlayV2(Func<Engine> source, Rectangle area, OverlayPreferences preferences=null)
    {
        this.preferences=preferences??OverlayPreferences.Load();
        long sampledAt=0;bool cached=false;
        (List<OverlayFeed.Row> actions,List<OverlayFeed.Row> effects) snapshot=(new(),new());
        (List<OverlayFeed.Row> actions,List<OverlayFeed.Row> effects) Read(){
            long now=Environment.TickCount64;
            if(!cached||now-sampledAt>=16){snapshot=source().Hud(20,this.preferences[OverlayModule.Actions].HistorySeconds,this.preferences[OverlayModule.Skills].Added);sampledAt=now;cached=true;}
            return snapshot;
        }
        foreach(var module in new[]{OverlayModule.Actions,OverlayModule.Skills,OverlayModule.Procs}){
            var panel=new HudPanel(()=>{
                var hud=Read();
                if(module==OverlayModule.Actions)return hud.actions;
                return hud.effects.Where(r=>{
                    bool proc=r.Key.StartsWith("anomaly:");
                    if(module==OverlayModule.Procs)return proc;
                    if(!proc)return true;
                    var o=this.preferences[OverlayModule.Procs];
                    return !this.preferences.SplitEffects&&o.Enabled&&!o.Hidden.Contains(r.Key)&&!o.Hidden.Contains("proc:"+r.Label);
                }).ToList();
            },module!=OverlayModule.Actions,this.preferences,module,area);
            panel.FormClosed+=(_,_)=>Dispose();panels.Add(panel);
        }
        this.preferences.Changed+=RefreshSettings;
    }
    void RefreshSettings(){if(!shown||closing)return;foreach(var p in panels){if(p.Module==OverlayModule.Skills)p.Text=preferences.SplitEffects?"Overlay V2 — skill counters":"Overlay V2 — major moves and anomaly procs";p.RefreshSettings();if(p.EnabledModule&&(p.Module!=OverlayModule.Procs||preferences.SplitEffects||!preferences[OverlayModule.Skills].Enabled))p.Show();else p.Hide();}}
    public void Show(){shown=true;RefreshSettings();}
    public void Dispose()
    {
        if(closing)return;closing=true;preferences.Changed-=RefreshSettings;
        foreach(var p in panels){p.Close();p.Dispose();}Closed?.Invoke();
    }

    sealed class Visual
    {
        public OverlayFeed.Row Row;
        public double Born, Removed = -1, Pulse;
        public float Y;
    }

    sealed class HudPanel : Form
    {
        public event Action ResetRequested;
        readonly Func<List<OverlayFeed.Row>> source;
        readonly bool effects;
        readonly Dictionary<string, Visual> visuals = new();
        readonly Stopwatch animation = Stopwatch.StartNew();
        readonly UiPulse timer;
        bool dragging, hover, resetKeyDown;
        double previousFrame;
        Point drag;
        readonly OverlayWindowState placement;
        readonly Dictionary<string,(int? count,double changed)> recency=new();
        OverlayOptions Options=>placement?.Options??new OverlayOptions();
        public bool EnabledModule=>Options.Enabled;
        public OverlayModule Module {get;}
        float HudScale => placement?.Scale(BaseWidth+20)??Screen.FromControl(this).Bounds.Width/2048f;
        const int BaseWidth = 390, RowHeight = 68;
        static RectangleF ResetButton => new(160, 0, BaseWidth-192, 23);
        public HudPanel(Func<List<OverlayFeed.Row>> source, bool effects,OverlayPreferences prefs=null,OverlayModule module=OverlayModule.Skills,Rectangle area=default)
        {
            this.source = source; this.effects = effects;Module=module;
            // Rows are drawn 12 px in from each side, below a 27 px hover header, with 11 px under the last row.
            if(prefs!=null)placement=new(this,prefs,module,area,()=>{float k=HudScale;return new Padding((int)(12*k),(int)(27*k),(int)(12*k),(int)(11*k));});
            timer=new UiPulse(this,8);
            Text = module==OverlayModule.Procs?"Overlay V2 — anomaly procs":effects?"Overlay V2 — major moves and anomaly procs":"Overlay V2 — action inputs";
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true;
            StartPosition = FormStartPosition.Manual; AutoScaleMode = AutoScaleMode.None;
            timer.Tick += (_, _) => UpdateFrame();
            Shown += (_, _) => { timer.Start(); UpdateFrame(); };
            FormClosed += (_, _) => { timer.Stop(); timer.Dispose(); };
        }
        protected override bool ShowWithoutActivation => true;
        protected override void OnShown(EventArgs e)
        {
            // Protect the initial Show, then make this HWND eligible for WGC.
            SetWindowLongPtr(Handle, -20, (IntPtr)(GetWindowLongPtr(Handle, -20).ToInt64() & ~0x08000000L));
            base.OnShown(e);
        }
        protected override void WndProc(ref Message m)
        {
            // Keep mouse interaction from activating the HUD without
            // WS_EX_NOACTIVATE, which Windows Graphics Capture rejects.
            if (m.Msg == 0x21) { m.Result = (IntPtr)3; return; } // WM_MOUSEACTIVATE / MA_NOACTIVATE
            base.WndProc(ref m);
        }
        protected override CreateParams CreateParams
        {
            // WGC rejects NOACTIVATE windows; OBS also filters TOOLWINDOW.
            // ShowWithoutActivation + WM_MOUSEACTIVATE preserve focus instead.
            get { var p = base.CreateParams; p.ExStyle |= 0x80000 | 0x08000000; p.ExStyle &= ~0x80; return p; }
        }
        protected override void OnDpiChanged(DpiChangedEventArgs e) { base.OnDpiChanged(e); UpdateFrame(); }
        public void RefreshSettings(){UpdateFrame();}
        void UpdateFrame()
        {
            if (IsDisposed || !EnabledModule) return;
            if (!effects && placement==null)
            {
                bool down = (GetAsyncKeyState(0xBF) & 0x8000) != 0 || (GetAsyncKeyState(0x6F) & 0x8000) != 0;
                if (down && !resetKeyDown) ResetRequested?.Invoke();
                resetKeyDown = down;
            }
            double time = animation.Elapsed.TotalSeconds;
            double delta=Math.Clamp(time-previousFrame,0,.1); previousFrame=time;
            var rows = source().Where(r=>!Options.Hidden.Contains(r.Key)&&!Options.Hidden.Contains("agent:"+r.Agent)&&!Options.Hidden.Contains("proc:"+r.Label))
                .Select(r=>Options.Labels.TryGetValue(r.Key,out var label)&&!string.IsNullOrWhiteSpace(label)?r with{Label=label}:r).ToList();
            foreach(var row in rows){if(!recency.TryGetValue(row.Key,out var old)||old.count!=row.Stacks)recency[row.Key]=(row.Stacks,time);}
            foreach(var key in recency.Keys.Except(rows.Select(r=>r.Key)).ToArray())recency.Remove(key);
            int capacity=Options.MaxRows==0?int.MaxValue:Options.MaxRows;
            if(placement!=null)capacity=Math.Min(capacity,Math.Max(0,(int)((placement.HeightAvailable/HudScale-28)/RowHeight)));
            rows=(!effects?rows.OrderBy(r=>r.Age):Options.MostRecentFirst?rows.OrderByDescending(r=>recency[r.Key].changed):rows.AsEnumerable()).Take(capacity).ToList();

            var keys = rows.Select(r => r.Key).ToHashSet();
            foreach(var v in visuals.Values)if(!keys.Contains(v.Row.Key)&&v.Removed<0)v.Removed=time;
            foreach (var key in visuals.Where(p => p.Value.Removed >= 0 && time - p.Value.Removed > .22).Select(p => p.Key).ToList()) visuals.Remove(key);
            foreach(var key in visuals.Where(p=>p.Value.Removed>=0).OrderByDescending(p=>p.Value.Removed).Skip(Math.Max(0,capacity-rows.Count)).Select(p=>p.Key).ToArray())visuals.Remove(key);
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                if (!visuals.TryGetValue(row.Key, out var v)) visuals[row.Key] = v = new Visual { Row = row, Born = time, Pulse = time, Y = i * RowHeight };
                if ((effects && v.Row.Stacks != row.Stacks) || row.Remaining > v.Row.Remaining + .4) v.Pulse = time;
                v.Row = row; v.Removed = -1;
                v.Y += (i * RowHeight - v.Y) * (float)(1-Math.Exp(-delta/.08));
            }
            int height = Math.Max(1,(int)((28 + (Options.FixedHeight?capacity:Math.Max(rows.Count,visuals.Count)) * RowHeight) * HudScale));
            Size = new Size((int)((BaseWidth+20) * HudScale), height);
            var area = Screen.FromControl(this).WorkingArea;
            if(placement!=null)placement.Apply(Size);
            else if (Bottom > area.Bottom) Top = Math.Max(area.Top, area.Bottom - Height);
            using var frame = Render(visuals.Values.OrderBy(v => v.Y), time, effects, HudScale, Size, hover&&!Options.Locked&&!Options.ClickThrough,Options.ShowCounts,Options.ShowPortraits,placement==null);
            if (!PresentWindow(this,frame,Options.Opacity)) timer.Stop();
        }

        public static Bitmap Render(IEnumerable<Visual> items, double time, bool effects, float scale, Size size, bool controls,bool counts=true,bool portraits=true,bool legacyReset=true)
        {
            var b = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
            using var g = Graphics.FromImage(b);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.ScaleTransform(scale, scale);
            if (controls)
            {
                using var brush = new SolidBrush(Color.FromArgb(205, 12, 16, 24)); g.FillRectangle(brush, 0, 0, BaseWidth, 23);
                DrawLabel(g, (effects ? "COUNTERS" : "INPUTS") + " · drag", 8, Color.Silver, new(9, 0, 146, 23),gameFont:false);
                if(legacyReset){using(var button = new SolidBrush(Color.FromArgb(100,65,75,90))) g.FillRectangle(button,ResetButton);
                DrawLabel(g, "/ key: reset positions", 8, Color.White, ResetButton,gameFont:false);}
                DrawLabel(g, "×", 14, Color.White, new(BaseWidth-28, 0, 24, 23),gameFont:false);
            }
            var ordered=items.ToArray();
            var newest=effects?null:ordered.Where(v=>v.Removed<0).OrderBy(v=>v.Row.Age).FirstOrDefault();
            foreach (var v in ordered)
            {
                double enter = Math.Clamp((time - v.Born) / .18, 0, 1), leave = v.Removed < 0 ? 1 : 1 - Math.Clamp((time - v.Removed) / .22, 0, 1);
                double opacity = enter * leave * (!effects && v!=newest ? .65 : 1);
                if (opacity <= 0) continue;
                float x = (float)((1 - (1 - Math.Pow(1 - enter, 3))) * (effects ? 22 : -22) + (1 - leave) * (effects ? 22 : -22));
                float y = 27 + v.Y;
                var r = new RectangleF(x + 12, y, BaseWidth - 4, 58);
                Color color = effects ? CounterColor(v.Row.Icon) : Color.FromArgb(255,216,89);
                float pulse = (float)Math.Max(0,1-(time-v.Pulse)/.55);
                double glow = effects ? Math.Pow(pulse,1.5)*opacity : 0;
                if(glow>0)
                {
                    Color other=color;
                    if(v.Row.Icon.StartsWith("Disorder:"))other=ElementColor(v.Row.Icon[9..].Split('/')[0]);
                    for(int radius=11;radius>=1;radius--)
                    {
                        var spread=r;spread.Inflate(radius,radius);
                        double alpha=glow*.32*Math.Pow(1-radius/12d,2);
                        using var halo=new LinearGradientBrush(r,Alpha(other,alpha),Alpha(color,alpha),LinearGradientMode.Horizontal);
                        using var path=Theme.Round(spread,10+radius);
                        using var pen=new Pen(halo,2);g.DrawPath(pen,path);
                    }
                }
                using (var p = Theme.Round(r, 10))
                using (var bg = new LinearGradientBrush(r,Color.FromArgb((int)(165*opacity),20,19,21),Color.FromArgb((int)((effects?165:32)*opacity),20,19,21),LinearGradientMode.Horizontal)) g.FillPath(bg,p);
                if(glow>0)
                {
                    Color other=v.Row.Icon.StartsWith("Disorder:")?ElementColor(v.Row.Icon[9..].Split('/')[0]):color;
                    using var outline=new LinearGradientBrush(r,Alpha(other,glow*.95),Alpha(color,glow*.95),LinearGradientMode.Horizontal);
                    using var pen=new Pen(outline,1.6f);using var path=Theme.Round(r,10);g.DrawPath(pen,path);
                }
                var portrait = Portraits.For(v.Row.Agent);
                if (portraits && portrait != null)
                {
                    using var attrs = new ImageAttributes(); attrs.SetColorMatrix(new ColorMatrix { Matrix33 = (float)opacity });
                    var clip = g.Save();
                    using var shape = new GraphicsPath();
                    if (effects) shape.AddEllipse(r.X+12,r.Y+7,44,44); else shape.AddRectangle(new RectangleF(r.X+12,r.Y+7,44,44));
                    g.SetClip(shape);
                    g.DrawImage(portrait, Rectangle.Round(new(r.X + 12, r.Y + 7, 44, 44)), 0, 0, portrait.Width, portrait.Height, GraphicsUnit.Pixel, attrs);
                    g.Restore(clip);
                    if(effects) { using var border=new Pen(Alpha(Color.FromArgb(35,31,35),opacity),3);g.DrawEllipse(border,r.X+12,r.Y+7,44,44); }
                }
                else if (effects && v.Row.Icon.Length > 0) DrawInput(g,v.Row.Icon,new(r.X+12,r.Y+7,44,44),Alpha(color,opacity));
                if (!effects && v.Row.Icon.Length > 0) DrawInput(g,v.Row.Icon,new(r.X+68,r.Y+3,52,52),Alpha(color,opacity));
                if (!effects && (v.Row.Held || v.Row.Icon == "Hold")) DrawLabel(g,"Hold",16.5f,Alpha(Color.FromArgb(243,232,70),opacity),new(r.X+294,r.Y,87,58),true);
                string badge = counts && effects && v.Row.Stacks.HasValue ? "×" + v.Row.Stacks : "";
                float textX = effects ? 66 : 130;
                var labelBox=new RectangleF(r.X+textX,r.Y,effects?230:((v.Row.Held||v.Row.Icon=="Hold")?166:254),58);
                if(effects)DrawCounterLabel(g,v.Row.Label,Alpha(color,opacity),labelBox);
                else DrawLabel(g,v.Row.Label,16.5f,Alpha(Color.White,opacity),labelBox);
                DrawLabel(g, badge, 20f + pulse*3, Alpha(color, opacity), new(r.X + 304, r.Y, 70, 58), true);
            }
            return b;
        }
        static Color ElementColor(string element)=>element switch {
            "Physical"=>Color.FromArgb(235,225,185), "Fire"=>Color.FromArgb(255,130,53),
            "Ice" or "Frost"=>Color.FromArgb(135,235,245), "Electric"=>Color.FromArgb(112,159,255),
            "Ether"=>Color.FromArgb(199,134,255), _=>Color.FromArgb(108,202,255) };
        static Color CounterColor(string icon)
        {
            if(icon=="Luminize" || icon.StartsWith("Luminize:"))return Color.FromArgb(255,158,219);
            if(icon.StartsWith("Vortex:") || icon.StartsWith("Abloom:"))return ElementColor(icon[(icon.IndexOf(':')+1)..]);
            if(icon.StartsWith("Disorder:"))return ElementColor(icon[9..].Split('/').Last());
            return icon switch {
                "Burn"=>ElementColor("Fire"), "Shock"=>ElementColor("Electric"),
                "Polarity"=>Color.FromArgb(206,184,255), "Corruption"=>ElementColor("Ether"), "Abloom" or "Luminize"=>Color.Silver,
                "Assault"=>ElementColor("Physical"), "Shatter" or "Frostburn"=>ElementColor("Ice"),
                _=>Color.FromArgb(108,202,255) };
        }
        static Color Alpha(Color c, double a) => Color.FromArgb((int)Math.Clamp(a * 255, 0, 255), c);
        static Font counterFont;static readonly Dictionary<(string,int),(int cut,float size)> counterLayouts=new();
        static void DrawCounterLabel(Graphics g,string text,Color color,RectangleF box)
        {
            // Runs for every row on every frame: measure each label once per width, not per frame.
            var key=(text,(int)box.Width);
            if(!counterLayouts.TryGetValue(key,out var layout)){
                counterFont??=new Font(OverlayFont.Family,22,FontStyle.Regular,GraphicsUnit.Pixel);
                float Width(string s)=>g.MeasureString(s.ToUpperInvariant(),counterFont,PointF.Empty,StringFormat.GenericTypographic).Width;
                if(Width(text)<=box.Width-4)layout=(-1,16.5f);
                else{
                    int found=-1;float best=float.MaxValue;
                    for(int i=1;i<text.Length-1;i++)if(char.IsWhiteSpace(text[i])){
                        float width=Math.Max(Width(text[..i]),Width(text[(i+1)..]));if(width<best){best=width;found=i;}
                    }
                    layout=found<0?(-1,11.5f):(found,Math.Clamp(16.5f*(box.Width-4)/best,11.5f,16.5f));
                }
                if(counterLayouts.Count>512)counterLayouts.Clear();counterLayouts[key]=layout;
            }
            if(layout.cut<0){DrawLabel(g,text,layout.size,color,box);return;}
            int cut=layout.cut;float size=layout.size;
            DrawLabel(g,text[..cut],size,color,new(box.X,box.Y,box.Width,box.Height/2));
            DrawLabel(g,text[(cut+1)..],size,color,new(box.X,box.Y+box.Height/2,box.Width,box.Height/2));
        }
        static void DrawInput(Graphics g, string kind, RectangleF box, Color color)
        {
            var image = HudIcons.For(kind);
            bool disorder = kind.StartsWith("Disorder:");
            if (image == null && !disorder) return;
            if(disorder)
            {
                var elements=kind[9..].Split('/');
                string first=elements.ElementAtOrDefault(0),second=elements.ElementAtOrDefault(1);
                DrawBadgeLayer(g,"DisorderFrame",box,color);
                var saved=g.Save();g.SetClip(new RectangleF(box.X,box.Y,box.Width/2,box.Height),CombineMode.Intersect);
                DrawBadgeLayer(g,"DisorderAccents",box,color,PairAccent(first));g.Restore(saved);
                saved=g.Save();g.SetClip(new RectangleF(box.X+box.Width/2,box.Y,box.Width/2,box.Height),CombineMode.Intersect);
                DrawBadgeLayer(g,"DisorderAccents",box,color,PairAccent(second));g.Restore(saved);
                DrawElement(g,first,new(box.X+box.Width*5/64,box.Y+box.Height*19/64,box.Width*26/64,box.Height*26/64),color);
                DrawElement(g,second,new(box.X+box.Width*33/64,box.Y+box.Height*19/64,box.Width*26/64,box.Height*26/64),color);
                DrawBadgeLayer(g,"DisorderDivider",box,color);
                return;
            }
            using var disk = new SolidBrush(Alpha(Color.FromArgb(22,20,26),color.A/255f));
            g.FillEllipse(disk,box);
            using var ring = new Pen(Alpha(Color.FromArgb(68,63,72),color.A/255f),1.5f);
            g.DrawEllipse(ring,box);
            box.Inflate(-3,-3);
            using var attrs = new ImageAttributes();
            attrs.SetColorMatrix(new ColorMatrix { Matrix33 = color.A / 255f });
            g.DrawImage(image, Rectangle.Round(box), 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, attrs);
        }
        static Color PairAccent(string element)=>element switch {
            "Physical"=>Color.FromArgb(233,187,75),"Ether"=>Color.FromArgb(189,148,236),_=>ElementColor(element) };
        static void DrawBadgeLayer(Graphics g,string asset,RectangleF box,Color opacity,Color? tint=null)
        {
            var image=HudIcons.For(asset);if(image==null)return;
            using var attrs=new ImageAttributes();var matrix=new ColorMatrix{Matrix33=opacity.A/255f};
            if(tint is {} c)
            {
                matrix.Matrix00=matrix.Matrix11=matrix.Matrix22=0;
                matrix.Matrix40=c.R/255f;matrix.Matrix41=c.G/255f;matrix.Matrix42=c.B/255f;
            }
            attrs.SetColorMatrix(matrix);
            g.DrawImage(image,Rectangle.Round(box),0,0,image.Width,image.Height,GraphicsUnit.Pixel,attrs);
        }
        static void DrawElement(Graphics g,string element,RectangleF box,Color color)
        {
            var image=HudIcons.For(element ?? "");
            if(image==null) { DrawLabel(g,"?",box.Height*.55f,Alpha(Color.Silver,color.A/255f),box);return; }
            float fit=Math.Min(box.Width/image.Width,box.Height/image.Height);
            box=new(box.X+(box.Width-image.Width*fit)/2,box.Y+(box.Height-image.Height*fit)/2,image.Width*fit,image.Height*fit);
            using var attrs=new ImageAttributes();attrs.SetColorMatrix(new ColorMatrix { Matrix33=color.A/255f });
            g.DrawImage(image,Rectangle.Round(box),0,0,image.Width,image.Height,GraphicsUnit.Pixel,attrs);
        }
        internal static void DrawLabel(Graphics g, string s, float pt, Color c, RectangleF r, bool right = false,bool gameFont=true)
        {
            if(string.IsNullOrEmpty(s))return;
            using var brush = new SolidBrush(c);
            using var fmt = gameFont ? StringFormat.GenericTypographic : new StringFormat();
            fmt.Alignment=right?StringAlignment.Far:StringAlignment.Near;fmt.LineAlignment=StringAlignment.Center;
            fmt.Trimming=StringTrimming.EllipsisCharacter;fmt.FormatFlags|=StringFormatFlags.NoWrap;
            if(!gameFont)
            {
                using var font=new Font("Segoe UI",pt*4f/3f,FontStyle.Bold,GraphicsUnit.Pixel);
                g.DrawString(s,font,brush,r,fmt);return;
            }
            using var path=new GraphicsPath();
            path.AddString(s.ToUpperInvariant(),OverlayFont.Family,(int)FontStyle.Regular,pt*4f/3f,r,fmt);
            using var slant=new Matrix(1,0,-.16f,1,.16f*(r.Y+r.Height/2),0);
            path.Transform(slant);
            using var edge=new Pen(Color.FromArgb((int)(c.A*.95),0,0,0),2.4f){LineJoin=LineJoin.Round};
            g.DrawPath(edge,path);g.FillPath(brush,path);
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (!dragging) hover = false; }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if(Options.Locked||Options.ClickThrough)return;
            if (placement==null && e.Button == MouseButtons.Left && ResetButton.Contains(e.X / HudScale, e.Y / HudScale))
            { dragging=false; Capture=false; ResetRequested?.Invoke(); return; }
            if (e.Button == MouseButtons.Right || e.Y < 24 * HudScale && e.X > (BaseWidth-30) * HudScale) { Close(); return; }
            if (e.Button == MouseButtons.Left) { dragging = true; drag = e.Location; Capture = true; }
        }
        protected override void OnMouseMove(MouseEventArgs e) { if (dragging) {var point=new Point(Location.X+e.X-drag.X,Location.Y+e.Y-drag.Y);if(placement!=null)placement.Drag(point);else Location=point;} }
        protected override void OnMouseUp(MouseEventArgs e) {bool save=dragging;dragging=false;Capture=false;if(save)placement?.Save();}
        protected override void OnMouseCaptureChanged(EventArgs e){if(!Capture&&dragging){dragging=false;placement?.Save();}base.OnMouseCaptureChanged(e);}

        [StructLayout(LayoutKind.Sequential)] struct P { public int X, Y; public P(int x, int y) { X = x; Y = y; } }
        [StructLayout(LayoutKind.Sequential)] struct SZ { public int W, H; public SZ(int w, int h) { W = w; H = h; } }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] struct Blend { public byte Op, Flags, Alpha, Format; }
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("user32.dll", SetLastError = true)] static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr screen, ref P dst, ref SZ size, IntPtr source, ref P origin, int key, ref Blend blend, int flags);
        bool Present(Bitmap b)=>PresentWindow(this,b);
        internal static bool PresentWindow(Form window,Bitmap b,double opacity=1)
        {
            var screen = GetDC(IntPtr.Zero); var mem = CreateCompatibleDC(screen); var bitmap = b.GetHbitmap(Color.FromArgb(0)); var old = SelectObject(mem, bitmap);
            try
            {
                var dst = new P(window.Left, window.Top); var origin = new P(0, 0); var sz = new SZ(b.Width, b.Height);
                var blend = new Blend { Alpha = (byte)Math.Clamp((int)(255*opacity),0,255), Format = 1 };
                return UpdateLayeredWindow(window.Handle, screen, ref dst, ref sz, mem, ref origin, 0, ref blend, 2);
            }
            finally { SelectObject(mem, old); DeleteObject(bitmap); DeleteDC(mem); ReleaseDC(IntPtr.Zero, screen); }
        }
        public bool NativeSmoke()
        {
            Location = new Point(-30000, -30000); Size = new Size(400, 100);
            using var b = Render(new[] { new Visual { Born = 0, Row = new("test", "", "Layered HUD check", 3, 12, 20, 1) } }, 1, true, 1, Size, false);
            bool clicked=false;
            ResetRequested += () => clicked=true;
            OnMouseDown(new MouseEventArgs(MouseButtons.Left,1,(int)((ResetButton.X+10)*HudScale),(int)(10*HudScale),0));
            if(!clicked) throw new InvalidOperationException("Reset label click did not invoke callback");
            return Present(b); // Creates a hidden HWND; never shows or activates a window.
        }
    }

    // Deterministic visual fixture; never loads a save or modifies the game.
    public static void Preview(string path)
    {
        var rows = new[] {
            new Visual { Row = new("one", "Remielle", "Entry Skill", 3, null, null, 0,"Switch"), Born = 0, Pulse=.98, Y = 0 },
            new Visual { Row = new("two", "", "Burn", 19, null, null, 0,"Burn"), Born = 0, Pulse=.98, Y = 68 },
            new Visual { Row = new("three", "", "Polarity Disorder", 3, null, null, 0,"Polarity"), Born = 0, Y = 136 },
            new Visual { Row = new("pair", "", "Disorder", 5, null, null, 0,"Disorder:Physical/Ether"), Born = 0, Y = 204 }
        };
        using var b = HudPanel.Render(rows, 1, true, 1f, new Size(410, 310), false); b.Save(path);
        var inputs = new[] {
            new Visual { Row = new("a", "Remielle", "Entry Skill", null, null, null, 0,"Switch"),Born=0,Y=0 },
            new Visual { Row = new("b", "Miyabi", "Basic Attack", null, null, null, 0,"Hold"),Born=0,Y=68 },
            new Visual { Row = new("c", "Phoenix", "EX Special", null, null, null, 0,"EX"),Born=0,Y=136 },
            new Visual { Row = new("d", "Remielle", "Ultimate", null, null, null, 0,"Ultimate"),Born=0,Y=204 }
        };
        using var left=HudPanel.Render(inputs,1,false,1f,new Size(410,310),false);
        left.Save(Path.Combine(Path.GetDirectoryName(path)!,Path.GetFileNameWithoutExtension(path)+"-inputs.png"));
    }
    public static void NativeSmoke(string path)
    {
        if(OverlayFont.Family.Name!="Impact")throw new Exception("Embedded Impact font failed to load");
        if(HudIcons.For("Polarity") is not {Width:256,Height:256})throw new Exception("Embedded Polarity badge missing");
        using var p = new HudPanel(() => new(), true);
        if (!p.NativeSmoke()) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        File.WriteAllText(path, "PASS: reset label mouse hit invokes callback; hidden layered HWND, premultiplied-alpha bitmap, UpdateLayeredWindow and GDI cleanup; no game/app window opened.");
    }
}
