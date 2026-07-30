param(
    [ValidateSet('Debug','Release')]
    [string]$Configuration = 'Release',
    [switch]$Publish
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$dotnet = Join-Path $root '.dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }
$env:DOTNET_CLI_HOME = Join-Path $root '.dotnet-home'
$env:NUGET_PACKAGES = Join-Path $root '.nuget\packages'
$env:APPDATA = Join-Path $root '.appdata'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'

& $dotnet restore (Join-Path $root 'RemoteDesktopManager.sln') --configfile (Join-Path $root 'NuGet.Config')
if ($LASTEXITCODE -ne 0) { throw "restore 失败，退出码 $LASTEXITCODE" }

& $dotnet test (Join-Path $root 'RemoteDesktopManager.sln') --no-restore -c $Configuration
if ($LASTEXITCODE -ne 0) { throw "test 失败，退出码 $LASTEXITCODE" }

if ($Publish) {
    $appProject = Join-Path $root 'src\RemoteDesktopManager.App\RemoteDesktopManager.App.csproj'
    & $dotnet restore $appProject --runtime win-x64 `
        -p:SelfContained=true -p:PublishReadyToRun=true `
        --configfile (Join-Path $root 'NuGet.Config')
    if ($LASTEXITCODE -ne 0) { throw "publish restore 失败，退出码 $LASTEXITCODE" }
    & $dotnet publish $appProject `
        --no-restore -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=false -p:PublishReadyToRun=true `
        -o (Join-Path $root 'artifacts\publish\win-x64')
    if ($LASTEXITCODE -ne 0) { throw "publish 失败，退出码 $LASTEXITCODE" }
}
