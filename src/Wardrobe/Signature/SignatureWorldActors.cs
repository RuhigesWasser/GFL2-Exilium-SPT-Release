using System;
using System.Collections.Generic;
using EFT;
using EFT.NextObservedPlayer;
using UnityEngine;
using Item = EFT.InventoryLogic.Item;

namespace Gfl2.Destroyer
{
    internal sealed partial class OriginalRig
    {
        internal int WorldBodyFrame = -1;

        // Read contact in the wardrobe proxy, never the engine's animator.
        internal bool TryCosmeticPalm(out Vector3 point)
        {
            point=Vector3.zero;
            if (!Alive || limbs==null || limbs.Length<2 || limbs[1]==null) return false;
            var hand=limbs[1];
            if (!proxy[hand.End]) return false;
            point=proxy[hand.End].TransformPoint(hand.SourcePalm);
            return true;
        }
    }

    public sealed partial class DestroyerAppearance
    {
        // World views use the bound wardrobe identity, never the commander's
        // first-person switches. The scene object belongs to the costume, not the pool.
        private sealed class WorldDoll
        {
            internal BodyOwner Owner;
            internal OriginalRig Rig;
            internal ObservedPlayerView Remote;
            internal string Character;
            internal SignatureBook.Look Look;
            internal CommanderView View;
            internal int Revision;
            internal int Touched;
            internal bool Visible, EscortPistol;
            internal float KeepUntil;
            internal int DormantFrame=-1;
            internal long DormantBytes;
        }

        private readonly Dictionary<int, WorldDoll> worldDolls = new Dictionary<int, WorldDoll>();
        private readonly List<int> worldDollExpired = new List<int>();
        private readonly List<int> deferredWorldDolls=new List<int>(8);
        private int worldDollFrame=-1, worldLookRevision;
        private readonly Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Plane> worldDollFrustum = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Plane>(6);
        private readonly Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Plane> worldDollOpticFrustum = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Plane>(6);
        private readonly Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Plane> worldDollPassFrustum = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Plane>(6);
        private GameWorld worldDollWorld;
        private WorldDoll worldDollLocal;
        internal int CommanderWorldViewCount { get; private set; }
        internal GameObject CommanderWorldLocalRoot => worldDollLocal?.View.Root;
        internal int CommanderWorldLocalType => worldDollLocal?.View.Type ?? 0;
        internal int CommanderWorldLocalSkin => worldDollLocal?.Look.skin ?? 0;
        internal float DollSupportWeight => worldDollLocal?.View.DollSupportWeight ?? -1;
        internal float DollSupportResidual => worldDollLocal?.View.DollSupportResidual ?? -1;

        // The first rendering camera populates Unity's skinned vertex stream.
        // Solve once alongside the wardrobe pose before any camera can cache it.
        private void PoseWorldDoll(int id,OriginalRig rig)
        {
            if (worldDolls.Count==0 || !worldDolls.TryGetValue(id,out var d) || d.Rig!=rig ||
                !d.Visible || d.Touched!=Time.frameCount || !d.View.Root || d.Owner.WasDead ||
                d.Owner.IsCorpse || d.Character!=d.Owner.BoundCharacterId) return;
            try
            {
                if (!d.View.Current()) return;
                if (!d.Owner.Own && rig.WorldBodyFrame != Time.frameCount)
                    PoseLateBody(id,rig,d.View);
                d.View.PrepareDollArm();
            }
            catch (Exception ex)
            {
                d.View.ReleaseDollArm();
                WarnOnce("world-doll-pose:"+ex.GetType().Name,"Doll pose unavailable: "+ex.Message);
            }
        }

        // A camera activated after the regular character pass can expose
        // a new participant. Its wrists must never read an earlier frame.
        private void PoseLateBody(int id, OriginalRig rig, CommanderView view)
        {
            var camera = Camera.current;
            if (!camera && EFT.CameraControl.CameraManager.Exist)
                camera = EFT.CameraControl.CameraManager.Instance.Camera;
            float distance = 0f;
            if (camera)
            {
                float zoom = Mathf.Clamp(60f / Mathf.Max(4f,camera.fieldOfView),1f,12f);
                distance = (rig.Holder.position - camera.transform.position).sqrMagnitude / (zoom * zoom);
            }
            view.ReleaseDollArm();
            if (bodyPlayers.TryGetValue(id,out var player) && player && !EchelonRescueSystem.IsActorDowned(player) &&
                bodyPacks.TryGetValue(id,out var pack) && !pack.IsEnemyPack)
                rig.CheckSoles(pack.SolePoints);
            rig.Pose(false,false,distance<=196f,false,distance>784f,distance>484f,
                distance>196f && distance<=784f,distance);
            rig.WorldBodyFrame = Time.frameCount;
            bodyVisibleFrame[id] = Time.frameCount;
        }

