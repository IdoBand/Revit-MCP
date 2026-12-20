param([Parameter(Mandatory)][string]$Output, [string]$PayloadRoot, [Parameter(Mandatory)][string]$ExpectedVersion)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$gateway = if ($PayloadRoot) { "$PayloadRoot\Gateway" } else { "$root\RevitMCP.Gateway\bin\Release\net10.0" }

function Write-PayloadDirectory($Path, $Id, $Parents) {
    # Stable registry key paths let MSI track files installed in the user profile.
    $items = Get-ChildItem -LiteralPath $Path
    $files = $items | Where-Object {
        !$_.PSIsContainer -and ($Id -eq "GatewayDir" -or $_.Name -notlike "RevitMCP.Gateway*") -and $_.Name -notmatch '(^RevitAPI.*\.dll$|\.pdb$|\.xml$)'
    }
    $hash = [Security.Cryptography.SHA256]::Create()
    try {
        $bytes = $hash.ComputeHash([Text.Encoding]::UTF8.GetBytes("RevitMCP/$Id"))
        $guid = [Guid]::new([byte[]]$bytes[0..15])
    } finally { $hash.Dispose() }
    "<Component Guid=""$guid"" Id=""C$Id"" Directory=""$Id"">"
    "<RegistryValue Root=""HKCU"" Key=""Software\Revit MCP\Installer"" Name=""$Id"" Type=""integer"" Value=""1"" KeyPath=""yes"" />"
    foreach ($dir in @($Id) + $Parents) {
        "<RemoveFolder Id=""Clean$dir"" Directory=""$dir"" On=""uninstall"" />"
    }
    foreach ($file in $files) {
        $source = [Security.SecurityElement]::Escape($file.FullName)
        "<File Source=""$source"" />"
    }
    '</Component>'
    foreach ($child in $items | Where-Object { $_.PSIsContainer -and $_.Name -notin 'win-arm64','win-x86' }) {
        $childId = $Id + '_' + ($child.Name -replace '[^A-Za-z0-9_]', '_')
        $name = [Security.SecurityElement]::Escape($child.Name)
        $script:directories.Add("<DirectoryRef Id=""$Id""><Directory Id=""$childId"" Name=""$name"" /></DirectoryRef>")
        Write-PayloadDirectory $child.FullName $childId @()
    }
}

function Write-PayloadGroup($Group, $Id, $Path, $Required, $Parents) {
    foreach ($name in $Required) {
        if (!(Test-Path -LiteralPath "$Path\$name" -PathType Leaf)) {
            throw "Missing $Path\$name. Build all Release configurations before packaging."
        }
    }
    $assembly = if ($Group -eq 'GatewayFiles') { 'RevitMCP.Gateway.dll' } else { 'RevitMCP.dll' }
    $actual = [Reflection.AssemblyName]::GetAssemblyName("$Path\$assembly").Version.ToString(3)
    if ($actual -ne $ExpectedVersion) {
        throw "$Path\$assembly is version $actual. Run Build.ps1 to rebuild all payloads for $ExpectedVersion."
    }
    "<ComponentGroup Id=""$Group"">"
    Write-PayloadDirectory $Path $Id $Parents
    '</ComponentGroup>'
}

$directories = [Collections.Generic.List[string]]::new()
& {
    '<Wix xmlns="http://wixtoolset.org/schemas/v4/wxs"><Fragment>'
    Write-PayloadGroup GatewayFiles GatewayDir $gateway @(
        'RevitMCP.Gateway.exe','RevitMCP.Gateway.dll','RevitMCP.Gateway.runtimeconfig.json','RevitMCP.Gateway.deps.json'
    ) @('InstallDir','AddinsDir','RegistrationDir','RevitDir','AutodeskDir')
    foreach ($year in 2019..2027) {
        $framework = if ($year -eq 2027) { 'net10.0-windows' } elseif ($year -ge 2025) { 'net8.0-windows' } else { 'net48' }
        $path = if ($PayloadRoot) { "$PayloadRoot\$year" } else { "$root\RevitMCP\bin\x64\Release-Revit$year\$framework" }
        Write-PayloadGroup "Files$year" "Payload$year" $path @(
            'RevitMCP.dll','UI\Web\index.html','Microsoft.CodeAnalysis.CSharp.dll','runtimes\win-x64\native\WebView2Loader.dll'
        ) @()
    }
    $directories
    '</Fragment></Wix>'
} | Set-Content -LiteralPath $Output -Encoding UTF8
