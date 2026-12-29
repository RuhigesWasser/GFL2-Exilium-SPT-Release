using System;
using System.Collections.Generic;
using System.Reflection;
using EFT;
using HarmonyLib;

namespace Gfl2.Destroyer
{
    // Resolve both optional mods at runtime. No references to either DLL in the main plugin.
    internal static class EchelonSainCompatibility501
    {
        private const BindingFlags StaticMembers = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        private static bool ready;
        private static Action<string> observation;
        private static Func<BotOwner, string, bool> sight;
        private static int excluded, protectedLayers, others;
        internal static bool Installed => ready;

        internal static void Trace(Action<string> observer, string message)
        {
            if (observer == null) return;
            try { observer(message); } catch { /* Optional diagnostics must never change an AI result. */ }
        }

        internal static bool Install(Harmony owner, Action<string> info, Action<string> warn, Action<string> observe = null)
        {
            if (ready) return true;
            MethodInfo sain = null, brain = null, sainHook = null, brainHook = null;
            try
            {
                var sainType = Find("SAIN", "SAIN.SAINEnableClass");
                if (sainType == null) return false;
                var bb = Find("DrakiaXYZ-BigBrain", "DrakiaXYZ.BigBrain.Internal.ExcludeLayerHelpers");
                sain = FindBool(sainType, "IsBotExcluded", typeof(BotOwner));
                brain = FindBool(bb, "IsAffectedBySettings", typeof(BotOwner), typeof(IEnumerable<string>), typeof(IEnumerable<WildSpawnType>));
                if (sain == null || brain == null)
                {
                    Trace(warn, "[GFL2-Echelon] Unsupported optional SAIN/BigBrain interface. Escort isolation inactive.");
                    return false;
                }
                sainHook = typeof(EchelonSainCompatibility501).GetMethod(nameof(ExcludeEscort), StaticMembers);
                brainHook = typeof(EchelonSainCompatibility501).GetMethod(nameof(PreserveEscortBrain), StaticMembers);
                // Activate only as a pair. A late component removal would also leave LookSensor disabled.
                owner.Patch(brain, postfix: new HarmonyMethod(brainHook));
                owner.Patch(sain, postfix: new HarmonyMethod(sainHook));
                observation = observe;
                excluded = protectedLayers = others = 0;
                ready = true;
            }
            catch (Exception e)
            {
                ready = false;
                if (sain != null && sainHook != null) try { owner.Unpatch(sain, sainHook); } catch { }
                if (brain != null && brainHook != null) try { owner.Unpatch(brain, brainHook); } catch { }
                Trace(warn, "[GFL2-Echelon] Optional escort isolation disabled: " + e.GetBaseException().GetType().Name);
                return false;
            }
            Trace(info, "[GFL2-Echelon] SAIN + BigBrain: preserving escort vision, brain and movement.");
            if (EchelonRuntime.SainSeesDefender == null)
            {
                try
                {
                    sight = new EchelonSainSight501(observe).CanSee;
                    EchelonRuntime.SainSeesDefender = sight;
                    Trace(info, "[GFL2-Echelon] Enabled read-only SAIN sight for BigBrain combat layers.");
                }
                catch (Exception e)
                {
                    Trace(warn, "[GFL2-Echelon] Keeping native defender sight: " + e.GetBaseException().GetType().Name);
                }
            }
            return true;
        }

        internal static void Reset()
        {
            // The caller detaches the two patches via its own Harmony.UnpatchSelf().
            ready = false;
            if (sight != null && EchelonRuntime.SainSeesDefender == sight)
                EchelonRuntime.SainSeesDefender = null;
            sight = null;
            observation = null;
        }

        internal static Type Find(string assemblyName, string typeName)
        {
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                if (!a.IsDynamic && string.Equals(a.GetName().Name, assemblyName, StringComparison.Ordinal))
                    return a.GetType(typeName, false);
            return null;
        }

        private static MethodInfo FindBool(Type type, string name, params Type[] signature)
        {
            var method = type?.GetMethod(name, StaticMembers, null, signature, null);
            if (method == null || method.IsGenericMethod || method.ReturnType != typeof(bool)) return null;
            var actual = method.GetParameters();
            for (int i = 0; i < actual.Length; i++)
                if (actual[i].ParameterType != signature[i]) return null;
            return method;
        }

        private static bool Escort(BotOwner bot)
        {
            // Profiles are registered before ActivateBot. Never match a faction, nickname,
            // copied equipment tree or every bot that happens to spawn in the same frame.
            if (ReferenceEquals(bot, null)) return false;
            try
            {
                if (bot == null || bot.Pointer == IntPtr.Zero) return false;
                if (EchelonRuntime.IsEchelonProfile(bot.ProfileId)) return true;
            }
            catch { }
            try
            {
                if (EchelonRuntime.IsEchelonProfile(bot.Profile?.Id)) return true;
            }
            catch { }
            try
            {
                return string.Equals(bot.SpawnProfileData?.SpawnParams?.Id_spawn, "Gfl2Echelon", StringComparison.Ordinal);
            }
            catch { return false; }
        }

        // rc4 consults this before caching eligibility and separately in its LookSensor patch.
        private static void ExcludeEscort(BotOwner __0, ref bool __result)
        {
            if (!ready || __result) return;
            if (!Escort(__0))
            {
                if (observation != null && ++others <= 2) Trace(observation, "SAIN ordinary bot unchanged");
                return;
            }
            __result = true;
            if (observation != null && ++excluded <= 16) Trace(observation, "SAIN escort excluded");
        }

        // BigBrain 2.0 independently applies both its added and removed layer lists by PMC role.
        private static void PreserveEscortBrain(BotOwner __0, ref bool __result)
        {
            if (!ready || !__result || !Escort(__0)) return;
            __result = false;
            if (observation != null && ++protectedLayers <= 8) Trace(observation, "BigBrain escort layer change prevented");
        }
    }
}
