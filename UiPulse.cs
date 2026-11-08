using System.Diagnostics;
using System.Runtime.InteropServices;
namespace LiveMeter;

// Coalesced UI dispatch: never queue a backlog of stale frames when rendering is busy.
sealed class UiPulse : IDisposable
{
    readonly Control owner;
    readonly int period;
    System.Threading.Timer timer;
    int pending, generation;
    bool resolution;
    public event EventHandler Tick;
    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint period);
    [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint period);
    public UiPulse(Control owner,int period) { this.owner=owner;this.period=period; }
    public void Start()
    {
        if(timer!=null)return;
        if(!owner.IsHandleCreated) { owner.HandleCreated+=HandleReady;return; }
        resolution=timeBeginPeriod(1)==0;
        int active=++generation;
        timer=new System.Threading.Timer(_=> {
            if(Interlocked.CompareExchange(ref pending,1,0)!=0)return;
            try { owner.BeginInvoke((Action)(()=> {
                Interlocked.Exchange(ref pending,0);
                if(active==generation && !owner.IsDisposed)Tick?.Invoke(this,EventArgs.Empty);
            })); }
            catch(InvalidOperationException) {Interlocked.Exchange(ref pending,0);}
        },null,0,period);
    }
    void HandleReady(object sender,EventArgs e) {owner.HandleCreated-=HandleReady;Start();}
    public void Stop()
    {
        owner.HandleCreated-=HandleReady;
        generation++;timer?.Dispose();timer=null;
        if(resolution){timeEndPeriod(1);resolution=false;}
    }
    public void Dispose()=>Stop();
    public static void Smoke(string path)
    {
        using var host=new Control();_ = host.Handle;
        using var pulse=new UiPulse(host,4);
        var intervals=new List<double>();var watch=Stopwatch.StartNew();double last=0;
        pulse.Tick+=(_,_)=> {double t=watch.Elapsed.TotalMilliseconds;if(last>0)intervals.Add(t-last);last=t;};
        pulse.Start();while(watch.ElapsedMilliseconds<300){Application.DoEvents();Thread.Sleep(1);}
        pulse.Stop();int count=intervals.Count;
        watch.Restart();while(watch.ElapsedMilliseconds<30){Application.DoEvents();Thread.Sleep(1);}
        if(count<5 || intervals.Count!=count)throw new Exception("UI pulse did not run/stop correctly");
        intervals.Sort();File.WriteAllText(path,$"PASS: coalesced UI pulse dispatch and stop; 4ms requested, {count} intervals, median {intervals[count/2]:F2}ms, max {intervals[^1]:F2}ms. Scheduler-only, not end-to-end game latency.");
    }
}
