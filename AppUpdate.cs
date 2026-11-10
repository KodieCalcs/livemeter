using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace LiveMeter;

// Shared by the downloader and the separate installer process. Packages contain only
// the executable and license files; account data, logs and settings are never copied.
static class AppUpdate
{
    internal const string Project = "https://gitlab.com/na-group9403544/livelog";
    internal const string Latest = "https://gitlab.com/api/v4/projects/na-group9403544%2Flivelog/releases/permalink/latest";
    internal const long MaxPackage = 200 * 1024 * 1024;
    internal static string StageRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LiveMeter","Updates");
    internal static void CleanupStages()
    {
        try
        {
            if(!Directory.Exists(StageRoot))return;
            CheckDirectory(StageRoot);
            foreach(var dir in Directory.GetDirectories(StageRoot))
            {
                if(!Guid.TryParseExact(Path.GetFileName(dir),"N",out _))continue;
                if(!File.Exists(Path.Combine(dir,"completed")) && Directory.GetLastWriteTimeUtc(dir)>DateTime.UtcNow.AddDays(-1))continue;
                try
                {
                    CheckDirectory(dir);
                    if(Directory.EnumerateFileSystemEntries(dir,"*",SearchOption.AllDirectories).Any(p=>(File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0))continue;
                    Directory.Delete(dir,true);
                }
                catch{}
            }
        }
        catch{}
    }
    internal sealed record Manifest(string Version, string Url, string Sha256, long Size);
    internal static Version Current => typeof(AppUpdate).Assembly.GetName().Version;
    internal static Version ParseVersion(string text)
    {
        if (!Version.TryParse(text?.TrimStart('v'), out var v) || v.Major < 0 || v.Minor < 0)
            throw new InvalidDataException("Invalid update version.");
        return new Version(v.Major, v.Minor, Math.Max(0,v.Build), Math.Max(0,v.Revision));
    }
    internal static Uri AssetUri(string text)
    {
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            uri.Host != "gitlab.com" || !uri.AbsolutePath.StartsWith("/na-group9403544/livelog/", StringComparison.Ordinal) ||
            uri.UserInfo.Length != 0 || uri.Fragment.Length != 0)
            throw new InvalidDataException("Update link does not belong to the LiveMeter GitLab project.");
        return uri;
    }
    internal static Manifest ReadManifest(string json)
    {
        var m = JsonSerializer.Deserialize<Manifest>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive=true })
            ?? throw new InvalidDataException("Empty update manifest.");
        ParseVersion(m.Version); AssetUri(m.Url);
        if (m.Size < 1 || m.Size > MaxPackage || m.Sha256?.Length != 64 || !m.Sha256.All(Uri.IsHexDigit))
            throw new InvalidDataException("Invalid update size or checksum.");
        return m;
    }
    internal static string[] ValidatePackage(string zipPath, Manifest manifest)
    {
        var info=new FileInfo(zipPath);
        if(info.Length != manifest.Size)throw new InvalidDataException("Update download is incomplete.");
        using(var input=File.OpenRead(zipPath))
            if(!Convert.ToHexString(SHA256.HashData(input)).Equals(manifest.Sha256,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Update checksum does not match.");
        using var zip=ZipFile.OpenRead(zipPath);
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase); long total=0;
        foreach(var e in zip.Entries)
        {
            var name=e.FullName;
            bool license=name.StartsWith("licenses/",StringComparison.Ordinal) && name.Length>9 &&
                name[9..].IndexOfAny(new[]{'/','\\',':'})<0 && name[9..] is not "." and not ".." &&
                (name.EndsWith(".txt",StringComparison.OrdinalIgnoreCase)||name.EndsWith(".md",StringComparison.OrdinalIgnoreCase));
            if(name!="LiveMeter.exe" && name!="LICENSE" && !license)throw new InvalidDataException("Unexpected file in update: "+name);
            if(!names.Add(name) || e.Length<1 || e.Length>MaxPackage || (total+=e.Length)>MaxPackage)
                throw new InvalidDataException("Invalid update archive.");
        }
        if(!names.Contains("LiveMeter.exe") || !names.Contains("LICENSE") || !names.Contains("licenses/FreeType-LICENSE.txt") ||
            !names.Contains("licenses/Pillow-LICENSE.txt") || !names.Contains("licenses/Gui-rasterizer.md"))
            throw new InvalidDataException("Update is missing executable or licenses.");
        return names.ToArray();
    }
    internal static async Task Download(HttpClient http, Uri url, string path, long limit, CancellationToken token, Action<long> progress=null)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));token=timeout.Token;
        using var response=await http.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,token);
        response.EnsureSuccessStatusCode();
        if(response.Content.Headers.ContentLength is long length && length>limit)throw new InvalidDataException("Update is too large.");
        await using var input=await response.Content.ReadAsStreamAsync(token);
        await using var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true);
        byte[] buffer=new byte[65536];long total=0;int read;
        while((read=await input.ReadAsync(buffer,token))>0)
        {
            total+=read;if(total>limit)throw new InvalidDataException("Update is too large.");
            await output.WriteAsync(buffer.AsMemory(0,read),token);progress?.Invoke(total);
        }
    }
    // Backup first, replace only allowlisted files, roll back the complete set on failure.
    internal static void Install(string stage,string target,Manifest manifest)
    {
        target=Path.GetFullPath(target);
        CheckDirectory(target);
        if(!File.Exists(Path.Combine(target,"LiveMeter.exe")))throw new IOException("Original LiveMeter executable was not found.");
        var files=ValidatePackage(Path.Combine(stage,"update.zip"),manifest);
        var payload=Path.Combine(stage,"payload");Directory.CreateDirectory(payload);
        using(var zip=ZipFile.OpenRead(Path.Combine(stage,"update.zip")))
            foreach(var file in files)
            {
                var path=Path.Combine(payload,file.Replace('/',Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                zip.GetEntry(file).ExtractToFile(path,false);
            }
        var incoming=System.Diagnostics.FileVersionInfo.GetVersionInfo(Path.Combine(payload,"LiveMeter.exe")).FileVersion;
        if(ParseVersion(incoming)!=ParseVersion(manifest.Version))throw new InvalidDataException("Executable version does not match release.");
        if(File.ReadAllBytes(Path.Combine(payload,"LiveMeter.exe")).Take(2).SequenceEqual(new byte[]{77,90})==false)
            throw new InvalidDataException("Invalid Windows executable.");
        var backup=Path.Combine(target,"update-backups",DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N"));
        if(Directory.Exists(Path.Combine(target,"licenses")))CheckDirectory(Path.Combine(target,"licenses"));
        if(Directory.Exists(Path.Combine(target,"update-backups")))CheckDirectory(Path.Combine(target,"update-backups"));
        Directory.CreateDirectory(backup);
        var existed=new HashSet<string>();
        foreach(var file in files)
        {
            string path=Path.Combine(target,file),copy=Path.Combine(backup,file);
            if(File.Exists(path)){Directory.CreateDirectory(Path.GetDirectoryName(copy));File.Copy(path,copy);existed.Add(file);}
        }
        var touched=new List<string>();
        try
        {
            foreach(var file in files.OrderBy(f=>f=="LiveMeter.exe"?1:0))
            {
                var path=Path.Combine(target,file);Directory.CreateDirectory(Path.GetDirectoryName(path));
                // Refuse reparse points so a redirected licenses folder cannot change outside files.
                for(var dir=new DirectoryInfo(Path.GetDirectoryName(path));dir!=null;dir=dir.Parent)
                    if((dir.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("Cannot update through a redirected directory.");
                if(File.Exists(path)&&(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException("Cannot replace a linked file.");
                var temp=path+".update-"+Guid.NewGuid().ToString("N");
                try{File.Copy(Path.Combine(payload,file),temp);touched.Add(file);File.Move(temp,path,true);}
                finally{if(File.Exists(temp))File.Delete(temp);}
            }
        }
        catch(Exception failure)
        {
            var errors=new List<Exception>{failure};
            foreach(var file in touched.AsEnumerable().Reverse())
                try{if(existed.Contains(file))File.Copy(Path.Combine(backup,file),Path.Combine(target,file),true);else File.Delete(Path.Combine(target,file));}
                catch(Exception ex){errors.Add(ex);}
            throw new AggregateException("Update failed; previous files were restored where possible. Backup: "+backup,errors);
        }
    }
    internal static void CheckDirectory(string path)
    {
        for(var dir=new DirectoryInfo(path);dir!=null;dir=dir.Parent)
            if((dir.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("Cannot update through a redirected directory.");
    }
}
