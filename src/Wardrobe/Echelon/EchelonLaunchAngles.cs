using System;
using System.Text;
using EFT;
using EFT.Ballistics;
using EFT.InventoryLogic;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal static partial class EchelonResponseMetrics
    {
        // The existing post-original launch hook already identifies the active member
        // and rejects child shots. No extra Harmony patch, target scan or frame loop.
        static partial void ObserveLaunchAngle(EchelonMemberState member, Shot shot)
        {
            try { EchelonLaunchAngles.Launch(member, shot, TraceEnabled); }
            catch { } // An expired handle must not interrupt any other observer.
        }

        static partial void PumpLaunchAngles(bool end)
        {
            if (!TraceEnabled) return;
            try { EchelonLaunchAngles.Pump(end, OnMainThread); }
            catch { } // In particular, teardown may have already disposed the logger.
        }
    }

    // Four fixed seats. No projectile, weapon, target, ID or position is retained.
    // These are single-projectile launch samples, not verified trigger or hit counts.
    internal static class EchelonLaunchAngles
    {
        private static Row[] rows;
        private static float nextReport;
        private static int reports;

        private static bool Valid(Vector3 v) => v.sqrMagnitude > .001f && v.sqrMagnitude < float.MaxValue;

        private static double Pitch(Vector3 v) =>
            Math.Atan2(v.y, Math.Sqrt((double)v.x * v.x + (double)v.z * v.z)) * (180d / Math.PI);

        private static int Tenths(double angle) => (int)Math.Round(angle * 10d, MidpointRounding.AwayFromZero);

        // Compare two directions, not two absolute world positions. Positive pitch is up.
        // Separate denominators prevent a missing reference from looking like a perfect shot.
        private struct Comparison
        {
            private int n, below15, off18, close5, reverse5;
            private long angle10, pitchDelta10;

            internal void Add(Vector3 launch, double pitch, Vector3 reference)
            {
                if (!Valid(reference)) return;
                float angle = Vector3.Angle(launch, reference);
                if (!(angle >= 0f && angle <= 180f)) return;
                double delta = pitch - Pitch(reference);
                ++n;
                angle10 += Tenths(angle);
                pitchDelta10 += Tenths(delta);
                if (delta <= -15d) ++below15;
                if (angle >= 18f) ++off18;
                if (angle <= 5f) ++close5;
                if (angle >= 175f) ++reverse5;
            }

            internal void Append(StringBuilder b, string field)
            {
                b.Append(' ').Append(field).Append('=').Append(n).Append('/').Append(angle10)
                    .Append('/').Append(pitchDelta10).Append('/').Append(below15).Append('/').Append(off18)
                    .Append('/').Append(close5).Append('/').Append(reverse5);
            }
        }

        private sealed class Row
        {
            internal readonly WeakReference<EchelonMemberState> Owner;
            internal readonly int Generation;
            internal int Parents, Skipped, Samples, Down15, Tracked, MissingOrigin, Errors;
            internal long Pitch10;
            internal Comparison Last, Real, Look, Weapon, Barrel;
            internal bool Dirty;

            internal Row(EchelonMemberState member, int generation)
            {
                Owner = new WeakReference<EchelonMemberState>(member);
                Generation = generation;
            }

            internal string Summary(int seat, int report, bool end)
            {
                var b = new StringBuilder(384);
                b.Append("[Escort angles] seat=").Append(seat).Append(" generation=").Append(Generation)
                    .Append(" report=").Append(report).Append(" final=").Append(end ? 1 : 0)
                    .Append(" parent=").Append(Parents).Append(" skip=").Append(Skipped)
                    .Append(" n=").Append(Samples).Append(" pitch10Sum=").Append(Pitch10)
                    .Append(" down15=").Append(Down15).Append(" visTrack=").Append(Tracked)
                    .Append(" badOrigin=").Append(MissingOrigin).Append(" errors=").Append(Errors);
                Last.Append(b, "last");
                Real.Append(b, "real");
                Look.Append(b, "look");
                Weapon.Append(b, "weapon");
                Barrel.Append(b, "barrel");
                return b.ToString();
            }
        }

        // Same ordinary single-bullet definition as the RF sampler, without an RF role gate.
        // HasGrenaderComponent is present on some valid heavy bullets.
        private static bool Ordinary(Shot shot, out Weapon gun)
        {
            gun = Gfl2Cast.As<Weapon>(shot.Weapon);
            if (gun == null || gun.IsGrenadeLauncher) return false;
            var a = Gfl2Cast.As<Ammo>(shot.Ammo);
            if (a == null || !(a.InitialSpeed > 0f && a.InitialSpeed < float.MaxValue) ||
                a.ProjectileCount != 1 || !string.Equals(a.ammoType, "bullet", StringComparison.OrdinalIgnoreCase))
                return false;
            var template = a.AmmoTemplate;
            return template != null && !template.IsLightAndSoundShot &&
                template.ExplosionStrength == 0f && template.FragmentsCount == 0;
        }

        // An absent/swapped firearm must not contribute another weapon's direction.
        private static void ReadWeapon(Row row, Player player, Weapon gun, Vector3 velocity, double pitch)
        {
            if (player == null) return;
            var hands = Gfl2Cast.As<Player.FirearmController>(player.HandsController);
            if (hands == null || !Gfl2Ref.Same(hands.Item, gun)) return;
            // The native direction getter may dereference the current barrel's Transform.
            var port = hands.CurrentFireport;
            if (port == null || port.Original == null) return;
            row.Weapon.Add(velocity, pitch, hands.WeaponDirection);
            // SAIN's independent transform basis. This may differ from an AI's
            // virtual WeaponDirection; do not apply the native shot adjustment twice.
            var local = player.LocalShotDirection;
            if (local.sqrMagnitude > .8f && local.sqrMagnitude < 1.2f)
                row.Barrel.Add(velocity, pitch, port.Original.TransformDirection(local));
        }

        // No gun, brain, shot vector or collision state is modified in a ballistics
        // callback. The regular owner may consume one short-lived steering correction.
        private static void CheckLaunch(EchelonMemberState member, Shot shot, Weapon gun, Vector3 velocity)
        {
            int age = Time.frameCount - member.LastAimUpdateFrame;
            if (!member.HasAimPoint || member.LastAimUpdateFrame < 0 || age < 0 || age > 1 ||
                !Valid(member.LastAimPoint) || !Valid(velocity)) return;
            var bot = member.BotOwner;
            var contact = member.TrackingEnemy;
            if (contact == null || !Gfl2Ref.Same(contact, bot?.Memory?.GoalEnemy) || !contact.IsVisible ||
                !Gfl2Ref.Same(Gfl2Cast.As<Player.FirearmController>(member.Player?.HandsController)?.Item, gun)) return;
            var wanted = member.LastAimPoint - shot.StartPosition;
            if (!(wanted.sqrMagnitude >= 12f * 12f && wanted.sqrMagnitude < float.MaxValue)) return;
            var solver = bot.AimingManager?.CurrentAiming;
            if (solver == null) return;
            var real = solver.RealTargetPoint;
            if (!Valid(real) || !((member.LastAimPoint - real).sqrMagnitude <= 3.25f * 3.25f)) return;
            if (Vector3.Angle(velocity, wanted) >= 25f &&
                Vector3.Angle(velocity, real - shot.StartPosition) >= 25f)
            {
                member.DriftContact = contact;
                member.DriftAt = Time.time;
            }
            else member.DriftContact = null;
        }

        internal static void Launch(EchelonMemberState member, Shot shot, bool observe = true)
        {
            int i = member.Seat - 1;
            if (i < 0 || i >= 4 || shot == null || shot.Parent != null) return;
            if (!observe)
            {
                if (Ordinary(shot, out var current)) CheckLaunch(member, shot, current, shot.StartVelocity);
                return;
            }
            rows ??= new Row[4];
            var row = rows[i];
            if (row == null || !row.Owner.TryGetTarget(out var owner) || !ReferenceEquals(member, owner))
                rows[i] = row = new Row(member, (row?.Generation ?? 0) + 1);
            ++row.Parents;
            row.Dirty = true;
            Vector3 v;
            Weapon gun;
            try
            {
                if (!Ordinary(shot, out gun) || !Valid(v = shot.StartVelocity)) { ++row.Skipped; return; }
            }
            catch { ++row.Skipped; ++row.Errors; return; }
            try { CheckLaunch(member, shot, gun, v); }
            catch { ++row.Errors; }
            double pitch = Pitch(v);
            ++row.Samples;
            row.Pitch10 += Tenths(pitch);
            if (pitch <= -15d) ++row.Down15;

            try { ReadWeapon(row, member.Player, gun, v, pitch); }
            catch { ++row.Errors; }
            var bot = member.BotOwner;
            if (bot == null) return;
            try { row.Look.Add(v, pitch, bot.LookDirection); }
            catch { ++row.Errors; }
            try
            {
                var target = bot.Memory?.GoalEnemy;
                var person = target?.Person;
                if (person == null || !target.IsVisible || !Gfl2Ref.Same(person, member.TrackingEnemy?.Person)) return;
                ++row.Tracked;
                Vector3 origin = shot.StartPosition;
                if (!(origin.sqrMagnitude < float.MaxValue)) { ++row.MissingOrigin; return; }
                int age = Time.frameCount - member.LastAimUpdateFrame;
                if (member.HasAimPoint && member.LastAimUpdateFrame >= 0 && age >= 0 && age <= 1 &&
                    Valid(member.LastAimPoint))
                    row.Last.Add(v, pitch, member.LastAimPoint - origin);
                var aim = bot.AimingManager?.CurrentAiming;
                if (aim != null)
                {
                    var point = aim.RealTargetPoint;
                    if (Valid(point)) row.Real.Add(v, pitch, point - origin);
                }
            }
            catch { ++row.Errors; }
        }

        internal static void Pump(bool end, bool mainThread)
        {
            try
            {
                if (rows == null || !mainThread) return;
                if (!end)
                {
                    if (reports >= 90) return;
                    float now = Time.time;
                    if (nextReport == 0f) nextReport = now + 60f;
                    if (now < nextReport) return;
                    nextReport = now + 60f;
                    ++reports;
                }
                for (int i = 0; i < rows.Length; ++i)
                {
                    var row = rows[i];
                    if (row == null || (!end && !row.Dirty)) continue;
                    Rendering.Plugin.Log?.LogInfo(row.Summary(i + 1, reports, end));
                    row.Dirty = false;
                }
            }
            finally
            {
                if (end)
                {
                    rows = null;
                    nextReport = 0f;
                    reports = 0;
                }
            }
        }
    }
}