        private void ClearWorldDolls()
        {
            foreach (var entry in worldDolls.Values)
            {
                entry.View.ReleaseDollArm();
                entry.View.Dispose();
            }
            worldDolls.Clear();
            worldDollExpired.Clear();
            deferredWorldDolls.Clear();
            worldDollFrame=-1;
            worldDollWorld = null;
            worldDollLocal = null;
            CommanderWorldViewCount = 0;
        }

        private bool IsWorldDollParticipant(BodyOwner owner, Player player, ObservedPlayerView observed, bool local)
        {
            if (local)
            {
                // Use actual POV: the camera mode's requested state can outlast a
                // temporary return to the native first-person view.
                return player && (!player.FirstPersonPointOfView ||
                    owner.Body.PointOfView.Value == EPointOfView.ThirdPerson ||
                    owner.Body.PointOfView.Value == EPointOfView.FreeCamera ||
                    ExternalCameraBridge.IsExternalFreecamActive || ExternalCameraBridge.IsExternalThirdPersonActive);
            }
            IPlayer actor = player ? (IPlayer)player : observed;
            if (actor == null || string.IsNullOrEmpty(actor.ProfileId)) return false;
            // Enemy wardrobe mimicry may bind a playable character ID as well.
            // Restrict AI to known party members; corroborate remote player skins
            // with the same registration/override that supplied their identity.
            if (owner.CachedIsFriendly || IsEscortActor(actor.ProfileId, null)) return true;
            if (actor.IsAI || actors?.KnownAI(actor.ProfileId) == true || sync == null) return false;
            string personal = sync.Resolve(actor.ProfileId, null);
            if (string.IsNullOrEmpty(personal)) return false;
            string mapped = Assignments?.ResolveRemotePlayer(personal, remoteAppearances.Value);
            return catalog.FindNonSelfPlayable(mapped)?.Character.id == owner.BoundCharacterId;
        }

        private bool WorldDollModel(BodyOwner owner, Player player, ObservedPlayerView remote,
            out Transform tree, out Transform anchor, out Item item)
        {
            tree = anchor = null;
            item = null;
            if (player)
            {
                var hands = player.HandsController;
                if (!CommanderView.HasVisuals(hands) || !hands.ControllerGameObject ||
                    !hands.ControllerGameObject.activeInHierarchy) return false;
                tree = hands.HandsHierarchy?.Self ?? hands.ControllerGameObject.transform;
                anchor = hands.WeaponRoot;
                item = hands.Item;
            }
            else if (remote)
            {
                var bones = remote.BundleAnimationBones;
                var hierarchy = bones?._handsHierarchy;
                tree = hierarchy?.Self ?? bones?._itemInHands?.transform;
                if (!tree) return false; // Never fall back to a character skeleton as a masking boundary.
                anchor = hierarchy?.GetTransformOutOfRangeSafe(ECharacterWeaponBones.Weapon_root);
                ResolveLiveHeldWeaponState(owner.Body, out _, out _, out item);
            }
            if (!tree || !tree.gameObject.activeInHierarchy || CommanderCategory.Resolve(item) == 0) return false;
            if (!anchor || !anchor.IsChildOf(tree)) anchor = tree;
            return anchor.gameObject.activeInHierarchy;
        }

        private void ReleaseWorldDollPose(int id)
        {
            if (worldDolls.Count!=0 && worldDolls.TryGetValue(id,out var entry))
                entry.View.ReleaseDollArm();
        }

