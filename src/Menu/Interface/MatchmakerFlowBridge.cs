using System;
using System.Linq;
using System.Reflection;
using BepInEx.Logging;
using EFT;
using EFT.UI;
using EFT.UI.Screens;
using EFT.UI.Matchmaker;
using HarmonyLib;
using JsonType;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Location=JsonType.LocationSettings.Location;
using SideController=EFT.UI.Matchmaker.MatchMakerSideSelectionScreen.RaidSideSelectionScreenController;
using MapController=EFT.UI.Matchmaker.MatchMakerSelectionLocationScreen.SelectionLocationScreenController;

namespace Gfl2.MainMenu
{
    // The native side controller is created synchronously by the play button.
    // Only a controller born during that click can own a table selection.
    // In particular, do not infer ownership from a screen type or a title.
    internal static class MatchmakerFlowBridge
    {
        private sealed class Visit
        {
            internal SideController Side;
            internal RaidSettings Settings;
            internal HoloSectorNode Node;
            internal EDateTime Window;
            internal bool SideShown;
            internal MapController Map;
            internal MatchMakerSelectionLocationScreen Screen;
            internal LocationButton Button;
            internal Location Bound;
            internal float Expiry;
        }

        private static Visit _opening,_visit;
        private static GameObject _banner;
        private static bool _installed;
        public static bool HasPendingSector=>_visit?.Node!=null;
        internal static void InstallPatches(Harmony harmony, ManualLogSource log)
        {
            try{
                var ctor=AccessTools.GetDeclaredConstructors(typeof(SideController)).First(c=>!c.IsStatic && c.GetParameters().Length>1);
                HarmonyMethod Patch(string name)=>new HarmonyMethod(typeof(MatchmakerFlowBridge),name);
                harmony.Patch(ctor,postfix:Patch(nameof(OnSideCreated)));
                harmony.Patch(AccessTools.Method(typeof(MatchMakerSideSelectionScreen),"Show",new[]{typeof(SideController)}),
                    prefix:Patch(nameof(BeforeSide)),postfix:Patch(nameof(AfterSide)));
                harmony.Patch(AccessTools.Method(typeof(MatchMakerSelectionLocationScreen),"Show",new[]{typeof(MapController)}),
                    prefix:Patch(nameof(BeforeMap)),postfix:Patch(nameof(AfterMap)));
                harmony.Patch(AccessTools.Method(typeof(LocationButton),"Show"),postfix:Patch(nameof(ObserveButton)));
                _installed=true;
            }catch(Exception ex){log.LogWarning("[Bridge] Falling back to native map selection: "+ex);}
        }

        internal static bool Open(MenuScreen menu,HoloSectorNode node=null,EDateTime window=EDateTime.CURR)
        {
            if(_opening!=null || !Plugin.IsBridgeActive || !BridgeNavigation.OwnsMenu(menu) ||
               !Plugin.Controls.CanForwardNative(menu,EMenuType.Play) || node?.Locked==true)return false;
            Cancel();
            var ticket=new Visit{Node=node,Window=window};
            try{
                if(_installed)_opening=ticket;
                BridgeNavigation.Open(menu,EMenuType.Play);
                return ticket.Side!=null || !BridgeNavigation.OwnsMenu(menu);
            }finally{_opening=null;}
        }

