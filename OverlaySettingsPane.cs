using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace LiveMeter;

// Overlay customization. A rail on the left picks the module; the page shows only the settings
// that apply to it, grouped into cards. Changes reach the open overlays at once; number fields
// are written to disk a moment after the last change instead of on every spinner tick.
sealed class OverlaySettingsPane : Form
{
    internal static readonly (OverlayModule Module,string Name,string Group,string About)[] Pages={
        (OverlayModule.Actions,"Action history","OVERLAY V2","Your recent inputs, newest first."),
        (OverlayModule.Skills,"Skill counters","OVERLAY V2","How often each agent's key moves land."),
        (OverlayModule.Procs,"Anomaly procs","OVERLAY V2","Anomaly and disorder triggers in the fight."),
        (OverlayModule.Buffs,"Disc buffs","BUFF OVERLAY","Disc set uptime for each agent."),
        (OverlayModule.Summary,"Team summary","BUFF OVERLAY","Team DPS and total damage."),
    };
    readonly OverlayPreferences prefs;
    readonly Func<Engine> engine;
    readonly float s;
    readonly ModuleRail rail;
    readonly PageHeader header;
    readonly MeshPanel body=new(GuiTheme.Bg){Dock=DockStyle.Fill,AutoScroll=true};
    readonly List<Card> cards=new();
    readonly List<Action> loaders=new();
    readonly TextLabel status=new(GuiTheme.Surface){Px=13,Ink=GuiTheme.Dim};
    readonly System.Windows.Forms.Timer saveTimer=new(){Interval=300};
    readonly GuiDialogButton reset;
    // Names below are read by tests/OverlayCustomizationChecks.
    readonly NumericUpDown rows;
    readonly CheckedListBox content;
    readonly ComboBox agentPick,skillPick;
    readonly GuiDialogButton addSkill,rename,originalName;
    readonly TextBox rowName;
    readonly List<string> contentKeys=new();
    sealed record AgentChoice(int Id,string Name){public override string ToString()=>Name;}
    sealed record SkillChoice(string Key,string Name){public override string ToString()=>Name;}
    OverlayModule current=OverlayModule.Actions;
    bool loading;
    OverlayOptions O=>prefs[current];
    bool Linked=>IsLinked(prefs,current);
    internal static bool IsLinked(OverlayPreferences p,OverlayModule m)=>(m==OverlayModule.Procs&&!p.SplitEffects)||(m==OverlayModule.Summary&&!p.SplitBuffs);
    bool Is(params OverlayModule[] modules)=>modules.Contains(current);
    int P(float v)=>(int)Math.Round(v*s);

