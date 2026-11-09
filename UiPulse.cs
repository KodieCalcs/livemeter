using System.Diagnostics;
using System.Runtime.InteropServices;
namespace LiveMeter;

// Native UI timers yield to input and painting. BeginInvoke timers can keep the
// shared WinForms callback drain busy when several HUD windows render together.
sealed class UiPulse : IDisposable
{
    readonly Control owner;
    readonly int period;
    System.Windows.Forms.Timer timer;
    bool resolution;
    public event EventHandler Tick;
    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint period);
    [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint period);
    public UiPulse(Control owner,int period) { this.owner=owner;this.period=period; }
    public void Start()
    {
        if(timer!=null)return;
        if(owner.IsDisposed)return;
        if(!owner.IsHandleCreated) { owner.HandleCreated-=HandleReady;owner.HandleCreated+=HandleReady;return; }
        resolution=timeBeginPeriod(1)==0;
        timer=new System.Windows.Forms.Timer { Interval=Math.Max(1,period) };
        timer.Tick+=OnTick;timer.Start();
    }
    void OnTick(object sender,EventArgs e)
    {
        if(owner.IsDisposed) { Stop();return; }
        Tick?.Invoke(this,e);
    }
    void HandleReady(object sender,EventArgs e) {owner.HandleCreated-=HandleReady;Start();}
    public void Stop()
    {
        owner.HandleCreated-=HandleReady;
        if(timer!=null){timer.Stop();timer.Tick-=OnTick;timer.Dispose();timer=null;}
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
        if(count<5 || intervals.Count!=count)throw new Exception("Native UI timer did not run/stop correctly");
        int messages=0,slowFrames=0;
        using var nativeTimer=new System.Windows.Forms.Timer { Interval=20 };
        nativeTimer.Tick+=(_,_)=>messages++;
        using var slow=new UiPulse(host,2);
        slow.Tick+=(_,_)=>{slowFrames++;Thread.Sleep(12);};
        nativeTimer.Start();slow.Start();watch.Restart();
        while(watch.ElapsedMilliseconds<350){Application.DoEvents();Thread.Sleep(1);}
        slow.Stop();nativeTimer.Stop();
        if(messages<4 || slowFrames<4 || watch.ElapsedMilliseconds>2000)throw new Exception("Slow render starved ordinary window messages");
        intervals.Sort();File.WriteAllText(path,$"PASS: native UI timer dispatch and stop; 4ms requested, {count} intervals, median {intervals[count/2]:F2}ms, max {intervals[^1]:F2}ms. Slow-render backpressure: {slowFrames} frames, {messages} native timer messages. Scheduler-only, not end-to-end game latency.");
    }
}
