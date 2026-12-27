#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$GameRoot,
    [Parameter(Mandatory)][string]$Output,
    [Parameter(Mandatory)][string]$Compiler,
    [Parameter(Mandatory)][string]$Work,
    [string]$AssetRoot,
    [string[]]$Embedded,
    [switch]$ForgeMetadata,
    [switch]$Check
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$source = Join-Path $PSScriptRoot '../src'
$target = Join-Path $Output 'BepInEx/plugins/DestroyerAppearance'
[void][IO.Directory]::CreateDirectory($target)

function Build-ClientModule([string]$Module, [string[]]$Sources, [string[]]$References, [string[]]$Resources) {
    $options = @('/nologo','/nostdlib+','/optimize+','/nowarn:0649','/target:library','/langversion:latest',
                 '/codepage:65001','/debug-','/deterministic+',('/out:"'+$target+'/'+$Module+'.dll"'))
    if ($Check) { $options += '/define:CHECK_ONLY','/refonly' }
    if ($ForgeMetadata) { $options += '/define:FORGE_METADATA' }
    foreach ($path in $References) { $options += '/reference:"' + (Get-Item -LiteralPath $path).FullName + '"' }
    foreach ($path in $Sources) { $options += '"' + (Get-Item -LiteralPath $path).FullName + '"' }
    foreach ($row in $Resources) {
        $path,$name = $row.Split([char]9)
        $options += '/resource:"' + (Join-Path "$AssetRoot/Embedded" $path) + '",' + $name + ',public'
    }
    $file = Join-Path $Work "$Module.rsp"
    Set-Content -LiteralPath $file -Value $options -Encoding utf8BOM
    & dotnet $Compiler /noconfig "@$file"
    if ($LASTEXITCODE) { throw "Compile failed for $Module" }
}

$language = 'ExiliumLanguage'
$renderer = 'Tarkov.CharacterRendering'
$refs = foreach ($path in Get-Content -LiteralPath "$PSScriptRoot/references.txt") { Join-Path $GameRoot $path }
$localization = @(Get-ChildItem -LiteralPath "$source/Localization" -Filter '*.cs' -File | Sort-Object Name | ForEach-Object FullName)
$rendering = @(Get-ChildItem -LiteralPath "$source/Rendering" -Filter '*.cs' -File | Sort-Object Name | ForEach-Object FullName)
Build-ClientModule $language $localization $refs @()
Build-ClientModule $renderer $rendering $refs @()

# Preserve the declaration order of partial types with static initializers.
$tables = if ($Check) { "$PSScriptRoot/contracts/Wardrobe" } else { Join-Path $AssetRoot 'Generated' }
$wardrobe = foreach ($line in Get-Content -LiteralPath "$PSScriptRoot/wardrobe.txt") {
    if ($line.StartsWith('@')) { Join-Path $tables $line.Substring(1) }
    else { Join-Path "$source/Wardrobe" $line }
}
$resources = @($Embedded | Where-Object { $_.Split([char]9)[1].StartsWith('Refit') })
if (!$Check -and $resources.Count -ne 491) { throw 'Incomplete wardrobe artwork.' }
Build-ClientModule 'DestroyerAppearance' $wardrobe ($refs + @("$target/$language.dll","$target/$renderer.dll")) $resources
