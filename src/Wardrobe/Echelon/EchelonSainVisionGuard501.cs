using System;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using Il2CppInterop.Runtime;

namespace Gfl2.Destroyer
{
    // Optional managed SAIN rc4 patch only. The caller owns its Harmony lifetime.
    internal static class EchelonSainVisionGuard501
    {
        private const string NullRef = "System.NullReferenceException: Object reference not set to an instance of an object.";
        private const string Tail = " [0x00000] in <00000000000000000000000000000000>:0";
        private static readonly string[] Expected = {
            NullRef, "--- BEGIN IL2CPP STACK TRACE ---", NullRef,
            "at BotsGroup.CheckWhoCanSearch ()" + Tail,
            "at BotsGroup.UpdateAttackGoals ()" + Tail,
            "at EnemyInfo.SetVisible (System.Boolean value)" + Tail,
            "at EnemyInfo.CheckLookEnemy (LookAllData lookAll, System.Single deltaTime)" + Tail,
            "--- END IL2CPP STACK TRACE ---"
        };
        private static Action<string> warning;
        private static int skipped;

        internal static void Reset()
        {
            warning = null;
            skipped = 0;
        }

        // Supply the active me.sol.sain instance from the loader, never just a DLL on disk.
        internal static bool TryInstall(Harmony owner, object activeSain, Action<string> warn)
        {
            if (owner == null || activeSain == null || warn == null) return false;
            try
            {
                var plugin = activeSain.GetType();
                var assembly = plugin.Assembly;
                if (plugin.FullName != "SAIN.SAINPlugin" || assembly.IsDynamic ||
                    assembly.GetName().Name != "SAIN" || assembly.GetName().Version != new Version(5, 0, 0, 0) ||
                    assembly.ManifestModule.ModuleVersionId != new Guid("94467463-e4ba-472c-83e7-2b1f13154adb"))
                    return false;
                var look = assembly.GetType("SAIN.SAINComponent.Classes.SAINBotLookClass");
                var bot = assembly.GetType("SAIN.Components.BotComponent");
                if (look == null || bot == null) return false;
                var method = look.GetMethod("UpdateLookForEnemies", BindingFlags.Static | BindingFlags.NonPublic |
                    BindingFlags.DeclaredOnly, null, new[] { typeof(LookAllData), typeof(float), bot }, null);
                if (method == null || method.MetadataToken != 0x06000f1b || !method.IsPrivate ||
                    method.IsGenericMethod || method.ReturnType != typeof(int)) return false;
                var p = method.GetParameters();
                if (p.Length != 3 || p[0].ParameterType != typeof(LookAllData) ||
                    p[1].ParameterType != typeof(float) || p[2].ParameterType != bot) return false;
                return Bind(owner, method, warn);
            }
            catch (Exception ex)
            {
                warn("[GFL2] Optional SAIN vision guard unavailable (" + ex.GetType().Name + ").");
                return false;
            }
        }

        private static bool Bind(Harmony owner, MethodInfo method, Action<string> warn)
        {
            if (Harmony.GetPatchInfo(method)?.Owners.Count > 0) return false;
            var hook = typeof(EchelonSainVisionGuard501).GetMethod(nameof(Finish), BindingFlags.NonPublic | BindingFlags.Static);
            try
            {
                owner.Patch(method, finalizer: new HarmonyMethod(hook));
                foreach (var patch in Harmony.GetPatchInfo(method).Finalizers)
                    if (patch.owner == owner.Id && patch.PatchMethod == hook)
                    {
                        warning = warn;
                        return true;
                    }
            }
            catch
            {
                try { owner.Unpatch(method, hook); } catch { }
                throw;
            }
            owner.Unpatch(method, hook);
            return false;
        }

        private static Exception Finish(Exception __exception, LookAllData __0, ref int __result)
        {
            if (__exception == null || __exception.GetType() != typeof(Il2CppException) ||
                __exception.InnerException != null || warning == null) return __exception;
            try
            {
                var lines = __exception.Message.Split('\n', StringSplitOptions.TrimEntries);
                if (lines.Length != Expected.Length &&
                    (lines.Length != Expected.Length + 1 || lines[Expected.Length] != "")) return __exception;
                for (int i = 0; i < Expected.Length; ++i)
                    if (!string.Equals(lines[i], Expected[i], StringComparison.Ordinal)) return __exception;

                // UpdateLook always consumes LookAllData after this method. Never publish partial reports.
                if (__0 == null) return __exception;
                __0.Reset();
                if (__0.ReportsData == null || __0.ReportsData.Count != 0 || __0.ShallRecalcGoal)
                    return __exception;
                int count = Interlocked.Increment(ref skipped);
                if (count <= 3 || (count & (count - 1)) == 0)
                    warning("[GFL2] SAIN vision skipped an incomplete CheckWhoCanSearch scan, count=" + count);
                __result = 0;
                return null;
            }
            catch { return __exception; } // Cleanup failure must not hide the original failure.
        }
    }
}
