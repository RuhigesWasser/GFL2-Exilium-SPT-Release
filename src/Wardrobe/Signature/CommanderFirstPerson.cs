using System;
using System.IO;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using UnityEngine;
using Object=UnityEngine.Object;
using CameraManager=EFT.CameraControl.CameraManager;

namespace Gfl2.Destroyer
{
    public sealed partial class DestroyerAppearance
    {
        private CommanderLooks commanderPlans;
        private CommanderView commanderView;
        private bool commanderReadFailed;
        private Player commanderLocal;
        internal CommanderLooks CommanderPlans => commanderPlans ?? (commanderPlans = new CommanderLooks(Signatures,
            Path.Combine(BepInEx.Paths.ConfigPath,"local.gfl2.commander-looks.json"),msg => Logger.LogWarning(msg)));
        internal int CommanderFirstPersonType => commanderView!=null && !commanderView.Parked ? commanderView.Type : 0;
        internal GameObject CommanderFirstPersonRoot => commanderView!=null && !commanderView.Parked ? commanderView.Root : null;
        internal int CommanderFirstPersonDrawCount { get; private set; }

        internal void RefreshCommanderAppearance()
        {
            commanderReadFailed=false;
            ResetCommanderView();
        }

        private void ResetCommanderView()
        {
            commanderView?.Dispose();
            commanderView=null;
            commanderLocal=null;
        }

        private void OnDisable() => ClearWorldAppearances();

        private void LateUpdate()
        {
            var world=Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            var camera=CameraManager.Exist ? CameraManager.Instance.Camera : null;
            if (world==null || catalog==null || !camera || wardrobe?.IsOpen==true)
            {
                ClearWorldAppearances();
                return;
            }
            if (!ReferenceEquals(world,appearanceWorld))
            {
                ClearWorldAppearances();
                appearanceWorld=world;
            }
            TrimWorldCameras(camera);
            var player=world.MainPlayer;
            if (!player && world is HideoutGameWorld)
            {
                if (!localHideout) localHideout=Object.FindObjectOfType<HideoutPlayer>();
                player=localHideout;
            }
            try { UpdateWorldDolls(world,camera,player); }
            catch (Exception e)
            {
                ClearWorldDolls();
                WarnOnce("world-cosmetic-update","Character cosmetic skipped: "+e.Message);
            }
            // Only squad weapons use the appearance pass in this Demo.
        }

        private void RefreshLocalPresentation(Player player)
        {
            if (commanderReadFailed) return;
            try
            {
                if (commanderPlans==null)
                {
                    if (Signatures==null) { commanderReadFailed=true; return; }
                    try { var plans=CommanderPlans; }
                    catch (Exception e)
                    {
                        commanderReadFailed=true;
                        WarnOnce("commander-config","Cannot read cosmetic preferences: "+e.Message);
                        return;
                    }
                }
                if (!commanderPlans.Enabled)
                {
                    if (commanderView!=null) ResetCommanderView();
                    return;
                }
                if (!CanShowCommanderView(player))
                {
                    ParkCommander(player);
                    return;
                }
                var hands=player.HandsController;
                var item=hands?.Item;
                var host=hands?.ControllerGameObject;
                if (!CommanderView.HasVisuals(hands) || item==null || !host || !host.activeInHierarchy ||
                    CommanderCategory.Resolve(item)==0)
                {
                    ParkCommander(player);
                    return;
                }
                var tree=hands.HandsHierarchy?.Self ?? host.transform;
                if (!tree || !tree.gameObject.activeInHierarchy) { ParkCommander(player); return; }
                var anchor=hands.WeaponRoot;
                if (!anchor || (anchor!=tree && !anchor.IsChildOf(tree))) anchor=tree;
                if (!anchor.gameObject.activeInHierarchy)
                {
                    ParkCommander(player);
                    return;
                }
                if (commanderView==null || !commanderView.Matches(player,tree,anchor,item))
                {
                    ResetCommanderView();
                    commanderLocal=player;
                    int type=CommanderCategory.Resolve(item);
                    SignatureBook.Look look=null;
                    if (type>0) CommanderPlans.TryGetActive(type,out look);
                    commanderView=new CommanderView(player,tree,anchor,item,look==null ? 0 : type,look);
                }
                if (commanderView.Type!=0)
                {
                    try { commanderView.Prepare(Signatures,CameraManager.Instance.Camera); }
                    catch (Exception e)
                    {
                        // Leave the failed selection cached until the user switches
                        // models. Never re-decode a corrupt mesh every frame.
                        commanderView.Suspend();
                        WarnOnce("commander-model:"+e.GetType().Name,"First-person model skipped: "+e.Message);
                    }
                }
            }
            catch (Exception e)
            {
                ResetCommanderView();
                WarnOnce("commander-create:"+e.GetType().Name,"First-person cosmetic skipped: "+e);
            }
        }

