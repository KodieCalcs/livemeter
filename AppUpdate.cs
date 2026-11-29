using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace LiveMeter;

// Shared by the downloader and the separate installer process. Each GitHub release has
// one asset, LiveMeter.exe (licenses are embedded); its size and SHA-256 come from
// GitHub's release API. Account data, logs and settings are never touched.
static class AppUpdate
{
    internal const string Project = "https://github.com/kaysanna/livemeter";
    internal const string Latest = "https://api.github.com/repos/kaysanna/livemeter/releases/latest";
    internal const string AssetName = "LiveMeter.exe";
    internal const string StagedExe = "update.exe";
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
                    // Downloaders and installers keep this shared lease open, even
                    // while an update waits days for its owning app to close.
                    using(var lease=new FileStream(Path.Combine(dir,"active.lease"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None)){}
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
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme != "https" || !uri.IsDefaultPort ||
            uri.Host != "github.com" || !uri.AbsolutePath.StartsWith("/kaysanna/livemeter/releases/download/", StringComparison.Ordinal) ||
            uri.UserInfo.Length != 0 || uri.Fragment.Length != 0 || uri.Query.Length != 0)
            throw new InvalidDataException("Update link does not belong to the LiveMeter GitHub repository.");
        return uri;
    }
    /// <summary>Reads GitHub's latest-release JSON into the manifest the installer checks against.</summary>
    internal static Manifest FromRelease(JsonElement root)
    {
        var tag=root.GetProperty("tag_name").GetString();
        if((root.TryGetProperty("draft",out var draft)&&draft.GetBoolean())||(root.TryGetProperty("prerelease",out var pre)&&pre.GetBoolean()))
            throw new InvalidDataException("Latest release is not a final release.");
        var assets=root.GetProperty("assets").EnumerateArray().Where(a=>a.GetProperty("name").GetString()==AssetName).ToList();
        if(assets.Count!=1)throw new InvalidDataException("Release has no single "+AssetName+".");
        var asset=assets[0];
        var digest=asset.TryGetProperty("digest",out var d)&&d.ValueKind==JsonValueKind.String?d.GetString():null;
        if(digest==null||!digest.StartsWith("sha256:",StringComparison.Ordinal))throw new InvalidDataException("Release asset has no SHA-256 digest.");
        var m=new Manifest(ParseVersion(tag).ToString(3),asset.GetProperty("browser_download_url").GetString(),digest.Substring(7),asset.GetProperty("size").GetInt64());
        return ReadManifest(JsonSerializer.Serialize(m));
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
    internal static void ValidateExecutable(string exePath, Manifest manifest)
    {
        var info=new FileInfo(exePath);
        if(info.Length != manifest.Size)throw new InvalidDataException("Update download is incomplete.");
        using var input=File.OpenRead(exePath);
        if(input.ReadByte()!=77 || input.ReadByte()!=90)throw new InvalidDataException("Invalid Windows executable.");
        input.Position=0;
        if(!Convert.ToHexString(SHA256.HashData(input)).Equals(manifest.Sha256,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Update checksum does not match.");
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
    // Prepare and validate beside the installed EXE, then replace it in one same-volume
    // rename. A failed replacement leaves the original EXE intact; no backup is retained.
    internal static void Install(string stage,string target,Manifest manifest)
    {
        target=Path.GetFullPath(target);
        CheckDirectory(target);
        CheckDirectory(stage);
        var executable=Path.Combine(target,"LiveMeter.exe");
        if(!File.Exists(executable))throw new IOException("Original LiveMeter executable was not found.");
        if((File.GetAttributes(executable)&FileAttributes.ReparsePoint)!=0)
            throw new IOException("Cannot replace a linked file.");
        var staged=Path.Combine(stage,StagedExe);
        ValidateExecutable(staged,manifest);
        var temp=executable+".update-"+Guid.NewGuid().ToString("N");
        try
        {
            File.Copy(staged,temp,false);
            ValidateExecutable(temp,manifest); // the copy beside the app is the file that gets installed
            var incoming=System.Diagnostics.FileVersionInfo.GetVersionInfo(temp).FileVersion;
            if(ParseVersion(incoming)!=ParseVersion(manifest.Version))
                throw new InvalidDataException("Executable version does not match release.");
            CheckDirectory(target);
            if((File.GetAttributes(executable)&FileAttributes.ReparsePoint)!=0)
                throw new IOException("Cannot replace a linked file.");
            File.Move(temp,executable,true);
        }
        finally
        {
            // Cleanup must not hide the original validation/replacement error.
            try{if(File.Exists(temp))File.Delete(temp);}catch{}
        }
    }
    internal static void CheckDirectory(string path)
    {
        for(var dir=new DirectoryInfo(path);dir!=null;dir=dir.Parent)
            if((dir.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("Cannot update through a redirected directory.");
    }
}
