using System;
using EFT;
using EFT.UI;
using UnityEngine;
using Item=EFT.InventoryLogic.Item;

namespace Gfl2.Destroyer
{
    internal sealed partial class OriginalRig
    {
        // Portrait instances can coexist, including two previews of the same outfit.
        // Keep this distinct from the wardrobe's one editable presentation.
        internal CommanderView SquadView;

        // Lowered melee clips animate the hand directly, even at zero arm IK weight.
        // Seat the cosmetic between the proximal and distal phalanges of the
        // curled fingers. The hand already has its final EFT animation here.
        internal bool TryPortraitBladeGrip(out Vector3 point,out Quaternion basis,out float size)
        {
            point=Vector3.zero;
            basis=Quaternion.identity;
            size=1f;
            if (!Alive || !portrait || limbs==null || limbs.Length<2) return false;
            var hand=limbs[1];
            if (hand?.GripFirst==null || hand.GripLast==null || hand.GripFirst.Length<2 ||
                hand.GripFirst.Length!=hand.GripLast.Length || !proxy[hand.End]) return false;
            Vector3 index=Vector3.zero,pinky=Vector3.zero;
            for (int i=0;i<hand.GripFirst.Length;i++)
            {
                var a=proxy[hand.GripFirst[i]];
                var b=proxy[hand.GripLast[i]];
                if (!a || !b) return false;
                var centre=(a.position+b.position)*.5f;
                if (i==0) index=centre;
                pinky=centre;
                point+=centre;
            }
            point/=hand.GripFirst.Length;
            var axis=index-pinky;
            var up=proxy[hand.End].position-point;
            var normal=Vector3.Cross(axis,up);
            if (axis.sqrMagnitude<.000001f || normal.sqrMagnitude<1e-10f) return false;
            basis=Quaternion.LookRotation(normal,Vector3.Cross(normal,axis));
            size=Mathf.Clamp(modelScale*1.174f,.78f,1.08f);
            return true;
        }

        internal void EndSquadPreview()
        {
            var previous=SquadView;
            if (previous==null) return;
            SquadView=null;
            if (Gfl2Ref.Same(HeldAppearance,previous.WorldModel)) HeldAppearance=null;
            previous.Dispose();
        }
    }

    public sealed partial class DestroyerAppearance
    {
        private bool IsEquippedDollPortrait(BodyOwner owner,out bool escort)
        {
            escort=false;
            if (!owner.Portrait || !owner.Body || owner.IsCorpse || owner.WasDead ||
                string.IsNullOrEmpty(owner.BoundCharacterId) || sync==null) return false;
            string id=PreviewOwner(owner);
            string equipment=owner.Body.Equipment?.Id;
            if (!string.IsNullOrEmpty(id) && vanillaPreviewProfileIds.Contains(id)) return false;
            if (sync.FindEscort(id,equipment)!=null)
            {
                escort=true;
                return true;
            }
            // Personal PMC/Scav previews and anonymous AI stand-ins keep their native gear.
            // Only accept a registered remote character that actually owns this binding.
            if (string.IsNullOrEmpty(id) || IsSelfProfile(id) || actors?.KnownAI(id)==true ||
                Assignments==null) return false;
            var choice=sync.Resolve(id,equipment);
            if (string.IsNullOrEmpty(choice)) return false;
            var assigned=Assignments.ResolveRemotePlayer(choice,remoteAppearances.Value);
            return catalog.FindNonSelfPlayable(assigned)?.Character.id==owner.BoundCharacterId;
        }

        // A single editable PMC panel. Reuse its validated snapshot until a successful
        // commit or a host category change. Browsing other finishes never changes it.
        private int commanderPortraitType, commanderPortraitRevision=-1;
        private SignatureBook.Look commanderPortraitLook;

        private SignatureBook.Look CommanderPortraitLook(int type)
        {
            var plans=CommanderPlans;
            if (commanderPortraitType!=type || commanderPortraitRevision!=plans.Revision)
            {
                plans.TryGetActive(type,out commanderPortraitLook);
                commanderPortraitType=type;
                commanderPortraitRevision=plans.Revision;
            }
            return commanderPortraitLook;
        }