        private bool CanShowCommanderView(Player player)
        {
            return player && (player.IsYourPlayer || player is HideoutPlayer) && player.FirstPersonPointOfView &&
                player.PlayerBody && player.PlayerBody.PointOfView.Value==EPointOfView.FirstPerson &&
                (player.HealthController==null || player.HealthController.IsAlive) &&

                !ExternalCameraBridge.IsExternalFreecamActive && !ExternalCameraBridge.IsExternalThirdPersonActive;
        }

    }

    internal sealed partial class CommanderView : IDisposable
    {
        private readonly Player player;
        internal readonly bool FirstPerson;
        internal SignatureHeldModel WorldModel { get; private set; }
        internal readonly PlayerBody OwnerBody;
        private readonly OriginalRig costume;
        private Vector3 compactOffset;
        internal Transform Anchor => anchor;
        private readonly Transform tree, anchor;
        private readonly EFT.InventoryLogic.Item item;
        private readonly SignatureBook.Look look;
        internal readonly int Type;
        internal GameObject Root {get;private set;}
        private readonly List<Renderer> candidates = new List<Renderer>();
        private readonly List<Renderer> originals = new List<Renderer>();
        private readonly List<Renderer> masked = new List<Renderer>();
        private Renderer[] visuals;
        private Quaternion localRotation;
        private Vector3 localPosition;
        private float size;
        private float scanAt;
        private int children;
        private bool failed, shown, fitted, readyToDraw;
        private Camera drawing;
        private int layer;
        private Bounds art;
        private Quaternion authorFrame;
        private string bookModel;

        internal CommanderView(Player owner,Transform visualRoot,Transform origin,EFT.InventoryLogic.Item current,
            int type,SignatureBook.Look choice,bool firstPerson=true,PlayerBody body=null,OriginalRig rig=null)
        {
            FirstPerson=firstPerson; player=owner; tree=visualRoot; anchor=origin; item=current; Type=type; look=choice;
            OwnerBody=body ? body : owner ? owner.PlayerBody : null;
            costume=rig;
        }
        internal bool Matches(Player p,Transform t,Transform a,EFT.InventoryLogic.Item it) =>
            p==player && (!p || p.PlayerBody==OwnerBody) && t==tree && a==anchor && ReferenceEquals(item,it) &&
            (!Parked || CanRetain(Time.unscaledTimeAsDouble));
        internal bool Current()
        {
            if (Parked || !OwnerBody || !anchor || !tree || !anchor.gameObject.activeInHierarchy || !tree.gameObject.activeInHierarchy) return false;
            // Observed actors have a separate controller; the registry checks its ownership.
            if (ReferenceEquals(player,null)) return !FirstPerson;
            if (!player || player.PlayerBody!=OwnerBody || (player.HealthController!=null && !player.HealthController.IsAlive)) return false;
            var hands=player.HandsController;
            if (!HasVisuals(hands) || !hands.ControllerGameObject || !hands.ControllerGameObject.activeInHierarchy ||
                !ReferenceEquals(hands.Item,item) || (hands.HandsHierarchy?.Self ?? hands.ControllerGameObject.transform)!=tree) return false;
            var origin=hands.WeaponRoot;
            return (origin && (origin==tree || origin.IsChildOf(tree)) ? origin : tree)==anchor;
        }

