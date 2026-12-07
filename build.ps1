# PodLink build script: redirect all caches to drive D:
#   .\build.ps1              build the solution (Debug)
#   .\build.ps1 -Publish     framework-dependent publish to .\publish (for local use)
#   .\build.ps1 -Installer   self-contained publish + Inno Setup installer in .\dist
param(
    [ValidateSet('Debug', 'Release')] [string]$Configuration = 'Debug',
    [switch]$Publish,
    [switch]$Installer,
    [string]$InnoSetup = 'D:\DevTools\InnoSetup\ISCC.exe'
)
$ErrorActionPreference = 'Stop'
$cache = 'D:\DevCache'
$env:NUGET_PACKAGES = "$cache\nuget\packages"
$env:NUGET_HTTP_CACHE_PATH = "$cache\nuget\http-cache"
$env:NUGET_PLUGINS_CACHE_PATH = "$cache\nuget\plugins-cache"
$env:DOTNET_CLI_HOME = "$cache\dotnet-home"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'

Set-Location $PSScriptRoot

if ($Installer) {
    if (-not (Test-Path $InnoSetup)) { throw "Inno Setup compiler not found: $InnoSetup" }
    $version = ([xml](Get-Content Directory.Build.props -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
    $payload = Join-Path $PSScriptRoot 'artifacts\installer-payload'
    if (Test-Path $payload) { Remove-Item $payload -Recurse -Force }

    # Self-contained: end users do not need to install the .NET runtime
    dotnet publish src\PodLink.App\PodLink.App.csproj -c Release -r win-x64 --self-contained true -o $payload
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    Get-ChildItem $payload -Filter *.pdb | Remove-Item

    & (Join-Path $PSScriptRoot 'tools\make-installer-art.ps1')
    & $InnoSetup /Qp "/DAppVersion=$version" installer\PodLink.iss
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    # Portable zip (same self-contained payload; settings/logs go to .\data next to the exe)
    $zip = Join-Path $PSScriptRoot "dist\PodLink-$version-win-x64-portable.zip"
    if (Test-Path $zip) { Remove-Item $zip }
    Compress-Archive -Path "$payload\*" -DestinationPath $zip -CompressionLevel Optimal

    # SHA-256 checksums for the release assets
    $assets = Get-ChildItem dist -File | Where-Object { $_.Name -like "PodLink-*$version*" -and $_.Extension -in '.exe', '.zip' }
    $assets | ForEach-Object { "$((Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLower())  $($_.Name)" } |
        Set-Content (Join-Path $PSScriptRoot "dist\SHA256SUMS-$version.txt") -Encoding ascii
    $assets | ForEach-Object { "asset: $($_.FullName)  ($([math]::Round($_.Length / 1MB, 1)) MB)" }
    exit 0
}

if ($Publish) {
    dotnet publish src\PodLink.App\PodLink.App.csproj -c Release -r win-x64 --self-contained false -o publish
} else {
    dotnet build PodLink.slnx -c $Configuration
}
exit $LASTEXITCODE
