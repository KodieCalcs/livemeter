using LiveMeter;
using System.Security.Cryptography;
using System.Net;
using System.Text;
using System.Text.Json;

int passed=0;
void Check(bool ok,string name){if(!ok)throw new Exception(name);passed++;Console.WriteLine("PASS "+name);}
void Reject(Action a,string name){try{a();}catch{Check(true,name);return;}throw new Exception("Accepted "+name);}
Check(AppUpdate.ParseVersion("v1.2.3")==new Version(1,2,3,0),"version normalization");
Reject(()=>AppUpdate.ParseVersion("1.2.3-beta"),"prerelease rejected");
Check(AppUpdate.AssetUri("https://github.com/kaysanna/livemeter/releases/download/v1.2.0/LiveMeter.exe").Host=="github.com","release download URL accepted");
foreach(var url in new[]{
    "http://github.com/kaysanna/livemeter/releases/download/v1/LiveMeter.exe",
    "https://evil.test/kaysanna/livemeter/releases/download/v1/LiveMeter.exe",
    "https://github.com/other/repo/releases/download/v1/LiveMeter.exe",
    "https://github.com/kaysanna/livemeter-evil/releases/download/v1/LiveMeter.exe",
    "https://github.com/kaysanna/livemeter/archive/v1.zip",
    "https://user@github.com/kaysanna/livemeter/releases/download/v1/LiveMeter.exe",
    "https://github.com:8443/kaysanna/livemeter/releases/download/v1/LiveMeter.exe",
    "https://gitlab.com/na-group9403544/livelog/-/releases/v1/downloads/LiveMeter-win-x64.zip"})
    Reject(()=>AppUpdate.AssetUri(url),"foreign URL "+url);

JsonElement Release(string tag,object[] assets,bool draft=false,bool prerelease=false)=>JsonDocument.Parse(JsonSerializer.Serialize(new{tag_name=tag,draft,prerelease,assets})).RootElement;
object Asset(string name,long size,string digest)=>new{name,size,digest,browser_download_url="https://github.com/kaysanna/livemeter/releases/download/v1.2.0/"+name};
var sha=new string('a',64);
var fromRelease=AppUpdate.FromRelease(Release("v1.2.0",new[]{Asset("LiveMeter.exe",123,"sha256:"+sha)}));
Check(fromRelease==new AppUpdate.Manifest("1.2.0","https://github.com/kaysanna/livemeter/releases/download/v1.2.0/LiveMeter.exe",sha,123),"GitHub release becomes a manifest");
Reject(()=>AppUpdate.FromRelease(Release("v1.2.0",new[]{Asset("LiveMeter.exe",123,null)})),"asset without digest");
Reject(()=>AppUpdate.FromRelease(Release("v1.2.0",new[]{Asset("LiveMeter.exe",123,"md5:abc")})),"non-SHA-256 digest");
Reject(()=>AppUpdate.FromRelease(Release("v1.2.0",new[]{Asset("Other.exe",123,"sha256:"+sha)})),"release without LiveMeter.exe");
Reject(()=>AppUpdate.FromRelease(Release("v1.2.0",new[]{Asset("LiveMeter.exe",123,"sha256:"+sha),Asset("LiveMeter.exe",9,"sha256:"+sha)})),"two LiveMeter.exe assets");
Reject(()=>AppUpdate.FromRelease(Release("v1.2.0",new[]{Asset("LiveMeter.exe",123,"sha256:"+sha)},prerelease:true)),"prerelease release");
Reject(()=>AppUpdate.FromRelease(Release("v1.2.0",new[]{Asset("LiveMeter.exe",123,"sha256:"+sha)},draft:true)),"draft release");
Reject(()=>AppUpdate.FromRelease(Release("v1.2.0",new[]{Asset("LiveMeter.exe",0,"sha256:"+sha)})),"zero-size asset");

