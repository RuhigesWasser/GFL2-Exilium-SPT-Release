using EFT;
using UnityEngine;

namespace Gfl2.Destroyer
{
    public static partial class EchelonRuntime
    {
        // Only observations compete here. A live weapon solution keeps the
        // existing solver and trigger authority. A cue can never promote itself
        // to an enemy, a live aim point or permission to fire.
        private enum LookSource501 : byte { None, Memory, CloseSound, Cue, Impact, Personal, Weapon }
        private enum ResponseMove501 : byte { Keep, Rally, StopFlank, SeekLane, SeekCover }
        private enum LookResult501 : byte { NoRequest, WeaponOwned, Applied, Unavailable, Cancelled }

        // Local to one evaluation, no retained EnemyInfo or shared mutable state.
        // The sequence identifies this seat's current command and attack report.
        private struct CombatDecision501
        {
            private readonly int frame, alert;
            private readonly float issued;
            private readonly EchelonOrder order;
            private readonly EchelonCombatOrderType directive;
            private readonly EchelonLock commandLock;
            private readonly EchelonMemberState owner;
            private Vector3 point;
            private float speed;
            private EnemyInfo observed;
            private bool consumed;
            internal LookSource501 Look { get; private set; }
            internal ResponseMove501 Move { get; private set; }
            internal Vector3 DestinationBearing { get; private set; }
            internal bool PersonallySeen => Look == LookSource501.Personal;
            internal bool ListenerTurn { get; private set; }

            // A verified sound can lack a personal EnemyInfo. It carries no
            // weapon authority and cannot displace an impact or sighting.
            internal void OfferBearing(Vector3 world, bool heard)
            {
                var source = heard ? LookSource501.CloseSound : LookSource501.Cue;
                if (consumed || Look >= source || !ValidBearing(world)) return;
                Look = source;
                ListenerTurn = heard;
                point = world;
                speed = 0f;
                observed = null;
            }

            internal CombatDecision501(EchelonMemberState seat, int alertId = 0) : this()
            {
                owner = seat;
                frame = Time.frameCount;
                alert = alertId;
                issued = seat.CommandIssuedTime;
                order = seat.Order;
                directive = seat.CombatOrder;
                commandLock = seat.Lock;
            }

            internal void Offer(LookSource501 source, Vector3 world, EnemyInfo contact = null, float turn = 0f)
            {
                if (consumed || source <= Look || source == LookSource501.Weapon || !ValidBearing(world)) return;
                if (source == LookSource501.Personal && contact?.IsVisible != true) return;
                if (!ReceiveClue501(owner, source, ref world, contact)) return;
                Look = source;
                ListenerTurn = false;
                point = world;
                speed = turn;
                observed = source == LookSource501.Personal ? contact : null;
            }

            internal void ReserveWeapon()
            {
                if (consumed) return;
                Look = LookSource501.Weapon;
                ListenerTurn = false;
            }

            // Separate the right to turn from the right to travel. Competing
            // proposals are settled before the first optional route is issued.
            internal void ResolveResponse(bool rally, bool stay, bool mayStep, bool mayAdvance,
                Vector3 impact, EnemyInfo visibleAttacker)
            {
                if (consumed) return;
                // Route throttling must not postpone observation of a live contact.
                if (visibleAttacker?.IsVisible == true && Look < LookSource501.Personal)
                    Offer(LookSource501.Personal, visibleAttacker.CurrPosition + Vector3.up * 1.25f, visibleAttacker);
                if (rally) { Move = ResponseMove501.Rally; return; }
                if (stay || Look == LookSource501.Weapon) { Move = ResponseMove501.StopFlank; return; }
                if (!mayAdvance) return;
                if (visibleAttacker?.IsVisible != true)
                    Offer(LookSource501.Impact, impact + Vector3.up * 1.25f);
                if (!mayStep || Look == LookSource501.CloseSound) return;
                if (PersonallySeen)
                {
                    DestinationBearing = point - Vector3.up * 1.25f;
                    Move = ResponseMove501.SeekLane;
                }
                else if (Look == LookSource501.Impact)
                {
                    DestinationBearing = point - Vector3.up * 1.25f;
                    Move = ResponseMove501.SeekCover;
                }
            }

            // A failed look invalidates any optional step that depended on it,
            // but cannot hold the bot back from regrouping or stopping a flank.
            private LookResult501 Unavailable()
            {
                if (Move == ResponseMove501.SeekLane || Move == ResponseMove501.SeekCover)
                    Move = ResponseMove501.Keep;
                return LookResult501.Unavailable;
            }

            internal LookResult501 Commit(EchelonMemberState m)
            {
                if (consumed) return LookResult501.Cancelled;
                consumed = true;
                if (!ReferenceEquals(owner, m) || frame != Time.frameCount || issued != m.CommandIssuedTime ||
                    order != m.Order || directive != m.CombatOrder || commandLock != m.Lock ||
                    (alert != 0 && commanderResponseId != alert) || !m.IsAlive || m.IsDowned ||
                    m.HoldFire || (m.HasUrgentRescueTask && m.IsPrimaryRescuer))
                    return LookResult501.Cancelled;
                var bot = m.BotOwner;
                if (bot == null || bot.DoorOpener?.Interacting == true || m.IsBagOpenByCommander ||
                    EmergencyRegroupPending(m)) return LookResult501.Cancelled;
                if (Look == LookSource501.Weapon) return LookResult501.WeaponOwned;
                if (Look == LookSource501.None) return LookResult501.NoRequest;
                if (bot.Steering == null || bot.Steering._blockSteering || bot.LookedTransform != null ||
                    bot.Medecine?.Using == true) return Unavailable();
                // Losing the chosen observation while evaluating cannot reveal
                // fresh world coordinates or transfer its rights to a report.
                if (PersonallySeen && (observed?.IsVisible != true ||
                    observed.Person?.HealthController?.IsAlive != true || IsPlayerDowned(observed.Person) ||
                    IsForbiddenNeutralTarget(observed.Person) || bot.BotsGroup?.IsAlly(observed.Person) == true))
                    return Unavailable();
                if (!m.Cycle.TryAttend(frame)) return Unavailable();
                if (speed > 0f) bot.Steering.LookToPoint(point, speed);
                else bot.Steering.LookToPoint(point);
                return LookResult501.Applied;
            }
        }
    }
}
