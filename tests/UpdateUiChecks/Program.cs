using LiveMeter;
using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

class Checks
{
 [STAThread] static void Main()
 {
  ApplicationConfiguration.Initialize();
  void Check(bool value,string name){if(!value)throw new Exception(name);Console.WriteLine("PASS "+name);}
  Check(!BackgroundUpdate.InstallerInfo("stage",true).ArgumentList.Contains("--no-restart"),"explicit restart runs install helper with restart enabled");
  Check(BackgroundUpdate.InstallerInfo("stage",false).ArgumentList.Contains("--no-restart"),"ordinary close still installs without reopening");
  using(var owner=new Form())using(var updater=new BackgroundUpdate(owner,autoCheck:false))Check(!updater.InstallAndRestart()&&!owner.IsDisposed,"restart unavailable before a verified download");
  var shown=typeof(BackgroundUpdate).GetMethod("Shown",BindingFlags.NonPublic|BindingFlags.Instance);
  using(var form=new Form())
  {
   var h=new Handler((_,_)=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)));
   using var update=new BackgroundUpdate(form,()=>new HttpClient(h,false));
   var states=new ConcurrentQueue<(string text,bool busy)>();update.StatusChanged+=(t,b)=>states.Enqueue((t,b));
   shown.Invoke(update,new object[]{form,EventArgs.Empty});update.CheckNowAsync().GetAwaiter().GetResult();
   shown.Invoke(update,new object[]{form,EventArgs.Empty});
   Check(h.Calls==1,"one automatic check even after repeated Shown");
   update.CheckNowAsync().GetAwaiter().GetResult();
   Check(h.Calls==2,"manual check can run again after automatic check");
   Check(states.Last()==("No updates available",false),"no-update status enables button");
  }
  using(var form=new Form())
  {
   var release=new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
   var h=new Handler((_,ct)=>release.Task.WaitAsync(ct));using var update=new BackgroundUpdate(form,()=>new HttpClient(h,false),false);
   var first=update.CheckNowAsync();var second=update.CheckNowAsync();
   Check(ReferenceEquals(first,second),"repeated clicks share one pending check");
   release.SetResult(Json(new{tag_name="v"+AppUpdate.Current.ToString(3)}));first.GetAwaiter().GetResult();
   Check(h.Calls==1,"concurrent manual checks make one request");
  }
  using(var form=new Form())
  {
   int attempt=0;var h=new Handler((_,_)=>Task.FromResult(++attempt==1?new HttpResponseMessage(HttpStatusCode.ServiceUnavailable):Json(new{tag_name="v"+AppUpdate.Current.ToString(3)})));
   using var update=new BackgroundUpdate(form,()=>new HttpClient(h,false),false);
   string status="";bool busy=true;update.StatusChanged+=(t,b)=>{status=t;busy=b;};
   update.CheckNowAsync().GetAwaiter().GetResult();Check(status.Contains("failed")&&!busy,"failure restores button and reports error");
   update.CheckNowAsync().GetAwaiter().GetResult();Check(status=="LiveMeter is up to date"&&!busy,"manual retry succeeds after failure");
  }
  using(var form=new Form())
  {
   byte[] exe=Encoding.ASCII.GetBytes("MZ fixture executable");
   string exeUrl="https://github.com/kaysanna/livemeter/releases/download/v99.0.0/LiveMeter.exe";
   bool sawGitHubHeaders=false;
   var h=new Handler((request,_)=>{
    if(request.RequestUri.AbsoluteUri==AppUpdate.Latest){
     sawGitHubHeaders=request.Headers.Accept.ToString().Contains("application/vnd.github+json")&&request.Headers.UserAgent.ToString().StartsWith("LiveMeter/");
     return Task.FromResult(Json(new{tag_name="v99.0.0",draft=false,prerelease=false,assets=new[]{new{name="LiveMeter.exe",size=exe.Length,digest="sha256:"+Convert.ToHexString(SHA256.HashData(exe)).ToLowerInvariant(),browser_download_url=exeUrl}}}));}
    return Task.FromResult(request.RequestUri.AbsoluteUri==exeUrl?new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(exe)}:new HttpResponseMessage(HttpStatusCode.NotFound));});
   using var update=new BackgroundUpdate(form,()=>new HttpClient(h,false),false);var states=new ConcurrentQueue<(string text,bool busy)>();update.StatusChanged+=(t,b)=>states.Enqueue((t,b));
   update.CheckNowAsync().GetAwaiter().GetResult();
   Check(sawGitHubHeaders,"GitHub API request sends Accept and User-Agent");
   Check(states.Any(s=>s.text=="Downloading v99.0.0 — 100%"&&s.busy),"download percentage reported: "+string.Join("; ",states.Select(s=>s.text)));
   Check(states.Any(s=>s.text=="Verifying v99.0.0…"&&s.busy),"verification status reported");
   Check(states.Last()==(BackgroundUpdate.ReadyText,false),"ready update shown without mid-session install");
   update.CheckNowAsync().GetAwaiter().GetResult();Check(h.Calls==2,"ready update is not downloaded again");
  }
  using(var form=new Form())
  {
   byte[] exe=Encoding.ASCII.GetBytes("MZ fixture executable");
   var h=new Handler((request,_)=>Task.FromResult(request.RequestUri.AbsoluteUri==AppUpdate.Latest
    ?Json(new{tag_name="v99.0.0",draft=false,prerelease=false,assets=new[]{new{name="LiveMeter.exe",size=exe.Length,digest="sha256:"+new string('0',64),browser_download_url="https://github.com/kaysanna/livemeter/releases/download/v99.0.0/LiveMeter.exe"}}})
    :new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(exe)}));
   using var update=new BackgroundUpdate(form,()=>new HttpClient(h,false),false);string status="";update.StatusChanged+=(t,b)=>status=t;
   update.CheckNowAsync().GetAwaiter().GetResult();
   Check(status.Contains("failed")&&!update.IsReady,"download with a wrong SHA-256 is never offered");
  }
 }
 static HttpResponseMessage Json(object value)=>new(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(value),Encoding.UTF8,"application/json")};
 sealed class Handler(Func<HttpRequestMessage,CancellationToken,Task<HttpResponseMessage>> send):HttpMessageHandler
 {
  internal int Calls;
  protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token){Interlocked.Increment(ref Calls);return send(request,token);}
 }
}
