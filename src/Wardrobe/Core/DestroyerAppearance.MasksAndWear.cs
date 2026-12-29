using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using Comfort.Common;
using Diz.Skinning;
using EFT;
using EFT.NextObservedPlayer;
using EFT.UI;
using UnityEngine;
#pragma warning disable 0649

namespace Gfl2.Destroyer
{
    public sealed partial class DestroyerAppearance : MonoBehaviour
    {

        private Mesh EnsureGearBakeScratchMesh()
        {
            if (gearBakeScratchMesh == null)
                gearBakeScratchMesh = new Mesh { name = "DestroyerGearBakeScratch" };
            return gearBakeScratchMesh;
        }

        private void Update()
        {
            ExiliumLanguage.RefreshSettings();
            RaidProfilePump.Tick();
            if (skinsMasked) EndSkinMask();
            if (catalog == null) return;
            BundleLease.ReleaseRetired();
            PreviewResources.CommitPending();
            wardrobe?.Tick();
            subtitles?.Tick();
            voiceEvents?.Tick();
            FacialExpressionEngine.Tick();
            echelon?.Tick();
            tacticalHud?.Tick();
            AdaptiveMemoryGovernor.Tick(lastKnownInBattleRaid, Audio);
            if (sync.Tick(CurrentProfile(), enabledConfig.Value ? choiceConfig.Value : "", EffectiveOwnScavSelection() ?? "")) nextRefresh = 0;
            if (pendingPreviewMasks.Count > 0 && !sync.IsPending)
            {
                // A pending spawn is retried by FlushImmediateBinds. Only a mask
                // actually leaving the queue warrants a new global body sweep.
                int masksBefore = pendingPreviewMasks.Count;
                FlushPendingPreviewMasks(false);
                if (pendingPreviewMasks.Count != masksBefore) nextRefresh = 0;
            }
            if (Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + .65f;
            try { Refresh(); }
            catch (Exception e) { WarnOnce("refresh:" + e.GetType().Name, "Appearance refresh: " + e); }
        }

        private void Refresh(string requestedPreview = null)
        {
            FlushPendingPreviewMasks(false);
            seen.Clear(); liveBodies.Clear(); activeLods.Clear();
            var profile = CurrentProfile();
            GameWorld world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            bool inBattleRaid = world != null && !Gfl2Cast.Is<HideoutGameWorld>(world);
            lastKnownInBattleRaid = inBattleRaid;
            if (!inBattleRaid)
                TrySettlePerformanceProfileAtBoundary(world == null);
            if (inBattleRaid && !Gfl2Ref.Same(world, lastPrefetchedRaidWorld))
            {
                lastPrefetchedRaidWorld = world;
                wasInBattleRaid = true;
                // Keep already-loaded squad packs pinned across ReleaseForRaid -> GameStarted -> escort spawn
                // so bridge unload does not discard and immediately reload ~1.4 GiB of ColorViews (1.7s spawn hitch).
                raidHandoffPinUntil = Time.unscaledTime + 90f;
                raidHandoffGameStartedSeen = false;
                PrefetchRaidSquadMeshPacks();
            }
            else if (!inBattleRaid && (wasInBattleRaid || !ReferenceEquals(lastPrefetchedRaidWorld, null)))
            {
                // Use ReferenceEquals + bool flag: GameWorld is a UnityEngine.Object, so `!= null` returns false
                // once EFT destroys the raid GameWorld on scene unload (Unity fake-null trap).
                wasInBattleRaid = false;
                lastPrefetchedRaidWorld = null;
                raidHandoffPinUntil = -1f;
                raidHandoffGameStartedSeen = false;
                raidHandoffPins.Clear();
                SkinMeshPack.PruneCache();
                Audio?.ReleaseIdleRaidCache();
            }
            if (inBattleRaid && !raidHandoffGameStartedSeen && Rendering.RaidWorldReady.IsBattleRaid)
            {
                raidHandoffGameStartedSeen = true;
                raidHandoffPinUntil = Time.unscaledTime + 20f;
            }
            if (world == null && profile != null)
            {
                // Use the current UI owner even when another page has hidden the menu.
                // During UI creation or teardown the stock link may not be populated yet.
                var ui = CommonUI.Instantiated ? CommonUI.Instance : null;
                var menu = ui != null ? ui.MenuScreen : null;
                if (menu == null) menu = UnityEngine.Object.FindObjectOfType<MenuScreen>();
                if (menu != null && menu.isActiveAndEnabled)
                {
                    var mView = menu.GetComponentInChildren<PlayerModelView>(true);
                    if (mView != null && mView.gameObject.activeInHierarchy)
                    {
                        if (mView.LoadingComplete && mView.ModelPlayerPoser != null && mView.ModelPlayerPoser.gameObject.activeSelf)
                        {
                            menuModelFaultSince = 0f; menuModelRetryCount = 0;
                        }
                        else if (!mView.LoadingComplete && PreviewCancel?.GetValue(mView) == null &&
                                 mView.name != "MainMenuPlayerModelView" && mView.transform.parent?.name != "MainMenuPlayerModelView" &&
                                 (mView.ModelPlayerPoser == null || !mView.ModelPlayerPoser.gameObject.activeSelf))
                        {
                            if (menuModelFaultSince <= 0f) menuModelFaultSince = Time.unscaledTime;
                            else if (Time.unscaledTime - menuModelFaultSince >= 4.5f && menuModelRetryCount < 2)
                            {
                                menuModelRetryCount++; menuModelFaultSince = Time.unscaledTime;
                                try
                                {
                                    var showTask = mView.Show(PresentedProfile(profile));
                                    showTask?.ContinueWith((Il2CppSystem.Action<Il2CppSystem.Threading.Tasks.Task>)(t => { var _ = t?.Exception; }));
                                }
                                catch { }
                            }
                        }
                        else
                        {
                            menuModelFaultSince = 0f;
                        }
                    }
                }
            }
            actors?.Refresh(world);
            Player self = world != null ? world.MainPlayer : null;
            if (self == null && Gfl2Cast.Is<HideoutGameWorld>(world)) self = UnityEngine.Object.FindObjectOfType<HideoutPlayer>();
            if (self != null && !bodies.ContainsKey(self.PlayerBody.GetInstanceID())) TrackBody(self.PlayerBody, self.ProfileId, true, false);
            if (world != null && world.RegisteredPlayers != null)
            {
                foreach (var actor in world.RegisteredPlayers)
                {
                    if (actor == null || Gfl2Ref.Same(actor, self) || string.IsNullOrEmpty(actor.ProfileId) || actor.PlayerBody == null) continue;
                    var body = actor.PlayerBody;
                    if (!bodies.TryGetValue(body.GetInstanceID(), out var registered) || registered.Portrait || registered.ProfileId != actor.ProfileId)
                        TrackBody(body, actor.ProfileId, false, false);
                }
            }
            Exception previewFailure = null;
            // Dispose hooks can be skipped when a scene is torn down. Forget fake-null
            // Unity objects by their saved key, never by calling GetInstanceID on them.
            expiredBodyIds.Clear();
            foreach (var entry in bodies)
            {
                var owner = entry.Value;
                if (owner?.Body == null) { expiredBodyIds.Add(entry.Key); continue; }
                var selection = SelectionFor(owner, profile);
                if (catalog.Find(selection) == null) continue;
                try { UpdateBody(owner.Body, owner.Portrait ? "character screen" : "raid", catalog.Get(selection)); }
                catch (Exception e)
                {
                    ClearBody(owner.Body);
                    WarnOnce("apply:" + selection + ":" + e.GetType().Name, "Could not apply " + selection + " to this body: " + e.GetBaseException().Message);
                    // Only a failed bind on the visible escort portrait invalidates a
                    // pending choice. Other bodies can use the same skin in the background.
                    if (requestedPreview != null && selection == requestedPreview && owner.Portrait &&
                        wardrobe?.IsEscortRefitBody(owner.Body) == true && owner.Body.gameObject.activeInHierarchy)
                        previewFailure = e;
                }
            }
            foreach (int id in expiredBodyIds)
            {
                bodies.Remove(id);
                ForgetBodyState(id);
            }
            expiredBodyIds.Clear();
            remove.Clear();
            foreach (var pair in changed)
                if (!seen.Contains(pair.Key)) { RestoreChange(pair.Value); remove.Add(pair.Key); }
            foreach (int key in remove) changed.Remove(key);
            remove.Clear();
            foreach (var kv in originals) if (!liveBodies.Contains(kv.Key) || !kv.Value.Alive) { EndSignaturePreview(kv.Value); kv.Value.Dispose(); remove.Add(kv.Key); }
            foreach (int key in remove)
            {
                covenantBracelets.RemoveBody(key);
                originals.Remove(key); bodyPacks.Remove(key); bodyPlayers.Remove(key); bodyRenderers.Remove(key); bodyVisibleFrame.Remove(key);
                bodyObserved.Remove(key);
                if (bodies.TryGetValue(key, out var exOwner) && exOwner != null) { exOwner.NextWearScan = 0f; exOwner.InvalidateFastBind(); }
            }
            expiredWear.Clear();
            var mount = default(WeaponMaskScan);
            foreach (var kv in hiddenWear)
            {
                var wBody = kv.Value.Body;
                int wid = wBody != null ? wBody.GetInstanceID() : 0;
                bodyPacks.TryGetValue(wid, out var wPack);
                bool wForceHideWeapons = wPack?.Policy != null && wPack.Policy.hideAllWeapons;
                bool wShowGear = !wForceHideWeapons && ShouldShowWornGearForBody(wBody, wPack);
                if (kv.Key == null || wShowGear || wBody == null ||
                    (!liveBodies.Contains(wid) && !pendingImmediateBodies.Contains(wid)) ||
                    (kv.Value.IsWeaponSlot && ShouldReleaseWeaponMask(kv.Key, kv.Value, ref mount)))
                {
                    if (kv.Key != null && kv.Key.forceRenderingOff) kv.Key.forceRenderingOff = kv.Value.SavedForceOff;
                    expiredWear.Add(kv.Key);
                }
                else if (!kv.Key.forceRenderingOff)
                {
                    kv.Key.forceRenderingOff = true;
                }
            }
            foreach (var obj in expiredWear)
            {
                hiddenWear.Remove(obj);
                hiddenWeaponRenderers.Remove(obj);
            }
            expiredWear.Clear();
            foreach (var kv in hiddenSkinLods)
            {
                var sBody = kv.Value.Body;
                int sid = sBody != null ? sBody.GetInstanceID() : 0;
                if (kv.Key == null || sBody == null || (!liveBodies.Contains(sid) && !pendingImmediateBodies.Contains(sid)))
                {
                    if (kv.Key != null && kv.Key.forceRenderingOff) kv.Key.forceRenderingOff = kv.Value.SavedForceOff;
                    expiredWear.Add(kv.Key);
                }
                else if (!kv.Key.forceRenderingOff)
                {
                    kv.Key.forceRenderingOff = true;
                }
            }
            foreach (var obj in expiredWear) hiddenSkinLods.Remove(obj);
            remove.Clear(); foreach (var kv in nativeLods) if (!activeLods.Contains(kv.Key)) { kv.Value.Restore(); remove.Add(kv.Key); }
            foreach (int key in remove) nativeLods.Remove(key);
            NativeHeadLighting.AppearanceVisible = liveBodies.Count > 0;
            retainedPacks.Clear(); foreach (var edit in changed.Values) retainedPacks.Add(edit.Pack);
            HashSet<string> activePins = null;
            if (inBattleRaid && raidHandoffPinUntil > Time.unscaledTime)
            {
                CollectActiveSquadChoiceIds(raidHandoffPins);
                if (raidHandoffPins.Count > 0) activePins = raidHandoffPins;
            }
            catalog.Retain(retainedPacks, !inBattleRaid, activePins);
            // Finish the sweep before reporting a failed preview to the picker.
            if (previewFailure != null)
                throw new InvalidOperationException("Could not bind escort preview " + requestedPreview, previewFailure);
        }

        private void MaskPendingPreview(PlayerBody body)
        {
            if (body == null) return;
            int id = body.GetInstanceID();
            if (originals.ContainsKey(id) || pendingPreviewMasks.ContainsKey(id)) return;
            var mask = new PendingPreviewMask { Body = body, ExpireAt = Time.unscaledTime + 0.65f };
            tempRenderers.Clear();
            body.GetComponentsInChildren(true, tempRenderers);
            for (int i = 0; i < tempRenderers.Count; i++)
            {
                var r = tempRenderers[i];
                if (r == null || changed.ContainsKey(r.GetInstanceID()) || dedicatedSkins.ContainsKey(r) || hiddenWear.ContainsKey(r) || hiddenSkinLods.ContainsKey(r)) continue;
                // Preview setup may precede SlotViews registration.
                var loot = WearLootRoots.FindLoot(r.GetComponentInParent<global::DressItem>(true));
                if (loot != null && r.transform.IsChildOf(loot)) continue;
                if (r.name != null && (r.name.StartsWith("InnerCovenant", StringComparison.Ordinal) || r.name.StartsWith("OuterPledge", StringComparison.Ordinal))) continue;
                mask.Hide(r);
            }
            if (mask.Renderers.Count > 0) pendingPreviewMasks[id] = mask;
        }

        private void UnmaskPendingPreview(int bodyId)
        {
            if (pendingPreviewMasks.TryGetValue(bodyId, out var mask))
            {
                mask.Restore();
                pendingPreviewMasks.Remove(bodyId);
            }
        }

        private void MaskPendingSpawn(PlayerBody body)
        {
            if (body == null) return;
            int id = body.GetInstanceID();
            if (originals.ContainsKey(id) || pendingPreviewMasks.ContainsKey(id)) return;
            var mask = new PendingPreviewMask { Body = body, ExpireAt = Time.unscaledTime + 2.0f };
            if (body.BodySkins != null)
            {
                bool headOnlySpawn = bodies.TryGetValue(id, out var spOwner) &&
                    SelectedPack(spOwner, CurrentProfile())?.Policy?.headOnlyMode == true;
                foreach (var kv in body.BodySkins)
                {
                    if ((int)kv.Key == 3 || (headOnlySpawn && (int)kv.Key != 2) || kv.Value == null || kv.Value._lods == null) continue;
                    foreach (var lod in kv.Value._lods)
                    {
                        var r = lod == null ? null : lod.SkinnedMeshRenderer;
                        if (r == null || changed.ContainsKey(r.GetInstanceID()) || dedicatedSkins.ContainsKey(r) || hiddenWear.ContainsKey(r) || hiddenSkinLods.ContainsKey(r)) continue;
                        mask.Hide(r);
                    }
                }
            }
            if (mask.Renderers.Count > 0) pendingPreviewMasks[id] = mask;
        }

        private void FlushPendingPreviewMasks(bool force)
        {
            if (pendingPreviewMasks.Count == 0) return;
            float now = Time.unscaledTime;
            remove.Clear();
            foreach (var kv in pendingPreviewMasks)
            {
                bool stillWaitingSpawn = pendingImmediateBodies.Contains(kv.Key);
                if (force || kv.Value.Body == null || (!sync.IsPending && !stillWaitingSpawn) || now >= kv.Value.ExpireAt || originals.ContainsKey(kv.Key))
                {
                    kv.Value.Restore();
                    remove.Add(kv.Key);
                }
            }
            for (int i = 0; i < remove.Count; i++) pendingPreviewMasks.Remove(remove[i]);
        }

        internal void PreviewLoaded(PlayerModelView view)
        {
            var body = view.PlayerBody;
            string mmProfileId = AppearanceLifecycle.MatchmakerPreviewOwner(view);
            if (body != null)
            {
                if (!bodies.TryGetValue(body.GetInstanceID(), out var owner))
                {
                    TrackBody(body, mmProfileId, false, true);
                    bodies.TryGetValue(body.GetInstanceID(), out owner);
                }
                if (owner != null)
                {
                    owner.PreviewProfile = !string.IsNullOrEmpty(mmProfileId) ? mmProfileId :
                        (view.GetComponentInParent<EquipmentBuildsScreen>() != null ? WarehouseProfile()?.Id : null);
                    if (!string.IsNullOrEmpty(mmProfileId)) owner.ProfileId = mmProfileId;
                }
                UnmaskPendingPreview(body.GetInstanceID());
                RebindBody(body);
                if (!string.IsNullOrEmpty(mmProfileId) && !originals.ContainsKey(body.GetInstanceID()) && sync.IsPending)
                {
                    MaskPendingPreview(body);
                    nextRefresh = 0;
                }
            }
            else
            {
                RebindBody(body);
            }
        }

        internal void TrackBody(PlayerBody body, string profileId, bool own, bool portrait, bool isCorpse = false)
        {
            if (body == null || catalog == null) return;
            if (!isCorpse && !portrait && body.GetComponentInParent<EFT.Interactive.Corpse>() != null) isCorpse = true;
            if (string.IsNullOrEmpty(profileId))
            {
                var corpse = body.GetComponentInParent<EFT.Interactive.Corpse>();
                profileId = corpse != null ? corpse.PlayerProfileID : AppearanceLifecycle.VisualOwner(body);
                if (corpse != null) { portrait = false; isCorpse = true; }
            }
            if (isCorpse) portrait = false;
            int id = body.GetInstanceID();
            if (bodies.TryGetValue(id, out var previous) && (previous.Portrait != portrait || previous.ProfileId != profileId || previous.IsCorpse != isCorpse)) ForgetBody(body);
            var hostPlayer = !portrait && !isCorpse ? body.GetComponentInParent<Player>() : null;
            if (hostPlayer != null && !own)
            {
                var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
                if (world != null) actors?.ObserveImmediate(hostPlayer, world);
            }
            var owner = new BodyOwner { Body = body, ProfileId = profileId, Own = own, Portrait = portrait, IsCorpse = isCorpse, DeadSince = isCorpse ? Time.unscaledTime : 0f, WasDead = isCorpse };
            bodies[id] = owner;
            if (!portrait && !isCorpse) Audio?.Track(hostPlayer);
            if (!portrait)
            {
                spawnGuardUntil[id] = Time.unscaledTime + 5.0f;
                pendingImmediateBodies.Add(id);
                if (Selected(owner, CurrentProfile()))
                {
                    HideIncompatibleWear(body);
                    MaskPendingSpawn(body);
                }
            }
            RebindBody(body);
        }

        private void CollectActiveSquadChoiceIds(HashSet<string> target)
        {
            target.Clear();
            bool? scavRaid = null;
            // A Scav raid has no local PMC escort squad. Use the live character
            // first and the confirmed raid side while that character is loading.
            // Unknown sides retain the original conservative prefetch set.
            var main = lastPrefetchedRaidWorld != null ? lastPrefetchedRaidWorld.MainPlayer : null;
            if (main != null)
            {
                var side = main.Side;
                if (side == EPlayerSide.Savage) scavRaid = true;
                else if (side == EPlayerSide.Usec || side == EPlayerSide.Bear) scavRaid = false;
            }
            else if (application != null)
            {
                try
                {
                    var settings = Gfl2Cast.As<RaidSettings>(EftReflectionBindings.TarkovAppRaidSettingsField?.GetValue(application));
                    if (settings?.Side == ESideType.Savage) scavRaid = true;
                    else if (settings?.Side == ESideType.Pmc) scavRaid = false;
                }
                catch { }
            }
            if (scavRaid != true && enabledConfig != null && enabledConfig.Value && !string.IsNullOrEmpty(choiceConfig?.Value))
                target.Add(choiceConfig.Value);
            if (scavRaid != false)
            {
                string ownScav = EffectiveOwnScavSelection();
                if (!string.IsNullOrEmpty(ownScav)) target.Add(ownScav);
            }
            if (scavRaid == true) return;
            if (Assignments != null)
            {
                for (int seat = 1; seat <= WardrobeAssignments.EscortSeats; seat++)
                {
                    var slot = EchelonSettings.GetSlot(seat);
                    if (slot == null || !slot.DeployEnabled) continue;
                    var pool = Assignments.GetCustomPool("escort." + seat);
                    if (pool != null && pool.Length > 0 && !string.IsNullOrEmpty(pool[0]))
                        target.Add(pool[0]);
                }
            }
        }

        private void PrefetchRaidSquadMeshPacks()
        {
            if (catalog == null) return;
            try
            {
                var squadIds = new HashSet<string>(StringComparer.Ordinal);
                CollectActiveSquadChoiceIds(squadIds);
                foreach (var cid in squadIds)
                    catalog.Prefetch(cid);
                if (squadIds.Count > 0)
                Audio?.PrewarmForSquad(catalog, squadIds);
                if (Assignments != null && PerformanceProfile.EnableEnemyAppearances && !AdaptiveMemoryGovernor.ShouldPauseOptionalPrefetch)
                {

                    // Also warm the most frequent raid enemy roles (Scav / PMC) after squad slots
                    // The budget counts physical mesh packs. Multiple variants share the
                    // same file. Resolve canonical keys so custom and original rules apply.
                    string[] commonRoles = { "assault", "pmcUSEC", "pmcBEAR" };
                    var requested = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    int enemyBudget = 4;
                    for (int ei = 0; ei < commonRoles.Length && enemyBudget > 0; ei++)
                    {
                        string key = Assignments.NamedRole(commonRoles[ei]);
                        if (string.IsNullOrEmpty(key)) continue;
                        var mode = Assignments.GetEnemyMode(key);
                        if (mode == EnemyAssignmentMode.Original) continue;
                        string[] pool = mode == EnemyAssignmentMode.Custom
                            ? Assignments.GetCustomPool(key)
                            : Assignments.GetDefaultPool(key);
                        if (pool == null) continue;
                        int taken = 0;
                        for (int pi = 0; pi < pool.Length && taken < 2 && enemyBudget > 0; pi++)
                        {
                            if (string.IsNullOrEmpty(pool[pi]) || !catalog.PrefetchDistinct(pool[pi], requested)) continue;
                            taken++;
                            enemyBudget--;
                        }
                    }
                }
            }
            catch { }
        }

        internal void RebindBody(PlayerBody body)
        {
            if (body == null || catalog == null || !bodies.TryGetValue(body.GetInstanceID(), out var owner)) return;
            int id = body.GetInstanceID();
            owner.NextWearScan = 0f;
            owner.InvalidateFastBind();
            try
            {
                if (Selected(owner, CurrentProfile()))
                {
                    HideIncompatibleWear(body);
                    bool ready = UpdateBody(body, owner.Portrait ? "character screen" : "raid", SelectedPack(owner, CurrentProfile()));
                    if (ready) pendingImmediateBodies.Remove(id);
                    else if (!owner.Portrait) { pendingImmediateBodies.Add(id); MaskPendingSpawn(body); }
                    lastPose = -1;
                }
                nextRefresh = 0;
            }
            catch (Exception e) { WarnOnce("bind:" + e.GetType().Name, "Character creation binding: " + e); }
        }

        private void FlushImmediateBinds()
        {
            if (catalog == null) return;
            if (pendingImmediateBodies.Count > 0)
            {
                var profile = CurrentProfile();
                tempImmediateIds.Clear();
                foreach (int id in pendingImmediateBodies) tempImmediateIds.Add(id);
                for (int i = 0; i < tempImmediateIds.Count; i++)
                {
                    int id = tempImmediateIds[i];
                    if (!bodies.TryGetValue(id, out var owner) || owner.Body == null) { pendingImmediateBodies.Remove(id); continue; }
                    string sel = SelectionFor(owner, profile);
                    if (catalog.Find(sel) == null)
                    {
                        UnmaskPendingPreview(id);
                        pendingImmediateBodies.Remove(id);
                        continue;
                    }
                    try
                    {
                        HideIncompatibleWear(owner.Body);
                        if (UpdateBody(owner.Body, owner.Portrait ? "character screen" : "raid", catalog.Get(sel)))
                            pendingImmediateBodies.Remove(id);
                        else
                            MaskPendingSpawn(owner.Body);
                    }
                    catch { pendingImmediateBodies.Remove(id); }
                }
            }
            if (spawnGuardUntil.Count > 0)
            {
                float now = Time.unscaledTime;
                tempImmediateIds.Clear();
                foreach (var kv in spawnGuardUntil)
                {
                    if (now >= kv.Value || !bodies.TryGetValue(kv.Key, out var owner) || owner.Body == null)
                    {
                        tempImmediateIds.Add(kv.Key);
                        continue;
                    }
                    // Expiry runs even when gear is shown. A stale guard also disables
                    // the large hidden-wear list's normal four-frame scan interval.
                    if (showWornGear.Value) continue;
                    if (originals.ContainsKey(kv.Key) || pendingImmediateBodies.Contains(kv.Key))
                    {
                        HideIncompatibleWear(owner.Body);
                    }
                }
                for (int i = 0; i < tempImmediateIds.Count; i++) spawnGuardUntil.Remove(tempImmediateIds[i]);
            }
        }

        private void ForgetBodyState(int id)
        {
            FacialExpressionEngine.ReleaseRaidFace(id);
            covenantBracelets.RemoveBody(id);
            UnmaskPendingPreview(id);
            if (bodies.TryGetValue(id, out var clearedOwner) && clearedOwner != null) { clearedOwner.NextWearScan = 0f; clearedOwner.InvalidateFastBind(); }
            pendingImmediateBodies.Remove(id);
            spawnGuardUntil.Remove(id);
            bodyPacks.Remove(id);
            bodyPlayers.Remove(id);
            bodyObserved.Remove(id);
            bodyRenderers.Remove(id);
            bodyVisibleFrame.Remove(id);
        }

        private void ClearBody(PlayerBody body)
        {
            int id = body.GetInstanceID();
            ForgetBodyState(id);
            remove.Clear(); foreach (var kv in changed) if (kv.Value.Owner == body) { RestoreChange(kv.Value); remove.Add(kv.Key); }
            foreach (int key in remove) changed.Remove(key);
            if (originals.TryGetValue(id, out var rig)) { EndSignaturePreview(rig); rig.Dispose(); originals.Remove(id); }
            RestoreCommanderHeadGearSlots(body);
            expiredWear.Clear();
            foreach (var kv in hiddenWear)
            {
                if (kv.Key == null) { expiredWear.Add(kv.Key); continue; }
                if (kv.Value.Body == body || (body != null && kv.Key.transform.IsChildOf(body.transform)))
                {
                    if (kv.Key.forceRenderingOff) kv.Key.forceRenderingOff = kv.Value.SavedForceOff;
                    expiredWear.Add(kv.Key);
                }
            }
            foreach (var r in expiredWear)
            {
                hiddenWear.Remove(r);
                hiddenWeaponRenderers.Remove(r);
            }
            expiredWear.Clear();
            foreach (var kv in hiddenSkinLods)
            {
                if (kv.Key == null) { expiredWear.Add(kv.Key); continue; }
                if (kv.Value.Body == body || (body != null && kv.Key.transform.IsChildOf(body.transform)))
                {
                    if (kv.Key.forceRenderingOff) kv.Key.forceRenderingOff = kv.Value.SavedForceOff;
                    expiredWear.Add(kv.Key);
                }
            }
            foreach (var r in expiredWear) hiddenSkinLods.Remove(r);
            remove.Clear(); foreach (var kv in nativeLods) if (kv.Value.Group == null || (body != null && kv.Value.Group.transform.IsChildOf(body.transform))) { kv.Value.Restore(); remove.Add(kv.Key); }
            foreach (int key in remove) nativeLods.Remove(key);
            NativeHeadLighting.AppearanceVisible = changed.Count > 0;
        }

        internal void EnforceBodyMaskImmediate(PlayerBody body)
        {
            if (ReferenceEquals(body, null)) return;
            int id = body.GetInstanceID();
            foreach (var kv in changed)
            {
                var ch = kv.Value;
                if (ch.Owner == body && ch.Dedicated != null)
                    ch.Dedicated.ReconcileExternalCullingChange();
            }
            bool forceHideWeapons = bodyPacks.TryGetValue(id, out var pack) && pack?.Policy != null && pack.Policy.hideAllWeapons;
            foreach (var kv in hiddenSkinLods)
            {
                if (kv.Key != null && kv.Value.Body == body && !kv.Key.forceRenderingOff)
                    kv.Key.forceRenderingOff = true;
            }
            if (!ShouldShowWornGearForBody(body, pack) || forceHideWeapons)
            {
                var mount = default(WeaponMaskScan);
                foreach (var kv in hiddenWear)
                {
                    if (kv.Key != null && kv.Value.Body == body && !kv.Key.forceRenderingOff &&
                        (!kv.Value.IsWeaponSlot || !ShouldReleaseWeaponMask(kv.Key, kv.Value, ref mount)))
                        kv.Key.forceRenderingOff = true;
                }
            }
            if (pendingPreviewMasks.TryGetValue(id, out var pm) && pm != null)
            {
                foreach (var r in pm.Renderers.Keys)
                {
                    if (r != null && !r.forceRenderingOff) r.forceRenderingOff = true;
                }
            }
        }

        private bool IsLocalSelfOrPreviewBody(PlayerBody body)
        {
            if (ReferenceEquals(body, null)) return false;
            int id = body.GetInstanceID();
            var profile = CurrentProfile();
            if (bodies.TryGetValue(id, out var owner) && owner != null)
            {
                if (owner.Portrait) return IsOwnPortraitBody(owner, profile);
                if (owner.Own) return true;
                if (!string.IsNullOrEmpty(owner.ProfileId) && IsSelfProfile(owner.ProfileId)) return true;
            }
            if (bodyPlayers.TryGetValue(id, out var pl) && pl != null && pl.IsYourPlayer) return true;
            var parentPl = body.GetComponentInParent<Player>();
            if (parentPl != null && parentPl.IsYourPlayer) return true;
            return IsOwnView(body, profile);
        }

        private bool ShouldShowWornGearForBody(PlayerBody body, AppearancePack pack = null)
        {
            if (showWornGear != null && showWornGear.Value) return true;
            if (ReferenceEquals(body, null)) return false;
            if (pack == null)
            {
                int id = body.GetInstanceID();
                if (!bodyPacks.TryGetValue(id, out pack) && bodies.TryGetValue(id, out var owner) && owner != null)
                    pack = SelectedPack(owner, CurrentProfile());
            }
            return pack?.Policy != null && pack.Policy.wearTarkovGear && IsLocalSelfOrPreviewBody(body);
        }

        private void UnhideBodyWearRenderers(PlayerBody body)
        {
            if (ReferenceEquals(body, null) || hiddenWear.Count == 0) return;
            expiredWear.Clear();
            foreach (var kv in hiddenWear)
            {
                if (kv.Key == null) { expiredWear.Add(kv.Key); continue; }
                if (kv.Value.Body == body)
                {
                    if (kv.Key.forceRenderingOff) kv.Key.forceRenderingOff = kv.Value.SavedForceOff;
                    expiredWear.Add(kv.Key);
                }
            }
            for (int i = 0; i < expiredWear.Count; i++)
            {
                hiddenWear.Remove(expiredWear[i]);
                hiddenWeaponRenderers.Remove(expiredWear[i]);
            }
        }

        private static Transform ResolveBodyStageRoot(PlayerBody body)
        {
            if (body == null) return null;
            Transform cur = body.transform;
            while (cur.parent != null)
            {
                if (cur.GetComponent<global::MenuPlayerPoser>() != null) return cur;
                cur = cur.parent;
            }
            return cur;
        }

        private static bool IsSlotNodeActive(GameObject go, Transform bodyRoot, Transform stageRoot)
        {
            if (go == null) return false;
            Transform cur = go.transform;
            while (cur != null && cur != bodyRoot && cur != stageRoot && cur.parent != null)
            {
                if (!cur.gameObject.activeSelf) return false;
                cur = cur.parent;
            }
            return true;
        }

        // EFT can notify observers after clearing the model but before clearing cached renderers.
        private static bool HasWearModel(PlayerBody.SlotView view) =>
            view != null && (view._model != null || view.ParentedModel?.Value != null);

        private bool HasActiveSlotRenderers(PlayerBody body, EFT.InventoryLogic.EquipmentSlot slot)
        {
            if (body?.SlotViews == null || !body.SlotViews.TryGetByKey(slot, out var v) || !HasWearModel(v)) return false;
            Transform bodyRoot = body.transform;
            Transform stageRoot = ResolveBodyStageRoot(body);
            if (v._model != null && IsSlotNodeActive(v._model, bodyRoot, stageRoot)) return true;
            var parented = v.ParentedModel?.Value;
            if (parented != null && IsSlotNodeActive(parented, bodyRoot, stageRoot)) return true;
            if (v.Dresses != null)
            {
                for (int i = 0; i < v.Dresses.Length; i++)
                    if (v.Dresses[i] != null && IsSlotNodeActive(v.Dresses[i].gameObject, bodyRoot, stageRoot)) return true;
            }
            if (v._renderers != null)
            {
                for (int i = 0; i < v._renderers.Length; i++)
                    if (v._renderers[i] != null && v._renderers[i].enabled && IsSlotNodeActive(v._renderers[i].gameObject, bodyRoot, stageRoot)) return true;
            }
            return false;
        }

        private static bool ContainsAnyKeyword(string text, params string[] keywords)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < keywords.Length; i++)
                if (text.IndexOf(keywords[i], StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        // Both Unity and the IL2CPP list overload replace the result list. A
        // compound rig can have several independent Dress trees in one slot.
        private static void AppendDressRenderers<T>(Component dress, GameObject scannedRoot, List<T> output) where T : Renderer
        {
            if (scannedRoot != null && dress.transform.IsChildOf(scannedRoot.transform)) return;
            var found = dress.GetComponentsInChildren<T>(true);
            if (found == null) return;
            int previous = output.Count;
            for (int i = 0; i < found.Length; i++)
            {
                var renderer = found[i];
                if (renderer == null) continue;
                int j = 0;
                while (j < previous && !Gfl2Ref.Same(renderer, output[j])) j++;
                if (j == previous) output.Add(renderer);
            }
        }

        private static void ExcludeLootRenderers<T>(PlayerBody.SlotView slot, List<T> renderers) where T : Renderer
        {
            if (renderers.Count == 0) return;
            var loot = new WearLootRoots(slot);
            for (int i = renderers.Count - 1; i >= 0; i--)
                if (renderers[i] == null || loot.Contains(renderers[i])) renderers.RemoveAt(i);
        }

        private bool TryInspectActiveSlotGear(PlayerBody body, EFT.InventoryLogic.EquipmentSlot slot, out float maxMeshSpan, out string combinedNames)
        {
            maxMeshSpan = 0f;
            combinedNames = string.Empty;
            if (body?.SlotViews == null || !body.SlotViews.TryGetByKey(slot, out var v) || !HasWearModel(v)) return false;
            Transform bodyRoot = body.transform;
            Transform stageRoot = ResolveBodyStageRoot(body);
            gearInspectRenderers.Clear();
            GameObject rootGo = v._model != null && IsSlotNodeActive(v._model, bodyRoot, stageRoot) ? v._model :
                (v.ParentedModel?.Value != null && IsSlotNodeActive(v.ParentedModel.Value, bodyRoot, stageRoot) ? v.ParentedModel.Value : null);
            if (rootGo != null)
            {
                combinedNames = rootGo.name ?? string.Empty;
                rootGo.GetComponentsInChildren(true, gearInspectRenderers);
            }
            if (v.Dresses != null)
            {
                for (int i = 0; i < v.Dresses.Length; i++)
                {
                    var d = v.Dresses[i];
                    if (d == null || !IsSlotNodeActive(d.gameObject, bodyRoot, stageRoot)) continue;
                    if (combinedNames.Length == 0) combinedNames = d.name ?? string.Empty;
                    AppendDressRenderers(d, rootGo, gearInspectRenderers);
                }
            }
            if (gearInspectRenderers.Count == 0 && v._renderers != null)
            {
                for (int i = 0; i < v._renderers.Length; i++)
                {
                    var r = v._renderers[i];
                    if (r != null && r.enabled && IsSlotNodeActive(r.gameObject, bodyRoot, stageRoot)) gearInspectRenderers.Add(r);
                }
            }
            ExcludeLootRenderers(v, gearInspectRenderers);
            if (gearInspectRenderers.Count == 0) return false;

            int validRendererCount = 0;
            for (int i = 0; i < gearInspectRenderers.Count; i++)
            {
                var r = gearInspectRenderers[i];
                if (r == null || !r.enabled || !IsSlotNodeActive(r.gameObject, bodyRoot, stageRoot)) continue;
                validRendererCount++;
                if (combinedNames.Length < 160) combinedNames += "|" + r.name;
                Mesh m = null;
                if (Gfl2Cast.Is<SkinnedMeshRenderer>(r, out var smr)) m = smr.sharedMesh;
                else
                {
                    var mf = r.GetComponent<MeshFilter>();
                    if (mf != null) m = mf.sharedMesh;
                }
                if (m != null)
                {
                    Vector3 sz = m.bounds.size;
                    float span = Mathf.Max(sz.x, Mathf.Max(sz.y, sz.z));
                    if (span > maxMeshSpan) maxMeshSpan = span;
                }
            }
            return validRendererCount > 0;
        }

        private bool EvaluateSkinnedMeshHasPauldrons(SkinnedMeshRenderer smr, Mesh mesh)
        {
            var bones = smr.bones;
            if (bones == null || bones.Length == 0) return false;
            int lUpperIdx = -1, rUpperIdx = -1;
            bool hasLowerTorsoBone = false;
            for (int i = 0; i < bones.Length; i++)
            {
                var b = bones[i];
                if (b == null) continue;
                string bn = b.name;
                if (bn == "Base HumanLUpperarm") lUpperIdx = i;
                else if (bn == "Base HumanRUpperarm") rUpperIdx = i;
                else if (bn == "Base HumanPelvis" || bn == "Base HumanSpine1" || bn == "Base HumanSpine2")
                    hasLowerTorsoBone = true;
            }
            if (lUpperIdx < 0 && rUpperIdx < 0) return false;

            if (mesh.isReadable)
            {
                try
                {
                    var weights = mesh.boneWeights;
                    var verts = mesh.vertices;
                    var bindposes = mesh.bindposes;
                    if (weights != null && verts != null && bindposes != null &&
                        weights.Length == verts.Length && verts.Length > 0 &&
                        (lUpperIdx < 0 || lUpperIdx < bindposes.Length) &&
                        (rUpperIdx < 0 || rUpperIdx < bindposes.Length))
                    {
                        Matrix4x4 bpL = lUpperIdx >= 0 ? bindposes[lUpperIdx] : Matrix4x4.identity;
                        Matrix4x4 bpR = rUpperIdx >= 0 ? bindposes[rUpperIdx] : Matrix4x4.identity;
                        pauldronAlongScratch.Clear();
                        int strongCount = 0;
                        for (int vi = 0; vi < weights.Length; vi++)
                        {
                            var bw = weights[vi];
                            float wL = 0f, wR = 0f;
                            if (bw.boneIndex0 == lUpperIdx) wL += bw.weight0; else if (bw.boneIndex0 == rUpperIdx) wR += bw.weight0;
                            if (bw.boneIndex1 == lUpperIdx) wL += bw.weight1; else if (bw.boneIndex1 == rUpperIdx) wR += bw.weight1;
                            if (bw.boneIndex2 == lUpperIdx) wL += bw.weight2; else if (bw.boneIndex2 == rUpperIdx) wR += bw.weight2;
                            if (bw.boneIndex3 == lUpperIdx) wL += bw.weight3; else if (bw.boneIndex3 == rUpperIdx) wR += bw.weight3;

                            if (wL + wR >= 0.45f) strongCount++;
                            if (wL >= 0.25f)
                            {
                                Vector3 v = verts[vi];
                                float ax = Mathf.Abs(bpL.m00 * v.x + bpL.m01 * v.y + bpL.m02 * v.z + bpL.m03);
                                pauldronAlongScratch.Add(ax);
                            }
                            if (wR >= 0.25f)
                            {
                                Vector3 v = verts[vi];
                                float ax = Mathf.Abs(bpR.m00 * v.x + bpR.m01 * v.y + bpR.m02 * v.z + bpR.m03);
                                pauldronAlongScratch.Add(ax);
                            }
                        }
                        if (strongCount < 24 || pauldronAlongScratch.Count < 28) return false;
                        pauldronAlongScratch.Sort();
                        float p95Along = pauldronAlongScratch[(int)((pauldronAlongScratch.Count - 1) * 0.95f)];
                        return p95Along >= 0.140f;
                    }
                }
                catch
                {
                    // Fall through to non-readable AABB & topology check
                }
            }

            // Non-readable AssetBundle mesh fallback (e.g., AR_Redut_T5_lod0 where m_IsReadable == false):
            // 1) Combined torso + bicep-pauldron meshes span >= 0.70m laterally in bind AABB (sleeveless vests are <= 0.634m);
            // 2) Modular shoulder-only SkinnedMeshRenderers (e.g., Osprey 12-bone shoulder pad sub-meshes) bind Upperarm without Pelvis/Spine1.
            float spanX = mesh.bounds.size.x;
            if (hasLowerTorsoBone && spanX >= 0.70f) return true;
            if (!hasLowerTorsoBone && bones.Length <= 20) return true;
            string tag = (mesh.name ?? string.Empty) + "|" + (smr.name ?? string.Empty);
            return ContainsAnyKeyword(tag, "6b43", "6b34", "zabralo", "iotv_full", "iotv_deltoid", "redut_t5", "thorint", "osprey_assault", "osprey_defence", "pauldron", "deltoid", "shoulder_pad", "bicep");
        }

        private bool HasActivePauldronSlot(PlayerBody body, EFT.InventoryLogic.EquipmentSlot slot)
        {
            if (body?.SlotViews == null || !body.SlotViews.TryGetByKey(slot, out var v) || !HasWearModel(v)) return false;
            Transform bodyRoot = body.transform;
            Transform stageRoot = ResolveBodyStageRoot(body);
            gearInspectRenderers.Clear();
            GameObject rootGo = v._model != null && IsSlotNodeActive(v._model, bodyRoot, stageRoot) ? v._model :
                (v.ParentedModel?.Value != null && IsSlotNodeActive(v.ParentedModel.Value, bodyRoot, stageRoot) ? v.ParentedModel.Value : null);
            if (rootGo != null)
                rootGo.GetComponentsInChildren(true, gearInspectRenderers);
            if (v.Dresses != null)
            {
                for (int i = 0; i < v.Dresses.Length; i++)
                {
                    var d = v.Dresses[i];
                    if (d != null && IsSlotNodeActive(d.gameObject, bodyRoot, stageRoot))
                        AppendDressRenderers(d, rootGo, gearInspectRenderers);
                }
            }
            if (gearInspectRenderers.Count == 0 && v._renderers != null)
            {
                for (int i = 0; i < v._renderers.Length; i++)
                {
                    var r = v._renderers[i];
                    if (r != null && r.enabled && IsSlotNodeActive(r.gameObject, bodyRoot, stageRoot))
                        gearInspectRenderers.Add(r);
                }
            }
            ExcludeLootRenderers(v, gearInspectRenderers);
            for (int i = 0; i < gearInspectRenderers.Count; i++)
            {
                if (!Gfl2Cast.Is<SkinnedMeshRenderer>(gearInspectRenderers[i], out var smr) || !smr.enabled) continue;
                if (!IsSlotNodeActive(smr.gameObject, bodyRoot, stageRoot)) continue;
                var mesh = smr.sharedMesh;
                if (mesh == null) continue;
                string mName = mesh.name ?? string.Empty;
                if (mName.IndexOf("shadow", StringComparison.OrdinalIgnoreCase) >= 0) continue;

                int cacheKey = (mesh.GetInstanceID() * 397) ^ (smr.bones != null ? smr.bones.Length : 0);
                if (!pauldronMeshCache.TryGetValue(cacheKey, out bool hasPauldrons))
                {
                    hasPauldrons = EvaluateSkinnedMeshHasPauldrons(smr, mesh);
                    pauldronMeshCache[cacheKey] = hasPauldrons;
                }
                if (hasPauldrons) return true;
            }
            return false;
        }

        private long CollectActivePrimarySlotRenderers(PlayerBody body, EFT.InventoryLogic.EquipmentSlot slot, List<Renderer> dst, bool includeLocalPoseInHash)
        {
            dst.Clear();
            if (body?.SlotViews == null || !body.SlotViews.TryGetByKey(slot, out var v) || !HasWearModel(v)) return 0L;
            Transform bodyRoot = body.transform;
            Transform stageRoot = ResolveBodyStageRoot(body);
            gearInspectRenderers.Clear();

            GameObject rootGo = v._model != null && IsSlotNodeActive(v._model, bodyRoot, stageRoot) ? v._model :
                (v.ParentedModel?.Value != null && IsSlotNodeActive(v.ParentedModel.Value, bodyRoot, stageRoot) ? v.ParentedModel.Value : null);
            if (rootGo != null)
                rootGo.GetComponentsInChildren(true, gearInspectRenderers);
            if (v.Dresses != null)
            {
                for (int i = 0; i < v.Dresses.Length; i++)
                {
                    var d = v.Dresses[i];
                    if (d != null && IsSlotNodeActive(d.gameObject, bodyRoot, stageRoot))
                        AppendDressRenderers(d, rootGo, gearInspectRenderers);
                }
            }
            if (gearInspectRenderers.Count == 0 && v._renderers != null)
            {
                for (int i = 0; i < v._renderers.Length; i++)
                {
                    var r = v._renderers[i];
                    if (r != null && r.enabled && IsSlotNodeActive(r.gameObject, bodyRoot, stageRoot))
                        gearInspectRenderers.Add(r);
                }
            }

            ExcludeLootRenderers(v, gearInspectRenderers);
            long hash = 1469598103934665603L;
            int added = 0;
            for (int i = 0; i < gearInspectRenderers.Count; i++)
            {
                var r = gearInspectRenderers[i];
                if (r == null || !r.enabled || !IsSlotNodeActive(r.gameObject, bodyRoot, stageRoot)) continue;
                string rn = r.name ?? string.Empty;
                if (ContainsAnyKeyword(rn, "lod1", "lod2", "lod3", "shadow", "collider")) continue;

                Mesh m = null;
                if (Gfl2Cast.Is<SkinnedMeshRenderer>(r, out var smr)) m = smr.sharedMesh;
                else
                {
                    var mf = r.GetComponent<MeshFilter>();
                    if (mf != null) m = mf.sharedMesh;
                }
                if (m == null) continue;
                string mn = m.name ?? string.Empty;
                if (ContainsAnyKeyword(mn, "lod1", "lod2", "lod3", "shadow", "collider")) continue;
                if (dst.Contains(r)) continue;

                dst.Add(r);
                added++;
                unchecked
                {
                    hash = (hash ^ m.GetInstanceID()) * 1099511628211L;
                    if (includeLocalPoseInHash)
                    {
                        Quaternion lr = r.transform.localRotation;
                        Vector3 lp = r.transform.localPosition;
                        Vector3 ls = r.transform.lossyScale;
                        int qh = Mathf.RoundToInt(lr.x * 50f) ^ (Mathf.RoundToInt(lr.y * 50f) << 8) ^ (Mathf.RoundToInt(lr.z * 50f) << 16);
                        int ph = Mathf.RoundToInt(lp.x * 500f) ^ (Mathf.RoundToInt(lp.y * 500f) << 8) ^ (Mathf.RoundToInt(lp.z * 500f) << 16);
                        int sh = Mathf.RoundToInt(ls.x * 100f) ^ (Mathf.RoundToInt(ls.y * 100f) << 8);
                        hash = (hash ^ qh) * 1099511628211L;
                        hash = (hash ^ ph ^ sh) * 1099511628211L;
                    }
                }
            }
            return added > 0 ? hash : 0L;
        }

        private struct FittedHeadGearRecord
        {
            public PlayerBody Body;
            public Vector3 SavedLocalPos;
            public Quaternion SavedLocalRot;
            public Vector3 SavedLocalScale;
            public Vector3 AppliedLocalPos;
            public Vector3 AppliedLocalScale;
            public OriginalRig.CommanderHeadGearMode Mode;
            public int ChildMfCount;
        }

        private struct AdaptedRigidGearRecord
        {
            public PlayerBody Body;
            public Mesh OriginalMesh;
            public Mesh AdaptedMesh;
            public CommanderReverseGearMapper.RigidGearWarpMode WarpMode;
        }

        private struct AdaptedSkinnedGearRecord
        {
            public PlayerBody Body;
            public Mesh OriginalMesh;
            public Transform[] OriginalBones;
            public Transform OriginalRootBone;
            public Bounds OriginalLocalBounds;
            public Mesh AdaptedMesh;
            public Transform AppliedRootBone;
            public CommanderReverseGearMapper.SkinnedGearWarpMode WarpMode;
        }

        private static readonly EFT.InventoryLogic.EquipmentSlot[] CommanderHeadGearSlots =
        {
            EFT.InventoryLogic.EquipmentSlot.Headwear,
            EFT.InventoryLogic.EquipmentSlot.Earpiece,
            EFT.InventoryLogic.EquipmentSlot.Eyewear,
            EFT.InventoryLogic.EquipmentSlot.FaceCover
        };

        private static readonly EFT.InventoryLogic.EquipmentSlot[] CommanderSkinnedGearSlots =
        {
            EFT.InventoryLogic.EquipmentSlot.ArmBand,
            EFT.InventoryLogic.EquipmentSlot.Backpack,
            EFT.InventoryLogic.EquipmentSlot.ArmorVest,
            EFT.InventoryLogic.EquipmentSlot.TacticalVest,
            EFT.InventoryLogic.EquipmentSlot.FaceCover,
            EFT.InventoryLogic.EquipmentSlot.Headwear
        };

        private readonly Dictionary<Transform, FittedHeadGearRecord> fittedHeadGear = new Dictionary<Transform, FittedHeadGearRecord>(16);
        private readonly List<Transform> expiredHeadGear = new List<Transform>(16);
        private readonly Dictionary<MeshFilter, AdaptedRigidGearRecord> adaptedRigidMeshes = new Dictionary<MeshFilter, AdaptedRigidGearRecord>(32);
        private readonly List<MeshFilter> expiredRigidMeshes = new List<MeshFilter>(32);
        private readonly Dictionary<SkinnedMeshRenderer, AdaptedSkinnedGearRecord> adaptedSkinnedGear = new Dictionary<SkinnedMeshRenderer, AdaptedSkinnedGearRecord>(32);
        private readonly List<SkinnedMeshRenderer> expiredSkinnedGear = new List<SkinnedMeshRenderer>(32);
        private readonly List<MeshFilter> rigidMfScratch = new List<MeshFilter>(16);
        private readonly List<SkinnedMeshRenderer> skinnedSmrScratch = new List<SkinnedMeshRenderer>(16);
        private readonly List<Renderer> slotRenderersScratchC = new List<Renderer>(16);
        private readonly List<Renderer> slotRenderersScratchD = new List<Renderer>(16);
        private readonly Dictionary<long, byte> headEnclosureCache = new Dictionary<long, byte>(32);

        private static Matrix4x4 ComputeRelativeMatrix(Transform child, Transform root)
        {
            Matrix4x4 m = Matrix4x4.identity;
            Transform cur = child;
            while (cur != null && !Gfl2Ref.Same(cur, root))
            {
                m = Matrix4x4.TRS(cur.localPosition, cur.localRotation, cur.localScale) * m;
                cur = cur.parent;
            }
            return m;
        }

        private static bool IsAttachmentSubtree(Transform child, Transform modelRoot)
        {
            Transform cur = child;
            while (cur != null && !Gfl2Ref.Same(cur, modelRoot))
            {
                string n = cur.name ?? string.Empty;
                if (n.StartsWith("mod_", StringComparison.OrdinalIgnoreCase) ||
                    n.IndexOf("visor", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("shield", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("nvg", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
                cur = cur.parent;
            }
            return false;
        }

        private Mesh GetOriginalRigidMesh(MeshFilter mf)
        {
            if (mf == null) return null;
            Mesh cur = mf.sharedMesh;
            if (adaptedRigidMeshes.TryGetValue(mf, out var rec) &&
                (Gfl2Ref.Same(cur, rec.AdaptedMesh) || Gfl2Ref.Same(cur, rec.OriginalMesh)))
                return rec.OriginalMesh;
            return cur;
        }

        private Mesh GetOriginalSkinnedMesh(SkinnedMeshRenderer smr)
        {
            if (smr == null) return null;
            Mesh cur = smr.sharedMesh;
            if (adaptedSkinnedGear.TryGetValue(smr, out var rec) &&
                (Gfl2Ref.Same(cur, rec.AdaptedMesh) || Gfl2Ref.Same(cur, rec.OriginalMesh)))
                return rec.OriginalMesh;
            return cur;
        }

        private static bool LooksLikeEftNativeBoneArray(Transform[] bones)
        {
            if (bones == null || bones.Length == 0) return false;
            for (int i = 0; i < bones.Length; i++)
            {
                Transform b = bones[i];
                if (b == null) continue;
                string n = b.name ?? string.Empty;
                if (n.StartsWith("Base Human", StringComparison.Ordinal) ||
                    n.StartsWith("Root_Joint", StringComparison.Ordinal) ||
                    n.EndsWith("_anim", StringComparison.Ordinal))
                    return true;
                if (n == "Root_M" || n == "Spine1_M" || n == "Spine2_M" ||
                    n == "Chest_M" || n == "Head_M" || n == "Shoulder_L" || n == "Shoulder_R")
                    return false;
            }
            return false;
        }

        private static Transform LookupSkeletonBone(Diz.Skinning.Skeleton skel, string bonePath)
        {
            if (skel == null || string.IsNullOrEmpty(bonePath)) return null;
            var dict = skel.Bones;
            if (dict != null)
            {
                if (dict.TryGetValue(bonePath, out Transform tr) && tr != null)
                    return tr;
                int slash = bonePath.LastIndexOf('/');
                if (slash >= 0 && slash + 1 < bonePath.Length &&
                    dict.TryGetValue(bonePath.Substring(slash + 1), out tr) && tr != null)
                    return tr;
            }
            Transform found = skel.transform.Find(bonePath);
            if (found != null) return found;
            return null;
        }

        private static bool TryResolveAuthoritativeEftSkinBones(
            PlayerBody body,
            SkinnedMeshRenderer smr,
            int expectedBoneCount,
            AdaptedSkinnedGearRecord saved,
            bool hasSaved,
            out Transform[] eftBones,
            out Transform eftRootBone)
        {
            eftBones = null;
            eftRootBone = null;
            if (smr == null || expectedBoneCount <= 0) return false;

            // 1. Authoritative lookup directly from Diz.Skinning.Skin._bonePaths + SkeletonRootJoint:
            //    100% immune to VestSkin (Data.Body <-> Data.Armor), BackpackSkin, or ArmBandView
            //    swapping sharedMesh while smr.bones still points at Commander's rebound proxy[] bones!
            Diz.Skinning.Skeleton skel = body != null ? body.SkeletonRootJoint : null;
            var skinComp = smr.GetComponent<Diz.Skinning.Skin>();
            if (skinComp == null && smr.transform.parent != null)
            {
                var skins = smr.transform.parent.GetComponentsInChildren<Diz.Skinning.Skin>(true);
                for (int i = 0; i < skins.Length; i++)
                {
                    var candSmr = Gfl2Cast.As<SkinnedMeshRenderer>(EftReflectionBindings.DizSkinSmrField?.GetValue(skins[i]));
                    if (WardrobeIl2CppCompat.SameNative(candSmr, smr))
                    {
                        skinComp = skins[i];
                        break;
                    }
                }
            }
            if (skinComp != null)
            {
                if (skel == null)
                    skel = Gfl2Cast.As<Diz.Skinning.Skeleton>(EftReflectionBindings.DizSkinSkeletonField?.GetValue(skinComp));
                var bonePaths = EftReflectionBindings.DizSkinBonePathsField?.GetValue(skinComp) as string[];
                if (skel != null && bonePaths != null && bonePaths.Length == expectedBoneCount)
                {
                    var resolved = new Transform[expectedBoneCount];
                    bool allOk = true;
                    for (int i = 0; i < expectedBoneCount; i++)
                    {
                        resolved[i] = LookupSkeletonBone(skel, bonePaths[i]);
                        if (resolved[i] == null) { allOk = false; break; }
                    }
                    if (allOk)
                    {
                        eftBones = resolved;
                        string rootPath = EftReflectionBindings.DizSkinRootBonePathField?.GetValue(skinComp) as string;
                        eftRootBone = LookupSkeletonBone(skel, rootPath) ?? resolved[0];
                        return true;
                    }
                }
            }

            // 2. Saved EFT bone array on this SkinnedMeshRenderer (preserved across ANY VestSkin/BackpackSkin mesh swap!)
            if (hasSaved && saved.OriginalBones != null &&
                saved.OriginalBones.Length == expectedBoneCount &&
                LooksLikeEftNativeBoneArray(saved.OriginalBones))
            {
                eftBones = saved.OriginalBones;
                eftRootBone = saved.OriginalRootBone != null ? saved.OriginalRootBone : saved.OriginalBones[0];
                return true;
            }

            // 3. Initial un-rebound smr.bones before first adaptation
            var liveBones = smr.bones;
            if (liveBones != null && liveBones.Length == expectedBoneCount && LooksLikeEftNativeBoneArray(liveBones))
            {
                eftBones = liveBones;
                eftRootBone = smr.rootBone != null ? smr.rootBone : liveBones[0];
                return true;
            }

            return false;
        }

        private static Mesh TrySubstituteDummyArmBandMesh(SkinnedMeshRenderer smr, Mesh curOrigMesh)
        {
            if (curOrigMesh == null || curOrigMesh.vertexCount >= 20 || smr == null)
                return curOrigMesh;
            var abView = smr.GetComponentInParent<EFT.Visual.ArmBandView>();
            if (abView == null) return curOrigMesh;
            var pairs = abView._customizationIdPair;
            if (pairs == null || pairs.Length == 0) return curOrigMesh;
            for (int i = 0; i < pairs.Length; i++)
            {
                var meshes = pairs[i]?.Meshes;
                if (meshes == null) continue;
                for (int m = 0; m < meshes.Length; m++)
                {
                    var cand = meshes[m];
                    if (cand != null && cand.vertexCount >= 200)
                        return cand;
                }
            }
            return curOrigMesh;
        }

        private void RestoreCommanderHeadGearSlots(PlayerBody body)
        {
            if (fittedHeadGear.Count > 0)
            {
                expiredHeadGear.Clear();
                foreach (var kv in fittedHeadGear)
                {
                    var tr = kv.Key;
                    if (tr == null)
                    {
                        expiredHeadGear.Add(tr);
                        continue;
                    }
                    if (body == null || kv.Value.Body == body || tr.IsChildOf(body.transform))
                    {
                        RestoreHeadFit(tr, kv.Value);
                        expiredHeadGear.Add(tr);
                    }
                }
                for (int i = 0; i < expiredHeadGear.Count; i++)
                    fittedHeadGear.Remove(expiredHeadGear[i]);
            }

            if (adaptedRigidMeshes.Count > 0)
            {
                expiredRigidMeshes.Clear();
                foreach (var kv in adaptedRigidMeshes)
                {
                    var mf = kv.Key;
                    if (mf == null)
                    {
                        expiredRigidMeshes.Add(mf);
                        continue;
                    }
                    if (body == null || kv.Value.Body == body || mf.transform.IsChildOf(body.transform))
                    {
                        if (Gfl2Ref.Same(mf.sharedMesh, kv.Value.AdaptedMesh) && kv.Value.OriginalMesh != null)
                            mf.sharedMesh = kv.Value.OriginalMesh;
                        expiredRigidMeshes.Add(mf);
                    }
                }
                for (int i = 0; i < expiredRigidMeshes.Count; i++)
                    adaptedRigidMeshes.Remove(expiredRigidMeshes[i]);
            }

            if (adaptedSkinnedGear.Count > 0)
            {
                expiredSkinnedGear.Clear();
                foreach (var kv in adaptedSkinnedGear)
                {
                    var smr = kv.Key;
                    if (smr == null)
                    {
                        expiredSkinnedGear.Add(smr);
                        continue;
                    }
                    if (body == null || kv.Value.Body == body || smr.transform.IsChildOf(body.transform))
                    {
                        RestoreSkinnedGear(smr, kv.Value);
                        expiredSkinnedGear.Add(smr);
                    }
                }
                for (int i = 0; i < expiredSkinnedGear.Count; i++)
                    adaptedSkinnedGear.Remove(expiredSkinnedGear[i]);
            }
        }

        private static void RestoreSkinnedGear(SkinnedMeshRenderer smr, AdaptedSkinnedGearRecord saved)
        {
            // A different skeleton has already taken ownership of the pooled renderer.
            if (smr.rootBone != null && !Gfl2Ref.Same(smr.rootBone, saved.AppliedRootBone) &&
                !Gfl2Ref.Same(smr.rootBone, saved.OriginalRootBone)) return;
            if (Gfl2Ref.Same(smr.sharedMesh, saved.AdaptedMesh) && saved.OriginalMesh != null)
                smr.sharedMesh = saved.OriginalMesh;
            // VestSkin/BackpackSkin can swap the mesh while our bone bindings are still applied.
            if (saved.OriginalBones != null) smr.bones = saved.OriginalBones;
            if (saved.OriginalRootBone != null) smr.rootBone = saved.OriginalRootBone;
            smr.localBounds = saved.OriginalLocalBounds;
        }

        private void EvaluateCommanderHeadGearState(
            PlayerBody body,
            CommanderReverseGearMapper mapper,
            out int hairTier,
            out bool rigidMaskFullForehead,
            out bool rigidMaskEnclosedHood,
            out bool maskHidesGlasses)
        {
            hairTier = 0;
            rigidMaskFullForehead = false;
            rigidMaskEnclosedHood = false;
            maskHidesGlasses = false;
            if (body?.SlotViews == null || mapper == null) return;

            Transform bodyRoot = body.transform;
            Transform stageRoot = ResolveBodyStageRoot(body);

            // 1. Inspect FaceCover (both SkinDress balaclavas/hoods and rigid ballistic/tactical face masks)
            if (body.SlotViews.TryGetByKey(EFT.InventoryLogic.EquipmentSlot.FaceCover, out var fcSv) && fcSv != null)
            {
                bool fcIsSkinned = false;
                skinnedSmrScratch.Clear();
                GameObject fcGo = fcSv._model != null && IsSlotNodeActive(fcSv._model, bodyRoot, stageRoot) ? fcSv._model :
                    (fcSv.ParentedModel?.Value != null && IsSlotNodeActive(fcSv.ParentedModel.Value, bodyRoot, stageRoot) ? fcSv.ParentedModel.Value : null);
                if (fcGo != null && fcGo.GetComponentInChildren<EFT.Visual.SkinDress>(true) != null)
                {
                    fcIsSkinned = true;
                    fcGo.GetComponentsInChildren(true, skinnedSmrScratch);
                }
                var scannedFaceRoot = fcIsSkinned ? fcGo : null;
                if (fcSv.Dresses != null)
                {
                    for (int i = 0; i < fcSv.Dresses.Length; i++)
                    {
                        var d = fcSv.Dresses[i];
                        if (d != null && IsSlotNodeActive(d.gameObject, bodyRoot, stageRoot))
                        {
                            fcIsSkinned = true;
                            AppendDressRenderers(d, scannedFaceRoot, skinnedSmrScratch);
                        }
                    }
                }

                if (fcIsSkinned)
                {
                    ExcludeLootRenderers(fcSv, skinnedSmrScratch);
                    for (int i = 0; i < skinnedSmrScratch.Count; i++)
                    {
                        var smr = skinnedSmrScratch[i];
                        if (smr == null || !IsSlotNodeActive(smr.gameObject, bodyRoot, stageRoot)) continue;
                        Mesh origM = GetOriginalSkinnedMesh(smr);
                        if (origM == null || ContainsAnyKeyword(origM.name, "lod1", "lod2", "lod3", "shadow", "collider")) continue;
                        mapper.InspectHeadGearOriginalMesh(origM, true, Matrix4x4.identity, Vector3.zero,
                            out bool sHood, out _, out bool sEyes);
                        if (sHood) hairTier = 2;
                        if (sHood || sEyes) maskHidesGlasses = true;
                    }
                }
                else if (fcGo != null)
                {
                    Transform fcTr = fcGo.transform;
                    Vector3 savedPos = fcTr.localPosition;
                    Quaternion savedRot = fcTr.localRotation;
                    if (fittedHeadGear.TryGetValue(fcTr, out var fcRec))
                    {
                        savedPos = fcRec.SavedLocalPos;
                        savedRot = fcRec.SavedLocalRot;
                    }
                    Vector3 uprightOff = Quaternion.Inverse(savedRot) * savedPos;
                    rigidMfScratch.Clear();
                    fcGo.GetComponentsInChildren(true, rigidMfScratch);
                    for (int i = 0; i < rigidMfScratch.Count; i++)
                    {
                        var mf = rigidMfScratch[i];
                        if (mf == null || !IsSlotNodeActive(mf.gameObject, bodyRoot, stageRoot)) continue;
                        Mesh origM = GetOriginalRigidMesh(mf);
                        if (origM == null || ContainsAnyKeyword(origM.name, "lod1", "lod2", "lod3", "shadow", "collider")) continue;
                        Matrix4x4 relMat = ComputeRelativeMatrix(mf.transform, fcTr);
                        mapper.InspectHeadGearOriginalMesh(origM, false, relMat, uprightOff,
                            out bool rHood, out bool rForehead, out bool rEyes);
                        if (rHood) { rigidMaskEnclosedHood = true; hairTier = 2; }
                        else if (rForehead) { rigidMaskFullForehead = true; if (hairTier < 1) hairTier = 1; }
                        if (rHood || rEyes || rForehead) maskHidesGlasses = true;
                    }
                }
            }

            // 2. Inspect Headwear (both rigid helmets/caps/visors and SkinDress headwear)
            if (body.SlotViews.TryGetByKey(EFT.InventoryLogic.EquipmentSlot.Headwear, out var hwSv) && hwSv != null)
            {
                bool hwActive = false;
                skinnedSmrScratch.Clear();
                GameObject hwGo = hwSv._model != null && IsSlotNodeActive(hwSv._model, bodyRoot, stageRoot) ? hwSv._model :
                    (hwSv.ParentedModel?.Value != null && IsSlotNodeActive(hwSv.ParentedModel.Value, bodyRoot, stageRoot) ? hwSv.ParentedModel.Value : null);
                bool hwIsSkinned = hwGo != null && hwGo.GetComponentInChildren<EFT.Visual.SkinDress>(true) != null;
                if (hwIsSkinned) hwGo.GetComponentsInChildren(true, skinnedSmrScratch);
                var scannedHeadRoot = hwIsSkinned ? hwGo : null;
                if (hwSv.Dresses != null)
                {
                    for (int i = 0; i < hwSv.Dresses.Length; i++)
                    {
                        var d = hwSv.Dresses[i];
                        if (d != null && IsSlotNodeActive(d.gameObject, bodyRoot, stageRoot))
                        {
                            hwIsSkinned = true;
                            AppendDressRenderers(d, scannedHeadRoot, skinnedSmrScratch);
                        }
                    }
                }

                if (hwIsSkinned)
                {
                    ExcludeLootRenderers(hwSv, skinnedSmrScratch);
                    for (int i = 0; i < skinnedSmrScratch.Count; i++)
                    {
                        var smr = skinnedSmrScratch[i];
                        if (smr == null || !IsSlotNodeActive(smr.gameObject, bodyRoot, stageRoot)) continue;
                        Mesh origM = GetOriginalSkinnedMesh(smr);
                        if (origM == null || ContainsAnyKeyword(origM.name, "lod1", "lod2", "lod3", "shadow", "collider")) continue;
                        hwActive = true;
                        mapper.InspectHeadGearOriginalMesh(origM, true, Matrix4x4.identity, Vector3.zero,
                            out bool sHood, out _, out bool sEyes);
                        if (sHood && sEyes) hairTier = 2;
                        if (sEyes) maskHidesGlasses = true;
                    }
                }
                else if (hwGo != null)
                {
                    Transform hwTr = hwGo.transform;
                    Vector3 savedPos = hwTr.localPosition;
                    Quaternion savedRot = hwTr.localRotation;
                    if (fittedHeadGear.TryGetValue(hwTr, out var hwRec))
                    {
                        savedPos = hwRec.SavedLocalPos;
                        savedRot = hwRec.SavedLocalRot;
                    }
                    Vector3 uprightOff = Quaternion.Inverse(savedRot) * savedPos;
                    rigidMfScratch.Clear();
                    hwGo.GetComponentsInChildren(true, rigidMfScratch);
                    for (int i = 0; i < rigidMfScratch.Count; i++)
                    {
                        var mf = rigidMfScratch[i];
                        if (mf == null || !IsSlotNodeActive(mf.gameObject, bodyRoot, stageRoot)) continue;
                        Mesh origM = GetOriginalRigidMesh(mf);
                        if (origM == null || ContainsAnyKeyword(origM.name, "lod1", "lod2", "lod3", "shadow", "collider")) continue;
                        hwActive = true;
                        Matrix4x4 relMat = ComputeRelativeMatrix(mf.transform, hwTr);
                        mapper.InspectHeadGearOriginalMesh(origM, false, relMat, uprightOff,
                            out bool rHood, out _, out bool rEyes);
                        if (rHood) hairTier = 2;
                        if (rEyes) maskHidesGlasses = true;
                    }
                }

                if (hwActive && hairTier < 1)
                    hairTier = 1;
            }
        }

        private bool SyncCommanderHeadGearSlots(
            PlayerBody body,
            bool active,
            OriginalRig gearRig,
            CommanderReverseGearMapper mapper,
            bool rigidMaskFullForehead,
            bool rigidMaskEnclosedHood)
        {
            if (ReferenceEquals(body, null) || body.SlotViews == null) return false;
            if (!active || gearRig == null)
            {
                RestoreCommanderHeadGearSlots(body);
                return false;
            }

            if (fittedHeadGear.Count > 0)
            {
                expiredHeadGear.Clear();
                foreach (var kv in fittedHeadGear)
                    if (kv.Key == null) expiredHeadGear.Add(kv.Key);
                for (int i = 0; i < expiredHeadGear.Count; i++)
                    fittedHeadGear.Remove(expiredHeadGear[i]);
            }
            if (adaptedRigidMeshes.Count > 0)
            {
                expiredRigidMeshes.Clear();
                foreach (var kv in adaptedRigidMeshes)
                    if (kv.Key == null) expiredRigidMeshes.Add(kv.Key);
                for (int i = 0; i < expiredRigidMeshes.Count; i++)
                    adaptedRigidMeshes.Remove(expiredRigidMeshes[i]);
            }

            bool hasHeadwear = HasActiveSlotRenderers(body, EFT.InventoryLogic.EquipmentSlot.Headwear);
            bool anyTopologyChanged = false;

            for (int s = 0; s < CommanderHeadGearSlots.Length; s++)
            {
                var slot = CommanderHeadGearSlots[s];
                if (!body.SlotViews.TryGetByKey(slot, out var sv) || sv == null) continue;
                GameObject modelGo = sv._model != null ? sv._model : sv.ParentedModel?.Value;
                if (modelGo == null) continue;

                Transform modelTr = modelGo.transform;
                Transform bone = sv._bone != null ? sv._bone : modelTr.parent;
                if (bone == null || !Gfl2Ref.Same(modelTr.parent, bone)) continue;

                if (modelGo.GetComponentInChildren<EFT.Visual.SkinDress>(true) != null) continue;
                if (modelGo.GetComponentInChildren<MeshRenderer>(true) == null &&
                    modelGo.GetComponentInChildren<SkinnedMeshRenderer>(true) != null)
                    continue;

                if (!fittedHeadGear.TryGetValue(modelTr, out var rec))
                {
                    rec = new FittedHeadGearRecord
                    {
                        Body = body,
                        SavedLocalPos = modelTr.localPosition,
                        SavedLocalRot = modelTr.localRotation,
                        SavedLocalScale = modelTr.localScale,
                        ChildMfCount = -1
                    };
                }
                else if ((modelTr.localScale - rec.AppliedLocalScale).sqrMagnitude > 1e-5f &&
                         (modelTr.localScale - Vector3.one).sqrMagnitude < 1e-5f)
                {
                    rec.SavedLocalPos = modelTr.localPosition;
                    rec.SavedLocalRot = modelTr.localRotation;
                    rec.SavedLocalScale = modelTr.localScale;
                }

                OriginalRig.CommanderHeadGearMode gearMode;
                CommanderReverseGearMapper.RigidGearWarpMode warpMode;
                if (slot == EFT.InventoryLogic.EquipmentSlot.Eyewear)
                {
                    gearMode = OriginalRig.CommanderHeadGearMode.Eyewear;
                    warpMode = CommanderReverseGearMapper.RigidGearWarpMode.None;
                }
                else if (slot == EFT.InventoryLogic.EquipmentSlot.Earpiece)
                {
                    if (!hasHeadwear && mapper != null)
                    {
                        gearMode = OriginalRig.CommanderHeadGearMode.IdentityHeadM;
                        warpMode = CommanderReverseGearMapper.RigidGearWarpMode.StandaloneHeadset;
                    }
                    else
                    {
                        gearMode = OriginalRig.CommanderHeadGearMode.HelmetOrMask;
                        warpMode = CommanderReverseGearMapper.RigidGearWarpMode.None;
                    }
                }
                else if (slot == EFT.InventoryLogic.EquipmentSlot.FaceCover)
                {
                    if (!rigidMaskEnclosedHood && mapper != null)
                    {
                        gearMode = OriginalRig.CommanderHeadGearMode.IdentityHeadM;
                        warpMode = rigidMaskFullForehead
                            ? CommanderReverseGearMapper.RigidGearWarpMode.RigidMaskFullForehead
                            : (hasHeadwear
                                ? CommanderReverseGearMapper.RigidGearWarpMode.RigidMaskUnderHelmet
                                : CommanderReverseGearMapper.RigidGearWarpMode.RigidMaskOpenForehead);
                    }
                    else
                    {
                        gearMode = OriginalRig.CommanderHeadGearMode.HelmetOrMask;
                        warpMode = CommanderReverseGearMapper.RigidGearWarpMode.None;
                    }
                }
                else
                {
                    gearMode = OriginalRig.CommanderHeadGearMode.HelmetOrMask;
                    warpMode = mapper != null
                        ? CommanderReverseGearMapper.RigidGearWarpMode.HelmetChinstrap
                        : CommanderReverseGearMapper.RigidGearWarpMode.None;
                }

                if (mapper != null)
                {
                    var lootRoots = new WearLootRoots(sv);
                    Vector3 savedUprightOff = Quaternion.Inverse(rec.SavedLocalRot) * rec.SavedLocalPos;
                    rigidMfScratch.Clear();
                    modelGo.GetComponentsInChildren(true, rigidMfScratch);
                    if (rec.ChildMfCount != rigidMfScratch.Count)
                    {
                        rec.ChildMfCount = rigidMfScratch.Count;
                        anyTopologyChanged = true;
                    }
                    for (int mi = 0; mi < rigidMfScratch.Count; mi++)
                    {
                        var mf = rigidMfScratch[mi];
                        if (mf == null || lootRoots.Contains(mf)) continue;
                        Mesh origM = GetOriginalRigidMesh(mf);
                        if (origM == null) continue;
                        string mName = origM.name ?? string.Empty;
                        if (ContainsAnyKeyword(mName, "shadow", "collider", "cull")) continue;

                        var mfWarp = warpMode;
                        if (mfWarp == CommanderReverseGearMapper.RigidGearWarpMode.HelmetChinstrap &&
                            IsAttachmentSubtree(mf.transform, modelTr))
                        {
                            mfWarp = CommanderReverseGearMapper.RigidGearWarpMode.None;
                        }

                        if (mfWarp == CommanderReverseGearMapper.RigidGearWarpMode.None)
                        {
                            if (adaptedRigidMeshes.TryGetValue(mf, out var prevR))
                            {
                                if (Gfl2Ref.Same(mf.sharedMesh, prevR.AdaptedMesh) && prevR.OriginalMesh != null)
                                    mf.sharedMesh = prevR.OriginalMesh;
                                adaptedRigidMeshes.Remove(mf);
                                anyTopologyChanged = true;
                            }
                            continue;
                        }

                        if (adaptedRigidMeshes.TryGetValue(mf, out var curR) &&
                            curR.WarpMode == mfWarp &&
                            Gfl2Ref.Same(curR.OriginalMesh, origM) &&
                            Gfl2Ref.Same(mf.sharedMesh, curR.AdaptedMesh))
                        {
                            continue;
                        }

                        // Compute relative matrix with modelTr at saved scale so parent cage scale never pollutes child offsets
                        Vector3 tmpScale = modelTr.localScale;
                        modelTr.localScale = rec.SavedLocalScale;
                        Matrix4x4 mfToRoot = ComputeRelativeMatrix(mf.transform, modelTr);
                        modelTr.localScale = tmpScale;

                        Mesh adapted = mapper.ResolveOrAdaptRigidHeadMesh(origM, mfToRoot, savedUprightOff, mfWarp);
                        if (adapted != null)
                        {
                            mf.sharedMesh = adapted;
                            adaptedRigidMeshes[mf] = new AdaptedRigidGearRecord
                            {
                                Body = body,
                                OriginalMesh = origM,
                                AdaptedMesh = adapted,
                                WarpMode = mfWarp
                            };
                            anyTopologyChanged = true;
                        }
                    }
                }

                if (gearRig.TryComputeCommanderHeadGearBoneLocal(
                    bone, rec.SavedLocalPos, rec.SavedLocalRot, gearMode, out Vector3 fitPos, out Vector3 fitScale))
                {
                    rec.Body = body;
                    rec.AppliedLocalPos = fitPos;
                    rec.AppliedLocalScale = fitScale;
                    rec.Mode = gearMode;
                    fittedHeadGear[modelTr] = rec;
                    if ((modelTr.localPosition - fitPos).sqrMagnitude > 1e-8f)
                        modelTr.localPosition = fitPos;
                    if ((modelTr.localScale - fitScale).sqrMagnitude > 1e-8f)
                        modelTr.localScale = fitScale;
                }
            }

            return anyTopologyChanged;
        }

        private void SyncCommanderSkinnedGearSlots(
            PlayerBody body,
            bool active,
             bool headOnly,
            OriginalRig gearRig,
            CommanderReverseGearMapper mapper)
        {
            if (ReferenceEquals(body, null) || body.SlotViews == null || !active || gearRig == null || mapper == null)
                return;

            if (adaptedSkinnedGear.Count > 0)
            {
                expiredSkinnedGear.Clear();
                foreach (var kv in adaptedSkinnedGear)
                    if (kv.Key == null) expiredSkinnedGear.Add(kv.Key);
                for (int i = 0; i < expiredSkinnedGear.Count; i++)
                    adaptedSkinnedGear.Remove(expiredSkinnedGear[i]);
            }

            Transform bodyRoot = body.transform;
            Transform stageRoot = ResolveBodyStageRoot(body);

            for (int s = 0; s < CommanderSkinnedGearSlots.Length; s++)
            {
                var slot = CommanderSkinnedGearSlots[s];
                bool isHeadSlot = slot == EFT.InventoryLogic.EquipmentSlot.FaceCover ||
                                  slot == EFT.InventoryLogic.EquipmentSlot.Headwear;
                if (headOnly && !isHeadSlot) continue;
                if (!body.SlotViews.TryGetByKey(slot, out var sv) || !HasWearModel(sv)) continue;

                skinnedSmrScratch.Clear();
                GameObject modelGo = sv._model != null && IsSlotNodeActive(sv._model, bodyRoot, stageRoot) ? sv._model :
                    (sv.ParentedModel?.Value != null && IsSlotNodeActive(sv.ParentedModel.Value, bodyRoot, stageRoot) ? sv.ParentedModel.Value : null);
                if (modelGo != null)
                {
                    if (!isHeadSlot || modelGo.GetComponentInChildren<EFT.Visual.SkinDress>(true) != null ||
                        modelGo.GetComponentInChildren<MeshRenderer>(true) == null)
                    {
                        modelGo.GetComponentsInChildren(true, skinnedSmrScratch);
                    }
                    else modelGo = null;
                }
                if (sv.Dresses != null)
                {
                    for (int i = 0; i < sv.Dresses.Length; i++)
                    {
                        var d = sv.Dresses[i];
                        if (d != null && IsSlotNodeActive(d.gameObject, bodyRoot, stageRoot))
                            AppendDressRenderers(d, modelGo, skinnedSmrScratch);
                    }
                }
                if (skinnedSmrScratch.Count == 0 && sv._renderers != null)
                {
                    for (int i = 0; i < sv._renderers.Length; i++)
                    {
                        if (Gfl2Cast.Is<SkinnedMeshRenderer>(sv._renderers[i], out var rSmr) && IsSlotNodeActive(rSmr.gameObject, bodyRoot, stageRoot))
                            skinnedSmrScratch.Add(rSmr);
                    }
                }
                if (skinnedSmrScratch.Count == 0) continue;

                var lootRoots = new WearLootRoots(sv);
                var warpMode = isHeadSlot
                    ? CommanderReverseGearMapper.SkinnedGearWarpMode.HeadHoodOrBalaclava
                    : (slot == EFT.InventoryLogic.EquipmentSlot.ArmBand
                        ? CommanderReverseGearMapper.SkinnedGearWarpMode.ArmBand
                        : CommanderReverseGearMapper.SkinnedGearWarpMode.TorsoGear);

                for (int i = 0; i < skinnedSmrScratch.Count; i++)
                {
                    var smr = skinnedSmrScratch[i];
                    if (smr == null) continue;
                    if (lootRoots.Contains(smr)) continue;
                    string rName = smr.name ?? string.Empty;
                    if (ContainsAnyKeyword(rName, "shadow", "collider", "cull")) continue;

                    if (adaptedSkinnedGear.TryGetValue(smr, out var prev) &&
                        prev.WarpMode == warpMode &&
                        Gfl2Ref.Same(smr.sharedMesh, prev.AdaptedMesh) &&
                        Gfl2Ref.Same(smr.rootBone, prev.AppliedRootBone))
                    {
                        continue;
                    }

                    Mesh origMesh = GetOriginalSkinnedMesh(smr);
                    if (slot == EFT.InventoryLogic.EquipmentSlot.ArmBand)
                        origMesh = TrySubstituteDummyArmBandMesh(smr, origMesh);
                    if (origMesh == null) continue;
                    string mName = origMesh.name ?? string.Empty;
                    if (ContainsAnyKeyword(mName, "shadow", "collider", "cull")) continue;

                    var origBps = origMesh.bindposes;
                    int bpLen = origBps != null ? origBps.Length : 0;
                    bool hasSaved = adaptedSkinnedGear.TryGetValue(smr, out var saved);
                    if (!TryResolveAuthoritativeEftSkinBones(
                        body, smr, bpLen, saved, hasSaved, out Transform[] origBones, out Transform origRootBone))
                    {
                        continue;
                    }
                    Bounds origBounds = hasSaved ? saved.OriginalLocalBounds : smr.localBounds;

                    if (mapper.TryAdaptSkinnedGear(
                        smr, origMesh, origBones, gearRig, warpMode,
                        out Mesh adaptedMesh, out Transform[] reboundBones, out Transform reboundRoot))
                    {
                        smr.sharedMesh = adaptedMesh;
                        smr.bones = reboundBones;
                        smr.rootBone = reboundRoot;
                        smr.localBounds = new Bounds(Vector3.zero, new Vector3(2.4f, 2.6f, 2.4f));
                        adaptedSkinnedGear[smr] = new AdaptedSkinnedGearRecord
                        {
                            Body = body,
                            OriginalMesh = origMesh,
                            OriginalBones = origBones,
                            OriginalRootBone = origRootBone,
                            OriginalLocalBounds = origBounds,
                            AdaptedMesh = adaptedMesh,
                            AppliedRootBone = reboundRoot,
                            WarpMode = warpMode
                        };
                    }
                }
            }
        }

        internal void EnsureCommanderHeadGearPreCullSync(PlayerBody body, AppearancePack pack)
        {
            if (ReferenceEquals(body, null) || body.SlotViews == null || pack?.Policy == null || !pack.Policy.wearTarkovGear)
                return;
            int bodyId = body.GetInstanceID();
            originals.TryGetValue(bodyId, out var gearRig);
            if (gearRig == null || !ShouldShowWornGearForBody(body, pack))
                return;

            bodies.TryGetValue(bodyId, out var bOwner);
            bool dirty = bOwner == null || bOwner.GearSyncDirty;
            if (!dirty && bOwner.LastGearSyncFrame == Time.frameCount)
                return;
            if (bOwner != null) bOwner.LastGearSyncFrame = Time.frameCount;

            // P0-6: O(1) steady-state check for reactive VestSkin / BackpackSkin / ArmBandView sharedMesh swaps
            // and head-slot model swaps before running any component scans!
            if (!dirty)
            {
                foreach (var kv in adaptedSkinnedGear)
                {
                    var smr = kv.Key;
                    if (smr != null && kv.Value.Body == body && smr.gameObject.activeInHierarchy &&
                        !Gfl2Ref.Same(smr.sharedMesh, kv.Value.AdaptedMesh))
                    {
                        dirty = true;
                        break;
                    }
                }
            }
            if (!dirty)
            {
                for (int s = 0; s < CommanderHeadGearSlots.Length && s < bOwner.LastHeadSlotModels.Length; s++)
                {
                    GameObject curGo = null;
                    if (body.SlotViews.TryGetByKey(CommanderHeadGearSlots[s], out var sv) && sv != null)
                        curGo = sv._model != null ? sv._model : sv.ParentedModel?.Value;
                    if (!Gfl2Ref.Same(curGo, bOwner.LastHeadSlotModels[s]))
                    {
                        dirty = true;
                        break;
                    }
                    if (curGo != null)
                    {
                        int cc = curGo.transform.childCount;
                        if (cc != bOwner.LastHeadSlotChildCounts[s])
                        {
                            dirty = true;
                            break;
                        }
                        if (curGo.activeInHierarchy &&
                            fittedHeadGear.TryGetValue(curGo.transform, out var rec) &&
                            ((curGo.transform.localScale - rec.AppliedLocalScale).sqrMagnitude > 1e-6f ||
                             (curGo.transform.localPosition - rec.AppliedLocalPos).sqrMagnitude > 1e-6f))
                        {
                            dirty = true;
                            break;
                        }
                    }
                }
            }
            if (!dirty)
                return;

            SyncGearAdaptedMeshes(body, pack);
            if (bOwner != null)
            {
                bOwner.GearSyncDirty = false;
                for (int s = 0; s < CommanderHeadGearSlots.Length && s < bOwner.LastHeadSlotModels.Length; s++)
                {
                    GameObject curGo = null;
                    if (body.SlotViews.TryGetByKey(CommanderHeadGearSlots[s], out var sv) && sv != null)
                        curGo = sv._model != null ? sv._model : sv.ParentedModel?.Value;
                    bOwner.LastHeadSlotModels[s] = curGo;
                    bOwner.LastHeadSlotChildCounts[s] = curGo != null ? curGo.transform.childCount : -1;
                }
            }
        }

        private void SyncGearAdaptedMeshes(PlayerBody body, AppearancePack pack)
        {
            if (ReferenceEquals(body, null) || pack?.Policy == null || !pack.Policy.wearTarkovGear) return;
            bool headOnly = pack.Policy.headOnlyMode;
            bool gearVisible = ShouldShowWornGearForBody(body, pack);
            bool hasArmorVest = gearVisible && !headOnly && HasActiveSlotRenderers(body, EFT.InventoryLogic.EquipmentSlot.ArmorVest);
            bool hasTacVest = gearVisible && !headOnly && HasActiveSlotRenderers(body, EFT.InventoryLogic.EquipmentSlot.TacticalVest);
            bool hasBackpack = gearVisible && !headOnly && HasActiveSlotRenderers(body, EFT.InventoryLogic.EquipmentSlot.Backpack);
            bool hasArmBand = gearVisible && !headOnly && HasActiveSlotRenderers(body, EFT.InventoryLogic.EquipmentSlot.ArmBand);
            bool hideShoulderHarness = hasArmorVest || hasTacVest || hasBackpack;

            originals.TryGetValue(body.GetInstanceID(), out var gearRig);
            CommanderReverseGearMapper mapper = gearVisible && gearRig != null ? pack.GetOrCreateReverseGearMapper() : null;

            int hairTier = 0;
            bool rigidMaskFullForehead = false;
            bool rigidMaskEnclosedHood = false;
            bool maskHidesGlasses = false;

            if (gearVisible && mapper != null)
            {
                EvaluateCommanderHeadGearState(
                    body, mapper,
                    out hairTier, out rigidMaskFullForehead, out rigidMaskEnclosedHood, out maskHidesGlasses);
            }
            else if (gearVisible)
            {
                if (TryInspectActiveSlotGear(body, EFT.InventoryLogic.EquipmentSlot.FaceCover, out _, out string fcName) &&
                    ContainsAnyKeyword(fcName, "balaclava", "nomex", "momex", "coldgear", "shemagh", "smoke", "zryach"))
                {
                    hairTier = 2;
                    maskHidesGlasses = true;
                }
                if (HasActiveSlotRenderers(body, EFT.InventoryLogic.EquipmentSlot.Headwear) && hairTier < 1)
                    hairTier = 1;
            }

            if (gearRig != null)
            {
                // Keep Commander's natural shoulder sockets & seated neck anchor 100% pristine at all times!
                gearRig.SetTorsoKit(!gearVisible || hideShoulderHarness || hasArmBand);
                gearRig.SetWearingSkinnedHood(false);
                gearRig.SetWornPauldronsActive(false);
            }

            SyncCommanderHeadGearSlots(body, gearVisible, gearRig, mapper, rigidMaskFullForehead, rigidMaskEnclosedHood);
            if (gearVisible)
                SyncCommanderSkinnedGearSlots(body, true, headOnly, gearRig, mapper);

            if (gearRig != null)
            {
                if (!headOnly && (hasArmorVest || hasTacVest) &&
                    gearRig.TryGetRestChestSpaceMatrix(out Matrix4x4 worldToRestChest, out Vector3 chestWorldPos))
                {
                    slotRenderersScratchA.Clear();
                    slotRenderersScratchB.Clear();
                    long armorSig = hasArmorVest ? CollectActivePrimarySlotRenderers(body, EFT.InventoryLogic.EquipmentSlot.ArmorVest, slotRenderersScratchA, false) : 0L;
                    long rigSig = hasTacVest ? CollectActivePrimarySlotRenderers(body, EFT.InventoryLogic.EquipmentSlot.TacticalVest, slotRenderersScratchB, false) : 0L;
                    long envKey = unchecked((armorSig * 397L) ^ rigSig);
                    if (envKey != 0L)
                    {
                        if (!torsoEnvelopeCache.TryGetValue(envKey, out var torsoEnv))
                        {
                            if (torsoEnvelopeCache.Count >= 32) torsoEnvelopeCache.Clear();
                            torsoPointsScratch.Clear();
                            Mesh bakeScratch = EnsureGearBakeScratchMesh();
                            for (int i = 0; i < slotRenderersScratchA.Count; i++)
                            {
                                if (NativeGearMeshSampler.ExtractRendererGeometry(
                                    slotRenderersScratchA[i], chestWorldPos, worldToRestChest, bakeScratch, true, torsoOneMeshScratch, null))
                                    torsoPointsScratch.AddRange(torsoOneMeshScratch);
                            }
                            for (int i = 0; i < slotRenderersScratchB.Count; i++)
                            {
                                if (NativeGearMeshSampler.ExtractRendererGeometry(
                                    slotRenderersScratchB[i], chestWorldPos, worldToRestChest, bakeScratch, true, torsoOneMeshScratch, null))
                                    torsoPointsScratch.AddRange(torsoOneMeshScratch);
                            }
                            torsoEnv = WornTorsoRigEnvelope.Build(torsoPointsScratch);
                            torsoEnvelopeCache[envKey] = torsoEnv;
                        }
                        gearRig.SetWornTorsoEnvelope(torsoEnv);
                    }
                    else
                    {
                        gearRig.SetWornTorsoEnvelope(WornTorsoRigEnvelope.Empty);
                    }
                }
                else
                {
                    gearRig.SetWornTorsoEnvelope(WornTorsoRigEnvelope.Empty);
                }
            }

            bool hasEyewear = gearVisible && HasActiveSlotRenderers(body, EFT.InventoryLogic.EquipmentSlot.Eyewear);
            bool hideBuiltInGlasses = hasEyewear || maskHidesGlasses;
            bool hideHairTie = gearVisible && !headOnly && hairTier == 2;

            Mesh dynamicHeadMesh = null;
            if (gearVisible && gearRig != null && hairTier < 2 &&
                gearRig.TryGetRestHeadSpaceMatrix(out Matrix4x4 worldToRestHead, out Vector3 headWorldPos))
            {
                slotRenderersScratchA.Clear();
                slotRenderersScratchB.Clear();
                slotRenderersScratchC.Clear();
                slotRenderersScratchD.Clear();
                long hwSig = CollectActivePrimarySlotRenderers(body, EFT.InventoryLogic.EquipmentSlot.Headwear, slotRenderersScratchA, true);
                long epSig = CollectActivePrimarySlotRenderers(body, EFT.InventoryLogic.EquipmentSlot.Earpiece, slotRenderersScratchB, true);
                long fcSig = CollectActivePrimarySlotRenderers(body, EFT.InventoryLogic.EquipmentSlot.FaceCover, slotRenderersScratchC, true);

                // Route rail-mounted helmet headsets (Ops-Core RAC, EXFIL Peltor, AMP, etc.) into the earpiece list
                // so their earcups tuck sideburns cleanly while their 1cm microphone booms are morphologically ignored!
                for (int i = slotRenderersScratchA.Count - 1; i >= 0; i--)
                {
                    var hr = slotRenderersScratchA[i];
                    if (hr == null) continue;
                    string rn = hr.name ?? string.Empty;
                    string pn = hr.transform.parent != null ? (hr.transform.parent.name ?? string.Empty) : string.Empty;
                    if (ContainsAnyKeyword(rn, "headset", "rac_", "peltor", "comtac", "sordin", "amp_") ||
                        ContainsAnyKeyword(pn, "headset", "rac_", "peltor", "comtac", "sordin", "amp_"))
                    {
                        slotRenderersScratchB.Add(hr);
                        slotRenderersScratchA.RemoveAt(i);
                    }
                }

                // Never pass Eyewear into ResolveDynamicHeadGearMesh: CommanderEyewearScale already tucks temple arms
                // naturally inside sideburns without pressing or notching side hair!
                if (slotRenderersScratchA.Count > 0 || slotRenderersScratchB.Count > 0 ||
                    slotRenderersScratchC.Count > 0)
                {
                    long headKey;
                    unchecked
                    {
                        headKey = 1469598103934665603L;
                        headKey = (headKey ^ hwSig) * 1099511628211L;
                        headKey = (headKey ^ epSig) * 1099511628211L;
                        headKey = (headKey ^ fcSig) * 1099511628211L;
                        headKey = (headKey ^ ((long)hairTier << 4) ^ (hideBuiltInGlasses ? 1L : 0L)) * 1099511628211L;
                    }
                    dynamicHeadMesh = pack.ResolveDynamicHeadGearMesh(
                        headKey,
                        hairTier,
                        hideBuiltInGlasses,
                        slotRenderersScratchA,
                        slotRenderersScratchB,
                        slotRenderersScratchC,
                        null,
                        headWorldPos,
                        worldToRestHead,
                        EnsureGearBakeScratchMesh());
                }
            }

            foreach (var c in changed.Values)
            {
                if (c.Owner != body || c.Pack != pack || c.Renderer == null) continue;
                if (c.Slot == 0 && !headOnly)
                {
                    Mesh want0 = pack.ResolveBodyGearMesh(hideShoulderHarness, hideHairTie, hasArmBand);
                    if (want0 != null && c.Renderer.sharedMesh != want0)
                        c.Renderer.sharedMesh = want0;
                }
                else if (c.Slot == 2)
                {
                    Mesh want2 = dynamicHeadMesh != null
                        ? dynamicHeadMesh
                        : pack.ResolveHeadGearMesh(hairTier, hideBuiltInGlasses);
                    if (want2 != null && c.Renderer.sharedMesh != want2)
                    {
                        c.Renderer.sharedMesh = want2;
                        if (c.FaceWeights != null)
                        {
                            for (int fi = 0; fi < c.FaceWeights.Length; fi++) c.FaceWeights[fi] = float.NaN;
                        }
                    }
                }
            }
        }

        internal void NotifyWearChanged(PlayerBody body)
        {
            if (body == null) return;
            int id = body.GetInstanceID();
            if (bodies.TryGetValue(id, out var dirtyOwner) && dirtyOwner != null)
            {
                dirtyOwner.GearSyncDirty = true;
                dirtyOwner.HeldStateFrame = -1;
            }
            // A pooled accessory may be used by an icon camera before the next pose update.
            ReleaseExpiredWeaponMasks(body);
            bool forceHideWeapons = bodyPacks.TryGetValue(id, out var curPack) && curPack?.Policy != null && curPack.Policy.hideAllWeapons;
            if (!forceHideWeapons && ShouldShowWornGearForBody(body, curPack))
            {
                UnhideBodyWearRenderers(body);
                if (curPack != null) SyncGearAdaptedMeshes(body, curPack);
                return;
            }
            if (bodies.TryGetValue(id, out var owner))
            {
                owner.NextWearScan = 0f;
                if (originals.ContainsKey(id) || pendingImmediateBodies.Contains(id) || Selected(owner, CurrentProfile()))
                {
                    HideIncompatibleWear(body);
                    if (!originals.ContainsKey(id) && !owner.Portrait)
                    {
                        pendingImmediateBodies.Add(id);
                        spawnGuardUntil[id] = Time.unscaledTime + 5.0f;
                        MaskPendingSpawn(body);
                    }
                }
            }
            else if (originals.ContainsKey(id))
            {
                HideIncompatibleWear(body);
            }
        }

        private bool TakeMaskFlag(PlayerBody body, Renderer r)
        {
            // Transfer the original state instead of taking a second snapshot of a temporary mask.
            if (pendingPreviewMasks.Count != 0)
            {
                if (body != null && pendingPreviewMasks.TryGetValue(body.GetInstanceID(), out var pending) &&
                    pending.TryTake(r, out var saved)) return saved && r.forceRenderingOff;
                // A preview can outlive a pooled item already assigned to a different player.
                foreach (var other in pendingPreviewMasks.Values)
                    if (other.TryTake(r, out var previous)) return previous && r.forceRenderingOff;
            }
            return r.forceRenderingOff;
        }

        private void HideSkinLodRenderer(PlayerBody ownerBody, Renderer r)
        {
            if (r == null || changed.ContainsKey(r.GetInstanceID()) || dedicatedSkins.ContainsKey(r)) return;
            if (!hiddenSkinLods.ContainsKey(r)) hiddenSkinLods.Add(r, new WearRecord { Body = ownerBody, SavedForceOff = TakeMaskFlag(ownerBody, r) });
            r.forceRenderingOff = true;
        }

        private void HideWearRenderer(PlayerBody ownerBody, Renderer r, bool isWeaponSlot = false)
        {
            TrackWearMask(r, new WearRecord { Body = ownerBody, IsWeaponSlot = isWeaponSlot });
        }

        private void TrackWearMask(Renderer r, WearRecord record)
        {
            if (r == null || changed.ContainsKey(r.GetInstanceID()) || dedicatedSkins.ContainsKey(r)) return;
            bool off = r.forceRenderingOff;
            if (hiddenWear.TryGetValue(r, out var old))
            {
                if (!record.IsWeaponSlot && !old.IsWeaponSlot && old.Body == record.Body)
                {
                    if (!off) r.forceRenderingOff = true;
                    return;
                }
                // Keep the original flag across rebinds, unless EFT already reset the pooled renderer.
                record.SavedForceOff = off && old.SavedForceOff;
                if (old.IsWeaponSlot && !record.IsWeaponSlot) hiddenWeaponRenderers.Remove(r);
            }
            else record.SavedForceOff = TakeMaskFlag(record.Body, r);
            hiddenWear[r] = record;
            if (record.IsWeaponSlot) hiddenWeaponRenderers[r] = record;
            if (!off) r.forceRenderingOff = true;
        }

        private static Transform MountedWeaponRoot(PlayerBody.SlotView view)
        {
            // SlotView clears _renderers after returning its model to the pool. Never claim
            // attachments through that array or an out-of-date ParentedModel during a switch.
            var model = view._model;
            if (model == null || view.ParentedModel?.Value != model) return null;
            var root = model.transform;
            var parent = root.parent;
            return parent != null && (parent == view._bone || parent == view._alternativeHolsterBone) ? root : null;
        }

        private static bool SlotHasHeldItem(PlayerBody.SlotView view, EFT.InventoryLogic.Item held)
        {
            var item = view._item;
            if (held == null || item == null) return false;
            if (Gfl2Ref.Same(item, held)) return true;
            string id = held.Id;
            return !string.IsNullOrEmpty(id) && string.Equals(item.Id, id, StringComparison.Ordinal);
        }

        private void MaskWeaponTree(PlayerBody body, PlayerBody.SlotView slot, Transform root, bool release)
        {
            if (root == null) return;
            var record = new WearRecord { Body = body, IsWeaponSlot = true, WeaponSlot = slot, WeaponRoot = root,
                WeaponParent = slot == null ? root.parent : null };
            tempRenderers.Clear();
            root.GetComponentsInChildren(true, tempRenderers);
            for (int i = 0; i < tempRenderers.Count; i++)
            {
                var r = tempRenderers[i];
                if (release) UnhideRendererIfTracked(r);
                else TrackWearMask(r, record);
            }
        }

        // Slot lookups cross the IL2CPP boundary and fetch item IDs. Siblings can
        // share a lookup only for this synchronous sweep. Never cache the actual
        // renderer's parentage: an individual sight or magazine may have left.
        private struct WeaponMaskScan
        {
            private PlayerBody.SlotView lastSlot;
            private Transform lastRoot;
            private EFT.InventoryLogic.Item lastHeld;
            private bool heldMatch;

            // These two values are immutable during a synchronous sweep. Never memoize
            // ownership, held state, visibility, or a renderer's position in the tree.
            private PlayerBody lastBody;
            private int lastBodyId;
            private bool frameKnown;
            private int frame;

            internal int BodyId(PlayerBody body)
            {
                if (!ReferenceEquals(lastBody, body))
                {
                    lastBodyId = body.GetInstanceID();
                    lastBody = body;
                }
                return lastBodyId;
            }

            internal int Frame
            {
                get
                {
                    if (!frameKnown)
                    {
                        frame = Time.frameCount;
                        frameKnown = true;
                    }
                    return frame;
                }
            }

            // A nonzero Unity cached pointer means a live object. On a zero
            // pointer retain Unity's own lookup and special null semantics.
            internal static bool Live(UnityEngine.Object obj)
                => !ReferenceEquals(obj, null) && (obj.m_CachedPtr != IntPtr.Zero || obj != null);

            // A renderer still has to belong to this weapon on every visit.
            // A previous negative test for such a renderer proves the hand
            // cannot contain the weapon. Only the reverse relation remains.
            private struct HandRegion
            {
                private Transform weapon, hand;
                private bool classified, separate;

                internal bool Contains(Transform node, Transform root, Transform held)
                {
                    if (!Live(held)) return false;
                    bool samePair = ReferenceEquals(weapon, root) && ReferenceEquals(hand, held);
                    if (samePair)
                    {
                        if (!classified)
                        {
                            separate = !held.IsChildOf(root);
                            classified = true;
                        }
                        if (separate) return false;
                    }
                    if (Gfl2Ref.Same(node, held) || node.IsChildOf(held)) return true;
                    if (!samePair)
                    {
                        weapon = root;
                        hand = held;
                        classified = false;
                    }
                    return false;
                }
            }

            private HandRegion firstRegion, secondRegion;

            internal void ForgetRegions()
            {
                firstRegion = default;
                secondRegion = default;
            }

            internal bool ProtectedNode(Transform node, Transform root, Transform first, Transform second)
                => firstRegion.Contains(node, root, first) ||
                    (!ReferenceEquals(first, second) && secondRegion.Contains(node, root, second));
            internal Transform Mounted(PlayerBody.SlotView slot)
            {
                if (Gfl2Ref.Same(slot, lastSlot)) return lastRoot;
                ForgetRegions();
                lastSlot = slot;
                lastHeld = null;
                lastRoot = MountedWeaponRoot(slot);
                return lastRoot;
            }

            internal bool Holds(PlayerBody.SlotView slot, EFT.InventoryLogic.Item held)
            {
                if (held == null) return false;
                if (Gfl2Ref.Same(slot, lastSlot))
                {
                    if (Gfl2Ref.Same(held, lastHeld)) return heldMatch;
                    ForgetRegions();
                    lastHeld = held;
                    return heldMatch = SlotHasHeldItem(slot, held);
                }
                ForgetRegions();
                return SlotHasHeldItem(slot, held);
            }
        }

        private bool ShouldReleaseWeaponMask(Renderer r, WearRecord record, ref WeaponMaskScan mount)
        {
            var body = record.Body;
            if (!WeaponMaskScan.Live(body)) return true;
            var root = record.WeaponRoot;
            var slot = record.WeaponSlot;
            bool hasRoot = !ReferenceEquals(root, null);
            // Test ownership even on corpses. A sight can leave while the gun stays mounted.
            Transform node = null;
            if (hasRoot)
            {
                if (!WeaponMaskScan.Live(root)) return true;
                node = r.transform;
                if (!node.IsChildOf(root)) return true;
                if (slot != null)
                {
                    var mounted = mount.Mounted(slot);
                    if (!ReferenceEquals(mounted, root) && mounted != root) return true;
                }
            }
            int id = mount.BodyId(body);
            if (bodies.TryGetValue(id, out var owner) && (owner.WasDead || owner.IsCorpse))
            {
                mount.ForgetRegions();
                // The entire hand-held hierarchy can be detached while its meshes stay together.
                if (!hasRoot || slot != null || ReferenceEquals(record.WeaponParent, null)) return false;
                if (record.WeaponParent != null && root.IsChildOf(record.WeaponParent)) return false;
                if (root.IsChildOf(body.transform)) return false;
                var corpse = body.GetComponentInParent<EFT.Interactive.Corpse>();
                return corpse == null || !root.IsChildOf(corpse.transform);
            }
            if (!hasRoot) mount.ForgetRegions();
            if (!hasRoot) return IsCurrentlyHeldWeaponRenderer(body, r);
            bool hideAll = bodyPacks.TryGetValue(id, out var pack) && pack?.Policy?.hideAllWeapons == true;
            if (hideAll && slot != null) return false;
            // Re-read the owner's live cache stamp and both roots for every renderer.
            // NotifyWearChanged can invalidate these even when the frame hasn't advanced.
            if (owner != null && owner.HeldStateFrame == mount.Frame)
            {
                var first = owner.CachedHeldRootA;
                var second = owner.CachedHeldRootB;
                if (slot == null) return !hideAll ||
                    (!ReferenceEquals(root, first) && !ReferenceEquals(root, second) && root != first && root != second);
                return mount.Holds(slot, owner.CachedItemInHands) ||
                    mount.ProtectedNode(node, root, first, second);
            }
            mount.ForgetRegions();
            ResolveLiveHeldWeaponState(body, out var a, out var b, out var held);
            if (slot == null) return !hideAll || (root != a && root != b);
            return mount.Holds(slot, held) || IsProtectedHeldRenderer(r, a) || IsProtectedHeldRenderer(r, b);
        }

        private void ReleaseExpiredWeaponMasks(PlayerBody changedBody)
        {
            if (hiddenWeaponRenderers.Count == 0) return;
            expiredWear.Clear();
            var mount = default(WeaponMaskScan);
            foreach (var entry in hiddenWeaponRenderers)
            {
                var r = entry.Key;
                var record = entry.Value;
                if (!WeaponMaskScan.Live(r))
                {
                    expiredWear.Add(r);
                    continue;
                }
                if (!ReferenceEquals(changedBody, null) && !ReferenceEquals(changedBody, record.Body) &&
                    WeaponMaskScan.Live(changedBody) && record.Body != changedBody) continue;
                if (!ShouldReleaseWeaponMask(r, record, ref mount)) continue;
                // A renderer write can trigger a hierarchy change in the same sweep.
                mount.ForgetRegions();
                if (r.forceRenderingOff) r.forceRenderingOff = record.SavedForceOff;
                expiredWear.Add(r);
            }
            foreach (var r in expiredWear)
            {
                hiddenWeaponRenderers.Remove(r);
                hiddenWear.Remove(r);
            }
            expiredWear.Clear();
        }

        private static bool IsProtectedHeldRenderer(Renderer r, Transform protectHeldRoot)
        {
            if (r == null || protectHeldRoot == null) return false;
            Transform tr = r.transform;
            return Gfl2Ref.Same(tr, protectHeldRoot) || tr.IsChildOf(protectHeldRoot);
        }

        private static readonly EftFieldBinding BodyItemInHandsField =
            EftFieldBinding.Bind(typeof(PlayerBody), "_itemInHands");

        private void ResolveLiveHeldWeaponState(
            PlayerBody body,
            out Transform heldRootA,
            out Transform heldRootB,
            out EFT.InventoryLogic.Item activeItemInHands)
        {
            heldRootA = null;
            heldRootB = null;
            activeItemInHands = null;
            if (body == null) return;

            int bodyId = body.GetInstanceID();
            int curFrame = Time.frameCount;
            if (bodies.TryGetValue(bodyId, out var cachedOwner) && cachedOwner != null && cachedOwner.HeldStateFrame == curFrame)
            {
                heldRootA = cachedOwner.CachedHeldRootA;
                heldRootB = cachedOwner.CachedHeldRootB;
                activeItemInHands = cachedOwner.CachedItemInHands;
                return;
            }

            if (!bodyPlayers.TryGetValue(bodyId, out var p) || p == null)
                p = cachedOwner != null && cachedOwner.OwnerHostResolved ? cachedOwner.CachedPlayer : body.GetComponentInParent<Player>();
            if (p != null)
            {
                // Always resolve held weapon roots in BOTH first-person and third-person views!
                // (OriginalRig.ResolveWeaponTransform intentionally returns null in 1st-person to skip 3rd-person arm IK,
                // which must NEVER cause HideSlotViewRenderers to treat the 1st-person held firearm as holstered wear!)
                heldRootA = p.HandsController?.HandsHierarchy?.Self ?? p.HandsController?.ControllerGameObject?.transform;
                heldRootB = p.PlayerBones?.Weapon_Root_Anim ?? p.PlayerBones?.WeaponRoot?.Original;
                activeItemInHands = p.HandsController?.Item;
            }
            else
            {
                if (!bodyObserved.TryGetValue(bodyId, out var obs) || obs == null)
                    obs = cachedOwner != null && cachedOwner.OwnerHostResolved ? cachedOwner.CachedObserved : body.GetComponentInParent<EFT.NextObservedPlayer.ObservedPlayerView>();
                if (obs != null)
                {
                    var bab = obs.BundleAnimationBones;
                    heldRootA = bab?._handsHierarchy?.Self ?? bab?._itemInHands?.transform ?? obs.WeaponRoot?.Original;
                    heldRootB = obs.PlayerBones?.Weapon_Root_Anim;
                }
                else if (cachedOwner == null || cachedOwner.Portrait)
                {
                    var poser = body.GetComponentInParent<global::MenuPlayerPoser>();
                    if (poser != null)
                    {
                        object wAnim = EftReflectionBindings.PoserWeaponAnimatorField?.GetValue(poser);
                        var wRoot = poser.PBones?.Weapon_Root_Anim;
                        if (wAnim != null && wRoot != null && wRoot.gameObject.activeInHierarchy)
                            heldRootA = wRoot;
                    }
                }
            }

            if (activeItemInHands == null && BodyItemInHandsField != null)
            {
                var bindable = Gfl2Cast.As<Diz.Binding.IBindable<EFT.InventoryLogic.Item>>(BodyItemInHandsField.GetValue(body));
                if (bindable != null) activeItemInHands = bindable.Value;
            }

            if (cachedOwner != null)
            {
                cachedOwner.HeldStateFrame = curFrame;
                cachedOwner.CachedHeldRootA = heldRootA;
                cachedOwner.CachedHeldRootB = heldRootB;
                cachedOwner.CachedItemInHands = activeItemInHands;
            }
        }

        private static bool IsUnderHolsterOrSlingAnchor(Transform tr, Transform stopAt)
        {
            for (Transform anc = tr; anc != null && !Gfl2Ref.Same(anc, stopAt); anc = anc.parent)
            {
                string n = anc.name;
                if (string.IsNullOrEmpty(n)) continue;
                if (n.IndexOf("holster", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("on_back", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("scabbard", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("sling", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IsUnderHeldWeaponHierarchy(Transform tr, Transform stopAt, Transform heldRootA, Transform heldRootB)
        {
            if (tr == null) return false;
            if (heldRootA != null && (Gfl2Ref.Same(tr, heldRootA) || tr.IsChildOf(heldRootA)))
                return true;
            if (heldRootB != null && (Gfl2Ref.Same(tr, heldRootB) || tr.IsChildOf(heldRootB)))
                return true;

            // P0-2: When authoritative held-weapon roots are resolved and tr is NOT a child of either root,
            // skip the expensive 24-level Transform.name allocation walk completely!
            if (heldRootA != null || heldRootB != null)
                return false;

            if (IsUnderHolsterOrSlingAnchor(tr, stopAt))
                return false;

            int depth = 0;
            for (Transform anc = tr; anc != null && !Gfl2Ref.Same(anc, stopAt) && depth < 24; anc = anc.parent, depth++)
            {
                string n = anc.name;
                if (string.IsNullOrEmpty(n)) continue;
                if (string.Equals(n, "Weapon_Root_Anim", StringComparison.Ordinal) ||
                    string.Equals(n, "Weapon_root", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(n, "Weapon_root_3rd", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(n, "Base HumanPalm", StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        internal bool IsCurrentlyHeldWeaponRenderer(PlayerBody body, Renderer r)
        {
            if (body == null || r == null) return false;
            int bodyId = body.GetInstanceID();
            if (bodyPacks.TryGetValue(bodyId, out var pack) && pack?.Policy != null && pack.Policy.hideAllWeapons)
                return false;

            ResolveLiveHeldWeaponState(body, out var heldRootA, out var heldRootB, out var inHands);
            if (IsUnderHeldWeaponHierarchy(r.transform, body.transform, heldRootA, heldRootB))
                return true;

            if (inHands != null && body.SlotViews != null)
            {
                for (int i = 0; i < ExtraMascotHiddenSlots.Length; i++)
                {
                    if (!body.SlotViews.TryGetByKey(ExtraMascotHiddenSlots[i], out var sv) || sv?._item == null)
                        continue;
                    if (Gfl2Ref.Same(sv._item, inHands) ||
                        (!string.IsNullOrEmpty(sv._item.Id) && string.Equals(sv._item.Id, inHands.Id, StringComparison.Ordinal)))
                    {
                        if (sv._renderers != null)
                        {
                            for (int ri = 0; ri < sv._renderers.Length; ri++)
                                if (Gfl2Ref.Same(sv._renderers[ri], r)) return true;
                        }
                        if (sv._model != null && r.transform.IsChildOf(sv._model.transform))
                            return true;
                        var pm = sv.ParentedModel?.Value;
                        if (pm != null && r.transform.IsChildOf(pm.transform))
                            return true;
                    }
                }
            }
            return false;
        }

        private void UnhideRendererIfTracked(Renderer r)
        {
            if (r != null && hiddenWear.TryGetValue(r, out var hw))
            {
                if (r.forceRenderingOff) r.forceRenderingOff = hw.SavedForceOff;
                hiddenWear.Remove(r);
                hiddenWeaponRenderers.Remove(r);
            }
        }

        // An inactive loot prefab can share the pooled item root with the worn dress.
        private readonly struct WearLootRoots
        {
            private readonly Transform modelLoot, parentedLoot;

            internal WearLootRoots(PlayerBody.SlotView view)
            {
                var model = view?._model;
                var parented = view?.ParentedModel?.Value;
                modelLoot = model == null ? null : FindLoot(model.GetComponent<global::DressItem>());
                parentedLoot = parented == null || Gfl2Ref.Same(parented, model) ? null : FindLoot(parented.GetComponent<global::DressItem>());
            }

            internal static Transform FindLoot(global::DressItem parts)
            {
                if (parts == null) return null;
                var loot = parts.LootPrefab;
                var worn = parts.DressPrefab;
                if (loot == null || worn == null || worn.transform.IsChildOf(loot.transform)) return null;
                return loot.transform;
            }

            internal bool Contains(Component r) =>
                (modelLoot != null && r.transform.IsChildOf(modelLoot)) ||
                (parentedLoot != null && r.transform.IsChildOf(parentedLoot));
        }

        internal void ReleaseWornGear(PlayerBody.SlotView view)
        {
            if (view == null) return;
            var slot = view.EquipmentSlot;
            if (Array.IndexOf(WearSlots, slot) < 0 && slot != EFT.InventoryLogic.EquipmentSlot.Pockets &&
                slot != EFT.InventoryLogic.EquipmentSlot.SecuredContainer) return;
            var body = view._playerBody;
            if (body == null) return;
            int id = body.GetInstanceID();
            if (bodies.TryGetValue(id, out var owner) && owner != null)
            {
                owner.GearSyncDirty = true;
                owner.NextWearScan = 0f;
            }
            if (fittedHeadGear.Count != 0 || adaptedRigidMeshes.Count != 0)
            {
                var model = view._model;
                var parented = view.ParentedModel?.Value;
                RestoreHeadGearModel(body, model);
                if (!Gfl2Ref.Same(parented, model)) RestoreHeadGearModel(body, parented);
            }
            if (hiddenWear.Count == 0 && adaptedSkinnedGear.Count == 0 && !pendingPreviewMasks.ContainsKey(id)) return;
            RestoreSlotRenderers(view, body);
        }

        private static void RestoreHeadFit(Transform root, FittedHeadGearRecord fit)
        {
            // Respect external position or scale changes made after fitting.
            if ((root.localPosition - fit.AppliedLocalPos).sqrMagnitude <= 1e-8f)
                root.localPosition = fit.SavedLocalPos;
            if ((root.localScale - fit.AppliedLocalScale).sqrMagnitude <= 1e-8f)
                root.localScale = fit.SavedLocalScale;
        }

        private void RestoreHeadGearModel(PlayerBody body, GameObject model)
        {
            if (model == null) return;
            var root = model.transform;
            if (fittedHeadGear.TryGetValue(root, out var fit) && Gfl2Ref.Same(fit.Body, body))
            {
                RestoreHeadFit(root, fit);
                fittedHeadGear.Remove(root);
            }
            if (adaptedRigidMeshes.Count == 0) return;
            rigidMfScratch.Clear();
            model.GetComponentsInChildren(true, rigidMfScratch);
            foreach (var mf in rigidMfScratch)
            {
                if (mf == null || !adaptedRigidMeshes.TryGetValue(mf, out var saved) || !Gfl2Ref.Same(saved.Body, body)) continue;
                if (Gfl2Ref.Same(mf.sharedMesh, saved.AdaptedMesh) && saved.OriginalMesh != null)
                    mf.sharedMesh = saved.OriginalMesh;
                adaptedRigidMeshes.Remove(mf);
            }
        }

        private void RestoreSlotRenderers(PlayerBody.SlotView v, PlayerBody departingBody = null)
        {
            PendingPreviewMask pending = null;
            if (departingBody != null) pendingPreviewMasks.TryGetValue(departingBody.GetInstanceID(), out pending);

            void Restore(Renderer r)
            {
                if (r == null) return;
                if (departingBody == null)
                {
                    UnhideRendererIfTracked(r);
                    return;
                }
                if (hiddenWear.TryGetValue(r, out var wear) && Gfl2Ref.Same(wear.Body, departingBody))
                    UnhideRendererIfTracked(r);
                if (pending != null && pending.TryTake(r, out var original) && r.forceRenderingOff)
                    r.forceRenderingOff = original;
                if (adaptedSkinnedGear.Count > 0 && Gfl2Cast.Is<SkinnedMeshRenderer>(r, out var smr) &&
                    adaptedSkinnedGear.TryGetValue(smr, out var saved) && Gfl2Ref.Same(saved.Body, departingBody))
                {
                    RestoreSkinnedGear(smr, saved);
                    adaptedSkinnedGear.Remove(smr);
                }
            }

            if (v._renderers != null)
            {
                for (int i = 0; i < v._renderers.Length; i++)
                    Restore(v._renderers[i]);
            }
            if (v.Dresses != null)
            {
                foreach (var dress in v.Dresses)
                {
                    if (dress == null) continue;
                    // The model scan below includes inactive children. Independent dresses still need their own pass.
                    var model = v._model;
                    if (model != null && dress.transform.IsChildOf(model.transform)) continue;
                    tempRenderers.Clear();
                    dress.GetComponentsInChildren(true, tempRenderers);
                    for (int ri = 0; ri < tempRenderers.Count; ri++)
                        Restore(tempRenderers[ri]);
                }
            }
            if (v._model != null)
            {
                tempRenderers.Clear();
                v._model.GetComponentsInChildren(true, tempRenderers);
                for (int ri = 0; ri < tempRenderers.Count; ri++)
                    Restore(tempRenderers[ri]);
            }
            var parented = v.ParentedModel?.Value;
            if (parented != null && !Gfl2Ref.Same(parented, v._model))
            {
                tempRenderers.Clear();
                parented.GetComponentsInChildren(true, tempRenderers);
                for (int ri = 0; ri < tempRenderers.Count; ri++)
                    Restore(tempRenderers[ri]);
            }
        }

        private void HideOrRestoreSlotRenderer(PlayerBody body, Renderer r, bool protectHeldWeapons, Transform heldRootA, Transform heldRootB, bool isWeaponSlot, WearLootRoots lootRoots)
        {
            if (r == null || lootRoots.Contains(r)) return;
            if (protectHeldWeapons && IsUnderHeldWeaponHierarchy(r.transform, body.transform, heldRootA, heldRootB))
            {
                UnhideRendererIfTracked(r);
                return;
            }
            HideWearRenderer(body, r, isWeaponSlot);
        }

        private void HideSlotViewRenderers(
            PlayerBody body,
            EFT.InventoryLogic.EquipmentSlot slot,
            Transform heldRootA = null,
            Transform heldRootB = null,
            EFT.InventoryLogic.Item activeItemInHands = null,
            bool protectHeldWeapons = false,
            bool isWeaponSlot = false)
        {
            if (body?.SlotViews == null || !body.SlotViews.TryGetByKey(slot, out var v) || v == null) return;
            if (slot == EFT.InventoryLogic.EquipmentSlot.FirstPrimaryWeapon ||
                slot == EFT.InventoryLogic.EquipmentSlot.SecondPrimaryWeapon ||
                slot == EFT.InventoryLogic.EquipmentSlot.Holster || slot == EFT.InventoryLogic.EquipmentSlot.Scabbard)
            {
                var root = MountedWeaponRoot(v);
                if (root != null)
                {
                    bool held = protectHeldWeapons && (SlotHasHeldItem(v, activeItemInHands) ||
                        IsUnderHeldWeaponHierarchy(root, body.transform, heldRootA, heldRootB));
                    MaskWeaponTree(body, v, root, held);
                }
                return;
            }
            if (!HasWearModel(v)) return;
            if (protectHeldWeapons && v._item != null && activeItemInHands != null)
            {
                if (Gfl2Ref.Same(v._item, activeItemInHands) ||
                    (!string.IsNullOrEmpty(v._item.Id) && string.Equals(v._item.Id, activeItemInHands.Id, StringComparison.Ordinal)))
                {
                    RestoreSlotRenderers(v);
                    return;
                }
            }
            var lootRoots = new WearLootRoots(v);
            if (v._renderers != null)
            {
                foreach (var r in v._renderers)
                    HideOrRestoreSlotRenderer(body, r, protectHeldWeapons, heldRootA, heldRootB, isWeaponSlot, lootRoots);
            }
            if (v.Dresses != null) foreach (var dress in v.Dresses)
                if (dress != null)
                {
                    // Use the current hierarchy, including during a slot handoff.
                    var model = v._model;
                    if (model != null && dress.transform.IsChildOf(model.transform)) continue;
                    tempRenderers.Clear();
                    dress.GetComponentsInChildren(true, tempRenderers);
                    for (int ri = 0; ri < tempRenderers.Count; ri++)
                        HideOrRestoreSlotRenderer(body, tempRenderers[ri], protectHeldWeapons, heldRootA, heldRootB, isWeaponSlot, lootRoots);
                }
            if (v._model != null)
            {
                tempRenderers.Clear();
                v._model.GetComponentsInChildren(true, tempRenderers);
                for (int ri = 0; ri < tempRenderers.Count; ri++)
                    HideOrRestoreSlotRenderer(body, tempRenderers[ri], protectHeldWeapons, heldRootA, heldRootB, isWeaponSlot, lootRoots);
            }
            var parented = v.ParentedModel?.Value;
            // The model and its parented handle normally point at one hierarchy.
            // Keep the second pass only during handoff, when both trees exist.
            if (parented != null && !Gfl2Ref.Same(parented, v._model))
            {
                tempRenderers.Clear();
                parented.GetComponentsInChildren(true, tempRenderers);
                for (int ri = 0; ri < tempRenderers.Count; ri++)
                    HideOrRestoreSlotRenderer(body, tempRenderers[ri], protectHeldWeapons, heldRootA, heldRootB, isWeaponSlot, lootRoots);
            }
        }

        private void HideIncompatibleWear(PlayerBody body)
        {
            if (body == null || body.SlotViews == null) return;
            int bodyId = body.GetInstanceID();
            bodyPacks.TryGetValue(bodyId, out var pack);
            bool forceHideWeapons = pack?.Policy != null && pack.Policy.hideAllWeapons;
            bool headOnly = pack?.Policy != null && pack.Policy.headOnlyMode;

            // BodyHoodedDress belongs to BodySkins[Body] (Ragman hoodie/parka): hide whenever Slot 0 Body is replaced (!headOnly),
            // and restore in tactical head-only mode!
            var hooded = Gfl2Cast.As<Component>(BodyHoodedDress?.GetValue(body));
            if (hooded != null)
            {
                tempRenderers.Clear();
                hooded.GetComponentsInChildren(true, tempRenderers);
                for (int ri = 0; ri < tempRenderers.Count; ri++)
                {
                    var hr = tempRenderers[ri];
                    if (hr == null) continue;
                    if (headOnly)
                    {
                        if (hiddenSkinLods.TryGetValue(hr, out var sh)) { hr.forceRenderingOff = sh.SavedForceOff; hiddenSkinLods.Remove(hr); }
                        if (hiddenWear.TryGetValue(hr, out var wh)) { hr.forceRenderingOff = wh.SavedForceOff; hiddenWear.Remove(hr); hiddenWeaponRenderers.Remove(hr); }
                    }
                    else
                    {
                        HideSkinLodRenderer(body, hr);
                    }
                }
            }

            if (!forceHideWeapons && ShouldShowWornGearForBody(body, pack))
            {
                UnhideBodyWearRenderers(body);
                return;
            }

            RestoreCommanderHeadGearSlots(body);
            foreach (var slot in WearSlots)
                HideSlotViewRenderers(body, slot);

            ResolveLiveHeldWeaponState(body, out var heldRootA, out var heldRootB, out var activeItemInHands);
            if (heldRootA == null && originals.TryGetValue(bodyId, out var rig) && rig != null)
                heldRootA = rig.ResolveWeaponTransform();

            for (int i = 0; i < ExtraMascotHiddenSlots.Length; i++)
            {
                HideSlotViewRenderers(
                    body,
                    ExtraMascotHiddenSlots[i],
                    forceHideWeapons ? null : heldRootA,
                    forceHideWeapons ? null : heldRootB,
                    forceHideWeapons ? null : activeItemInHands,
                    !forceHideWeapons,
                    !forceHideWeapons);
            }

            if (forceHideWeapons)
            {
                if (heldRootA != null)
                {
                    MaskWeaponTree(body, null, heldRootA, false);
                }
                if (heldRootB != null && !Gfl2Ref.Same(heldRootB, heldRootA))
                {
                    MaskWeaponTree(body, null, heldRootB, false);
                }
            }
        }
    }
}
