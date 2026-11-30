$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
Push-Location $root
try {
    & dotnet build LiveMeter.csproj -c Release --disable-build-servers -p:UseSharedCompilation=false
    if ($LASTEXITCODE -ne 0) { throw 'LiveMeter build failed.' }
    & dotnet build tests/InputLanguageChecks/InputLanguageChecks.csproj -c Release --disable-build-servers -p:UseSharedCompilation=false
    if ($LASTEXITCODE -ne 0) { throw 'Input language checks build failed.' }
    $app = Join-Path $root 'bin\Release\net10.0-windows10.0.19041.0\win-x64\LiveMeter.dll'
    $appConfig = Get-Content -LiteralPath ([IO.Path]::ChangeExtension($app, 'runtimeconfig.json')) -Raw | ConvertFrom-Json
    $checkDir = Join-Path $PSScriptRoot 'bin\Release\net10.0-windows10.0.19041.0'
    $check = Join-Path $checkDir 'InputLanguageChecks.dll'
    $config = Get-Content -LiteralPath (Join-Path $checkDir 'InputLanguageChecks.runtimeconfig.json') -Raw | ConvertFrom-Json
    # The published app is self-contained; use the test framework host with the
    # app's real runtime properties instead of copying/embedding its runtime.
    $config.runtimeOptions.configProperties = $appConfig.runtimeOptions.configProperties
    if ($config.runtimeOptions.configProperties.'System.Globalization.Invariant' -ne $false) { throw 'App still uses invariant globalization.' }
    $fixed = Join-Path $checkDir 'application.runtimeconfig.json'
    $config | ConvertTo-Json -Depth 20 | Set-Content -LiteralPath $fixed -Encoding UTF8
    $config.runtimeOptions.configProperties.'System.Globalization.Invariant' = $true
    $old = Join-Path $checkDir 'old-invariant.runtimeconfig.json'
    $config | ConvertTo-Json -Depth 20 | Set-Content -LiteralPath $old -Encoding UTF8
    & dotnet exec --runtimeconfig $old $check $app --expect-invariant-rejection
    if ($LASTEXITCODE -ne 0) { throw 'Old-setting negative control failed.' }
    & dotnet exec --runtimeconfig $fixed $check $app
    if ($LASTEXITCODE -ne 0) { throw 'Input language regression failed.' }
} finally { Pop-Location }
