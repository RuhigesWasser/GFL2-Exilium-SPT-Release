using System;
using System.Collections.Generic;
using EFT;
using LogSource = Gfl2.Destroyer.Rendering.Plugin;

namespace Gfl2.Destroyer
{
    public static partial class EchelonRuntime
    {
        // The external 4.1.6 Full adapter owns its own tuning. Merely loading SAIN
        // does not set this delegate and must not disable the Demo's role curves.
        internal static BotSettingsComponents PrecisionFile(EchelonMemberState member, HashSet<EchelonMemberState> retried)
        {
            var bot = member.BotOwner;
            var settings = bot?.Settings;
            if (settings?.FileSettings == null || settings.Current == null || SainTryFindCloseContact != null)
                return null;
            if (!privateBotFileSettings.TryGetValue(settings, out var file))
            {
                // Spawn can run before EFT has built its settings. Retry once
                // after the live seat's weapon, aiming solver and settings exist.
                if (bot.BotState != EBotState.Active || !TryGetMemberByBot(bot, out var current) ||
                    !ReferenceEquals(current, member) || !retried.Add(member)) return null;
                file = EnsurePrivateBotFileSettings(bot);
            }
            if (file == null || !ReferenceEquals(file, settings.FileSettings) ||
                !ReferenceEquals(file, settings.Current.FileSettings)) return null;
            return file;
        }

        internal static bool PrecisionSain(BotOwner bot)
        {
            try { return ActiveSain416(bot) != null; }
            catch { return false; }
        }

        internal static bool PrecisionWeapon(EchelonMemberState m, bool rifle)
        {
            var item = m.Player?.HandsController?.Item;
            if (rifle)
            {
                // WeaponManager.IsNowAutomatic dereferences _currentWeaponInfo
                // during spawn and weapon changes, before it is guaranteed valid.
                var info = m.BotOwner?.WeaponManager?._currentWeaponInfo;
                return info != null && item != null && ReferenceEquals(info.weapon, item) &&
                    info.weapon.FireMode != null && CommanderCategory.Resolve(item) == 3 && !info.IsNowAutomatic;
            }
            int expected = DemoRoles.Lookup(m.CharacterSlug).WeaponClass switch
            {
                "HG" => 1, "SMG" => 2, "AR" => 4, "MG" => 5, "SG" => 6, _ => 0
            };
            return expected != 0 && CommanderCategory.Resolve(item) == expected;
        }
    }

    // Only the local escort manager drives these per-actor leases. No global difficulty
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
            private float appliedSpread, appliedClose, appliedSpeed, appliedDelay, appliedRecoil, appliedMaxRecoil;
            internal BotOwner Owner;
            internal BotSettingsComponents File;
            internal BotCoreSettings Core, OriginalCore;
            internal BotGlobalShootData Shoot, OriginalShoot;
            internal BotGlobalAimingSettings Aim, OriginalAim, PreviousSolverAim;
            internal BotAimingData Solver;
            internal bool BindSolver;
            internal EchelonRole Role;
            internal int Tier;
            internal bool Posted, Rifle;
            internal bool Owns() => ReferenceEquals(File.Core, Core) && ReferenceEquals(File.Shoot, Shoot) &&
                                    ReferenceEquals(File.Aiming, Aim);

            private void RestoreInherited(IBotAiming candidate)
            {
                var other = candidate as BotAimingData;
                if (other != null && !ReferenceEquals(other, Solver) && ReferenceEquals(other._owner, Owner) &&
                    ReferenceEquals(other._settings, Owner.Settings) && ReferenceEquals(other.AimingSettings, Aim))
                    other.AimingSettings = ReferenceEquals(File.Aiming, Aim) || File.Aiming == null ? OriginalAim : File.Aiming;
            }

