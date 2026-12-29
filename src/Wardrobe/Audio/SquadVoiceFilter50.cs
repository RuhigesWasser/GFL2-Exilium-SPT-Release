using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT;

namespace Gfl2.Destroyer
{
    // This value is scoped to one automatic local voice selection. Resolve the
    // audience lazily, at most once even if every take in a pool needs a listener.
    internal struct SquadVoiceFilter50
    {
        private readonly DestroyerAppearance owner;
        private readonly Player speaker;
        private bool? hasListener;

        internal SquadVoiceFilter50(DestroyerAppearance owner, Player speaker)
        {
            this.owner = owner;
            this.speaker = speaker;
            hasListener = null;
        }

        internal static bool IsCompanion(DestroyerAppearance plugin, Player main, IPlayer other)
        {
            if (main == null || other == null || Gfl2Ref.Same(main, other)) return false;
            // A neutral PMC, an allied Scav, or somebody else's follower can be
            // friendly to the local player without being part of their squad.
            if (!string.IsNullOrEmpty(main.GroupId) && main.GroupId == other.GroupId &&
                (!other.IsAI || main.Side != EPlayerSide.Savage))
                return true;
            if (main.Side == EPlayerSide.Savage || plugin == null) return false;
            return plugin.IsEscortActor(other.ProfileId, other.PlayerBody?.Equipment?.Id.ToString());
        }

        // A kill event can carry a profile-only proxy. Look it up only for that
        // event, never inside the normal squad scan or the voice candidate loop.
        internal static IPlayer ResolveAggressor(GameWorld world, IPlayer actor)
        {
            if (actor == null || !string.IsNullOrEmpty(actor.GroupId) || Gfl2Cast.As<Player>(actor) != null)
                return actor;
            string id = actor.ProfileId;
            var players = world?.RegisteredPlayers;
            if (players == null || string.IsNullOrEmpty(id)) return actor;
            for (int i = 0; i < players.Count; ++i)
            {
                var registered = players[i];
                if (registered != null && registered.ProfileId == id) return registered;
            }
            return actor;
        }

        private bool HasListener()
        {
            var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            var main = world?.MainPlayer;
            var players = world?.RegisteredPlayers;
            if (main == null || players == null || (speaker != null && !Gfl2Ref.Same(main, speaker)))
                return false;
            for (int i = 0; i < players.Count; i++)
            {
                // ObservedPlayerView implements IPlayer without deriving from Player.
                var other = players[i];
                if (!IsCompanion(owner, main, other) || other.HealthController?.IsAlive != true) continue;
                var player = Gfl2Cast.As<Player>(other);
                if (player != null ? !CharacterAudio.IsPlayerDowned(player) : !EchelonRuntime.IsPlayerDowned(other))
                    return true;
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
            "commandermale/JP/core_OnWeaponJammed_02.wav",
            "interactions/cmdr_easter/map_groundzero_01.wav"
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
