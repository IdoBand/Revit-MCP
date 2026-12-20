param([ValidatePattern('^\d+\.\d+\.\d+$')][string]$BuildVersion)
$ErrorActionPreference = 'Stop'
$versionArgs = @()
if ($BuildVersion) { $versionArgs = @("-p:Version=$BuildVersion") }

function Invoke-ReleaseBuild($Project, $Configuration, $Destination) {
    dotnet build $Project -c $Configuration @versionArgs -p:SkipAddinDeploy=true "-p:OutputPath=$Destination"
    if ($LASTEXITCODE) { throw "Build failed for $Project ($Configuration)." }
}

# Isolate each run from stale files in developer build folders.
$stage = Join-Path $PSScriptRoot "obj\stage-$([Guid]::NewGuid())"
Invoke-ReleaseBuild "$PSScriptRoot\..\RevitMCP.Gateway\RevitMCP.Gateway.csproj" Release "$stage\Gateway"
foreach ($year in 2019..2027) {
    Invoke-ReleaseBuild "$PSScriptRoot\..\RevitMCP\RevitMCP.csproj" "Release-Revit$year" "$stage\$year"
}
dotnet build "$PSScriptRoot\RevitMCP.Installer.wixproj" -c Release @versionArgs "-p:PayloadRoot=$stage"
if ($LASTEXITCODE) { throw 'MSI build failed.' }

$resolvedStage = (Resolve-Path -LiteralPath $stage).Path
if ($resolvedStage -eq $stage -and (Split-Path $resolvedStage) -eq "$PSScriptRoot\obj") {
    Remove-Item -LiteralPath $resolvedStage -Recurse -Force
}