        private static void ClearSelection(RaidSettings settings)
        {
            if(settings==null || settings.isInTransition)return;
            settings.SelectedLocation=null;
            settings.SelectedDateTime=EDateTime.CURR;
            settings.KeyId=null;
        }
        private static void OnSideCreated(SideController __instance)
        {
            var v=_opening;
            if(v==null || v.Side!=null || __instance.RaidSettings==null || __instance.RaidSettings.isInTransition)return;
            v.Side=__instance;
            v.Settings=__instance.RaidSettings;
            v.Expiry=Time.unscaledTime+15f;
            _visit=v;
        }
        private static void BeforeSide(SideController __0)
        {
            HideBanner();
            var v=_visit;
            if(v==null)return;
            if(!Il2CppBridge.SameObject(v.Side,__0) || !Il2CppBridge.SameObject(v.Settings,__0.RaidSettings)){Cancel();return;}
            // A second Show is a return through the native back stack.
            // An earlier destination may never dispatch a second time.
            ClearSelection(v.Settings);
            if(!v.SideShown)v.Settings.Side=(v.Node!=null && !v.Node.PmcAllowed && !v.Node.DisabledForScav)?ESideType.Savage:ESideType.Pmc;
            else {v.Node=null;v.Map=null;v.Screen=null;v.Button=null;v.Bound=null;}
            v.SideShown=true;
        }
        private static void AfterSide(MatchMakerSideSelectionScreen __instance,SideController __0)
        {
            var v=_visit;
            if(v?.Node==null || !Il2CppBridge.SameObject(v.Side,__0))return;
            try{
                var n=v.Node;
                string tag=n.DisabledForScav?ExiliumLanguage.Display("    ·    仅 PMC"):!n.PmcAllowed?ExiliumLanguage.Choice("    ·    仅 SCAV（PMC 等级受限）","    ·    SCAV only (PMC level restricted)"):n.HasAccessKeyRequirement?ExiliumLanguage.Display("    ·    需要凭证"):"";
                string time=n.TimeChoice?"    /    "+ExiliumLanguage.Display(v.Window==EDateTime.CURR?"时段 Ⅰ":"时段 Ⅱ"):"";
                ShowBanner(__instance.transform,n.LocalizedName+time+tag);
            }catch(Exception e){Plugin.Log.LogWarning("[Bridge] Destination label: "+e.Message);}
        }
        private static void BeforeMap(MatchMakerSelectionLocationScreen __instance,MapController __0)
        {
            HideBanner();
            var v=_visit;
            if(v==null || !v.SideShown)return;
            if(!Il2CppBridge.SameObject(__0.RaidSettings,v.Settings) || !Il2CppBridge.SameObject(__0.Session,v.Side.Session)){
                Cancel();return;
            }
            if(v.Map!=null){
                // Returning from key access or setup. Normal native choice only.
                ClearSelection(v.Settings);
                v.Node=null;
            }
            v.Map=__0;v.Button=null;v.Bound=null;v.Screen=null;
        }
        private static void ObserveButton(LocationButton __instance,Location __0)
        {
            var v=_visit;
            if(v?.Node==null || v.Map==null || __0==null || __0.Id!=v.Node.Id || __0._Id!=v.Node.MongoId)return;
            v.Button=__instance;
            v.Bound=__0;
        }
        private static void AfterMap(MatchMakerSelectionLocationScreen __instance,MapController __0)
        {
            var v=_visit;
            if(v?.Node==null || !Il2CppBridge.SameObject(v.Map,__0))return;
            v.Screen=__instance;v.Expiry=Time.unscaledTime+3f;
        }
        internal static void ScreenChanged(EEftScreenType next)
        {
            var v=_visit;
            if(v==null || next==EEftScreenType.None)return;
            if(next==EEftScreenType.SelectRaidSide || next==EEftScreenType.SelectLocation)return;
            if(next==EEftScreenType.MainMenu){
                // Reset only settings owned by this visit and only after a
                // menu abort. Do not touch a live raid or a reconnect.
                if(v.SideShown)ClearSelection(v.Settings);
                Cancel();return;
            }
            HideBanner();
            v.Node=null;v.Button=null;v.Bound=null;v.Screen=null;
            if(next!=EEftScreenType.KeyAccess && next!=EEftScreenType.MapPoints && next!=EEftScreenType.Insurance &&
               next!=EEftScreenType.OfflineRaid && next!=EEftScreenType.MatchMakerAccept)Cancel();
        }
        internal static void Cancel()
        {
            HideBanner();
            _visit=null;
        }
        private static void HideBanner(){if(_banner)_banner.SetActive(false);}
        private static void ShowBanner(Transform parent,string text)
        {
            if(_banner && _banner.transform.parent!=parent)UnityEngine.Object.Destroy(_banner);
            if(!_banner || _banner.transform.parent!=parent){
                _banner=new GameObject("Bridge.Destination");
                var box=_banner.AddComponent<RectTransform>();
                var bg=_banner.AddComponent<Image>();
                box.SetParent(parent,false);
                box.anchorMin=box.anchorMax=box.pivot=new Vector2(.5f,1);
                box.sizeDelta=new Vector2(480,38);box.anchoredPosition=new Vector2(0,-88);
                bg.color=new Color(.025f,.073f,.101f,.90f);bg.raycastTarget=false;
                var labelGo=new GameObject("Site");
                labelGo.AddComponent<RectTransform>();
                var label=labelGo.AddComponent<TextMeshProUGUI>();
                label.transform.SetParent(box,false);
                label.rectTransform.anchorMin=Vector2.zero;label.rectTransform.anchorMax=Vector2.one;
                label.rectTransform.sizeDelta=Vector2.zero;
                var face=ExiliumTypography.UiFont(Plugin.CachedChineseFont);
                if(face)label.font=face;
                ExiliumLanguage.MenuFace(label);
                label.fontSize=18;label.alignment=TextAlignmentOptions.Center;label.enableWordWrapping=false;
                label.enableAutoSizing=true;label.fontSizeMin=13;label.fontSizeMax=18;label.raycastTarget=false;
            }
            _banner.GetComponentInChildren<TextMeshProUGUI>(true).text=ExiliumLanguage.Display("<color=#72DFEC>沙盘</color>     ")+ExiliumTypography.Clean(text);
            _banner.SetActive(true);
        }

