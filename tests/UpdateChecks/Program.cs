using LiveMeter;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Net;
using System.Text;

int passed=0;
void Check(bool ok,string name){if(!ok)throw new Exception(name);passed++;Console.WriteLine("PASS "+name);}
void Reject(Action a,string name){try{a();}catch{Check(true,name);return;}throw new Exception("Accepted "+name);}
Check(AppUpdate.ParseVersion("v1.2.3")==new Version(1,2,3,0),"version normalization");
Reject(()=>AppUpdate.ParseVersion("1.2.3-beta"),"prerelease rejected");
foreach(var url in new[]{"http://gitlab.com/na-group9403544/livelog/a","https://evil.test/a","https://gitlab.com/other/repo/a","https://gitlab.com/na-group9403544/livelog-evil/a","https://user@gitlab.com/na-group9403544/livelog/a"})Reject(()=>AppUpdate.AssetUri(url),"foreign URL "+url);
var root=Path.Combine(Path.GetTempPath(),"LiveMeter-update-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
try
{
 var zipPath=Path.Combine(root,"update.zip");
 void Zip(string extra=null)
 {
  if(File.Exists(zipPath))File.Delete(zipPath);
  using var zip=ZipFile.Open(zipPath,ZipArchiveMode.Create);
  foreach(var f in new[]{"LiveMeter.exe","LICENSE","licenses/FreeType-LICENSE.txt","licenses/Pillow-LICENSE.txt","licenses/Gui-rasterizer.md"}.Concat(extra==null?Array.Empty<string>():new[]{extra}))
  {
   var e=zip.CreateEntry(f);using var output=e.Open();
   if(f=="LiveMeter.exe" && args.Length>0){using var input=File.OpenRead(args[0]);input.CopyTo(output);}else output.Write(Encoding.UTF8.GetBytes("fixture "+f));
  }
 }
 AppUpdate.Manifest Manifest()=>new("1.1.0","https://gitlab.com/na-group9403544/livelog/-/releases/v1.1.0/downloads/LiveMeter-win-x64.zip",Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(zipPath))),new FileInfo(zipPath).Length);
 Zip();var m=Manifest();Check(AppUpdate.ValidatePackage(zipPath,m).Length==5,"valid package");
 Reject(()=>AppUpdate.ValidatePackage(zipPath,m with{Size=m.Size+1}),"truncated package");
 Reject(()=>AppUpdate.ValidatePackage(zipPath,m with{Sha256=new string('0',64)}),"checksum mismatch");
 foreach(var extra in new[]{"../settings.txt","livemeter-folder.txt","licenses/../../evil.txt","licenses/evil.exe","LiveMeter.EXE"}){Zip(extra);Reject(()=>AppUpdate.ValidatePackage(zipPath,Manifest()),"archive rejects "+extra);}
 Zip();m=Manifest();
 if(args.Length>0)
 {
  var target=Path.Combine(root,"app");Directory.CreateDirectory(target);File.WriteAllText(Path.Combine(target,"LiveMeter.exe"),"original");File.WriteAllText(Path.Combine(target,"livemeter-folder.txt"),"keep-settings");
  AppUpdate.Install(root,target,m);
  Check(File.ReadAllBytes(Path.Combine(target,"LiveMeter.exe")).SequenceEqual(File.ReadAllBytes(args[0])),"install executable");
  Check(File.ReadAllText(Path.Combine(target,"livemeter-folder.txt"))=="keep-settings","preserve settings");
  Check(!Directory.Exists(Path.Combine(target,"update-backups")),"no retained backup directory");
  Check(!Directory.Exists(Path.Combine(target,"licenses")) && !File.Exists(Path.Combine(target,"LICENSE")),"legacy archive does not write license files");
  // Hold the running-app equivalent locked; licenses must roll back when final EXE replacement fails.
  var stage2=Path.Combine(root,"stage2");Directory.CreateDirectory(stage2);File.Copy(zipPath,Path.Combine(stage2,"update.zip"));
  File.WriteAllText(Path.Combine(target,"LICENSE"),"original-license");
  using(var locked=new FileStream(Path.Combine(target,"LiveMeter.exe"),FileMode.Open,FileAccess.Read,FileShare.Read))
   Reject(()=>AppUpdate.Install(stage2,target,m),"locked executable aborts install");
  Check(File.ReadAllText(Path.Combine(target,"LICENSE"))=="original-license","existing license left untouched");
  Check(File.ReadAllText(Path.Combine(target,"livemeter-folder.txt"))=="keep-settings","failed update preserves settings");
 }
 if(args.Length>1)
 {
  var real=args[1];var manifest=AppUpdate.ReadManifest(File.ReadAllText(Path.Combine(real,"LiveMeter-update.json")));
  Check(AppUpdate.ValidatePackage(Path.Combine(real,"LiveMeter-win-x64.zip"),manifest).Length==1,"real EXE-only PowerShell package validates");
 }
 var handler=new FakeHandler();using var http=new HttpClient(handler);
 var download=Path.Combine(root,"download");await AppUpdate.Download(http,new Uri("https://gitlab.com/test"),download,4,CancellationToken.None);
 Check(File.ReadAllText(download)=="test","bounded download success");
 try{await AppUpdate.Download(http,new Uri("https://gitlab.com/test"),download+"2",3,CancellationToken.None);throw new Exception("Accepted oversized download");}catch(InvalidDataException){Check(true,"oversized download rejected");}
 using var cancelled=new CancellationTokenSource();cancelled.Cancel();
 try{await AppUpdate.Download(http,new Uri("https://gitlab.com/test"),download+"3",4,cancelled.Token);throw new Exception("Accepted cancelled download");}catch(OperationCanceledException){Check(true,"download cancellation");}
}
finally{Directory.Delete(root,true);}
Console.WriteLine($"{passed} update checks passed");
sealed class FakeHandler:HttpMessageHandler
{
 protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
 {token.ThrowIfCancellationRequested();return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent("test")});}
}
