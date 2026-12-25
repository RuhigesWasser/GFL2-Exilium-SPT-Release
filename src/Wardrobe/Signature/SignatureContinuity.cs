using EFT;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal sealed partial class CommanderView
    {
        // The host can temporarily withhold its presentation during a UI or
        // character interaction. Keep at most the existing view per actor.
        // Disabling its GameObject would restart the particle and UV clocks.
        private const double RetentionSeconds=2.0;
        private double hiddenSince;
        internal bool Parked { get; private set; }
        private bool interacting;
        internal SignatureAction Action { get; private set; }
        private bool rescan;

        internal bool CanRetain(double now)
        {
            return !failed && Root && WorldModel && tree && anchor && OwnerBody &&
                (!Parked || now>=hiddenSince && now-hiddenSince<RetentionSeconds);
        }

        internal bool Park(double now)
        {
            if (!CanRetain(now)) return false;
            if (!Parked)
            {
                CloseFrame();
                if (!FirstPerson) ReleaseDollArm();
                Parked=true;
                hiddenSince=now;
                rescan=true;
            }
            return true;
        }

        private void RefreshPresentation(Camera camera)
        {
            bool returned=Parked;
            Parked=false;
            var prior=Action;
            Action=ReadAction();
            bool busy=Action!=SignatureAction.Idle;
            if (returned || Action!=prior || busy!=interacting || Time.unscaledTime>=scanAt || children!=tree.childCount)
            {
                interacting=busy;
                scanAt=Time.unscaledTime+(busy || rescan ? .10f : .40f);
                rescan=false;
                children=tree.childCount;
                FindOriginals(camera);
                if (returned)
                {
                    // An item may have been reparented or adjusted while hidden.
                    // Resample the host only when it has visible geometry again.
                    fitted=false;
                    nextLight=0;
                    firstLightFrame=Time.frameCount;
                }
                else RefreshNativeContact();
            }
        }
    }

    public sealed partial class DestroyerAppearance
    {
        private void ParkCommander(Player owner)
        {
            if (commanderView==null) return;
            if (!owner || owner!=commanderLocal || !owner.PlayerBody || owner.PlayerBody!=commanderView.OwnerBody ||
                (owner.HealthController!=null && !owner.HealthController.IsAlive) ||
                !commanderView.Park(Time.unscaledTimeAsDouble))
                ResetCommanderView();
        }

        private static bool ParkDoll(WorldDoll entry,BodyOwner owner,OriginalRig rig,
            EFT.NextObservedPlayer.ObservedPlayerView remote,string character,int frame)
        {
            if (entry==null || entry.Owner!=owner || entry.Rig!=rig || entry.Remote!=remote ||
                entry.Character!=character || !entry.View.Park(Time.unscaledTimeAsDouble)) return false;
            entry.Visible=false;
            entry.Touched=frame;
            return true;
        }
    }
}
