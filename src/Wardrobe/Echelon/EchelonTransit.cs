using System;
using System.Collections.Generic;
using System.Linq;
using EFT.Interactive;
using HarmonyLib;
using ProfileIds = Il2CppSystem.Collections.Generic.HashSet<string>;

namespace Gfl2.Destroyer
{
    internal static class EchelonTransit
    {
        private static bool reported;

        internal static void Install(Harmony harmony)
        {
            try
            {
                var ids = typeof(ProfileIds).MakeByRefType();
                var target = AccessTools.DeclaredMethod(typeof(TransitPoint), nameof(TransitPoint.SeparateGroupPlayers),
                    new[] { typeof(string), ids, ids, typeof(bool).MakeByRefType() });
                if (target == null || target.ReturnType != typeof(ProfileIds) || !target.GetParameters()[3].IsOut)
                    throw new MissingMethodException(nameof(TransitPoint), nameof(TransitPoint.SeparateGroupPlayers));
                harmony.Patch(target, postfix: new HarmonyMethod(typeof(EchelonTransit), nameof(AfterGroupCheck)));
            }
            catch (Exception ex)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] Transit hook unavailable: " + ex.GetBaseException().Message);
            }
        }

        // Preserve EFT's three player sets. Only the partyIsFull decision changes
        // when the missing party members are our own activated escorts.
        private static void AfterGroupCheck(string __0, ref bool __3, ProfileIds __result)
        {
            if (__3 || string.IsNullOrEmpty(__0) || EchelonRuntime.ActiveMembers.Count == 0) return;
            try
            {
                if (__result == null || __result.Count == 0 ||
                    !EchelonRaidManager.TryGetTransitCommander(out var commander)) return;
                var seen = new HashSet<string>(StringComparer.Ordinal);
                int humans = 0, missingSeats = 0;
                bool commanderPresent = false;
                using var players = TransitPoint.GroupPlayers(__0).GetEnumerator();
                while (players.MoveNext())
                {
                    var player = players.Current;
                    if (!EchelonRaidManager.IsLiveObject(Gfl2Cast.As<UnityEngine.Object>(player)) ||
                        player.HealthController == null) return;
                    if (!player.HealthController.IsAlive) continue;
                    string id = player.ProfileId;
                    if (string.IsNullOrEmpty(id) || !seen.Add(id)) return;
                    if (__result.Contains(id))
                    {
                        if (player.IsAI) return;
                        if (Gfl2Ref.Same(commander, player)) commanderPresent = true;
                        humans++;
                    }
                    else
                    {
                        // A cached lobby ID, an unrelated friendly AI, or a human
                        // wearing a Doll outfit must not qualify for this exception.
                        if (!player.IsAI || !EchelonRuntime.TryGetMember(id, out var member) ||
                            !EchelonRuntime.ActiveMembers.Contains(member) || member.Seat < 1 ||
                            member.Seat > WardrobeAssignments.EscortSeats ||
                            !EchelonRaidManager.IsLiveObject(member.Player) || !Gfl2Ref.Same(member.Player, player) ||
                            !EchelonRaidManager.IsLiveObject(member.Commander) || !Gfl2Ref.Same(member.Commander, commander)) return;
                        int bit = 1 << (member.Seat - 1);
                        if ((missingSeats & bit) != 0) return;
                        missingSeats |= bit;
                    }
                }
                if (commanderPresent && humans == __result.Count && missingSeats != 0) __3 = true;
            }
            catch (Exception ex)
            {
                if (reported) return;
                reported = true;
                Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] Keeping native transit check: " + ex.GetBaseException().Message);
            }
        }
    }
}
