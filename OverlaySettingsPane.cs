namespace LiveMeter;

sealed class OverlaySettingsPane : Form
{
    readonly OverlayPreferences prefs;
    readonly Func<Engine> engine;
    readonly ComboBox module=new(){DropDownStyle=ComboBoxStyle.DropDownList};
    readonly ComboBox display=new(){DropDownStyle=ComboBoxStyle.DropDownList};
    readonly ComboBox align=new(){DropDownStyle=ComboBoxStyle.DropDownList};
    readonly CheckBox splitEffects=new(){Text="Separate skill counters and anomaly procs into independent windows"},splitBuffs=new(){Text="Separate buffs and team summary into independent windows"},recent=new(){Text="Sort counters by most recently used"};
    readonly CheckBox enabled=new(){Text="Show this module"},locked=new(){Text="Lock position"},clickThrough=new(){Text="Click through to the game"},
        upward=new(){Text="Grow upward from the bottom anchor"},fixedHeight=new(){Text="Reserve space for the row limit (stable OBS capture)"},
        counts=new(){Text="Show counts / stacks"},portraits=new(){Text="Show character portraits"},activeOnly=new(){Text="Show active buffs only"};
    readonly NumericUpDown rows=Number(0,20),scale=Number(50,200),opacity=Number(20,100),x=Number(0,100,1),y=Number(0,100,1),history=Number(1,30,1),columns=Number(1,2);
    readonly CheckedListBox content=new(){CheckOnClick=false,BorderStyle=BorderStyle.FixedSingle};
    readonly ComboBox agentPick=new(){DropDownStyle=ComboBoxStyle.DropDownList},skillPick=new(){DropDownStyle=ComboBoxStyle.DropDownList};
    readonly Button addSkill=new(){Text="Add selected skill"},rename=new(){Text="Set row name"},originalName=new(){Text="Use original name"};
    readonly TextBox rowName=new(){MaxLength=80};
    sealed record AgentChoice(int Id,string Name){public override string ToString()=>Name;}
    sealed record SkillChoice(string Key,string Name){public override string ToString()=>Name;}
    readonly Label status=new(){AutoSize=false};
    readonly List<string> contentKeys=new();
    bool loading;
    OverlayModule Current=>(OverlayModule)module.SelectedIndex;
    public OverlaySettingsPane(OverlayPreferences prefs,Func<Engine> engine)
    {
        this.prefs=prefs;this.engine=engine;
        Text="Overlay settings";StartPosition=FormStartPosition.CenterParent;
        FormBorderStyle=FormBorderStyle.Sizable;MinimizeBox=false;MaximizeBox=false;
        AutoScaleMode=AutoScaleMode.Dpi;ClientSize=new(790,850);MinimumSize=new(700,700);
        Font=new Font("Segoe UI",10);BackColor=GuiTheme.Bg;ForeColor=GuiTheme.Text;
        var root=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=4,Padding=new Padding(22)};
        root.RowStyles.Add(new(SizeType.Absolute,48));root.RowStyles.Add(new(SizeType.Absolute,44));root.RowStyles.Add(new(SizeType.Percent,100));root.RowStyles.Add(new(SizeType.Absolute,88));
        root.Controls.Add(new Label{Text="Build your overlay layout",Font=new Font("Segoe UI Semibold",18),Dock=DockStyle.Fill},0,0);
        module.Items.AddRange(new object[]{"Action history · Overlay V2","Skill counters · Overlay V2","Anomaly procs · Overlay V2","Disc buffs · Buff Overlay","Team DPS & damage · Buff Overlay"});module.Dock=DockStyle.Fill;root.Controls.Add(module,0,1);
        var scroll=new Panel{Dock=DockStyle.Fill,AutoScroll=true,Padding=new Padding(0,12,0,0)};
        var form=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=2,Padding=new Padding(0,0,12,0)};
        form.ColumnStyles.Add(new(SizeType.Percent,38));form.ColumnStyles.Add(new(SizeType.Percent,62));scroll.Controls.Add(form);root.Controls.Add(scroll,0,2);
        void Full(Control c,int height=34){int row=form.RowCount++;form.RowStyles.Add(new(SizeType.Absolute,height));c.Dock=DockStyle.Fill;form.Controls.Add(c,0,row);form.SetColumnSpan(c,2);}
        void Field(string text,Control c){int row=form.RowCount++;form.RowStyles.Add(new(SizeType.Absolute,38));form.Controls.Add(new Label{Text=text,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft},0,row);c.Dock=DockStyle.Fill;form.Controls.Add(c,1,row);}
        Full(new Label{Text="The current layout stays unchanged until you customize it. Dragged positions are saved.",ForeColor=GuiTheme.Dim},45);
        Full(splitEffects);Full(splitBuffs);
        Full(enabled);Full(locked);Full(clickThrough);
        display.Items.Add("Current app monitor");foreach(var s in Screen.AllScreens)display.Items.Add(s.DeviceName+" · "+s.Bounds.Width+" × "+s.Bounds.Height);
        Field("Monitor",display);align.Items.AddRange(new object[]{"Left","Center","Right"});Field("Horizontal anchor",align);
        Field("Anchor X (% of screen)",x);Field("Anchor Y (% of screen)",y);Full(upward);
        Full(new Label{Text="The anchor stays fixed as rows change. Extra rows are capped at the screen edge.",ForeColor=GuiTheme.Dim},45);
        Field("Size (%)",scale);Field("Opacity (%)",opacity);Field("Visible row limit (0 = all)",rows);Full(fixedHeight);Full(recent);
        Field("Action history (seconds)",history);Field("Buff columns",columns);
        Full(counts);Full(portraits);Full(activeOnly);
        agentPick.Items.Add(new AgentChoice(0,"All agents"));foreach(var a in OverlayCatalog.Agents.Values.OrderBy(a=>a.Name))agentPick.Items.Add(new AgentChoice(a.Id,a.Name));agentPick.SelectedIndex=0;
        Field("Choose agent",agentPick);Field("Additional skill",skillPick);Full(addSkill);
        Full(new Label{Text="Recommended counters follow the team. Added skills stay available regardless of ranking.",ForeColor=GuiTheme.Dim},45);
        Full(new Label{Text="Visible content · uncheck anything you want to hide",ForeColor=GuiTheme.Dim},32);Full(content,190);
        Field("Selected row name",rowName);Full(rename);Full(originalName);
        var bottom=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=3,RowCount=2};
        bottom.ColumnStyles.Add(new(SizeType.Percent,100));bottom.ColumnStyles.Add(new(SizeType.Absolute,150));bottom.ColumnStyles.Add(new(SizeType.Absolute,100));
        status.Dock=DockStyle.Fill;status.ForeColor=GuiTheme.Dim;bottom.Controls.Add(status,0,0);bottom.SetColumnSpan(status,3);
        var reset=new Button{Text="Reset this module",Dock=DockStyle.Fill};reset.Click+=(_,_)=>{prefs.Reset(Current);_=new OverlayWindowState(this,prefs,Current,Screen.FromControl(Owner??this).Bounds);Fill();};
        var close=new Button{Text="Done",DialogResult=DialogResult.OK,Dock=DockStyle.Fill};bottom.Controls.Add(reset,1,1);bottom.Controls.Add(close,2,1);root.Controls.Add(bottom,0,3);
        Controls.Add(root);CancelButton=close;
        foreach(var c in new[]{enabled,locked,clickThrough,upward,fixedHeight,counts,portraits,activeOnly})c.CheckedChanged+=(_,_)=>Save();
        foreach(var n in new[]{rows,scale,opacity,x,y,history,columns})n.ValueChanged+=(_,_)=>Save();
        display.SelectedIndexChanged+=(_,_)=>Save();align.SelectedIndexChanged+=(_,_)=>Save();
        splitEffects.CheckedChanged+=(_,_)=>{if(loading)return;prefs.SplitEffects=splitEffects.Checked;Persist();Fill();};
        splitBuffs.CheckedChanged+=(_,_)=>{if(loading)return;prefs.SplitBuffs=splitBuffs.Checked;Persist();Fill();};recent.CheckedChanged+=(_,_)=>Save();
        module.SelectedIndexChanged+=(_,_)=>Fill();
        content.ItemCheck+=(_,e)=>{if(loading)return;var o=prefs[Current];string key=contentKeys[e.Index];if(e.NewValue==CheckState.Checked) o.Hidden.Remove(key);else {o.Hidden.Add(key);o.Added.Remove(key);}Persist();};
        agentPick.SelectedIndexChanged+=(_,_)=>{if(!loading)Fill();};
        content.SelectedIndexChanged+=(_,_)=>{int i=content.SelectedIndex;rowName.Text=i>=0?prefs[Current].Labels.GetValueOrDefault(contentKeys[i],Current==OverlayModule.Skills&&OverlayCatalog.AvailableCounters.TryGetValue(contentKeys[i],out var m)?m.Label:content.Items[i].ToString()):"";};
        addSkill.Click+=(_,_)=>{if(Current!=OverlayModule.Skills||skillPick.SelectedItem is not SkillChoice choice)return;prefs[Current].Added.Add(choice.Key);prefs[Current].Hidden.Remove(choice.Key);Persist();Fill();content.SelectedIndex=contentKeys.IndexOf(choice.Key);};
        rename.Click+=(_,_)=>Rename(false);originalName.Click+=(_,_)=>Rename(true);
        void Style(Control parent){foreach(Control c in parent.Controls){if(c is ComboBox combo){combo.DrawMode=DrawMode.OwnerDrawFixed;combo.FlatStyle=FlatStyle.Flat;combo.DrawItem+=(_,e)=>{using var bg=new SolidBrush(GuiTheme.Control);e.Graphics.FillRectangle(bg,e.Bounds);if(e.Index>=0)TextRenderer.DrawText(e.Graphics,combo.Items[e.Index].ToString(),e.Font,e.Bounds,GuiTheme.Text,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);};}if(c is ComboBox or NumericUpDown or CheckedListBox or Button or TextBox){c.BackColor=GuiTheme.Control;c.ForeColor=GuiTheme.Text;}Style(c);}}
        Style(root);module.SelectedIndex=0;
    }
    static NumericUpDown Number(int min,int max,int decimals=0)=>new(){Minimum=min,Maximum=max,DecimalPlaces=decimals,Increment=decimals>0?.1m:1,BorderStyle=BorderStyle.FixedSingle};
    void Fill()
    {
        loading=true;
        var o=prefs[Current];enabled.Checked=o.Enabled;locked.Checked=o.Locked;clickThrough.Checked=o.ClickThrough;
        splitEffects.Checked=prefs.SplitEffects;splitBuffs.Checked=prefs.SplitBuffs;recent.Checked=o.MostRecentFirst;
        upward.Checked=o.GrowUp;fixedHeight.Checked=o.FixedHeight;counts.Checked=o.ShowCounts;portraits.Checked=o.ShowPortraits;activeOnly.Checked=o.ActiveOnly;
        rows.Value=o.MaxRows;scale.Value=(decimal)(o.Scale*100);opacity.Value=(decimal)(o.Opacity*100);x.Value=(decimal)(o.X*100);y.Value=(decimal)(o.Y*100);history.Value=(decimal)o.HistorySeconds;columns.Value=o.Columns;
        align.SelectedItem=o.Align;display.SelectedIndex=Math.Max(0,Array.FindIndex(Screen.AllScreens,s=>s.DeviceName==o.Screen)+1);
        bool summary=Current==OverlayModule.Summary;
        bool linked=(Current==OverlayModule.Procs&&!prefs.SplitEffects)||(summary&&!prefs.SplitBuffs);
        foreach(Control c in new Control[]{locked,clickThrough,display,align,x,y,upward,scale,opacity,rows,fixedHeight,recent})c.Enabled=!linked;
        recent.Enabled=!linked&&(Current is OverlayModule.Skills or OverlayModule.Procs);
        rows.Enabled=fixedHeight.Enabled=!summary&&!linked;history.Enabled=Current==OverlayModule.Actions;columns.Enabled=activeOnly.Enabled=Current==OverlayModule.Buffs;
        counts.Enabled=Current!=OverlayModule.Actions&&!summary&&!linked;portraits.Enabled=!summary&&!linked;
        contentKeys.Clear();content.Items.Clear();
        void Add(string key,string label){contentKeys.Add(key);content.Items.Add(label,!o.Hidden.Contains(key));}
        if(Current==OverlayModule.Actions||Current==OverlayModule.Buffs)
            foreach(var agent in OverlayCatalog.Agents.Values.OrderBy(a=>a.Name))Add("agent:"+agent.Name,agent.Name);
        if(Current==OverlayModule.Skills){
            int filter=(agentPick.SelectedItem as AgentChoice)?.Id??0;
            foreach(var agent in OverlayCatalog.Agents.Values.Where(a=>filter==0||a.Id==filter).OrderBy(a=>a.Name)){
                foreach(var move in agent.Major)Add(move.Key,agent.Name+" · "+o.Labels.GetValueOrDefault(move.Key,move.Label));
                foreach(var key in o.Added.Where(k=>!agent.Major.Any(m=>m.Key==k)&&OverlayCatalog.AvailableCounters.TryGetValue(k,out var move)&&move.Ids[0]/1000==agent.Id)){
                    var move=OverlayCatalog.AvailableCounters[key];Add(key,agent.Name+" · "+o.Labels.GetValueOrDefault(key,move.Label)+" (added)");
                }
            }
            skillPick.Items.Clear();foreach(var m in OverlayCatalog.AvailableCounters.Values.Where(m=>filter>0&&m.Ids[0]/1000==filter).OrderBy(m=>m.Name))skillPick.Items.Add(new SkillChoice(m.Key,m.Name));
            if(skillPick.Items.Count>0)skillPick.SelectedIndex=0;
        }
        if(Current==OverlayModule.Procs){
            // Keep exact captured keys (including element pairs) and include common
            // labels even before a fight so the pane is useful when idle.
            foreach(var name in new[]{"Burn","Shock","Shatter","Assault","Corruption","Disorder","Polarity Disorder","Vortex","Abloom","Luminize","Frostburn"})Add("proc:"+name,name);
        }
        if(Current==OverlayModule.Buffs)foreach(var b in engine().SetUptimes().DistinctBy(b=>b.Agent+":"+b.Set+":"+b.Part))Add(b.Agent+":"+b.Set+":"+b.Part,b.Agent+" · "+b.Set+" · "+b.Part);
        content.Enabled=!summary;
        agentPick.Enabled=skillPick.Enabled=addSkill.Enabled=Current==OverlayModule.Skills;
        rowName.Enabled=rename.Enabled=originalName.Enabled=Current==OverlayModule.Skills;
        status.Text=prefs.Error.Length>0?prefs.Error:linked?"This module shares its current panel. Enable separate windows to customize its placement.":"Saved automatically. Use the sidebar switches to open the overlays.";
        loading=false;
    }
    void Save()
    {
        if(loading)return;var o=prefs[Current];o.Enabled=enabled.Checked;o.Locked=locked.Checked;o.ClickThrough=clickThrough.Checked;o.GrowUp=upward.Checked;
        o.FixedHeight=fixedHeight.Checked;o.ShowCounts=counts.Checked;o.ShowPortraits=portraits.Checked;o.ActiveOnly=activeOnly.Checked;o.MostRecentFirst=recent.Checked;o.Positioned=true;
        o.MaxRows=(int)rows.Value;o.Scale=(double)scale.Value/100;o.Opacity=(double)opacity.Value/100;o.X=(double)x.Value/100;o.Y=(double)y.Value/100;o.HistorySeconds=(double)history.Value;o.Columns=(int)columns.Value;
        o.Align=align.SelectedItem as string??"Left";o.Screen=display.SelectedIndex>0?Screen.AllScreens[display.SelectedIndex-1].DeviceName:"";Persist();
    }
    void Persist(){prefs.Save();status.Text=prefs.Error.Length>0?prefs.Error:"Saved. Open modules update immediately.";}
    void Rename(bool reset)
    {
        if(Current!=OverlayModule.Skills||content.SelectedIndex<0)return;
        string key=contentKeys[content.SelectedIndex];if(reset||string.IsNullOrWhiteSpace(rowName.Text))prefs[Current].Labels.Remove(key);else prefs[Current].Labels[key]=rowName.Text.Trim();
        Persist();Fill();content.SelectedIndex=contentKeys.IndexOf(key);
    }
}