        internal void Prepare(SignatureBook book,Camera camera)
        {
            if (failed || !camera || !SignatureWorldCamera.Supported) return;
            RefreshPresentation(camera);
            if (originals.Count==0 || (camera.cullingMask & (1<<layer))==0) return;
            RefreshDisplayTrack(camera);
            if (!FirstPerson && fitted && fittedDisplaySpace!=DisplaySpace) fitted=false;
            if (!Root)
            {
                failed=true;
                string model=book.Skin(look.skin).model;
                bookModel=model;
                Root=new GameObject(FirstPerson ? "CommanderCosmetic" : "DollCosmetic") { hideFlags=HideFlags.HideAndDontSave };
                Root.layer=layer;
                try
                {
                    var subject=SignatureAttachment.Create(Root.transform,book,look,layer,held:true,world:true,firstPerson:FirstPerson);
                    if (!subject) throw new InvalidDataException("Could not load "+model);
                    visuals=subject.GetComponentsInChildren<Renderer>(true);
                    WorldModel=subject.AddComponent<SignatureHeldModel>();
                    foreach (var r in visuals)
                    {
                        r.forceRenderingOff=true;
                        if (FirstPerson && r is ParticleSystemRenderer fx &&
                            fx.renderMode!=ParticleSystemRenderMode.Mesh)
                        {
                            // Protect the close camera only from oversized billboards.
                            // Keep authored mesh effects, radiance, colour and alpha intact.
                            fx.maxParticleSize=Mathf.Min(fx.maxParticleSize,.16f);
                        }
                    }
                    PrepareWorldMaterials();
                    authorFrame=SignatureVisual.ViewerBasis(model);
                    BindPulseSocket(subject.GetComponent<SignatureVisualLease>());
                    movingLease=subject.GetComponent<SignatureVisualLease>();
                    PrepareViewArt();
                    if (!FirstPerson) FitDollContact(subject.GetComponent<SignatureVisualLease>());
                    bool have=false;
                    foreach (var r in visuals)
                    {
                        if (!r.enabled || !(r is MeshRenderer) || !r.gameObject.activeInHierarchy) continue;
                        // Light strips and shells can extend past the solid silhouette.
                        // They must not affect the costume's placement or scale.
                        if (!r.sharedMaterial || !r.sharedMaterial.HasProperty("_MapSpecCubeRef")) continue;
                        if (!have) { art=r.bounds; have=true; } else art.Encapsulate(r.bounds);
                    }
                    if (!have || art.size.sqrMagnitude<.00001f) throw new InvalidDataException("No renderable model "+model);
                    fitted=Fit(camera);
                    failed=false;
                }
                catch
                {
                    Root.SetActive(false);Object.Destroy(Root);Root=null;
                    throw;
                }
            }
            if (!fitted) fitted=Fit(camera);
            Follow();
        }

        private void FindOriginals(Camera camera)
        {
            candidates.Clear();
            tree.GetComponentsInChildren(true,candidates);
            originals.Clear();
            nativeFrames.Clear();
            glassFrames.Clear();
            imageLayers.Clear();
            pulseCards.Clear();
            float largest=0;
            foreach (var r in candidates)
            {
                if (!r || (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer))) continue;
                if (r is MeshRenderer && r.GetComponent<MeshFilter>()?.sharedMesh==null) continue;
                if (r is SkinnedMeshRenderer skin && (!skin.sharedMesh ||
                    (skin.rootBone && skin.rootBone!=tree && !skin.rootBone.IsChildOf(tree)))) continue;
                if (r.GetComponentInParent<SignatureVisualLease>()!=null) continue;
                // A generated additive card contributes neither to the original
                // silhouette nor to the dimensions used to fit a new appearance.
                if (CollectPulseCard(r)) continue;
                if (IsDisplayFrame(r)) nativeFrames.Add(r);
                originals.Add(r);
                if (!Visible(r,camera)) continue;
                float extent=r.bounds.size.sqrMagnitude;
                if (extent>largest) { layer=r.gameObject.layer; largest=extent; }
            }
            if (Root)
                foreach (var r in visuals) if (r) r.gameObject.layer=layer;
        }

        private static bool Visible(Renderer r, Camera camera) => r && r.enabled && !r.forceRenderingOff &&
            r.gameObject.activeInHierarchy && (camera.cullingMask & (1<<r.gameObject.layer))!=0 &&
            r.shadowCastingMode!=UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;

