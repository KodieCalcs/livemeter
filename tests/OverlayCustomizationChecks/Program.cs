using System.Reflection;
using System.Text.Json;
using LiveMeter;

static class Checks
{
    static readonly BindingFlags Private=BindingFlags.NonPublic|BindingFlags.Instance;
    static T Field<T>(object o,string n)=>(T)o.GetType().GetField(n,Private).GetValue(o);
    static void Need(bool yes,string message){if(!yes)throw new Exception(message);}
    [STAThread] static void Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        string output=Path.GetFullPath(args.Length>0?args[0]:Path.Combine(Path.GetTempPath(),"overlay-checks-"+Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(output);string path=Path.Combine(output,"settings-"+Guid.NewGuid().ToString("N")+".json");
        var prefs=OverlayPreferences.Load(path);
        Need(prefs.Modules.Count==5&&prefs[OverlayModule.Actions].MaxRows==4&&!prefs.SplitEffects&&!prefs.SplitBuffs,"Existing four-action history and joined panel defaults must remain unchanged");
        prefs[OverlayModule.Skills].Locked=true;prefs[OverlayModule.Procs].ClickThrough=true;
        prefs[OverlayModule.Actions].Hidden.Add("agent:Hughie");prefs[OverlayModule.Buffs].Columns=1;
        prefs[OverlayModule.Skills].Screen="missing monitor";prefs[OverlayModule.Skills].Opacity=.45;
        Need(prefs.Save(),"Save failed");var loaded=OverlayPreferences.Load(path);
        Need(loaded[OverlayModule.Skills].Locked&&loaded[OverlayModule.Procs].ClickThrough&&loaded[OverlayModule.Actions].Hidden.Contains("agent:Hughie")&&loaded[OverlayModule.Buffs].Columns==1,"Restart persistence lost independent fields");
        var stable=loaded[OverlayModule.Skills];stable.Align="Right";stable.X=1;stable.Y=.2;stable.GrowUp=false;
        int layouts=0;
        foreach(var screen in new[]{new Rectangle(0,0,1920,1080),new Rectangle(-2560,0,2560,1440),new Rectangle(0,-2160,3840,2160)})
        foreach(var anchor in new[]{"Left","Center","Right"})foreach(bool growUp in new[]{false,true}){
            var o=new OverlayOptions{X=anchor=="Left"?0:anchor=="Right"?1:.5,Y=growUp?.9:.1,GrowUp=growUp,Align=anchor};
            var small=OverlayLayout.Bounds(o,screen,new Size(380,90));
            var large=OverlayLayout.Bounds(o,screen,new Size(380,400));
            Need(screen.Contains(small)&&screen.Contains(large),"Module outside monitor");
            Need(growUp?small.Bottom==large.Bottom:small.Top==large.Top,"New rows moved the anchor");
            if(anchor=="Right")Need(large.Right==screen.Right,"Right screen edge unreachable");
            if(anchor=="Left")Need(large.Left==screen.Left,"Left screen edge unreachable");
            OverlayLayout.Remember(o,screen,large);Need(OverlayLayout.Bounds(o,screen,large.Size)==large,"Drag/restore round trip moved the module");layouts++;
        }
        // Rows hug edges and corners: the transparent margin may hang off-screen, the visible part may not.
        var margin=new Padding(12,27,12,11);
        foreach(var screen in new[]{new Rectangle(0,0,1920,1080),new Rectangle(-2560,0,2560,1440)})
        foreach(var anchor in new[]{"Left","Right"})foreach(bool growUp in new[]{false,true}){
            var o=new OverlayOptions{X=anchor=="Left"?0:1,Y=growUp?1:0,GrowUp=growUp,Align=anchor};
            var window=OverlayLayout.Bounds(o,screen,new Size(410,300),margin);
            var visible=new Rectangle(window.Left+12,window.Top+27,410-24,300-38);
            Need(anchor=="Left"?visible.Left==screen.Left:visible.Right==screen.Right,"Rows cannot reach the side edge");
            Need(growUp?visible.Bottom==screen.Bottom:visible.Top==screen.Top,"Rows cannot reach the top/bottom edge");
            Need(screen.Contains(visible),"Visible rows left the monitor");
            OverlayLayout.Remember(o,screen,window,margin);Need(OverlayLayout.Bounds(o,screen,window.Size,margin)==window,"Edge round trip moved the module");
        }
        File.WriteAllText(Path.Combine(output,"bad.json"),"not json");Need(OverlayPreferences.Load(Path.Combine(output,"bad.json")).Modules.Count==5,"Corrupt file fallback failed");
        File.WriteAllText(Path.Combine(output,"partial.json"),"{\"Modules\":{\"0\":{\"Scale\":100,\"MaxRows\":-8}}}");
        var partial=OverlayPreferences.Load(Path.Combine(output,"partial.json"));Need(partial[OverlayModule.Actions].Scale==2&&partial[OverlayModule.Actions].MaxRows==0&&partial.Modules.Count==5,"Version tolerant defaults/range validation failed");
        var engine=new Engine();
        // The settings pane is rendered to a bitmap without showing a window.
        using(var pane=new OverlaySettingsPane(loaded,()=>engine)){
            pane.StartPosition=FormStartPosition.Manual;pane.Location=new(-30000,-30000);pane.Show();Application.DoEvents();pane.PerformLayout();
            void Select(OverlayModule m)=>typeof(OverlaySettingsPane).GetMethod("SelectModule",Private).Invoke(pane,new object[]{m});
            void Flush()=>typeof(OverlaySettingsPane).GetMethod("Flush",Private).Invoke(pane,null);
            var cards=((System.Collections.IEnumerable)typeof(OverlaySettingsPane).GetField("cards",Private).GetValue(pane)).Cast<Control>().ToList();
            var rowLimit=Field<OverlaySettingsPane.Stepper>(pane,"rows");
            Select(OverlayModule.Actions);rowLimit.Value=3;Flush();rowLimit.Value=4;Flush();
            Need(OverlayPreferences.Load(path)[OverlayModule.Actions].MaxRows==4,"Pane did not save row changes");
            Select(OverlayModule.Procs);
            Need(!cards[1].Visible&&!cards[2].Visible,"Joined procs page should hide placement and size cards");
            var list=Field<OverlaySettingsPane.CheckList>(pane,"content");
            var procKeys=(List<string>)typeof(OverlaySettingsPane).GetField("contentKeys",Private).GetValue(pane);
            var press=typeof(ListBox).GetMethod("OnMouseDown",Private);var row1=list.GetItemRectangle(1);
            press.Invoke(list,new object[]{new MouseEventArgs(MouseButtons.Left,1,row1.X+row1.Width/2,row1.Y+row1.Height/2,0)});
            Need(list.GetItemChecked(1)&&!OverlayPreferences.Load(path)[OverlayModule.Procs].Hidden.Contains(procKeys[1]),"Clicking a row's name must not untick it");
            press.Invoke(list,new object[]{new MouseEventArgs(MouseButtons.Left,1,row1.X+(int)(18*pane.DeviceDpi/96f),row1.Y+row1.Height/2,0)});
            Need(!list.GetItemChecked(1),"Clicking the checkbox must untick it");list.SetItemChecked(1,true);
            list.SetItemChecked(0,false);Need(OverlayPreferences.Load(path)[OverlayModule.Procs].Hidden.Contains("proc:Burn"),"Proc checkbox did not persist");
            Select(OverlayModule.Skills);Need(cards[1].Visible&&cards[2].Visible,"Skill counters page should show placement and size cards");
            var agentPick=Field<Choice>(pane,"agentPick");agentPick.Selected="Hughie";
            var skillPick=Field<Choice>(pane,"skillPick");skillPick.Selected="Basic Attack";Need(skillPick.Selected=="Basic Attack","Basic Attack missing from the skill picker");
            Field<Button>(pane,"addSkill").PerformClick();
            string customKey="1691:custom:Basic Attack";
            Need(OverlayPreferences.Load(path)[OverlayModule.Skills].Added.Contains(customKey),"Adding individual skill did not persist");
            Field<Field>(pane,"rowName").Box.Text="My basic combo";Field<Button>(pane,"rename").PerformClick();
            Need(OverlayPreferences.Load(path)[OverlayModule.Skills].Labels.GetValueOrDefault(customKey)=="My basic combo","Custom name did not persist");
            Field<Button>(pane,"originalName").PerformClick();Need(!OverlayPreferences.Load(path)[OverlayModule.Skills].Labels.ContainsKey(customKey),"Original name not restored");
            void Shot(string name){using var image=new Bitmap(pane.Width,pane.Height);pane.DrawToBitmap(image,new Rectangle(Point.Empty,pane.Size));image.Save(Path.Combine(output,name));}
            Shot("settings-pane-skills.png");Select(OverlayModule.Procs);Shot("settings-pane-procs.png");Select(OverlayModule.Buffs);Shot("settings-pane-buffs.png");
            Select(OverlayModule.Actions);
            using var shot=new Bitmap(pane.Width,pane.Height);pane.DrawToBitmap(shot,new Rectangle(Point.Empty,pane.Size));shot.Save(Path.Combine(output,"settings-pane.png"));pane.Close();
        }
        // Never Show the overlay windows: test their actual native bounds, options,
        // drag gates and click-through styles with hidden HWNDs only.
        var area=Screen.PrimaryScreen.Bounds;
        using(var v2=new OverlayV2(()=>engine,area,loaded)){
            var panels=(System.Collections.IEnumerable)typeof(OverlayV2).GetField("panels",Private).GetValue(v2);
            int count=0;
            foreach(Form panel in panels){
                var placement=Field<OverlayWindowState>(panel,"placement");var o=placement.Options;
                placement.Apply(new Size(300,100));Need(!panel.Visible,"Test opened an overlay");
                var panelModule=(OverlayModule)panel.GetType().GetProperty("Module").GetValue(panel);
                if(panelModule is OverlayModule.Actions or OverlayModule.Skills){
                    double factor=area.Width/2048d;var working=Screen.PrimaryScreen.WorkingArea;
                    int expectedX=panelModule==OverlayModule.Actions?working.Left+(int)(48*factor):working.Right-(int)(448*factor);
                    int expectedY=working.Top+(int)(293*factor);
                    Need(Math.Abs(panel.Left-expectedX)<=1&&Math.Abs(panel.Top-expectedY)<=1,"Shipped V2 placement default changed");
                }
                var before=panel.Location;o.Locked=true;placement.Drag(new Point(500,500));Need(panel.Location==before,"Locked module moved");
                o.Locked=false;o.ClickThrough=true;placement.Drag(new Point(200,200));Need(panel.Location==before,"Click-through module moved");
                count++;
            }
            Need(count==3,"V2 modules not independent");
        }
        using(var buff=new BuffOverlay(()=>engine,area,loaded)){
            Need(!buff.Preview.Visible,"Test opened buff overlay");
            Need((bool)typeof(Overlay).GetProperty("IncludeSummary",Private).GetValue(buff.Preview),"Shipped joined buff/summary default changed");
        }
        var panelType=typeof(OverlayV2).GetNestedType("HudPanel",BindingFlags.NonPublic);
        var sourceRows=new List<OverlayFeed.Row>{new("skill1","Hughie","EX Special Attack",1,null,null,0,"EX")};
        var livePrefs=OverlayPreferences.Load(Path.Combine(output,"native-settings.json"));var skillOptions=livePrefs[OverlayModule.Skills];
        skillOptions.X=1;skillOptions.Align="Right";skillOptions.Y=.2;skillOptions.MaxRows=20;skillOptions.Positioned=true;
        using(var panel=(Form)Activator.CreateInstance(panelType,new object[]{(Func<List<OverlayFeed.Row>>)(()=>sourceRows),true,livePrefs,OverlayModule.Skills,area})){
            var update=panelType.GetMethod("UpdateFrame",Private);update.Invoke(panel,null);int initialTop=panel.Top;
            for(int i=2;i<=20;i++)sourceRows.Add(new("skill"+i,"Hughie","Test skill "+i,i,null,null,0,"EX"));
            update.Invoke(panel,null);
            Need(panel.Top==initialTop&&panel.Right==area.Right&&panel.Bottom<=area.Bottom,"Growing counters moved anchor or covered another screen edge");
            Need(!panel.Visible,"Native layout test showed overlay");
            skillOptions.MaxRows=1;update.Invoke(panel,null);
            Need(panel.Height==(int)(96*Field<OverlayWindowState>(panel,"placement").Scale(410)),"Latest-only row cap failed");
        }
        File.WriteAllText(Path.Combine(output,"result.json"),JsonSerializer.Serialize(new{pass=true,layouts,modules=5,hiddenWindowTests=true,persistence=true,settingsControls=true},new JsonSerializerOptions{WriteIndented=true}));
        Console.WriteLine($"PASS {layouts} anchor/edge/monitor layouts, five modules, saved state, invalid settings recovery, real pane controls, lock/click-through drag gates; no overlay shown");
    }
}
