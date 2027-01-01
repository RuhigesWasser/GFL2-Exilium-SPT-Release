using System;
using BepInEx.Configuration;
using EFT;
using UnityEngine;
using Item = EFT.InventoryLogic.Item;

namespace Gfl2.Destroyer
{
    public sealed partial class DestroyerAppearance
    {
        // The ordinary 1.25 s grace and 2 s interaction park are unchanged.
        // Only a local escort can keep its own disabled model after grace.
        private const int MaxSleepingEscorts=4;
        private const long MaxSleepingPayload=96L*1024*1024;
        private const float SleepSeconds=22.75f;
        private ConfigEntry<bool> escortSignatureCache;
        private int sleptViews,resumedViews;
        private long peakSleepingPayload;

        private void BindEscortSignatureCache()
        {
            escortSignatureCache=Config.Bind("Performance","EscortSignatureCache",false,
                "队友专武离镜缓存\n实验性队友专武离镜缓存。低档或内存保护生效时停用。 / Experimental offscreen escort weapon cache. Inactive on Low or under memory pressure.");
        }

        private bool CanSleep(WorldDoll entry, Player local, Player player, float now)
        {
            if (escortSignatureCache?.Value!=true || AdaptiveMemoryGovernor.ShouldPauseOptionalPrefetch ||
                PerformanceProfile.ResolvedTier==PerformanceTier.Low || !local || !player || entry.Remote ||
                now<entry.KeepUntil || now-entry.KeepUntil>=SleepSeconds || !player.IsAI ||
                player.HandsController==null || player.HandsController.Destroyed) return false;
            string profile=player.ProfileId;
            if (string.IsNullOrEmpty(profile) || !IsEscortActor(profile,null)) return false;
            var members=EchelonRuntime.ActiveMembers;
            for (int i=0;i<members.Count;i++)
            {
                var m=members[i];
                if (m!=null && m.ProfileId==profile && ReferenceEquals(m.Player,player) &&
                    ReferenceEquals(m.Commander,local) && m.IsAlive && !m.IsDowned) return true;
            }
            return false;
        }

        private bool SleepDoll(WorldDoll entry)
        {
            if (appearanceDepth>1 || (appearanceDepth==1 && ActiveAppearance.Views.Count!=0)) return false;
            long bytes=entry.View.WorldPayloadBytes;
            if (bytes<=0 || bytes>MaxSleepingPayload) return false;
            long total=bytes;
            int count=1;
            foreach (var other in worldDolls.Values)
            {
                if (other.SleepingBytes<=0) continue;
                total+=other.SleepingBytes;
                if (++count>MaxSleepingEscorts || total>MaxSleepingPayload) return false;
            }
            if (!entry.View.TrySleep()) return false;
            entry.SleepingBytes=bytes;
            ++sleptViews;
            peakSleepingPayload=Math.Max(total,peakSleepingPayload);
            return true;
        }
    }

    internal sealed partial class CommanderView
    {
        internal long WorldPayloadBytes => movingLease && movingLease.World && !movingLease.FirstPerson
            ? movingLease.PayloadBytes : 0L;

        internal bool SameSleepingHost(Player p,Transform t,Transform a,Item it) =>
            !FirstPerson && !failed && Parked && p && ReferenceEquals(p,player) && p.PlayerBody==OwnerBody &&
            t==tree && a==anchor && ReferenceEquals(item,it) && Root && !Root.activeSelf && WorldModel && movingLease;

        internal bool TrySleep()
        {
            if (FirstPerson || failed || drawing || !fitted || !Root || !Root.activeInHierarchy ||
                !WorldModel || !movingLease || !Park(Time.unscaledTimeAsDouble) ||
                shown || framePose || masked.Count!=0 || readyToDraw) return false;
            Root.SetActive(false);
            return !Root.activeSelf;
        }

        internal bool TryWake(SignatureBook book,Camera camera)
        {
            if (FirstPerson || failed || drawing || shown || masked.Count!=0 || !Parked ||
                !Root || Root.activeSelf || !WorldModel || !movingLease || !sceneLightData ||
                !probeAnchor || visuals==null || visuals.Length==0) return false;
            try
            {
                // Keep the authored grip. Re-sample everything derived from a prior frame.
                if (armFrame!=null)
                    armFrame=new OriginalRig.DollArmFrame {
                        Guide=armFrame.Guide, Vertical=armFrame.Vertical, PistolPair=armFrame.PistolPair,
                        SavedLeft=armFrame.SavedLeft, SavedRight=armFrame.SavedRight, SupportFingers=armFrame.SupportFingers
                    };
                blend=primaryWeight=0;
                DollSupportResidual=-1;
                displayBody=displayDriver=fittedDisplaySpace=motionFrame=null;
                displayReference=null;
                hasBodyRest=driverReady=separatePart=false;
                warmed=fitted=false;
                nextLight=lastSample=0;
                Prepare(book,camera);
                if (Parked || !fitted || !Current() || !Root || !WorldModel ||
                    Root.layer!=layer || WorldModel.gameObject.layer!=layer) return false;
                foreach (var r in visuals) if (!r || !r.forceRenderingOff) return false;
                ApplyDisplayTrack();
                foreach (var a in Root.GetComponentsInChildren<SignatureFxAnimator>(true)) if (a) a.Sample(0);
                foreach (var c in Root.GetComponentsInChildren<SignatureFxClock>(true)) if (c) c.ResetClock();
                foreach (var g in Root.GetComponentsInChildren<SignatureFxGradient>(true)) if (g) g.ResetGradient();
                Root.SetActive(true);
                return Root.activeInHierarchy;
            }
            catch (Exception)
            {
                // Let the normal creation path dispose this view and rebuild from the current item.
                failed=true;
                return false;
            }
        }
    }
}
