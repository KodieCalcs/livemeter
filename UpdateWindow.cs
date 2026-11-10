using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace LiveMeter;

sealed class UpdateWindow : Form
{
    readonly Label status=new(){Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleCenter,Text="Checking for LiveMeter updates…"};
    readonly Button skip=new(){Dock=DockStyle.Bottom,Height=40,Text="Skip and open LiveMeter"};
    readonly CancellationTokenSource cancel=new();
    bool running;
    internal bool Installing {get;private set;}
    internal UpdateWindow()
    {
        Text="LiveMeter updates";ClientSize=new Size(420,120);StartPosition=FormStartPosition.CenterScreen;
        FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;MinimizeBox=false;
        Controls.Add(status);Controls.Add(skip);
        skip.Click+=(_,_)=>{cancel.Cancel();skip.Enabled=false;status.Text="Opening LiveMeter…";};
        FormClosing+=(_,e)=>{if(running){e.Cancel=true;cancel.Cancel();}};
        Shown+=async(_,_)=>await Run();
    }
    async Task Run()
    {
        running=true;string stage=null;
        try
        {
            await Task.Run(AppUpdate.CleanupStages);
            using var http=new HttpClient(){Timeout=TimeSpan.FromMinutes(10)};
            http.DefaultRequestHeaders.UserAgent.ParseAdd("LiveMeter/"+AppUpdate.Current);
            using var check=CancellationTokenSource.CreateLinkedTokenSource(cancel.Token);
            check.CancelAfter(TimeSpan.FromSeconds(5));
            using var response=await http.GetAsync(AppUpdate.Latest,HttpCompletionOption.ResponseHeadersRead,check.Token);
            if(response.StatusCode==HttpStatusCode.NotFound)return;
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
            var metadata=System.Text.Encoding.UTF8.GetString(memory.ToArray());
            using var release=JsonDocument.Parse(metadata);
            var tag=release.RootElement.GetProperty("tag_name").GetString();
            if(AppUpdate.ParseVersion(tag)<=AppUpdate.Current)return;
            // GitLab latest can include future releases; never install one early.
            if(release.RootElement.TryGetProperty("upcoming_release",out var upcoming)&&upcoming.GetBoolean())return;
            var link=release.RootElement.GetProperty("assets").GetProperty("links").EnumerateArray()
                .FirstOrDefault(x=>x.GetProperty("name").GetString()=="LiveMeter-update.json");
            if(link.ValueKind==JsonValueKind.Undefined)return;
            var uri=AppUpdate.AssetUri(link.GetProperty("direct_asset_url").GetString());
            stage=Path.Combine(AppUpdate.StageRoot,Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            string manifestPath=Path.Combine(stage,"update.json");
            await AppUpdate.Download(http,uri,manifestPath,16384,check.Token);
            var manifest=AppUpdate.ReadManifest(await File.ReadAllTextAsync(manifestPath,check.Token));
            if(AppUpdate.ParseVersion(manifest.Version)!=AppUpdate.ParseVersion(tag))throw new InvalidDataException("Release version does not match manifest.");
            cancel.Token.ThrowIfCancellationRequested();status.Text="Downloading LiveMeter "+manifest.Version+"…";
            await AppUpdate.Download(http,AppUpdate.AssetUri(manifest.Url),Path.Combine(stage,"update.zip"),manifest.Size,cancel.Token,
                bytes=>{if(!IsDisposed)status.Text=$"Downloading LiveMeter {manifest.Version}… {bytes*100/manifest.Size}%";});
            status.Text="Verifying update…";
            await Task.Run(()=>AppUpdate.ValidatePackage(Path.Combine(stage,"update.zip"),manifest),cancel.Token);
            cancel.Token.ThrowIfCancellationRequested();
            var helper=Path.Combine(stage,"LiveMeter.exe");File.Copy(Environment.ProcessPath,helper);
            var info=new ProcessStartInfo(helper){UseShellExecute=false,WorkingDirectory=stage,CreateNoWindow=true};
            info.ArgumentList.Add("--apply-update");info.ArgumentList.Add(AppContext.BaseDirectory);
            info.ArgumentList.Add(Environment.ProcessId.ToString());
            info.ArgumentList.Add(Process.GetCurrentProcess().StartTime.ToUniversalTime().Ticks.ToString());
            _ = Process.Start(info) ?? throw new IOException("Could not start update installer.");
            Installing=true;
        }
        catch(OperationCanceledException) { }
        catch(Exception ex)
        {
            try
            {
                var errorFolder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LiveMeter");
                Directory.CreateDirectory(errorFolder);
                File.WriteAllText(Path.Combine(errorFolder,"update-error.txt"),DateTime.UtcNow+"\n"+ex.Message);
            }
            catch{}
            // Offline, inaccessible/private project, permissions or malformed release:
            // keep the installed app available instead of blocking launch.
        }
        finally
        {
            if(!Installing && stage!=null)try{Directory.Delete(stage,true);}catch{}
            running=false;Close();
        }
    }
    internal static int Apply(string[] args)
    {
        string target=args[1];
        try
        {
            string stage=AppContext.BaseDirectory;
            if(!int.TryParse(args[2],out int pid)||!long.TryParse(args[3],out long ticks))throw new InvalidDataException("Invalid updater process.");
            try
            {
                using var parent=Process.GetProcessById(pid);
                if(parent.StartTime.ToUniversalTime().Ticks!=ticks)throw new IOException("The original application process changed.");
                if(!parent.WaitForExit(30000))throw new IOException("LiveMeter did not close. Update cancelled.");
            }
            catch(ArgumentException){} // Parent already exited.
            string targetExe=Path.Combine(Path.GetFullPath(target),"LiveMeter.exe");
            string lockName="Local\\LiveMeterUpdate-"+Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(targetExe.ToUpperInvariant())));
            using var updateLock=new Mutex(false,lockName);
            bool acquired;
            try{acquired=updateLock.WaitOne(0);}catch(AbandonedMutexException){acquired=true;}
            if(!acquired)throw new IOException("Another LiveMeter update is already running.");
            try
            {
            var manifest=AppUpdate.ReadManifest(File.ReadAllText(Path.Combine(stage,"update.json")));
            if(AppUpdate.ParseVersion(manifest.Version)<=AppUpdate.Current)throw new InvalidDataException("Update is not newer than the installed app.");
            if(AppUpdate.ParseVersion(FileVersionInfo.GetVersionInfo(targetExe).FileVersion)>=AppUpdate.ParseVersion(manifest.Version))
                throw new IOException("This version of LiveMeter is already installed.");
            AppUpdate.Install(stage,target,manifest);
            Process.Start(new ProcessStartInfo(Path.Combine(target,"LiveMeter.exe")){UseShellExecute=true,WorkingDirectory=target,ArgumentList={"--updated"}});
            File.WriteAllText(Path.Combine(stage,"completed"),"");
            foreach(var file in new[]{"update.zip","update.json"})try{File.Delete(Path.Combine(stage,file));}catch{}
            try{Directory.Delete(Path.Combine(stage,"payload"),true);}catch{}
            return 0;
            }
            finally{updateLock.ReleaseMutex();}
        }
        catch(Exception ex)
        {
            MessageBox.Show("LiveMeter could not install the update.\n\n"+ex.Message+"\n\nYour settings have been kept. Open LiveMeter again with --skip-update to skip this update.","LiveMeter update",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            try{Process.Start(new ProcessStartInfo(Path.Combine(target,"LiveMeter.exe")){UseShellExecute=true,WorkingDirectory=target,ArgumentList={"--skip-update"}});}catch{}
            return 1;
        }
    }
    protected override void Dispose(bool disposing){if(disposing)cancel.Dispose();base.Dispose(disposing);}
}
