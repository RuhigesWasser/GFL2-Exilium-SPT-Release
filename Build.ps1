#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Check','Assets','Modules','Build')][string]$Mode,
    [string]$GameRoot,
    [string]$AssetRoot,
    [string]$Output,
    [string]$ServerReferenceRoot
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/build/References.ps1"
. "$PSScriptRoot/build/Modules.ps1"
. "$PSScriptRoot/build/Assets.ps1"

function Resolve-Folder([string]$Path) {
    if (!$Path) { throw "Expected a directory path for $Mode." }
    $item = Get-Item -LiteralPath $Path
    if (!$item.PSIsContainer) { throw "Expected a directory at $Path" }
    return $item.FullName
}

$tables = @(Read-InputList 'generated.txt' 14)
$art = @()
$runtime = @()
if ($Mode -ne 'Check') {
    if (!$AssetRoot) { throw "Pass -AssetRoot with the inputs described in docs/assets.md." }
    $AssetRoot = Resolve-Folder $AssetRoot
    $art = @(Read-InputList 'embedded.tsv' 492)
    $missing = Test-InputGroup 'Generated' "$AssetRoot/Generated" $tables
    $missing += Test-InputGroup 'Embedded' "$AssetRoot/Embedded" $art
    if ($Mode -ne 'Modules') {
        $runtime = @(Read-InputList 'runtime.txt' 10231)
        $missing += Test-InputGroup 'Runtime' "$AssetRoot/Runtime" $runtime
    }
    if ($missing) { throw "$missing required inputs missing or empty. See docs/assets.md." }
    if ($Mode -eq 'Assets') { return }
}
if (!$GameRoot -or !$Output) { throw "Pass -GameRoot and a new -Output directory for $Mode." }
$GameRoot = Resolve-Folder $GameRoot
if ($ServerReferenceRoot) { $ServerReferenceRoot = Resolve-Folder $ServerReferenceRoot }
$Output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output).TrimEnd('\')
if (Test-Path -LiteralPath $Output) { throw 'Select a new output directory.' }
foreach ($parent in @($GameRoot,$PSScriptRoot,$AssetRoot,$ServerReferenceRoot)) {
    if (!$parent) { continue }
    if (("$Output\").StartsWith($parent.TrimEnd('\')+'\',[StringComparison]::OrdinalIgnoreCase)) {
        throw 'Output must be separate from the source, game and supplied assets.'
    }
}
for ($d = [IO.DirectoryInfo]::new($Output); $d; $d = $d.Parent) {
    if ($d.Exists -and ($d.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "Linked output directory $d" }
}
$tools = Get-DotNet10Tools
$arguments = @{
    GameRoot = $GameRoot
    TargetRoot = $Output
    Tools = $tools
    GeneratedFiles = $tables
}
if ($ServerReferenceRoot) { $arguments.ServerReferenceRoot = $ServerReferenceRoot }
if ($Mode -eq 'Check') {
    $arguments.Tables = "$PSScriptRoot/build/contracts"
    Build-Modules @arguments -AuditOnly
    Write-Host 'Compile check complete. Reference assemblies cannot run in the game.'
    return
}
$arguments.Tables = "$AssetRoot/Generated"
$arguments.Artwork = "$AssetRoot/Embedded"
$arguments.EmbeddedFiles = $art
Build-Modules @arguments
if ($Mode -eq 'Build') {
    Copy-RuntimeFiles -Runtime "$AssetRoot/Runtime" -OutputRoot $Output -Names $runtime
    Write-Host "Build complete. Install BepInEx and SPT_Runtime together from $Output"
}
