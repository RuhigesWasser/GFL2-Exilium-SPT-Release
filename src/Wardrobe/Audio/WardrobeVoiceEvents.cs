using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using Comfort.Common;
using CommonAssets.Scripts.Game;
using EFT;
using EFT.Ballistics;
using EFT.HealthSystem;
using EFT.Interactive;
using EFT.Interactive.SecretExfiltrations;
using EFT.InventoryLogic;
using EFT.Vehicle;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.Destroyer
{
    // Comprehensive, well-calibrated local-player voice trigger system:
    // - Activates missing EFT player callouts (ExitLocated, StartHeal, OnWeaponReload, OnGrenade,
    //   OnWeaponJammed, OnOutOfAmmo, LegBroken, HandBroken, Dehydrated, Exhausted, Frozen, Greetings,
    //   LootKey/Money/Weapon, KnifeKill, OnGoodWork, SniperPhrase, OnSwitchToMeleeWeapon)
    // - Unlocks all previously unused GFL2 manifest keys (Boss, Follower, Cultist, Zombie, Btr,
    //   LightBleeding, HeavyBleeding, NeedArmor, Killederdeaf, Mandown, Alone, Attention)
    // - Evaluates damage severity strictly AFTER ActiveHealthController.ApplyDamage completes
    //   (after blacked-limb overflow, bleeding/fracture, KeepMeAlive downed interception, and Kill)
    //   so heavy/critical/downed hits never falsely play light hurt lines.
    // - Tracks extraction point arrival via SetExfiltrationPoint + ExfiltrationPoint.Proceed + Tick poll
    //   and plays via BaseSpeaker.PlayDirect so sprinting/heavy-breathing never swallows ExitLocated.
    // - Never touches or throttles enemy AI voices.
    // - Live F12 rollback toggle: "Audio / EnhancedVoiceEvents".
    internal sealed class WardrobeVoiceEvents : IDisposable
    {
        private static WardrobeVoiceEvents instance;
        [ThreadStatic] internal static string CurrentFriendlyShooterId;
        private bool checkedFieldCare;

        private readonly DestroyerAppearance owner;
        private readonly Harmony hooks = new Harmony("local.gfl2.wardrobe.voiceevents");

        private GameWorld trackedWorld;
        private float raidEnterTime;
        private float raidStableSince = -1f;
        private float mixerMuteDetectedAt = -1f;
        private bool warnedMutedMixer;
        private bool warnedEmptyPhrasesBank;
        private bool greetedThisRaid;
        private float greetedCompletedAt = -1f;
        private int greetAttempts;
        private float nextGreetAttemptAt;
        private float nextHandsCheck;
        private float nextExfilCheck;
        private float nextSpotScan;
        private float nextIdleCheck;
        private float lastCombatOrDamageTime;
        private Player.AbstractHandsController lastHandsController;
        private ETagStatus lastHealthStatus = ETagStatus.Healthy;
        private readonly Queue<float> recentKillTimes = new Queue<float>(6);
        private readonly HashSet<string> spottedProfileIds = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<ExfiltrationPoint> announcedExfilPoints = new HashSet<ExfiltrationPoint>();
        private readonly Dictionary<string, float> escortFfCooldowns = new Dictionary<string, float>(StringComparer.Ordinal);
        private readonly Dictionary<string, float> recentFriendlyHitByLocal = new Dictionary<string, float>(StringComparer.Ordinal);
        private readonly Dictionary<string, float> enemyMeleeChargeBarkUntil = new Dictionary<string, float>(StringComparer.Ordinal);
        private static readonly EftFieldBinding BotDataOwnerField = EftFieldBinding.Bind(typeof(BotWeaponSelector).BaseType, "_owner");
        private float lastHostileKilledAllyBarkAt = -999f;
        private Vector3 lastAmbushAnchor;
        private float ambushStationarySince = -1f;

        private struct LiveGrenadeRecord
        {
            public Grenade Instance;
            public string ThrowerProfileId;
            public bool IsFriendly;
            public float SpawnUnscaledTime;
            public float DestroyedUnscaledTime;
            public Vector3 LastPos;
        }

        private readonly List<LiveGrenadeRecord> liveGrenades = new List<LiveGrenadeRecord>(12);
        private float lastFriendlyGrenadeIntentAt = -999f;
        private Vector3 lastFriendlyGrenadeOrigin;
        private float lastLocalFriendlyHitTime = -999f;
        private float lastLocalFriendlyFireAt = -999f;
        private float lastCriticalHurtVoiceAt = -999f;
        private float lastEnemyKillAt = -999f;
        private float lastReloadHookAt = -999f;
        private string pendingStreakKey;
        private string pendingStreakFallback;
        private float pendingStreakFireAt;
        private float pendingStreakExpireAt;
        private bool spottedBtrThisRaid;
        private bool armorWarningSentForCurrentLow;
        private bool handsInitializedThisRaid;

        // Post-overflow damage evaluation state (prevents premature IL_013A light grunts on heavy/downed/fatal hits)
        private int localApplyDamageDepth;
        private float dmgPreCommonHp;
        private float dmgPreChestHp;
        private float dmgPreHeadHp;
        private int dmgPreDestroyedMask;
        private bool dmgWasDowned;
        private float dmgRawTotal;
        private EBodyPart dmgLastBodyPart;
        private EDamageType dmgLastType;
        private string dmgPendingEffectKey;
        private int dmgPendingEffectPriority;
        private bool lastKnownDowned;

        internal bool Enabled => true;
        internal static bool IsLocalApplyDamageActive => instance != null && instance.localApplyDamageDepth > 0;
        internal static bool HasDeploymentGreetingCompleted => instance == null || instance.greetedThisRaid;
        internal static float DeploymentGreetingCompletedAt => instance != null && instance.greetedCompletedAt > 0f ? instance.greetedCompletedAt : 0f;

        private bool AreConfiguredEscortsSpawnedOrTimedOut(float elapsedSinceStableSec, float maxWaitSec = 22.0f)
        {
            if (elapsedSinceStableSec >= maxWaitSec)
                return true;

            try
            {
                if (!EchelonSettings.Current.MasterEnabled || owner?.Assignments == null)
                    return true;

                int configuredSortieCount = 0;
                for (int s = 1; s <= WardrobeAssignments.EscortSeats; s++)
                {
                    var sc = EchelonSettings.GetSlot(s);
                    if (sc == null || !sc.DeployEnabled) continue;
                    var pool = owner.Assignments.GetCustomPool("escort." + s);
                    if (pool != null && pool.Length > 0 && owner.Catalog?.FindNonSelfPlayable(pool[0]) != null)
                        configuredSortieCount++;
                }

                if (configuredSortieCount <= 0)
                    return true;

                float now = Time.unscaledTime;
                var activeMembers = EchelonRuntime.ActiveMembers;
                int readyCount = 0;
                for (int i = 0; i < activeMembers.Count; i++)
                {
                    var m = activeMembers[i];
                    if (m == null || !m.IsAlive || m.Player?.Speaker == null) continue;
                    if (m.SpawnedAtUnscaledTime > 0f && (now - m.SpawnedAtUnscaledTime) < 1.25f)
                        continue;
                    readyCount++;
                }

                // Wait until all configured escort dolls are spawned & speaker-ready, or at least 1 is ready after 12s
                if (readyCount >= configuredSortieCount)
                    return true;
                if (readyCount >= 1 && elapsedSinceStableSec >= 12.0f)
                    return true;

                return false;
            }
            catch
            {
                return true;
            }
        }

        internal WardrobeVoiceEvents(DestroyerAppearance plugin)
        {
            owner = plugin;
            instance = this;
            InstallPatches();
        }

        private void InstallPatches()
        {
            int bound = 0;
            int total = 0;

            void TryBind(string label, Func<System.Reflection.MethodBase> resolve, string prefixName = null, string postfixName = null, string finalizerName = null)
            {
                total++;
                try
                {
                    var m = resolve();
                    if (m == null)
                    {
                        Rendering.Plugin.Log?.LogWarning("Enhanced voice hook target not found: " + label);
                        return;
                    }
                    hooks.Patch(
                        m,
                        prefix: prefixName != null ? new HarmonyMethod(typeof(WardrobeVoiceEvents), prefixName) : null,
                        postfix: postfixName != null ? new HarmonyMethod(typeof(WardrobeVoiceEvents), postfixName) : null,
                        finalizer: finalizerName != null ? new HarmonyMethod(typeof(WardrobeVoiceEvents), finalizerName) : null);
                    bound++;
                }
                catch (Exception e)
                {
                    Rendering.Plugin.Log?.LogWarning("Enhanced voice hook skipped (" + label + "): " + e.GetBaseException().Message);
                }
            }

            TryBind("Player.SetExfiltrationPoint", () => AccessTools.DeclaredMethod(typeof(Player), nameof(Player.SetExfiltrationPoint)), postfixName: nameof(AfterSetExfiltrationPoint));
            TryBind("ExfiltrationPoint.Proceed", () => AccessTools.DeclaredMethod(typeof(ExfiltrationPoint), nameof(ExfiltrationPoint.Proceed), new[] { typeof(Player), typeof(bool) }), postfixName: nameof(AfterExfilProceed));
            TryBind("SecretExfiltrationPoint.Proceed", () => AccessTools.DeclaredMethod(typeof(SecretExfiltrationPoint), nameof(SecretExfiltrationPoint.Proceed), new[] { typeof(Player), typeof(bool) }), postfixName: nameof(AfterExfilProceed));
            TryBind("Player.OnHealthEffectAdded", () => AccessTools.DeclaredMethod(typeof(Player), nameof(Player.OnHealthEffectAdded)), postfixName: nameof(AfterHealthEffectAdded));

            TryBind("ActiveHealthController.ApplyDamage",
                () => AccessTools.Method(typeof(ActiveHealthController), nameof(ActiveHealthController.ApplyDamage)),
                prefixName: nameof(BeforeActiveHealthApplyDamage),
                finalizerName: nameof(AfterActiveHealthApplyDamage));

            TryBind("Player.ApplyDamageInfo",
                () => AccessTools.Method(typeof(Player), nameof(Player.ApplyDamageInfo)),
                prefixName: nameof(BeforeApplyDamageInfo),
                postfixName: nameof(AfterApplyDamageInfo));

            TryBind("Player.OnBeenKilledByAggressor", () => AccessTools.Method(typeof(Player), nameof(Player.OnBeenKilledByAggressor)), postfixName: nameof(AfterBeenKilledByAggressor));
            TryBind("Player.InventoryControllerOnItemFound", () => AccessTools.Method(typeof(Player), nameof(Player.InventoryControllerOnItemFound)), postfixName: nameof(AfterItemFound));

            TryBind("BaseGrenadeHandsController.ThrowGrenade", () => AccessTools.Method(typeof(Player.BaseGrenadeHandsController), nameof(Player.BaseGrenadeHandsController.ThrowGrenade)), postfixName: nameof(AfterGrenadeThrown));
            // DeclaredMethod avoids AmbiguousMatchException against inherited Throwable.Init(ThrowableSettings)
            TryBind("Grenade.Init", () => AccessTools.DeclaredMethod(typeof(Grenade), nameof(Grenade.Init)), postfixName: nameof(AfterGrenadeInit));

            TryBind("FirearmController.DryShot", () => AccessTools.Method(typeof(Player.FirearmController), nameof(Player.FirearmController.DryShot)), postfixName: nameof(AfterDryShot));
            TryBind("FirearmController.ReloadMagNotFound", () => AccessTools.Method(typeof(Player.FirearmController), nameof(Player.FirearmController.ReloadMagNotFound)), postfixName: nameof(AfterReloadMagNotFound));
            TryBind("FireOperation.SwitchToMalfunction", () => AccessTools.Method(typeof(Player.FirearmController.FireOperation), nameof(Player.FirearmController.FireOperation.SwitchToMalfunction)), postfixName: nameof(AfterSwitchToMalfunction));
            TryBind("AutomaticFireOperation.SwitchToMalfunction", () => AccessTools.Method(typeof(Player.FirearmController.AutomaticFireOperation), nameof(Player.FirearmController.AutomaticFireOperation.SwitchToMalfunction)), postfixName: nameof(AfterSwitchToMalfunction));
            // Exact signatures across base + ClientFirearmController + concrete Reload*Operation subclasses so LocalPlayer reloads ALWAYS fire
            TryBind("BaseReloadOperation.Start", () => AccessTools.DeclaredMethod(typeof(Player.FirearmController.BaseReloadOperation), "Start", new[] { typeof(Callback) }), postfixName: nameof(AfterReloadOperationStart));
            const System.Reflection.BindingFlags NestedFlags = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            string[] reloadOpNames =
            {
                "ReloadExternalMagOperation",
                "ReloadInternalMagBase",
                "ReloadInternalMagOperation",
                "ReloadInternalMagWithOpenBoltOperation",
                "ReloadCylinderMagOperation",
                "ReloadMultiBarrelOperation",
                "ReloadSingleBarrelOperation",
                "LauncherReload"
            };
            for (int r = 0; r < reloadOpNames.Length; r++)
            {
                string opName = reloadOpNames[r];
                TryBind(opName + ".Start", () =>
                {
                    var opType = typeof(Player.FirearmController).GetNestedType(opName, NestedFlags);
                    return opType != null ? AccessTools.DeclaredMethod(opType, "Start") : null;
                }, postfixName: nameof(AfterReloadOperationStart));
            }
            var clientFcType = AccessTools.TypeByName("EFT.ClientFirearmController");
            if (clientFcType != null)
            {
                TryBind("ClientFirearmController.DryShot", () => AccessTools.DeclaredMethod(clientFcType, "DryShot"), postfixName: nameof(AfterDryShot));
                TryBind("ClientFirearmController.ReloadMag", () => AccessTools.DeclaredMethod(clientFcType, "ReloadMag"), postfixName: nameof(AfterReload));
                TryBind("ClientFirearmController.QuickReloadMag", () => AccessTools.DeclaredMethod(clientFcType, "QuickReloadMag"), postfixName: nameof(AfterReload));
                TryBind("ClientFirearmController.ReloadWithAmmo", () => AccessTools.DeclaredMethod(clientFcType, "ReloadWithAmmo"), postfixName: nameof(AfterReload));
                TryBind("ClientFirearmController.ReloadCylinderMagazine", () => AccessTools.DeclaredMethod(clientFcType, "ReloadCylinderMagazine"), postfixName: nameof(AfterReload));
                TryBind("ClientFirearmController.ReloadBarrels", () => AccessTools.DeclaredMethod(clientFcType, "ReloadBarrels"), postfixName: nameof(AfterReload));
                TryBind("ClientFirearmController.ReloadGrenadeLauncher", () => AccessTools.DeclaredMethod(clientFcType, "ReloadGrenadeLauncher"), postfixName: nameof(AfterReload));
            }
            TryBind("FirearmController.ReloadMag", () => AccessTools.Method(typeof(Player.FirearmController), nameof(Player.FirearmController.ReloadMag)), postfixName: nameof(AfterReload));
            TryBind("FirearmController.QuickReloadMag", () => AccessTools.Method(typeof(Player.FirearmController), nameof(Player.FirearmController.QuickReloadMag)), postfixName: nameof(AfterReload));
            TryBind("FirearmController.ReloadWithAmmo", () => AccessTools.Method(typeof(Player.FirearmController), nameof(Player.FirearmController.ReloadWithAmmo)), postfixName: nameof(AfterReload));
            TryBind("FirearmController.ReloadCylinderMagazine", () => AccessTools.Method(typeof(Player.FirearmController), nameof(Player.FirearmController.ReloadCylinderMagazine)), postfixName: nameof(AfterReload));
            TryBind("FirearmController.ReloadBarrels", () => AccessTools.Method(typeof(Player.FirearmController), nameof(Player.FirearmController.ReloadBarrels)), postfixName: nameof(AfterReload));

            TryBind("BotWeaponSelector.ChangeToMelee", () => AccessTools.DeclaredMethod(typeof(BotWeaponSelector), nameof(BotWeaponSelector.ChangeToMelee)), postfixName: nameof(AfterBotChangeToMelee));
            TryBind("BotMeleeWeaponData.RunToEnemyUpdate", () => AccessTools.DeclaredMethod(typeof(BotMeleeWeaponData), nameof(BotMeleeWeaponData.RunToEnemyUpdate)), postfixName: nameof(AfterBotMeleeRunToEnemy));

            Rendering.Plugin.Log?.LogInfo("Installed enhanced GFL2 voice trigger events (" + bound + "/" + total + " hooks bound).");
        }

        // ExiliumProgression loads after the wardrobe. Bind its optional completion
        // hook once after startup; no dependency or change to healing calculations.
        private void BindFieldCareIfInstalled()
        {
            checkedFieldCare = true;
            try
            {
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    var type = asm.GetType("Gfl2.ExiliumProgression.Client.ExiliumCombatEngine", false);
                    if (type == null) continue;
                    var m = AccessTools.DeclaredMethod(type, "TryPerformMedicFieldCare", new[]
                    {
                        typeof(ActiveHealthController), typeof(string), typeof(string), typeof(bool),
                        typeof(int), typeof(int), typeof(bool), typeof(float), typeof(float)
                    });
                    if (m == null || m.ReturnType != typeof(bool) || !m.IsStatic) return;
                    hooks.Patch(m, postfix: new HarmonyMethod(typeof(WardrobeVoiceEvents), nameof(AfterFieldCare)));
                    Rendering.Plugin.Log?.LogInfo("GFL2 field care voice hook ready.");
                    return;
                }
            }
            catch (Exception ex)
            {
                Rendering.Plugin.Log?.LogWarning("Optional field care voice hook skipped: " + ex.Message);
            }
        }

        private static void AfterFieldCare(ActiveHealthController __0, string __1, bool __result)
        {
            try
            {
                if (!__result || __0 == null || string.IsNullOrEmpty(__1) || instance?.Enabled != true ||
                    !IsActiveBattleRaid(out _, out _)) return;
                var patient = __0.Player;
                Player medic = null;
                foreach (var member in EchelonRuntime.ActiveMembers)
                {
                    if (member?.Player == null || member.Nickname != __1 || !member.IsAlive || member.IsDowned ||
                        EchelonRuntime.RoleOf(member) != EchelonRole.Medic) continue;
                    if (medic != null) return; // Unresolved namesake: don't voice the wrong medic.
                    medic = member.Player;
                }
                if (medic != null && patient != null && !Gfl2Ref.Same(medic, patient))
                    Gfl2InteractionEngine.Instance?.TryPlayFieldCare(medic, patient);
            }
            catch (Exception ex)
            {
                Rendering.Plugin.Log?.LogWarning("Field care voice skipped: " + ex.Message);
            }
        }
        private static bool IsActiveBattleRaid(out GameWorld world, out Player main)
        {
            world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            main = world?.MainPlayer;
            if (world == null || Gfl2Cast.Is<HideoutGameWorld>(world) || !Rendering.RaidWorldReady.IsBattleRaid || main == null || !main.IsYourPlayer)
                return false;
            var hc = main.HealthController;
            return hc != null && hc.IsAlive;
        }

        private static bool IsBetterAudioInGameAudible(out float inGameDb)
        {
            inGameDb = 0f;
            try
            {
                if (!Singleton<BetterAudio>.Instantiated) return true;
                var ba = Singleton<BetterAudio>.Instance;
                var master = ba?.Master;
                var data = ba?.AudioMixerData;
                if (master == null || data == null || string.IsNullOrEmpty(data.InGameVolumeMixer))
                    return true;
                if (master.GetFloat(data.InGameVolumeMixer, out inGameDb))
                    return inGameDb > -55f;
            }
            catch { }
            return true;
        }

        private bool IsRaidLiveAndAudible(Player main)
        {
            if (main == null || main.HandsController == null) return false;
            if (Gfl2Bool.AudioListenerPause() || AudioListener.volume <= 0.05f) return false;
            if (Singleton<AbstractGame>.Instantiated && Singleton<AbstractGame>.Instance != null)
            {
                if (Singleton<AbstractGame>.Instance.Status != GameStatus.Started)
                    return false;
            }
            if (!IsBetterAudioInGameAudible(out float inGameDb))
            {
                float now = Time.unscaledTime;
                if (mixerMuteDetectedAt < 0f) mixerMuteDetectedAt = now;
                if (now - mixerMuteDetectedAt < 10.0f)
                    return false;
                if (!warnedMutedMixer)
                {
                    warnedMutedMixer = true;
                    Rendering.Plugin.Log?.LogWarning("BetterAudio InGameVolumeMixer remained muted (" + inGameDb.ToString("F1") + " dB) for >10s after raid start; another mod may have skipped or delayed FadeInVolumeBeforeRaid.");
                }
            }
            return true;
        }

        internal static bool IsRecentlyHitByLocal(string profileId)
        {
            var self = instance;
            if (self == null || string.IsNullOrEmpty(profileId)) return false;
            return self.recentFriendlyHitByLocal.TryGetValue(profileId, out float until) && Time.unscaledTime <= until;
        }

        internal static bool WasLocalFriendlyHitRecently(float windowSec = 1.6f)
        {
            var self = instance;
            if (self == null) return false;
            return Time.unscaledTime - self.lastLocalFriendlyHitTime <= windowSec;
        }

        internal static bool WasEnemyKilledRecently(float windowSec = 0.55f)
        {
            var self = instance;
            if (self == null) return false;
            return Time.unscaledTime - self.lastEnemyKillAt <= windowSec;
        }

        private bool IsRaidSettled(float minSeconds = 2.0f)
        {
            return raidStableSince >= 0f && Time.unscaledTime - raidStableSince >= minSeconds;
        }

        internal static bool TryClaimEscortFriendlyFireCooldown(string profileId)
        {
            var self = instance;
            if (self == null || string.IsNullOrEmpty(profileId)) return true;
            float now = Time.unscaledTime;
            if (self.escortFfCooldowns.TryGetValue(profileId, out float allowAt) && now < allowAt)
                return false;
            self.escortFfCooldowns[profileId] = now + 6.5f;
            return true;
        }

        internal static void NotifyFriendlyGrenadeThrown(string throwerProfileId, Vector3 originPos)
        {
            var self = instance;
            if (self == null) return;
            self.lastFriendlyGrenadeIntentAt = Time.unscaledTime;
            self.lastFriendlyGrenadeOrigin = originPos;
        }

        private bool IsProfileFriendlyThrower(string profileId, Player playerHint = null)
        {
            if (string.IsNullOrEmpty(profileId) || owner == null) return false;
            if (owner.IsSelfProfile(profileId)) return true;
            string eqId = playerHint?.PlayerBody?.Equipment?.Id.ToString();
            return owner.IsFriendlyActor(profileId, eqId, playerHint);
        }

        private void PruneAndSyncLiveGrenades(float now)
        {
            for (int i = liveGrenades.Count - 1; i >= 0; i--)
            {
                var rec = liveGrenades[i];
                if (now - rec.SpawnUnscaledTime > 8.5f)
                {
                    liveGrenades.RemoveAt(i);
                    continue;
                }
                if (rec.Instance != null)
                {
                    rec.LastPos = rec.Instance.transform.position;
                    liveGrenades[i] = rec;
                }
                else
                {
                    if (rec.DestroyedUnscaledTime <= 0f)
                    {
                        rec.DestroyedUnscaledTime = now;
                        liveGrenades[i] = rec;
                    }
                    else if (now - rec.DestroyedUnscaledTime > 1.2f)
                    {
                        liveGrenades.RemoveAt(i);
                    }
                }
            }
        }

        /// <summary>
        /// Determines whether an `OnEnemyGrenade` reaction on a friendly speaker/player was actually triggered
        /// by a grenade thrown by Commander or a friendly squadmate (via `BotBewareGrenade.GrenadeDangerPoint`
        /// direct thrower check + live `Grenade.Init` registry).
        /// </summary>
        internal static bool IsFriendlyGrenadeReaction(Player reactor, Vector3 reactorPos, out float closestFriendlyGrenadeDist)
        {
            closestFriendlyGrenadeDist = 999f;
            var self = instance;
            if (self == null || self.owner == null) return false;

            // 1. Authoritative check: inspect the exact Grenade object inside BotOwner.BewareGrenade.GrenadeDangerPoint!
            try
            {
                var gdp = reactor?.AIData?.BotOwner?.BewareGrenade?.GrenadeDangerPoint;
                var gren = gdp?.Grenade;
                if (gren != null)
                {
                    Player gPlayer = gren.Player?.iPlayer?.TryCast<Player>();
                    string gPid = gren.Player?.iPlayer?.ProfileId;
                    if (!string.IsNullOrEmpty(gPid))
                    {
                        if (self.IsProfileFriendlyThrower(gPid, gPlayer))
                        {
                            Vector3 dangerPt = gren.transform != null ? gren.transform.position : gdp.DangerPoint;
                            closestFriendlyGrenadeDist = Vector3.Distance(reactorPos, dangerPt);
                            return true;
                        }
                        return false; // Thrown by a known hostile enemy!
                    }
                }
            }
            catch { }

            // 2. Live Grenade.Init registry + throw-intent fallback (covers SAIN / LocalPlayer auto grenade callouts)
            float now = Time.unscaledTime;
            self.PruneAndSyncLiveGrenades(now);

            bool anyHostileNearby = false;
            bool anyFriendlyNearby = false;
            for (int i = 0; i < self.liveGrenades.Count; i++)
            {
                var rec = self.liveGrenades[i];
                float d = Vector3.Distance(reactorPos, rec.LastPos);
                if (d > 48f) continue;
                if (rec.IsFriendly)
                {
                    anyFriendlyNearby = true;
                    if (d < closestFriendlyGrenadeDist)
                        closestFriendlyGrenadeDist = d;
                }
                else
                {
                    anyHostileNearby = true;
                }
            }

            if (anyHostileNearby)
                return false;
            if (anyFriendlyNearby)
                return true;

            if (now - self.lastFriendlyGrenadeIntentAt <= 5.8f)
            {
                float dOrigin = Vector3.Distance(reactorPos, self.lastFriendlyGrenadeOrigin);
                if (dOrigin <= 45f)
                {
                    closestFriendlyGrenadeDist = dOrigin;
                    return true;
                }
            }

            return false;
        }

        private bool TryPlay(Player player, string primaryKey, float cooldownSec, float probability, bool urgent = false, string fallbackKey = null, bool bypassUrgentCooldown = false)
        {
            var audio = owner?.Audio;
            if (!Enabled || audio == null || player == null) return false;
            if (owner.AudioChoice(player) == null) return false;

            string chosen = primaryKey;
            if (!audio.HasTriggerClip(player, chosen))
            {
                if (!string.IsNullOrEmpty(fallbackKey) && audio.HasTriggerClip(player, fallbackKey))
                    chosen = fallbackKey;
                else
                    return false;
            }

            return audio.TryPlayLocalAutoCustom(player, primaryKey, chosen, cooldownSec, probability, urgent, bypassUrgentCooldown);
        }

        internal void Tick()
        {
            // Menu auditions and already playing clips outlive individual event toggles.
            owner?.Audio?.TickVoiceOutputs();
            if (!Enabled) return;

            if (!checkedFieldCare) BindFieldCareIfInstalled();
            var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            if (!Gfl2Ref.Same(world, trackedWorld))
            {
                // The last raid line can outlive the world. Do not wait for another speaker.
                owner?.Audio?.SyncSpeechWorld();
                trackedWorld = world;
                raidEnterTime = Time.unscaledTime;
                raidStableSince = -1f;
                mixerMuteDetectedAt = -1f;
                warnedMutedMixer = false;
                warnedEmptyPhrasesBank = false;
                greetedThisRaid = false;
                greetedCompletedAt = -1f;
                greetAttempts = 0;
                nextGreetAttemptAt = 0f;
                lastHandsController = null;
                handsInitializedThisRaid = false;
                lastHealthStatus = ETagStatus.Healthy;
                lastCriticalHurtVoiceAt = -999f;
                recentKillTimes.Clear();
                spottedProfileIds.Clear();
                announcedExfilPoints.Clear();
                escortFfCooldowns.Clear();
                recentFriendlyHitByLocal.Clear();
                enemyMeleeChargeBarkUntil.Clear();
                lastHostileKilledAllyBarkAt = -999f;
                ambushStationarySince = -1f;
                liveGrenades.Clear();
                lastFriendlyGrenadeIntentAt = -999f;
                lastLocalFriendlyHitTime = -999f;
                spottedBtrThisRaid = false;
                armorWarningSentForCurrentLow = false;
                localApplyDamageDepth = 0;
                dmgPendingEffectKey = null;
                dmgPendingEffectPriority = 0;
                pendingStreakKey = null;
                pendingStreakFallback = null;
                pendingStreakFireAt = 0f;
                pendingStreakExpireAt = 0f;
                lastKnownDowned = false;
                lastCombatOrDamageTime = Time.unscaledTime;
                nextHandsCheck = 0f;
                nextExfilCheck = 0f;
                nextSpotScan = Time.unscaledTime + 6f;
                nextIdleCheck = Time.unscaledTime + 90f;
            }

            if (!IsActiveBattleRaid(out world, out Player main))
                return;

            float now = Time.unscaledTime;

            if (ambushStationarySince < 0f || (main.Position - lastAmbushAnchor).sqrMagnitude > 1.5f * 1.5f)
            {
                lastAmbushAnchor = main.Position;
                ambushStationarySince = now;
            }

            // 1. Deployment greeting: wait until GameWorld.OnGameStarted + GameStatus.Started + hands active + audio unmuted,
            //    then wait 3.0s so EFT's post-deploy master audio fader is 100% open (prevents silent-subtitle greetings).
            if (raidStableSince < 0f)
            {
                if (IsRaidLiveAndAudible(main))
                {
                    raidStableSince = now;
                    lastCombatOrDamageTime = now;
                    nextSpotScan = now + 4.5f;
                    nextIdleCheck = now + 90f;
                }
            }
            else if (!greetedThisRaid &&
                     now - raidStableSince >= 3.0f &&
                     AreConfiguredEscortsSpawnedOrTimedOut(now - raidStableSince, 22.0f) &&
                     now >= nextGreetAttemptAt &&
                     IsRaidLiveAndAudible(main))
            {
                owner?.Audio?.Track(main);
                var spk = main.Speaker;
                bool hasBanks = spk?.PhrasesBanks != null && spk.PhrasesBanks.Count > 0;
                if (!hasBanks)
                {
                    greetAttempts++;
                    nextGreetAttemptAt = now + 1.0f;
                    if (greetAttempts == 4 && !warnedEmptyPhrasesBank)
                    {
                        warnedEmptyPhrasesBank = true;
                        Rendering.Plugin.Log?.LogWarning("Local player Speaker.PhrasesBanks is still empty after raid start (voice='" + (spk?.PlayerVoice ?? "null") + "'); a custom voice mod may have failed to load its EFT Voice bundle.");
                    }
                    if (greetAttempts >= 15)
                    {
                        greetedThisRaid = true;
                        greetedCompletedAt = now;
                    }
                }
                else
                {
                    greetAttempts++;
                    bool played = (Gfl2InteractionEngine.Instance != null && Gfl2InteractionEngine.Instance.TryHandleDeploymentGreeting(world, main)) ||
                                  TryPlay(main, "Greetings", 9999f, 1.0f, false, "Ready");
                    if (played || greetAttempts >= 6)
                    {
                        greetedThisRaid = true;
                        greetedCompletedAt = now;
                    }
                    else
                        nextGreetAttemptAt = now + 1.0f;
                }
            }

            Gfl2InteractionEngine.Instance?.Tick(world, main, IsRaidSettled(3.2f));

            // 1a. Flush deferred multi-kill OnGoodWork line right after ScavDown finishes
            if (!string.IsNullOrEmpty(pendingStreakKey) && now >= pendingStreakFireAt)
            {
                if (now > pendingStreakExpireAt)
                {
                    pendingStreakKey = null;
                    pendingStreakFallback = null;
                }
                else if (owner?.Audio == null || !owner.Audio.TryGetLocalSpeechRemaining(out _))
                {
                    string sk = pendingStreakKey;
                    string sfb = pendingStreakFallback;
                    pendingStreakKey = null;
                    pendingStreakFallback = null;
                    TryPlay(main, sk, 16f, 0.92f, false, sfb);
                }
            }

            // 1b. Watch KeepMeAlive downed transitions even if triggered outside ActiveHealthController.ApplyDamage
            bool nowDowned = CharacterAudio.IsPlayerDowned(main);
            if (nowDowned && !lastKnownDowned && IsRaidSettled(2.0f) && (now - lastCriticalHurtVoiceAt) > 1.5f)
            {
                lastCombatOrDamageTime = now;
                if (TryPlay(main, "HurtNearDeath", 8f, 1.0f, true, "HurtHeavy", bypassUrgentCooldown: true))
                    lastCriticalHurtVoiceAt = now;
            }
            lastKnownDowned = nowDowned;

            // 1c. Periodic extraction zone check (guarantees ExitLocated fires even if SetExfiltrationPoint
            //     was bypassed by Fika/SPT, status changed while standing inside, or urgent cooldown deferred it!)
            if (now >= nextExfilCheck && IsRaidSettled(2.0f))
            {
                nextExfilCheck = now + 0.40f;
                PollActiveExfiltration(main);
            }

            // 2. HandsController transitions (StartHeal on actual Meds only — NEVER FoodDrink — & OnSwitchToMeleeWeapon)
            //    Silently record initial hands on raid spawn so spawning unarmed/knife-only never falsely shouts melee lines.
            if (now >= nextHandsCheck)
            {
                nextHandsCheck = now + 0.25f;
                var hc = main.HandsController;
                if (!handsInitializedThisRaid || !IsRaidSettled(2.5f))
                {
                    if (hc != null)
                    {
                        lastHandsController = hc;
                        handsInitializedThisRaid = true;
                    }
                }
                else if (!Gfl2Ref.Same(hc, lastHandsController))
                {
                    lastHandsController = hc;
                    // Trigger StartHeal only on actual medkits/bandages/splints/surgery (MedKit / Medical),
                    // excluding Drugs (Golden Star, Vaseline, painkillers) and Stimulator injectors.
                    if (Gfl2Cast.Is<Player.MedsController>(hc) && (Gfl2Cast.Is<MedKit>(hc.Item) || Gfl2Cast.Is<Medical>(hc.Item)))
                    {
                        if (Gfl2InteractionEngine.Instance == null || !Gfl2InteractionEngine.Instance.TryHandleStartHeal(world, main))
                            TryPlay(main, "StartHeal", 38f, 0.50f);
                    }
                    else if (Gfl2Cast.Is<Player.KnifeController>(hc))
                    {
                        if (HasAliveHostileWithin(world, main, 13.5f) && UnityEngine.Random.value < 0.42f)
                            TryPlay(main, "KnifesOnly", 75f, 1.0f, false, "OnSwitchToMeleeWeapon");
                        else
                            TryPlay(main, "OnSwitchToMeleeWeapon", 55f, 0.35f);
                    }
                }
            }

            // 3. Periodic forward sight-cone threat spotting (Boss, Follower, Cultist, Zombie, Sniper, BTR)
            if (now >= nextSpotScan)
            {
                nextSpotScan = now + 1.0f;
                ScanForwardThreats(world, main);
            }

            // 4. Calm exploration check: prioritize interactive squad dialogue when teammates are nearby;
            //    only emit solo Attention / OnMutter when genuinely alone (>34m from all friendly companions)!
            if (now >= nextIdleCheck)
            {
                nextIdleCheck = now + 18f;
                if (Gfl2InteractionEngine.Instance != null && Gfl2InteractionEngine.Instance.IsSequencePlaying)
                    return;
                float lastActivity = Mathf.Max(lastCombatOrDamageTime, owner?.Audio?.LastLocalVoiceActivityTime ?? 0f);
                bool hasNearbySquad = false;
                var players = world.RegisteredPlayers;
                if (players != null)
                {
                    for (int i = 0; i < players.Count; i++)
                    {
                        var p = Gfl2Cast.As<Player>(players[i]);
                        if (p == null || Gfl2Ref.Same(p, main)) continue;
                        if (p.HealthController == null || !p.HealthController.IsAlive) continue;
                        if ((p.Position - main.Position).sqrMagnitude <= 34f * 34f &&
                            owner.IsFriendlyActor(p.ProfileId, p.PlayerBody?.Equipment?.Id.ToString(), p))
                        {
                            hasNearbySquad = true;
                            break;
                        }
                    }
                }
                if (hasNearbySquad)
                {
                    if (now - lastActivity >= 75f && now - raidEnterTime >= 65f)
                        Gfl2InteractionEngine.Instance?.TryTriggerNearbySquadInteraction(world, main, main);
                }
                else if (now - lastActivity >= 95f && now - raidEnterTime >= 85f)
                {
                    string key = UnityEngine.Random.value < 0.60f ? "Attention" : "OnMutter";
                    TryPlay(main, key, 135f, 0.38f, false, "OnMutter");
                }
            }
        }

        private bool HasAliveHostileWithin(GameWorld world, Player main, float maxMeters)
        {
            var players = world?.RegisteredPlayers;
            if (players == null || main == null) return false;
            float maxSqr = maxMeters * maxMeters;
            for (int i = 0; i < players.Count; i++)
            {
                var p = Gfl2Cast.As<Player>(players[i]);
                if (p == null || Gfl2Ref.Same(p, main)) continue;
                var phc = p.HealthController;
                if (phc == null || !phc.IsAlive) continue;
                if (owner != null && owner.IsFriendlyActor(p.ProfileId, p.PlayerBody?.Equipment?.Id.ToString(), p)) continue;
                if ((p.Position - main.Position).sqrMagnitude <= maxSqr)
                    return true;
            }
            return false;
        }

        private void ScanForwardThreats(GameWorld world, Player main)
        {
            var cam = EFT.CameraControl.CameraManager.Exist ? EFT.CameraControl.CameraManager.Instance.Camera : null;
            if (cam == null) return;
            Vector3 eye = cam.transform.position;
            Vector3 fwd = cam.transform.forward;

            // Check BTR sightline
            if (!spottedBtrThisRaid && BtrController.Instance?.BtrView != null)
            {
                Vector3 btrPos = BtrController.Instance.BtrView.transform.position + Vector3.up * 1.5f;
                Vector3 toBtr = btrPos - eye;
                float dist = toBtr.magnitude;
                if (dist >= 4f && dist <= 75f && Vector3.Dot(fwd, toBtr / dist) >= 0.80f && HasLineOfSight(eye, btrPos, main))
                {
                    spottedBtrThisRaid = true;
                    lastCombatOrDamageTime = Time.unscaledTime;
                    if (TryPlay(main, "Btr", 120f, 0.88f, false, "Warning"))
                        return;
                }
            }

            var players = world.RegisteredPlayers;
            if (players == null) return;

            for (int i = 0; i < players.Count; i++)
            {
                var other = Gfl2Cast.As<Player>(players[i]);
                if (other == null || Gfl2Ref.Same(other, main)) continue;
                var ohc = other.HealthController;
                if (ohc == null || !ohc.IsAlive) continue;
                if (string.IsNullOrEmpty(other.ProfileId) || spottedProfileIds.Contains(other.ProfileId)) continue;
                if (owner.IsFriendlyActor(other.ProfileId, other.PlayerBody?.Equipment?.Id.ToString(), other)) continue;

                var settings = other.Profile?.Info?.Settings;
                if (settings == null) continue;
                string category = ClassifySpecialThreat(settings.Role);
                if (category == null) continue;

                Vector3 targetPos = other.Position + Vector3.up * 1.35f;
                Vector3 toTarget = targetPos - eye;
                float dist = toTarget.magnitude;
                if (dist < 2.5f || dist > 58f) continue;
                // Avoid blasting a loud 8.5s 2D Commander boss monologue right at raid spawn (e.g. Factory Tagilla at 50m)
                // before deployment settles, unless the boss is already dangerously close (<= 22m)!
                if ((!greetedThisRaid || (Time.unscaledTime - greetedCompletedAt) < 4.5f) && dist > 22f)
                    continue;
                if (Vector3.Dot(fwd, toTarget / dist) < 0.84f) continue;
                if (!HasLineOfSight(eye, targetPos, main)) continue;

                spottedProfileIds.Add(other.ProfileId);
                lastCombatOrDamageTime = Time.unscaledTime;

                if (Gfl2InteractionEngine.Instance != null && Gfl2InteractionEngine.Instance.TryHandleEnemySpotted(world, main, other))
                    return;

                float cd = category == "Boss" || category == "Cultist" ? 90f : 75f;
                float prob = category == "Boss" || category == "Cultist" ? 0.88f : 0.78f;
                bool urgent = category == "Boss" || category == "Cultist";
                if (TryPlay(main, category, cd, prob, urgent, "OnFirstContact"))
                    return;
            }
        }

        private static string ClassifySpecialThreat(WildSpawnType role)
        {
            switch (role)
            {
                case WildSpawnType.bossBully:
                case WildSpawnType.bossKilla:
                case WildSpawnType.bossKojaniy:
                case WildSpawnType.bossGluhar:
                case WildSpawnType.bossSanitar:
                case WildSpawnType.bossTagilla:
                case WildSpawnType.bossKnight:
                case WildSpawnType.followerBigPipe:
                case WildSpawnType.followerBirdEye:
                case WildSpawnType.bossZryachiy:
                case WildSpawnType.bossBoar:
                case WildSpawnType.bossBoarSniper:
                case WildSpawnType.bossKolontay:
                case WildSpawnType.bossPartisan:
                case WildSpawnType.bossTagillaAgro:
                case WildSpawnType.bossKillaAgro:
                case WildSpawnType.bossWedge:
                case WildSpawnType.bossWedgeLab:
                case WildSpawnType.bossBullyBlackDiv:
                case WildSpawnType.bossScourgeEventLab:
                    return "Boss";

                case WildSpawnType.followerBully:
                case WildSpawnType.followerKojaniy:
                case WildSpawnType.followerGluharAssault:
                case WildSpawnType.followerGluharSecurity:
                case WildSpawnType.followerGluharScout:
                case WildSpawnType.followerGluharSnipe:
                case WildSpawnType.followerSanitar:
                case WildSpawnType.followerTagilla:
                case WildSpawnType.followerZryachiy:
                case WildSpawnType.followerBoar:
                case WildSpawnType.followerBoarClose1:
                case WildSpawnType.followerBoarClose2:
                case WildSpawnType.followerKolontayAssault:
                case WildSpawnType.followerKolontaySecurity:
                case WildSpawnType.tagillaHelperAgro:
                case WildSpawnType.followerWedgeLab:
                case WildSpawnType.followerBullyBlackDiv:
                case WildSpawnType.followerScourgeEventLab:
                    return "Follower";

                case WildSpawnType.sectantWarrior:
                case WildSpawnType.sectantPriest:
                case WildSpawnType.sectactPriestEvent:
                case WildSpawnType.sectantPredvestnik:
                case WildSpawnType.sectantPrizrak:
                case WildSpawnType.sectantOni:
                    return "Cultist";

                case WildSpawnType.infectedAssault:
                case WildSpawnType.infectedPmc:
                case WildSpawnType.infectedCivil:
                case WildSpawnType.infectedLaborant:
                case WildSpawnType.infectedTagilla:
                case WildSpawnType.infectedScreamer:
                    return "Zombie";

                case WildSpawnType.marksman:
                case WildSpawnType.vsRFSniper:
                    return "SniperPhrase";

                default:
                    return null;
            }
        }

        private static bool HasLineOfSight(Vector3 from, Vector3 to, Player ignorePlayer)
        {
            Vector3 dir = to - from;
            float dist = dir.magnitude;
            if (dist < 0.5f) return true;
            if (Physics.Raycast(from, dir / dist, out RaycastHit hit, dist - 0.45f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                Transform ignoreTr = ignorePlayer != null ? ignorePlayer.Transform?.Original : null;
                if (ignoreTr != null && hit.transform != null && hit.transform.IsChildOf(ignoreTr))
                    return true;
                return false;
            }
            return true;
        }

        // --- Harmony Event Handlers ---

        private void PollActiveExfiltration(Player main)
        {
            if (main == null) return;
            try
            {
                var current = main.ExfiltrationPoint;
                if (current != null)
                    TryAnnounceExfil(main, current);

                var ctrl = ExfiltrationController.Instance;
                if (ctrl == null) return;
                if (main.Side == EPlayerSide.Savage)
                    ScanExfilArray(main, ctrl.ScavExfiltrationPoints);
                else
                    ScanExfilArray(main, ctrl.ExfiltrationPoints);
                ScanExfilArray(main, ctrl.SecretExfiltrationPoints);
            }
            catch { }
        }

        private void ScanExfilArray(Player main, ExfiltrationPoint[] points)
        {
            if (points == null) return;
            for (int i = 0; i < points.Length; i++)
            {
                var pt = points[i];
                if (pt == null || announcedExfilPoints.Contains(pt)) continue;
                if (pt.Entered != null && pt.Entered.Contains(main))
                {
                    TryAnnounceExfil(main, pt);
                    return;
                }
            }
        }

        private void TryAnnounceExfil(Player main, ExfiltrationPoint point)
        {
            if (main == null || point == null || !main.IsYourPlayer) return;
            if (announcedExfilPoints.Contains(point)) return;
            if (!IsActiveBattleRaid(out _, out _) || !IsRaidSettled(4.0f)) return;
            if (point.Status == EExfiltrationStatus.NotPresent || point.Status == EExfiltrationStatus.Hidden)
                return;
            // Always verify this extraction point is actually eligible for this player's spawn/side
            // (prevents false ExitLocated when walking past Scav exfils or the player's own disabled infiltration Gate!)
            if (main.Side != EPlayerSide.Savage && !Gfl2Cast.Is<SecretExfiltrationPoint>(point))
            {
                try
                {
                    if (!point.InfiltrationMatch(main))
                        return;
                }
                catch { }
            }
            if (point.Status == EExfiltrationStatus.UncompleteRequirements && !Gfl2Ref.Same(main.ExfiltrationPoint, point))
                return;

            var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            if (Gfl2InteractionEngine.Instance != null && Gfl2InteractionEngine.Instance.TryHandleExfilLocated(world, main, point))
            {
                announcedExfilPoints.Add(point);
                return;
            }
            if (TryPlay(main, "ExitLocated", 25f, 1.0f, true, null, bypassUrgentCooldown: true))
            {
                announcedExfilPoints.Add(point);
                FacialExpressionEngine.NotifyExfilReached(main);
            }
        }

        private static void AfterSetExfiltrationPoint(Player __instance, ExfiltrationPoint point, bool entered)
        {
            var self = instance;
            if (self == null || !self.Enabled || !entered || point == null || __instance == null || !__instance.IsYourPlayer)
                return;
            self.TryAnnounceExfil(__instance, point);
        }

        private static void AfterExfilProceed(ExfiltrationPoint __instance, Player player)
        {
            var self = instance;
            if (self == null || !self.Enabled || __instance == null || player == null || !player.IsYourPlayer)
                return;
            self.TryAnnounceExfil(player, __instance);
        }

        private static int GetDestroyedPartsMask(IHealthController hc, out int destroyedCount)
        {
            destroyedCount = 0;
            if (hc == null) return 0;
            int mask = 0;
            EBodyPart[] parts = { EBodyPart.Head, EBodyPart.Chest, EBodyPart.Stomach, EBodyPart.LeftArm, EBodyPart.RightArm, EBodyPart.LeftLeg, EBodyPart.RightLeg };
            for (int i = 0; i < parts.Length; i++)
            {
                if (hc.GetBodyPartHealth(parts[i], false).Current <= 0.01f)
                {
                    mask |= (1 << i);
                    destroyedCount++;
                }
            }
            return mask;
        }

        private void RecordPendingDamageEffect(string key, int priority)
        {
            if (priority > dmgPendingEffectPriority)
            {
                dmgPendingEffectPriority = priority;
                dmgPendingEffectKey = key;
            }
        }

        private static void AfterHealthEffectAdded(Player __instance, IHealthEffect effect)
        {
            var self = instance;
            if (self == null || !self.Enabled || effect == null || __instance == null || !__instance.IsYourPlayer)
                return;
            if (!IsActiveBattleRaid(out _, out _)) return;
            // Ignore pre-existing injuries/effects re-applied during raid spawn or unpaused state restore
            if (!self.IsRaidSettled(2.0f) || effect.WasPaused)
                return;

            self.lastCombatOrDamageTime = Time.unscaledTime;

            // If we are inside ActiveHealthController.ApplyDamage, defer combat trauma callouts until
            // ApplyDamage completes (after blacked-limb overflow, KeepMeAlive downed interception, and Kill!)
            if (self.localApplyDamageDepth > 0)
            {
                if (Gfl2Cast.Is<IHeavyBleeding>(effect))
                    self.RecordPendingDamageEffect("HeavyBleeding", 3);
                else if (Gfl2Cast.Is<IFracture>(effect))
                {
                    EBodyPart bp = effect.BodyPart;
                    if (bp == EBodyPart.LeftLeg || bp == EBodyPart.RightLeg)
                        self.RecordPendingDamageEffect("LegBroken", 4);
                    else if (bp == EBodyPart.LeftArm || bp == EBodyPart.RightArm)
                        self.RecordPendingDamageEffect("HandBroken", 4);
                }
                else if (Gfl2Cast.Is<ILightBleeding>(effect))
                    self.RecordPendingDamageEffect("LightBleeding", 1);
                return;
            }

            if (Gfl2Cast.Is<IHeavyBleeding>(effect))
                self.TryPlay(__instance, "HeavyBleeding", 20f, 0.92f, true, "Bleeding");
            else if (Gfl2Cast.Is<ILightBleeding>(effect))
                self.TryPlay(__instance, "LightBleeding", 24f, 0.78f, false, "Bleeding");
            else if (Gfl2Cast.Is<IFracture>(effect))
            {
                EBodyPart bp = effect.BodyPart;
                if (bp == EBodyPart.LeftLeg || bp == EBodyPart.RightLeg)
                    self.TryPlay(__instance, "LegBroken", 26f, 0.92f, true, "HurtHeavy");
                else if (bp == EBodyPart.LeftArm || bp == EBodyPart.RightArm)
                    self.TryPlay(__instance, "HandBroken", 26f, 0.92f, true, "HurtMedium");
            }
            else if (Gfl2Cast.Is<IDehydration>(effect))
                self.TryPlay(__instance, "Dehydrated", 65f, 0.78f);
            else if (Gfl2Cast.Is<IExhaustion>(effect))
                self.TryPlay(__instance, "Exhausted", 65f, 0.78f);
            else if (Gfl2Cast.Is<IFrostbite>(effect))
                self.TryPlay(__instance, "Frozen", 65f, 0.78f);
        }

        // Runs BEFORE EFT's BotReceiver/BotTalk (which otherwise fires LowKarmaAttack "暗算同伴"!) and before any escort invulnerability prefix.
        private static void BeforeApplyDamageInfo(Player __instance, DamageInfo damageInfo)
        {
            var self = instance;
            if (self == null || !self.Enabled || __instance == null || damageInfo.Player == null) return;
            if (!IsActiveBattleRaid(out _, out Player main)) return;

            var attacker = damageInfo.Player.iPlayer;
            if (attacker == null || string.IsNullOrEmpty(attacker.ProfileId)) return;
            if (attacker.ProfileId != main.ProfileId || Gfl2Ref.Same(__instance, main)) return;

            var vicHc = __instance.HealthController;
            if (vicHc == null || !vicHc.IsAlive) return;
            string vicEquip = __instance.PlayerBody?.Equipment?.Id.ToString();
            if (!self.owner.IsFriendlyActor(__instance.ProfileId, vicEquip, __instance)) return;

            string vid = __instance.ProfileId ?? __instance.GetInstanceID().ToString();
            float now = Time.unscaledTime;
            self.recentFriendlyHitByLocal[vid] = now + 2.2f;
            self.lastLocalFriendlyHitTime = now;
            self.owner.Audio?.Track(__instance);
        }

        private static void AfterApplyDamageInfo(Player __instance, DamageInfo damageInfo)
        {
            var self = instance;
            if (self == null || !self.Enabled || __instance == null) return;
            if (!IsActiveBattleRaid(out _, out Player main)) return;

            // Notify facial pain flinch for ALL actors (friendly escorts, local player, and mind-projected hostiles!)
            FacialExpressionEngine.NotifyActorDamaged(__instance, damageInfo.Damage, damageInfo.DamageType, damageInfo.Player?.iPlayer);

            if (damageInfo.Player == null) return;

            var attacker = damageInfo.Player.iPlayer;
            if (attacker == null || string.IsNullOrEmpty(attacker.ProfileId)) return;
            if (attacker.ProfileId == __instance.ProfileId) return;

            float now = Time.unscaledTime;

            // Case 1: Local player shot/hit a friendly teammate or escort -> ensure FriendlyFire plays even if EFT suppressed/zeroed damage
            if (attacker.ProfileId == main.ProfileId && !Gfl2Ref.Same(__instance, main))
            {
                var vicHc = __instance.HealthController;
                if (vicHc == null || !vicHc.IsAlive) return;
                string vicEquip = __instance.PlayerBody?.Equipment?.Id.ToString();
                if (!self.owner.IsFriendlyActor(__instance.ProfileId, vicEquip, __instance))
                {
                    var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
                    Gfl2InteractionEngine.Instance?.NotifyHostileDamagedOrEngaged(world, main, __instance);
                    return;
                }

                string vid = __instance.ProfileId ?? __instance.GetInstanceID().ToString();
                self.recentFriendlyHitByLocal[vid] = now + 2.2f;
                if (!TryClaimEscortFriendlyFireCooldown(vid)) return;
                self.owner.Audio?.PlayCustomTrigger(__instance, "FriendlyFire", true);
                return;
            }

            // Case 2: Friendly teammate or escort accidentally shot/hit the local player -> local player calls FriendlyFire!
            if (Gfl2Ref.Same(__instance, main))
            {
                Player attackerPlayer = Gfl2Cast.As<Player>(attacker);
                string attEquip = attackerPlayer?.PlayerBody?.Equipment?.Id.ToString();
                if (self.owner.IsFriendlyActor(attacker.ProfileId, attEquip, attackerPlayer))
                {
                    self.lastCombatOrDamageTime = now;
                    if (!CharacterAudio.IsPlayerDowned(main) && (now - self.lastLocalFriendlyFireAt) >= 8.0f)
                    {
                        self.lastLocalFriendlyFireAt = now;
                        // MapVoice is synchronous inside TryPlay. Scope the source of the
                        // damage to this single incident; nobody else may apologise.
                        string previous = CurrentFriendlyShooterId;
                        try
                        {
                            CurrentFriendlyShooterId = attacker.ProfileId;
                            self.TryPlay(main, "FriendlyFire", 10f, 0.90f, true, null, bypassUrgentCooldown: true);
                        }
                        finally { CurrentFriendlyShooterId = previous; }
                    }
                }
            }
        }

        private static void BeforeActiveHealthApplyDamage(ActiveHealthController __instance, EBodyPart bodyPart, float damage, DamageInfo damageInfo)
        {
            var self = instance;
            if (self == null || !self.Enabled || __instance == null) return;
            Player player = __instance.Player;
            if (player == null || !player.IsYourPlayer) return;
            if (!IsActiveBattleRaid(out _, out _)) return;

            if (self.localApplyDamageDepth == 0)
            {
                self.dmgPreCommonHp = __instance.GetBodyPartHealth(EBodyPart.Common, false).Current;
                self.dmgPreChestHp = __instance.GetBodyPartHealth(EBodyPart.Chest, false).Current;
                self.dmgPreHeadHp = __instance.GetBodyPartHealth(EBodyPart.Head, false).Current;
                self.dmgPreDestroyedMask = GetDestroyedPartsMask(__instance, out _);
                self.dmgWasDowned = CharacterAudio.IsPlayerDowned(player);
                self.dmgRawTotal = 0f;
                self.dmgLastBodyPart = bodyPart;
                self.dmgLastType = damageInfo.DamageType;
                self.dmgPendingEffectKey = null;
                self.dmgPendingEffectPriority = 0;
            }
            self.localApplyDamageDepth++;
            self.dmgRawTotal += Mathf.Max(0f, damage);
            self.dmgLastBodyPart = bodyPart;
            self.dmgLastType = damageInfo.DamageType;
        }

        private static void AfterActiveHealthApplyDamage(ActiveHealthController __instance, EBodyPart bodyPart, float damage, DamageInfo damageInfo)
        {
            var self = instance;
            if (self == null || __instance == null) return;
            Player player = __instance.Player;
            if (player == null || !player.IsYourPlayer) return;
            if (self.localApplyDamageDepth <= 0) return;

            self.localApplyDamageDepth--;
            if (self.localApplyDamageDepth > 0) return;

            string effectKey = self.dmgPendingEffectKey;
            self.dmgPendingEffectKey = null;
            self.dmgPendingEffectPriority = 0;

            if (!self.Enabled || !IsActiveBattleRaid(out _, out _)) return;
            // If fatal, stay silent here so EFT's OnDeath plays cleanly with zero premature hurt line ahead of it!
            if (!__instance.IsAlive) return;

            var common = __instance.GetBodyPartHealth(EBodyPart.Common, false);
            var chest = __instance.GetBodyPartHealth(EBodyPart.Chest, false);
            var head = __instance.GetBodyPartHealth(EBodyPart.Head, false);
            float actualLoss = Mathf.Max(0f, self.dmgPreCommonHp - common.Current);
            float commonNorm = common.Normalized;
            float chestNorm = chest.Normalized;
            float headNorm = head.Normalized;

            int postMask = GetDestroyedPartsMask(__instance, out int destroyedCount);
            bool newlyDestroyedPart = (postMask & ~self.dmgPreDestroyedMask) != 0;
            bool nowDowned = CharacterAudio.IsPlayerDowned(player);
            bool newlyDowned = nowDowned && !self.dmgWasDowned;
            self.lastKnownDowned = nowDowned;

            // Ignore zero/micro damage ticks (e.g. GodMode damageCoeff=0 or tiny DoT tick with no status change)
            if (actualLoss < 1.5f && string.IsNullOrEmpty(effectKey) && !newlyDestroyedPart && !newlyDowned)
                return;

            self.lastCombatOrDamageTime = Time.unscaledTime;
            ETagStatus prevStatus = self.lastHealthStatus;
            ETagStatus curStatus = player.HealthStatus;
            self.lastHealthStatus = curStatus;

            bool selfInflictedTick = DamageHelper.IsSelfInflicted(self.dmgLastType) &&
                self.dmgLastType != EDamageType.Fall &&
                self.dmgLastType != EDamageType.Explosion &&
                self.dmgLastType != EDamageType.GrenadeFragment &&
                self.dmgLastType != EDamageType.Landmine &&
                self.dmgLastType != EDamageType.Sniper;

            // Always check armor depletion after real hits
            self.CheckArmorDepletion(player);
            var activeWorld = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            Gfl2InteractionEngine.Instance?.NotifyLocalPlayerDamaged(activeWorld, player, actualLoss, commonNorm);
            FacialExpressionEngine.NotifyLocalPlayerDamaged(player, actualLoss, commonNorm, newlyDestroyedPart, nowDowned);

            bool bleedTick = self.dmgLastType == EDamageType.HeavyBleeding ||
                             self.dmgLastType == EDamageType.LightBleeding;
            float preCommonNorm = common.Maximum > 0f ? self.dmgPreCommonHp / common.Maximum : commonNorm;
            bool enteredCritical = preCommonNorm > 0.35f && commonNorm <= 0.35f;
            bool meaningfulTransition = newlyDowned || newlyDestroyedPart || enteredCritical;

            // Skip repeating hurt/near-death barks from ongoing bleed ticks unless a real transition or new effect occurred
            if (bleedTick && !meaningfulTransition && string.IsNullOrEmpty(effectKey))
                return;

            // Tier 1: Newly Downed (KeepMeAlive) or Near-Death / Critical trauma -> ALWAYS HurtNearDeath (preempts light grunts!)
            bool criticalTrauma = newlyDowned || nowDowned ||
                curStatus == ETagStatus.Dying ||
                commonNorm <= 0.35f ||
                (chestNorm <= 0.25f && chest.Current < self.dmgPreChestHp) ||
                (headNorm <= 0.30f && head.Current < self.dmgPreHeadHp) ||
                destroyedCount >= 3 ||
                (actualLoss >= 110f && commonNorm <= 0.55f);

            if (criticalTrauma && (!bleedTick || meaningfulTransition))
            {
                if (newlyDowned || Time.unscaledTime - self.lastCriticalHurtVoiceAt > 1.2f)
                {
                    if (self.TryPlay(player, "HurtNearDeath", newlyDowned ? 5f : 10f, 1.0f, true, "HurtHeavy", bypassUrgentCooldown: newlyDowned))
                        self.lastCriticalHurtVoiceAt = Time.unscaledTime;
                }
                return;
            }

            // Tier 2: Specific Severe Trauma applied by this hit (Fracture / Heavy Bleeding)
            if (effectKey == "LegBroken")
            {
                if (self.TryPlay(player, "LegBroken", 24f, 0.94f, true, "HurtHeavy"))
                    return;
            }
            else if (effectKey == "HandBroken")
            {
                if (self.TryPlay(player, "HandBroken", 24f, 0.94f, true, "HurtHeavy"))
                    return;
            }
            else if (effectKey == "HeavyBleeding")
            {
                if (self.TryPlay(player, "HeavyBleeding", 18f, 0.94f, true, "Bleeding"))
                    return;
            }

            // Tier 3: Heavy Injury (BadlyInjured, <=62% HP, newly blacked limb, or heavy burst >=50 dmg / >=32 chest-head dmg)
            bool heavyTrauma =
                curStatus == ETagStatus.BadlyInjured ||
                commonNorm <= 0.62f ||
                newlyDestroyedPart ||
                actualLoss >= 50f ||
                ((self.dmgLastBodyPart == EBodyPart.Chest || self.dmgLastBodyPart == EBodyPart.Head) && actualLoss >= 32f);

            if (heavyTrauma && (!bleedTick || newlyDestroyedPart))
            {
                int curRank = HealthStatusRank(curStatus);
                bool statusEscalated = curRank >= 2 && curRank > HealthStatusRank(prevStatus);
                bool escalated = statusEscalated || newlyDestroyedPart || actualLoss >= 50f;
                if (self.TryPlay(player, "HurtHeavy", 10f, 0.94f, escalated, "OnBeingHurt", bypassUrgentCooldown: newlyDestroyedPart && !nowDowned))
                    self.lastCriticalHurtVoiceAt = Time.unscaledTime;
                return;
            }

            // Tier 4: Light Bleeding applied by this hit
            if (effectKey == "LightBleeding")
            {
                if (self.TryPlay(player, "LightBleeding", 22f, 0.78f, false, "Bleeding"))
                    return;
            }

            // Tier 5: Genuine Light Hit (never for background bleed/dehydration DoT ticks)
            if (!selfInflictedTick && actualLoss >= 2.5f)
            {
                self.TryPlay(player, "OnBeingHurt", 4.8f, 0.58f, false, "HurtLight");
            }
        }

        private static int HealthStatusRank(ETagStatus s) =>
            s == ETagStatus.Dying ? 3 :
            s == ETagStatus.BadlyInjured ? 2 :
            s == ETagStatus.Injured ? 1 : 0;

        private void CheckArmorDepletion(Player player)
        {
            try
            {
                var eq = player.Inventory?.Equipment;
                if (eq == null) return;
                float lowestRatio = 2f;
                bool hasArmor = false;
                CheckArmorSlot(eq.GetSlot(EquipmentSlot.ArmorVest)?.ContainedItem, ref hasArmor, ref lowestRatio);
                CheckArmorSlot(eq.GetSlot(EquipmentSlot.TacticalVest)?.ContainedItem, ref hasArmor, ref lowestRatio);

                if (!hasArmor) return;
                if (lowestRatio <= 0.22f)
                {
                    if (!armorWarningSentForCurrentLow)
                    {
                        armorWarningSentForCurrentLow = true;
                        TryPlay(player, "NeedArmor", 55f, 0.68f, false, "NeedHelp");
                    }
                }
                else if (lowestRatio > 0.35f)
                {
                    armorWarningSentForCurrentLow = false;
                }
            }
            catch { }
        }

        private static void CheckArmorSlot(Item item, ref bool hasArmor, ref float lowestRatio)
        {
            if (item == null) return;
            var armor = item.GetItemComponent<ArmorComponent>();
            if (armor?.Repairable != null && armor.Repairable.MaxDurability > 1f)
            {
                hasArmor = true;
                float ratio = armor.Repairable.Durability / armor.Repairable.MaxDurability;
                if (ratio < lowestRatio) lowestRatio = ratio;
            }
        }

        private static void AfterBeenKilledByAggressor(Player __instance, IPlayer aggressor, DamageInfo damageInfo, EBodyPart bodyPart, EDamageType lethalDamageType)
        {
            var self = instance;
            if (self == null || !self.Enabled || __instance == null) return;
            if (!IsActiveBattleRaid(out GameWorld world, out Player main)) return;
            if (Gfl2Ref.Same(__instance, main)) return;

            float now = Time.unscaledTime;
            string vicEquip = __instance.PlayerBody?.Equipment?.Id.ToString();
            bool victimIsFriendly = self.owner.IsFriendlyActor(__instance.ProfileId, vicEquip, __instance);

            // Check friendly death FIRST so an accidental teamkill NEVER celebrates as an enemy kill!
            if (victimIsFriendly)
            {
                // A non-hostile passer-by is neither a squad casualty nor an enemy kill.
                if (!SquadVoiceFilter50.IsCompanion(self.owner, main, __instance)) return;
                self.lastCombatOrDamageTime = now;
                int remainingFriendlies = 0;
                Player closestAvenger = null;
                float bestAvengerSqr = 32f * 32f;
                var players = world.RegisteredPlayers;
                if (players != null)
                {
                    for (int i = 0; i < players.Count; i++)
                    {
                        var member = players[i];
                        if (!SquadVoiceFilter50.IsCompanion(self.owner, main, member) ||
                            Gfl2Ref.Same(member, __instance) || member.HealthController?.IsAlive != true) continue;
                        // Remote humans count as survivors, but never speak through a local AI source.
                        var p = Gfl2Cast.As<Player>(member);
                        remainingFriendlies++;
                        if (p == null) continue;
                        float dSq = (p.Position - __instance.Position).sqrMagnitude;
                        if (dSq < bestAvengerSqr && !CharacterAudio.IsPlayerDowned(p))
                        {
                            bestAvengerSqr = dSq;
                            closestAvenger = p;
                        }
                    }
                }

                // TeamKill manifest lines are furious anti-enemy vengeance cries ("统统给我下地狱！"):
                // ONLY allow a surviving doll to shout TeamKill when a HOSTILE enemy killed a teammate (NEVER on Commander friendly fire!)
                aggressor = SquadVoiceFilter50.ResolveAggressor(world, aggressor);
                Player aggPlayer = Gfl2Cast.As<Player>(aggressor);
                bool killedByHostileEnemy = aggressor != null &&
                                            !string.IsNullOrEmpty(aggressor.ProfileId) &&
                                            aggressor.ProfileId != main.ProfileId &&
                                            !SquadVoiceFilter50.IsCompanion(self.owner, main, aggressor) &&
                                            !self.owner.IsFriendlyActor(aggressor.ProfileId, aggPlayer?.PlayerBody?.Equipment?.Id.ToString(), aggPlayer);

                if (aggressor != null && aggressor.ProfileId == main.ProfileId &&
                    self.owner.AudioChoice(main)?.Character?.id == DollAffinityStore.CommanderCharId)
                {
                    self.TryPlay(main, "TeamKill", 18f, 1f, true, "FriendlyFire");
                    return;
                }
                if (killedByHostileEnemy && closestAvenger != null && (now - self.lastHostileKilledAllyBarkAt) >= 28f)
                {
                    self.lastHostileKilledAllyBarkAt = now;
                    if (self.owner.Audio != null && self.owner.Audio.PlayCustomTrigger(closestAvenger, "TeamKill", true))
                        return;
                }

                if (remainingFriendlies == 0)
                    self.TryPlay(main, "Alone", 60f, 0.95f, true, "Mandown");
                else
                    self.TryPlay(main, "Mandown", 20f, 0.90f, true, "OnFriendlyDown");
                return;
            }

            // Immediately cancel any pre-kill CalloutEnemy / SpotThreat / Reload companion relays so we never get a 6-line pileup after the target is already dead!
            SquadInteractiveDirector.Instance?.NotifyEnemyKilledSupersede();

            if (Gfl2InteractionEngine.Instance != null &&
                Gfl2InteractionEngine.Instance.TryHandleEnemyKilled(world, main, __instance, aggressor, bodyPart))
            {
                return;
            }

            // Local player scored an enemy kill
            if (aggressor != null && aggressor.ProfileId == main.ProfileId)
            {
                self.lastEnemyKillAt = now;
                EchelonBanterEngine.NotifyCommanderKilledEnemyFallback(main, __instance);
                FacialExpressionEngine.NotifyEnemyKilled(main, true);
                self.lastCombatOrDamageTime = now;

                // Track multi-kill streak within 14s
                while (self.recentKillTimes.Count > 0 && now - self.recentKillTimes.Peek() > 14f)
                    self.recentKillTimes.Dequeue();
                self.recentKillTimes.Enqueue(now);

                if (lethalDamageType == EDamageType.Melee)
                {
                    self.TryPlay(main, "KnifeKill", 10f, 0.95f, false, "OnEnemyDown");
                    return;
                }

                // Our own stationary ambush does not mean we spotted an enemy camper.

                if (self.recentKillTimes.Count >= 2)
                {
                    const string streakKey = "OnGoodWork";
                    if (self.TryPlay(main, streakKey, 30f, 0.72f, false, "GoodWork"))
                        return;
                    // If ScavDown from the previous kill is still finishing (<= 3.8s left), defer briefly instead of dropping!
                    if (self.owner?.Audio != null && self.owner.Audio.TryGetLocalSpeechRemaining(out float rem) && rem > 0.05f && rem <= 3.8f)
                    {
                        self.pendingStreakKey = streakKey;
                        self.pendingStreakFallback = "GoodWork";
                        self.pendingStreakFireAt = now + rem + 0.22f;
                        self.pendingStreakExpireAt = now + rem + 1.85f;
                        return;
                    }
                }

                float distSqr = (main.Position - __instance.Position).sqrMagnitude;
                // Killederdeaf lines across all 69 dolls explicitly describe ears ringing / point-blank blast —
                // ONLY trigger when genuinely concussed (IContusion) or in point-blank gunfire CQB (<= 4.5m)!
                bool concussed = false;
                try
                {
                    var mhc = main.HealthController;
                    concussed = mhc != null && (mhc.FindExistingEffect<IContusion>(EBodyPart.Common) != null || mhc.FindExistingEffect<IContusion>(EBodyPart.Head) != null);
                }
                catch { }
                if (concussed || distSqr <= 20.25f)
                {
                    if (self.TryPlay(main, "Killederdeaf", 32f, concussed ? 0.90f : 0.45f, false, "OnEnemyDown"))
                        return;
                }

                // Long-range precision headshot (>= 40m)
                if (bodyPart == EBodyPart.Head && distSqr >= 1600f)
                {
                    if (self.TryPlay(main, "OnGoodWork", 26f, 0.72f, false, "GoodWork"))
                        return;
                }

                string killKey = __instance.Side == EPlayerSide.Savage ? "ScavDown" : "OnEnemyDown";
                self.TryPlay(main, killKey, 24.0f, 0.50f, false, "EnemyDown");
            }
        }

        private static void AfterItemFound(Player __instance, Item item)
        {
            var self = instance;
            if (self == null || !self.Enabled || item == null || __instance == null || !__instance.IsYourPlayer)
                return;
            if (!IsActiveBattleRaid(out GameWorld world, out _) || !self.IsRaidSettled(3.0f)) return;

            if (Gfl2InteractionEngine.Instance != null && Gfl2InteractionEngine.Instance.TryHandleItemFound(world, __instance, item))
                return;

            if (item.GetItemComponent<KeyComponent>() != null)
                self.TryPlay(__instance, "LootKey", 65f, 0.45f, false, "LootGeneric");
            else if (CurrencyUtil.IsCurrencyId(item.TemplateId))
                self.TryPlay(__instance, "LootMoney", 75f, 0.25f, false, "LootGeneric");
            else if (Gfl2Cast.Is<Weapon>(item))
                self.TryPlay(__instance, "LootWeapon", 68f, 0.30f, false, "LootGeneric");
        }

        private void PlayWeaponMalfunctionOrEmpty(Player main, Weapon weapon, bool fromSwitchToMalfunction)
        {
            var malf = weapon?.MalfState != null ? weapon.MalfState.State : Weapon.EMalfunctionState.None;
            if (malf == Weapon.EMalfunctionState.Misfire)
            {
                FacialExpressionEngine.NotifyReloadOrMalfunction(main, isMalfunction: true);
                TryPlay(main, "OnWeaponMisfired", 10f, 0.95f, true, "OnWeaponJammed");
                return;
            }
            if (malf != Weapon.EMalfunctionState.None)
            {
                FacialExpressionEngine.NotifyReloadOrMalfunction(main, isMalfunction: true);
                TryPlay(main, "OnWeaponJammed", 10f, 0.95f, true, "OnWeaponMisfired");
                return;
            }
            if (fromSwitchToMalfunction)
                return;

            // IMPORTANT: EFT's FirearmController._malfunction is set to true on the last round of EVERY empty mag
            // (AmmoWillBeLoadedToChamber == null) to break the auto-fire loop — it does NOT mean a jam!
            // With Weapon.MalfState.State == None, this is genuinely out-of-ammo (or a 0-durability broken gun).
            bool broken = weapon?.Repairable != null && weapon.Repairable.MaxDurability > 0.5f && weapon.Repairable.Durability <= 0.01f;
            if (broken)
                TryPlay(main, "WeaponBroken", 18f, 0.95f, true, "OnWeaponJammed");
            else
                TryPlay(main, "OnOutOfAmmo", 12f, 0.88f, false, "NeedAmmo");
        }

        private static void AfterDryShot(Player.FirearmController __instance)
        {
            var self = instance;
            if (self == null || !self.Enabled || __instance == null) return;
            if (!IsActiveBattleRaid(out _, out Player main)) return;
            if (!Gfl2Ref.Same(main.HandsController, __instance)) return;

            self.lastCombatOrDamageTime = Time.unscaledTime;
            self.PlayWeaponMalfunctionOrEmpty(main, __instance.Item, fromSwitchToMalfunction: false);
        }

        private static void AfterSwitchToMalfunction(Player.FirearmController.FirearmOperation __instance)
        {
            var self = instance;
            if (self == null || !self.Enabled || __instance == null) return;
            if (!IsActiveBattleRaid(out _, out Player main)) return;
            if (!Gfl2Ref.Same(main.HandsController, __instance.Controller)) return;

            self.lastCombatOrDamageTime = Time.unscaledTime;
            self.PlayWeaponMalfunctionOrEmpty(main, __instance.Weapon ?? __instance.Controller?.Item, fromSwitchToMalfunction: true);
        }

        private static void AfterReloadMagNotFound(Player.FirearmController __instance)
        {
            var self = instance;
            if (self == null || !self.Enabled || __instance == null) return;
            if (!IsActiveBattleRaid(out _, out Player main)) return;
            if (!Gfl2Ref.Same(main.HandsController, __instance)) return;

            self.lastCombatOrDamageTime = Time.unscaledTime;
            self.TryPlay(main, "NeedAmmo", 14f, 0.90f, false, "OnOutOfAmmo");
        }

        private static void AfterGrenadeInit(Grenade __instance, int playerRaidId)
        {
            var self = instance;
            if (self == null || !self.Enabled || __instance == null) return;
            if (!IsActiveBattleRaid(out GameWorld world, out _)) return;

            string profileId = __instance.Player?.iPlayer?.ProfileId;
            Player thrower = null;
            if (world?.RegisteredPlayers != null)
            {
                for (int i = 0; i < world.RegisteredPlayers.Count; i++)
                {
                    var p = Gfl2Cast.As<Player>(world.RegisteredPlayers[i]);
                    if (p == null) continue;
                    if ((!string.IsNullOrEmpty(profileId) && p.ProfileId == profileId) ||
                        (playerRaidId != 0 && (p.PlayerId == playerRaidId || p.RaidId == playerRaidId)))
                    {
                        thrower = p;
                        if (string.IsNullOrEmpty(profileId)) profileId = p.ProfileId;
                        break;
                    }
                }
            }

            bool friendly = self.IsProfileFriendlyThrower(profileId, thrower);
            float now = Time.unscaledTime;
            self.PruneAndSyncLiveGrenades(now);
            Vector3 pos = __instance.transform != null ? __instance.transform.position : (thrower != null ? thrower.Position : Vector3.zero);
            self.liveGrenades.Add(new LiveGrenadeRecord
            {
                Instance = __instance,
                ThrowerProfileId = profileId ?? "",
                IsFriendly = friendly,
                SpawnUnscaledTime = now,
                DestroyedUnscaledTime = -1f,
                LastPos = pos
            });

            if (friendly)
            {
                self.lastFriendlyGrenadeIntentAt = now;
                self.lastFriendlyGrenadeOrigin = pos;
            }
        }

        private static void AfterGrenadeThrown(Player.BaseGrenadeHandsController __instance)
        {
            var self = instance;
            if (self == null || !self.Enabled || __instance == null) return;
            if (!IsActiveBattleRaid(out _, out Player main)) return;
            if (!Gfl2Ref.Same(main.HandsController, __instance)) return;

            float now = Time.unscaledTime;
            self.lastCombatOrDamageTime = now;
            NotifyFriendlyGrenadeThrown(main.ProfileId, main.Position);
            self.TryPlay(main, "OnGrenade", 8f, 0.92f);
        }

        private static void AfterReloadOperationStart(Player.FirearmController.FirearmOperation __instance)
        {
            var self = instance;
            if (self == null || !self.Enabled || __instance == null) return;
            if (!IsActiveBattleRaid(out _, out Player main)) return;
            if (!Gfl2Ref.Same(main.HandsController, __instance.Controller)) return;

            float now = Time.unscaledTime;
            if (now - self.lastReloadHookAt < 1.2f) return;
            self.lastReloadHookAt = now;
            self.lastCombatOrDamageTime = now;
            FacialExpressionEngine.NotifyReloadOrMalfunction(main, isMalfunction: false);
            self.TryPlay(main, "OnWeaponReload", 36f, 0.36f);
        }

        private static void AfterReload(Player.FirearmController __instance)
        {
            var self = instance;
            if (self == null || !self.Enabled || __instance == null) return;
            if (!IsActiveBattleRaid(out _, out Player main)) return;
            if (!Gfl2Ref.Same(main.HandsController, __instance)) return;
            if (!__instance.IsInReloadOperation()) return;

            float now = Time.unscaledTime;
            if (now - self.lastReloadHookAt < 1.2f) return;
            self.lastReloadHookAt = now;
            self.lastCombatOrDamageTime = now;
            FacialExpressionEngine.NotifyReloadOrMalfunction(main, isMalfunction: false);
            self.TryPlay(main, "OnWeaponReload", 36f, 0.36f);
        }

        // Audible melee-charge warning for enemy Bosses / hostiles (especially Factory Tagilla / Voymastina!):
        // Vanilla Tagilla's BossTagillaMainLayer never calls BotTalk.Say while sprinting to smash; emitting
        // OnSwitchToMeleeWeapon / OnFight on melee draw or charge start makes sledgehammer rushes thrilling & unmistakable!
        private void TryEmitEnemyMeleeChargeBark(object botDataObj)
        {
            if (!Enabled || botDataObj == null || owner?.Audio == null) return;
            if (!IsActiveBattleRaid(out _, out Player main) || !IsRaidSettled(1.5f)) return;

            try
            {
                var bot = Gfl2Cast.As<BotOwner>(BotDataOwnerField?.GetValue(botDataObj));
                var botPlayer = bot?.GetPlayer;
                if (bot == null || botPlayer == null || Gfl2Ref.Same(botPlayer, main)) return;
                if (botPlayer.HealthController == null || !botPlayer.HealthController.IsAlive) return;
                if (bot.Memory?.GoalEnemy == null) return;
                if (owner.IsFriendlyActor(botPlayer.ProfileId, botPlayer.PlayerBody?.Equipment?.Id.ToString(), botPlayer)) return;
                if (owner.AudioChoice(botPlayer) == null) return;

                float distSqr = (botPlayer.Position - main.Position).sqrMagnitude;
                if (distSqr > 48f * 48f) return;

                string pid = botPlayer.ProfileId ?? botPlayer.GetInstanceID().ToString();
                float now = Time.unscaledTime;
                if (enemyMeleeChargeBarkUntil.TryGetValue(pid, out float allowAt) && now < allowAt)
                    return;

                enemyMeleeChargeBarkUntil[pid] = now + 14.0f;
                owner.Audio.Track(botPlayer);
                if (!owner.Audio.PlayCustomTrigger(botPlayer, "OnSwitchToMeleeWeapon", true))
                    owner.Audio.PlayStandardTrigger(botPlayer, EPhraseTrigger.OnFight, true);
            }
            catch { }
        }

        private static void AfterBotChangeToMelee(BotWeaponSelector __instance)
        {
            instance?.TryEmitEnemyMeleeChargeBark(__instance);
        }

        private static void AfterBotMeleeRunToEnemy(BotMeleeWeaponData __instance)
        {
            if (__instance == null || !__instance.Running) return;
            instance?.TryEmitEnemyMeleeChargeBark(__instance);
        }

        public void Dispose()
        {
            hooks.UnpatchSelf();
            if (Gfl2Ref.Same(instance, this))
                instance = null;
            trackedWorld = null;
            lastHandsController = null;
            handsInitializedThisRaid = false;
            lastLocalFriendlyHitTime = -999f;
            lastLocalFriendlyFireAt = -999f;
            recentKillTimes.Clear();
            spottedProfileIds.Clear();
            announcedExfilPoints.Clear();
            escortFfCooldowns.Clear();
            recentFriendlyHitByLocal.Clear();
            enemyMeleeChargeBarkUntil.Clear();
            liveGrenades.Clear();
            lastFriendlyGrenadeIntentAt = -999f;
            localApplyDamageDepth = 0;
            dmgPendingEffectKey = null;
            dmgPendingEffectPriority = 0;
            pendingStreakKey = null;
            pendingStreakFallback = null;
            pendingStreakFireAt = 0f;
            pendingStreakExpireAt = 0f;
            lastKnownDowned = false;
            raidStableSince = -1f;
            mixerMuteDetectedAt = -1f;
            warnedMutedMixer = false;
            warnedEmptyPhrasesBank = false;
            greetedThisRaid = false;
            greetAttempts = 0;
            nextGreetAttemptAt = 0f;
        }
    }
}
