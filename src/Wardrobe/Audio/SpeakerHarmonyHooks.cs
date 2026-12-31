using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Comfort.Common;
using EFT;
using EFT.NextObservedPlayer;
using EFT.UI.Gestures;
using HarmonyLib;
using UnityEngine;
#pragma warning disable 0649

namespace Gfl2.Destroyer
{
    internal sealed partial class CharacterAudio : IDisposable
    {

        internal CharacterAudio(DestroyerAppearance plugin, string directory)
        {
            owner = plugin;
            root = Path.GetFullPath(Path.Combine(directory, "Audio"));
            string manifestPath = Path.Combine(root, "manifest.json");
            if (!File.Exists(manifestPath))
                throw new FileNotFoundException("Audio manifest not found", manifestPath);

            manifest = Newtonsoft.Json.JsonConvert.DeserializeObject<Manifest>(File.ReadAllText(manifestPath));
            if (manifest == null || (manifest.version != 1 && manifest.version != 2))
                throw new InvalidDataException("Unsupported character audio manifest");

            if (manifest.voices != null)
            {
                foreach (var set in manifest.voices)
                {
                    if (set == null || string.IsNullOrEmpty(set.character) || set.phrases == null) continue;
                    if (string.Equals(set.language, "CN", StringComparison.OrdinalIgnoreCase)) continue;
                    var dict = new Dictionary<string, Phrase>(StringComparer.Ordinal);
                    for (int i = 0; i < set.phrases.Length; i++)
                    {
                        var ph = set.phrases[i];
                        if (ph != null && !string.IsNullOrEmpty(ph.trigger) && ph.files != null && ph.files.Length > 0)
                            dict[ph.trigger] = ph;
                    }
                    SanitizeVoicePhrases(dict);
                    sourcePhrases[set.character + "/" + set.language] = dict;
                }
            }
            if (manifest.footsteps != null)
            {
                for (int i = 0; i < manifest.footsteps.Length; i++)
                {
                    var st = manifest.footsteps[i];
                    if (st != null && !string.IsNullOrEmpty(st.footwear) && !string.IsNullOrEmpty(st.surface) &&
                        !string.IsNullOrEmpty(st.gait) && st.files != null && st.files.Length > 0)
                    {
                        stepLookup[st.footwear + "|" + st.surface + "|" + st.gait] = st;
                    }
                }
            }
            LoadFootwearProfiles();

            if (manifest.version == 2)
            {
                try { female = new FemaleVoiceBank(root); }
                catch (Exception e) { Rendering.Plugin.Log?.LogWarning("Optional FemaleVoiceBank unavailable: " + e.Message); }
            }
            voiceBanks = VoiceBankArchive.TryOpen(root);

            if (owner?.Config != null)
            {
                teammateVoiceVolumeConfig = owner.Config.BindLocalized(
                    "Audio",
                    "TeammateVoiceVolume",
                    1.0f,
                    new BepInEx.Configuration.ConfigDescription(
                        "[即时生效] 战局内友军/护航队友语音音量倍率（0 = 静音，1.0 = 默认，1.5 = 放大；与游戏声音设置中的“整体音量”和“聊天音量”叠乘，聊天音量在塔科夫默认值为 0，若听不到队友语音请先调高聊天音量；不影响敌方语音、枪声与脚步声）。",
                        new BepInEx.Configuration.AcceptableValueRange<float>(0f, 1.5f)));
                SetTeammateVoiceScale(teammateVoiceVolumeConfig.Value);
                teammateVoiceVolumeConfig.SettingChanged += OnTeammateVoiceVolumeChanged;
                selfStepVolume = owner.Config.BindLocalized("Audio", "SelfFootstepVolume", 1f,
                    new BepInEx.Configuration.ConfigDescription(
                        "自身脚步音量（下一步生效）\n仅调整战局中自己第一人称听到的脚步。0 静音，1 原始音量，1.5 放大。独立于聊天音量，不改变队友、敌方脚步或 AI 听觉。\nOwn first-person raid footsteps only. 0 = mute, 1 = original, 1.5 = boost.",
                        new BepInEx.Configuration.AcceptableValueRange<float>(0f, 1.5f)));
                teammateStepVolume = owner.Config.BindLocalized("Audio", "TeammateFootstepVolume", 1f,
                    new BepInEx.Configuration.ConfigDescription(
                        "队友脚步音量（下一步生效）\n仅调整自己听到的护航队友和同组联机玩家脚步。0 静音，1 原始音量，1.5 放大。独立于聊天音量，不改变自己、敌方脚步或 AI 听觉。\nEscort and co-op squad footsteps only. 0 = mute, 1 = original, 1.5 = boost.",
                        new BepInEx.Configuration.AcceptableValueRange<float>(0f, 1.5f)));
            }

            active = this;
            try
            {
                hooks.Patch(AccessTools.Method(typeof(BaseSpeaker), "Play"),
                    prefix: new HarmonyMethod(typeof(CharacterAudio), nameof(BeginSpeakerPlay)),
                    finalizer: new HarmonyMethod(typeof(CharacterAudio), nameof(EndSpeakerPlay)));
                hooks.Patch(AccessTools.Method(typeof(BaseSpeaker), "PlayExternal"),
                    prefix: new HarmonyMethod(typeof(CharacterAudio), nameof(BeginSpeakerPlayExternal)),
                    finalizer: new HarmonyMethod(typeof(CharacterAudio), nameof(EndSpeakerPlay)));
                hooks.Patch(AccessTools.Method(typeof(BaseSpeaker), "PlayDirect"),
                    prefix: new HarmonyMethod(typeof(CharacterAudio), nameof(BeginSpeakerPlayDirect)),
                    finalizer: new HarmonyMethod(typeof(CharacterAudio), nameof(EndSpeakerPlay)));
                foreach (var matchMethod in AccessTools.GetDeclaredMethods(typeof(TagBank)))
                {
                    // Only hook the non-inlined 2-arg Match(int, ETagFilter); the 8-arg overload is inlined in IL2CPP.
                    if (matchMethod.Name == "Match" && matchMethod.ReturnType == typeof(TaggedClip) && matchMethod.GetParameters().Length == 2)
                        hooks.Patch(matchMethod, postfix: new HarmonyMethod(typeof(CharacterAudio), nameof(AfterTagBankMatch)));
                }
                var tryGetTagged = AccessTools.Method(typeof(BaseSpeaker), "TryGetTaggedClip");
                if (tryGetTagged != null)
                {
                    hooks.Patch(tryGetTagged,
                        prefix: new HarmonyMethod(typeof(CharacterAudio), nameof(BeginSpeakerTryGetTaggedClip)),
                        postfix: new HarmonyMethod(typeof(CharacterAudio), nameof(AfterSpeakerTryGetTaggedClip)),
                        finalizer: new HarmonyMethod(typeof(CharacterAudio), nameof(EndSpeakerPlay)));
                }
                var loopedSpeechPlay = AccessTools.Method(typeof(LoopedSpeechPlayer), "Play");
                if (loopedSpeechPlay != null)
                {
                    hooks.Patch(loopedSpeechPlay,
                        prefix: new HarmonyMethod(typeof(CharacterAudio), nameof(BeforeLoopedSpeechPlay)));
                }
                var playerFrostbite = AccessTools.Method(typeof(Player), "PlayFrostbiteEffect");
                if (playerFrostbite != null)
                {
                    hooks.Patch(playerFrostbite,
                        prefix: new HarmonyMethod(typeof(CharacterAudio), nameof(BeginPlayerFrostbiteEffect)),
                        finalizer: new HarmonyMethod(typeof(CharacterAudio), nameof(EndPlayerFrostbiteEffect)));
                }
                var runddansType = AccessTools.TypeByName("Audio.AmbientSubsystem.GameEvents.RunddansEventAudioPlayer");
                var runddansFrostbite = runddansType != null ? AccessTools.Method(runddansType, "PlayFrostbiteEffect") : null;
                if (runddansFrostbite != null)
                {
                    hooks.Patch(runddansFrostbite,
                        prefix: new HarmonyMethod(typeof(CharacterAudio), nameof(BeginRunddansFrostbiteEffect)),
                        finalizer: new HarmonyMethod(typeof(CharacterAudio), nameof(EndPlayerFrostbiteEffect)));
                }
                hooks.Patch(AccessTools.Method(typeof(Player), "Say"),
                    prefix: new HarmonyMethod(typeof(CharacterAudio), nameof(BeforePlayerSay)));
                var playSpeech = AccessTools.Method(typeof(Player), "PlaySpeechFromTime", new[] { typeof(TaggedClip), typeof(float) });
                if (playSpeech != null)
                    hooks.Patch(playSpeech, postfix: new HarmonyMethod(typeof(CharacterAudio), nameof(AfterPlayerPlaySpeechFromTime)));

                var vgPhrase = AccessTools.Method(typeof(VirtualGroup), "OnPhraseToldInGroup");
                if (vgPhrase != null) hooks.Patch(vgPhrase, prefix: new HarmonyMethod(typeof(CharacterAudio), nameof(BeforeVirtualGroupPhrase)));
                PatchSainFriendlyReply();

                var gmInit = AccessTools.Method(typeof(GesturesMenu), nameof(GesturesMenu.Init),
                    new[] { typeof(GesturesCommandsStorage), typeof(Il2CppSystem.Collections.Generic.HashSet<EPhraseTrigger>), typeof(EPlayerSide) });
                if (gmInit != null) hooks.Patch(gmInit, prefix: new HarmonyMethod(typeof(CharacterAudio), nameof(BeforeGesturesMenuInit)));
                var gmShow = AccessTools.Method(typeof(GesturesMenu), nameof(GesturesMenu.Show), Type.EmptyTypes);
                if (gmShow != null) hooks.Patch(gmShow, prefix: new HarmonyMethod(typeof(CharacterAudio), nameof(BeforeGesturesMenuShow)));
                var gqShow = AccessTools.Method(typeof(GesturesQuickPanel), nameof(GesturesQuickPanel.Show), new[] { typeof(GamePlayerOwner) });
                if (gqShow != null) hooks.Patch(gqShow, postfix: new HarmonyMethod(typeof(CharacterAudio), nameof(AfterGesturesQuickPanelShow)));

                hooks.Patch(AccessTools.Method(typeof(SoundBank), "Play"),
                    prefix: new HarmonyMethod(typeof(CharacterAudio), nameof(BeginStep)),
                    finalizer: new HarmonyMethod(typeof(CharacterAudio), nameof(EndStep)));
                hooks.Patch(AccessTools.Method(typeof(SoundBank), "PickClipsByDistance"),
                    postfix: new HarmonyMethod(typeof(CharacterAudio), nameof(StepSamples)));
                hooks.Patch(AccessTools.Method(typeof(ObservedPlayerAudioController), "PlayPhraseFromCommand"),
                    prefix: new HarmonyMethod(typeof(CharacterAudio), nameof(TrackObserved)));
                foreach (var obsVoiceName in new[] { "UpdateBreathStatus", "OnPlayerGetDamage", "OnPlayerDeath", "Say" })
                {
                    var obsVm = AccessTools.Method(typeof(ObservedPlayerAudioController), obsVoiceName);
                    if (obsVm != null)
                        hooks.Patch(obsVm, prefix: new HarmonyMethod(typeof(CharacterAudio), nameof(TrackObserved)));
                }
                foreach (var name in new[] { "DefaultPlay", "PlaySoundBank" })
                {
                    var obsM = AccessTools.Method(typeof(ObservedPlayerAudioController), name);
                    if (obsM != null)
                        hooks.Patch(obsM,
                            prefix: new HarmonyMethod(typeof(CharacterAudio), nameof(BeginObservedSteps)),
                            finalizer: new HarmonyMethod(typeof(CharacterAudio), nameof(EndObservedSteps)));
                }
                if (EftReflectionBindings.ObservedStepSoundMethod != null)
                    hooks.Patch(EftReflectionBindings.ObservedStepSoundMethod,
                        prefix: new HarmonyMethod(typeof(CharacterAudio), nameof(BeginObservedSteps)),
                        finalizer: new HarmonyMethod(typeof(CharacterAudio), nameof(EndObservedSteps)));
                if (EftReflectionBindings.ObservedTurnSoundMethod != null)
                    hooks.Patch(EftReflectionBindings.ObservedTurnSoundMethod,
                        prefix: new HarmonyMethod(typeof(CharacterAudio), nameof(BeginObservedSteps)),
                        finalizer: new HarmonyMethod(typeof(CharacterAudio), nameof(EndObservedSteps)));
                if (EftReflectionBindings.ObservedInitializeMethod != null)
                {
                    hooks.Patch(EftReflectionBindings.ObservedInitializeMethod,
                        postfix: new HarmonyMethod(typeof(CharacterAudio), nameof(AfterObservedAudioInit)));
                    hooks.Patch(EftReflectionBindings.ObservedInitializeMethod,
                        postfix: new HarmonyMethod(typeof(CharacterAudio), nameof(TrackObserved)));
                }
                if (EftReflectionBindings.StepLayerPlayMethod != null)
                    hooks.Patch(EftReflectionBindings.StepLayerPlayMethod,
                        prefix: new HarmonyMethod(typeof(CharacterAudio), nameof(BeforeSeasonalStepLayerPlay)));
                foreach (var name in new[] { "DefaultPlay", "PlayStepSound" })
                    hooks.Patch(AccessTools.Method(typeof(Player), name),
                        prefix: new HarmonyMethod(typeof(CharacterAudio), nameof(BeginLocalSteps)),
                        finalizer: new HarmonyMethod(typeof(CharacterAudio), nameof(EndLocalSteps)));

                PatchConsumableAudio();

                PatchLocalBreath(hooks);
                int enemyPacks = sourcePhrases.Keys.Count(k => k.StartsWith("gfl2.enemy.", StringComparison.Ordinal));
                int playablePacks = sourcePhrases.Count - enemyPacks;
                Rendering.Plugin.Log?.LogInfo("Modular CharacterAudio ready: " + playablePacks + " playable packs + " + enemyPacks + " enemy packs.");
            }
            catch
            {
                if (teammateVoiceVolumeConfig != null)
                    teammateVoiceVolumeConfig.SettingChanged -= OnTeammateVoiceVolumeChanged;
                hooks.UnpatchSelf();
                female?.Dispose();
                active = null;
                throw;
            }
        }

        private void PatchSainFriendlyReply()
        {
            try
            {
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (!string.Equals(asm.GetName().Name, "SAIN", StringComparison.OrdinalIgnoreCase)) continue;
                    var enemyTalk = asm.GetType("SAIN.SAINComponent.Classes.Talk.EnemyTalk", false);
                    var m = enemyTalk != null ? AccessTools.Method(enemyTalk, "SetFriendlyTalked", new[] { typeof(Player) }) : null;
                    if (m != null)
                    {
                        hooks.Patch(m, prefix: new HarmonyMethod(typeof(CharacterAudio), nameof(BeforeSainFriendlyTalked)));
                        Rendering.Plugin.Log?.LogInfo("Blocked SAIN automatic teammate voice replies to player speech.");
                    }
                    break;
                }
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("SAIN friendly reply hook skipped: " + e.GetBaseException().Message);
            }
        }

        private static bool BeforeVirtualGroupPhrase(BaseSpeaker speaker)
        {
            try
            {
                if (EchelonRuntime.ActiveMembers.Count == 0) return true;
                var self = active;
                if (self == null || speaker == null) return true;
                return !self.IsSpeakerLocal(speaker);
            }
            catch { return true; }
        }

        private static bool BeforeSainFriendlyTalked(Player player)
        {
            if (EchelonRuntime.ActiveMembers.Count == 0) return true;
            return player == null || !player.IsYourPlayer;
        }

        private void TryRemapInjurySeverity(BaseSpeaker speaker, Player player, ref EPhraseTrigger trigger, ref string customKey)
        {
            bool isHurt = trigger == EPhraseTrigger.OnBeingHurt || trigger == EPhraseTrigger.HurtLight ||
                          trigger == EPhraseTrigger.HurtMedium || trigger == EPhraseTrigger.HurtHeavy ||
                          trigger == EPhraseTrigger.Bleeding;
            if (!isHurt) return;
            Player p = player;
            if (p == null && speaker != null && speakers.TryGetValue(speaker, out var rec)) p = rec.Player;
            if (p == null) return;
            int sev = ComputeInjurySeverity(p, out bool downed);
            if (sev >= 4) return;
            if (downed)
            {
                if (trigger == EPhraseTrigger.Bleeding)
                {
                    bool hasHeavyBleed = false;
                    try { hasHeavyBleed = p.HealthController?.FindExistingEffect<EFT.HealthSystem.IHeavyBleeding>(EBodyPart.Common) != null; } catch { }
                    if (hasHeavyBleed) customKey = "HeavyBleeding";
                    else trigger = EPhraseTrigger.HurtNearDeath;
                }
                else
                {
                    trigger = EPhraseTrigger.HurtNearDeath;
                }
                return;
            }
            if (trigger == EPhraseTrigger.OnBeingHurt || trigger == EPhraseTrigger.HurtLight || trigger == EPhraseTrigger.HurtMedium)
            {
                if (sev >= 3) trigger = EPhraseTrigger.HurtNearDeath;
                else if (sev == 2) trigger = EPhraseTrigger.HurtHeavy;
            }
        }

        private static bool IsUrgentInterrupt(EPhraseTrigger trigger)
        {
            return trigger == EPhraseTrigger.OnDeath ||
                   trigger == EPhraseTrigger.OnAgony ||
                   trigger == EPhraseTrigger.HurtNearDeath ||
                   trigger == EPhraseTrigger.HurtHeavy ||
                   trigger == EPhraseTrigger.OnEnemyGrenade ||
                   trigger == EPhraseTrigger.FriendlyFire;
        }

