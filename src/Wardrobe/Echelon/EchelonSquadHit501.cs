using EFT;
using EFT.Ballistics;
using UnityEngine;

namespace Gfl2.Destroyer
{
    public static partial class EchelonRuntime
    {
        // Called only from ManageAggressor. Separate the hit from the much less
        // frequent squad report, as in BlackGoons' RecordGuardHit / ProtectAgainst.
        internal static void NoteSquadHit501(Player victim, DamageInfo hit)
        {
            if (LootSettledForCurrentRaid || !DemoFrameArmor.IsCombatDamageType(hit.DamageType)) return;
            var id = victim.ProfileId;
            if (victim.IsAI && !IsEchelonProfile(id)) return;
            if (TryGetMember(id, out var seat) && !Gfl2Ref.Same(seat.Player, victim)) return;

            var attacker = hit.Player?.iPlayer;
            var group = AlliedBotsGroup;
            if (attacker == null || Gfl2Ref.Same(victim, attacker) || IsForbiddenNeutralTarget(attacker) ||
                group?.IsAlly(attacker) == true) return;

            // Every impact interrupts quiet time, including a burst during a
            // revive or a hit before the reporter has an active squad brain.
            float now = Time.time;
            LastSquadHitTime = now;
            if (seat != null) seat.LastHostileHitAt = now;
            try { EchelonRescueSystem.NoteIncomingFire(attacker); } catch { }

            if (group == null || attacker.HealthController?.IsAlive != true || IsPlayerDowned(attacker)) return;
            if (!group.IsEnemy(attacker))
            {
                group.AddEnemy(attacker, EBotEnemyCause.addCauseGroup);
                if (!group.IsEnemy(attacker) || group.IsAlly(attacker)) return;
            }

            // Co-op players and incapacitated members have no eligible bot to
            // speak for them. Never substitute the first standing squad member.
            if (seat == null || (now < seat.NextHitReportAt && Gfl2Ref.Same(attacker, seat.LastReportedAttacker)) ||
                !CanReportHit501(seat, group) || SquadSeesAttacker501(group, attacker)) return;

            var origin = attacker.Position;
            if (!(origin.sqrMagnitude < float.MaxValue)) return;
            group.ReportAboutEnemy(attacker, EEnemyPartVisibleType.Sence, seat.BotOwner);
            seat.LastReportedAttacker = attacker;
            seat.NextHitReportAt = now + 0.6f;
            group.SetEnemyPos(attacker, origin, EEnemyPartVisibleType.Sence);
        }

        private static bool CanReportHit501(EchelonMemberState seat, BotsGroup group)
        {
            var bot = seat?.BotOwner;
            return bot != null && !seat.IsDowned && seat.IsAlive && bot.BotState == EBotState.Active &&
                Gfl2Ref.Same(bot.GetPlayer, seat.Player) && Gfl2Ref.Same(bot.BotsGroup, group);
        }

        // A personal sighting is stronger than an impact cue, even when that
        // observer has no clear firing lane. Do not replace it with weaker data.
        private static bool SquadSeesAttacker501(BotsGroup group, IPlayer attacker)
        {
            var members = ActiveMembers;
            for (int i = 0; i < members.Count; ++i)
            {
                var observer = members[i];
                if (!CanReportHit501(observer, group)) continue;
                var bot = observer.BotOwner;
                // A hostility repair can briefly remove the dictionary entry
                // while the native goal still has a valid personal sighting.
                var goal = bot.Memory?.GoalEnemy;
                if (goal != null && Gfl2Ref.Same(goal.Person, attacker) &&
                    Gfl2Ref.Same(goal.Owner, bot) && goal.IsVisible) return true;
                var infos = bot.EnemiesController?.EnemyInfos;
                if (infos != null && infos.TryGetValue(attacker, out var info) && info != null &&
                    Gfl2Ref.Same(info.Owner, bot) && Gfl2Ref.Same(info.Person, attacker) && info.IsVisible)
                    return true;
            }
            return false;
        }
    }
}