        private bool TryDollBounds(int id,out Bounds box)
        {
            box=default;
            if (!bodyRenderers.TryGetValue(id,out var meshes)) return false;
            for (int i=0;i<meshes.Count;++i)
            {
                if (!meshes[i]) continue;
                box=meshes[i].bounds;
                // Some wardrobe meshes already include the extended arm and prop.
                // Only pad small meshes, so a narrow view cannot clip the body
                // bounds while still exposing a piece of the original model.
                box.Expand(Vector3.Max(Vector3.zero,Vector3.one*3f-box.size));
                return true;
            }
            return false;
        }

        private static bool DollInView(Bounds box, Vector3 eye, Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Plane> planes)
        {
            return (box.center-eye).sqrMagnitude<=12.25f || GeometryUtility.TestPlanesAABB(planes,box);
        }

        private void UpdateWorldDolls(GameWorld world, Camera main, Player local)
        {
            if (!Gfl2Ref.Same(world, worldDollWorld) || !world || !main || catalog == null || wardrobe?.IsOpen == true)
                ClearWorldDolls();
            if (!world || !main || catalog == null || wardrobe?.IsOpen == true) return;
            worldDollWorld = world;
            worldDollLocal = null;
            CommanderWorldViewCount = 0;
            int frame = Time.frameCount;
            deferredWorldDolls.Clear();
            worldDollFrame=frame;
            worldLookRevision=Signatures?.Revision ?? 0;
            GeometryUtility.CalculateFrustumPlanes(main,worldDollFrustum);
            var optic=EFT.CameraControl.CameraManager.Instance.OpticCameraManager?.Camera;
            if (!optic || optic==main || !optic.isActiveAndEnabled || optic.cameraType!=CameraType.Game)
                optic=null;
            if (optic) GeometryUtility.CalculateFrustumPlanes(optic,worldDollOpticFrustum);
            foreach (var pair in originals)
                UpdateWorldDoll(pair.Key,pair.Value,local,main,worldDollFrustum,optic,true);
            worldDollExpired.Clear();
            foreach (var pair in worldDolls)
                if (pair.Value.Touched!=frame && pair.Value.DormantFrame!=frame) worldDollExpired.Add(pair.Key);
            foreach (int id in worldDollExpired)
            {
                worldDolls[id].View.ReleaseDollArm();
                worldDolls[id].View.Dispose();
                worldDolls.Remove(id);
            }
        }