        private bool TryRemapFriendlyReaction(BaseSpeaker speaker, Player player, ref EPhraseTrigger trigger, out string skipReason)
        {
            skipReason = "SKIPPED_FF_REMAP";
            if (speaker == null && player == null) return true;
            Player resolvedPlayer = player;
            if (resolvedPlayer == null && speaker != null && speakers.TryGetValue(speaker, out var recP))
                resolvedPlayer = recP.Player;

            bool isLocal = (resolvedPlayer != null && resolvedPlayer.IsYourPlayer) || (speaker != null && IsSpeakerLocal(speaker));
            bool friendly = isLocal || (speaker != null && IsSpeakerFriendly(speaker)) ||
                (resolvedPlayer != null && owner != null && owner.IsFriendlyActor(resolvedPlayer.ProfileId, resolvedPlayer.PlayerBody?.Equipment?.Id.ToString(), resolvedPlayer));
            if (!friendly) return true;

            string pid = resolvedPlayer?.ProfileId;
            if (string.IsNullOrEmpty(pid) && speaker != null && speakers.TryGetValue(speaker, out var rec))
                pid = rec.Profile;

            if (trigger == EPhraseTrigger.OnGrenade)
            {
                Vector3 throwOrigin = resolvedPlayer != null ? resolvedPlayer.Position : (CurrentWorld()?.MainPlayer?.Position ?? Vector3.zero);
                WardrobeVoiceEvents.NotifyFriendlyGrenadeThrown(pid, throwOrigin);
                return true;
            }

            if (trigger == EPhraseTrigger.OnEnemyGrenade)
            {
                Vector3 reactorPos = resolvedPlayer != null ? resolvedPlayer.Position : (CurrentWorld()?.MainPlayer?.Position ?? Vector3.zero);
                if (WardrobeVoiceEvents.IsFriendlyGrenadeReaction(resolvedPlayer, reactorPos, out float fgDist))
                {
                    if (!isLocal && fgDist <= 10.5f && Time.unscaledTime >= nextSquadFriendlyGrenadeDodgeAt)
                    {
                        nextSquadFriendlyGrenadeDodgeAt = Time.unscaledTime + 7.5f;
                        trigger = EPhraseTrigger.GetBack;
                        return true;
                    }
                    skipReason = "SKIPPED_FRIENDLY_GRENADE";
                    return false;
                }
            }

            if (isLocal)
            {
                if (!manualLocalDemandInProgress &&
                    (trigger == EPhraseTrigger.OnSix || trigger == EPhraseTrigger.LeftFlank ||
                     trigger == EPhraseTrigger.RightFlank || trigger == EPhraseTrigger.InTheFront))
                {
                    if (!ValidateAndRemapDirectionalCallout(resolvedPlayer, resolvedPlayer, ref trigger, out skipReason))
                        return false;
                }
                return true;
            }

            if (trigger == EPhraseTrigger.OnSix || trigger == EPhraseTrigger.LeftFlank ||
                trigger == EPhraseTrigger.RightFlank || trigger == EPhraseTrigger.InTheFront)
            {
                Player mainCmdr = CurrentWorld()?.MainPlayer;
                if (!ValidateAndRemapDirectionalCallout(mainCmdr, resolvedPlayer, ref trigger, out skipReason))
                    return false;
            }

            if (trigger == EPhraseTrigger.LowKarmaAttack)
            {
                trigger = EPhraseTrigger.FriendlyFire;
                return WardrobeVoiceEvents.TryClaimEscortFriendlyFireCooldown(pid);
            }
            if (!string.IsNullOrEmpty(pid) && WardrobeVoiceEvents.IsRecentlyHitByLocal(pid))
            {
                if (trigger == EPhraseTrigger.FriendlyFire)
                    return true;
                bool isHitOrTraitor =
                    trigger == EPhraseTrigger.OnBeingHurt || trigger == EPhraseTrigger.HurtLight ||
                    trigger == EPhraseTrigger.HurtMedium || trigger == EPhraseTrigger.OnBeingHurtDissapoinment ||
                    trigger == EPhraseTrigger.OnEnemyShot || trigger == EPhraseTrigger.UnderFire ||
                    trigger == EPhraseTrigger.OnFirstContact || trigger == EPhraseTrigger.OnFight ||
                    trigger == EPhraseTrigger.Toxic || trigger == EPhraseTrigger.Provocation;
                if (isHitOrTraitor)
                {
                    if (WardrobeVoiceEvents.TryClaimEscortFriendlyFireCooldown(pid))
                    {
                        trigger = EPhraseTrigger.FriendlyFire;
                        return true;
                    }
                    return false;
                }
            }
            return true;
        }

        private float UpdateAndReadCommanderSpinDeg(Player main)
        {
            if (main == null) return 0f;
            float now = Time.unscaledTime;
            Vector3 fwd = main.LookDirection;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.001f) return cmdRecentSpinDeg;
            fwd.Normalize();

            if (lastCmdSpinSampleTime < 0f || (now - lastCmdSpinSampleTime) > 1.6f || lastCmdLookFlat.sqrMagnitude < 0.001f)
            {
                lastCmdSpinSampleTime = now;
                lastCmdLookFlat = fwd;
                cmdRecentSpinDeg = 0f;
                return 0f;
            }

