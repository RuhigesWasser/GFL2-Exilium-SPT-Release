using System;
using EFT;
using EFT.UI.Screens;
using EFT.InputSystem;
using EFT.UI;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.MainMenu
{
    // EFT normally decides cursor visibility in InputManager.Update using the
    // previous input dispatch. Only that visibility edge invokes its lock
    // handler. The two properties can drift independently after switching windows.
    internal static class BridgeFocus
    {
        private static SchemeADeckHud _hud;
        private static MenuScreen _menu;
        private static bool _performing, _tookCursor, _forced, _savedVisible;
        private static CursorLockMode _savedMode;
        private static int _handBack=-1, _lastView=-1;

        internal static void Install(Harmony patch)
        {
            var update=AccessTools.DeclaredMethod(typeof(InputManager),"Update",Type.EmptyTypes);
            if(update==null)
            {
                Plugin.Log.LogWarning("[Bridge] Native cursor contract unavailable. Keeping local focus only.");
                return;
            }
            patch.Patch(update,prefix:new HarmonyMethod(typeof(BridgeFocus),nameof(BeforeInput)),
                postfix:new HarmonyMethod(typeof(BridgeFocus),nameof(AfterInput)));
        }

        private static bool OwnsMenu=>_hud && _hud.isActiveAndEnabled && Plugin.IsBridgeActive &&
            BridgeNavigation.OwnsMenu(_menu);

        private static bool Movie=>_performing && OwnsMenu;
        private static bool InResidence=>Comfort.Common.Singleton<GameWorld>.Instantiated &&
            Comfort.Common.Singleton<GameWorld>.Instance.TryCast<global::HideoutGameWorld>()!=null &&
            EftScreenManager.Instance?.CurrentScreenController?.ScreenType==EEftScreenType.BattleUI;
        internal static bool CanOrbit=>!_forced && Application.isFocused && Plugin.CfgEnableOverhaul.Value && InResidence;

        private static void MenuCursor(MenuScreen __instance,ref ECursorResult __result)
        {
            if(__instance==_menu && Movie && !_forced && Application.isFocused)
                __result=ECursorResult.LockCursor;
        }

        private static void BeforeInput(InputManager __instance,out ECursorResult __state)
        {
            __state=__instance._shouldLockCursor;
            _forced=__instance._forceShowCursor;
            if((Movie && !_forced && Application.isFocused) || BridgeOrbit.Holding)
                __instance._shouldLockCursor=ECursorResult.LockCursor;
            else if((_performing || Time.frameCount<=_handBack) && OwnsMenu)
                __instance._shouldLockCursor=ECursorResult.ShowCursor;
        }

        private static void AfterInput(InputManager __instance,ECursorResult __state)
        {
            _forced=__instance._forceShowCursor;
            _lastView=!_forced && __instance._shouldLockCursor==ECursorResult.LockCursor ? Time.frameCount : -1;
            if(_lastView==Time.frameCount && __state==ECursorResult.ShowCursor &&
                Cursor.visible && CanOrbit)
                Cursor.visible=false;
            RepairView();
        }

        // The activity wing, drydock and the other native camera views already
        // request LockCursor. Honour that request when the pointer is invisible
        // but no longer captured. A visible cursor, a modal or a different
        // request is never by itself a reason to seize input.
        private static void RepairView()
        {
            if(_lastView!=Time.frameCount || _forced || !Application.isFocused ||
               !Plugin.CfgEnableOverhaul.Value || Cursor.visible ||
               Cursor.lockState==CursorLockMode.Locked)return;
            Cursor.lockState=CursorLockMode.Locked;
        }

        internal static void Hold(SchemeADeckHud owner,MenuScreen screen,bool performing)
        {
            if(_hud!=owner)
            {
                Clear();
                _hud=owner;
                _menu=screen;
            }
            _handBack=-1;
            if(!OwnsMenu)return;
            BeginSync();
            // A wheel preview still needs absolute mouse coordinates to select
            // the face. Only a successful, uninterruptible take hides the cursor.
            if(!performing || _performing)return;
            _performing=true;
            _savedVisible=Cursor.visible;
            _savedMode=Cursor.lockState;
            ApplyMovie();
        }

        private static void ApplyMovie()
        {
            if(!Movie || _forced || !Application.isFocused)return;
            if(Cursor.lockState!=CursorLockMode.Locked)Cursor.lockState=CursorLockMode.Locked;
            if(Cursor.visible)Cursor.visible=false;
            _tookCursor=true;
        }

        internal static void Late()
        {
            if(_performing)ApplyMovie();
            else RepairView();
            if(_handBack>=0 && Time.frameCount>_handBack)
            {
                _hud=null;_menu=null;_handBack=-1;
            }
        }

        internal static void OnFocus(bool focused)
        {
            _lastView=-1;
            BridgeOrbit.Reset();
            if(!focused)
            {
                // Keep the game's normal background limiter when a cinematic
                // loses focus. Do not re-acquire a setting since changed by another owner.
                if(_installedSync!=0 && QualitySettings.vSyncCount==_installedSync)EndSync();
                if(_tookCursor && (Cursor.lockState==CursorLockMode.Locked||!Cursor.visible))
                {
                    Cursor.lockState=CursorLockMode.None;
                    Cursor.visible=true;
                }
                _tookCursor=false;
            }
            else if(Movie){BeginSync();ApplyMovie();}
        }

        // A hold includes the brief opacity ramp back to the usable HUD.
        internal static void Release(SchemeADeckHud owner)
        {
            if(owner!=_hud)return;
            if(_performing)
            {
                _handBack=Time.frameCount+1;
                _lastView=-1;
                if(_tookCursor && !_forced && (Cursor.lockState==CursorLockMode.Locked||!Cursor.visible))
                {
                    Cursor.lockState=_savedMode;
                    Cursor.visible=_savedVisible;
                }
            }
            if(!_performing){_hud=null;_menu=null;_handBack=-1;}
            _performing=_tookCursor=false;
            EndSync();
        }

        internal static void Clear()
        {
            Release(_hud);
            _hud=null;_menu=null;_handBack=-1;
            BridgeOrbit.Reset();
        }

        // One temporary presentation setting for both the initial push and
        // pull-back. Neither the settings profile nor the target FPS is written.
        private static int _installedSync;
        private static bool _syncChecked;

        internal static int Interval(double hz,int target)
        {
            if(!(hz>0 && hz<1000) || target<=0)return 1;
            // Only use a divisor that fits a real cap, e.g. 120 / 60 or 144 / 72.
            int d=Math.Max(1,Math.Min(4,(int)Math.Round(hz/target)));
            return Math.Abs(hz/d-target)<=target*.012 ? d : 1;
        }

        private static void BeginSync()
        {
            if(_syncChecked || !Application.isFocused)return;
            _syncChecked=true;
            if(QualitySettings.vSyncCount!=0)return;
            int step=Interval(Screen.currentResolution.refreshRateRatio.value,Application.targetFrameRate);
            QualitySettings.vSyncCount=step;
            _installedSync=step;
        }

        private static void EndSync()
        {
            // Leave another owner's later choice intact.
            if(_installedSync!=0 && QualitySettings.vSyncCount==_installedSync)
                QualitySettings.vSyncCount=0;
            _syncChecked=false;_installedSync=0;
        }
    }
}