        private static Vector3 ExtentsIn(Matrix4x4 m,Vector3 e)
        {
            return new Vector3(Mathf.Abs(m.m00)*e.x+Mathf.Abs(m.m01)*e.y+Mathf.Abs(m.m02)*e.z,
                Mathf.Abs(m.m10)*e.x+Mathf.Abs(m.m11)*e.y+Mathf.Abs(m.m12)*e.z,
                Mathf.Abs(m.m20)*e.x+Mathf.Abs(m.m21)*e.y+Mathf.Abs(m.m22)*e.z);
        }
        private bool Fit(Camera camera)
        {
            bool any=false;
            var box=new Bounds();
            var fitSpace=DisplaySpace;
            var worldToLocal=fitSpace.worldToLocalMatrix;
            foreach (var r in originals)
            {
                if (!Visible(r,camera)) continue;
                var tr = r is SkinnedMeshRenderer s && s.rootBone ? s.rootBone : r.transform;
                var m = worldToLocal * tr.localToWorldMatrix;
                var local = r.localBounds;
                var b=new Bounds(m.MultiplyPoint3x4(local.center),2*ExtentsIn(m,local.extents));
                if (b.size.sqrMagnitude<.00001f || b.size.sqrMagnitude>16f) continue;
                if (!any) { box=b; any=true; } else box.Encapsulate(b);
            }
            if (!any) return false;
            Vector3 span = box.size;
            Vector3 x = span.x>=span.y && span.x>=span.z ? Vector3.right :
                span.y>=span.z ? Vector3.up : Vector3.forward;
            Vector3 y = x==Vector3.right ? (span.y>span.z ? Vector3.up : Vector3.forward) :
                x==Vector3.up ? (span.x>span.z ? Vector3.right : Vector3.forward) :
                (span.x>span.y ? Vector3.right : Vector3.up);
            var reference = FirstPerson ? camera.transform : OwnerBody ? OwnerBody.transform : tree;
            var placement=PlacementSpace;
            if (Vector3.Dot(placement.TransformDirection(x),reference.forward)<0) x=-x;
            if (Vector3.Dot(placement.TransformDirection(y),reference.up)<0) y=-y;
            if (FirstPerson) ReadPresentationBasis(ref x,ref y);
            else if (displayBody && Mathf.Abs(x.y)>.99f && CommanderCategory.Resolve(item)!=7 &&
                (anchor.name=="Weapon_root" || anchor.name=="Weapon_root_3rd" || portraitCamera))
            {
                // This hierarchy has authored forward/up axes. Picking the sign
                // from a drawing animation can flip the model at the next rebind.
                x=Vector3.down;
                y=Vector3.forward;
            }
            var facing = Quaternion.LookRotation(Vector3.Cross(x,y),y);
            localRotation=facing*Quaternion.Inverse(authorFrame);
            var authoredSize=ExtentsIn(Matrix4x4.Rotate(localRotation),art.size);
            // A doll's signature model can be much smaller or larger than the
            // host. Reject invalid geometry, not a valid cross-category pairing.
            float hostWidth=Mathf.Abs(Vector3.Dot(span,x));
            float modelWidth=Mathf.Abs(Vector3.Dot(authoredSize,x));
            if (!(hostWidth>.001f && modelWidth>.001f) ||
                float.IsInfinity(hostWidth) || float.IsInfinity(modelWidth)) return false;
            size=Mathf.Clamp(hostWidth/Mathf.Max(.01f,modelWidth),.62f,1.04f);
            lightHalfSpan = x * (.44f*size*Mathf.Abs(Vector3.Dot(authoredSize,x)));
            // Measure centres in one basis before applying the host's nonuniform
            // view-model scale. Applying it only to the offset shifts the whole mesh.
            // Bound the projection of the decorative model in narrow viewports.
            // Work only in object space and never modify the actual camera.
            float narrow=FirstPerson ? Mathf.InverseLerp(70f,40f,camera.fieldOfView) : 0f;
            float width=Mathf.Abs(Vector3.Dot(span,x));
            float height=Mathf.Abs(Vector3.Dot(span,y));
            localPosition=box.center + (x * width * .18f + y * height * .092f)*narrow;
            if (FirstPerson)
            {
                FitNativeContact(bookModel,x,y,narrow);
                lightHalfSpan=x*(.44f*size*Mathf.Abs(Vector3.Dot(authoredSize,x)));
            }
            if (!FirstPerson) fittedDisplaySpace=fitSpace;
            if (!FirstPerson && Type==1)
                compactOffset=size*(x*Mathf.Abs(Vector3.Dot(authoredSize,x))*.24f+
                    y*Mathf.Abs(Vector3.Dot(authoredSize,y))*.15f);
            return true;
        }

        private void Follow()
        {
            if (!fitted || !Root || !anchor) return;
            // The knife controller drives both arms, including slashes with zero rifle IK.
            if (!FirstPerson && Type==7 && costume!=null && item is EFT.InventoryLogic.Knife &&
                costume.TryBladeGrip(out var handCentre,out var handBasis,out var handScale))
            {
                Root.transform.localScale=Vector3.one*handScale;
                Root.transform.SetPositionAndRotation(handCentre-handBasis*(dominant*handScale),
                    handBasis*Quaternion.Inverse(authorFrame));
                return;
            }
            if (!FirstPerson && FollowDollPose()) return;
            var placement=PlacementSpace;
            var rotated=placement.rotation*localRotation;
            var s=placement.lossyScale;
            var axes=Matrix4x4.Rotate(Quaternion.Inverse(localRotation));
            var stretch=ExtentsIn(axes,new Vector3(Mathf.Abs(s.x),Mathf.Abs(s.y),Mathf.Abs(s.z))) * size;
            if (FirstPerson && FollowNativeContact(rotated,stretch)) return;
            var center=placement.TransformPoint(localPosition);
            if (!FirstPerson && Type==1 && costume!=null && costume.TryCosmeticPalm(out var palm))
                center=palm+placement.TransformVector(compactOffset);
            Root.transform.SetPositionAndRotation(center-rotated*Vector3.Scale(art.center,stretch),rotated);
            Root.transform.localScale=stretch;
        }

