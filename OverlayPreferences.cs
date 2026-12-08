using System.Text.Json;

namespace LiveMeter;

enum OverlayModule { Actions, Skills, Procs, Buffs, Summary }

sealed class OverlayOptions
{
    public bool Enabled { get; set; } = true;
    public bool Locked { get; set; }
    public bool ClickThrough { get; set; }
    public bool ShowCounts { get; set; } = true;
    public bool ShowPortraits { get; set; } = true;
    public bool ActiveOnly { get; set; }
    public bool FixedHeight { get; set; }
    public bool GrowUp { get; set; }
    public bool Positioned { get; set; }
    public bool MostRecentFirst { get; set; }
    // True once X/Y describe the visible rows rather than the window, whose transparent margin
    // kept rows off the screen edge. Older files are converted once on first placement.
    public bool ContentAnchored { get; set; }
    public int MaxRows { get; set; } = 5;
    public int Columns { get; set; } = 2;
    public double Scale { get; set; } = 1;
    public double Opacity { get; set; } = 1;
    public double HistorySeconds { get; set; } = 3;
    public string Screen { get; set; } = "";
    // Fractions of the monitor bounds, measured at the chosen anchor, not at
    // the moving edge of the window. This also survives resolution changes.
    public double X { get; set; }
    public double Y { get; set; }
    public string Align { get; set; } = "Left";
    public HashSet<string> Hidden { get; set; } = new();
    public HashSet<string> Added { get; set; } = new();
    public Dictionary<string,string> Labels { get; set; } = new();
    public void Normalize()
    {
        double Limit(double n,double low,double high,double fallback)=>double.IsFinite(n)?Math.Clamp(n,low,high):fallback;
        X=Limit(X,0,1,0);Y=Limit(Y,0,1,0);Scale=Limit(Scale,.5,2,1);Opacity=Limit(Opacity,.2,1,1);
        HistorySeconds=Limit(HistorySeconds,1,30,3);MaxRows=Math.Clamp(MaxRows,0,20);Columns=Math.Clamp(Columns,1,2);
        if(Align is not ("Left" or "Center" or "Right"))Align="Left";
        Screen??="";Hidden??=new();Added??=new();Labels??=new();
        Hidden.RemoveWhere(string.IsNullOrWhiteSpace);Added.RemoveWhere(string.IsNullOrWhiteSpace);
    }
}

sealed class OverlayPreferences
{
    public Dictionary<OverlayModule,OverlayOptions> Modules { get; set; } = new();
    public bool SplitEffects { get; set; }
    public bool SplitBuffs { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public string Error { get; private set; } = "";
    [System.Text.Json.Serialization.JsonIgnore] public string FilePath { get; private set; }
    public event Action Changed;
    public OverlayOptions this[OverlayModule module]=>Modules[module];
    public static OverlayOptions Defaults(OverlayModule module)=>module switch {
        OverlayModule.Actions=>new(){X=.02,Y=.25,MaxRows=4},
        OverlayModule.Skills=>new(){X=.98,Y=.25,Align="Left",MaxRows=0},
        OverlayModule.Procs=>new(){X=.98,Y=.55,Align="Right",MaxRows=0},
        OverlayModule.Summary=>new(){X=.5,Y=.82,Align="Center",MaxRows=1},
        _=>new(){X=.5,Y=.96,Align="Center",GrowUp=true,MaxRows=0}
    };
    public static OverlayPreferences Load(string path=null)
    {
        path??=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LiveMeter","overlay-settings.json");
        OverlayPreferences prefs;
        try{prefs=File.Exists(path)?JsonSerializer.Deserialize<OverlayPreferences>(File.ReadAllText(path)):new();prefs??=new();}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException){prefs=new(){Error="Saved overlay settings could not be read. Defaults are in use."};}
        prefs.FilePath=path;prefs.Modules??=new();
        foreach(var key in prefs.Modules.Keys.Where(k=>!Enum.IsDefined(k)).ToArray())prefs.Modules.Remove(key);
        foreach(var module in Enum.GetValues<OverlayModule>()){
            if(!prefs.Modules.TryGetValue(module,out var o)||o==null)prefs.Modules[module]=o=Defaults(module);
            o.Normalize();
        }
        return prefs;
    }
    public bool Save()
    {
        foreach(var o in Modules.Values)o.Normalize();
        bool saved=true;
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(FilePath)));
            string temp=FilePath+".tmp";
            File.WriteAllText(temp,JsonSerializer.Serialize(this,new JsonSerializerOptions{WriteIndented=true}));
            File.Move(temp,FilePath,true);Error="";
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException){Error="Settings applied, but could not be saved: "+e.Message;saved=false;}
        Changed?.Invoke();return saved;
    }
    public void Reset(OverlayModule module){Modules[module]=Defaults(module);Save();}
}

static class OverlayLayout
{
    public static int AvailableHeight(OverlayOptions o,Rectangle screen)
        =>Math.Max(1,(int)Math.Round(screen.Height*(o.GrowUp?o.Y:1-o.Y)));
    // inset: the window's transparent margin. Placement and clamping apply to the visible part,
    // so rows can sit flush against any screen edge or corner while the margin hangs off-screen.
    public static Rectangle Bounds(OverlayOptions o,Rectangle screen,Size size,Padding inset=default)
    {
        var content=new Size(Math.Max(1,size.Width-inset.Horizontal),Math.Max(1,size.Height-inset.Vertical));
        int x=screen.Left+(int)Math.Round(o.X*screen.Width)-(o.Align=="Right"?content.Width:o.Align=="Center"?content.Width/2:0);
        int y=screen.Top+(int)Math.Round(o.Y*screen.Height)-(o.GrowUp?content.Height:0);
        x=Math.Clamp(x,screen.Left,Math.Max(screen.Left,screen.Right-content.Width));
        y=Math.Clamp(y,screen.Top,Math.Max(screen.Top,screen.Bottom-content.Height));
        return new(x-inset.Left,y-inset.Top,size.Width,size.Height);
    }
    public static void Remember(OverlayOptions o,Rectangle screen,Rectangle window,Padding inset=default)
    {
        var c=new Rectangle(window.Left+inset.Left,window.Top+inset.Top,Math.Max(1,window.Width-inset.Horizontal),Math.Max(1,window.Height-inset.Vertical));
        o.Positioned=true;
        o.X=Math.Clamp((c.Left-screen.Left+(o.Align=="Right"?c.Width:o.Align=="Center"?c.Width/2d:0))/screen.Width,0,1);
        o.Y=Math.Clamp((c.Top-screen.Top+(o.GrowUp?c.Height:0))/(double)screen.Height,0,1);
    }
}

