# Builds LiveMeter and publishes it as the newest GitHub release.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File scripts/publish-github.ps1
#
# Each release has exactly one asset, LiveMeter.exe. The app's updater reads its size
# and SHA-256 digest from GitHub's release API, so there is no ZIP, manifest or key.
# Older releases stay published (GitHub has no storage limit for release assets).
#
# Before running: bump <Version> in LiveMeter.csproj, commit, and push to github/main.
# -Exe publishes an already built LiveMeter.exe (it must report the csproj version).
param([string]$Exe)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$repo = 'kaysanna/livemeter'
$asset = 'LiveMeter.exe'

# ── version and source checks ──
$match = Select-String -LiteralPath (Join-Path $root 'LiveMeter.csproj') -Pattern '<Version>(\d+\.\d+\.\d+)</Version>' | Select-Object -First 1
if (-not $match) { throw 'No <Version> in LiveMeter.csproj.' }
$version = [Version]$match.Matches[0].Groups[1].Value
$tag = 'v' + $version.ToString(3)
git -C $root fetch -q github
if ($LASTEXITCODE -ne 0) { throw 'git fetch github failed (add the remote: git remote add github https://github.com/kaysanna/livemeter.git).' }
if (git -C $root status --porcelain --untracked-files=no) { throw 'Commit your changes before releasing.' }
$commit = (git -C $root rev-parse HEAD).Trim()
if ($commit -ne (git -C $root rev-parse github/main).Trim()) { throw 'Push to github/main before releasing (HEAD differs from github/main).' }

# ── build (same command as package-release.ps1) ──
if (-not $Exe) {
    $out = Join-Path $root "release/$($version.ToString(3))/github"
    if (Test-Path -LiteralPath $out) { throw "Release output already exists: $out" }
    New-Item -ItemType Directory -Force $out | Out-Null
    & dotnet publish (Join-Path $root 'LiveMeter.csproj') -c Release -o $out "-p:Version=$($version.ToString(3))" --disable-build-servers -p:UseSharedCompilation=false
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
    $Exe = Join-Path $out $asset
}
$Exe = (Resolve-Path -LiteralPath $Exe).Path
$built = [Version](Get-Item -LiteralPath $Exe).VersionInfo.FileVersion
if ($built.ToString(3) -ne $version.ToString(3)) { throw "$Exe is version $built, csproj says $version." }
$product = (Get-Item -LiteralPath $Exe).VersionInfo.ProductVersion
if ($product -notlike "*+$commit") { throw "$Exe was built from another commit ($product)." }
$hash = (Get-FileHash -LiteralPath $Exe).Hash.ToLowerInvariant()
$size = (Get-Item -LiteralPath $Exe).Length

# ── GitHub token: GITHUB_TOKEN, then gh ──
$token = $env:GITHUB_TOKEN
if (-not $token) {
    $gh = Get-Command gh -ErrorAction SilentlyContinue
    if (-not $gh -and (Test-Path 'C:\Program Files\GitHub CLI\gh.exe')) { $gh = 'C:\Program Files\GitHub CLI\gh.exe' }
    if ($gh) { $token = (& $gh auth token 2>$null) }
}
if (-not $token) { throw 'GitHub authentication is required (run gh auth login).' }

$headers = @{ Authorization = ('Bearer ' + $token); Accept = 'application/vnd.github+json'; 'X-GitHub-Api-Version' = '2022-11-28'; 'User-Agent' = 'LiveMeter-release' }
$api = "https://api.github.com/repos/$repo/releases"
try {
    $releases = @(); $page = 1
    # Windows PowerShell returns a JSON array as one object; the pipeline unrolls it (an empty array becomes nothing)
    do { $batch = @(Invoke-RestMethod ($api + '?per_page=100&page=' + $page) -Headers $headers | ForEach-Object { $_ }); $releases += $batch; $page++ } while ($batch.Count -eq 100)
    foreach ($existing in $releases) {
        if (-not $existing.tag_name -or $existing.draft -or $existing.prerelease) { continue }
        $other = [Version]($existing.tag_name.TrimStart('v'))
        if ($other -gt $version) { throw 'A newer version is already published; refusing to replace it.' }
        if ($other -eq $version) { throw "$tag is already published. Bump the version first." }
    }
    $release = $releases | Where-Object { $_.tag_name -eq $tag -and $_.draft } | Select-Object -First 1
    if (-not $release) {
        $body = @{
            tag_name = $tag; target_commitish = $commit; name = ('LiveMeter ' + $version.ToString(3)); draft = $true; prerelease = $false
            body = "Download **LiveMeter.exe** below and run it. No installer or ZIP needed. Installed copies update themselves.`n`nSHA-256: ``$hash``"
        } | ConvertTo-Json
        $release = Invoke-RestMethod $api -Method Post -Headers $headers -ContentType 'application/json' -Body $body
    }
    $uploaded = @($release.assets) | Where-Object { $_.name -eq $asset } | Select-Object -First 1
    if (-not $uploaded) {
        $upload = ($release.upload_url -split '\{')[0] + '?name=' + $asset
        $uploaded = Invoke-RestMethod $upload -Method Post -Headers $headers -ContentType 'application/octet-stream' -InFile $Exe -TimeoutSec 900
    }
    if ($uploaded.size -ne $size -or $uploaded.digest -ne ('sha256:' + $hash)) { throw 'Uploaded EXE does not match the local build; the release was left as a draft.' }
    $release = Invoke-RestMethod ($api + '/' + $release.id) -Headers $headers
    if (@($release.assets).Count -ne 1 -or $release.assets[0].name -ne $asset) { throw 'Expected exactly one EXE asset; the release was left as a draft.' }
    if ($release.draft) {
        $release = Invoke-RestMethod ($api + '/' + $release.id) -Method Patch -Headers $headers -ContentType 'application/json' -Body '{"draft":false,"make_latest":"true"}'
    }
} finally { $headers.Authorization = $null; $token = $null }

# ── what installed copies will see: the public API and the public download ──
$public = @{ Accept = 'application/vnd.github+json'; 'User-Agent' = 'LiveMeter-release' }
$latest = Invoke-RestMethod "$api/latest" -Headers $public
if ($latest.tag_name -ne $tag) { throw "Public latest release is $($latest.tag_name), not $tag." }
$check = $latest.assets | Where-Object { $_.name -eq $asset }
$download = Join-Path ([IO.Path]::GetTempPath()) ("LiveMeter-check-" + [Guid]::NewGuid().ToString('N') + '.exe')
try {
    Invoke-WebRequest $check.browser_download_url -OutFile $download -TimeoutSec 900 -UseBasicParsing
    if ((Get-FileHash -LiteralPath $download).Hash.ToLowerInvariant() -ne $hash) { throw 'Public download differs from the local build.' }
} finally { Remove-Item -LiteralPath $download -ErrorAction SilentlyContinue }
Write-Output ('Published ' + $release.html_url + ' (' + $asset + ', sha256 ' + $hash + '); public download verified.')
