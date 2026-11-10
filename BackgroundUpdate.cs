using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace LiveMeter;

// One check per ordinary launch. Ready updates install after the user closes the app.
sealed class BackgroundUpdate : IDisposable
{
    readonly Form owner;
    readonly Func<HttpClient> createHttp;
    readonly bool autoCheck;
    internal event Action<string,bool> StatusChanged;
    void Status(string text,bool busy=false)=>StatusChanged?.Invoke(text,busy);
    readonly CancellationTokenSource cancel=new();
    string readyStage;
    FileStream readyLease;
    readonly object gate=new();
    Task checkTask;
    bool started,closed,handedOff,disposed,finished;
    internal BackgroundUpdate(Form owner,Func<HttpClient> createHttp=null,bool autoCheck=true)
    {
        this.owner=owner;
        this.autoCheck=autoCheck;
        this.createHttp=createHttp ?? (()=>new HttpClient{Timeout=TimeSpan.FromMinutes(10)});
        owner.Shown+=Shown;
        owner.FormClosed+=Closed;
    }
    void Shown(object sender,EventArgs e)
    {
        if(autoCheck && !started)_=CheckNowAsync();
    }
    internal Task CheckNowAsync()
    {
        lock(gate)
        {
            if(closed||disposed)return Task.CompletedTask;
            if(checkTask!=null&&!checkTask.IsCompleted)return checkTask;
            if(readyStage!=null){Status("Update ready — installs on close");return Task.CompletedTask;}
            started=true;finished=false;
            checkTask=Task.Run(async()=>{
                try{Status("Checking for updates…",true);await CheckAsync().ConfigureAwait(false);}
                catch(Exception ex){LogError(ex);Status("Update check failed — try again");}
                finally{lock(gate){finished=true;if(disposed)cancel.Dispose();}}
            });
            return checkTask;
        }
    }
    async Task CheckAsync()
    {
        string stage=null;FileStream lease=null;
        try
        {
            using var http=createHttp();
            http.DefaultRequestHeaders.UserAgent.ParseAdd("LiveMeter/"+AppUpdate.Current);
            using var check=CancellationTokenSource.CreateLinkedTokenSource(cancel.Token);
            check.CancelAfter(TimeSpan.FromSeconds(10));
            using var response=await http.GetAsync(AppUpdate.Latest,HttpCompletionOption.ResponseHeadersRead,check.Token);
            if(response.StatusCode==HttpStatusCode.NotFound){Status("No updates available");return;}
            response.EnsureSuccessStatusCode();
            using var memory=new MemoryStream();
            await using(var body=await response.Content.ReadAsStreamAsync(check.Token))
            {
                var buffer=new byte[16384];int count;
                while((count=await body.ReadAsync(buffer,check.Token))>0)
                {
                    if(memory.Length+count>1024*1024)throw new InvalidDataException("Release metadata is too large.");
                    memory.Write(buffer,0,count);
                }
            }
            using var release=JsonDocument.Parse(Encoding.UTF8.GetString(memory.ToArray()));
            var root=release.RootElement;var tag=root.GetProperty("tag_name").GetString();
            if(AppUpdate.ParseVersion(tag)<=AppUpdate.Current){Status("LiveMeter is up to date");return;}
            if(root.TryGetProperty("upcoming_release",out var upcoming)&&upcoming.GetBoolean()){Status("No updates available");return;}
            var link=root.GetProperty("assets").GetProperty("links").EnumerateArray()
                .FirstOrDefault(x=>x.GetProperty("name").GetString()=="LiveMeter-update.json");
            if(link.ValueKind==JsonValueKind.Undefined)throw new InvalidDataException("Release has no update manifest.");
            Status($"Downloading {tag}…",true);
            var uri=AppUpdate.AssetUri(link.GetProperty("direct_asset_url").GetString());
            stage=Path.Combine(AppUpdate.StageRoot,Guid.NewGuid().ToString("N"));Directory.CreateDirectory(stage);
            lease=UpdateWindow.OpenStageLease(stage);
            var manifestPath=Path.Combine(stage,"update.json");
            await AppUpdate.Download(http,uri,manifestPath,16384,check.Token);
            var manifest=AppUpdate.ReadManifest(await File.ReadAllTextAsync(manifestPath,check.Token));
            if(AppUpdate.ParseVersion(manifest.Version)!=AppUpdate.ParseVersion(tag))throw new InvalidDataException("Release version does not match manifest.");
            int previousPercent=-1;
            await AppUpdate.Download(http,AppUpdate.AssetUri(manifest.Url),Path.Combine(stage,"update.zip"),manifest.Size,cancel.Token,total=>{
                int percent=(int)Math.Clamp(total*100/Math.Max(1,manifest.Size),0,100);
                if(percent!=previousPercent){previousPercent=percent;Status($"Downloading {tag} — {percent}%",true);}
            });
            Status($"Verifying {tag}…",true);
            await Task.Run(()=>AppUpdate.ValidatePackage(Path.Combine(stage,"update.zip"),manifest),cancel.Token);
            cancel.Token.ThrowIfCancellationRequested();
            lock(gate)
            {
                if(closed || disposed)return;
                readyStage=stage;readyLease=lease;stage=null;lease=null;
            }
            Status("Update ready — installs on close");
        }
        catch(OperationCanceledException){if(!cancel.IsCancellationRequested)Status("Update check timed out — try again");}
        catch(Exception ex){LogError(ex);Status("Update check failed — try again");}
        finally{lease?.Dispose();if(stage!=null)UpdateWindow.DeleteStage(stage);}
    }
    void Closed(object sender,FormClosedEventArgs e)
    {
        lock(gate){closed=true;cancel.Cancel();}
        if(readyStage==null)return;
        try
        {
            Directory.SetLastWriteTimeUtc(readyStage,DateTime.UtcNow);
            var helper=Path.Combine(readyStage,"LiveMeter.exe");File.Copy(Environment.ProcessPath,helper);
            var info=new ProcessStartInfo(helper){UseShellExecute=false,WorkingDirectory=readyStage,CreateNoWindow=true};
            info.ArgumentList.Add("--apply-update");info.ArgumentList.Add(AppContext.BaseDirectory);
            info.ArgumentList.Add(Environment.ProcessId.ToString());
            info.ArgumentList.Add(Process.GetCurrentProcess().StartTime.ToUniversalTime().Ticks.ToString());
            info.ArgumentList.Add("--no-restart");
            _=Process.Start(info) ?? throw new IOException("Could not start update installer.");
            handedOff=true;
        }
        catch(Exception ex){LogError(ex);}
    }
    internal static void LogError(Exception ex)
    {
        try
        {
            var folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LiveMeter");
            Directory.CreateDirectory(folder);File.WriteAllText(Path.Combine(folder,"update-error.txt"),DateTime.UtcNow+"\n"+ex.Message);
        }
        catch{}
    }
    public void Dispose()
    {
        lock(gate)
        {
            if(disposed)return;disposed=true;
            owner.Shown-=Shown;owner.FormClosed-=Closed;
            cancel.Cancel();
            readyLease?.Dispose();readyLease=null;
            if(!handedOff && readyStage!=null)UpdateWindow.DeleteStage(readyStage);
            if(!started||finished)cancel.Dispose();
        }
        // Network continuations run off the UI thread, so cancellation can close
        // file handles and remove a partial stage before the process terminates.
        try{checkTask?.Wait(TimeSpan.FromSeconds(2));}catch{}
    }
}