    public OverlaySettingsPane(OverlayPreferences prefs,Func<Engine> engine,float scale=0)
    {
        this.prefs=prefs;this.engine=engine;s=scale>0?scale:DeviceDpi/96f;
        Text="Overlay settings";StartPosition=FormStartPosition.CenterParent;ShowInTaskbar=false;
        FormBorderStyle=FormBorderStyle.Sizable;MinimizeBox=false;MaximizeBox=false;AutoScaleMode=AutoScaleMode.None;
        Font=new Font("Segoe UI",14*s,GraphicsUnit.Pixel);BackColor=GuiTheme.Bg;ForeColor=GuiTheme.Text;
        ClientSize=new(P(940),P(780));MinimumSize=SizeFromClientSize(new(P(760),P(520)));KeyPreview=true;

        rail=new ModuleRail(prefs,s){Dock=DockStyle.Left,Width=P(236)};rail.Selected+=SelectModule;
        header=new PageHeader(s){Dock=DockStyle.Top,Height=P(92)};
        var footer=new MeshPanel(GuiTheme.Surface){Dock=DockStyle.Bottom,Height=P(68),TopLine=true};
        reset=new GuiDialogButton("Reset to default",DeviceDpi,false);var done=new GuiDialogButton("Done",DeviceDpi,true){DialogResult=DialogResult.OK};
        footer.Controls.AddRange(new Control[]{status,reset,done});
        footer.Resize+=(_,_)=>{int h=P(38),y=(footer.Height-h)/2;done.SetBounds(footer.Width-P(24)-P(120),y,P(120),h);reset.SetBounds(done.Left-P(12)-P(172),y,P(172),h);status.SetBounds(P(24),y,Math.Max(0,reset.Left-P(40)),h);};
        var page=new MeshPanel(GuiTheme.Bg){Dock=DockStyle.Fill};
        page.Controls.Add(body);page.Controls.Add(header);page.Controls.Add(footer);
        Controls.Add(page);Controls.Add(rail);
        AcceptButton=done;CancelButton=done;
        reset.Click+=(_,_)=>ResetModule();
        saveTimer.Tick+=(_,_)=>Flush();
        FormClosing+=(_,_)=>Flush();
        body.Resize+=(_,_)=>ArrangeCards();body.Scroll+=(_,_)=>body.Invalidate(true);body.MouseWheel+=(_,_)=>body.Invalidate(true);

        // ---- Visibility
        var visibility=AddCard("VISIBILITY");
        visibility.Wide(Switch(()=>current switch{
                OverlayModule.Actions=>"Show action history",OverlayModule.Skills=>"Show skill counters",
                OverlayModule.Procs=>Linked?"Show procs under the skill counters":"Show anomaly procs",
                OverlayModule.Buffs=>"Show disc buffs",_=>Linked?"Show team summary in the buff window":"Show team summary"},
            ()=>O.Enabled,v=>O.Enabled=v),34);
        visibility.Wide(Switch(()=>"Anomaly procs get their own window",()=>prefs.SplitEffects,v=>prefs.SplitEffects=v),34,()=>Is(OverlayModule.Skills,OverlayModule.Procs));
        visibility.Wide(Switch(()=>"Team summary gets its own window",()=>prefs.SplitBuffs,v=>prefs.SplitBuffs=v),34,()=>Is(OverlayModule.Buffs,OverlayModule.Summary));
        visibility.Hint(()=>current==OverlayModule.Procs?"Placement, size and look follow the skill counters window. Give procs their own window to set them separately."
            :"Placement, size and look follow the disc buffs window. Give the summary its own window to set it separately.",()=>Linked);
        visibility.Wide(Switch(()=>"Lock position",()=>O.Locked,v=>O.Locked=v),34,()=>!Linked);
        visibility.Wide(Switch(()=>"Click through to the game",()=>O.ClickThrough,v=>O.ClickThrough=v),34,()=>!Linked);
        visibility.Hint(()=>"A locked or click-through overlay ignores the mouse. Close it with the sidebar switch.",()=>!Linked&&(O.Locked||O.ClickThrough));

        // ---- Position
        var position=AddCard("POSITION",()=>!Linked);
        var display=Combo();display.Items.Add("Same monitor as LiveMeter");foreach(var screen in Screen.AllScreens)display.Items.Add($"{Pretty(screen)}  ·  {screen.Bounds.Width} × {screen.Bounds.Height}");
        loaders.Add(()=>display.SelectedIndex=Math.Max(0,Array.FindIndex(Screen.AllScreens,x=>x.DeviceName==O.Screen)+1));
        display.SelectedIndexChanged+=(_,_)=>{if(loading)return;O.Screen=display.SelectedIndex>0?Screen.AllScreens[display.SelectedIndex-1].DeviceName:"";O.Positioned=true;Changed(true);};
        position.Row("Monitor",display,300);
        var align=Combo();align.Items.AddRange(new object[]{"Left edge","Center","Right edge"});
        loaders.Add(()=>align.SelectedIndex=O.Align=="Center"?1:O.Align=="Right"?2:0);
        align.SelectedIndexChanged+=(_,_)=>{if(loading)return;O.Align=align.SelectedIndex==1?"Center":align.SelectedIndex==2?"Right":"Left";O.Positioned=true;Changed(true);};
        position.Row("Anchored by its",align,300);
        position.Row("Across the screen (%)",Number(0,100,1,()=>(decimal)(O.X*100),v=>{O.X=(double)v/100;O.Positioned=true;}),120);
        position.Row("Down the screen (%)",Number(0,100,1,()=>(decimal)(O.Y*100),v=>{O.Y=(double)v/100;O.Positioned=true;}),120);
        position.Wide(Switch(()=>"Grow upward from the anchor",()=>O.GrowUp,v=>{O.GrowUp=v;O.Positioned=true;}),34);
        position.Hint(()=>"Dragging an overlay updates these values. The anchor stays put while rows come and go.");

        // ---- Size and layout
        var layout=AddCard("SIZE AND LAYOUT",()=>!Linked);
        layout.Row("Size (%)",Number(50,200,0,()=>(decimal)(O.Scale*100),v=>O.Scale=(double)v/100),120);
        layout.Row("Opacity (%)",Number(20,100,0,()=>(decimal)(O.Opacity*100),v=>O.Opacity=(double)v/100),120);
        rows=Number(0,20,0,()=>O.MaxRows,v=>O.MaxRows=(int)v);
        layout.Row("Row limit (0 = no limit)",rows,120,()=>current!=OverlayModule.Summary);
        layout.Row("Keep inputs for (seconds)",Number(1,30,1,()=>(decimal)O.HistorySeconds,v=>O.HistorySeconds=(double)v),120,()=>current==OverlayModule.Actions);
        layout.Row("Columns",Number(1,2,0,()=>O.Columns,v=>O.Columns=(int)v),120,()=>current==OverlayModule.Buffs);
        layout.Wide(Switch(()=>"Keep a fixed height (steady OBS capture)",()=>O.FixedHeight,v=>O.FixedHeight=v),34,()=>current!=OverlayModule.Summary);
        layout.Wide(Switch(()=>"Most recently used first",()=>O.MostRecentFirst,v=>O.MostRecentFirst=v),34,()=>Is(OverlayModule.Skills,OverlayModule.Procs));

        // ---- Display
        var look=AddCard("DISPLAY",()=>!Linked&&current!=OverlayModule.Summary);
        look.Wide(Switch(()=>"Show counts and stacks",()=>O.ShowCounts,v=>O.ShowCounts=v),34,()=>current!=OverlayModule.Actions);
        look.Wide(Switch(()=>"Show character portraits",()=>O.ShowPortraits,v=>O.ShowPortraits=v),34);
        look.Wide(Switch(()=>"Only show buffs that are active",()=>O.ActiveOnly,v=>O.ActiveOnly=v),34,()=>current==OverlayModule.Buffs);

        // ---- Content
        var list=AddCard("CONTENT",()=>current!=OverlayModule.Summary);
        agentPick=Combo();agentPick.Items.Add(new AgentChoice(0,"All agents"));
        foreach(var a in OverlayCatalog.Agents.Values.OrderBy(a=>a.Name))agentPick.Items.Add(new AgentChoice(a.Id,a.Name));agentPick.SelectedIndex=0;
        agentPick.SelectedIndexChanged+=(_,_)=>{if(!loading)ShowPage();};
        list.Row("Agent",agentPick,300,()=>current==OverlayModule.Skills);
        skillPick=Combo();addSkill=Button("Add");
        list.Row("Add a skill",skillPick,220,()=>current==OverlayModule.Skills&&Filter>0,addSkill,80);
        list.Hint(()=>Filter==0?"Pick an agent to add any of their skills as an extra counter.":"Recommended counters follow your team. Added skills always stay listed.",()=>current==OverlayModule.Skills);
        content=new CheckedListBox{CheckOnClick=true,BorderStyle=BorderStyle.None,IntegralHeight=false,BackColor=GuiTheme.Field,ForeColor=GuiTheme.Text};
        list.Hint(()=>current switch{OverlayModule.Procs=>"Untick a proc to hide it.",OverlayModule.Buffs=>"Untick an agent or a buff to hide it. Buffs are listed once a fight has data.",_=>"Untick a row to hide it from the overlay."});
        list.Wide(content,240);
        rowName=new TextBox{MaxLength=80,BorderStyle=BorderStyle.FixedSingle,BackColor=GuiTheme.Field,ForeColor=GuiTheme.Text};
        rename=Button("Rename");originalName=Button("Reset");
        list.Row("Name of selected row",rowName,160,()=>current==OverlayModule.Skills,rename,96,originalName,80);

        content.ItemCheck+=(_,e)=>{if(loading)return;string key=contentKeys[e.Index];if(e.NewValue==CheckState.Checked)O.Hidden.Remove(key);else{O.Hidden.Add(key);O.Added.Remove(key);}Persist();};
        content.SelectedIndexChanged+=(_,_)=>{int i=content.SelectedIndex;rowName.Text=i<0||current!=OverlayModule.Skills?"":O.Labels.GetValueOrDefault(contentKeys[i],OverlayCatalog.AvailableCounters.TryGetValue(contentKeys[i],out var m)?m.Label:content.Items[i].ToString());};
        addSkill.Click+=(_,_)=>{if(current!=OverlayModule.Skills||skillPick.SelectedItem is not SkillChoice choice)return;O.Added.Add(choice.Key);O.Hidden.Remove(choice.Key);Persist();ShowPage();content.SelectedIndex=contentKeys.IndexOf(choice.Key);};
        rename.Click+=(_,_)=>Rename(false);originalName.Click+=(_,_)=>Rename(true);
        rowName.KeyDown+=(_,e)=>{if(e.KeyCode==Keys.Enter){Rename(false);e.SuppressKeyPress=true;}};

        foreach(var card in cards)body.Controls.Add(card);
        HandleCreated+=(_,_)=>{int on=1,caption=GuiTheme.Bg.R|GuiTheme.Bg.G<<8|GuiTheme.Bg.B<<16;DwmSetWindowAttribute(Handle,20,ref on,4);DwmSetWindowAttribute(Handle,35,ref caption,4);};
        SelectModule(OverlayModule.Actions);
    }
    int Filter=>(agentPick.SelectedItem as AgentChoice)?.Id??0;
    static string Pretty(Screen screen)=>(screen.Primary?"Main display":screen.DeviceName.TrimStart('\\','.'));

