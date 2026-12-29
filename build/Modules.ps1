# Roslyn response files keep command lines short and support spaces in source paths.
function Get-DotNet10Tools {
    $sdk = foreach ($line in (& dotnet --list-sdks)) {
        if ($line -match '^(10\.\d+\.\d+) \[(.+)\]$') {
            [pscustomobject]@{ Version=[version]$Matches[1]; Path="$($Matches[2])/$($Matches[1])/Roslyn/bincore/csc.dll" }
        }
    }
    $runtime = foreach ($line in (& dotnet --list-runtimes)) {
        if ($line -match '^Microsoft\.NETCore\.App (10\.\d+\.\d+) \[(.+)\]$') {
            [pscustomobject]@{ Version=[version]$Matches[1]; Path="$($Matches[2])/$($Matches[1])" }
        }
    }
    if (!$sdk -or !$runtime) { throw 'Install the .NET 10 SDK and runtime.' }
    [pscustomobject]@{
        Compiler=($sdk | Sort-Object Version -Descending | Select-Object -First 1).Path
        Runtime=($runtime | Sort-Object Version -Descending | Select-Object -First 1).Path
    }
}

function Invoke-ModuleCompiler {
    param([string]$Module, [string]$Destination, [string[]]$References, [string[]]$Extra)
    $sources = @(Get-ChildItem -LiteralPath "$SourceRoot/$Module" -Filter '*.cs' -File -Recurse | Sort-Object FullName | ForEach-Object FullName)
    if (!$sources.Count) { throw "Missing sources for $Module" }
    if ($Module -in 'Menu','Audio','Wardrobe') {
        $sources += "$SourceRoot/Localization/ExiliumLanguage.cs"
        if ($Module -ne 'Audio') {
            $sources += "$SourceRoot/Localization/ExiliumTypography.cs"
            $sources += "$SourceRoot/Localization/ConfigLanguage.cs"
        }
    }
    if ($Module -eq 'Server') {
        $sources += "$SourceRoot/Wardrobe/Echelon/DemoEscortRoster.cs"
    }
    if ($Module -in 'Menu','Wardrobe') {
        foreach ($name in $GeneratedFiles) {
            if ($name.StartsWith("$Module/")) { $sources += "$Tables/$name" }
        }
    }
    if ($AuditOnly) {
        $sources += "$PSScriptRoot/CheckOnly.cs"
        $Destination = "check-only/" + [IO.Path]::GetFileName($Destination)
    }
    $dll = Join-Path $TargetRoot $Destination
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dll))
    $pathMap = "$SourceRoot=."
    if ($Module -in 'Menu','Wardrobe' -and $Tables) { $pathMap += ",$Tables=Generated" }
    $arguments = @('/nologo','/nostdlib+','/target:library','/optimize+','/deterministic+','/debug-',
                   '/codepage:65001','/utf8output','/nowarn:0649',"/pathmap:$pathMap","/out:$dll")
    $arguments += if ($Module -in 'Server','MatchCancel50') { '/nullable:enable','/langversion:preview' } else { '/langversion:latest' }
    if ($Module -eq 'Audio') { $arguments += '/unsafe+' }
    $rsp = "$dll.rsp"
    $options = foreach ($arg in ($arguments + $References + $Extra + $sources)) {
        if ($arg) { '"' + $arg + '"' }
    }
    try {
        [IO.File]::WriteAllLines($rsp, [string[]]$options, [Text.UTF8Encoding]::new($false))
        & dotnet exec $Tools.Compiler /noconfig "@$rsp"
        if ($LASTEXITCODE -or !(Test-Path -LiteralPath $dll -PathType Leaf)) { throw "Failed to compile $Module" }
        Write-Host "$Module -> $Destination"
    } finally {
        if (Test-Path -LiteralPath $rsp -PathType Leaf) { Remove-Item -LiteralPath $rsp }
    }
}

function Build-Modules {
    param([string]$TargetRoot, [string]$GameRoot, [string]$Tables, [string[]]$GeneratedFiles,
          [string]$Artwork, [string[]]$EmbeddedFiles, $Tools, [string]$ServerReferenceRoot, [switch]$AuditOnly)
    $SourceRoot = [IO.Path]::GetFullPath("$PSScriptRoot/../src")
    $refs = @(Get-Spt50ClientReferenceArgs -GameRoot $GameRoot)
    $wardrobeRefs = @(Get-Spt50ClientReferenceArgs -GameRoot $GameRoot -IncludeSptushonka)
    $serverRefs = foreach ($file in Get-ChildItem -LiteralPath $Tools.Runtime -Filter '*.dll' -File) {
        try {
            $null = [Reflection.AssemblyName]::GetAssemblyName($file.FullName)
            '/reference:' + $file.FullName
        } catch [BadImageFormatException] {}
    }
    $serverDir = if ($ServerReferenceRoot) { $ServerReferenceRoot } else { "$GameRoot/SPT_Runtime" }
    foreach ($name in 'SPTarkov.Server.Core','SPTarkov.Common','SPTarkov.DI','SemanticVersioning') {
        $serverRefs += '/reference:' + (Get-Item -LiteralPath "$serverDir/$name.dll").FullName
    }
    $serverHarmony = "$serverDir/0Harmony.dll"
    if (!(Test-Path -LiteralPath $serverHarmony -PathType Leaf)) {
        $serverHarmony = "$GameRoot/SPT_Runtime/0Harmony.dll"
    }
    $serverRefs += '/reference:' + (Get-Item -LiteralPath $serverHarmony).FullName
    $wardrobe = 'BepInEx/plugins/DestroyerAppearance'
    $menu = 'BepInEx/plugins/Gfl2MainMenuOverhaul'
    $shared = "$wardrobe/Tarkov.CharacterRendering.dll"
    $panels = @()
    $cover = @()
    foreach ($line in $EmbeddedFiles) {
        $path,$logical = $line.Split([char]9)
        $resource = "/resource:$Artwork/$path,$logical"
        if ($path -eq 'TarkovDisc.png') { $cover += $resource } else { $panels += $resource }
    }
    Invoke-ModuleCompiler Rendering $shared $wardrobeRefs
    $refPath = if ($AuditOnly) { 'check-only/Tarkov.CharacterRendering.dll' } else { $shared }
    $wardrobeRefs += "/reference:$TargetRoot/$refPath"
    Invoke-ModuleCompiler Wardrobe "$wardrobe/DestroyerAppearance.dll" $wardrobeRefs $panels
    Invoke-ModuleCompiler Menu "$menu/Gfl2MainMenuOverhaul.dll" $refs
    Invoke-ModuleCompiler Audio "$menu/Soundtrack/Gfl2ElmoAudio.dll" $refs $cover
    Invoke-ModuleCompiler Server 'SPT_Runtime/user/mods/CharacterAppearance/CharacterAppearance.Server.dll' $serverRefs
    Invoke-ModuleCompiler MatchCancel50 'SPT_Runtime/user/mods/Exilium.MatchCancel50/Exilium.MatchCancel50.dll' $serverRefs
}
