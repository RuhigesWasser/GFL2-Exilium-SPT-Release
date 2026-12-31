using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT;

namespace Gfl2.Destroyer
{
    // Lives only for one clip selection, including fallback pools.
    internal struct SquadVoiceFilter
    {
        private readonly DestroyerAppearance owner;
        private bool? hasListener;

        internal SquadVoiceFilter(DestroyerAppearance owner)
        {
            this.owner = owner;
            hasListener = null;
        }

        internal static bool Applies(bool local, bool manual, bool scripted, bool custom, string source, string trigger)
        {
            if (!local || scripted || trigger == "FriendlyFire" || trigger == "TeamKill" ||
                trigger == "NeedHelp" || trigger == "OnFriendlyDown" || trigger == "Mandown" ||
                trigger == "HurtNearDeath") return false;
            // A rescue/interaction can use the same bank as ambient combat chatter.
            return custom ? source == "Mod.VoiceEvent.Auto" : !manual;
        }

        private bool HasListener()
        {
            var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            var main = world?.MainPlayer;
            var players = world?.RegisteredPlayers;
            if (main == null || players == null || world is HideoutGameWorld) return true;
            for (int i = 0; i < players.Count; i++)
            {
                var other = players[i];
                if (other == null || ReferenceEquals(other, main) || other.ProfileId == main.ProfileId) continue;
                bool sameGroup = !string.IsNullOrEmpty(main.GroupId) && main.GroupId == other.GroupId;
                // Fika guests need not derive from Player. Friendly Scavs need not be squad members.
                if (other.IsAI)
                {
                    if (main.Side == EPlayerSide.Savage ||
                        (!sameGroup && !owner.IsEscortActor(other.ProfileId, other.PlayerBody?.Equipment?.Id.ToString()))) continue;
                }
                else if (!sameGroup) continue;
                if (other.HealthController?.IsAlive == true && !EchelonRuntime.IsPlayerDowned(other)) return true;
            }
            return false;
        }

        internal bool Reject(string relative)
        {
            if (owner == null || hasListener == true || !RequiresListener(relative)) return false;
            if (!hasListener.HasValue) hasListener = HasListener();
            return !hasListener.Value;
        }

        // Mixed pools contain both solo observations and instructions. Keep the
        // observations eligible when the party has no standing members.
        private static readonly HashSet<string> TeamTakes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "commandermale/JP/core_Greetings_02.wav",
            "commandermale/JP/core_ExitLocated_04.wav",
            "commandermale/JP/core_OnFirstContact_03.wav",
            "commandermale/JP/core_OnFirstContact_05.wav",
            "commandermale/JP/core_InTheFront_02.wav",
            "commandermale/JP/core_OnFight_01.wav",
            "commandermale/JP/core_OnFight_02.wav",
            "commandermale/JP/core_OnFight_04.wav",
            "commandermale/JP/core_OnFight_05.wav",
            "commandermale/JP/core_SniperPhrase_02.wav",
            "commandermale/JP/core_OnEnemyShot_02.wav",
            "commandermale/JP/core_OnEnemyGrenade_01.wav",
            "commandermale/JP/core_OnOutOfAmmo_03.wav",
            "commandermale/JP/core_OnWeaponJammed_01.wav",
            "commandermale/JP/core_OnWeaponJammed_02.wav"
        };

        private static readonly string[] TeamPools =
        {
            "OnWeaponReload", "StartHeal", "OnGrenade", "GoodWork", "OnGoodWork",
            "CoverMe", "Covering", "Spreadout", "Regroup", "NeedSniper", "Sos", "Help"
        };

        // Explicit requests for help in mixed doll banks. Do not treat ordinary
        // second-person taunts or mentions of allies back at base as orders.
        private static readonly string[] Requests =
        {
            "掩护我", "请掩护", "帮我掩护", "替我掩护", "掩护一下", "帮我架",
            "替我架", "帮我盯", "替我盯", "支援我", "帮我挡", "帮我守",
            "全员提高", "各单位", "大家散开", "别扎堆", "全员检查", "保持队形"
        };

        internal static bool RequiresListener(string relative)
        {
            if (string.IsNullOrEmpty(relative)) return false;
            if (relative.IndexOf('\\') >= 0) relative = relative.Replace('\\', '/');
            if (relative.StartsWith("voices/", StringComparison.OrdinalIgnoreCase))
                relative = relative.Substring(7);
            if (TeamTakes.Contains(relative)) return true;
            const string prefix = "commandermale/JP/core_";
            if (relative.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                int end = relative.LastIndexOf('_');
                for (int i = 0; i < TeamPools.Length; ++i)
                    if (end == prefix.Length + TeamPools[i].Length &&
                        string.Compare(relative, prefix.Length, TeamPools[i], 0, TeamPools[i].Length, StringComparison.OrdinalIgnoreCase) == 0)
                        return true;
                return false;
            }
            if (relative.StartsWith("interactions/", StringComparison.OrdinalIgnoreCase)) return false;
            var line = VoiceSubtitleOverlay.LookupSubtitleLine(relative);
            if (string.IsNullOrEmpty(line)) return false;
            for (int i = 0; i < Requests.Length; ++i)
                if (line.IndexOf(Requests[i], StringComparison.Ordinal) >= 0) return true;
            return false;
        }
    }
}