            internal void Restore()
            {
                // A replacement belongs to whoever installed it. Never restore over it.
                try
                {
                    if (Solver != null && ReferenceEquals(Solver._owner, Owner) && ReferenceEquals(Solver.AimingSettings, Aim))
                        Solver.AimingSettings = BindSolver
                            ? OriginalAim
                            : (ReferenceEquals(File.Aiming, Aim) || File.Aiming == null ? OriginalAim : File.Aiming);
                }
                catch (Exception ex) { Warn(ex); }
                try
                {
                    // A newly created solver may have cached our temporary file settings
                    // even if the very next event was a weapon change, downing or exit.
                    var mgr = Owner?.AimingManager;
                    var cache = mgr?._aimingTypes;
                    if (cache != null)
                    {
                        var entries = cache.Values.GetEnumerator();
                        while (entries.MoveNext()) RestoreInherited(entries.Current);
                    }
                }
                catch (Exception ex) { Warn(ex); }
                try { if (ReferenceEquals(File.Aiming, Aim)) File.Aiming = OriginalAim; }
                catch (Exception ex) { Warn(ex); }
                try { if (ReferenceEquals(File.Shoot, Shoot)) File.Shoot = OriginalShoot; }
                catch (Exception ex) { Warn(ex); }
                try { if (ReferenceEquals(File.Core, Core)) File.Core = OriginalCore; }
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
                // EnsurePrivateBotFileSettings rebinds EFT's solver onto file.Aiming.
                // Always clone file.Aiming (which SAIN mutates) instead of a stale
                // solver reference; if a third-party mod installed a custom aiming
                // object on the solver, leave solver.AimingSettings untouched.
                BindSolver = ReferenceEquals(PreviousSolverAim, OriginalAim);
                Core = EchelonRuntime.CopyCategory(OriginalCore);
                Shoot = EchelonRuntime.CopyCategory(OriginalShoot);
                Aim = EchelonRuntime.CopyCategory(OriginalAim);
                if (Core == null || Shoot == null || Aim == null ||
                    ReferenceEquals(OriginalCore, Core) || ReferenceEquals(OriginalShoot, Shoot) ||
                    ReferenceEquals(Aim, OriginalAim) || ReferenceEquals(Aim, PreviousSolverAim)) return false;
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
                // Only scale the extra
                // first-contact delay, not the perception or reaction safety gates.
                Aim.FIRST_CONTACT_ADD_SEC *= row.Gain / .85f;
                appliedSpread = Core.ScatteringPerMeter;
                appliedClose = Core.ScatteringClosePerMeter;
                appliedSpeed = Core.AccuratySpeed;
                appliedDelay = Aim.FIRST_CONTACT_ADD_SEC;
                float recoil = convergence * (row.Recoil / 1.35f);
                Shoot.RECOIL_PER_METER *= recoil;
                Shoot.MAX_RECOIL_PER_METER *= recoil;
                appliedRecoil = Shoot.RECOIL_PER_METER;
                appliedMaxRecoil = Shoot.MAX_RECOIL_PER_METER;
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

            // Defense-in-depth fallback if SAIN writes its preset into active
            // categories without going through the ConfigureBot hook. Restore
            // untouched factors before taking the fresh baseline, guard NaN and
            // null clones, and preserve SAIN's Shoot edits without compounding.
            internal bool PresetChanged()
            {
                if (Core == null || Shoot == null || Aim == null ||
                    OriginalCore == null || OriginalShoot == null || OriginalAim == null) return false;
                if (float.IsNaN(Core.ScatteringPerMeter) || float.IsNaN(Core.ScatteringClosePerMeter) ||
                    float.IsNaN(Core.AccuratySpeed) || float.IsNaN(Aim.FIRST_CONTACT_ADD_SEC) ||
                    float.IsNaN(Shoot.RECOIL_PER_METER) || float.IsNaN(Shoot.MAX_RECOIL_PER_METER) ||
                    float.IsNaN(appliedSpread) || float.IsNaN(appliedClose) ||
                    float.IsNaN(appliedSpeed) || float.IsNaN(appliedDelay) ||
                    float.IsNaN(appliedRecoil) || float.IsNaN(appliedMaxRecoil)) return false;
                if (Core.ScatteringPerMeter == appliedSpread && Core.ScatteringClosePerMeter == appliedClose &&
                    Core.AccuratySpeed == appliedSpeed && Aim.FIRST_CONTACT_ADD_SEC == appliedDelay &&
                    Shoot.RECOIL_PER_METER == appliedRecoil && Shoot.MAX_RECOIL_PER_METER == appliedMaxRecoil)
                    return false;
                if (!EchelonRuntime.PrecisionSain(Owner)) return false;
                var core = EchelonRuntime.CopyCategory(Core);
                var shoot = EchelonRuntime.CopyCategory(Shoot);
                var aim = EchelonRuntime.CopyCategory(Aim);
                if (core == null || shoot == null || aim == null ||
                    ReferenceEquals(core, Core) || ReferenceEquals(shoot, Shoot) || ReferenceEquals(aim, Aim))
                    return false;
                if (core.ScatteringPerMeter == appliedSpread) core.ScatteringPerMeter = OriginalCore.ScatteringPerMeter;
                if (core.ScatteringClosePerMeter == appliedClose) core.ScatteringClosePerMeter = OriginalCore.ScatteringClosePerMeter;
                if (core.AccuratySpeed == appliedSpeed) core.AccuratySpeed = OriginalCore.AccuratySpeed;
                if (shoot.RECOIL_PER_METER == appliedRecoil) shoot.RECOIL_PER_METER = OriginalShoot.RECOIL_PER_METER;
                if (shoot.MAX_RECOIL_PER_METER == appliedMaxRecoil) shoot.MAX_RECOIL_PER_METER = OriginalShoot.MAX_RECOIL_PER_METER;
                if (aim.FIRST_CONTACT_ADD_SEC == appliedDelay) aim.FIRST_CONTACT_ADD_SEC = OriginalAim.FIRST_CONTACT_ADD_SEC;
                if (Rifle)
                {
                    aim.BAD_SHOOTS_OFFSET = OriginalAim.BAD_SHOOTS_OFFSET;
                    aim.BAD_SHOOTS_MAIN_COEF = OriginalAim.BAD_SHOOTS_MAIN_COEF;
                    aim.SCATTERING_DIST_MODIF = OriginalAim.SCATTERING_DIST_MODIF;
                    aim.XZ_COEF = OriginalAim.XZ_COEF;
                }
                OriginalCore = core;
                OriginalShoot = shoot;
                OriginalAim = aim;
                if (BindSolver) PreviousSolverAim = aim;
                return true;
            }
        }

