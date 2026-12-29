using System;
using System.Reflection;
using EFT;
using EFT.InputSystem;
using EFT.UI;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.MainMenu
{
    // Scope the input lease to the requesting, visible bridge. Other menus,
    // reconnects, and changes of game state retain their normal lifecycle.
    internal static class BridgeInput
    {
        private static SchemeADeckHud _owner;
        internal static void Bind(SchemeADeckHud owner){_owner=owner;}
        internal static void Release(SchemeADeckHud owner){if(_owner==owner)_owner=null;}
        internal static bool Held=>_owner&&_owner.isActiveAndEnabled&&Plugin.IsBridgeActive&&_owner.HasScreenLease;
        private static bool AllowDispatch()=>!Held;
        private static bool MenuCommand(ECommand __0,ref InputNode.ETranslateResult __result){
            var menu=Plugin.ActiveHud;
            if(menu && Plugin.IsBridgeActive && menu.EditingDutySearch){
                __result=InputNode.ETranslateResult.BlockAll;
                return false;
            }
            // Native Tab is dispatched underneath a bridge overlay even
            // when its canvas has captured every pointer. Consume just the
            // inventory command here so explicit buttons, chat editing and
            // third-party shortcuts keep their normal handlers.
            if(__0==ECommand.ToggleInventory){
                var view=Plugin.ActiveHud;
                if(view && view.BlocksInventoryShortcut){
                    __result=InputNode.ETranslateResult.Block;
                    return false;
                }
            }
            if(!Held)return true;
            if(__0==ECommand.Escape)_owner.BackFromModal();
            __result=InputNode.ETranslateResult.BlockAll;
            return false;
        }
        internal static void Install(Harmony patch){
            const BindingFlags f=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly;
            foreach(Type t in new[]{typeof(MenuScreen),typeof(MenuTaskBar)}){
                var translate=t.GetMethod("TranslateCommand",f,null,new[]{typeof(ECommand)},null);
                if(translate!=null && translate.ReturnType==typeof(InputNode.ETranslateResult))
                    patch.Patch(translate,prefix:new HarmonyMethod(typeof(BridgeInput),nameof(MenuCommand)){priority=Priority.First});
            }
            foreach(var mi in typeof(MainMenuShowOperation).GetMethods(f)){
                var p=mi.GetParameters();
                if(mi.Name!="ShowScreen" || p.Length==0 || p[0].ParameterType!=typeof(EMenuType) || mi.ReturnType!=typeof(void))continue;
                var receipt=p.Length==2 && p[1].ParameterType==typeof(bool)
                    ?new HarmonyMethod(typeof(BridgePort),nameof(BridgePort.AfterMenuDispatch)):null;
                patch.Patch(mi,prefix:new HarmonyMethod(typeof(BridgeInput),nameof(AllowDispatch)){priority=Priority.First},
                    postfix:receipt);
            }
        }
    }
    internal sealed partial class SchemeADeckHud
    {
        private bool _faceLease;
        private float _focusReveal=1f;
        private float FocusVisibility=>_focusReveal*_focusReveal*(3f-2f*_focusReveal);

        // Close input immediately. Fade the actual HUD and beam together,
        // independent of the 60 Hz face, sound and camera tracks. Reversing
        // a short wheel zoom resumes from the current opacity.
        private void FadeFocus(float dt){
            if(!_faceLease)return;
            bool away=_stage.FaceBusy;
            _focusReveal=Mathf.MoveTowards(_focusReveal,away?0:1,dt/(away?.15f:.20f));
            _compat?.SetVersionOpacity(FocusVisibility);
            if(!away && _focusReveal>=1)RestoreLease();
        }
        private void ScrollOnPortrait(UnityEngine.EventSystems.PointerEventData e){
            if(!isActiveAndEnabled||!_stage||_stage.Performing||_pureViewActive||PortShown||DutyOpen||
               _stage.IsHoloModeTarget||(_modDockModal&&_modDockModal.activeSelf)||MusicModalOpen)return;
            var rect=_stageViewportRawImage.rectTransform;
            if(!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect,e.position,e.pressEventCamera,out var local))return;
            if(_stage.ZoomFace(Rect.PointToNormalized(rect.rect,local),e.scrollDelta.y)){
                e.Use();SyncFocusLease();
            }
        }
        private void RestoreLease(){
            BridgeFocus.Release(this);
            if(!_faceLease)return;
            _focusReveal=1;_compat?.SetVersionOpacity(1);
            _faceLease=false;BridgeInput.Release(this);
            if(Plugin.IsBridgeActive&&isActiveAndEnabled&&BridgeNavigation.OwnsMenu(_menuScreen))
                _compat.ApplyBridgeActiveState(_menuScreen,true);
        }
        private void SyncFocusLease(){
            if(!_stage.FaceBusy)return;
            if(!_faceLease){
                _faceLease=true;
                _l1Group.interactable=false;_l1Group.blocksRaycasts=false;
                _holoGroup.interactable=false;_holoGroup.blocksRaycasts=false;_holoGroup.alpha=0;
                ReleaseSelectionIntent();
                BridgeInput.Bind(this);
                _compat.ApplyBridgeActiveState(_menuScreen,true);
            }
            BridgeFocus.Hold(this,_menuScreen,_stage.Performing);
        }
        internal bool BlocksInventoryShortcut{
            get{
                if(!isActiveAndEnabled||!BridgeNavigation.OwnsMenu(_menuScreen))return false;
                if(DutyOpen||_pureViewActive||(_modDockModal&&_modDockModal.activeInHierarchy)||MusicModalOpen||
                   (_stage&&(_stage.IsHoloModeTarget||_stage.HoloFlightProgress>.01f)))return true;
                var mail=CommonUI.Instantiated?CommonUI.Instance.ChatScreen:null;
                return mail&&mail.isActiveAndEnabled;
            }
        }
        internal bool HasScreenLease=>PortShown||_faceLease||(_stage&&_stage.FaceBusy);
        internal void BackFromModal(){
            if(PortShown)HidePort();
            else if(_stage&&_stage.FaceBusy)_stage.RequestFaceExit();
        }
    }
}
