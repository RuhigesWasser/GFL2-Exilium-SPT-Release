using System;
using System.Collections.Generic;
using EFT;
using LogSource = Gfl2.Destroyer.Rendering.Plugin;

namespace Gfl2.Destroyer
{
    public static partial class EchelonRuntime
    {
        // Do not take ownership from another adapter or create private settings in the hot path.
        internal static BotSettingsComponents PrecisionFile(BotOwner bot)
        {
            var settings = bot?.Settings;
            if (settings == null || settings.Pointer == IntPtr.Zero || SainTryFindCloseContact != null ||
                !privateBotFileSettings.TryGetValue(settings.Pointer, out var file) || file == null ||
                !Gfl2Ref.Same(file, settings.FileSettings) ||
                !Gfl2Ref.Same(file, settings.Current?.FileSettings)) return null;
            return file;
        }

        internal static bool PrecisionWeapon(EchelonMemberState m, bool rifle)
        {
            if (rifle) return IsEquippedSingleRifle(m);
            int expected = DemoEscortRoster.Lookup(m.CharacterSlug).WeaponClass switch
            {
                "HG" => 1, "SMG" => 2, "AR" => 4, "MG" => 5, "SG" => 6, _ => 0
            };
            return expected != 0 && CommanderCategory.Resolve(m.Player?.HandsController?.Item) == expected;
        }
    }

    // Only the local 5.0 Demo drives these per-actor leases. No global difficulty
    // edits, no changes to projectiles, role damage, trigger readiness or visibility.
    internal static class DemoRiflePrecision
    {
        private readonly struct Row
        {
            internal readonly float Gain, Accuracy, Scatter, Recoil;
            internal Row(float gain, float accuracy, float scatter, float recoil)
            { Gain = gain; Accuracy = accuracy; Scatter = scatter; Recoil = recoil; }
        }

        // Design §5.2, the two playable ranks. SAIN coefficients are relative to
        // that solver. EFT hard PMC starts at .045, below the old .060 follow value.
        private static Row Curve(EchelonRole role, bool high, bool posted) => role switch
        {
            EchelonRole.Medic => high ? new Row(.60f, .29f, .076f, 1.22f) : new Row(.85f, .35f, .092f, 1.35f),
            EchelonRole.Defender => high ? new Row(.30f, .25f, .070f, 1.18f) : new Row(.46f, .32f, .084f, 1.32f),
            EchelonRole.Vanguard => high ? new Row(.16f, .12f, .027f, .78f) : new Row(.24f, .19f, .038f, .92f),
            EchelonRole.Sniper when posted => high ? new Row(.13f, .12f, .017f, .68f) : new Row(.21f, .18f, .027f, .84f),
            EchelonRole.Sniper => high ? new Row(.32f, .22f, .060f, 1.02f) : new Row(.42f, .27f, .068f, 1.12f),
            _ => throw new ArgumentOutOfRangeException(nameof(role))
        };

        private sealed class Lease
        {
            internal BotOwner Owner;
            internal BotSettingsComponents File;
            internal BotCoreSettings Core, OriginalCore;
            internal BotGlobalShootData Shoot, OriginalShoot;
            internal BotGlobalAimingSettings Aim, OriginalAim, PreviousSolverAim;
            internal BotAimingData Solver;
            internal EchelonRole Role;
            internal int Tier;
            internal bool Posted, Rifle;
            internal bool Owns() => Gfl2Ref.Same(File.Core, Core) && Gfl2Ref.Same(File.Shoot, Shoot) &&
                                    Gfl2Ref.Same(File.Aiming, Aim);

            private void RestoreInherited(IBotAiming candidate)
            {
                var other = candidate?.TryCast<BotAimingData>();
                if (other != null && !Gfl2Ref.Same(other, Solver) && Gfl2Ref.Same(other._owner, Owner) &&
                    Gfl2Ref.Same(other._settings, Owner.Settings) && Gfl2Ref.Same(other.AimingSettings, Aim))
                    other.AimingSettings = Gfl2Ref.Same(File.Aiming, Aim) || File.Aiming == null ? OriginalAim : File.Aiming;
            }