    internal void SelectModule(OverlayModule module){Flush();current=module;rail.Current=module;ShowPage();body.AutoScrollPosition=Point.Empty;}

    void ShowPage()
    {
        loading=true;
        var page=Pages.First(p=>p.Module==current);header.Title=page.Name;header.About=page.About;header.Invalidate();
        reset.Text="Reset "+page.Name.ToLowerInvariant();
        foreach(var load in loaders)load();
        FillContent();
        status.Text=prefs.Error.Length>0?prefs.Error:"Changes apply right away.";
        loading=false;
        ArrangeCards();rail.Invalidate();
    }
    void FillContent()
    {
        contentKeys.Clear();content.BeginUpdate();content.Items.Clear();
        void Add(string key,string label){contentKeys.Add(key);content.Items.Add(label,!O.Hidden.Contains(key));}
        if(current is OverlayModule.Actions or OverlayModule.Buffs)
            foreach(var agent in OverlayCatalog.Agents.Values.OrderBy(a=>a.Name))Add("agent:"+agent.Name,agent.Name);
        if(current==OverlayModule.Skills){
            int filter=Filter;
            foreach(var agent in OverlayCatalog.Agents.Values.Where(a=>filter==0||a.Id==filter).OrderBy(a=>a.Name)){
                foreach(var move in agent.Major)Add(move.Key,agent.Name+"  ·  "+O.Labels.GetValueOrDefault(move.Key,move.Label));
                foreach(var key in O.Added.Where(k=>!agent.Major.Any(m=>m.Key==k)&&OverlayCatalog.AvailableCounters.TryGetValue(k,out var move)&&move.Ids[0]/1000==agent.Id))
                    Add(key,agent.Name+"  ·  "+O.Labels.GetValueOrDefault(key,OverlayCatalog.AvailableCounters[key].Label)+"  (added)");
            }
            skillPick.Items.Clear();
            foreach(var m in OverlayCatalog.AvailableCounters.Values.Where(m=>filter>0&&m.Ids[0]/1000==filter).OrderBy(m=>m.Name))skillPick.Items.Add(new SkillChoice(m.Key,m.Name));
            if(skillPick.Items.Count>0)skillPick.SelectedIndex=0;
        }
        // Common labels are listed even before a fight so the page is useful when idle.
        if(current==OverlayModule.Procs)
            foreach(var name in new[]{"Burn","Shock","Shatter","Assault","Corruption","Disorder","Polarity Disorder","Vortex","Abloom","Luminize","Frostburn"})Add("proc:"+name,name);
        if(current==OverlayModule.Buffs)
            foreach(var b in engine().SetUptimes().DistinctBy(b=>b.Agent+":"+b.Set+":"+b.Part))Add(b.Agent+":"+b.Set+":"+b.Part,b.Agent+"  ·  "+b.Set+"  ·  "+b.Part);
        content.EndUpdate();rowName.Text="";
    }
    void ArrangeCards()
    {
        if(body.ClientSize.Width<=0)return;
        body.SuspendLayout();
        // A second pass absorbs the vertical scrollbar appearing or disappearing.
        for(int pass=0;pass<2;pass++){
            int pad=P(24),gap=P(16),y=P(4),width=Math.Max(P(360),body.ClientSize.Width-pad*2);
            foreach(var card in cards){
                card.Visible=card.Arrange(width,out int height);
                if(!card.Visible)continue;
                card.SetBounds(pad,y+body.AutoScrollPosition.Y,width,height);y+=height+gap;
            }
            body.AutoScrollMinSize=new Size(0,y+P(8));
        }
        body.ResumeLayout();body.Invalidate(true);
    }
    void Changed(bool now)
    {
        if(loading)return;
        rail.Invalidate();
        if(now){Persist();ShowPage();return;}
        status.Text="Saving…";saveTimer.Stop();saveTimer.Start();
    }
    void Persist(){saveTimer.Stop();prefs.Save();status.Text=prefs.Error.Length>0?prefs.Error:"Saved.";rail.Invalidate();}
    internal void Flush(){if(saveTimer.Enabled)Persist();}
    void ResetModule()
    {
        saveTimer.Stop();prefs.Reset(current);
        // Defaults are unplaced; give them the legacy spot so the fields show real values.
        OverlayWindowState.PlaceUnpositioned(prefs,Screen.FromControl(Owner??this).Bounds);prefs.Save();
        ShowPage();status.Text=prefs.Error.Length>0?prefs.Error:Pages.First(p=>p.Module==current).Name+" is back to its default.";
    }
    void Rename(bool original)
    {
        if(current!=OverlayModule.Skills||content.SelectedIndex<0)return;
        string key=contentKeys[content.SelectedIndex];
        if(original||string.IsNullOrWhiteSpace(rowName.Text))O.Labels.Remove(key);else O.Labels[key]=rowName.Text.Trim();
        Persist();ShowPage();content.SelectedIndex=contentKeys.IndexOf(key);
    }