        private void UpdateWorldDoll(int id,OriginalRig rig,Player local,Camera primary,Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Plane> planes,
            Camera optic,bool defer)
        {
            int frame=Time.frameCount;
            float now=Time.unscaledTime;
            if (rig == null || !rig.Alive || !rig.Active || rig.WearsTarkovGear ||
                !bodies.TryGetValue(id,out var owner) || !owner.Body || owner.Portrait || owner.IsCorpse ||
                owner.WasDead || string.IsNullOrEmpty(owner.BoundCharacterId)) return;
            try
            {
                var doll = Signatures?.Find(owner.BoundCharacterId);
                if (doll == null) return;
                bodyPlayers.TryGetValue(id, out var player);
                bodyObserved.TryGetValue(id, out var remote);
                if (!player && !remote) return;
                IPlayer actor = player ? (IPlayer)player : remote;
                if (actor.PlayerBody != owner.Body || (actor.HealthController != null && !actor.HealthController.IsAlive) ||
                    (!string.IsNullOrEmpty(owner.ProfileId) && actor.ProfileId != owner.ProfileId)) return;
                bool self = player && (player == local || player.IsYourPlayer || Gfl2Cast.Is<HideoutPlayer>(player));
                if (!IsWorldDollParticipant(owner,player,remote,self)) return;

                worldDolls.TryGetValue(id,out var entry);
                bool sleeping=entry!=null && entry.DormantBytes>0;
                if (sleeping) entry.DormantFrame=-1;
                bool pastGrace=false,resumed=false;
                bool visible = true;
                Camera prepareCamera=primary;
                if (!self)
                {
                    if (!TryDollBounds(id,out var box)) return;
                    // Do not restore the host at an arbitrary world distance
                    // while the actor is still visible in a managed view.
                    visible=DollInView(box,primary.transform.position,planes);
                    if (!visible && optic && DollInView(box,optic.transform.position,worldDollOpticFrustum))
                    {
                        visible=true;
                        prepareCamera=optic;
                    }
                    if (!visible)
                    {
                        if (!defer) return;
                        deferredWorldDolls.Add(id);
                        if (entry==null) return;
                        pastGrace=now>=entry.KeepUntil;
                        if (pastGrace && (!player || remote || now-entry.KeepUntil>=DormantSeconds501)) return;
                    }
                }

                if (!WorldDollModel(owner,player,remote,out var tree,out var anchor,out var item))
                {
                    if (sleeping || pastGrace) return;
                    ParkDoll(entry,owner,rig,remote,doll.id,frame);
                    return;
                }
                // Match firearm vs melee weapon category: melee dolls holding vanilla firearms keep
                // their recognizable firearm visuals and show melee signatures only when holding melee.
                bool dollIsMelee = doll.type == 7;
                bool itemIsMelee = CommanderCategory.Resolve(item) == 7;
                if (dollIsMelee != itemIsMelee)
                {
                    if (sleeping || pastGrace) return;
                    ParkDoll(entry,owner,rig,remote,doll.id,frame);
                    return;
                }
                bool escortPistol = false;
                // The escort registration can arrive after the first friendly
                // view. A co-op player wearing the same outfit keeps their grip.
                escortPistol = !self && doll.type == 1 && IsEscortActor(actor.ProfileId, null);
                bool replace = entry == null || entry.Owner != owner || entry.Rig != rig || entry.Remote != remote ||
                    entry.EscortPistol!=escortPistol || entry.Character!=doll.id ||
                    !(sleeping ? entry.View.SameDormantHost501(player,tree,anchor,item)
                               : entry.View.Matches(player,tree,anchor,item));
                SignatureBook.Look look = null;
                if (!replace && entry.Revision != Signatures.Revision)
                {
                    look = Signatures.Read(doll);
                    replace = !look.Same(entry.Look);
                    if (!replace) entry.Revision = Signatures.Revision;
                }
                if (sleeping || pastGrace)
                {
                    bool eligible=!replace && !self && player && !remote &&
                        now>=entry.KeepUntil && now-entry.KeepUntil<DormantSeconds501 &&
                        IsLocalEscort501(local,player,actor.ProfileId) && !EchelonRescueSystem.IsActorDowned(player);
                    if (!visible)
                    {
                        if (eligible && (sleeping || TryRestDoll501(entry)))
                        {
                            // Deliberately separate from active pose and driver scheduling.
                            entry.Touched=-1;
                            entry.Visible=false;
                            entry.DormantFrame=frame;
                        }
                        return;
                    }
                    resumed=eligible && entry.View.TryResume501(Signatures,prepareCamera);
                    replace=!resumed;
                    if (resumed) entry.DormantBytes=0;
                }
                if (replace)
                {
                    if (!visible) return;
                    look = look ?? Signatures.Read(doll);
                    if (!Signatures.Installed(Signatures.Skin(look.skin))) return;
                    if (entry!=null)
                    {
                        entry.View.ReleaseDollArm();
                        entry.View.Dispose();
                    }
                    entry = new WorldDoll {
                        Owner = owner, Rig = rig, Remote = remote, Character = doll.id, Look = look,
                        Revision = Signatures.Revision, EscortPistol = escortPistol,
                        View = new CommanderView(player,tree,anchor,item,doll.type,look,false,owner.Body,rig)
                    };
                    entry.View.ConfigureDollPose(Signatures.Skin(look.skin).model,
                        Signatures.Skin(doll.skinId)?.model, escortPistol);
                    worldDolls[id] = entry;
                }
                entry.Touched = frame;
                entry.Visible = false;
                if (!visible) { entry.View.Park(Time.unscaledTimeAsDouble); return; }
                entry.KeepUntil = now + 1.25f;
                try { if (!resumed) entry.View.Prepare(Signatures,prepareCamera); }
                catch { entry.View.ReleaseDollArm(); entry.View.Suspend(); throw; }
                if (!entry.View.Root) { entry.View.ReleaseDollArm(); return; }
                entry.Visible = true;
                // Let the upcoming pose pass sample the current skeleton.
                // A late or additional camera still needs the pose immediately
                // if the character pass for this frame has already run.
                if (lastPose==frame) PoseWorldDoll(id,rig);
                CommanderWorldViewCount++;
                if (self) worldDollLocal = entry;
            }
            catch (Exception error)
            {
                WarnOnce("world-look:" + owner.BoundCharacterId + ":" + error.GetType().Name,
                    "World cosmetic fallback for " + owner.BoundCharacterId + ": " + error.Message);
            }
        }

