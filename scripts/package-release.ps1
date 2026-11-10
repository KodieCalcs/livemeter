param(
    [Parameter(Mandatory=$true)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version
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
Get-ChildItem -LiteralPath $payload -File | Where-Object Name -NotIn @('LiveMeter.exe','LICENSE') | Remove-Item
$package = Join-Path $releaseRoot 'LiveMeter-win-x64.zip'
Add-Type -AssemblyName System.IO.Compression.FileSystem
Add-Type -AssemblyName System.IO.Compression
$archive = [IO.Compression.ZipFile]::Open($package, [IO.Compression.ZipArchiveMode]::Create)
try {
    $packageFiles = @((Join-Path $payload 'LiveMeter.exe'), (Join-Path $payload 'LICENSE')) + @(Get-ChildItem -LiteralPath (Join-Path $payload 'licenses') -File | ForEach-Object FullName)
    foreach ($file in $packageFiles) {
        $entryName = $file.Substring($payload.Length + 1).Replace('\', '/')
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file, $entryName) | Out-Null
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
Write-Output "Create GitLab release v$Version and add these two asset links with matching direct asset paths:"
Write-Output '/LiveMeter-win-x64.zip'
Write-Output '/LiveMeter-update.json (link name: LiveMeter-update.json)'