    Card AddCard(string title,Func<bool> show=null){var card=new Card(title,s){Applies=show??(()=>true)};cards.Add(card);return card;}
    GuiSwitch Switch(Func<string> text,Func<bool> get,Action<bool> set)
    {
        var sw=new GuiSwitch(text()){GuiBackColor=GuiTheme.Surface,DimWhenOff=false};
        loaders.Add(()=>{sw.Text=text();sw.Checked=get();sw.Invalidate();});
        sw.Toggled+=()=>{if(loading)return;sw.Checked=!sw.Checked;sw.Invalidate();set(sw.Checked);Persist();ShowPage();};
        return sw;
    }
    NumericUpDown Number(int min,int max,int decimals,Func<decimal> get,Action<decimal> set)
    {
        var n=new NumericUpDown{Minimum=min,Maximum=max,DecimalPlaces=decimals,Increment=decimals>0?.5m:1,BorderStyle=BorderStyle.FixedSingle,BackColor=GuiTheme.Field,ForeColor=GuiTheme.Text,TextAlign=HorizontalAlignment.Right};
        loaders.Add(()=>n.Value=Math.Clamp(Math.Round(get(),decimals),n.Minimum,n.Maximum));
        n.ValueChanged+=(_,_)=>{if(loading)return;set(n.Value);Changed(false);};
        return n;
    }
    ComboBox Combo()
    {
        var c=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,DrawMode=DrawMode.OwnerDrawFixed,FlatStyle=FlatStyle.Flat,BackColor=GuiTheme.Field,ForeColor=GuiTheme.Text,ItemHeight=P(24),MaxDropDownItems=14};
        c.DrawItem+=(_,e)=>{
            bool hot=(e.State&DrawItemState.Selected)!=0&&(e.State&DrawItemState.ComboBoxEdit)==0;
            using var bg=new SolidBrush(hot?GuiTheme.Selected:GuiTheme.Field);e.Graphics.FillRectangle(bg,e.Bounds);
            if(e.Index>=0)TextRenderer.DrawText(e.Graphics,c.Items[e.Index].ToString(),c.Font,Rectangle.Inflate(e.Bounds,-P(6),0),hot?GuiTheme.Accent:GuiTheme.Text,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
        };
        return c;
    }
    GuiDialogButton Button(string text)=>new(text,DeviceDpi,false);
    protected override void Dispose(bool disposing){if(disposing)saveTimer.Dispose();base.Dispose(disposing);}
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd,int attr,ref int value,int size);

    /// <summary>A rounded surface with a small heading and rows that hide when they don't apply.</summary>
    sealed class Card : Panel
    {
        readonly float s;readonly string title;
        readonly List<(Control label,Control field,float width,Func<bool> show,(Control c,float w)[] extras,float height,bool hint)> rows=new();
        public Func<bool> Applies=()=>true;
        int P(float v)=>(int)Math.Round(v*s);
        public Card(string title,float s){this.title=title;this.s=s;DoubleBuffered=true;ResizeRedraw=true;BackColor=GuiTheme.Bg;}
        public void Row(string label,Control field,float width,Func<bool> show=null,params object[] extras)
        {
            var l=new TextLabel(GuiTheme.Surface){Text=label};
            var more=new List<(Control,float)>();for(int i=0;i+1<extras.Length;i+=2)more.Add(((Control)extras[i],Convert.ToSingle(extras[i+1])));
            Controls.Add(l);Controls.Add(field);foreach(var (c,_) in more)Controls.Add(c);
            rows.Add((l,field,width,show,more.ToArray(),34,false));
        }
        public void Wide(Control c,float height,Func<bool> show=null){Controls.Add(c);rows.Add((null,c,0,show,Array.Empty<(Control,float)>(),height,false));}
        public void Hint(Func<string> text,Func<bool> show=null)
        {
            var l=new TextLabel(GuiTheme.Surface){Px=13,Ink=GuiTheme.Dim,Wrap=true,Tag=text};
            Controls.Add(l);rows.Add((null,l,0,show,Array.Empty<(Control,float)>(),0,true));
        }
        public bool Arrange(int width,out int height)
        {
            height=0;
            if(!Applies()){foreach(Control c in Controls)c.Visible=false;return false;}
            int pad=P(20),y=P(44),inner=width-pad*2,labelWidth=(int)(inner*.44),any=0;
            foreach(var r in rows){
                bool on=r.show?.Invoke()??true;
                if(r.label!=null)r.label.Visible=on;r.field.Visible=on;foreach(var (c,_) in r.extras)c.Visible=on;
                if(!on)continue;any++;
                if(r.hint){
                    var l=(TextLabel)r.field;l.Text=((Func<string>)l.Tag)();
                    int h=TextLabel.Lines(l.Text,l.Px,inner/s).Count*P(TextLabel.LineHeight);
                    l.SetBounds(pad,y,inner,h);y+=h+P(10);any--;continue;
                }
                int rowH=P(r.height);
                if(r.label==null){
                    int h=r.field is TextBoxBase or NumericUpDown or ComboBox?r.field.Height:rowH;
                    r.field.SetBounds(pad,y+(rowH-h)/2,inner,r.field is ComboBox?r.field.Height:h);
                }else{
                    r.label.SetBounds(pad,y,labelWidth-P(12),rowH);
                    int extrasWidth=r.extras.Sum(e=>P(e.w)+P(8));
                    int fieldWidth=Math.Max(P(60),Math.Min(P(r.width),inner-labelWidth-extrasWidth));
                    int x=pad+labelWidth;
                    r.field.SetBounds(x,y+(rowH-r.field.Height)/2,fieldWidth,r.field.Height);x+=fieldWidth+P(8);
                    foreach(var (c,w) in r.extras){c.SetBounds(x,y+(rowH-P(32))/2,P(w),P(32));x+=P(w)+P(8);}
                }
                y+=rowH+P(8);
            }
            height=y+P(10);return any>0;
        }
        protected override void OnPaint(PaintEventArgs e)=>GuiRaster.WithSurface(e.Graphics,this,GuiTheme.Bg,g=>{
            GuiRaster.ClearSurface(g,GuiTheme.Bg);g.SmoothingMode=SmoothingMode.AntiAlias;
            GuiTheme.Card(g,new RectangleF(0,0,Width,Height),GuiTheme.Surface,12*s);
            GuiTheme.Label(g,title,11.5f,GuiTheme.Accent,new RectangleF(P(20),P(14),Width-P(40),P(20)),DeviceDpi,true);
        });
    }

    sealed class PageHeader : Control
    {
        readonly float s;public string Title="",About="";
        public PageHeader(float s){this.s=s;DoubleBuffered=true;ResizeRedraw=true;}
        protected override void OnPaint(PaintEventArgs e)=>GuiRaster.WithSurface(e.Graphics,this,GuiTheme.Bg,g=>{
            GuiRaster.ClearSurface(g,GuiTheme.Bg);
            GuiTheme.PointText(g,Title,26,GuiTheme.Text,new PointF(24*s,22*s),DeviceDpi,true);
            GuiTheme.PointText(g,About,14,GuiTheme.Dim,new PointF(24*s,60*s),DeviceDpi);
        });
    }

    /// <summary>The module list: two groups, a highlight on the open page, and each module's current state.</summary>
    sealed class ModuleRail : Control
    {
        readonly OverlayPreferences prefs;readonly float s;OverlayModule current;int hover=-1;
        public event Action<OverlayModule> Selected;
        public OverlayModule Current{get=>current;set{current=value;Invalidate();}}
        public ModuleRail(OverlayPreferences prefs,float s){this.prefs=prefs;this.s=s;DoubleBuffered=true;ResizeRedraw=true;Cursor=Cursors.Hand;TabStop=true;SetStyle(ControlStyles.Selectable,true);}
        IEnumerable<(int index,RectangleF box,string group)> Items()
        {
            float y=96;string group=null;
            for(int i=0;i<Pages.Length;i++){
                string heading=null;if(Pages[i].Group!=group){group=Pages[i].Group;y+=i==0?0:14;heading=group;y+=26;}
                yield return (i,new RectangleF(12*s,y*s,Width-24*s,54*s),heading);y+=58;
            }
        }
        (string text,Color color) State(OverlayModule m)
        {
            var o=prefs[m];
            if(!o.Enabled)return ("Hidden",GuiTheme.Dim);
            if(m==OverlayModule.Procs&&!prefs.SplitEffects)return ("Shown with skill counters",GuiTheme.Dim);
            if(m==OverlayModule.Summary&&!prefs.SplitBuffs)return ("Shown with disc buffs",GuiTheme.Dim);
            return ("Shown",GuiTheme.Good);
        }
        protected override void OnMouseMove(MouseEventArgs e){int next=Items().FirstOrDefault(x=>x.box.Contains(e.Location),(-1,default,null)).index;if(next!=hover){hover=next;Invalidate();}base.OnMouseMove(e);}
        protected override void OnMouseLeave(EventArgs e){hover=-1;Invalidate();base.OnMouseLeave(e);}
        protected override void OnMouseDown(MouseEventArgs e){Focus();foreach(var item in Items())if(item.box.Contains(e.Location))Selected?.Invoke(Pages[item.index].Module);base.OnMouseDown(e);}
        protected override bool IsInputKey(Keys k)=>(k&Keys.KeyCode) is Keys.Up or Keys.Down||base.IsInputKey(k);
        protected override void OnKeyDown(KeyEventArgs e){if(e.KeyCode is Keys.Up or Keys.Down){int i=Array.FindIndex(Pages,p=>p.Module==current);Selected?.Invoke(Pages[Math.Clamp(i+(e.KeyCode==Keys.Down?1:-1),0,Pages.Length-1)].Module);e.Handled=true;}base.OnKeyDown(e);}
        protected override void OnPaint(PaintEventArgs e)=>GuiRaster.WithSurface(e.Graphics,this,GuiTheme.Sidebar,g=>{
            GuiRaster.ClearSurface(g,GuiTheme.Sidebar);g.SmoothingMode=SmoothingMode.AntiAlias;
            GuiLines.Draw(g,new[]{((double)Width/s-1,0d),((double)Width/s-1,(double)Height/s)},GuiTheme.Hairline);
            GuiTheme.PointText(g,"Overlays",22,GuiTheme.Text,new PointF(24*s,24*s),DeviceDpi,true);
            GuiTheme.PointText(g,"Pick a module to customize",13,GuiTheme.Dim,new PointF(24*s,58*s),DeviceDpi);
            foreach(var (index,box,group) in Items()){
                if(group!=null)GuiTheme.Label(g,group,11,GuiTheme.Dim,new RectangleF(24*s,box.Y-24*s,box.Width,20*s),DeviceDpi,true);
                var page=Pages[index];bool on=page.Module==current;
                if(on)GuiTheme.Card(g,box,GuiTheme.Selected,9*s,false);else if(index==hover)GuiTheme.Card(g,box,GuiTheme.Hover,9*s,false);
                if(on)GuiTheme.Fill(g,new RectangleF(box.X,box.Y+box.Height/2-11*s,3*s,22*s),1*s,GuiTheme.Accent);
                GuiTheme.Label(g,page.Name,15,on?GuiTheme.Accent:GuiTheme.Text,new RectangleF(box.X+16*s,box.Y+6*s,box.Width-24*s,24*s),DeviceDpi,on);
                var (text,color)=State(page.Module);
                GuiTheme.Fill(g,new RectangleF(box.X+16*s,box.Y+35*s,6*s,6*s),3*s,color);
                GuiTheme.Label(g,text,12,GuiTheme.Dim,new RectangleF(box.X+28*s,box.Y+28*s,box.Width-36*s,20*s),DeviceDpi);
            }
            GuiTheme.Label(g,"Saved automatically",12,GuiTheme.Dim,new RectangleF(24*s,Height-40*s,Width-48*s,20*s),DeviceDpi);
        });
    }

    /// <summary>A panel that shows the window's glass mesh under the given surface token.</summary>
    sealed class MeshPanel : Panel
    {
        readonly Color token;public bool TopLine;
        public MeshPanel(Color token){this.token=token;DoubleBuffered=true;ResizeRedraw=true;BackColor=token;}
        protected override void OnPaintBackground(PaintEventArgs e)=>GuiRaster.WithSurface(e.Graphics,this,token,g=>{
            GuiRaster.ClearSurface(g,token);
            if(TopLine)GuiLines.Draw(g,new[]{(0d,0d),((double)Width/(DeviceDpi/96f),0d)},GuiTheme.Hairline);
        });
    }

    /// <summary>Text painted on the same glass surface as its card, single line or wrapped.</summary>
    sealed class TextLabel : Control
    {
        public const float LineHeight=19;
        readonly Color token;public float Px=14;public Color Ink=GuiTheme.Text;public bool Wrap;
        public TextLabel(Color token){this.token=token;DoubleBuffered=true;TabStop=false;SetStyle(ControlStyles.ResizeRedraw,true);}
        protected override void OnTextChanged(EventArgs e){Invalidate();base.OnTextChanged(e);}
        public static List<string> Lines(string text,float px,float width)
        {
            var lines=new List<string>();string line="";
            foreach(var word in (text??"").Split(' ',StringSplitOptions.RemoveEmptyEntries)){
                string next=line.Length==0?word:line+" "+word;
                if(line.Length>0&&GuiRaster.AdvanceWidth(next,px)>width){lines.Add(line);line=word;}else line=next;
            }
            if(line.Length>0)lines.Add(line);return lines;
        }
        protected override void OnPaint(PaintEventArgs e)=>GuiRaster.WithSurface(e.Graphics,this,token,g=>{
            GuiRaster.ClearSurface(g,token);float s=DeviceDpi/96f;
            if(!Wrap){GuiTheme.Label(g,Text,Px,Ink,ClientRectangle,DeviceDpi);return;}
            var lines=Lines(Text,Px,Width/s);
            for(int i=0;i<lines.Count;i++)GuiTheme.Label(g,lines[i],Px,Ink,new RectangleF(0,i*LineHeight*s,Width,LineHeight*s),DeviceDpi);
        });
    }
}