        private void PoseEquippedPortrait(OriginalRig rig,BodyOwner owner,int layer)
        {
            try
            {
                // Scope the exception for real equipment to the open wardrobe's
                // own left-hand model. Other inventory and squad views stay independent.
                bool commander=false;
                bool escort=false;
                if (!commander && (rig.WearsTarkovGear || !IsEquippedDollPortrait(owner,out escort)))
                {
                    rig.EndSquadPreview();
                    return;
                }
                var book=Signatures;
                var doll=commander ? null : book?.Find(owner.BoundCharacterId);
                var tree=rig.ResolveWeaponTransform();
                if (book==null || (!commander && doll==null) || !tree || !tree.gameObject.activeInHierarchy)
                {
                    rig.EndSquadPreview();
                    return;
                }
                ResolveLiveHeldWeaponState(owner.Body,out _,out _,out var item);
                int category=CommanderCategory.Resolve(item);
                var plan=commander && category>0 ? CommanderPortraitLook(category) : null;
                if (category==0 || (commander && plan==null))
                {
                    rig.EndSquadPreview();
                    return;
                }
                bool native=SignatureHeldLayer.Supported &&
                    bodyPacks.TryGetValue(owner.Body.GetInstanceID(),out var pack) &&
                    pack.OriginalLibrary?.Layer?.Active==true;
                var display=rig.SquadView;
                if (display==null || !display.MatchesPortrait(owner.Body,tree,item,doll,plan,book,layer,native,escort))
                {
                    rig.EndSquadPreview();
                    var view=owner.Body.GetComponentInParent<PlayerModelView>(true);
                    var camera=view ? view.GetComponentInChildren<Camera>(true) : null;
                    if (!camera || view.PlayerBody!=owner.Body) return;
                    var look=plan ?? book.Read(doll);
                    if (!book.Installed(book.Skin(look.skin))) return;
                    display=new CommanderView(null,tree,tree,item,commander ? category : doll.type,look,false,owner.Body,rig);
                    rig.SquadView=display;
                    display.InitPortrait(view,camera,doll,book,layer,native && camera.targetTexture,escort);
                }
                display.PosePortrait();
            }
            catch (Exception error)
            {
                rig.EndSquadPreview();
                WarnOnce("squad-portrait:"+owner.BoundCharacterId+":"+error.GetType().Name,
                    "Using the original portrait item for "+owner.BoundCharacterId+": "+error.Message);
            }
        }
    }

    internal sealed partial class CommanderView
    {
        private Camera portraitCamera;
        private PlayerModelView portraitOwner;
        private string portraitCharacter;
        private int portraitRevision,portraitLayer;
        private bool portraitNative,portraitCommander,portraitEscort;

        internal bool MatchesPortrait(PlayerBody body,Transform host,Item current,SignatureBook.Doll doll,
            SignatureBook.Look plan,SignatureBook book,int expectedLayer,bool native,bool escort)
        {
            if (!portraitOwner || portraitOwner.PlayerBody!=body || !portraitCamera ||
                !portraitCamera.transform.IsChildOf(portraitOwner.transform) ||
                OwnerBody!=body || tree!=host || !Gfl2Ref.Same(item,current) ||
                portraitCommander!=(plan!=null) || portraitEscort!=escort || portraitLayer!=expectedLayer ||
                portraitNative!=(native && portraitCamera.targetTexture) || (!failed && !Root)) return false;
            if (portraitCommander) return ReferenceEquals(look,plan) || look.Same(plan);
            if (portraitCharacter!=doll.id || Type!=doll.type) return false;
            if (portraitRevision!=book.Revision)
            {
                if (failed || !look.Same(book.Read(doll))) return false;
                portraitRevision=book.Revision;
            }
            return true;
        }

