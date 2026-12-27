#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$GameRoot,
    [Parameter(Mandatory)][string]$Output,
    [Parameter(Mandatory)][string]$Compiler,
    [Parameter(Mandatory)][string]$Work,
    [string]$AssetRoot,
    [switch]$ForgeMetadata,
    [switch]$Check
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$managed = Join-Path $GameRoot 'EscapeFromTarkov_Data/Managed'
$plugins = Join-Path $Output 'BepInEx/plugins'
$bridge = Join-Path $plugins 'Gfl2MainMenuOverhaul'
$language = (Get-Item -LiteralPath "$plugins/DestroyerAppearance/ExiliumLanguage.dll").FullName
$references = foreach ($name in @(
    'mscorlib', 'netstandard', 'System', 'System.Core', 'Comfort', 'Newtonsoft.Json',
    'Assembly-CSharp', 'Sirenix.Serialization', 'UnityEngine', 'UnityEngine.CoreModule', 'UnityEngine.UIModule',
    'UnityEngine.UI', 'UnityEngine.AudioModule', 'UnityEngine.AssetBundleModule',
    'UnityEngine.AnimationModule', 'UnityEngine.ImageConversionModule',
    'UnityEngine.InputLegacyModule', 'UnityEngine.ParticleSystemModule',
    'UnityEngine.PhysicsModule', 'UnityEngine.TextRenderingModule', 'Unity.TextMeshPro'
)) {
    (Get-Item -LiteralPath "$managed/$name.dll").FullName
}
$references += (Get-Item -LiteralPath "$GameRoot/BepInEx/core/BepInEx.dll").FullName
$references += (Get-Item -LiteralPath "$GameRoot/BepInEx/core/0Harmony.dll").FullName

$audioOptions = @('/unsafe+')
if ($Check) {
    $profileRoot = "$PSScriptRoot/contracts/Menu"
} else {
    if (!$AssetRoot) { throw 'Provide the menu profile and audio cover or use -Check.' }
    $profileRoot = Join-Path $AssetRoot 'Generated'
    $disc = 'Gfl2.ElmoAudio.TarkovDisc.png'
    $art = Get-Item -LiteralPath "$AssetRoot/Embedded/TarkovDisc.png"
    if ($art.PSIsContainer -or !$art.Length) { throw "Invalid audio cover: $disc" }
    $audioOptions += '/resource:"' + $art.FullName + '",' + $disc + ',public'
}

$profilePath = (Get-Item -LiteralPath "$profileRoot/BridgeWatchProfile.cs").FullName

function Build-BridgeModule([string]$Module, [string]$Target, [string[]]$Extra) {
    $sources = Get-ChildItem -LiteralPath "$PSScriptRoot/../src/$Module" -File -Filter '*.cs' | Sort-Object Name
    $options = @('/nologo', '/nostdlib+', '/target:library', '/langversion:latest', '/codepage:65001',
                 '/debug-', '/optimize+', '/deterministic+', '/nowarn:0649', ('/out:"' + $Target + '"'))
    if ($Check) { $options += '/define:CHECK_ONLY', '/refonly' }
    if ($ForgeMetadata) { $options += '/define:FORGE_METADATA' }
    $options += $Extra
    foreach ($path in $references) { $options += '/reference:"' + $path + '"' }
    foreach ($file in $sources) { $options += '"' + $file.FullName + '"' }
    if ($Module -eq 'Menu') { $options += '"' + $profilePath + '"' }
    $response = Join-Path $Work "$Module.rsp"
    Set-Content -LiteralPath $response -Value $options -Encoding utf8BOM
    dotnet $Compiler /noconfig "@$response"
    if ($LASTEXITCODE) { throw "Compilation failed for $Module" }
}

[void][IO.Directory]::CreateDirectory($Work)
[void][IO.Directory]::CreateDirectory("$bridge/Soundtrack")
Build-BridgeModule 'Menu' "$bridge/Gfl2MainMenuOverhaul.dll" @('/reference:"' + $language + '"')
Build-BridgeModule 'Audio' "$bridge/Soundtrack/Gfl2ElmoAudio.dll" $audioOptions