        private bool placingForHands;
        // The visual must be in its current animation pose when Unity skins
        // the arms. Only Begin() may mask the host or bind the screen image.
        internal bool PrepareHandPlacement(Camera camera)
        {
            if(!camera || !FirstPerson || drawing || !fitted || !Root || !Root.activeInHierarchy ||
               (camera.cullingMask & (1<<layer))==0)return false;
            placingForHands=true;
            try
            {
                PlaceVisual(camera);
                return true;
            }
            finally { placingForHands=false; }
        }

        private void PlaceVisual(Camera camera)
        {
            if (FirstPerson) SamplePresentationView();
            if (!FirstPerson && !framePose) PrepareDollArm();
            Follow();
            ApplyDisplayTrack();
            if (FirstPerson) FrameOriginalHands(camera);
            FitInsertArt();
            frameReady=false;
            if (FirstPerson && lensMix>0) FollowPresentationView(camera);
            else if(!placingForHands)SetWindowState(false,camera);
        }

        internal bool Begin(Camera camera)
        {
            if (drawing || !fitted || !Root || !Root.activeInHierarchy || (camera.cullingMask & (1<<layer))==0) return false;
            PlaceVisual(camera);
            BindHostImage(camera);
            drawing=camera;
            return Show(camera);
        }
        private bool Show(Camera camera)
        {
            bool visible=false;
            foreach (var r in visuals)
                if (r && r.enabled && r.gameObject.activeInHierarchy && r is MeshRenderer) { visible=true; break; }
            if (!visible) return false;
            bool sourceVisible=false;
            foreach (var r in originals)
            {
                if (!Visible(r,camera) || !r.transform.IsChildOf(tree)) continue;
                sourceVisible=true;
                // Retain only the host's live image, never its housing.
                if (FirstPerson && lensMix>.12f && PreserveImageLayer(r)) continue;
                masked.Add(r);
                r.forceRenderingOff=true;
            }
            if (!sourceVisible)
            {
                rescan=true;
                scanAt=Mathf.Min(scanAt,Time.unscaledTime+.10f);
                return false;
            }
            shown=true;
            if (!FirstPerson) ApplyDollPose();
            PreparePulse(camera);
            // Keep the manual model out of the engine's automatic forward
            // queues. Only enable DrawRenderer once main camera culling is over.
            if (readyToDraw) ExposeForManualPass();
            return true;
        }
        internal void ExposeForManualPass()
        {
            if (!shown) return;
            readyToDraw=true;
            foreach (var r in visuals) if (r) r.forceRenderingOff=false;
        }
        private void Restore()
        {
            pulseShown=false;
            if (!FirstPerson) RestoreDollPose();
            if (shown && visuals!=null) foreach (var r in visuals) if (r) r.forceRenderingOff=true;
            shown=false;
            foreach (var r in masked) if (r) r.forceRenderingOff=false;
            masked.Clear();
        }
        internal bool ResumeAfterCamera(Camera parent,bool ready)
        {
            // The parent's pose and first-person image were already sampled. Rebuild
            // the masks without advancing either when returning from another view.
            if (drawing || !parent || !Current() || !fitted || !Root || !Root.activeInHierarchy ||
                !WorldModel || (parent.cullingMask & (1<<layer))==0) return false;
            drawing=parent;
            readyToDraw=ready;
            return Show(parent);
        }
        internal void CloseFrame()
        {
            Restore();
            drawing=null;
            readyToDraw=false;
        }
        internal void Suspend()
        {
            failed=true;
            Dispose();
        }
        public void Dispose()
        {
            RestoreHostOutput();
            CloseFrame();
            if (!FirstPerson) ReleaseDollArm();
            ReleaseSurfaceLights();
            if (Root) { Root.SetActive(false); Object.Destroy(Root); }
            Root=null;
            WorldModel=null;
        }
    }
}