        internal void InitPortrait(PlayerModelView view,Camera camera,SignatureBook.Doll doll,SignatureBook book,int targetLayer,bool native,bool escort)
        {
            portraitOwner=view;
            portraitCamera=camera;
            portraitCommander=doll==null;
            portraitEscort=escort;
            portraitCharacter=doll?.id;
            portraitRevision=book.Revision;
            portraitLayer=targetLayer;
            portraitNative=native;
            failed=true;
            Root=new GameObject(portraitCommander ? "Commander cosmetic" : "Squad cosmetic"){layer=targetLayer,hideFlags=HideFlags.HideAndDontSave};
            var subject=SignatureAttachment.Create(Root.transform,book,look,targetLayer,held:native);
            if (!subject) {Dispose();return;}
            if (native) WorldModel=subject.AddComponent<SignatureHeldModel>();
            bookModel=book.Skin(look.skin).model;
            authorFrame=SignatureVisual.ViewerBasis(bookModel);
            visuals=subject.GetComponentsInChildren<Renderer>(true);
            bool have=false;
            foreach(var r in visuals)
            {
                if (!Gfl2Cast.Is<MeshRenderer>(r) || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                if (!have){art=r.bounds;have=true;}else art.Encapsulate(r.bounds);
            }
            if (!have || art.size.sqrMagnitude<.00001f){Dispose();return;}
            string defaultModel=portraitCommander ? null : book.Skin(doll.skinId)?.model;
            if (Type==7)
            {
                // A long blade is carried by its handle. Its centre can be far
                // away from either hand when the underlying pose carries a rifle.
                if (!portraitCommander)
                {
                    armFrame=new OriginalRig.DollArmFrame();
                    compact=true;
                    if (!string.IsNullOrEmpty(defaultModel)) costume.SampleHands(armFrame,defaultModel);
                }
                if (SignatureVisual.DollSlot(bookModel,"Grip",out var grip))
                    dominant=new Vector3(0,grip.y,grip.z);
            }
            else
            {
                // Remote co-op previews can use the same skin but keep their own grip.
                // Lobby previews keep native compact pistol poses via portrait=true.
                ConfigureDollPose(bookModel,defaultModel,portraitEscort,true);
                FitDollContact(subject.GetComponent<SignatureVisualLease>());
            }
            Root.transform.SetParent(costume.Holder.parent,false);
            failed=false;
        }

        internal void BeforePortraitPose()
        {
            ReleaseDollArm();
        }

        internal void PosePortrait()
        {
            if (failed || !Root) return;
            var camera=portraitCamera;
            var node=tree.Find("weapon");
            if (!fitted || displayBody!=node)
            {
                Restore();
                displayBody=node;
                FindOriginals(camera);
                if (!displayBody) RefreshDisplayTrack(camera);
                fitted=Fit(camera);
            }
            // The game can replace the nested item hierarchy or enable a new LOD
            // without changing the preview's root. Do not cache a partial mask.
            if (fitted && (camera.cullingMask & (1<<portraitLayer))!=0)
            {
                for(int i=masked.Count-1;i>=0;--i)
                {
                    var old=masked[i];
                    if (old && old.enabled && old.gameObject.activeInHierarchy &&
                        old.shadowCastingMode!=UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly &&
                        (camera.cullingMask & (1<<old.gameObject.layer))!=0 && old.transform.IsChildOf(tree))
                    {
                        if (!old.forceRenderingOff) old.forceRenderingOff=true;
                        continue;
                    }
                    if (old)old.forceRenderingOff=false;
                    masked.RemoveAt(i);
                }
                candidates.Clear();
                tree.GetComponentsInChildren(false,candidates);
                foreach(var r in candidates)
                {
                    if (!(Gfl2Cast.Is<MeshRenderer>(r) || Gfl2Cast.Is<SkinnedMeshRenderer>(r)) || !Visible(r,camera)) continue;
                    // Visible excludes meshes already hidden by another component.
                    masked.Add(r);
                    r.forceRenderingOff=true;
                }
            }
            else Restore();
            if (masked.Count==0)
            {
                if (Root.activeSelf) Root.SetActive(false);
                costume.HeldAppearance=null;
                return;
            }
            if (!Root.activeSelf)Root.SetActive(true);
            if (portraitCommander && Type==7 &&
                costume.TryPortraitBladeGrip(out var centre,out var handle,out var scale))
            {
                Root.transform.localScale=Vector3.one*scale;
                Root.transform.SetPositionAndRotation(centre-handle*(dominant*scale),
                    handle*Quaternion.Inverse(authorFrame));
                costume.HeldAppearance=WorldModel;
                return;
            }
            PrepareDollArm();
            Follow();
            // The one-handed solver can limit wrist roll after placing the prop.
            // Keep the authored handle-to-wrist transform through that correction.
            if (Type==7 && framePose && primaryWeight>=.999f && armFrame?.Guide!=null && costume.DollWrist)
            {
                var hand=costume.DollWrist;
                var grip=armFrame.Guide;
                var basis=hand.rotation*Quaternion.Inverse(grip.Rotation);
                Root.transform.SetPositionAndRotation(hand.position-basis*(grip.RightWrist*Root.transform.localScale.x),
                    basis*Quaternion.Inverse(authorFrame));
            }
            costume.HeldAppearance=WorldModel;
        }
    }
}
