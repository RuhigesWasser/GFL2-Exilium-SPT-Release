#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Check','Assets','Modules','Build')][string]$Mode,
    [string]$GameRoot,
    [string]$AssetRoot,
    [string]$Output,
    [string]$ServerRoot,
    [string]$Compiler,
    [switch]$ForgeMetadata
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. "$PSScriptRoot/build/Assets.ps1"

function Resolve-Folder([string]$Path) {
    $item = Get-Item -LiteralPath $Path
    if (!$item.PSIsContainer) { throw "Expected a directory at $Path" }
    return $item.FullName
}

function Test-Within([string]$Path,[string]$Parent) {
    return ($Path.TrimEnd('\')+'\').StartsWith($Parent.TrimEnd('\')+'\',[StringComparison]::OrdinalIgnoreCase)
}

function Find-Compiler {
    $versions = @{}
    foreach ($line in (dotnet --list-sdks)) {
        if ($line -match '^(10\.0\.\d+) \[(.*)\]$') {
            $versions[[version]$Matches[1]] = Join-Path $Matches[2] "$($Matches[1])/Roslyn/bincore/csc.dll"
        }
    }
    if (!$versions.Count) { throw 'Install the .NET 10 SDK or specify -Compiler with its csc.dll.' }
    return $versions[($versions.Keys | Sort-Object -Descending | Select-Object -First 1)]
}

$tables = @(Read-InputList 'generated.txt' 28)
$art = @()
$runtime = @()
if ($Mode -ne 'Check') {
    if (!$AssetRoot) { throw "Pass -AssetRoot with the inputs described in docs/assets.md." }
    $AssetRoot = Resolve-Folder $AssetRoot
    if (Test-Within $AssetRoot $PSScriptRoot) { throw 'Keep external inputs outside the source tree.' }
    $art = @(Read-InputList 'embedded.tsv' 492)
    $missing = Test-InputGroup 'Generated' "$AssetRoot/Generated" $tables
    $missing += Test-InputGroup 'Embedded' "$AssetRoot/Embedded" $art
    if ($Mode -ne 'Modules') {
        $runtime = @(Read-InputList 'runtime.txt' 10082)
        if ($runtime -match '(?:_CN\.vbank$|/CN/|/subtitles-cn-416\.json$)') {
            throw 'Unexpected audio or diagnostic file in the Demo runtime inventory.'
        }
        $missing += Test-InputGroup 'Runtime' "$AssetRoot/Runtime" $runtime
        $lighting = Join-Path $AssetRoot 'Runtime/DestroyerAppearance/gfl2-raid-lighting-l1.bundle'
        if ((Test-Path -LiteralPath $lighting -PathType Leaf) -and (Get-Item -LiteralPath $lighting).Length -gt 0 -and
            (Get-FileHash -Algorithm SHA256 -LiteralPath $lighting).Hash -ne 'F2CFD0E15BF929695DA5FD59BA774FACD35170A0AE94B11A792A8CF186AFE658') {
            throw 'Expected the matching SPT 4.1.6 Demo R4 battle lighting bundle (gfl2-raid-lighting-l1.bundle).'
        }
    }
    if ($missing) { throw "$missing required inputs missing or empty. See docs/assets.md." }
    if ($Mode -eq 'Assets') { return }
}
if (!$GameRoot -or !$Output) { throw "Pass -GameRoot and a new -Output directory for $Mode." }
$GameRoot = Resolve-Folder $GameRoot
if ($ServerRoot) { $ServerRoot = Resolve-Folder $ServerRoot }
$Output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output).TrimEnd('\')
if (Test-Path -LiteralPath $Output) { throw 'Select a new output directory.' }
foreach ($parent in @($GameRoot,$ServerRoot,$PSScriptRoot,$AssetRoot)) {
    if ($parent -and (Test-Within $Output $parent)) {
        throw 'Output must be separate from the source, game, server and supplied assets.'
    }
}
for ($d = [IO.DirectoryInfo]::new($Output); $d; $d = $d.Parent) {
    if ($d.Exists -and ($d.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "Linked output directory $d" }
}
if (!$Compiler) { $Compiler = Find-Compiler }
$Compiler = (Get-Item -LiteralPath $Compiler).FullName
$work = Join-Path ([IO.Path]::GetTempPath()) ('exilium-' + [guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($work)
try {
    $arguments = @{
        GameRoot = $GameRoot
        Output = $Output
        AssetRoot = $AssetRoot
        Compiler = $Compiler
        Work = $work
        Check = ($Mode -eq 'Check')
        ForgeMetadata = $ForgeMetadata
    }
    & "$PSScriptRoot/build/Wardrobe.ps1" @arguments -Embedded $art
    & "$PSScriptRoot/build/MenuAudio.ps1" @arguments
    & "$PSScriptRoot/build/Gameplay.ps1" @arguments -ServerRoot $ServerRoot
} finally {
    # Only the response files and temporary gameplay modules belong here.
    Get-ChildItem -LiteralPath $work -File | Remove-Item -Force
    [IO.Directory]::Delete($work)
}
if ($Mode -eq 'Check') {
    Write-Host 'Compile check complete. The nine reference assemblies cannot run in the game.'
} elseif ($Mode -eq 'Build') {
    Copy-RuntimeFiles -Runtime "$AssetRoot/Runtime" -OutputRoot $Output -Names $runtime
    Write-Host "Build complete. Install BepInEx and SPT_Runtime together from $Output"
} else {
    Write-Host "Modules complete. Runtime files are still required."
}