        // Called after the native Show callbacks, including other mods. Always
        // use the real toggle, time handler and Next event. Never grant access,
        // construct a location, or skip the native key / group / insurance gates.
        internal static void Tick()
        {
            var v=_visit;if(v==null)return;
            if(!v.SideShown && Time.unscaledTime>v.Expiry){Cancel();return;}
            if(v.Node==null || !v.Screen)return;
            if(Time.unscaledTime>v.Expiry){Cancel();return;}
            if(!v.Screen.isActiveAndEnabled || !Il2CppBridge.SameObject(EftScreenManager.Instance.CurrentScreenController,v.Map) ||
               !CommunityModCompatManager.Permitted(v.Screen.gameObject,null))return;
            var target=v.Node;
            v.Node=null; // consume before entering any native event
            try{
                var b=v.Button;
                var site=v.Bound;
                var lockIcon=b?b._lockedIcon:null;
                if(site==null || !site.Enabled || site.Locked || v.Settings.isInTransition ||
                   IsQuestLocked(v.Side?.Session?.Profile,site) ||
                   !b || !b.isActiveAndEnabled || !b.transform.IsChildOf(v.Screen.transform) ||
                   !CommunityModCompatManager.Permitted(b.gameObject,null) ||
                   (lockIcon!=null && lockIcon.activeSelf) ||
                   v.Settings.Side==ESideType.Savage && site.DisabledForScav ||
                   v.Settings.Side==ESideType.Pmc && !target.PmcAllowed ||
                   !(b.GetComponentInChildren<Toggle>(true) is Toggle toggle) || !toggle.isActiveAndEnabled || !toggle.IsInteractable()){
                    ShowBanner(v.Screen.transform,target.LocalizedName+ExiliumLanguage.Display("    ·    当前身份或进度受限，请重新选图"));
                    return;
                }
                if(v.Settings.SelectedLocation!=null && !Matches(target,v.Settings.SelectedLocation))return;
                b.Select(true);
                bool Valid()=>ReferenceEquals(v,_visit) && v.Screen && v.Screen.isActiveAndEnabled &&
                    Il2CppBridge.SameObject(EftScreenManager.Instance.CurrentScreenController,v.Map) &&
                    Il2CppBridge.SameObject(v.Settings.SelectedLocation,v.Screen._selectedLocation) &&
                    Matches(target,v.Settings.SelectedLocation) && !v.Settings.SelectedLocation.Locked;
                if(!Valid())return;
                if(target.TimeChoice && v.Window!=v.Settings.SelectedDateTime && AllowsNightTime(site.Id))
                    v.Screen.UpdateSelectedTime(v.Window);
                if(!Valid() || target.TimeChoice && v.Window!=v.Settings.SelectedDateTime)return;
                var accept=v.Screen._acceptButton;
                if(!accept || !accept.isActiveAndEnabled || !accept.Interactable ||
                   !CommunityModCompatManager.Permitted(accept.gameObject,null))return;
                Plugin.Log.LogInfo("[Bridge] Table confirmed by native controls: "+v.Settings.Side+" "+v.Settings.SelectedLocation.Id+" "+v.Settings.SelectedDateTime);
                accept.OnClick.Invoke();
            }catch(Exception e){Plugin.Log?.LogWarning("[Bridge] Keeping native map selection: "+e);}
            finally{v.Screen=null;v.Button=null;v.Bound=null;}
        }

        static bool IsQuestLocked(Profile profile,Location site)
        {
            if(site==null || !site.LockedByQuest)return false;
            var unlocked=profile?.UnlockedLocations;
            if(unlocked==null)return true;
            var en=unlocked.GetEnumerator();
            while(en.MoveNext()){
                var u=en.Current;
                if(string.IsNullOrEmpty(u))continue;
                if(string.Equals(u,site.Id,StringComparison.OrdinalIgnoreCase) ||
                   (!string.IsNullOrEmpty(site._Id) && string.Equals(u,site._Id,StringComparison.OrdinalIgnoreCase)))
                    return false;
            }
            return true;
        }

        static bool AllowsNightTime(string locationId)
        {
            var allowed = Location.NightTimeAllowedLocations;
            if (allowed == null) return false;
            var en = allowed.GetEnumerator();
            while (en.MoveNext())
            {
                if (en.Current == locationId) return true;
            }
            return false;
        }

        static bool Matches(HoloSectorNode target,Location selected)=>selected!=null &&
            (selected.Id==target.Id && selected._Id==target.MongoId ||
             target.Id=="factory4_day" && selected.Id=="factory4_night" ||
             target.Id=="Sandbox" && selected.Id=="Sandbox_high");
    }
}
