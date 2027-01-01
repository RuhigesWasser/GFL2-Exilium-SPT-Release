using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Bootstrap;
using EFT.Interactive;
using Gfl2.Destroyer;
using HarmonyLib;

namespace Exilium.Transit416
{
    [BepInPlugin(Id, PluginName, "1.0.0")]
    [BepInProcess("EscapeFromTarkov.exe")]
    [BepInDependency("com.SPT.core")]
    [BepInDependency("local.gfl2.destroyerappearance")]
    public sealed class TransitPlugin : BaseUnityPlugin
    {
        private const string Id = "local.gfl2.exilium.transit416";
#if FORGE_METADATA
        private const string PluginName = "pxfield-ExiliumTransit";
#else
        private const string PluginName = "Exilium Transit Fix 416";
#endif
        private Harmony patches;

        private void Awake()
        {
            var v = Chainloader.PluginInfos["com.SPT.core"].Metadata.Version;
            if (v.Major != 4 || v.Minor != 1 || v.Build != 6)
            {
                Logger.LogWarning("This fix requires SPT 4.1.6. Transit unchanged.");
                return;
            }
            try
            {
                patches = new Harmony(Id);
                Roster.Trace = message => Logger.LogInfo(message);
                var target = Roster.Target();
                if (target == null || target.ReturnType != typeof(HashSet<string>))
                    throw new MissingMethodException("Unexpected TransitPoint.SeparateGroupPlayers signature.");
                patches.Patch(target, postfix: Roster.Postfix());
                Logger.LogInfo("Ready for SPT 4.1.6. Escort checks apply only at transit countdown expiry.");
            }
            catch (Exception error)
            {
                Logger.LogError("Could not enable the transit fix. " + error);
            }
        }

        private void OnDestroy()
        {
            Roster.Trace = null;
            patches?.UnpatchSelf();
        }
    }

    internal static class Roster
    {
        internal static Action<string> Trace;
        private static bool reportedError;

        internal static MethodInfo Target()
        {
            var ids = typeof(HashSet<string>).MakeByRefType();
            return typeof(TransitPoint).GetMethod(nameof(TransitPoint.SeparateGroupPlayers),
                new[] { typeof(string), ids, ids, typeof(bool).MakeByRefType() });
        }

        internal static HarmonyMethod Postfix()
        {
            return new HarmonyMethod(typeof(Roster).GetMethod(nameof(AfterGroupCheck),
                BindingFlags.Static | BindingFlags.NonPublic));
        }

        // 40743: __0 is groupId, __3 is out partyIsFull. Preserve all three sets
        // produced by EFT so that only players who actually checked in can travel.
        private static void AfterGroupCheck(TransitPoint __instance, string __0, ref bool __3, HashSet<string> __result)
        {
            if (__3 || __result == null || __result.Count == 0 || string.IsNullOrEmpty(__0)) return;
            try
            {
                var commander = EchelonRuntime.TransitCommander;
                if (commander == null || !__result.Contains(commander.ProfileId)) return;
                var seen = new HashSet<string>(StringComparer.Ordinal);
                int missing = 0;
                bool leaderPresent = false;
                int checkedIn = 0;
                int escorts = 0;
                foreach (var player in TransitPoint.GroupPlayers(__0))
                {
                    if (!player.HealthController.IsAlive) continue;
                    string id = player.ProfileId;
                    if (string.IsNullOrEmpty(id) || !seen.Add(id)) return;
                    if (__result.Contains(id))
                    {
                        if (player.IsAI) return;
                        if (ReferenceEquals(player, commander)) leaderPresent = true;
                        checkedIn++;
                        continue;
                    }
                    // Neither another human nor an unrelated mod's friendly AI
                    // may be excused just because they share the party ID.
                    int bit = EchelonRuntime.ActiveTransitSeat(player, commander);
                    if (bit == 0 || (bit & missing) != 0) return;
                    missing |= bit;
                    escorts++;
                }
                if (!leaderPresent || checkedIn != __result.Count || escorts == 0) return;
                Trace?.Invoke($"[Transit416] point={__instance.parameters.id} checkedIn={checkedIn} escortsExcluded={escorts}");
                __3 = true;
            }
            catch (Exception error)
            {
                if (reportedError) return;
                reportedError = true;
                Trace?.Invoke("[Transit416] Keeping EFT's original check. " + error);
            }
        }
    }
}
