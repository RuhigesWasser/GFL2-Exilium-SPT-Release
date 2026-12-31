using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Logging;
using HarmonyLib;

namespace Exilium.Vision416
{
#if FORGE_METADATA
    [BepInPlugin(Id, "pxfield-Exilium Vision 416", "1.0.0")]
#else
    [BepInPlugin(Id, "Exilium Vision 416", "1.0.0")]
#endif
    [BepInProcess("EscapeFromTarkov.exe")]
    [BepInDependency("com.SPT.core", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("local.gfl2.destroyerappearance", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("me.sol.sain", BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class VisionPlugin : BaseUnityPlugin
    {
        internal const string Id = "local.gfl2.exilium.vision416";
        private Harmony patch;

        private void Awake()
        {
            var plugins = Chainloader.PluginInfos;
            if (!plugins.TryGetValue("me.sol.sain", out var sain) || sain.Instance == null)
            {
                Logger.LogInfo("[Vision416] Inactive: no running SAIN.");
                return;
            }
            if (!plugins.TryGetValue("com.SPT.core", out var core) ||
                !plugins.TryGetValue("local.gfl2.destroyerappearance", out var wardrobe) ||
                core.Instance == null || wardrobe.Instance == null)
            {
                Logger.LogInfo("[Vision416] Inactive: SPT or Exilium not loaded.");
                return;
            }
            try
            {
                patch = VisionGuard.Install(core.Metadata.Version, sain.Instance.GetType().Assembly, Logger);
            }
            catch (Exception ex)
            {
                Logger.LogError("[Vision416] Could not install the vision guard: " + ex);
            }
        }

        private void OnDestroy()
        {
            if (patch == null) return;
            patch.UnpatchSelf();
            VisionGuard.Detach();
            patch = null;
        }
    }

    internal static class VisionGuard
    {
        // The location and meaning of the loop are verified only on this SAIN build.
        private static readonly Guid SupportedBuild = new Guid("fa495b69-dd2a-4d3e-a747-3d47d3c53a22");
        private static ManualLogSource log;
        private static int interrupted;
        private static float nextLog;

        internal static Harmony Install(Version spt, Assembly sain, ManualLogSource logger)
        {
            if (spt.Major != 4 || spt.Minor != 1 || spt.Build != 6 ||
                sain.ManifestModule.ModuleVersionId != SupportedBuild)
            {
                logger.LogWarning("[Vision416] Inactive: requires SPT 4.1.6 and the tested SAIN 4.5.1 build.");
                return null;
            }
            var look = sain.GetType("SAIN.SAINComponent.Classes.SAINBotLookClass", true);
            var target = look.GetMethod("UpdateLookForEnemies", BindingFlags.Static | BindingFlags.NonPublic);
            var args = target?.GetParameters();
            if (target == null || target.ReturnType != typeof(int) || args.Length != 3 ||
                args[0].ParameterType.FullName != "LookAllData" || args[1].ParameterType != typeof(float) ||
                args[2].ParameterType.FullName != "SAIN.Components.BotComponent")
                throw new MissingMethodException("Unexpected SAIN UpdateLookForEnemies signature.");

            var harmony = new Harmony(VisionPlugin.Id);
            harmony.Patch(target, transpiler: new HarmonyMethod(typeof(VisionGuard), nameof(Transpile)));
            log = logger;
            log.LogInfo("[Vision416] Ready: SPT 4.1.6 / SAIN 4.5.1. Enemy enumerator guard installed.");
            return harmony;
        }

        private static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> instructions,
            MethodBase original)
        {
            var enemy = original.Module.Assembly.GetType("SAIN.SAINComponent.Classes.EnemyClasses.Enemy", true);
            var set = typeof(HashSet<>).MakeGenericType(enemy);
            var iterator = set.GetMethod("GetEnumerator", Type.EmptyTypes).ReturnType;
            var move = iterator.GetMethod("MoveNext", Type.EmptyTypes);
            var code = new List<CodeInstruction>(instructions);
            int index = code.FindIndex(ci => ci.opcode == OpCodes.Call && Equals(ci.operand, move));
            if (index < 0 || code.FindIndex(index + 1, ci => ci.opcode == OpCodes.Call && Equals(ci.operand, move)) >= 0)
                throw new InvalidOperationException("Expected exactly one SAIN enemy iterator.");

            // Keep the original labels, branch to finally/Dispose, count and UpdateLookData.
            code[index].operand = typeof(VisionGuard).GetMethod(nameof(MoveNext),
                BindingFlags.NonPublic | BindingFlags.Static).MakeGenericMethod(enemy);
            return code;
        }

        private static bool MoveNext<T>(ref HashSet<T>.Enumerator iterator)
        {
            try { return iterator.MoveNext(); }
            catch (InvalidOperationException)
            {
                // The contact set changed during a look callback. Finish this observer's
                // current pass. The next pass gets a fresh iterator from SAIN.
                interrupted++;
                float now = UnityEngine.Time.realtimeSinceStartup;
                if (interrupted == 1 || now >= nextLog)
                {
                    nextLog = now + 30f;
                    log?.LogWarning("[Vision416] Enemy set changed during vision check; ended this observer's pass. Total=" + interrupted);
                }
                return false;
            }
        }

        internal static void Detach()
        {
            log = null;
            interrupted = 0;
            nextLog = 0f;
        }
    }
}
