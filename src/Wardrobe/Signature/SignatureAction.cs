using EFT;
using NativeAction=EFT.Player.FirearmController;

namespace Gfl2.Destroyer
{
    internal enum SignatureAction { Idle, Reload, Inspect, Switch, Interaction, CheckMovingPart }

    internal sealed partial class OriginalRig
    {
        // Observed avatars are driven by a different animation controller.
        // Its replicated flags do not expose every local operation.
        internal SignatureAction ReadObservedAction(PlayerBody body)
        {
            if (!ownerObserved || ownerObserved.PlayerBody!=body) return SignatureAction.Idle;
            var hands=ownerObserved.ObservedPlayerController?.HandsController;
            if (hands==null) return SignatureAction.Idle;
            if (hands.InReloadOperation) return SignatureAction.Reload;
            return CommanderView.ReadActionLayer(ownerObserved.FirearmsAnimator,true);
        }
    }

    internal sealed partial class CommanderView
    {
        // Some avatar controllers only expose the clip, e.g. the inspection
        // animation can play without ever leaving the idle operation. Use the
        // native Hands layer and exact full paths, never localized item names.
        internal static SignatureAction ReadActionLayer(ObjectInHandsAnimator animator,bool readClip)
        {
            if (animator==null || animator._animatorLayersCount<=0) return SignatureAction.Idle;
            int layer=FirearmsAnimator.HANDS_LAYER_INDEX;
            if (readClip && animator._animatorLayersCount>layer && !animator.CurrentStateNameIs(layer,"Hands.IDLE"))
            {
                if (animator.CurrentStateNameIs(layer,"Hands.LOOK") ||
                    animator.CurrentStateNameIs(layer,"Hands.CHECK") ||
                    animator.CurrentStateNameIs(layer,"Hands.CHECK CHAMBER") ||
                    animator.CurrentStateNameIs(layer,"Hands.FIREMODE CHECK"))
                    return SignatureAction.Inspect;
                if (animator.CurrentStateNameIs(layer,"Hands.SPAWN") ||
                    animator.CurrentStateNameIs(layer,"Hands.IDLE TO OUT") ||
                    animator.CurrentStateNameIs(layer,"Hands.FAST IDLE TO OUT") ||
                    animator.CurrentStateNameIs(layer,"Hands.OUT TO IDLE"))
                    return SignatureAction.Switch;
            }
            return animator.IsInInteraction ? SignatureAction.Interaction : SignatureAction.Idle;
        }

        // Sample the operation that the game actually accepted. No input
        // polling, controller commands, animator writes or duration guesses.
        internal SignatureAction ReadAction()
        {
            if (!OwnerBody || Parked) return SignatureAction.Idle;
            if (ReferenceEquals(player,null))
                return !FirstPerson && costume!=null ? costume.ReadObservedAction(OwnerBody) : SignatureAction.Idle;
            if (!player || player.PlayerBody!=OwnerBody) return SignatureAction.Idle;
            var hands=player.HandsController;
            if (!HasVisuals(hands) || !Gfl2Ref.Same(hands.Item,item)) return SignatureAction.Idle;
            return ReadLocalAction(player);
        }

        internal static SignatureAction ReadLocalAction(Player player)
        {
            if (!player) return SignatureAction.Idle;
            var hands=player.HandsController;
            if (Gfl2Cast.Is<NativeAction>(hands, out var controller))
            {
                var operation=controller.CurrentOperation;
                // In SPT 4.1.6 both IsInSpawnOperation and IsInRemoveOperation
                // also return true for a null operation during initialization.
                if (Gfl2Cast.Is<NativeAction.SpawnOperation>(operation) || Gfl2Cast.Is<NativeAction.Remove>(operation))
                    return SignatureAction.Switch;
                if (controller.IsInReloadOperation() || Gfl2Cast.Is<NativeAction.LauncherReload>(operation))
                    return SignatureAction.Reload;
                if (Gfl2Cast.Is<NativeAction.UtilityOperation>(operation, out var check) &&
                    check._utilityOperationType==NativeAction.UtilityOperation.EUtilityType.CheckMagazine)
                    return SignatureAction.CheckMovingPart;
                if (Gfl2Cast.Is<NativeAction.UtilityOperation>(operation) || Gfl2Cast.Is<NativeAction.LauncherUtilityOperation>(operation))
                    return SignatureAction.Inspect;
                if (Gfl2Cast.Is<NativeAction.DropBackpackOperation>(operation))
                    return SignatureAction.Interaction;
            }
            else if (Gfl2Cast.Is<Player.KnifeController>(hands, out var other))
            {
                var operation=other.CurrentOperation;
                if (Gfl2Cast.Is<Player.KnifeController.SpawnOperation>(operation) || Gfl2Cast.Is<Player.KnifeController.Remove>(operation))
                    return SignatureAction.Switch;
                if (Gfl2Cast.Is<Player.KnifeController.DropBackpackOperation>(operation))
                    return SignatureAction.Interaction;
            }
            return ReadActionLayer(player.HandsAnimator,Gfl2Cast.Is<Player.KnifeController>(hands));
        }
    }
}
