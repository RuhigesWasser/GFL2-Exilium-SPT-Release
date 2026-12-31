#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$GameRoot,
    [Parameter(Mandatory)][string]$Output,
    [Parameter(Mandatory)][string]$Compiler,
    [Parameter(Mandatory)][string]$Work,
    [string]$AssetRoot,
    [string]$ServerRoot,
    [switch]$ForgeMetadata,
    [switch]$Check
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$source = Join-Path $PSScriptRoot '../src'
$Work = (Resolve-Path -LiteralPath $Work).ProviderPath
$clientOut = Join-Path $Output 'BepInEx/plugins/DestroyerAppearance'
$serverOut = Join-Path $Output 'SPT_Runtime/user/mods/ExiliumDemo'
if (!$ServerRoot) {
    $ServerRoot = Join-Path $GameRoot 'SPT_Runtime'
    if (!(Test-Path -LiteralPath "$ServerRoot/SPTarkov.Server.Core.dll")) {
        $ServerRoot = Join-Path $GameRoot 'SPT'
    }
}

if ($Check) {
    $tables = Join-Path $PSScriptRoot 'contracts/Gameplay'
} else {
    if (!$AssetRoot) { throw 'An asset root is required to build the server.' }
    $tables = Join-Path $AssetRoot 'Generated'
}
$serverSources = @(Get-ChildItem -LiteralPath "$source/Server" -File -Filter '*.cs' | Sort-Object Name | ForEach-Object FullName)
foreach ($name in 'ServerEscortTables.cs','ServerVoiceTables.cs','ServerSignatureTables.cs') {
    $serverSources += (Resolve-Path -LiteralPath "$tables/$name").ProviderPath
}

function Build-Module([string]$Module, [string[]]$Options, [string[]]$References, [string[]]$Sources) {
    $lines = @('/target:library','/nologo','/nostdlib+','/langversion:latest','/optimize+','/debug-','/deterministic+')
    if ($Check) { $lines += '/define:CHECK_ONLY','/refonly' }
    if ($ForgeMetadata) { $lines += '/define:FORGE_METADATA' }
    $lines += '/out:"' + $Work + '/' + $Module + '"'
    $lines += $Options
    foreach ($file in $References) { $lines += '/reference:"' + (Resolve-Path -LiteralPath $file).ProviderPath + '"' }
    foreach ($file in $Sources) { $lines += '"' + (Resolve-Path -LiteralPath $file).ProviderPath + '"' }
    $rsp = Join-Path $Work "$Module.rsp"
    Set-Content -LiteralPath $rsp -Value $lines -Encoding utf8BOM
    & dotnet $Compiler /noconfig "@$rsp"
    if ($LASTEXITCODE) { throw "Failed to build $Module ($LASTEXITCODE)" }
}

$clientRefs = foreach ($lib in 'mscorlib','System','System.Core','netstandard','UnityEngine','UnityEngine.CoreModule','Assembly-CSharp') {
    Join-Path $GameRoot "EscapeFromTarkov_Data/Managed/$lib.dll"
}
$clientRefs += @("$GameRoot/BepInEx/core/BepInEx.dll", "$clientOut/DestroyerAppearance.dll")
$harmonyRefs = $clientRefs + "$GameRoot/BepInEx/core/0Harmony.dll"
$transit = 'ExiliumTransit416.dll'
Build-Module $transit @() $harmonyRefs @("$source/Transit/ExiliumTransit416.cs")
$vision = 'ExiliumVision416.dll'
Build-Module $vision @() $harmonyRefs @("$source/Vision/ExiliumVision416.cs")
$bridgeRefs = $clientRefs + "$GameRoot/BepInEx/plugins/DrakiaXYZ-BigBrain.dll"
$bridge = 'Gfl2.Echelon.BigBrain.dll'
Build-Module $bridge @('/nowarn:0649') $bridgeRefs @("$source/BigBrain/EchelonBigBrainPlugin.cs", "$source/BigBrain/MeleeLayer.cs")

# Keep the .NET 10 server references separate from the game's Mono libraries.
$runtimes = & dotnet --list-runtimes
if ($LASTEXITCODE) { throw 'Cannot enumerate .NET runtimes.' }
$serverLibs = @{}
foreach ($framework in 'Microsoft.NETCore.App','Microsoft.AspNetCore.App') {
    $versions = @{}
    foreach ($line in $runtimes) {
        if ($line -match ('^' + [regex]::Escape($framework) + ' (10\.0\.\d+) \[(.*)\]$')) {
            $versions[[version]$Matches[1]] = Join-Path $Matches[2] $Matches[1]
        }
    }
    if (!$versions.Count) { throw "Missing $framework 10.0.x." }
    $runtime = $versions[($versions.Keys | Sort-Object -Descending | Select-Object -First 1)]
    foreach ($lib in Get-ChildItem -LiteralPath $runtime -Filter '*.dll' -File) {
        try { $null = [Reflection.AssemblyName]::GetAssemblyName($lib.FullName) }
        catch [BadImageFormatException] { continue }
        $serverLibs[$lib.Name] = $lib.FullName
    }
}
foreach ($lib in 'SPTarkov.DI.dll','SPTarkov.Server.Core.dll','SPTarkov.Common.dll','SemanticVersioning.dll') {
    $serverLibs[$lib] = Join-Path $ServerRoot $lib
}
$server = 'Exilium.Demo.Appearance.dll'
Build-Module $server @('/nullable:annotations') ($serverLibs.Values | Sort-Object) $serverSources
[void][IO.Directory]::CreateDirectory($serverOut)
Copy-Item -LiteralPath "$Work/$bridge" -Destination $clientOut
Copy-Item -LiteralPath "$Work/$transit", "$Work/$vision" -Destination "$Output/BepInEx/plugins"
Copy-Item -LiteralPath "$Work/$server" -Destination $serverOut
