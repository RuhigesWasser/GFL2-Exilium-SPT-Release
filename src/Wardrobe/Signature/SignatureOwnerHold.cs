using EFT;
using UnityEngine;
using Item = EFT.InventoryLogic.Item;

namespace Gfl2.Destroyer
{
    public sealed partial class DestroyerAppearance
    {
        // A private, disabled visual may outlive the short camera grace period.
        // Only worldDolls owns it. Never transfer a root, lease, renderer or arm
        // state to another actor. Bound the input payload, not estimated VRAM.
        private const int DormantLimit501=4;
        private const long DormantPayload501=96L*1024*1024;
        private const float DormantSeconds501=22.75f;

        // A registered profile can survive a seat replacement, or belong to a co-op peer.
        // Require the actual local roster as well as the same player and commander objects.
        private bool IsLocalEscort501(Player local,Player player,string profileId)
        {
            if (!local || !player || string.IsNullOrEmpty(profileId) || !IsEscortActor(profileId,null)) return false;
            var active=EchelonRuntime.ActiveMembers;
            for (int i=0;i<active.Count;i++)
            {
                var m=active[i];
                if (m!=null && m.ProfileId==profileId && Gfl2Ref.Same(m.Player,player) &&
                    Gfl2Ref.Same(m.Commander,local)) return true;
            }
            return false;
        }

        private bool TryRestDoll501(WorldDoll entry)
        {
            if (appearanceDepth>1 || (appearanceDepth==1 && ActiveAppearance.Views.Count!=0)) return false;
            long bytes=entry.View.WorldPayload501;
            if (bytes<=0 || bytes>DormantPayload501) return false;
            int count=0;
            long remaining=DormantPayload501-bytes;
            foreach(var pair in worldDolls)
            {
                var other=pair.Value;
                if (other.DormantBytes<=0) continue;
                if (++count>=DormantLimit501 || other.DormantBytes>remaining) return false;
                remaining-=other.DormantBytes;
            }
            if (!entry.View.TryRest501()) return false;
            entry.DormantBytes=bytes;
            return true;
        }
    }

    internal sealed partial class CommanderView
    {
        internal long WorldPayload501 => movingLease && movingLease.World && !movingLease.FirstPerson
            ? movingLease.PayloadBytes501 : 0L;

        internal bool SameDormantHost501(Player p,Transform t,Transform a,Item it) =>
            !FirstPerson && !failed && Parked && p && p==player && p.PlayerBody==OwnerBody &&
            t==tree && a==anchor && Gfl2Ref.Same(item,it) && Root && !Root.activeSelf &&
            WorldModel && movingLease;

        internal bool TryRest501()
        {
            if (FirstPerson || failed || drawing || !fitted || !Root || !Root.activeInHierarchy ||
                !WorldModel || !movingLease || !Park(Time.unscaledTimeAsDouble)) return false;
            if (shown || framePose || masked.Count!=0 || readyToDraw) return false;
            Root.SetActive(false);
            return !Root.activeSelf;
        }

        // The normal park timeout still applies to transient actions. This path
        // is entered only after checking the same live, registered escort, item,
        // hierarchy, outfit, grip, look, world and absolute offscreen deadline.
        internal bool TryResume501(SignatureBook book,Camera camera)
        {
            if (FirstPerson || failed || drawing || shown || masked.Count!=0 || !Parked ||
                !Root || Root.activeSelf || !WorldModel || !movingLease || !sceneLightData ||
                !probeAnchor || visuals==null || visuals.Length==0) return false;
            try
            {
                // Keep the immutable authored contact points and finger storage.
                // Discard all tracking/calibration acquired before going offscreen.
                if (armFrame!=null)
                    armFrame=new OriginalRig.DollArmFrame {
                        Guide=armFrame.Guide, Vertical=armFrame.Vertical, PistolPair=armFrame.PistolPair,
                        SavedLeft=armFrame.SavedLeft, SavedRight=armFrame.SavedRight, SupportFingers=armFrame.SupportFingers
                    };
                blend=primaryWeight=0f;
                DollSupportResidual=-1;
                displayBody=displayDriver=fittedDisplaySpace=motionFrame=null;
                displayReference=null;
                hasBodyRest=driverReady=separatePart=false;
                warmed=fitted=false;
                nextLight=lastSample=0;
                // Parked forces a scan of the actual host before fitting. Do not
                // expose even one frame of the previous owner's native mask.
                Prepare(book,camera);
                if (Parked || !fitted || !Current() || !Root || !WorldModel ||
                    Root.layer!=layer || WorldModel.gameObject.layer!=layer) return false;
                foreach(var r in visuals) if (!r || !r.forceRenderingOff) return false;
                ApplyDisplayTrack();
                // Reset the cosmetic drivers before Unity restarts play-on-awake
                // emitters. Do not manually play any child particle systems.
                foreach(var a in Root.GetComponentsInChildren<SignatureFxAnimator>(true)) if (a) a.Sample(0);
                foreach(var c in Root.GetComponentsInChildren<SignatureFxClock>(true)) if (c) c.ResetClock501();
                foreach(var g in Root.GetComponentsInChildren<SignatureFxGradient>(true)) if (g) g.ResetGradient501();
                Root.SetActive(true);
                return Root.activeInHierarchy;
            }
            catch (System.Exception)
            {
                // The caller disposes this entry and takes the ordinary create path.
                failed=true;
                return false;
            }
        }
    }
}
