<#
.SYNOPSIS
    Shared compiler reference helper for SPT 5.0 (BepInEx 6 IL2CPP + Il2CppInterop + .NET 10 + SPTushonka).
#>
function Get-Spt50ClientReferenceArgs {
    param(
        [Parameter(Mandatory = $true)][string]$GameRoot,
        [string[]]$InteropAssemblies = @(
            'Il2Cppmscorlib',
            'Il2CppSystem',
            'Il2CppSystem.Core',
            'UnityEngine',
            'UnityEngine.CoreModule',
            'UnityEngine.AssetBundleModule',
            'UnityEngine.ImageConversionModule',
            'UnityEngine.IMGUIModule',
            'UnityEngine.InputLegacyModule',
            'UnityEngine.TextRenderingModule',
            'UnityEngine.UIModule',
            'UnityEngine.UI',
            'UnityEngine.PhysicsModule',
            'UnityEngine.AIModule',
            'UnityEngine.TerrainModule',
            'UnityEngine.ScreenCaptureModule',
            'UnityEngine.AnimationModule',
            'UnityEngine.ParticleSystemModule',
            'UnityEngine.AudioModule',
            'UnityEngine.JSONSerializeModule',
            'UnityEngine.TextCoreFontEngineModule',
            'Unity.TextMeshPro',
            'Comfort',
            'Comfort.Unity',
            'DissonanceVoip',
            'CoreServices',
            'BSG.GameSettings',
            'BSG.GlobalEvents',
            'BSG.CameraEffects',
            'AnimationSystem.Types',
            'DOTween',
            'DOTween.Modules',
            'Cinemachine',
            'Diz.Jobs',
            'Diz.Binding',
            'Diz.Resources',
            'DependencyManager',
            'ItemTemplate.Types',
            'ItemComponent.Types',
            'PlayerEnums',
            'CommonExtensions',
            'BitPacking',
            'GlobalEvents',
            'Meta.XR.Audio',
            'RootMotionTable',
            'Utils',
            'EFT-Logging',
            'ObjectCulling',
            'PerfectCulling.Runtime',
            'Sirenix.Serialization',
            'Sirenix.Utilities',
            'RenderStack',
            'Assembly-CSharp',
            'Assembly-CSharp-firstpass'
        ),
        [switch]$IncludeSptushonka
    )

    $dotnetDir  = Join-Path $GameRoot 'dotnet'
    $coreDir    = Join-Path $GameRoot 'BepInEx\core'
    $interopDir = Join-Path $GameRoot 'BepInEx\interop'
    $tushonkaDir = Join-Path $GameRoot 'BepInEx\plugins\sptushonka'

    if (-not (Test-Path -LiteralPath (Join-Path $dotnetDir 'coreclr.dll'))) {
        throw "SPT 5.0 CoreCLR runtime not found at '$dotnetDir'."
    }
    if (-not (Test-Path -LiteralPath (Join-Path $interopDir 'Assembly-CSharp.dll'))) {
        throw "SPT 5.0 Il2CppInterop assemblies not found at '$interopDir'. Launch SPT 5.0 once to generate BepInEx/interop."
    }

    $argsList = New-Object System.Collections.Generic.List[string]

    # 1. CoreCLR .NET 10 managed BCL
    foreach ($file in Get-ChildItem -LiteralPath $dotnetDir -Filter '*.dll' -File) {
        if ($file.Name -match 'Native|clrgc|clretwrc|clrjit|coreclr|hostpolicy|mscordac|mscordbi|msquic|DiaSymReader') { continue }
        try {
            $null = [System.Reflection.AssemblyName]::GetAssemblyName($file.FullName)
            $argsList.Add('/reference:' + $file.FullName)
        } catch {}
    }

    # 2. BepInEx 6 IL2CPP core + Il2CppInterop + Harmony
    foreach ($n in @(
        'BepInEx.Core',
        'BepInEx.Unity.IL2CPP',
        'BepInEx.Unity.Common',
        'BepInEx.Preloader.Core',
        'SemanticVersioning',
        'Mono.Cecil',
        'MonoMod.Utils',
        '0Harmony',
        'Il2CppInterop.Runtime',
        'Il2CppInterop.Common',
        'Il2CppInterop.HarmonySupport'
    )) {
        $p = Join-Path $coreDir ($n + '.dll')
        if (Test-Path -LiteralPath $p) { $argsList.Add('/reference:' + $p) }
    }

    # 3. Optional SPTushonka client libraries + KeyboardShortcut
    if ($IncludeSptushonka) {
        foreach ($n in @('SPTushonka.Common', 'SPTushonka.Reflection', 'SPTushonka.Core', 'SPTushonka.Custom', 'SPTushonka.SinglePlayer')) {
            $p = Join-Path $tushonkaDir ($n + '.dll')
            if (Test-Path -LiteralPath $p) { $argsList.Add('/reference:' + $p) }
        }
        foreach ($kbRel in @('BepInEx\plugins\BepInEx.KeyboardShortcut.dll', 'BepInEx\plugins\sptushonka\ConfigurationManager\BepInEx.KeyboardShortcut.dll')) {
            $kb = Join-Path $GameRoot $kbRel
            if (Test-Path -LiteralPath $kb) { $argsList.Add('/reference:' + $kb); break }
        }
    }

    # 4. Requested Il2CppInterop assemblies
    foreach ($n in $InteropAssemblies) {
        $p = Join-Path $interopDir ($n + '.dll')
        if (Test-Path -LiteralPath $p) { $argsList.Add('/reference:' + $p) }
    }

    return $argsList.ToArray()
}
