param(
    [Parameter(Mandatory=$true)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version,
    [switch]$LegacyUpdaterBridge
)
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot -Parent
$releaseRoot = Join-Path $repoRoot "release/$Version"
if (Test-Path -LiteralPath $releaseRoot) { throw "Release output already exists: $releaseRoot. Choose a new version or move the old output." }
$payload = Join-Path $releaseRoot 'payload'
New-Item -ItemType Directory -Path $payload -Force | Out-Null
& dotnet publish (Join-Path $repoRoot 'LiveMeter.csproj') -c Release -o $payload "-p:Version=$Version" --disable-build-servers -p:UseSharedCompilation=false
if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }
# Only distributable files: never include settings, logs, credentials, PDBs or old builds.
Get-ChildItem -LiteralPath $payload -File | Where-Object Name -NotIn @('LiveMeter.exe') | Remove-Item
$package = Join-Path $releaseRoot 'LiveMeter-win-x64.zip'
Add-Type -AssemblyName System.IO.Compression.FileSystem
Add-Type -AssemblyName System.IO.Compression
$archive = [IO.Compression.ZipFile]::Open($package, [IO.Compression.ZipArchiveMode]::Create)
try {
    $packageFiles = @(@{ Source = (Join-Path $payload 'LiveMeter.exe'); Entry = 'LiveMeter.exe' })
    if ($LegacyUpdaterBridge) {
        # Older updaters require these exact ZIP entries before they can run the
        # new updater. Read from source so the published app folder stays EXE-only.
        $packageFiles += @(
            @{ Source = (Join-Path $repoRoot 'LICENSE'); Entry = 'LICENSE' },
            @{ Source = (Join-Path $repoRoot 'gui-native/FreeType-LICENSE.txt'); Entry = 'licenses/FreeType-LICENSE.txt' },
            @{ Source = (Join-Path $repoRoot 'gui-native/Pillow-LICENSE.txt'); Entry = 'licenses/Pillow-LICENSE.txt' },
            @{ Source = (Join-Path $repoRoot 'gui-native/README.md'); Entry = 'licenses/Gui-rasterizer.md' }
        )
    }
    foreach ($file in $packageFiles) {
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.Source, $file.Entry) | Out-Null
    }
} finally { $archive.Dispose() }
$manifest = [ordered]@{
    version = $Version
    url = "https://gitlab.com/na-group9403544/livelog/-/releases/v$Version/downloads/LiveMeter-win-x64.zip"
    sha256 = (Get-FileHash -LiteralPath $package -Algorithm SHA256).Hash.ToLowerInvariant()
    size = (Get-Item -LiteralPath $package).Length
}
$manifest | ConvertTo-Json | Set-Content -Encoding utf8 (Join-Path $releaseRoot 'LiveMeter-update.json')
Write-Output "Prepared $releaseRoot (not uploaded)."
if ($LegacyUpdaterBridge) { Write-Output 'Legacy updater bridge: ZIP includes external license documents for older clients.' }
Write-Output "Create GitLab release v$Version and add these two asset links with matching direct asset paths:"
Write-Output '/LiveMeter-win-x64.zip'
Write-Output '/LiveMeter-update.json (link name: LiveMeter-update.json)'