        // An optic can be enabled, reoriented or manually rendered after LateUpdate.
        // Only revisit eligible party members that neither earlier frustum covered.
        private void PrepareLateDolls(Camera camera,Vector3 eye)
        {
            for (int i=deferredWorldDolls.Count-1;i>=0;--i)
            {
                int id=deferredWorldDolls[i];
                if (!TryDollBounds(id,out var box) || !DollInView(box,eye,worldDollPassFrustum) ||
                    !originals.TryGetValue(id,out var rig)) continue;
                deferredWorldDolls.RemoveAt(i);
                UpdateWorldDoll(id,rig,worldDollWorld.MainPlayer,camera,worldDollPassFrustum,null,false);
            }
        }

        private void CollectWorldDolls(Camera camera, List<CommanderView> views)
        {
            if (!camera || !worldDollWorld || wardrobe?.IsOpen==true ||
                !Rendering.EftSceneBridge.IsRaidWorldCamera(camera)) return;
            // A committed look can arrive between LateUpdate and pre-cull.
            // Rebuild on a fresh pass, never under a suspended parent's views.
            bool refit=appearanceDepth==1 && ActiveAppearance.Views.Count==0 &&
                worldLookRevision!=(Signatures?.Revision ?? 0);
            if (worldDollFrame!=Time.frameCount || refit)
            {
                var main=EFT.CameraControl.CameraManager.Instance.Camera;
                if (!main || !Gfl2Ref.Same(worldDollWorld,appearanceWorld)) return;
                UpdateWorldDolls(worldDollWorld,main,worldDollWorld.MainPlayer);
            }
            if (worldDolls.Count==0 && deferredWorldDolls.Count==0) return;
            bool optic=Rendering.EftSceneBridge.IsOpticCamera(camera);
            Vector3 eye=camera.transform.position;
            GeometryUtility.CalculateFrustumPlanes(camera,worldDollPassFrustum);
            if (deferredWorldDolls.Count!=0) PrepareLateDolls(camera,eye);
            foreach (var pair in worldDolls)
            {
                var d = pair.Value;
                if (!d.Visible || d.Touched != Time.frameCount || !d.View.Root ||
                    !bodies.TryGetValue(pair.Key,out var owner) || owner != d.Owner || !owner.Body ||
                    owner.Portrait || owner.WasDead || owner.IsCorpse || owner.BoundCharacterId != d.Character ||
                    !originals.TryGetValue(pair.Key,out var rig) || rig != d.Rig || !rig.Alive || !rig.Active ||
                    rig.WearsTarkovGear) continue;
                try
                {
                    bodyPlayers.TryGetValue(pair.Key,out var player);
                    if (!player && (!d.Remote || !bodyObserved.TryGetValue(pair.Key,out var observed) ||
                        observed!=d.Remote || observed.PlayerBody!=owner.Body ||
                        (observed.HealthController!=null && !observed.HealthController.IsAlive))) continue;
                    if (d==worldDollLocal)
                    {
                        if (optic || !IsWorldDollParticipant(owner,player,null,true)) continue;
                    }
                    else
                    {
                        if (!TryDollBounds(pair.Key,out var box) ||
                            !DollInView(box,eye,worldDollPassFrustum)) continue;
                    }
                    if (d.Revision!=Signatures.Revision)
                    {
                        var definition=Signatures.Find(d.Character);
                        if (definition==null || !d.Look.Same(Signatures.Read(definition))) continue;
                        d.Revision=Signatures.Revision;
                    }
                    if (WorldDollModel(owner,player,d.Remote,out var tree,out var anchor,out var item) &&
                        d.View.Matches(player,tree,anchor,item)) views.Add(d.View);
                }
                catch (Exception error)
                {
                    WarnOnce("world-look-camera:" + d.Character + ":" + error.GetType().Name,
                        "Skipping stale world cosmetic: " + error.Message);
                }
            }
        }
    }
}