        private static readonly Dictionary<EchelonMemberState, Lease> Active = new();
        private static readonly HashSet<EchelonMemberState> Released = new();
        private static readonly HashSet<EchelonMemberState> Retried = new();
        private static readonly HashSet<EchelonMemberState> Reported = new();
        private static readonly HashSet<EchelonMemberState> SuspendedForPreset = new();
        private static readonly HashSet<EchelonMemberState> PresetRefreshed = new();
        private static bool sainChecked;
        private static int warnings;

        private static void Warn(Exception ex)
        {
            if (warnings++ < 4) LogSource.Log?.LogWarning("[Escort precision] " + ex);
        }

        private static void Release(EchelonMemberState member)
        {
            if (Active.TryGetValue(member, out var previous))
            {
                Active.Remove(member);
                try
                {
                    if (!previous.Owns() || (previous.BindSolver && previous.Solver != null &&
                        !ReferenceEquals(previous.Solver.AimingSettings, previous.Aim)))
                        Released.Add(member);
                }
                catch (Exception ex) { Warn(ex); }
                previous.Restore();
            }
        }

        internal static void SuspendForPreset(EchelonMemberState member)
        {
            if (member == null) return;
            SuspendedForPreset.Add(member);
            PresetRefreshed.Remove(member);
            Release(member);
        }

        internal static void MarkPresetRefreshed(EchelonMemberState member)
        {
            if (member == null) return;
            SuspendedForPreset.Remove(member);
            PresetRefreshed.Add(member);
        }

        internal static void Forget(EchelonMemberState member)
        {
            if (member == null) return;
            Release(member);
            Released.Remove(member);
            Retried.Remove(member);
            Reported.Remove(member);
            SuspendedForPreset.Remove(member);
            PresetRefreshed.Remove(member);
        }