var root=Path.Combine(Path.GetTempPath(),"LiveMeter-update-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
try
{
 var staged=Path.Combine(root,AppUpdate.StagedExe);
 byte[] fixture=args.Length>0?File.ReadAllBytes(args[0]):Encoding.ASCII.GetBytes("MZ fixture executable");
 File.WriteAllBytes(staged,fixture);
 AppUpdate.Manifest Manifest(string version="1.1.0")=>new(version,"https://github.com/kaysanna/livemeter/releases/download/v"+version+"/LiveMeter.exe",Convert.ToHexString(SHA256.HashData(fixture)),fixture.Length);
 var m=Manifest();AppUpdate.ValidateExecutable(staged,m);Check(true,"valid executable");
 Reject(()=>AppUpdate.ValidateExecutable(staged,m with{Size=m.Size+1}),"truncated executable");
 Reject(()=>AppUpdate.ValidateExecutable(staged,m with{Sha256=new string('0',64)}),"checksum mismatch");
 var notExe=Path.Combine(root,"not.exe");File.WriteAllBytes(notExe,Encoding.ASCII.GetBytes("PK zip data"));
 Reject(()=>AppUpdate.ValidateExecutable(notExe,new AppUpdate.Manifest("1.1.0",m.Url,Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(notExe))),new FileInfo(notExe).Length)),"non-executable rejected");
 if(args.Length>0)
 {
  var version=System.Diagnostics.FileVersionInfo.GetVersionInfo(args[0]).FileVersion;m=Manifest(AppUpdate.ParseVersion(version).ToString(3));
  var target=Path.Combine(root,"app");Directory.CreateDirectory(target);File.WriteAllText(Path.Combine(target,"LiveMeter.exe"),"original");File.WriteAllText(Path.Combine(target,"livemeter-folder.txt"),"keep-settings");
  AppUpdate.Install(root,target,m);
  Check(File.ReadAllBytes(Path.Combine(target,"LiveMeter.exe")).SequenceEqual(fixture),"install executable");
  Check(File.ReadAllText(Path.Combine(target,"livemeter-folder.txt"))=="keep-settings","preserve settings");
  Check(!Directory.EnumerateFiles(target,"LiveMeter.exe.update-*").Any(),"no leftover temporary executable");
  Reject(()=>AppUpdate.Install(root,target,m with{Version="9.9.9"}),"version mismatch aborts install");
  Check(File.ReadAllBytes(Path.Combine(target,"LiveMeter.exe")).SequenceEqual(fixture),"failed install leaves installed exe intact");
  File.WriteAllText(Path.Combine(target,"LiveMeter.exe"),"original");
  using(var locked=new FileStream(Path.Combine(target,"LiveMeter.exe"),FileMode.Open,FileAccess.Read,FileShare.Read))
   Reject(()=>AppUpdate.Install(root,target,m),"locked executable aborts install");
  Check(File.ReadAllText(Path.Combine(target,"LiveMeter.exe"))=="original","locked install keeps the original");
  Check(File.ReadAllText(Path.Combine(target,"livemeter-folder.txt"))=="keep-settings","failed update preserves settings");
 }
 var handler=new FakeHandler();using var http=new HttpClient(handler);
 var download=Path.Combine(root,"download");await AppUpdate.Download(http,new Uri("https://github.com/test"),download,4,CancellationToken.None);
 Check(File.ReadAllText(download)=="test","bounded download success");
 try{await AppUpdate.Download(http,new Uri("https://github.com/test"),download+"2",3,CancellationToken.None);throw new Exception("Accepted oversized download");}catch(InvalidDataException){Check(true,"oversized download rejected");}
 using var cancelled=new CancellationTokenSource();cancelled.Cancel();
 try{await AppUpdate.Download(http,new Uri("https://github.com/test"),download+"3",4,cancelled.Token);throw new Exception("Accepted cancelled download");}catch(OperationCanceledException){Check(true,"download cancellation");}
}
finally{Directory.Delete(root,true);}
Console.WriteLine($"{passed} update checks passed");
sealed class FakeHandler:HttpMessageHandler
{
 protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
 {token.ThrowIfCancellationRequested();return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent("test")});}
}