            internal void Restore()
            {
                // A replacement belongs to whoever installed it. Never restore over it.
                try
                {
                    if (Solver != null && Gfl2Ref.Same(Solver._owner, Owner) && Gfl2Ref.Same(Solver.AimingSettings, Aim))
                        Solver.AimingSettings = PreviousSolverAim;
                }
                catch (Exception ex) { Warn(ex); }
                try
                {
                    // A newly created solver may have cached our temporary file settings
                    // even if the very next event was a weapon change, downing or exit.
                    var mgr = Owner?.AimingManager;
                    RestoreInherited(mgr?.CurrentAiming);
                    var cache = mgr?._aimingTypes;
                    if (cache != null)
                    {
                        var entries = cache.Values.GetEnumerator();
                        while (entries.MoveNext()) RestoreInherited(entries.Current);
                    }
                }
                catch (Exception ex) { Warn(ex); }
                try { if (Gfl2Ref.Same(File.Aiming, Aim)) File.Aiming = OriginalAim; }
                catch (Exception ex) { Warn(ex); }
                try { if (Gfl2Ref.Same(File.Shoot, Shoot)) File.Shoot = OriginalShoot; }
                catch (Exception ex) { Warn(ex); }
                try { if (Gfl2Ref.Same(File.Core, Core)) File.Core = OriginalCore; }
                catch (Exception ex) { Warn(ex); }
            }

            internal bool Configure(BotSettingsComponents file, BotAimingData solver, EchelonRole role,
                                    int tier, bool posted, bool rifle)
            {
                File = file;
                Solver = solver;
                Owner = solver._owner;
                Role = role;
                Tier = tier;
                Posted = posted;
                Rifle = rifle;
                OriginalCore = file.Core;
                OriginalShoot = file.Shoot;
                OriginalAim = file.Aiming;
                PreviousSolverAim = solver.AimingSettings;
                if (OriginalCore == null || OriginalShoot == null || OriginalAim == null || PreviousSolverAim == null)
                    return false;
                Core = EchelonRuntime.CopyCategory(OriginalCore);
                Shoot = EchelonRuntime.CopyCategory(OriginalShoot);
                // The active solver can still hold its pre-isolation aiming preset.
                Aim = EchelonRuntime.CopyCategory(PreviousSolverAim);
                if (Core == null || Shoot == null || Aim == null ||
                    Gfl2Ref.Same(OriginalCore, Core) || Gfl2Ref.Same(OriginalShoot, Shoot) ||
                    Gfl2Ref.Same(Aim, PreviousSolverAim) || Gfl2Ref.Same(Aim, OriginalAim)) return false;
                bool high = tier == 5;
                var row = Curve(role, high, posted);
                float convergence = high ? .84f : .92f;
                // Scale from the unmodified individual preset every time. For a
                // follow rifle, compensate for fewer chances without firing faster.
                float spread = convergence * (row.Scatter / .092f);
                bool marksman = rifle && role == EchelonRole.Sniper;
                if (marksman)
                    spread *= posted ? (high ? .50f : .64f) : (high ? .32f : .46f);
                else if (rifle)
                    spread *= .70f;
                Core.ScatteringPerMeter *= spread;
                Core.ScatteringClosePerMeter *= spread;
                Core.AccuratySpeed *= row.Accuracy / .35f;
                // 5.0 no longer exposes Core.GainSightCoef. Only scale the extra
                // first-contact delay, not the perception or reaction safety gates.
                Aim.FIRST_CONTACT_ADD_SEC *= row.Gain / .85f;
                float recoil = convergence * (row.Recoil / 1.35f);
                Shoot.RECOIL_PER_METER *= recoil;
                Shoot.MAX_RECOIL_PER_METER *= recoil;
                if (rifle)
                {
                    // SAIN used a different offset model. Keep some native error
                    // and all recoil, including for the best deployed marksman.
                    Aim.BAD_SHOOTS_OFFSET *= marksman
                        ? (posted ? (high ? .02f : .04f) : (high ? .04f : .08f))
                        : (high ? .09f : .16f);
                    Aim.BAD_SHOOTS_MAIN_COEF = Math.Min(Aim.BAD_SHOOTS_MAIN_COEF, high ? .30f : .39f);
                    Aim.SCATTERING_DIST_MODIF = Math.Min(Aim.SCATTERING_DIST_MODIF,
                        posted ? (high ? .47f : .55f) : (high ? .55f : .60f));
                    Aim.XZ_COEF = Math.Min(Aim.XZ_COEF, marksman
                        ? (high ? .04f : .09f) : (high ? .10f : .20f));
                }
                return true;
            }
        }

        private static readonly Dictionary<EchelonMemberState, Lease> Active = new();
        private static readonly HashSet<EchelonMemberState> Released = new();
        private static int warnings, reports;

