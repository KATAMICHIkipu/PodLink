# PodLink build script: redirect all caches to drive D:
param(
    [ValidateSet('Debug', 'Release')] [string]$Configuration = 'Debug',
    [switch]$Publish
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
if ($Publish) {
    dotnet publish src\PodLink.App\PodLink.App.csproj -c Release -r win-x64 --self-contained false -o publish
} else {
    dotnet build PodLink.slnx -c $Configuration
}
exit $LASTEXITCODE