        internal static void ResetRaid()
        {
            foreach (var entry in Active.Values) entry.Restore();
            Active.Clear();
            Released.Clear();
            Retried.Clear();
            Reported.Clear();
            SuspendedForPreset.Clear();
            PresetRefreshed.Clear();
            sainChecked = false;
            warnings = 0;
        }

        internal static void Tick(EchelonMemberState member, EchelonRole role, int tier)
        {
            if (member == null || Released.Contains(member) || SuspendedForPreset.Contains(member)) return;
            try
            {
                if (!sainChecked)
                {
                    sainChecked = true;
                    EchelonRuntime.EnsureSainReads416();
                }
                var bot = member.BotOwner;
                if (bot == null || bot.BotState != EBotState.Active || member.IsDowned || !member.IsAlive ||
                    (tier != 3 && tier != 5) ||
                    (role != EchelonRole.Sniper && role != EchelonRole.Medic &&
                     role != EchelonRole.Defender && role != EchelonRole.Vanguard))
                {
                    Release(member);
                    return;
                }
                bool rifle = DemoRoles.Lookup(member.CharacterSlug).WeaponClass == "RF";
                var manager = bot.AimingManager;
                if (manager?._aimingTypes == null || !manager._aimingTypes.TryGetValue(manager._current, out var current) ||
                    !(current is BotAimingData solver) || !ReferenceEquals(bot, solver._owner) ||
                    !ReferenceEquals(bot.Settings, solver._settings) || !EchelonRuntime.PrecisionWeapon(member, rifle))
                {
                    Release(member);
                    return;
                }
                var file = EchelonRuntime.PrecisionFile(member, Retried);
                if (file == null)
                {
                    Release(member);
                    return;
                }
                bool posted = role == EchelonRole.Sniper && EchelonRuntime.IsOverwatchActive(member);
                bool presetChanged = PresetRefreshed.Remove(member);
                if (Active.TryGetValue(member, out var old))
                {
                    bool sameSolver = ReferenceEquals(old.Solver, solver);
                    if (!old.Owns() || (sameSolver && old.BindSolver && !ReferenceEquals(solver.AimingSettings, old.Aim)))
                    {
                        // Another mod replaced a category. Do not fight it on the next tick.
                        Released.Add(member);
                        Release(member);
                        return;
                    }
                    bool solverAlignedNow = sameSolver && !old.BindSolver &&
                        (ReferenceEquals(solver.AimingSettings, old.Aim) || ReferenceEquals(solver.AimingSettings, old.OriginalAim));
                    if (old.PresetChanged()) presetChanged = true;
                    if (!presetChanged && !solverAlignedNow && sameSolver && ReferenceEquals(old.File, file) &&
                        old.Posted == posted && old.Tier == tier && old.Role == role && old.Rifle == rifle) return;
                    Release(member);
                    if (Released.Contains(member)) return;
                }

                foreach (var other in Active.Values)
                    if (ReferenceEquals(other.File, file) || ReferenceEquals(other.Solver, solver)) return;
                var lease = new Lease();
                if (!lease.Configure(file, solver, role, tier, posted, rifle)) return;
                try
                {
                    file.Core = lease.Core;
                    file.Shoot = lease.Shoot;
                    file.Aiming = lease.Aim;
                    if (lease.BindSolver) solver.AimingSettings = lease.Aim;
                    if (!lease.Owns() || (lease.BindSolver && !ReferenceEquals(solver.AimingSettings, lease.Aim)))
                        throw new InvalidOperationException("Inactive precision settings");
                    Active.Add(member, lease);
                    bool firstReport = Reported.Add(member);
                    bool loggedRefresh = presetChanged && !firstReport;
                    if (firstReport || loggedRefresh)
                        LogSource.Log?.LogDebug($"[Escort precision] seat={member.Seat} role={role} tier={tier} rifle={rifle} posted={posted} presetRefresh={loggedRefresh} scatter={lease.Core.ScatteringPerMeter:F5}");
                }
                catch
                {
                    lease.Restore();
                    throw;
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