        private static void Warn(Exception ex)
        {
            if (warnings++ < 4) LogSource.Log?.LogWarning("[Escort precision] " + ex.GetType().Name);
        }

        private static void Release(EchelonMemberState member)
        {
            if (Active.TryGetValue(member, out var previous))
            {
                Active.Remove(member);
                try
                {
                    if (!previous.Owns() || (previous.Solver != null &&
                        !Gfl2Ref.Same(previous.Solver.AimingSettings, previous.Aim)))
                        Released.Add(member);
                }
                catch (Exception ex) { Warn(ex); }
                previous.Restore();
            }
        }

        internal static void Forget(EchelonMemberState member)
        {
            if (member == null) return;
            Release(member);
            Released.Remove(member);
        }

        internal static void ResetRaid()
        {
            foreach (var entry in Active.Values) entry.Restore();
            Active.Clear();
            Released.Clear();
            reports = warnings = 0;
        }

        internal static void Tick(EchelonMemberState member, EchelonRole role, int tier)
        {
            if (member == null || Released.Contains(member)) return;
            try
            {
                var bot = member.BotOwner;
                if (bot == null || member.IsDowned || !member.IsAlive || (tier != 3 && tier != 5) ||
                    (role != EchelonRole.Sniper && role != EchelonRole.Medic &&
                     role != EchelonRole.Defender && role != EchelonRole.Vanguard))
                {
                    Release(member);
                    return;
                }
                bool rifle = DemoEscortRoster.Lookup(member.CharacterSlug).WeaponClass == "RF";
                var file = EchelonRuntime.PrecisionFile(bot);
                var solver = bot.AimingManager?.CurrentAiming?.TryCast<BotAimingData>();
                if (file == null || solver == null || !Gfl2Ref.Same(bot, solver._owner) ||
                    !Gfl2Ref.Same(bot.Settings, solver._settings) || !EchelonRuntime.PrecisionWeapon(member, rifle))
                {
                    Release(member);
                    return;
                }
                bool posted = role == EchelonRole.Sniper && EchelonRuntime.IsOverwatchActive(member);
                if (Active.TryGetValue(member, out var old))
                {
                    bool sameSolver = Gfl2Ref.Same(old.Solver, solver);
                    if (!old.Owns() || (sameSolver && !Gfl2Ref.Same(solver.AimingSettings, old.Aim)))
                    {
                        // Another mod replaced a category. Do not fight it on the next tick.
                        Released.Add(member);
                        Release(member);
                        return;
                    }
                    if (sameSolver && Gfl2Ref.Same(old.File, file) && old.Posted == posted &&
                        old.Tier == tier && old.Role == role && old.Rifle == rifle) return;
                    Release(member);
                    if (Released.Contains(member)) return;
                }

                foreach (var other in Active.Values)
                    if (Gfl2Ref.Same(other.File, file) || Gfl2Ref.Same(other.Solver, solver)) return;
                var lease = new Lease();
                if (!lease.Configure(file, solver, role, tier, posted, rifle)) return;
                try
                {
                    file.Core = lease.Core;
                    file.Shoot = lease.Shoot;
                    file.Aiming = lease.Aim;
                    solver.AimingSettings = lease.Aim;
                    if (!lease.Owns() || !Gfl2Ref.Same(solver.AimingSettings, lease.Aim))
                        throw new InvalidOperationException("Inactive precision settings");
                    Active.Add(member, lease);
                }
                catch
                {
                    lease.Restore();
                    throw;
                }
                if (reports < 24 && Environment.GetEnvironmentVariable("GFL2_RESPONSE_TRACE") == "1")
                {
                    ++reports;
                    LogSource.Log?.LogInfo(FormattableString.Invariant(
                        $"[Escort precision] seat={member.Seat} role={role} tier={tier} posted={posted} rf={rifle} core={lease.OriginalCore.ScatteringPerMeter:F5}->{file.Core.ScatteringPerMeter:F5} current={bot.Settings.Current.CurrentScattering:F5} close={file.Core.ScatteringClosePerMeter:F5} aimTime={file.Core.AccuratySpeed:F4} solverOffset={solver.AimingSettings.BAD_SHOOTS_OFFSET:F4} exponent={solver.AimingSettings.SCATTERING_DIST_MODIF:F4}"));
                }
            }
            catch (Exception ex)
            {
                Release(member);
                Warn(ex);
            }
        }
    }
}