            float dt = Mathf.Max(0.0f, now - lastCmdSpinSampleTime);
            float decay = Mathf.Exp(-dt / 0.85f);
            float deltaDeg = Vector3.Angle(lastCmdLookFlat, fwd);
            cmdRecentSpinDeg = cmdRecentSpinDeg * decay + deltaDeg;
            lastCmdLookFlat = fwd;
            lastCmdSpinSampleTime = now;
            return cmdRecentSpinDeg;
        }

        private bool ValidateAndRemapDirectionalCallout(Player mainCmdr, Player speakerActor, ref EPhraseTrigger trigger, out string skipReason)
        {
            skipReason = "SKIPPED_STALE_DIRECTIONAL";
            if (mainCmdr == null) return true;

            float spinDeg = UpdateAndReadCommanderSpinDeg(mainCmdr);

            Vector3 enemyPos = Vector3.zero;
            bool foundLiveThreat = false;
            try
            {
                var bot = speakerActor?.AIData?.BotOwner;
                var ge = bot?.Memory?.GoalEnemy;
                if (ge != null && ge.Person != null && ge.Person.HealthController != null && ge.Person.HealthController.IsAlive &&
                    (ge.IsVisible || (ge.HaveSeen && (Time.time - ge.TimeLastSeen) <= 4.2f)) && ge.Distance <= 56f)
                {
                    enemyPos = ge.CurrPosition;
                    foundLiveThreat = true;
                }
                else if (bot?.EnemiesController?.EnemyInfos != null)
                {
                    float bestD = 56f;
                    foreach (var kv in bot.EnemiesController.EnemyInfos)
                    {
                        var ei = kv.Value;
                        if (ei == null || !ei.IsVisible || ei.Distance > bestD) continue;
                        if (ei.Person == null || ei.Person.HealthController == null || !ei.Person.HealthController.IsAlive) continue;
                        bestD = ei.Distance;
                        enemyPos = ei.CurrPosition;
                        foundLiveThreat = true;
                    }
                }
                else if (Gfl2Ref.Same(speakerActor, mainCmdr))
                {
                    var world = CurrentWorld();
                    if (world?.RegisteredPlayers != null && owner != null)
                    {
                        float bestSq = 48f * 48f;
                        for (int i = 0; i < world.RegisteredPlayers.Count; i++)
                        {
                            var p = Gfl2Cast.As<Player>(world.RegisteredPlayers[i]);
                            if (p == null || Gfl2Ref.Same(p, mainCmdr) || p.HealthController == null || !p.HealthController.IsAlive) continue;
                            if (owner.IsFriendlyActor(p.ProfileId, p.PlayerBody?.Equipment?.Id.ToString(), p)) continue;
                            float sq = (p.Position - mainCmdr.Position).sqrMagnitude;
                            if (sq < bestSq) { bestSq = sq; enemyPos = p.Position; foundLiveThreat = true; }
                        }
                    }
                }
            }
            catch { }

            if (!foundLiveThreat)
                return false;

            if (spinDeg >= 68f)
            {
                trigger = EPhraseTrigger.LocateHostiles;
                return true;
            }

            Vector3 cmdFwd = mainCmdr.LookDirection;
            cmdFwd.y = 0f;
            Vector3 toEnemy = enemyPos - mainCmdr.Position;
            toEnemy.y = 0f;
            float dist = toEnemy.magnitude;
            if (dist < 1.0f || dist > 56f || cmdFwd.sqrMagnitude < 0.001f)
            {
                trigger = EPhraseTrigger.LocateHostiles;
                return true;
            }

            cmdFwd.Normalize();
            Vector3 dir = toEnemy / dist;
            float dot = Vector3.Dot(cmdFwd, dir);
            float crossY = cmdFwd.x * dir.z - cmdFwd.z * dir.x;

            if (dot <= -0.58f && dist <= 40f)
                trigger = EPhraseTrigger.OnSix;
            else if (dot >= 0.55f)
                trigger = EPhraseTrigger.InTheFront;
            else if (crossY > 0.35f)
                trigger = EPhraseTrigger.RightFlank;
            else if (crossY < -0.35f)
                trigger = EPhraseTrigger.LeftFlank;
            else
                trigger = EPhraseTrigger.LocateHostiles;

            return true;
        }

        private bool HasNearbyAliveFriendlyCompanion(Player selfPlayer, float maxRadiusMeters = 34f)
        {
            var world = CurrentWorld();
            var main = world?.MainPlayer;
            if (world == null || main == null) return false;

            Vector3 origin = selfPlayer != null ? selfPlayer.Position : main.Position;
            float maxSq = maxRadiusMeters * maxRadiusMeters;

            if (selfPlayer != null && !Gfl2Ref.Same(selfPlayer, main))
            {
                var mhc = main.HealthController;
                if (mhc != null && mhc.IsAlive && (main.Position - origin).sqrMagnitude <= maxSq)
                    return true;
            }

            var escorts = EchelonRuntime.ActiveMembers;
            for (int i = 0; i < escorts.Count; i++)
            {
                var m = escorts[i];
                if (m == null || !m.IsAlive || m.Player == null || Gfl2Ref.Same(m.Player, selfPlayer))
                    continue;
                if ((m.Player.Position - origin).sqrMagnitude <= maxSq)
                    return true;
            }

            var players = world.RegisteredPlayers;
            if (players != null && owner != null)
            {
                for (int i = 0; i < players.Count; i++)
                {
                    var p = Gfl2Cast.As<Player>(players[i]);
                    if (p == null || Gfl2Ref.Same(p, selfPlayer) || Gfl2Ref.Same(p, main)) continue;
                    if (p.HealthController == null || !p.HealthController.IsAlive) continue;
                    if ((p.Position - origin).sqrMagnitude > maxSq) continue;
                    if (owner.IsFriendlyActor(p.ProfileId, p.PlayerBody?.Equipment?.Id.ToString(), p))
                        return true;
                }
            }
            return false;
        }

        private bool TryInterceptFriendlySoloMutter(BaseSpeaker speaker, Player playerHint, EPhraseTrigger trigger, out string skipOutcome)
        {
            skipOutcome = null;
            if (trigger != EPhraseTrigger.OnMutter && trigger != EPhraseTrigger.MumblePhrase)
                return false;
            if (ExplicitEscortScriptedSay || manualLocalDemandInProgress)
                return false;

            Player sp = playerHint;
            if (sp == null && speaker != null && speakers.TryGetValue(speaker, out var rec))
                sp = rec.Player;
            var world = CurrentWorld();
            var main = world?.MainPlayer;
            if (world == null || Gfl2Cast.Is<HideoutGameWorld>(world) || !Rendering.RaidWorldReady.IsBattleRaid || main == null)
                return false;
            if (sp == null && speaker != null && IsSpeakerLocal(speaker))
                sp = main;

            // Only suppress solo muttering when at least one friendly companion is actually nearby (<= 34m)!
            if (!HasNearbyAliveFriendlyCompanion(sp ?? main, 34f))
                return false;

            bool triggeredDialogue = Gfl2InteractionEngine.Instance != null &&
                                     Gfl2InteractionEngine.Instance.TryTriggerNearbySquadInteraction(world, main, sp);
            skipOutcome = triggeredDialogue ? "REDIRECTED_SQUAD_INTERACTION" : "SKIPPED_MUTTER_NEAR_SQUAD";
            return true;
        }

        private static bool IsDeathTrigger(EPhraseTrigger trigger)
        {
            return trigger == EPhraseTrigger.OnDeath || trigger == EPhraseTrigger.OnAgony;
        }

        private static bool IsNonSpeechTrigger(EPhraseTrigger trigger)
        {
            return trigger == EPhraseTrigger.None || trigger == EPhraseTrigger.PhraseNone || trigger == EPhraseTrigger.OnBreath;
        }

        private bool IsSpeakerDead(BaseSpeaker speaker)
        {
            if (speaker == null || !speakers.TryGetValue(speaker, out var rec)) return false;
            var hc = rec.Player?.HealthController;
            return hc != null && !hc.IsAlive;
        }

        private bool IsSpeakerLocal(BaseSpeaker speaker)
        {
            if (speaker == null) return false;
            var main = CurrentWorld()?.MainPlayer;
            if (main != null && Gfl2Ref.Same(main.Speaker, speaker)) return true;
            if (!speakers.TryGetValue(speaker, out var rec)) return false;
            return rec.Own || (rec.Player != null && rec.Player.IsYourPlayer);
        }

        private bool IsSpeakerFriendly(BaseSpeaker speaker)
        {
            if (speaker == null) return false;
            if (IsSpeakerLocal(speaker)) return true;
            if (!speakers.TryGetValue(speaker, out var rec)) return false;
            if (owner == null) return false;
            return owner.IsEscortActor(rec.Profile, rec.Equipment) || owner.IsFriendlyActor(rec.Profile, rec.Equipment, rec.Player);
        }

        private bool IsSayApprovedSpeaker(BaseSpeaker speaker, float now)
        {
            return speaker != null &&
                   explicitlyApprovedSpeakerUntil.TryGetValue(speaker, out float until) &&
                   now <= until;
        }

        private static bool TryResolveSquadCalloutCategory(EPhraseTrigger trigger, out string category, out float cooldownSec)
        {
            switch (trigger)
            {
                case EPhraseTrigger.OnFight:
                case EPhraseTrigger.OnFirstContact:
                case EPhraseTrigger.OnRepeatedContact:
                case EPhraseTrigger.LeftFlank:
                case EPhraseTrigger.RightFlank:
                case EPhraseTrigger.InTheFront:
                case EPhraseTrigger.SniperPhrase:
                case EPhraseTrigger.Scav:
                    category = "Contact";
                    cooldownSec = 4.8f;
                    return true;
                case EPhraseTrigger.OnEnemyGrenade:
                    category = "GrenadeWarn";
                    cooldownSec = 3.2f;
                    return true;
                case EPhraseTrigger.Silence:
                case EPhraseTrigger.NoisePhrase:
                case EPhraseTrigger.OnEnemyConversation:
                    category = "StealthNoise";
                    cooldownSec = 9.0f;
                    return true;
                case EPhraseTrigger.GetInCover:
                case EPhraseTrigger.GetBack:
                case EPhraseTrigger.CoverMe:
                case EPhraseTrigger.Suppress:
                case EPhraseTrigger.Covering:
                case EPhraseTrigger.Going:
                case EPhraseTrigger.OnPosition:
                case EPhraseTrigger.Regroup:
                case EPhraseTrigger.HoldPosition:
                case EPhraseTrigger.Spreadout:
                    category = "TacticalMove";
                    cooldownSec = 6.0f;
                    return true;
                case EPhraseTrigger.LostVisual:
                case EPhraseTrigger.OnLostVisual:
                case EPhraseTrigger.Clear:
                    category = "LostVisual";
                    cooldownSec = 7.5f;
                    return true;
                case EPhraseTrigger.GoodWork:
                case EPhraseTrigger.OnGoodWork:
                case EPhraseTrigger.BadWork:
                case EPhraseTrigger.EnemyDown:
                case EPhraseTrigger.OnEnemyDown:
                case EPhraseTrigger.ScavDown:
                    category = "Praise";
                    cooldownSec = 3.5f;
                    return true;
                case EPhraseTrigger.OnEnemyShot:
                case EPhraseTrigger.UnderFire:
                    category = "EnemyHit";
                    cooldownSec = 2.6f;
                    return true;
                case EPhraseTrigger.OnWeaponReload:
                    category = "SquadReload";
                    cooldownSec = 3.8f;
                    return true;
                case EPhraseTrigger.OnGrenade:
                    category = "SquadGrenadeThrow";
                    cooldownSec = 2.2f;
                    return true;
                default:
                    category = null;
                    cooldownSec = 0f;
                    return false;
            }
        }

        private static bool IsEphemeralTacticalTrigger(EPhraseTrigger trigger)
        {
            return trigger == EPhraseTrigger.GetInCover || trigger == EPhraseTrigger.GetBack ||
                   trigger == EPhraseTrigger.Covering || trigger == EPhraseTrigger.Going ||
                   trigger == EPhraseTrigger.OnPosition || trigger == EPhraseTrigger.Clear ||
                   trigger == EPhraseTrigger.OnMutter || trigger == EPhraseTrigger.MumblePhrase ||
                   trigger == EPhraseTrigger.Silence || trigger == EPhraseTrigger.NoisePhrase ||
                   trigger == EPhraseTrigger.OnEnemyConversation || trigger == EPhraseTrigger.LostVisual ||
                   trigger == EPhraseTrigger.OnLostVisual || trigger == EPhraseTrigger.CoverMe ||
                   trigger == EPhraseTrigger.Suppress;
        }

        private bool HasQuieterNearbyEscort(BaseSpeaker speaker, float now, float recentWindowSec = 10.0f)
        {
            if (speaker == null || !lastRoutineBarkTime.TryGetValue(speaker, out float myLastT) || (now - myLastT) >= recentWindowSec)
                return false;
            Player myPlayer = null;
            if (speakers.TryGetValue(speaker, out var rec))
                myPlayer = rec.Player;
            var members = EchelonRuntime.ActiveMembers;
            if (members == null || members.Count < 2) return false;
            for (int i = 0; i < members.Count; i++)
            {
                var m = members[i];
                if (m == null || !m.IsAlive || m.IsDowned || m.Player == null || m.Player.Speaker == null) continue;
                var otherSpk = m.Player.Speaker;
                if (Gfl2Ref.Same(otherSpk, speaker)) continue;
                if (myPlayer != null && (m.Player.Position - myPlayer.Position).sqrMagnitude > 28f * 28f) continue;
                if (IsSpeakerActive(otherSpk, out _)) continue;
                if (!lastRoutineBarkTime.TryGetValue(otherSpk, out float otherLastT) || (now - otherLastT) >= recentWindowSec)
                    return true;
            }
            return false;
        }

        private bool TryGateFriendlySquadCallout(BaseSpeaker speaker, EPhraseTrigger trigger, float now, out string skipOutcome)
        {
            skipOutcome = null;
            if (speaker == null || IsSpeakerLocal(speaker) || !IsSpeakerFriendly(speaker))
                return true;
            if (ExplicitEscortScriptedSay || IsSayApprovedSpeaker(speaker, now))
                return true;

            // Prevent 3+ simultaneous friendly chorus for non-urgent routine barks without blocking high-priority combat triggers
            if (!IsUrgentInterrupt(trigger) && !IsHighPriorityFriendlyCombatTrigger(trigger) &&
                CountActiveFriendlySpeakers(speaker, now) >= 2)
            {
                skipOutcome = "SKIPPED_SQUAD_BUSY";
                return false;
            }

            // Soft fair-turn rotation ONLY for low-priority ephemeral barks so one doll never monopolizes squad mic
            if (IsEphemeralTacticalTrigger(trigger) && HasQuieterNearbyEscort(speaker, now, 10.0f))
            {
                skipOutcome = "SKIPPED_FAIR_TURN";
                return false;
            }

            if (trigger == EPhraseTrigger.OnEnemyShot || trigger == EPhraseTrigger.UnderFire)
            {
                if (lastSpeakerEnemyShotTime.TryGetValue(speaker, out float prevShotT) && (now - prevShotT) < 5.5f)
                {
                    skipOutcome = "SKIPPED_KEY_CD";
                    return false;
                }
            }

            if (TryResolveSquadCalloutCategory(trigger, out string cat, out float catCd))
            {
                if (squadCalloutApprovedSpeaker.TryGetValue(cat, out var approvedSpk) &&
                    Gfl2Ref.Same(approvedSpk, speaker) &&
                    squadCalloutApprovedUntil.TryGetValue(cat, out float appUntil) &&
                    now <= appUntil)
                {
                    return true;
                }
                if (squadCalloutCategoryCooldowns.TryGetValue(cat, out float nextAllowed) && now < nextAllowed)
                {
                    skipOutcome = "SKIPPED_SQUAD_CD";
                    return false;
                }
                squadCalloutCategoryCooldowns[cat] = now + catCd;
                squadCalloutApprovedSpeaker[cat] = speaker;
                squadCalloutApprovedUntil[cat] = now + 5.5f;
            }
            return true;
        }

        private bool ShouldThrottleAiRepeat(BaseSpeaker speaker, EPhraseTrigger trigger)
        {
            if (speaker == null || IsSpeakerLocal(speaker) || IsUrgentInterrupt(trigger)) return false;
            if (!IsSpeakerFriendly(speaker)) return false; // Hostile enemies are NEVER throttled!
            float now = Time.unscaledTime;
            if (ExplicitEscortScriptedSay || IsSayApprovedSpeaker(speaker, now)) return false;

            bool isEphemeralTactical = IsEphemeralTacticalTrigger(trigger);
            bool isRoutine = isEphemeralTactical ||
                trigger == EPhraseTrigger.Roger || trigger == EPhraseTrigger.Ready ||
                trigger == EPhraseTrigger.Repeat || trigger == EPhraseTrigger.OnFight;
            if (!isRoutine) return false;

            // Dynamic pool-size repeat cooldown so 1-clip triggers (GetInCover/GetBack/CoverMe/LostVisual) never loop every 16s
            int poolSize = GetTriggerClipCount(speaker, trigger);
            float sameTriggerCd = poolSize == 1 ? 36.0f : (poolSize == 2 ? 22.0f : 14.0f);
            if (lastAiTrigger.TryGetValue(speaker, out var prev) && prev == trigger &&
                lastAiTriggerTime.TryGetValue(speaker, out float prevT) && (now - prevT) < sameTriggerCd)
                return true;

            // Prevent GetInCover / GetBack / CoverMe ping-pong loops on the same doll
            if ((trigger == EPhraseTrigger.GetInCover || trigger == EPhraseTrigger.GetBack || trigger == EPhraseTrigger.CoverMe) &&
                lastTacticalMoveBarkTime.TryGetValue(speaker, out float moveT) && (now - moveT) < 18.0f)
                return true;

            if (lastFriendlyChatterTime.TryGetValue(speaker, out float chatT) && (now - chatT) < 6.0f)
                return true;
            // Drop ephemeral tactical/movement barks when Commander or another escort is already mid-sentence
            if (isEphemeralTactical && (now < nearbyNpcSpeechEndTime - 0.12f || now < localSpeechEndTime - 0.12f))
                return true;
            if ((trigger == EPhraseTrigger.OnMutter || trigger == EPhraseTrigger.MumblePhrase ||
                 trigger == EPhraseTrigger.Covering || trigger == EPhraseTrigger.OnPosition ||
                 trigger == EPhraseTrigger.Clear || trigger == EPhraseTrigger.GetInCover ||
                 trigger == EPhraseTrigger.GetBack) &&
                UnityEngine.Random.value > 0.58f)
                return true;
            return false;
        }

        private static int GetTauntWallMask()
        {
            if (cachedTauntWallMask < 0)
            {
                int m = LayerMask.GetMask("HighPolyWithTerrainCollider", "LowPolyCollider", "Terrain");
                cachedTauntWallMask = m != 0 ? m : ((1 << 11) | (1 << 12) | (1 << 18));
            }
            return cachedTauntWallMask;
        }

        private void RecordLocalPlayerTaunt(Player localPlayer)
        {
            if (localPlayer == null) return;
            float now = Time.unscaledTime;
            if (now - lastPlayerTauntAt > 3.0f)
                tauntReplyCount = 0;
            lastPlayerTauntAt = now;
            lastPlayerTauntPos = localPlayer.Position + Vector3.up * 1.45f;
        }

        // Prevents SAIN's 70m through-wall PlayerTalked broadcast from causing 8+ Scavs across Factory
        // to scream simultaneously on double-F1, while NEVER touching hurt/death/agony/grenade callouts.
        private bool TryGateEnemyTauntReply(Player botPlayer, BaseSpeaker speaker, EPhraseTrigger trigger, out float extraDelay)
        {
            extraDelay = 0f;
            float now = Time.unscaledTime;
            float sinceTaunt = now - lastPlayerTauntAt;
            if (sinceTaunt < 0f || sinceTaunt > 2.35f)
                return true;

            if (speaker != null && approvedTauntReplyUntil.TryGetValue(speaker, out float approvedUntil) && now <= approvedUntil)
                return true;

            bool isPureTauntReply =
                trigger == EPhraseTrigger.Provocation || trigger == EPhraseTrigger.MumblePhrase ||
                trigger == EPhraseTrigger.Mooing || trigger == EPhraseTrigger.Scav ||
                trigger == EPhraseTrigger.OnMutter || trigger == EPhraseTrigger.OnFight ||
                trigger == EPhraseTrigger.Gogogo || trigger == EPhraseTrigger.Toxic;
            bool isFirstContact = trigger == EPhraseTrigger.OnFirstContact;
            if (!isPureTauntReply && !isFirstContact)
                return true;

            Player bp = botPlayer;
            if (bp == null && speaker != null && speakers.TryGetValue(speaker, out var rec))
                bp = rec.Player;
            if (bp == null)
                return true;

            Vector3 botHead = bp.Position + Vector3.up * 1.45f;
            Vector3 diff = botHead - lastPlayerTauntPos;
            float distSq = diff.sqrMagnitude;
            if (distSq > 28f * 28f)
                return isFirstContact ? false : false;

            bool blockedByWall = Physics.Linecast(lastPlayerTauntPos, botHead, GetTauntWallMask(), QueryTriggerInteraction.Ignore);
            if (isFirstContact)
            {
                // Genuine line-of-sight first contact always plays; only suppress through-wall SAIN taunt replies!
                if (!blockedByWall) return true;
                return false;
            }

            if (blockedByWall && (distSq > 14f * 14f || Mathf.Abs(diff.y) > 3.6f))
                return false;

            if (speaker != null && lastEnemyTauntReplyAt.TryGetValue(speaker, out float prevAt) && now - prevAt < 6.0f)
                return false;

            if (tauntReplyCount >= 2)
                return false;

            tauntReplyCount++;
            if (tauntReplyCount == 2)
                extraDelay = UnityEngine.Random.Range(0.55f, 1.10f);

            if (speaker != null)
            {
                lastEnemyTauntReplyAt[speaker] = now;
                approvedTauntReplyUntil[speaker] = now + extraDelay + 2.6f;
            }
            return true;
        }

        private static string ClassifyEnemyChorusCategory(EPhraseTrigger trigger)
        {
            switch (trigger)
            {
                case EPhraseTrigger.OnMutter:
                case EPhraseTrigger.MumblePhrase:
                case EPhraseTrigger.Mooing:
                case EPhraseTrigger.Scav:
                    return "EnemyMutter";

                case EPhraseTrigger.OnEnemyGrenade:
                    return "EnemyGrenade";

                case EPhraseTrigger.OnFriendlyDown:
                    return "EnemyAllyDown";

                case EPhraseTrigger.OnFirstContact:
                case EPhraseTrigger.OnRepeatedContact:
                case EPhraseTrigger.OnFight:
                case EPhraseTrigger.Provocation:
                case EPhraseTrigger.Toxic:
                case EPhraseTrigger.Gogogo:
                case EPhraseTrigger.Suppress:
                case EPhraseTrigger.OnEnemyConversation:
                case EPhraseTrigger.InTheFront:
                case EPhraseTrigger.LeftFlank:
                case EPhraseTrigger.RightFlank:
                case EPhraseTrigger.SniperPhrase:
                case EPhraseTrigger.OnWeaponReload:
                    return "EnemyContact";

                default:
                    return null;
            }
        }

        // Gates hostile AI voices against:
        //   1) Inaudible far-map AI-vs-AI firefights (>105m, well beyond EFT's 65m voice falloff -> saves main-thread Opus decode)
        //   2) SAIN 70m through-wall F1 taunt chorus
        //   3) Simultaneous spatial squad chorus (prevents 2-4 bots in the same squad/voice pack from screaming identical callouts at once),
        //      while NEVER gating individual OnDeath / OnAgony / OnBeingHurt / HurtHeavy / HurtNearDeath reactions!
        private bool TryGateEnemyVoice(
            Player botPlayer,
            BaseSpeaker speaker,
            VoiceDisposition disp,
            EPhraseTrigger trigger,
            bool canDelay,
            ref float delay,
            out string skipOutcome)
        {
            skipOutcome = null;
            Player bp = botPlayer;
            if (bp == null && speaker != null && speakers.TryGetValue(speaker, out var rec))
                bp = rec.Player;

            var world = CurrentWorld();
            var main = world?.MainPlayer;
            if (main != null && bp != null)
            {
                float distSqr = (bp.Position - main.Position).sqrMagnitude;
                if (distSqr > 105f * 105f)
                {
                    skipOutcome = "SKIPPED_INAUDIBLE_DIST";
                    return false;
                }
            }

            if (!TryGateEnemyTauntReply(bp, speaker, trigger, out float tauntExtraDelay))
            {
                skipOutcome = "SKIPPED_TAUNT_CHORUS";
                return false;
            }
            if (tauntExtraDelay > 0.01f && canDelay)
            {
                delay += tauntExtraDelay;
                if (speaker != null)
                    approvedTauntReplyUntil[speaker] = Time.unscaledTime + delay + 2.6f;
            }

            string cat = ClassifyEnemyChorusCategory(trigger);
            if (cat == null || bp == null)
                return true;

            float now = Time.unscaledTime;
            for (int i = enemySpatialEvents.Count - 1; i >= 0; i--)
            {
                if (now - enemySpatialEvents[i].Time > 9.0f)
                    enemySpatialEvents.RemoveAt(i);
            }

            // Re-entry pass for a speaker whose delayedPlayer.Say already claimed its spatial slot!
            if (!canDelay && speaker != null)
            {
                for (int i = enemySpatialEvents.Count - 1; i >= 0; i--)
                {
                    var ev = enemySpatialEvents[i];
                    if (Gfl2Ref.Same(ev.Speaker, speaker) && ev.Category == cat && Mathf.Abs(now - ev.Time) <= 2.5f)
                        return true;
                }
            }

            Vector3 pos = bp.Position;
            string vKey = disp.VoiceKey ?? "";

            if (cat == "EnemyMutter")
            {
                for (int i = 0; i < enemySpatialEvents.Count; i++)
                {
                    var ev = enemySpatialEvents[i];
                    if (ev.Category != "EnemyMutter") continue;
                    if (now - ev.Time < 8.0f && (ev.Position - pos).sqrMagnitude <= 36f * 36f)
                    {
                        skipOutcome = "SKIPPED_ENEMY_CHORUS";
                        return false;
                    }
                }
            }
            else if (cat == "EnemyGrenade")
            {
                int nearbyCount = 0;
                for (int i = 0; i < enemySpatialEvents.Count; i++)
                {
                    var ev = enemySpatialEvents[i];
                    if (ev.Category != "EnemyGrenade") continue;
                    float dt = now - ev.Time;
                    if (dt < 3.4f && (ev.Position - pos).sqrMagnitude <= 32f * 32f)
                    {
                        if (!string.IsNullOrEmpty(vKey) && string.Equals(ev.VoiceKey, vKey, StringComparison.Ordinal))
                        {
                            skipOutcome = "SKIPPED_ENEMY_CHORUS";
                            return false;
                        }
                        nearbyCount++;
                    }
                }
                if (nearbyCount >= 2 || (nearbyCount == 1 && !canDelay))
                {
                    skipOutcome = "SKIPPED_ENEMY_CHORUS";
                    return false;
                }
                if (nearbyCount == 1 && canDelay)
                    delay += UnityEngine.Random.Range(0.58f, 1.05f);
            }
            else if (cat == "EnemyAllyDown")
            {
                for (int i = 0; i < enemySpatialEvents.Count; i++)
                {
                    var ev = enemySpatialEvents[i];
                    if (ev.Category != "EnemyAllyDown") continue;
                    if (now - ev.Time < 3.8f && (ev.Position - pos).sqrMagnitude <= 32f * 32f)
                    {
                        skipOutcome = "SKIPPED_ENEMY_CHORUS";
                        return false;
                    }
                }
            }
            else if (cat == "EnemyContact")
            {
                int nearbyRecent = 0;
                bool veryRecent = false;
                for (int i = 0; i < enemySpatialEvents.Count; i++)
                {
                    var ev = enemySpatialEvents[i];
                    if (ev.Category != "EnemyContact") continue;
                    if (Gfl2Ref.Same(ev.Speaker, speaker)) continue;
                    float dt = now - ev.Time;
                    if (dt < 3.0f && (ev.Position - pos).sqrMagnitude <= 30f * 30f)
                    {
                        if (!string.IsNullOrEmpty(vKey) && string.Equals(ev.VoiceKey, vKey, StringComparison.Ordinal))
                        {
                            skipOutcome = "SKIPPED_ENEMY_CHORUS";
                            return false;
                        }
                        if ((ev.Position - pos).sqrMagnitude <= 26f * 26f && dt < 2.5f)
                        {
                            nearbyRecent++;
                            if (dt < 1.20f) veryRecent = true;
                        }
                    }
                }
                if (nearbyRecent >= 2 || (veryRecent && !canDelay))
                {
                    skipOutcome = "SKIPPED_ENEMY_CHORUS";
                    return false;
                }
                if (veryRecent && canDelay)
                    delay += UnityEngine.Random.Range(0.62f, 1.18f);
            }

            enemySpatialEvents.Add(new EnemySpatialVoiceEvent
            {
                Category = cat,
                VoiceKey = vKey,
                Position = pos,
                Time = now + (canDelay ? delay : 0f),
                Speaker = speaker
            });
            return true;
        }

        private VoiceDisposition ResolveVoiceDisposition(BaseSpeaker speaker, Player playerHint, WardrobeChoice choice)
        {
            if (choice?.Character == null)
                return new VoiceDisposition { Mode = VoiceRouteMode.NativePassThrough };
            string cid = choice.Character.id ?? "";
            string sid = choice.Skin?.id ?? "";
            bool inRaid = CurrentWorld() != null;
            bool isLocal = (playerHint != null && playerHint.IsYourPlayer) || (speaker != null && IsSpeakerLocal(speaker));
            bool isFriendly = isLocal;
            if (!isFriendly && inRaid)
            {
                isFriendly = (speaker != null && IsSpeakerFriendly(speaker)) ||
                    (playerHint != null && owner != null && owner.IsFriendlyActor(playerHint.ProfileId, playerHint.PlayerBody?.Equipment?.Id.ToString(), playerHint));
            }

            // Shared playable outfits used by enemy Bosses/Ghosts: switch to dedicated enemy boss packs ONLY for hostile AI!
            if (inRaid && !isLocal && !isFriendly)
            {
                if (cid == "gfl2.voymastina.cn29186")
                    return new VoiceDisposition { Mode = VoiceRouteMode.CustomVoicePack, VoiceKey = "gfl2.enemy.voymastina", IsEnemyPack = true };
                if (cid == "gfl2.alva.cn29186")
                    return new VoiceDisposition { Mode = VoiceRouteMode.CustomVoicePack, VoiceKey = "gfl2.enemy.alva", IsEnemyPack = true };
                if (cid == "gfl2.mosinnagant.cn29186")
                    return new VoiceDisposition { Mode = VoiceRouteMode.CustomVoicePack, VoiceKey = "gfl2.enemy.mosinnagant", IsEnemyPack = true };
                if (cid == "gfl2.ots14.cn29186" && sid == "skin1107402")
                    return new VoiceDisposition { Mode = VoiceRouteMode.CustomVoicePack, VoiceKey = "gfl2.enemy.enemy_groza", IsEnemyPack = true };
            }
            if (!cid.StartsWith("gfl2.enemy.", StringComparison.Ordinal))
                return new VoiceDisposition { Mode = VoiceRouteMode.CustomVoicePack, VoiceKey = cid, IsEnemyPack = false };

            switch (cid)
            {
                // 1) Native Russian male gang & deferred special roles -> 100% vanilla EFT pass-through
                case "gfl2.enemy.varjager_bosses":
                case "gfl2.enemy.varjager_guards":
                case "gfl2.enemy.hammer_thorn":
                case "gfl2.enemy.mascot_lumi":
                case "gfl2.enemy.mascot_greenmew":
                    return new VoiceDisposition { Mode = VoiceRouteMode.NativePassThrough };

                // 2) Silent Cultist / Zryachiy roles -> strict silence
                case "gfl2.enemy.plds_niter":
                case "gfl2.enemy.plds_ateraxis":
                case "gfl2.enemy.plds_iris":
                case "gfl2.enemy.plds_nyto":
                    return new VoiceDisposition { Mode = VoiceRouteMode.SilentGuard };

                // 3) Armored Male PMCs, Raiders & Rogues -> native EFT male voice + real-time physical helmet DSP
                case "gfl2.enemy.manni_squad":
                    return new VoiceDisposition
                    {
                        Mode = sid.StartsWith("rogue_", StringComparison.OrdinalIgnoreCase) ? VoiceRouteMode.NativeHelmetB5 : VoiceRouteMode.NativeHelmetB3
                    };
                case "gfl2.enemy.bear_mks":
                case "gfl2.enemy.raider_survey":
                    return new VoiceDisposition { Mode = VoiceRouteMode.NativeHelmetB3 };

                // 4) Skin-disambiguated & HOC Fem-Scav custom enemy voice packs
                case "gfl2.enemy.blackdiv_squad":
                    return new VoiceDisposition
                    {
                        Mode = VoiceRouteMode.CustomVoicePack,
                        VoiceKey = sid == "lightning" ? "gfl2.enemy.blackdivboss" : ((sid == "n1" || sid == "n3") ? "gfl2.enemy.blackdiv_heavy" : "gfl2.enemy.blackdiv_agile"),
                        IsEnemyPack = true
                    };
                case "gfl2.enemy.untar_jle":
                    return new VoiceDisposition
                    {
                        Mode = VoiceRouteMode.CustomVoicePack,
                        VoiceKey = sid == "pulse" ? "gfl2.enemy.untar_officer" : "gfl2.enemy.untar_puppet",
                        IsEnemyPack = true
                    };
                case "gfl2.enemy.pmd_police":
                    return new VoiceDisposition
                    {
                        Mode = VoiceRouteMode.CustomVoicePack,
                        VoiceKey = sid == "annihilate999" ? "gfl2.enemy.annihilate999" : "gfl2.enemy.security307",
                        IsEnemyPack = true
                    };
                case "gfl2.enemy.jf_giants":
                    return new VoiceDisposition
                    {
                        Mode = VoiceRouteMode.CustomVoicePack,
                        VoiceKey = sid == "steropes" ? "gfl2.enemy.giants_sniper" : "gfl2.enemy.giants_assault",
                        IsEnemyPack = true
                    };
                case "gfl2.enemy.aegis_smugglers":
                    return new VoiceDisposition { Mode = VoiceRouteMode.CustomVoicePack, VoiceKey = "gfl2.enemy.aegis_standard", IsEnemyPack = true };
                case "gfl2.enemy.aegis_bloodhounds":
                    return new VoiceDisposition { Mode = VoiceRouteMode.CustomVoicePack, VoiceKey = "gfl2.enemy.aegis_swap", IsEnemyPack = true };
                case "gfl2.enemy.infected_prisoners":
                    return new VoiceDisposition
                    {
                        Mode = VoiceRouteMode.CustomVoicePack,
                        VoiceKey = sid.StartsWith("u015", StringComparison.OrdinalIgnoreCase) ? "gfl2.enemy.prisoners_fast" : "gfl2.enemy.prisoners_medium",
                        IsEnemyPack = true
                    };
                case "gfl2.enemy.hoc_agl01":
                    return new VoiceDisposition { Mode = VoiceRouteMode.CustomVoicePack, VoiceKey = "gfl2.enemy.scav_1", IsEnemyPack = true };
                case "gfl2.enemy.hoc_atg01":
                    return new VoiceDisposition { Mode = VoiceRouteMode.CustomVoicePack, VoiceKey = "gfl2.enemy.scav_2", IsEnemyPack = true };
                case "gfl2.enemy.hoc_fac01":
                    return new VoiceDisposition { Mode = VoiceRouteMode.CustomVoicePack, VoiceKey = "gfl2.enemy.scav_3", IsEnemyPack = true };
                case "gfl2.enemy.hoc_mtr01":
                    return new VoiceDisposition { Mode = VoiceRouteMode.CustomVoicePack, VoiceKey = "gfl2.enemy.scav_4", IsEnemyPack = true };
                case "gfl2.enemy.hoc_ecm01":
                case "gfl2.enemy.hoc_uav01":
                    return new VoiceDisposition { Mode = VoiceRouteMode.CustomVoicePack, VoiceKey = "gfl2.enemy.scav_5", IsEnemyPack = true };
                case "gfl2.enemy.hoc_rpg01":
                    return new VoiceDisposition { Mode = VoiceRouteMode.CustomVoicePack, VoiceKey = "gfl2.enemy.scav_6", IsEnemyPack = true };
                default:
                    return new VoiceDisposition { Mode = VoiceRouteMode.CustomVoicePack, VoiceKey = cid, IsEnemyPack = true };
            }
        }

        // Without the implementation, the compiler omits all calls and their arguments in the demo.
        partial void LogTelemetry(
            BaseSpeaker speaker,
            Player playerHint,
            WardrobeChoice choice,
            VoiceDisposition disp,
            string source,
            string rawTrigger,
            string effectiveTrigger,
            string outcome,
            string clipFile = "",
            float durationSec = 0f,
            string subtitleStatus = "",
            string context = "",
            bool forceFlush = false);


        internal bool HasTriggerClip(Player player, string triggerKey)
        {
            if (player == null || string.IsNullOrEmpty(triggerKey)) return false;
            var choice = SpeakerChoice(player.Speaker) ?? owner?.AudioChoice(player);
            if (choice?.Character == null) return false;
            var disp = ResolveVoiceDisposition(player.Speaker, player, choice);
            if (disp.Mode != VoiceRouteMode.CustomVoicePack)
                return disp.Mode != VoiceRouteMode.SilentGuard && Enum.TryParse(triggerKey, out EPhraseTrigger _);
            return sourcePhrases.TryGetValue(disp.VoiceKey + "/JP", out var phrases) &&
                   phrases.TryGetValue(triggerKey, out var ph) && ph?.files != null && ph.files.Any(HasAudioFile);
        }

        internal bool TryPlayLocalAutoCustom(Player player, string gateKey, string clipKey, float cooldownSec, float probability, bool urgent = false, bool bypassUrgentCooldown = false)
        {
            if (player == null || !player.IsYourPlayer || player.Speaker == null || string.IsNullOrEmpty(clipKey)) return false;
            var choice = SpeakerChoice(player.Speaker) ?? owner?.AudioChoice(player);
            var disp = ResolveVoiceDisposition(player.Speaker, player, choice);
            var hc = player.HealthController;
            if (hc != null && !hc.IsAlive)
            {
                LogTelemetry(player.Speaker, player, choice, disp, "Mod.VoiceEvent", gateKey, clipKey, "SKIPPED_DEAD");
                return false;
            }
            bool isKillMilestone = IsKillOrMilestoneKey(clipKey);
            bool canPreempt = urgent || (isKillMilestone && CanPreemptLowPrioritySpeech(player.Speaker, 0.45f));
            if (!canPreempt && IsSpeakerActive(player.Speaker, out float rem))
            {
                LogTelemetry(player.Speaker, player, choice, disp, "Mod.VoiceEvent", gateKey, clipKey, "SKIPPED_BUSY", context: "rem=" + rem.ToString("F1") + "s");
                return false;
            }
            float now = Time.unscaledTime;
            if (urgent)
            {
                if (!bypassUrgentCooldown && now < nextLocalUrgentVoiceTime)
                {
                    LogTelemetry(player.Speaker, player, choice, disp, "Mod.VoiceEvent", gateKey, clipKey, "SKIPPED_URGENT_CD");
                    return false;
                }
            }
            else if (isKillMilestone)
            {
                if (now < nextLocalHardVoiceTime)
                {
                    LogTelemetry(player.Speaker, player, choice, disp, "Mod.VoiceEvent", gateKey, clipKey, "SKIPPED_GLOBAL_CD");
                    return false;
                }
            }
            else
            {
                if (now < nextLocalAutoVoiceTime)
                {
                    LogTelemetry(player.Speaker, player, choice, disp, "Mod.VoiceEvent", gateKey, clipKey, "SKIPPED_GLOBAL_CD");
                    return false;
                }
            }
            if (!bypassUrgentCooldown && localTriggerCooldowns.TryGetValue(gateKey, out float allowAt) && now < allowAt)
            {
                LogTelemetry(player.Speaker, player, choice, disp, "Mod.VoiceEvent", gateKey, clipKey, "SKIPPED_KEY_CD", context: "left=" + (allowAt - now).ToString("F1") + "s");
                return false;
            }
            if (probability < 0.999f && UnityEngine.Random.value > probability)
            {
                // Avoid long 6s lockouts on RNG miss; keep only a brief micro-burst guard so protagonist actions stay responsive
                float failGuard = IsLightFlinchOrAmbientKey(clipKey) ? 0.85f : 0.60f;
                localTriggerCooldowns[gateKey] = now + failGuard;
                LogTelemetry(player.Speaker, player, choice, disp, "Mod.VoiceEvent", gateKey, clipKey, "SKIPPED_PROB", context: "p=" + probability.ToString("F2"));
                return false;
            }
            if (!PlayCustomTrigger(player, clipKey, urgent))
            {
                LogTelemetry(player.Speaker, player, choice, disp, "Mod.VoiceEvent", gateKey, clipKey, "SKIPPED_PLAY_FAILED");
                return false;
            }
            localTriggerCooldowns[gateKey] = now + cooldownSec;
            nextLocalUrgentVoiceTime = now + 0.9f;
            if (IsLightFlinchOrAmbientKey(clipKey))
            {
                nextLocalAutoVoiceTime = Mathf.Max(nextLocalAutoVoiceTime, now + 1.8f);
                if (player.Speaker != null && (clipKey == "OnBeingHurt" || clipKey == "HurtLight"))
                    lastSpeakerLightHurtTime[player.Speaker] = now;
            }
            else
            {
                nextLocalHardVoiceTime = Mathf.Max(nextLocalHardVoiceTime, now + 3.2f);
                nextLocalAutoVoiceTime = Mathf.Max(nextLocalAutoVoiceTime, now + (urgent ? 2.8f : 5.2f));
            }
            lastLocalVoiceActivityTime = now;
            return true;
        }

        internal bool TryGateLocalAutoVoice(Player player, string key, float cooldownSec, float probability, bool urgent = false)
        {
            if (player == null || !player.IsYourPlayer || player.Speaker == null) return false;
            var choice = SpeakerChoice(player.Speaker) ?? owner?.AudioChoice(player);
            var disp = ResolveVoiceDisposition(player.Speaker, player, choice);
            var hc = player.HealthController;
            if (hc != null && !hc.IsAlive) return false;
            bool isKillMilestone = IsKillOrMilestoneKey(key);
            bool canPreempt = urgent || (isKillMilestone && CanPreemptLowPrioritySpeech(player.Speaker, 0.45f));
            if (!canPreempt && IsSpeakerActive(player.Speaker, out _))
            {
                LogTelemetry(player.Speaker, player, choice, disp, "EFT.SayAuto", key, key, "SKIPPED_BUSY");
                return false;
            }
            float now = Time.unscaledTime;
            if (urgent)
            {
                if (now < nextLocalUrgentVoiceTime)
                {
                    LogTelemetry(player.Speaker, player, choice, disp, "EFT.SayAuto", key, key, "SKIPPED_URGENT_CD");
                    return false;
                }
            }
            else if (isKillMilestone)
            {
                if (now < nextLocalHardVoiceTime)
                {
                    LogTelemetry(player.Speaker, player, choice, disp, "EFT.SayAuto", key, key, "SKIPPED_GLOBAL_CD");
                    return false;
                }
            }
            else
            {
                if (now < nextLocalAutoVoiceTime)
                {
                    LogTelemetry(player.Speaker, player, choice, disp, "EFT.SayAuto", key, key, "SKIPPED_GLOBAL_CD");
                    return false;
                }
            }
            if (localTriggerCooldowns.TryGetValue(key, out float allowAt) && now < allowAt)
            {
                LogTelemetry(player.Speaker, player, choice, disp, "EFT.SayAuto", key, key, "SKIPPED_KEY_CD");
                return false;
            }
            if (probability < 0.999f && UnityEngine.Random.value > probability)
            {
                // Keep only a brief anti-burst guard on RNG miss instead of a 6s lockout
                float failGuard = IsLightFlinchOrAmbientKey(key) ? 0.85f : 0.60f;
                localTriggerCooldowns[key] = now + failGuard;
                LogTelemetry(player.Speaker, player, choice, disp, "EFT.SayAuto", key, key, "SKIPPED_PROB");
                return false;
            }
            localTriggerCooldowns[key] = now + cooldownSec;
            nextLocalUrgentVoiceTime = now + 0.9f;
            if (IsLightFlinchOrAmbientKey(key))
            {
                nextLocalAutoVoiceTime = Mathf.Max(nextLocalAutoVoiceTime, now + 1.8f);
            }
            else
            {
                nextLocalHardVoiceTime = Mathf.Max(nextLocalHardVoiceTime, now + 3.2f);
                nextLocalAutoVoiceTime = Mathf.Max(nextLocalAutoVoiceTime, now + (urgent ? 2.8f : 5.2f));
            }
            lastLocalVoiceActivityTime = now;
            return true;
        }

        private static bool BeginSpeakerPlay(BaseSpeaker __instance, ref EPhraseTrigger trigger, ref TagBank __result, out SpeakerPlayState __state)
        {
            __state = new SpeakerPlayState
            {
                TriggerOverride = activeTriggerOverride,
                CustomKeyOverride = customTriggerKeyOverride,
                ExactClipOverride = exactRelativeClipOverride,
                ExactLabelOverride = exactTriggerLabelOverride,
                CallSource = activeCallSource,
                PrevVoiceSpeaker = activeVoiceSpeaker,
                PrevVoiceTrigger = activeVoiceTrigger,
            };
            activeTriggerOverride = null;
            activeVoiceSpeaker = __instance;
            activeVoiceTrigger = trigger;
            if (string.IsNullOrEmpty(activeCallSource)) activeCallSource = "EFT.Play";

            try
            {
                bool hasCustomKey = !string.IsNullOrEmpty(customTriggerKeyOverride);
                var self = active;
                if (self == null || __instance?.PhrasesBanks == null) return true;
                var choice = self.SpeakerChoice(__instance);
                if (choice == null) return true;
                var disp = self.ResolveVoiceDisposition(__instance, null, choice);
                if (disp.Mode == VoiceRouteMode.SilentGuard)
                {
                    self.LogTelemetry(__instance, null, choice, disp, "EFT.Play", trigger.ToString(), trigger.ToString(), "BLOCKED_SILENT");
                    __result = null;
                    return false;
                }
                if (disp.Mode != VoiceRouteMode.CustomVoicePack) return true;

                bool isFriendlySide = self.IsSpeakerFriendly(__instance);

                // CRITICAL: For hostile enemies, preserve 100% vanilla EFT trigger logic!
                // Never suppress enemy OnBeingHurt / OnAgony / OnDeath / combat triggers with friendly busy/dead gates!
                if (isFriendlySide)
                {
                    if (self.IsSpeakerDead(__instance))
                    {
                        if (!IsDeathTrigger(trigger) || self.deadLinePlayed.Contains(__instance))
                        {
                            self.LogTelemetry(__instance, null, choice, disp, "EFT.Play", trigger.ToString(), trigger.ToString(), "SKIPPED_DEAD");
                            __result = null;
                            return false;
                        }
                    }
                    if (!hasCustomKey && IsNonSpeechTrigger(trigger)) return true;
                    if (!hasCustomKey && self.IsSpeakerLocal(__instance) && trigger == EPhraseTrigger.OnBeingHurt && WardrobeVoiceEvents.IsLocalApplyDamageActive)
                    {
                        self.LogTelemetry(__instance, null, choice, disp, "EFT.Play", trigger.ToString(), trigger.ToString(), "DEFERRED_APPLY_DAMAGE");
                        __result = null;
                        return false;
                    }
                    if (!hasCustomKey && string.IsNullOrEmpty(exactRelativeClipOverride) &&
                        self.TryInterceptFriendlySoloMutter(__instance, null, trigger, out string mutterSkipPlay))
                    {
                        self.LogTelemetry(__instance, null, choice, disp, "EFT.Play", trigger.ToString(), trigger.ToString(), mutterSkipPlay);
                        __result = null;
                        return false;
                    }
                    if (!hasCustomKey && !self.TryRemapFriendlyReaction(__instance, null, ref trigger, out string ffSkipPlay))
                    {
                        self.LogTelemetry(__instance, null, choice, disp, "EFT.Play", trigger.ToString(), trigger.ToString(), ffSkipPlay);
                        __result = null;
                        return false;
                    }
                    if (!hasCustomKey)
                    {
                        string remappedCustom = null;
                        self.TryRemapInjurySeverity(__instance, null, ref trigger, ref remappedCustom);
                        if (!string.IsNullOrEmpty(remappedCustom))
                        {
                            customTriggerKeyOverride = remappedCustom;
                            hasCustomKey = true;
                        }
                    }
                    string effPlayKey = hasCustomKey ? customTriggerKeyOverride : trigger.ToString();
                    float nowSpk = Time.unscaledTime;
                    if (self.ShouldBlockDuplicateSevereHurt(__instance, effPlayKey, nowSpk))
                    {
                        self.LogTelemetry(__instance, null, choice, disp, activeCallSource, trigger.ToString(), effPlayKey, "SKIPPED_SEVERE_HURT_CD");
                        __result = null;
                        return false;
                    }
                    if (!hasCustomKey && (trigger == EPhraseTrigger.OnBeingHurt || trigger == EPhraseTrigger.HurtLight || trigger == EPhraseTrigger.HurtMedium))
                    {
                        if (self.lastSpeakerLightHurtTime.TryGetValue(__instance, out float prevHurtT) && (nowSpk - prevHurtT) < 3.8f)
                        {
                            self.LogTelemetry(__instance, null, choice, disp, "EFT.Play", trigger.ToString(), trigger.ToString(), "SKIPPED_HURT_CD");
                            __result = null;
                            return false;
                        }
                        self.lastSpeakerLightHurtTime[__instance] = nowSpk;
                    }
                    if (!hasCustomKey && self.ShouldThrottleAiRepeat(__instance, trigger))
                    {
                        self.LogTelemetry(__instance, null, choice, disp, "EFT.Play", trigger.ToString(), trigger.ToString(), "SKIPPED_THROTTLE");
                        __result = null;
                        return false;
                    }
                    // Check speaker busy BEFORE claiming shared squad callout cooldown so a busy doll never wastes the squad token!
                    if (!hasCustomKey && self.IsSpeakerActive(__instance, out _))
                    {
                        if (!IsUrgentInterrupt(trigger))
                        {
                            bool allowManualOverride = (manualLocalDemandInProgress || ExplicitEscortScriptedSay || self.IsSayApprovedSpeaker(__instance, nowSpk)) &&
                                                       self.GetSpeakerElapsed(__instance) >= 0.65f;
                            bool allowTacticalPreempt =
                                (trigger == EPhraseTrigger.OnEnemyDown || trigger == EPhraseTrigger.EnemyDown ||
                                 trigger == EPhraseTrigger.ScavDown || trigger == EPhraseTrigger.FollowMe ||
                                 trigger == EPhraseTrigger.Ready || trigger == EPhraseTrigger.HoldFire ||
                                 trigger == EPhraseTrigger.Clear || trigger == EPhraseTrigger.OnGrenade ||
                                 trigger == EPhraseTrigger.OnWeaponReload) &&
                                self.CanPreemptLowPrioritySpeech(__instance, 0.35f);
                            if (!allowManualOverride && !allowTacticalPreempt)
                            {
                                self.LogTelemetry(__instance, null, choice, disp, "EFT.Play", trigger.ToString(), trigger.ToString(), "SKIPPED_BUSY");
                                __result = null;
                                return false;
                            }
                        }
                        // Cleanly stop active AudioSource before urgent/preempt clip plays so same actor never double-speaks
                        self.StopSpeakerSpeech(__instance);
                    }
                    if (!hasCustomKey && !self.IsSpeakerLocal(__instance) &&
                        !self.TryGateFriendlySquadCallout(__instance, trigger, nowSpk, out string squadSkipPlay))
                    {
                        self.LogTelemetry(__instance, null, choice, disp, "EFT.Play", trigger.ToString(), trigger.ToString(), squadSkipPlay);
                        __result = null;
                        return false;
                    }
                }
                else
                {
                    if (!hasCustomKey && IsNonSpeechTrigger(trigger)) return true;
                    float dummyDelay = 0f;
                    if (!hasCustomKey && !self.TryGateEnemyVoice(null, __instance, disp, trigger, false, ref dummyDelay, out string enemySkipPlay))
                    {
                        self.LogTelemetry(__instance, null, choice, disp, "EFT.Play", trigger.ToString(), trigger.ToString(), enemySkipPlay);
                        __result = null;
                        return false;
                    }
                }

                if (__instance.PhrasesBanks.TryGetValue(trigger, out var bank) && bank?.Clips != null && bank.Clips.Length > 0)
                {
                    activeVoiceSpeaker = __instance;
                    activeVoiceTrigger = trigger;
                    return true;
                }
                EPhraseTrigger? fallbackKey = null;
                foreach (var kv in __instance.PhrasesBanks)
                {
                    if (kv.Value?.Clips != null && kv.Value.Clips.Length > 0)
                    {
                        if (fallbackKey == null) fallbackKey = kv.Key;
                        if (kv.Value.ChainEvent == null || kv.Value.ChainEvent.Probability <= 0)
                        {
                            fallbackKey = kv.Key;
                            break;
                        }
                    }
                }
                if (fallbackKey.HasValue)
                {
                    activeTriggerOverride = trigger;
                    trigger = fallbackKey.Value;
                }
                activeVoiceSpeaker = __instance;
                activeVoiceTrigger = trigger;
            }
            catch (Exception e) { active?.Failure("BeginSpeakerPlay", e); }
            return true;
        }

        private static void BeginSpeakerPlayExternal(BaseSpeaker __instance, EPhraseTrigger trigger, out SpeakerPlayState __state)
        {
            __state = new SpeakerPlayState
            {
                TriggerOverride = activeTriggerOverride,
                CustomKeyOverride = customTriggerKeyOverride,
                ExactClipOverride = exactRelativeClipOverride,
                ExactLabelOverride = exactTriggerLabelOverride,
                CallSource = activeCallSource,
                PrevVoiceSpeaker = activeVoiceSpeaker,
                PrevVoiceTrigger = activeVoiceTrigger,
            };
            activeVoiceSpeaker = __instance;
            activeVoiceTrigger = trigger;
        }

        private static void AfterTagBankMatch(ref TaggedClip __result)
        {
            var spk = activeVoiceSpeaker;
            if (spk == null) return;
            var trig = activeVoiceTrigger;
            activeVoiceSpeaker = null;
            __result = MapVoice(__result, spk, trig);
        }

        private static void BeginSpeakerTryGetTaggedClip(BaseSpeaker __instance, EPhraseTrigger trigger, out SpeakerPlayState __state)
        {
            __state = new SpeakerPlayState
            {
                TriggerOverride = activeTriggerOverride,
                CustomKeyOverride = customTriggerKeyOverride,
                ExactClipOverride = exactRelativeClipOverride,
                ExactLabelOverride = exactTriggerLabelOverride,
                CallSource = activeCallSource,
                PrevVoiceSpeaker = activeVoiceSpeaker,
                PrevVoiceTrigger = activeVoiceTrigger,
            };
            activeTriggerOverride = null;
            activeVoiceSpeaker = __instance;
            activeVoiceTrigger = trigger;
            if (string.IsNullOrEmpty(activeCallSource)) activeCallSource = "EFT.TryGetTaggedClip";
        }

        private static void AfterSpeakerTryGetTaggedClip(BaseSpeaker __instance, EPhraseTrigger trigger, ref TaggedClip __result)
        {
            // Only map here if AfterTagBankMatch did not already consume activeVoiceSpeaker (e.g. IL2CPP-inlined Match).
            if (__result == null || activeVoiceSpeaker == null) return;
            activeVoiceSpeaker = null;
            __result = MapVoice(__result, __instance, trigger);
        }

        private static void BeforeLoopedSpeechPlay(Player player)
        {
            try { if (player != null) active?.Track(player); } catch { }
        }

        private static bool BeginPlayerFrostbiteEffect(Player __instance, out FrostbitePlayState __state)
        {
            __state = new FrostbitePlayState
            {
                PrevVoiceSpeaker = activeVoiceSpeaker,
                PrevVoiceTrigger = activeVoiceTrigger,
                PrevFrostbite = activeFrostbitePhysiological,
            };
            try
            {
                if (!Rendering.RaidWorldReady.IsBattleRaid) return true;
                var self = active;
                if (self == null || __instance == null) return true;
                self.Track(__instance);
                var speaker = __instance.Speaker;
                var choice = self.SpeakerChoice(speaker) ?? self.owner?.AudioChoice(__instance);
                if (choice == null) return true;
                var disp = self.ResolveVoiceDisposition(speaker, __instance, choice);
                if (disp.Mode == VoiceRouteMode.NativePassThrough ||
                    disp.Mode == VoiceRouteMode.NativeHelmetB3 ||
                    disp.Mode == VoiceRouteMode.NativeHelmetB5)
                    return true;
                if (disp.Mode == VoiceRouteMode.SilentGuard)
                {
                    self.LogTelemetry(speaker, __instance, choice, disp, "EFT.Frostbite", "Frozen", "FrozenShiver", "BLOCKED_SILENT");
                    return false;
                }
                // CustomVoicePack: never allow raw vanilla male shivering (freeze_breath / freeze_teeth) to play,
                // even if IL2CPP inlines TagBank.Match or plays BetterAudio directly without BaseSpeaker!
                if (self.sourcePhrases.TryGetValue(disp.VoiceKey + "/JP", out var shPhrases) &&
                    shPhrases.TryGetValue("FrozenShiver", out var shPh) &&
                    shPh?.files != null && shPh.files.Length > 0)
                {
                    self.PlayCustomTrigger(__instance, "FrozenShiver", urgent: false);
                }
                else
                {
                    self.LogTelemetry(speaker, __instance, choice, disp, "EFT.Frostbite", "Frozen", "FrozenShiver", "SKIPPED_NO_FROZEN_SHIVER");
                }
                return false;
            }
            catch { return true; }
        }

        private static bool BeginRunddansFrostbiteEffect(out FrostbitePlayState __state)
        {
            __state = new FrostbitePlayState
            {
                PrevVoiceSpeaker = activeVoiceSpeaker,
                PrevVoiceTrigger = activeVoiceTrigger,
                PrevFrostbite = activeFrostbitePhysiological,
            };
            try
            {
                if (!Rendering.RaidWorldReady.IsBattleRaid) return true;
                var self = active;
                var main = self?.CurrentWorld()?.MainPlayer;
                if (self == null || main == null) return true;
                self.Track(main);
                var speaker = main.Speaker;
                var choice = self.SpeakerChoice(speaker) ?? self.owner?.AudioChoice(main);
                if (choice == null) return true;
                var disp = self.ResolveVoiceDisposition(speaker, main, choice);
                if (disp.Mode == VoiceRouteMode.NativePassThrough ||
                    disp.Mode == VoiceRouteMode.NativeHelmetB3 ||
                    disp.Mode == VoiceRouteMode.NativeHelmetB5)
                    return true;
                if (disp.Mode == VoiceRouteMode.SilentGuard) return false;
                if (self.sourcePhrases.TryGetValue(disp.VoiceKey + "/JP", out var shPhrases) &&
                    shPhrases.TryGetValue("FrozenShiver", out var shPh) &&
                    shPh?.files != null && shPh.files.Length > 0)
                {
                    self.PlayCustomTrigger(main, "FrozenShiver", urgent: false);
                }
                else
                {
                    self.LogTelemetry(speaker, main, choice, disp, "EFT.RunddansFrostbite", "Frozen", "FrozenShiver", "SKIPPED_NO_FROZEN_SHIVER");
                }
                return false;
            }
            catch { return true; }
        }

        private static void EndPlayerFrostbiteEffect(FrostbitePlayState __state)
        {
            activeVoiceSpeaker = __state.PrevVoiceSpeaker;
            activeVoiceTrigger = __state.PrevVoiceTrigger;
            activeFrostbitePhysiological = __state.PrevFrostbite;
        }

        private static void TrySwapDirectClip(BaseSpeaker speaker, EPhraseTrigger trigger, int index, ref SpeakerPlayState state)
        {
            if (speaker?.PhrasesBanks == null || index < 0) return;
            if (!speaker.PhrasesBanks.TryGetValue(trigger, out var bank) || bank?.Clips == null || index >= bank.Clips.Length) return;
            var origDirect = bank.Clips[index];
            var mappedDirect = MapVoice(origDirect, speaker, trigger);
            if (mappedDirect != null && !WardrobeIl2CppCompat.SameNative(mappedDirect, origDirect))
            {
                state.DirectSwapBank = bank;
                state.DirectSwapIndex = index;
                state.DirectSwapOrig = origDirect;
                bank.Clips[index] = mappedDirect;
            }
        }

        private static bool BeginSpeakerPlayDirect(BaseSpeaker __instance, ref EPhraseTrigger trigger, ref int index, out SpeakerPlayState __state)
        {
            __state = new SpeakerPlayState
            {
                TriggerOverride = activeTriggerOverride,
                CustomKeyOverride = customTriggerKeyOverride,
                ExactClipOverride = exactRelativeClipOverride,
                ExactLabelOverride = exactTriggerLabelOverride,
                CallSource = activeCallSource,
                PrevVoiceSpeaker = activeVoiceSpeaker,
                PrevVoiceTrigger = activeVoiceTrigger,
            };
            activeTriggerOverride = null;
            if (string.IsNullOrEmpty(activeCallSource)) activeCallSource = "EFT.PlayDirect";

            try
            {
                bool hasCustomKey = !string.IsNullOrEmpty(customTriggerKeyOverride);
                var self = active;
                if (self == null || __instance?.PhrasesBanks == null) return true;
                var choice = self.SpeakerChoice(__instance);
                if (choice == null) return true;
                var disp = self.ResolveVoiceDisposition(__instance, null, choice);
                if (!string.IsNullOrEmpty(exactRelativeClipOverride) && disp.Mode == VoiceRouteMode.SilentGuard)
                    disp = new VoiceDisposition { Mode = VoiceRouteMode.CustomVoicePack, VoiceKey = choice.Character.id, IsEnemyPack = true };
                if (disp.Mode == VoiceRouteMode.SilentGuard) return false;
                if (disp.Mode != VoiceRouteMode.CustomVoicePack)
                {
                    TrySwapDirectClip(__instance, trigger, index, ref __state);
                    return true;
                }

                bool isFriendlySide = self.IsSpeakerFriendly(__instance);
                if (isFriendlySide)
                {
                    if (self.IsSpeakerDead(__instance))
                    {
                        if (!IsDeathTrigger(trigger) || self.deadLinePlayed.Contains(__instance))
                            return false;
                    }
                    if (!hasCustomKey && IsNonSpeechTrigger(trigger))
                    {
                        TrySwapDirectClip(__instance, trigger, index, ref __state);
                        return true;
                    }
                    if (!hasCustomKey && string.IsNullOrEmpty(exactRelativeClipOverride) &&
                        self.TryInterceptFriendlySoloMutter(__instance, null, trigger, out string mutterSkipDirect))
                    {
                        self.LogTelemetry(__instance, null, choice, disp, activeCallSource, trigger.ToString(), trigger.ToString(), mutterSkipDirect);
                        return false;
                    }
                    if (!hasCustomKey && !self.TryRemapFriendlyReaction(__instance, null, ref trigger, out string ffSkipDirect))
                    {
                        self.LogTelemetry(__instance, null, choice, disp, activeCallSource, trigger.ToString(), trigger.ToString(), ffSkipDirect);
                        return false;
                    }
                    if (!hasCustomKey)
                    {
                        string remappedCustom = null;
                        self.TryRemapInjurySeverity(__instance, null, ref trigger, ref remappedCustom);
                        if (!string.IsNullOrEmpty(remappedCustom))
                        {
                            customTriggerKeyOverride = remappedCustom;
                            hasCustomKey = true;
                        }
                    }
                    string effDirectKey = hasCustomKey ? customTriggerKeyOverride : trigger.ToString();
                    if (string.IsNullOrEmpty(exactRelativeClipOverride) &&
                        self.ShouldBlockDuplicateSevereHurt(__instance, effDirectKey, Time.unscaledTime))
                    {
                        self.LogTelemetry(__instance, null, choice, disp, activeCallSource, trigger.ToString(), effDirectKey, "SKIPPED_SEVERE_HURT_CD");
                        return false;
                    }
                }
                else
                {
                    if (!hasCustomKey && IsNonSpeechTrigger(trigger))
                    {
                        TrySwapDirectClip(__instance, trigger, index, ref __state);
                        return true;
                    }
                    float dummyDirectDelay = 0f;
                    if (!hasCustomKey && string.IsNullOrEmpty(exactRelativeClipOverride) &&
                        !self.TryGateEnemyVoice(null, __instance, disp, trigger, false, ref dummyDirectDelay, out string enemySkipDirect))
                    {
                        self.LogTelemetry(__instance, null, choice, disp, "EFT.PlayDirect", trigger.ToString(), trigger.ToString(), enemySkipDirect);
                        return false;
                    }
                }

                if (__instance.PhrasesBanks.TryGetValue(trigger, out var bank) && bank?.Clips != null && bank.Clips.Length > index && index >= 0)
                {
                    TrySwapDirectClip(__instance, trigger, index, ref __state);
                    return true;
                }
                foreach (var kv in __instance.PhrasesBanks)
                {
                    if (kv.Value?.Clips != null && kv.Value.Clips.Length > 0)
                    {
                        if (!hasCustomKey) activeTriggerOverride = trigger;
                        trigger = kv.Key;
                        index = 0;
                        TrySwapDirectClip(__instance, trigger, 0, ref __state);
                        break;
                    }
                }
            }
            catch (Exception e) { active?.Failure("BeginSpeakerPlayDirect", e); }
            return true;
        }

        private static void EndSpeakerPlay(SpeakerPlayState __state)
        {
            if (__state.DirectSwapBank != null && __state.DirectSwapBank.Clips != null &&
                __state.DirectSwapIndex >= 0 && __state.DirectSwapIndex < __state.DirectSwapBank.Clips.Length)
            {
                __state.DirectSwapBank.Clips[__state.DirectSwapIndex] = __state.DirectSwapOrig;
            }
            activeVoiceSpeaker = __state.PrevVoiceSpeaker;
            activeVoiceTrigger = __state.PrevVoiceTrigger;
            activeTriggerOverride = __state.TriggerOverride;
            customTriggerKeyOverride = __state.CustomKeyOverride;
            exactRelativeClipOverride = __state.ExactClipOverride;
            exactTriggerLabelOverride = __state.ExactLabelOverride;
            activeCallSource = __state.CallSource;
        }

        private void PopulateGfl2AvailablePhrases(Il2CppSystem.Collections.Generic.HashSet<EPhraseTrigger> available)
        {
            if (available == null) return;
            var choice = LocalVoiceChoice();
            if (choice?.Character == null) return;
            var disp = ResolveVoiceDisposition(null, CurrentWorld()?.MainPlayer, choice);
            if (disp.Mode != VoiceRouteMode.CustomVoicePack) return;
            bool hasJp = sourcePhrases.ContainsKey(disp.VoiceKey + "/JP");
            bool hasFemale = !disp.IsEnemyPack && female != null;
            if (!hasJp && !hasFemale) return;
            for (int i = 0; i < AllSpeechTriggers.Length; i++)
                available.Add(AllSpeechTriggers[i]);
        }

        private static void BeforeGesturesMenuInit(Il2CppSystem.Collections.Generic.HashSet<EPhraseTrigger> availablePhrases)
        {
            try { active?.PopulateGfl2AvailablePhrases(availablePhrases); } catch { }
        }

        private static void BeforeGesturesMenuShow(GesturesMenu __instance)
        {
            try
            {
                if (active == null || __instance == null) return;
                if (Gfl2Cast.Is<Il2CppSystem.Collections.Generic.HashSet<EPhraseTrigger>>(GesturesMenuAvailableField?.GetValue(__instance), out var available))
                    active.PopulateGfl2AvailablePhrases(available);
            }
            catch { }
        }

        private static void AfterGesturesQuickPanelShow(GesturesQuickPanel __instance)
        {
            try
            {
                if (active == null || __instance == null) return;
                if (Gfl2Cast.Is<Il2CppSystem.Collections.Generic.HashSet<EPhraseTrigger>>(GesturesQuickAvailableField?.GetValue(__instance), out var available))
                    active.PopulateGfl2AvailablePhrases(available);
            }
            catch { }
        }

        private static bool BeforePlayerSay(Player __instance, ref EPhraseTrigger phrase, ref bool demand, ref float delay)
        {
            manualLocalDemandInProgress = false;
            try
            {
                if (__instance == null) return true;
                var self = active;
                if (self == null) return true;
                // Do not queue a squad reply or fall back to the preview player's outfit off raid.
                if (!Rendering.RaidWorldReady.IsBattleRaid) return true;
                if (__instance.IsYourPlayer && demand && phrase != EPhraseTrigger.OnBeingHurt && !IsDeathTrigger(phrase) && !IsNonSpeechTrigger(phrase))
                {
                    self.RecordLocalPlayerTaunt(__instance);
                    EchelonRaidManager.NotifyCommanderTacticalPhrase(__instance, phrase);
                }
                var speaker = __instance.Speaker;
                var choice = self.SpeakerChoice(speaker) ?? self.owner?.AudioChoice(__instance);
                if (choice == null) return true;
                var disp = self.ResolveVoiceDisposition(speaker, __instance, choice);
                bool isLocal = __instance.IsYourPlayer;
                bool isFriendly = isLocal || (speaker != null && self.IsSpeakerFriendly(speaker)) ||
                    (self.owner != null && self.owner.IsFriendlyActor(__instance.ProfileId, __instance.PlayerBody?.Equipment?.Id.ToString(), __instance));

                // Never cancel Player.Say for hostile bots here: EFT GlobalEventDispatcher.SayPhrase
                // and SAIN PlayerTalkPatch depend on Player.Say completing. Actual audio muting/gating
                // (SilentGuard and TryGateEnemyVoice) is enforced at BaseSpeaker.Play / PlayDirect / Queue.
                if (!isFriendly)
                    return true;

                if (disp.Mode == VoiceRouteMode.SilentGuard)
                {
                    self.LogTelemetry(speaker, __instance, choice, disp, "EFT.Say", phrase.ToString(), phrase.ToString(), "BLOCKED_SILENT");
                    return false;
                }
                if (disp.Mode != VoiceRouteMode.CustomVoicePack) return true;

                var hc = __instance.HealthController;
                if (hc != null && !hc.IsAlive)
                {
                    if (!IsDeathTrigger(phrase) || (speaker != null && self.deadLinePlayed.Contains(speaker)))
                    {
                        self.LogTelemetry(speaker, __instance, choice, disp, "EFT.Say", phrase.ToString(), phrase.ToString(), "SKIPPED_DEAD");
                        return false;
                    }
                }
                if (IsNonSpeechTrigger(phrase)) return true;

                float now = Time.unscaledTime;
                bool manualKey = isLocal && demand && phrase != EPhraseTrigger.OnBeingHurt && !IsDeathTrigger(phrase);

                if (!manualKey && self.TryInterceptFriendlySoloMutter(speaker, __instance, phrase, out string mutterSkipSay))
                {
                    self.LogTelemetry(speaker, __instance, choice, disp, "EFT.Say", phrase.ToString(), phrase.ToString(), mutterSkipSay);
                    return false;
                }

                if (!self.TryRemapFriendlyReaction(speaker, __instance, ref phrase, out string ffSkipSay))
                {
                    self.LogTelemetry(speaker, __instance, choice, disp, "EFT.Say", phrase.ToString(), phrase.ToString(), ffSkipSay);
                    return false;
                }

                if (!isLocal && speaker != null)
                {
                    string remappedEscort = null;
                    if (phrase == EPhraseTrigger.OnBeingHurt || phrase == EPhraseTrigger.HurtLight ||
                        phrase == EPhraseTrigger.HurtMedium || phrase == EPhraseTrigger.Bleeding)
                    {
                        self.TryRemapInjurySeverity(speaker, __instance, ref phrase, ref remappedEscort);
                        if (string.IsNullOrEmpty(remappedEscort) &&
                            (phrase == EPhraseTrigger.OnBeingHurt || phrase == EPhraseTrigger.HurtLight || phrase == EPhraseTrigger.HurtMedium))
                        {
                            if (self.lastSpeakerLightHurtTime.TryGetValue(speaker, out float prevEscHurt) && (now - prevEscHurt) < 4.2f)
                            {
                                self.LogTelemetry(speaker, __instance, choice, disp, "EFT.Say", phrase.ToString(), phrase.ToString(), "SKIPPED_HURT_CD");
                                return false;
                            }
                            self.lastSpeakerLightHurtTime[speaker] = now;
                        }
                    }
                    string effEscortKey = !string.IsNullOrEmpty(remappedEscort) ? remappedEscort : phrase.ToString();
                    if (self.ShouldBlockDuplicateSevereHurt(speaker, effEscortKey, now))
                    {
                        self.LogTelemetry(speaker, __instance, choice, disp, "EFT.Say", phrase.ToString(), effEscortKey, "SKIPPED_SEVERE_HURT_CD");
                        return false;
                    }
                    if (!ExplicitEscortScriptedSay && self.ShouldThrottleAiRepeat(speaker, phrase))
                    {
                        self.LogTelemetry(speaker, __instance, choice, disp, "EFT.Say", phrase.ToString(), phrase.ToString(), "SKIPPED_THROTTLE");
                        return false;
                    }
                }

                if (isLocal && (phrase == EPhraseTrigger.OnEnemyDown || phrase == EPhraseTrigger.EnemyDown ||
                                phrase == EPhraseTrigger.ScavDown || phrase == EPhraseTrigger.KnifeKill))
                {
                    var worldCheck = self.CurrentWorld();
                    if (worldCheck != null && !Gfl2Cast.Is<HideoutGameWorld>(worldCheck) && Rendering.RaidWorldReady.IsBattleRaid &&
                        (!demand || WardrobeVoiceEvents.WasEnemyKilledRecently(0.55f)))
                    {
                        self.LogTelemetry(speaker, __instance, choice, disp, "EFT.Say", phrase.ToString(), phrase.ToString(), "DEFERRED_TO_KILL_EVENT");
                        return false;
                    }
                }

                // Check speaker busy BEFORE claiming shared squad callout cooldown so a busy doll never steals the squad token!
                if (speaker != null && !IsUrgentInterrupt(phrase) && self.IsSpeakerActive(speaker, out _))
                {
                    bool allowManual = (manualKey || ExplicitEscortScriptedSay) && self.GetSpeakerElapsed(speaker) >= 0.65f;
                    bool allowPreempt =
                        (phrase == EPhraseTrigger.OnEnemyDown || phrase == EPhraseTrigger.EnemyDown ||
                         phrase == EPhraseTrigger.ScavDown || phrase == EPhraseTrigger.FollowMe ||
                         phrase == EPhraseTrigger.Ready || phrase == EPhraseTrigger.HoldFire ||
                         phrase == EPhraseTrigger.Clear || phrase == EPhraseTrigger.OnGrenade ||
                         phrase == EPhraseTrigger.OnWeaponReload) &&
                        self.CanPreemptLowPrioritySpeech(speaker, 0.35f);
                    if (!allowManual && !allowPreempt)
                    {
                        self.LogTelemetry(speaker, __instance, choice, disp, "EFT.Say", phrase.ToString(), phrase.ToString(), "SKIPPED_BUSY");
                        return false;
                    }
                }

                if (!isLocal && speaker != null && !ExplicitEscortScriptedSay)
                {
                    if (!self.TryGateFriendlySquadCallout(speaker, phrase, now, out string squadSkipSay))
                    {
                        self.LogTelemetry(speaker, __instance, choice, disp, "EFT.Say", phrase.ToString(), phrase.ToString(), squadSkipSay);
                        return false;
                    }
                }

                if (isLocal)
                {
                    if (phrase == EPhraseTrigger.OnBeingHurt && demand)
                    {
                        if (WardrobeVoiceEvents.IsLocalApplyDamageActive)
                        {
                            self.LogTelemetry(speaker, __instance, choice, disp, "EFT.Say", phrase.ToString(), phrase.ToString(), "DEFERRED_APPLY_DAMAGE");
                            return false;
                        }
                        string remappedCustom = null;
                        EPhraseTrigger rawPhrase = phrase;
                        self.TryRemapInjurySeverity(speaker, __instance, ref phrase, ref remappedCustom);
                        string effLocalKey = !string.IsNullOrEmpty(remappedCustom) ? remappedCustom : phrase.ToString();
                        if (self.ShouldBlockDuplicateSevereHurt(speaker, effLocalKey, now))
                        {
                            self.LogTelemetry(speaker, __instance, choice, disp, "EFT.Say", rawPhrase.ToString(), effLocalKey, "SKIPPED_SEVERE_HURT_CD");
                            return false;
                        }
                        bool escalated = phrase == EPhraseTrigger.HurtNearDeath || phrase == EPhraseTrigger.HurtHeavy;
                        if (!escalated && (now - self.lastLocalHurtTime < 3.8f ||
                            (speaker != null && self.lastSpeakerLightHurtTime.TryGetValue(speaker, out float spHurt) && now - spHurt < 3.8f)))
                        {
                            self.LogTelemetry(speaker, __instance, choice, disp, "EFT.Say", rawPhrase.ToString(), phrase.ToString(), "SKIPPED_HURT_CD");
                            return false;
                        }
                        self.lastLocalHurtTime = now;
                        if (speaker != null) self.lastSpeakerLightHurtTime[speaker] = now;
                        self.localSpeechEndTime = Mathf.Max(self.localSpeechEndTime, now + 1.2f);
                        return true;
                    }
                    if (!demand)
                    {
                        var world = self.CurrentWorld();
                        if (world == null || Gfl2Cast.Is<HideoutGameWorld>(world) || !Rendering.RaidWorldReady.IsBattleRaid)
                            return true;
                        if (phrase == EPhraseTrigger.OnEnemyShot)
                        {
                            if (WardrobeVoiceEvents.WasLocalFriendlyHitRecently())
                                return false;
                            // EFT fires Player.Say(OnEnemyShot, demand=false) twice ~4ms apart per shot; dedup micro-burst!
                            if (now - self.lastLocalEnemyShotAttemptAt < 0.15f)
                                return false;
                            self.lastLocalEnemyShotAttemptAt = now;
                        }
                        bool promote = false;
                        float cd = 14f, prob = 0.70f;
                        bool urgent = false;
                        switch (phrase)
                        {
                            case EPhraseTrigger.OnEnemyGrenade: promote = true; cd = 8f; prob = 0.95f; urgent = true; break;
                            case EPhraseTrigger.OnGrenade: promote = true; cd = 8f; prob = 0.92f; break;
                            case EPhraseTrigger.FriendlyFire: promote = true; cd = 10f; prob = 0.90f; urgent = true; break;
                            case EPhraseTrigger.HurtNearDeath: promote = true; cd = 14f; prob = 0.95f; urgent = true; break;
                            case EPhraseTrigger.HurtHeavy: promote = true; cd = 18f; prob = 0.85f; break;
                            case EPhraseTrigger.HurtMedium: promote = true; cd = 20f; prob = 0.55f; break;
                            case EPhraseTrigger.HurtLight:
                            case EPhraseTrigger.OnBeingHurt:
                            case EPhraseTrigger.OnBeingHurtDissapoinment: promote = true; cd = 18f; prob = 0.42f; break;
                            case EPhraseTrigger.OnWeaponJammed:
                            case EPhraseTrigger.OnWeaponMisfired: promote = true; cd = 10f; prob = 0.95f; urgent = true; break;
                            case EPhraseTrigger.OnOutOfAmmo: promote = true; cd = 14f; prob = 0.85f; break;
                            case EPhraseTrigger.ExitLocated: promote = true; cd = 45f; prob = 0.95f; break;
                            case EPhraseTrigger.OnEnemyShot: promote = true; cd = 48f; prob = 0.16f; break;
                        }
                        if (promote)
                        {
                            if (!self.TryGateLocalAutoVoice(__instance, phrase.ToString(), cd, prob, urgent)) return false;
                            demand = true;
                        }
                        else
                        {
                            return true;
                        }
                    }
                    else
                    {
                        manualLocalDemandInProgress = true;
                        self.lastLocalVoiceActivityTime = now;
                    }
                    self.localSpeechEndTime = Mathf.Max(self.localSpeechEndTime, now + delay + 2.4f);
                    return true;
                }

                // Friendly / escort turn-taking spacing
                if (speaker != null && isFriendly)
                {
                    if (!IsUrgentInterrupt(phrase))
                    {
                        var world = self.CurrentWorld();
                        Player main = world?.MainPlayer;
                        if (main != null && (main.Position - __instance.Position).sqrMagnitude <= 900f)
                        {
                            float mainRem = Mathf.Max(0f, self.localSpeechEndTime - now);
                            if (main.Speaker != null && self.IsSpeakerActive(main.Speaker, out float mr))
                                mainRem = Mathf.Max(mainRem, mr);
                            float npcRem = Mathf.Max(0f, self.nearbyNpcSpeechEndTime - now);
                            float wait = Mathf.Max(mainRem, npcRem);
                            if (wait > 0.10f && wait <= 4.8f)
                            {
                                delay = Mathf.Max(delay, wait + 0.22f);
                                self.nearbyNpcSpeechEndTime = now + delay + 2.2f;
                            }
                            else if (wait <= 0.10f)
                            {
                                self.nearbyNpcSpeechEndTime = Mathf.Max(self.nearbyNpcSpeechEndTime, now + delay + 2.0f);
                            }
                        }
                    }
                    self.explicitlyApprovedSpeakerUntil[speaker] = now + delay + (ExplicitEscortScriptedSay ? 1.8f : 0.65f);
                }
            }
            catch (Exception e) { active?.Failure("BeforePlayerSay", e); }
            return true;
        }

        private static IEnumerable<CodeInstruction> VoiceSample(IEnumerable<CodeInstruction> source, MethodBase __originalMethod)
        {
            var result = new List<CodeInstruction>();
            int count = 0;
            var match = AccessTools.Method(typeof(TagBank), "Match", new[] { typeof(int) });
            foreach (var instruction in source)
            {
                result.Add(instruction);
                if (instruction.Calls(match) || (__originalMethod.Name == "PlayDirect" && instruction.opcode == OpCodes.Ldelem_Ref))
                {
                    result.Add(new CodeInstruction(OpCodes.Ldarg_0));
                    result.Add(new CodeInstruction(__originalMethod.Name == "PlayExternal" ? OpCodes.Ldarg_2 : OpCodes.Ldarg_1));
                    result.Add(new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(CharacterAudio), nameof(MapVoice))));
                    count++;
                }
            }
            if (count != 1) throw new InvalidOperationException("Unknown EFT voice selection path: " + __originalMethod.Name);
            return result;
        }

        private static TaggedClip FindAnyTemplateClip(BaseSpeaker speaker)
        {
            if (speaker?.PhrasesBanks == null) return null;
            foreach (var bank in speaker.PhrasesBanks.Values)
            {
                if (bank?.Clips == null) continue;
                for (int i = 0; i < bank.Clips.Length; i++)
                    if (bank.Clips[i]?.Clip != null) return bank.Clips[i];
            }
            return null;
        }

        private void PlayPersistentLocalDeathClip(AudioClip clip)
        {
            if (clip == null) return;
            try
            {
                StopLocalDirectVoice();
                if (localDeathAudioGo == null)
                {
                    localDeathAudioGo = new GameObject("GFL2_LocalDeathVoice");
                    UnityEngine.Object.DontDestroyOnLoad(localDeathAudioGo);
                    localDeathAudioSource = localDeathAudioGo.AddComponent<AudioSource>();
                    localDeathAudioSource.playOnAwake = false;
                    localDeathAudioSource.loop = false;
                    localDeathAudioSource.spatialBlend = 0f;
                    localDeathAudioSource.spatialize = false;
                    localDeathAudioSource.bypassReverbZones = true;
                }
                localDeathAudioSource.Stop();
                localDeathAudioSource.clip = clip;
                BindVoiceOutput(localDeathAudioSource, VoiceBus.PlayerSpeech, 0.85f);
                localDeathAudioSource.Play();
            }
            catch (Exception e) { Failure("local death voice", e); }
        }

        private AudioClip GetSilentDeathPlaceholder()
        {
            if (silentDeathPlaceholder == null || silentDeathPlaceholder.samples <= 0)
            {
                silentDeathPlaceholder = AudioClip.Create("GF2_SilentDeathProxy", 2400, 1, 48000, false);
                silentDeathPlaceholder.hideFlags = HideFlags.DontUnloadUnusedAsset;
            }
            return silentDeathPlaceholder;
        }

        private void ResolveSpeakerIdentity(
            BaseSpeaker speaker,
            out Player speakerPlayer,
            out WildSpawnType? actorRole,
            out bool isLocal,
            out bool isEscort,
            out bool isFriendly)
        {
            speakerPlayer = null;
            actorRole = null;
            isLocal = IsSpeakerLocal(speaker);
            isEscort = false;
            isFriendly = isLocal;
            if (speaker != null && speakers.TryGetValue(speaker, out var rec))
            {
                speakerPlayer = rec.Player;
                isLocal = isLocal || rec.Own || (speakerPlayer != null && speakerPlayer.IsYourPlayer);
                isEscort = !isLocal && owner != null && owner.IsEscortActor(rec.Profile, rec.Equipment);
                isFriendly = isLocal || isEscort || (owner != null && owner.IsFriendlyActor(rec.Profile, rec.Equipment, speakerPlayer));
                actorRole = speakerPlayer?.Profile?.Info?.Settings?.Role ?? owner?.KnownActorRole(rec.Profile, rec.Equipment);
            }
        }

        private TaggedClip MakeSilentFriendlyClip(TaggedClip template, float length, int falloff)
        {
            return new TaggedClip
            {
                Clip = GetSilentDeathPlaceholder(),
                Length = length,
                NetId = template.NetId,
                Mask = template.Mask,
                Volume = 0f,
                Falloff = falloff,
                Exclude = template.Exclude
            };
        }

        private TaggedClip ScaleFriendlyNativeClip(TaggedClip original, EPhraseTrigger trigger)
        {
            if (original == null || original.Clip == null) return original;
            float friendlyScale = EffectiveTeammateVoiceScale;
            if (friendlyScale <= 0.001f)
                return MakeSilentFriendlyClip(
                    original,
                    original.Length > 0.05f ? original.Length : original.Clip.length,
                    original.Falloff > 5 ? original.Falloff : 5);
            float linScale = trigger == EPhraseTrigger.OnBreath ? Mathf.Clamp01(friendlyScale) : friendlyScale;
            if (Mathf.Abs(linScale - 1f) <= 0.001f) return original;
            float baseVol = original.Volume > 0.05f ? original.Volume : 1f;
            return new TaggedClip
            {
                Clip = original.Clip,
                Length = original.Length,
                NetId = original.NetId,
                Mask = original.Mask,
                Volume = Mathf.Clamp01(baseVol * linScale),
                Falloff = original.Falloff,
                Exclude = original.Exclude
            };
        }

        internal static TaggedClip MapVoice(TaggedClip original, BaseSpeaker speaker, EPhraseTrigger trigger)
        {
            var self = active;
            if (self == null) return original;
            EPhraseTrigger realTrigger = activeTriggerOverride ?? trigger;
            if (realTrigger == EPhraseTrigger.None || realTrigger == EPhraseTrigger.PhraseNone) return original;
            string callSrc = string.IsNullOrEmpty(activeCallSource) ? "EFT.Play" : activeCallSource;

            try
            {
                var choice = self.SpeakerChoice(speaker);
                self.ResolveSpeakerIdentity(speaker, out Player speakerPlayer, out WildSpawnType? actorRole,
                    out bool isLocal, out bool isEscort, out bool isFriendly);

                bool speakerDeadNow = IsDeathTrigger(realTrigger) || (speakerPlayer?.HealthController != null && !speakerPlayer.HealthController.IsAlive);
                if (speakerDeadNow && speakerPlayer != null)
                    self.RecordActorDeath(speakerPlayer, choice, isLocal || isEscort || isFriendly);

                if (choice == null)
                {
                    // Strict self-contained boundary: Vanilla actors (choice == null) NEVER emit Mod voices or subtitles!
                    self.LogTelemetry(speaker, speakerPlayer, null, new VoiceDisposition { Mode = VoiceRouteMode.NativePassThrough },
                        callSrc, realTrigger.ToString(), realTrigger.ToString(), "PLAYED_VANILLA",
                        original?.Clip?.name ?? "", original?.Clip != null ? original.Clip.length : 0f, "No:VanillaNoSubtitle");
                    return (!isLocal && isFriendly) ? self.ScaleFriendlyNativeClip(original, realTrigger) : original;
                }

                var disp = self.ResolveVoiceDisposition(speaker, speakerPlayer, choice);
                if (!string.IsNullOrEmpty(exactRelativeClipOverride) && disp.Mode == VoiceRouteMode.SilentGuard)
                    disp = new VoiceDisposition { Mode = VoiceRouteMode.CustomVoicePack, VoiceKey = choice.Character.id, IsEnemyPack = true };
                if (disp.Mode == VoiceRouteMode.NativePassThrough)
                {
                    string subStat = "";
                    if (!isFriendly && realTrigger != EPhraseTrigger.OnBreath && original?.Clip != null)
                        subStat = VoiceSubtitleOverlay.NotifyNativeBossVoicePlayed(speaker, choice, realTrigger, original.Clip.length, speakerPlayer, actorRole, original.Falloff);
                    self.LogTelemetry(speaker, speakerPlayer, choice, disp, callSrc, realTrigger.ToString(), realTrigger.ToString(),
                        "PLAYED_NATIVE", original?.Clip?.name ?? "", original?.Clip != null ? original.Clip.length : 0f, subStat);
                    return (!isLocal && isFriendly) ? self.ScaleFriendlyNativeClip(original, realTrigger) : original;
                }

                TaggedClip template = original;
                if (template == null || template.Clip == null)
                {
                    template = FindAnyTemplateClip(speaker);
                    if (template == null) return original;
                }

                if (disp.Mode == VoiceRouteMode.SilentGuard)
                {
                    self.LogTelemetry(speaker, speakerPlayer, choice, disp, callSrc, realTrigger.ToString(), realTrigger.ToString(), "BLOCKED_SILENT");
                    return new TaggedClip
                    {
                        Clip = self.GetSilentDeathPlaceholder(),
                        Length = 0.25f,
                        NetId = template.NetId,
                        Mask = template.Mask,
                        Volume = 0f,
                        Falloff = 5,
                        Exclude = template.Exclude
                    };
                }

                if (disp.Mode == VoiceRouteMode.NativeHelmetB3 || disp.Mode == VoiceRouteMode.NativeHelmetB5)
                {
                    if (original == null || original.Clip == null || realTrigger == EPhraseTrigger.OnBreath)
                        return (!isLocal && isFriendly) ? self.ScaleFriendlyNativeClip(original, realTrigger) : original;
                    var hClip = self.GetOrCreateHelmetClip(original.Clip, disp.Mode == VoiceRouteMode.NativeHelmetB5);
                    if (hClip == null)
                        return (!isLocal && isFriendly) ? self.ScaleFriendlyNativeClip(original, realTrigger) : original;
                    self.LogTelemetry(speaker, speakerPlayer, choice, disp, callSrc, realTrigger.ToString(), realTrigger.ToString(),
                        disp.Mode == VoiceRouteMode.NativeHelmetB5 ? "PLAYED_HELMET_B5" : "PLAYED_HELMET_B3",
                        original.Clip.name, hClip.length);
                    float hVol = original.Volume;
                    if (!isLocal && isFriendly)
                    {
                        float helmetScale = self.EffectiveTeammateVoiceScale;
                        if (helmetScale <= 0.001f)
                            return self.MakeSilentFriendlyClip(original, original.Length > 0.05f ? original.Length : hClip.length, original.Falloff > 5 ? original.Falloff : 5);
                        hVol = Mathf.Clamp01((hVol > 0.05f ? hVol : 1f) * helmetScale);
                    }
                    return new TaggedClip
                    {
                        Clip = hClip,
                        Length = original.Length > 0.05f ? original.Length : hClip.length,
                        NetId = original.NetId,
                        Mask = original.Mask,
                        Volume = isLocal ? hVol * self.eftChatVolumeScale : hVol,
                        Falloff = original.Falloff,
                        Exclude = original.Exclude
                    };
                }

                bool hasCustomKey = !string.IsNullOrEmpty(customTriggerKeyOverride);
                // SPT 5.0 FrostbiteEffectAudioPlayer plays raw male shivering/teeth-chattering clips directly.
                // Never leak raw male shivering for custom-voiced dolls, and never spam long spoken Frozen sentences!
                // Route cleanly to dedicated "FrozenShiver" once TTS shivering assets exist; silent placeholder until then.
                if (!hasCustomKey && activeFrostbitePhysiological)
                {
                    AudioClip shiverClip = null;
                    string shiverRel = null;
                    if (self.sourcePhrases.TryGetValue(disp.VoiceKey + "/JP", out var shPhrases) &&
                        shPhrases.TryGetValue("FrozenShiver", out var shPh) &&
                        shPh?.files != null && shPh.files.Length > 0)
                    {
                        shiverClip = self.TryLoadFromPool(disp.VoiceKey + "/FrozenShiver", shPh.files, out shiverRel);
                    }
                    if (shiverClip == null)
                    {
                        self.LogTelemetry(speaker, speakerPlayer, choice, disp, callSrc, "Frozen", "FrozenShiver", "SKIPPED_NO_FROZEN_SHIVER");
                        return new TaggedClip
                        {
                            Clip = self.GetSilentDeathPlaceholder(),
                            Length = 0.25f,
                            NetId = template.NetId,
                            Mask = template.Mask,
                            Volume = 0f,
                            Falloff = 4,
                            Exclude = template.Exclude
                        };
                    }
                    self.LogTelemetry(speaker, speakerPlayer, choice, disp, callSrc, "Frozen", "FrozenShiver", "PLAYED_FROZEN_SHIVER", shiverRel ?? "", shiverClip.length, "No:Frostbite");
                    float shiverLen = Mathf.Clamp(shiverClip.length, 0.30f, 4.5f);
                    float shiverVol = Mathf.Min(template.Volume > 0.05f ? template.Volume : 0.55f, 0.65f);
                    int shiverFalloff = Mathf.Min(template.Falloff > 5 ? template.Falloff : 14, 18);
                    if (!isLocal && isFriendly)
                    {
                        float shiverScale = Mathf.Clamp01(self.EffectiveTeammateVoiceScale);
                        if (shiverScale <= 0.001f)
                            return self.MakeSilentFriendlyClip(template, shiverLen, shiverFalloff);
                        shiverVol = Mathf.Clamp01(shiverVol * shiverScale);
                    }
                    return new TaggedClip
                    {
                        Clip = shiverClip,
                        Length = shiverLen,
                        NetId = template.NetId,
                        Mask = template.Mask,
                        Volume = isLocal ? shiverVol * self.eftChatVolumeScale : shiverVol,
                        Falloff = shiverFalloff,
                        Exclude = template.Exclude
                    };
                }
                if (!hasCustomKey && realTrigger == EPhraseTrigger.OnBreath)
                {
                    float nowBreath = Time.unscaledTime;
                    bool isBossEnemy = !isFriendly && (
                        (actorRole.HasValue && (actorRole.Value.IsBoss() || actorRole.Value == WildSpawnType.bossTagilla || actorRole.Value == WildSpawnType.bossTagillaAgro || actorRole.Value == WildSpawnType.infectedTagilla)) ||
                        disp.VoiceKey == "gfl2.enemy.voymastina" || disp.VoiceKey == "gfl2.enemy.hammer_thorn");

                    if (!isFriendly && speaker != null)
                    {
                        // Keep charging enemy bosses (e.g. Tagilla / Voymastina) audibly breathing without muting their approach!
                        // When throttled, ALWAYS return a silent placeholder — never return original vanilla male breath!
                        float minEnemyBreathGap = isBossEnemy ? 5.5f : 14.0f;
                        if (self.lastEnemyBreathTime.TryGetValue(speaker, out float prevBreath) && (nowBreath - prevBreath) < minEnemyBreathGap)
                        {
                            return new TaggedClip
                            {
                                Clip = self.GetSilentDeathPlaceholder(),
                                Length = 0.25f,
                                NetId = template.NetId,
                                Mask = template.Mask,
                                Volume = 0f,
                                Falloff = 4,
                                Exclude = template.Exclude
                            };
                        }
                        self.lastEnemyBreathTime[speaker] = nowBreath;
                    }
                    else if (!isLocal && isFriendly && speaker != null)
                    {
                        // Throttle friendly escort panting so injured squadmates never spam 150+ breath clips right next to the player's ear!
                        if (self.lastEscortBreathTime.TryGetValue(speaker, out float prevEscBreath) && (nowBreath - prevEscBreath) < 26.0f)
                        {
                            return new TaggedClip
                            {
                                Clip = self.GetSilentDeathPlaceholder(),
                                Length = 0.25f,
                                NetId = template.NetId,
                                Mask = template.Mask,
                                Volume = 0f,
                                Falloff = 4,
                                Exclude = template.Exclude
                            };
                        }
                        bool genuinelyWindedOrHurt = false;
                        try
                        {
                            var ehc = speakerPlayer?.HealthController;
                            if (ehc != null && ehc.IsAlive && ehc.GetBodyPartHealth(EBodyPart.Common, false).Normalized < 0.72f)
                                genuinelyWindedOrHurt = true;
                        }
                        catch { }
                        if (!genuinelyWindedOrHurt)
                        {
                            return new TaggedClip
                            {
                                Clip = self.GetSilentDeathPlaceholder(),
                                Length = 0.25f,
                                NetId = template.NetId,
                                Mask = template.Mask,
                                Volume = 0f,
                                Falloff = 4,
                                Exclude = template.Exclude
                            };
                        }
                        self.lastEscortBreathTime[speaker] = nowBreath;
                    }

                    AudioClip breathClip = self.ResolveBreathTake(disp.VoiceKey, disp.IsEnemyPack, template, out string breathRel, speakerPlayer);
                    if (breathClip == null)
                    {
                        self.LogTelemetry(speaker, speakerPlayer, choice, disp, callSrc, "OnBreath", "OnBreath", "SKIPPED_NO_BREATH_CLIP");
                        return new TaggedClip
                        {
                            Clip = self.GetSilentDeathPlaceholder(),
                            Length = 0.25f,
                            NetId = template.NetId,
                            Mask = template.Mask,
                            Volume = 0f,
                            Falloff = 4,
                            Exclude = template.Exclude
                        };
                    }
                    if (isLocal && !IsLocalBreathReady(template, breathClip)) return original;
                    if (speaker != null)
                        self.speakerActiveTrigger[speaker] = EPhraseTrigger.OnBreath;
                    self.LogTelemetry(speaker, speakerPlayer, choice, disp, callSrc, "OnBreath", "OnBreath", "PLAYED_BREATH", breathRel ?? "", breathClip.length, "No:Breath");

                    float outBreathVol;
                    int outBreathFalloff;
                    if (!isFriendly)
                    {
                        // Preserve Vanilla EFT's long-range charging mask-breath acoustics for enemy bosses (Tagilla!) and hostiles
                        outBreathVol = Mathf.Clamp(template.Volume > 0.05f ? template.Volume : (isBossEnemy ? 0.90f : 0.78f), isBossEnemy ? 0.80f : 0.68f, 0.96f);
                        outBreathFalloff = Mathf.Max(template.Falloff > 5 ? template.Falloff : 42, isBossEnemy ? 52 : 36);
                    }
                    else if (!isLocal)
                    {
                        outBreathVol = Mathf.Min(template.Volume > 0.05f ? template.Volume : 0.24f, 0.26f);
                        outBreathFalloff = Mathf.Min(template.Falloff > 5 ? template.Falloff : 11, 12);
                        float breathScale = Mathf.Clamp01(self.EffectiveTeammateVoiceScale);
                        if (breathScale <= 0.001f)
                            return self.MakeSilentFriendlyClip(
                                template,
                                Mathf.Clamp(breathClip.length, 0.30f, breathRel == "female_bank:OnBreath" ? 4.2f : 10.0f),
                                outBreathFalloff);
                        outBreathVol = Mathf.Clamp01(outBreathVol * breathScale);
                    }
                    else
                    {
                        outBreathVol = Mathf.Min(template.Volume, 0.54f);
                        outBreathFalloff = LocalBreathFalloff(template);
                    }

                    float maxBreathLen = breathRel == "female_bank:OnBreath" ? 4.2f : 10.0f;
                    return new TaggedClip
                    {
                        Clip = breathClip,
                        Length = Mathf.Clamp(breathClip.length, 0.30f, maxBreathLen),
                        NetId = template.NetId,
                        Mask = template.Mask,
                        Volume = isLocal ? outBreathVol * self.eftChatVolumeScale : outBreathVol,
                        Falloff = outBreathFalloff,
                        Exclude = template.Exclude
                    };
                }

                string key = hasCustomKey ? customTriggerKeyOverride : realTrigger.ToString();
                string telemetryRaw = !string.IsNullOrEmpty(exactRelativeClipOverride)
                    ? (!string.IsNullOrEmpty(exactTriggerLabelOverride) ? exactTriggerLabelOverride : "InteractionLine")
                    : ((hasCustomKey && callSrc.StartsWith("Mod.", StringComparison.Ordinal)) ? customTriggerKeyOverride : realTrigger.ToString());
                string telemEffKey = !string.IsNullOrEmpty(exactRelativeClipOverride) ? telemetryRaw : key;
                string excludedTakeSuffix = null;
                if (disp.IsEnemyPack)
                    key = self.ResolvePartnerBoundEnemyTrigger(disp.VoiceKey, key, speakerPlayer, isLocal || isEscort || isFriendly, out excludedTakeSuffix);

                bool prevDisallowDup = disallowActiveGlobalClip;
                int prevCmdrFilter = commanderAddressFilterMode;
                disallowActiveGlobalClip = !isLocal && string.IsNullOrEmpty(exactRelativeClipOverride);
                int nextCmdrFilter = 0;
                if (!disp.IsEnemyPack && DollAffinityStore.IsPlayableDollId(disp.VoiceKey))
                {
                    if (!isFriendly) nextCmdrFilter = 2;
                    else if (isLocal || !self.CommanderIsPresent()) nextCmdrFilter = 1;
                }
                commanderAddressFilterMode = nextCmdrFilter;
                var previousAudience = squadVoiceFilter;
                squadVoiceFilter = isLocal && !manualLocalDemandInProgress && !ExplicitEscortScriptedSay
                    ? new SquadVoiceFilter50(self.owner, speakerPlayer)
                    : default;

                AudioClip clip;
                string selectedRelPath;
                try
                {
                    clip = self.SelectClip(disp.VoiceKey, disp.IsEnemyPack, key, template, out selectedRelPath, excludedTakeSuffix);
                }
                finally
                {
                    disallowActiveGlobalClip = prevDisallowDup;
                    commanderAddressFilterMode = prevCmdrFilter;
                    squadVoiceFilter = previousAudience;
                }

                if (clip == null)
                {
                    self.LogTelemetry(speaker, speakerPlayer, choice, disp, callSrc, telemetryRaw, telemEffKey, "SKIPPED_NO_OR_ACTIVE_CLIP");
                    return new TaggedClip
                    {
                        Clip = self.GetSilentDeathPlaceholder(),
                        Length = 0.20f,
                        NetId = template.NetId,
                        Mask = template.Mask,
                        Volume = 0f,
                        Falloff = 5,
                        Exclude = template.Exclude
                    };
                }
                lastMapVoicePlayed = true;
                lastMapVoiceDuration = clip.length;
                EPhraseTrigger displayTrigger = realTrigger;
                if (hasCustomKey && Enum.TryParse(customTriggerKeyOverride, out EPhraseTrigger parsedCustom))
                    displayTrigger = parsedCustom;

                float maxLen = isFriendly ? 18.5f : 12.5f;
                float scheduledLen = Mathf.Clamp(clip.length + (isFriendly ? 0.14f : 0.08f), 0.45f, maxLen);
                float now = Time.unscaledTime;
                self.StampGlobalClipPlayed(selectedRelPath ?? clip.name, now, clip.length);
                self.StampSevereHurtPlayed(speaker, key, now);
                if (speaker != null)
                {
                    self.speakerStartTimes[speaker] = now;
                    self.speakerEndTimes[speaker] = now + scheduledLen;
                    self.speakerActiveTrigger[speaker] = displayTrigger;
                    if (isFriendly && self.IsSpeakerDead(speaker) && IsDeathTrigger(displayTrigger))
                        self.deadLinePlayed.Add(speaker);
                }

                if (!isLocal && speaker != null)
                {
                    self.lastAiTrigger[speaker] = displayTrigger;
                    self.lastAiTriggerTime[speaker] = now;
                    if (isFriendly)
                    {
                        self.lastFriendlyChatterTime[speaker] = now;
                        if (displayTrigger == EPhraseTrigger.OnEnemyShot || displayTrigger == EPhraseTrigger.UnderFire)
                            self.lastSpeakerEnemyShotTime[speaker] = now;
                        if (displayTrigger == EPhraseTrigger.GetInCover || displayTrigger == EPhraseTrigger.GetBack || displayTrigger == EPhraseTrigger.CoverMe)
                            self.lastTacticalMoveBarkTime[speaker] = now;
                        if (IsEphemeralTacticalTrigger(displayTrigger))
                            self.lastRoutineBarkTime[speaker] = now;
                    }
                }
                if (isLocal)
                {
                    self.localSpeechEndTime = now + scheduledLen;
                    self.lastLocalVoiceActivityTime = now;
                }
                else if (isFriendly && speakerPlayer != null)
                {
                    var main = self.CurrentWorld()?.MainPlayer;
                    if (main != null && (main.Position - speakerPlayer.Position).sqrMagnitude <= 900f)
                        self.nearbyNpcSpeechEndTime = Mathf.Max(self.nearbyNpcSpeechEndTime, now + scheduledLen);
                }

                int effFalloff = template.Falloff > 5 ? template.Falloff : 65;
                float friendlyScale = (!isLocal && isFriendly) ? self.EffectiveTeammateVoiceScale : 1f;
                if (!isLocal && isFriendly)
                {
                    effFalloff = Mathf.Max(effFalloff, 125);
                    var mainListener = self.CurrentWorld()?.MainPlayer;
                    if (friendlyScale > 0.001f && mainListener != null && speakerPlayer != null && !IsNonSpeechTrigger(displayTrigger))
                    {
                        float distToMain = Vector3.Distance(mainListener.Position, speakerPlayer.Position);
                        self.PlaySquadRadioEarpieceAssist(speaker, clip, distToMain);
                    }
                    else if (friendlyScale <= 0.001f && speaker != null)
                    {
                        self.StopSquadRadioForSpeaker(speaker);
                    }
                }
                string subtitleStatus = "No:NoPath";
                if (!string.IsNullOrEmpty(selectedRelPath))
                {
                    subtitleStatus = VoiceSubtitleOverlay.NotifyVoicePlayed(
                        speaker, choice, disp.VoiceKey, displayTrigger, selectedRelPath, clip.length,
                        speakerPlayer, actorRole, isLocal, isEscort, isFriendly, effFalloff);
                }


                // Notify SquadInteractiveDirector with exact clip duration for zero-overlap replies & companion reactions
                if (isLocal && speakerPlayer != null)
                    SquadInteractiveDirector.Instance?.NotifyLocalClipPlayed(speakerPlayer, displayTrigger, telemEffKey, clip.length, callSrc);
                else if (!isLocal && isFriendly && speakerPlayer != null)
                    SquadInteractiveDirector.Instance?.NotifyDollClipPlayed(speakerPlayer, displayTrigger, telemEffKey, clip.length, callSrc);

                // Drive real-time 20Hz PCM lip-sync & emotion-matched facial expressions on ALL custom-voiced actors!
                FacialExpressionEngine.NotifyVoicePlayed(
                    speakerPlayer, choice, displayTrigger, telemEffKey,
                    selectedRelPath ?? clip.name, clip.length, isLocal, isFriendly);

                if (isLocal && (displayTrigger == EPhraseTrigger.OnDeath || (IsDeathTrigger(displayTrigger) && self.IsSpeakerDead(speaker))))
                {
                    self.PlayPersistentLocalDeathClip(clip);
                    return new TaggedClip
                    {
                        Clip = self.GetSilentDeathPlaceholder(),
                        Length = scheduledLen,
                        NetId = template.NetId,
                        Mask = template.Mask,
                        Volume = 0f,
                        Falloff = effFalloff,
                        Exclude = template.Exclude
                    };
                }

                if (isLocal && !IsNonSpeechTrigger(displayTrigger))
                {
                    self.PlayLocalDirectVoiceClip(clip);
                    FacialExpressionEngine.TrackRaidSpeech(speakerPlayer, clip, self.localSpeechAudioSource, true);
                    return new TaggedClip
                    {
                        Clip = self.GetSilentDeathPlaceholder(),
                        Length = scheduledLen,
                        NetId = template.NetId,
                        Mask = template.Mask,
                        Volume = 0f,
                        Falloff = effFalloff,
                        Exclude = template.Exclude
                    };
                }

                if (!isLocal && isFriendly && displayTrigger != EPhraseTrigger.OnDeath &&
                    displayTrigger != EPhraseTrigger.OnBreath)
                    FacialExpressionEngine.TrackRaidSpeech(speakerPlayer, clip, null, false);
                float outVolume = template.Volume > 0.05f ? template.Volume : 1f;
                if (!isLocal && isFriendly)
                {
                    bool nonSpeech = IsNonSpeechTrigger(displayTrigger);
                    if (!nonSpeech)
                        outVolume = Mathf.Max(outVolume, 1.0f);
                    if (friendlyScale <= 0.001f)
                        return self.MakeSilentFriendlyClip(template, scheduledLen, effFalloff);
                    float linScale = nonSpeech ? Mathf.Clamp01(friendlyScale) : friendlyScale;
                    outVolume = Mathf.Clamp01(outVolume * linScale);
                }

                return new TaggedClip
                {
                    Clip = clip,
                    Length = scheduledLen,
                    NetId = template.NetId,
                    Mask = template.Mask,
                    Volume = isLocal ? outVolume * self.eftChatVolumeScale : outVolume,
                    Falloff = effFalloff,
                    Exclude = template.Exclude
                };
            }
            catch (Exception e)
            {
                self.Failure("voice", e);
                return original;
            }
        }

        private static void EnsureMetaXrBindings(object spatializer)
        {
            if (metaXrLookupDone || spatializer == null) return;
            try
            {
                var st = spatializer.GetType();
                var field = EftFieldBinding.Bind(st, "_metaXRAudioSource");
                if (field == null) return; // FakeSpatialAudioSource or non-Meta; retry if MetaSpatialAudioSource appears later
                metaSpatialSourceField = field;
                var mt = field.FieldType;
                metaGainBoostProp = AccessTools.Property(mt, "GainBoostDb");
                metaReverbSendProp = AccessTools.Property(mt, "ReverbSendDb");
                metaXrLookupDone = true;
            }
            catch { }
        }

        private static float ComputeFriendlyExtraBoostDb(float scale)
        {
            return scale > 1.001f ? 20f * Mathf.Log10(scale) : 0f;
        }

        private static void ClearFriendlySpeechState(SavedMetaXrState saved)
        {
            if (saved == null) return;
            saved.FriendlySpeechActive = false;
            saved.HasMetaBoost = false;
            saved.CloseBoostDb = 0f;
            saved.UnscaledPreVol = 0f;
            saved.ActiveClip = null;
            saved.Source = null;
            saved.MetaSrc = null;
        }

        private static void RestoreMetaXrIfModified(BetterSource bs, object metaSrc)
        {
            if (bs == null) return;
            if (!TryGetSavedMetaXr(bs, out var saved)) return;
            if (metaSrc != null && saved.ModifiedByUs)
            {
                try
                {
                    if (metaGainBoostProp != null) metaGainBoostProp.SetValue(metaSrc, saved.OrigGainBoostDb, null);
                    if (metaReverbSendProp != null) metaReverbSendProp.SetValue(metaSrc, saved.OrigReverbSendDb, null);
                    saved.ModifiedByUs = false;
                    bs.UpdateParameters();
                }
                catch { }
            }
            ClearFriendlySpeechState(saved);
        }

        private static void OnSpeechSourceReleased(BetterSource bs)
        {
            if (bs == null) return;
            try
            {
                object spatializer = betterSourceSpatializerField?.GetValue(bs);
                object metaSrc = (spatializer != null && metaSpatialSourceField != null)
                    ? metaSpatialSourceField.GetValue(spatializer)
                    : null;
                RestoreMetaXrIfModified(bs, metaSrc);
            }
            catch
            {
                if (TryGetSavedMetaXr(bs, out var st)) ClearFriendlySpeechState(st);
            }
            try
            {
                bs.ReleaseRequested -= (Action<BetterSource>)OnSpeechSourceReleased;
            }
            catch { }
            savedMetaXrBySourcePtr.Remove(bs.Pointer);
        }

        partial void OnTeammateVoiceScaleChanged()
        {
            float scale = EffectiveTeammateVoiceScale;
            float linScale = Mathf.Clamp01(scale);
            float extraBoostDb = ComputeFriendlyExtraBoostDb(scale);
            for (int i = activeFriendlySpeechStates.Count - 1; i >= 0; i--)
            {
                var saved = activeFriendlySpeechStates[i];
                var bs = saved?.Source;
                if (saved == null || !saved.FriendlySpeechActive || bs == null)
                {
                    activeFriendlySpeechStates.RemoveAt(i);
                    continue;
                }
                try
                {
                    var unitySrc = bs.Source1;
                    bool sameClip = unitySrc != null && unitySrc.isPlaying &&
                                    saved.ActiveClip != null &&
                                    WardrobeIl2CppCompat.SameNative(unitySrc.clip, saved.ActiveClip);
                    if (!sameClip)
                    {
                        ClearFriendlySpeechState(saved);
                        activeFriendlySpeechStates.RemoveAt(i);
                        continue;
                    }

                    float targetPre = scale <= 0.001f ? 0f : saved.UnscaledPreVol * linScale;
                    bs._preEffectsVolume = targetPre;
                    bs.UpdateSourceVolume(1f);
                    if (scale <= 0.001f)
                        unitySrc.volume = 0f;

                    if (saved.HasMetaBoost && saved.ModifiedByUs && saved.MetaSrc != null && metaGainBoostProp != null)
                    {
                        metaGainBoostProp.SetValue(saved.MetaSrc, saved.OrigGainBoostDb + saved.CloseBoostDb + extraBoostDb, null);
                        bs.UpdateParameters();
                    }
                }
                catch
                {
                    ClearFriendlySpeechState(saved);
                    activeFriendlySpeechStates.RemoveAt(i);
                }
            }
        }

        // EFT's CreateSpeechSource copies Head.localRotation into world transform.rotation (and
        // TransformPositionTracker only tracks position, never rotation), while PlaySpeechFromTime applies
        // DirectivityIntensity=0.5f + indoor MetaXR room acoustics. For close-range friendly escorts this made
        // 1.4-5m speech sound off-axis and recessed/distant. Keep full 3D HRTF directionality (spatialBlend=1,
        // HrtfIntensity=1) and authentic door/wall occlusion, restore exact saved MetaXR state on every reuse
        // and OnReleased (zero pooled pollution to enemies/far lines), and apply a conservative headroom-safe
        // direct presence boost (+4.5dB -> +1.5dB) with tamed indoor reverb only on verified playing escort speech.
        private static void AfterPlayerPlaySpeechFromTime(Player __instance, TaggedClip __0)
        {
            var self = active;
            if (self == null || __instance == null || __0 == null || __0.Clip == null)
                return;
            try
            {
                if (!(SpeechSource?.GetValue(__instance) is BetterSource bs) || bs == null)
                    return;

                // Confirm PlaySpeechFromTime actually committed this clip (did not early-return via IsOutOfProtagonistsRange)
                var unitySrc = bs.Source1;
                if (unitySrc == null || !unitySrc.isPlaying || !WardrobeIl2CppCompat.SameNative(unitySrc.clip, __0.Clip))
                    return;

                object spatializer = betterSourceSpatializerField?.GetValue(bs);
                if (spatializer != null) EnsureMetaXrBindings(spatializer);
                object metaSrc = (spatializer != null && metaSpatialSourceField != null)
                    ? metaSpatialSourceField.GetValue(spatializer)
                    : null;

                // Always restore any prior per-source MetaXR tweaks before deciding whether this playback qualifies.
                RestoreMetaXrIfModified(bs, metaSrc);

                if (__instance.IsYourPlayer || __0.Volume <= 0.0005f)
                    return;

                bool isFriendlyEscort = EchelonRuntime.TryGetMember(__instance.ProfileId, out _) ||
                                        (self.owner != null && self.owner.IsFriendlyActor(__instance.ProfileId, __instance.PlayerBody?.Equipment?.Id.ToString(), __instance));
                if (!isFriendlyEscort)
                    return;

                bool isNonSpeech = __instance.Speaker != null &&
                                   self.speakerActiveTrigger.TryGetValue(__instance.Speaker, out var actTr) &&
                                   IsNonSpeechTrigger(actTr);

                var saved = GetOrCreateSavedMetaXr(bs);
                if (!saved.ReleaseHooked)
                {
                    bs.ReleaseRequested += (Action<BetterSource>)OnSpeechSourceReleased;
                    saved.ReleaseHooked = true;
                }

                float friendlyScale = self.EffectiveTeammateVoiceScale;
                float effLin = Mathf.Clamp01(friendlyScale);
                float curPre = bs._preEffectsVolume;
                saved.UnscaledPreVol = effLin > 0.001f ? (curPre / effLin) : curPre;
                saved.ActiveClip = __0.Clip;
                saved.Source = bs;
                saved.MetaSrc = metaSrc;
                saved.FriendlySpeechActive = true;
                saved.HasMetaBoost = false;
                saved.CloseBoostDb = 0f;
                if (!activeFriendlySpeechStates.Contains(saved))
                    activeFriendlySpeechStates.Add(saved);

                // Skip breath/non-speech triggers cleanly (require known active speech trigger or custom clip name)
                if (isNonSpeech)
                    return;

                var main = self.CurrentWorld()?.MainPlayer;
                if (main == null || main.Transform == null || __instance.Transform == null)
                    return;

                // 1. Sync live head position immediately and remove broken stale-rotation mouth directivity attenuation
                var headOrig = __instance.PlayerBones?.Head?.Original;
                Vector3 headPos = headOrig != null ? headOrig.position : __instance.Position;
                bs.Position = headPos;
                bs.DirectivityIntensity = 0f;

                // 2. Raise direct-to-reverberant ratio using exact saved vanilla baseline (never ratchets across clips)
                if (metaSrc != null && metaGainBoostProp != null && metaReverbSendProp != null)
                {
                    float distM = Vector3.Distance(main.Position, headPos);
                    if (float.IsNaN(distM) || float.IsInfinity(distM)) return;

                    if (!saved.ModifiedByUs)
                    {
                        saved.OrigGainBoostDb = (float)metaGainBoostProp.GetValue(metaSrc, null);
                        saved.OrigReverbSendDb = (float)metaReverbSendProp.GetValue(metaSrc, null);
                    }

                    float closeT = Mathf.Clamp01((distM - 6.0f) / 18.0f);
                    float boostDb = Mathf.Lerp(4.5f, 1.5f, closeT);
                    float extraBoostDb = ComputeFriendlyExtraBoostDb(friendlyScale);
                    float maxCloseRev = Mathf.Lerp(-12.0f, -6.0f, closeT);
                    float targetRev = Mathf.Min(saved.OrigReverbSendDb, maxCloseRev);

                    try
                    {
                        metaGainBoostProp.SetValue(metaSrc, saved.OrigGainBoostDb + boostDb + extraBoostDb, null);
                        metaReverbSendProp.SetValue(metaSrc, targetRev, null);
                        saved.CloseBoostDb = boostDb;
                        saved.HasMetaBoost = true;
                        saved.ModifiedByUs = true;
                        bs.UpdateParameters();
                    }
                    catch
                    {
                        saved.ModifiedByUs = true;
                        RestoreMetaXrIfModified(bs, metaSrc);
                    }
                }
            }
            catch { }
        }

        internal string ResolvePreviewVoiceKey(WardrobeChoice choice, bool treatAsHostileEnemy, out string modeNote)
        {
            modeNote = "";
            if (choice?.Character == null)
            {
                modeNote = "当前槽位处于塔科夫原版状态（未穿戴少前2外观）";
                return null;
            }
            string cid = choice.Character.id ?? "";
            string sid = choice.Skin?.id ?? "";
            if (treatAsHostileEnemy)
            {
                if (cid == "gfl2.voymastina.cn29186") return "gfl2.enemy.voymastina";
                if (cid == "gfl2.alva.cn29186") return "gfl2.enemy.alva";
                if (cid == "gfl2.mosinnagant.cn29186") return "gfl2.enemy.mosinnagant";
                if (cid == "gfl2.ots14.cn29186" && sid == "skin1107402") return "gfl2.enemy.enemy_groza";
            }
            var disp = ResolveVoiceDisposition(null, null, choice);
            switch (disp.Mode)
            {
                case VoiceRouteMode.CustomVoicePack:
                    return disp.VoiceKey;
                case VoiceRouteMode.SilentGuard:
                    modeNote = "该敌方单位按设定为潜行静默单位（战局内无语音）";
                    return null;
                case VoiceRouteMode.NativeHelmetB3:
                case VoiceRouteMode.NativeHelmetB5:
                    modeNote = "该单位使用塔科夫原版男声 + 实时面罩头盔物理滤波（无独立少前2语音包）";
                    return null;
                default:
                    modeNote = "该单位保留塔科夫原版俄语/英语语音透传（无独立少前2语音包）";
                    return null;
            }
        }
    }
}
