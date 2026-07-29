param(
    [Parameter(Mandatory = $true)]
    [string]$Tag,

    [string]$ProjectPath = ".\src\RemoteDesktopManager.App\RemoteDesktopManager.App.csproj",

    [string]$InstallerPath = ".\installer\RemoteDesktopManager.iss"
)

$ErrorActionPreference = "Stop"

if ($Tag -cnotmatch '^v(?<version>[0-9]+\.[0-9]+\.[0-9]+)$') {
    throw "Release tag must strictly match vMAJOR.MINOR.PATCH: ${Tag}"
}

$tagVersion = $Matches.version

[xml]$project = Get-Content -LiteralPath $ProjectPath -Raw
$projectVersionNodes = @(
    $project.SelectNodes('//*') | Where-Object {
        [string]::Equals($_.LocalName, 'Version', [System.StringComparison]::OrdinalIgnoreCase)
    }
)
if ($projectVersionNodes.Count -ne 1 -or $projectVersionNodes[0].Name -cne 'Version') {
    throw "The project must contain exactly one correctly-cased Version element; found $($projectVersionNodes.Count): $ProjectPath"
}

$projectVersion = ([string]$projectVersionNodes[0].InnerText).Trim()
if ($projectVersion -cnotmatch '^[0-9]+\.[0-9]+\.[0-9]+$') {
    throw "The project Version must strictly match MAJOR.MINOR.PATCH using ASCII digits: $ProjectPath"
}

$installerText = Get-Content -LiteralPath $InstallerPath -Raw
$installerDefinitionPattern = '(?m)^\s*#define\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)\b.*$'
$installerDefinitions = @(
    [regex]::Matches($installerText, $installerDefinitionPattern) | Where-Object {
        [string]::Equals($_.Groups['name'].Value, 'MyAppVersion', [System.StringComparison]::OrdinalIgnoreCase)
    }
)
$installerVersionPattern = '^\s*#define\s+MyAppVersion\s+"(?<version>[0-9]+\.[0-9]+\.[0-9]+)"\s*$'
if ($installerDefinitions.Count -ne 1 -or
    $installerDefinitions[0].Groups['name'].Value -cne 'MyAppVersion' -or
    $installerDefinitions[0].Value -cnotmatch $installerVersionPattern) {
    throw "The installer must contain exactly one correctly-cased '#define MyAppVersion `"x.y.z`"' line; found $($installerDefinitions.Count): $InstallerPath"
}

$installerVersion = $Matches.version
if ($projectVersion -ne $tagVersion -or $installerVersion -ne $tagVersion) {
    throw "Version mismatch: tag=$tagVersion, csproj=$projectVersion, installer=$installerVersion"
}

$assetName = "RDP-Manager-Setup-$tagVersion-x64.exe"
if ($env:GITHUB_OUTPUT) {
    "version=$tagVersion" | Out-File -LiteralPath $env:GITHUB_OUTPUT -Encoding utf8 -Append
    "asset_name=$assetName" | Out-File -LiteralPath $env:GITHUB_OUTPUT -Encoding utf8 -Append
}

Write-Host "Version verification passed: $tagVersion; asset: $assetName"
