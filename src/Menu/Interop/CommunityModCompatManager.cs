using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Logging;
using EFT.UI;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Gfl2.MainMenu
{
    // The bridge owns the root menu only. Restore the exact visibility and
    // input state of any controls we borrow from the host.
    internal sealed class CommunityModCompatManager
    {
        public sealed class DiscoveredModEntry
        {
            public string Key;
            public string Label;
            public string SourceHint;
            public GameObject TargetObject;
            public bool IsPanelToggle;
            public Action InvokeAction;
        }

        private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly HashSet<string> MenuControls = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "PlayButton", "DisconnectButton", "CharacterButton", "TradeButton", "HideoutButton",
            "HideButton", "ToggleGameModeButton", "ExitButtonGroup", "Warning Panel", "BetaWarningPanel"
        };

        private static readonly HashSet<string> BarControls = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "MainMenuButton", "HideoutButton", "CharacterButton", "MerchantsButton", "FleaMarketButton",
            "EditBuildButton", "HandbookButton", "ChatButton", "SettingsButton", "NewNodes", "NewInformation",
            "ReadAllMarkers", "ReadAllButton", "ProducedItems", "FailedItems", "MatchMakerContextMenu",
            "InRaidButton", "BackToMatchingContainer"
        };

        private readonly ManualLogSource _log;
        private readonly Dictionary<GameObject,TemporaryMask> _masks = new Dictionary<GameObject,TemporaryMask>();
        private readonly HashSet<GameObject> _wanted = new HashSet<GameObject>();
        private readonly List<GameObject> _removed = new List<GameObject>();
        private readonly HashSet<GameObject> _fika = new HashSet<GameObject>();
        private readonly HashSet<GameObject> _stockToggles = new HashSet<GameObject>();
        private readonly HashSet<GameObject> _seen = new HashSet<GameObject>();
        private readonly HashSet<GameObject> _nativeMenuObjects = new HashSet<GameObject>();
        private MenuScreen _owner;
        private RectTransform _version, _versionRoot;
        private float _nativeY, _placedY;
        private bool _movedVersion;
        private TemporaryMask _barMask, _backdropMask;
        private bool _fikaPinned;
        private bool _forwarding;
        private float _nextScanTime;
        private bool _moxoChecked;
        private bool _moxoPresent;
        private MethodInfo _moxoHideCustomElements;
        private readonly List<string> _previousMenu = new List<string>();
        internal int Revision { get; private set; }

        public readonly List<DiscoveredModEntry> DiscoveredEntries = new List<DiscoveredModEntry>();
        public int UnreadMailCount { get; private set; }
        public bool IsFikaPanelPinnedOpen => _fikaPinned;

        public CommunityModCompatManager(ManualLogSource log) { _log=log; }

        private static MenuTaskBar Bar => PreloaderUI.Instantiated && PreloaderUI.Instance!=null
            ? PreloaderUI.Instance.MenuTaskBar : null;

        public void ApplyBridgeActiveState(MenuScreen menu,bool active)
        {
            if(!active || !Il2CppBridge.SameObject(_owner,menu)) Release();
            if(!active || menu==null)return;
            if(!_owner) Canvas.willRenderCanvases+=AlignFooter;
            _owner=menu;
            RefreshNow(menu);
        }

        // Unity allows just one CanvasGroup on each of these controls. Leave
        // interactable, ignoreParentGroups and the button's event list alone.
        // If another owner has already changed a field, preserve its change.
        private sealed class TemporaryMask
        {
            public readonly CanvasGroup Group;
            private readonly bool _created;
            private float _alpha;
            private bool _raycasts;
            private bool _held;
            private readonly bool _isStockPortrait;
            private CameraImage _suspendedPortrait;

            // Alpha zero alone leaves the full-resolution preview camera rendering.
            // Use CameraImage's own disable/enable path so EFT remains responsible
            // for the target's lifetime, dimensions and render callbacks.
            public void SuspendMaskedPortrait()
            {
                if (!_isStockPortrait || !Group || !Group.isActiveAndEnabled || Group.alpha != 0f) return;
                var view = _suspendedPortrait ? _suspendedPortrait : Group.GetComponent<CameraImage>();
                if (!view || (!view.isActiveAndEnabled && view != _suspendedPortrait) || !view.targetCamera) return;
                var raw = view.GetComponent<RawImage>();
                var target = view.targetCamera.targetTexture;
                if (!raw || !target || raw.texture != target || !view.targetCamera.enabled) return;
                _suspendedPortrait = view;
                if (view.enabled) view.enabled = false;
                else view.CleanUp(); // InitCamera can reattach a target even on a disabled image.
            }

            private void ResumePortrait()
            {
                var view = _suspendedPortrait;
                _suspendedPortrait = null;
                if (view && !view.enabled) view.enabled = true;
            }

            public TemporaryMask(GameObject go)
            {
                _isStockPortrait = go.name == "MainMenuPlayerModelView" &&
                    go.transform.parent && go.transform.parent.GetComponent<MenuScreen>();
                Group=go.GetComponent<CanvasGroup>();
                if(!Group){Group=go.AddComponent<CanvasGroup>();_created=true;}
                Hide();
            }

            public void Hide()
            {
                if(!Group)return;
                if(!_held || Group.alpha!=0f)_alpha=Group.alpha;
                if(!_held || Group.blocksRaycasts)_raycasts=Group.blocksRaycasts;
                if(Group.alpha!=0f)Group.alpha=0f;
                if(Group.blocksRaycasts)Group.blocksRaycasts=false;
                _held=true;
                SuspendMaskedPortrait();
            }

            public bool AllowsInput=>!Group || !Group.enabled ||
                (Group.interactable && _raycasts && _alpha>.001f);

            public void Release()
            {
                ResumePortrait();
                if(!Group || !_held)return;
                if(Group.alpha==0f)Group.alpha=_alpha;
                if(!Group.blocksRaycasts)Group.blocksRaycasts=_raycasts;
                _held=false;
                if(_created && Group.enabled && Group.interactable && Group.blocksRaycasts &&
                   !Group.ignoreParentGroups && Group.alpha==1f) UnityEngine.Object.Destroy(Group);
            }
        }

        private TemporaryMask _portraitMask;
        internal void CheckMaskedPortrait() => _portraitMask?.SuspendMaskedPortrait();

        // EFT gives the control row and its black backing two different
        // parents. Leave both alive for their native events and mod hooks.
        // UpperPart has a VerticalLayoutGroup: align the actual version label
        // after layout, keeping the local owner (including Fika) and all text.
        private void AlignFooter()
        {
            if(!_owner || !Plugin.IsBridgeActive)return;
            _barMask?.Hide();
            _backdropMask?.Hide();
            if(!_version || !_versionRoot || !_version.parent || !_version.gameObject.activeInHierarchy)return;
            var anchor=_version.anchoredPosition;
            if(!_movedVersion || Mathf.Abs(anchor.y-_placedY)>.01f){
                _nativeY=anchor.y;
                _movedVersion=false;
            }
            float bottom=_versionRoot.rect.yMin;
            var here=_versionRoot.InverseTransformPoint(_version.TransformPoint(_version.rect.min));
            float shift=bottom-here.y;
            if(Mathf.Abs(shift)<.01f)return;
            // A mod may have inserted another child into Content. Follow
            // the real gap even if its layout is taller than one task row.
            // Do not countermand a version badge re-anchored by a provider.
            if(_version.anchorMin.y>.001f||_version.anchorMax.y>.001f||_version.pivot.y>.001f)return;
            float dy=_version.parent.InverseTransformVector(_versionRoot.TransformVector(Vector3.up*shift)).y;
            float y=anchor.y+dy;
            if(y>_nativeY+.1f || float.IsNaN(y) || float.IsInfinity(y))return;
            _placedY=y; _movedVersion=true;
            _version.anchoredPosition=new Vector2(anchor.x,y);
        }

        private CanvasGroup _labelFade;
        private float _labelAlpha, _sentAlpha;
        private bool _ownsLabelFade;
        internal void SetVersionOpacity(float value)
        {
            if(!_owner || !_version)return;
            if(!_labelFade){
                if(value>=1)return;
                _labelFade=_version.GetComponent<CanvasGroup>();
                _ownsLabelFade=!_labelFade;
                if(!_labelFade)_labelFade=_version.gameObject.AddComponent<CanvasGroup>();
                _sentAlpha=_labelAlpha=_labelFade.alpha;
            }
            if(!Mathf.Approximately(_sentAlpha,_labelFade.alpha))_labelAlpha=_labelFade.alpha;
            _sentAlpha=_labelAlpha*value;
            if(!Mathf.Approximately(_sentAlpha,_labelFade.alpha))_labelFade.alpha=_sentAlpha;
        }
        private void ReleaseVersion()
        {
            if(_labelFade && Mathf.Approximately(_sentAlpha,_labelFade.alpha)){
                _labelFade.alpha=_labelAlpha;
                if(_ownsLabelFade && _labelAlpha==1f && !_labelFade.ignoreParentGroups && _labelFade.enabled &&
                    _labelFade.blocksRaycasts && _labelFade.interactable) UnityEngine.Object.Destroy(_labelFade);
            }
            _labelFade=null;_ownsLabelFade=false;
            if(_movedVersion && _version && Mathf.Abs(_version.anchoredPosition.y-_placedY)<.01f)
                _version.anchoredPosition=new Vector2(_version.anchoredPosition.x,_nativeY);
            _movedVersion=false;
            _version=_versionRoot=null;
        }

        private void Release()
        {
            Canvas.willRenderCanvases-=AlignFooter;
            ReleaseVersion();
            _nativeMenuObjects.Clear();
            _barMask=_backdropMask=null;
            _portraitMask = null;
            foreach(var mask in _masks.Values)mask.Release();
            _masks.Clear();
            _fika.Clear();
            _owner=null;
            DiscoveredEntries.Clear();
            _nextScanTime=0;
        }

        private void CollectNativeMenuObjects(MenuScreen menu)
        {
            _nativeMenuObjects.Clear();
            bool HasMaskedAncestor(Transform t)
            {
                for (var p = t; p != null && !Il2CppBridge.SameObject(p, menu.transform); p = p.parent)
                    if (_wanted.Contains(p.gameObject)) return true;
                return false;
            }
            void Add(Component c)
            {
                if (!c) return;
                var go = c.gameObject;
                if (!go || Il2CppBridge.SameObject(go, menu.gameObject)) return;
                _nativeMenuObjects.Add(go);
                if (!HasMaskedAncestor(go.transform)) _wanted.Add(go);
            }
            void AddGo(GameObject go)
            {
                if (!go || Il2CppBridge.SameObject(go, menu.gameObject)) return;
                _nativeMenuObjects.Add(go);
                if (!HasMaskedAncestor(go.transform)) _wanted.Add(go);
            }

            Add(menu._playButton);
            Add(menu._playerButton);
            Add(menu._tradeButton);
            Add(menu._exitButton);
            Add(menu._disconnectButton);
            Add(menu._hideoutButton);
            Add(menu._logoutButton);
            Add(menu._changeGameModeButton);
            Add(menu._expansionsHeroButton);
            Add(menu._hideScreenButton);
            AddGo(menu._warningGameObject);
            // Mask the large native center SeasonWidget; the Bridge top-right command rail
            // provides a native-styled "赛季通行证" button wired to HandleSeasonWidgetClick().
            Add(menu._seasonWidget);
        }

        private void SyncMasks(MenuScreen menu,MenuTaskBar bar)
        {
            _wanted.Clear();
            var mt=menu.transform;
            for(int i=0;i<mt.childCount;i++){
                var child=mt.GetChild(i);
                if(child && (MenuControls.Contains(child.name) || child.name=="MainMenuPlayerModelView"))
                    _wanted.Add(child.gameObject);
            }
            CollectNativeMenuObjects(menu);
            var pre=PreloaderUI.Instantiated?PreloaderUI.Instance:null;
            var strip=pre?pre._bottomPanelBackground:null;
            var label=pre&&pre._alphaVersionLabel?pre._alphaVersionLabel.transform.TryCast<RectTransform>():null;
            if(label!=_version)ReleaseVersion();
            _version=label;
            var rc=label?label.GetComponentInParent<Canvas>()?.rootCanvas:null;
            _versionRoot=rc?rc.transform.TryCast<RectTransform>():null;
            if(bar)_wanted.Add(bar.gameObject);
            if(strip)_wanted.Add(strip);
            if(!_fikaPinned)foreach(var go in _fika)if(go)_wanted.Add(go);
            _removed.Clear();
            foreach(var pair in _masks)
                if(!pair.Key || !pair.Value.Group || !_wanted.Contains(pair.Key))_removed.Add(pair.Key);
            foreach(var go in _removed){_masks[go].Release();_masks.Remove(go);}
            _portraitMask=_barMask=_backdropMask=null;
            foreach(var go in _wanted){
                if(!go)continue;
                if(_masks.TryGetValue(go,out var mask))mask.Hide();
                else _masks.Add(go,mask=new TemporaryMask(go));
                if (go.name == "MainMenuPlayerModelView") _portraitMask = mask;
                if (bar && go==bar.gameObject) _barMask=mask;
                if (go==strip) _backdropMask=mask;
            }
        }

        private void FindFika(MenuScreen menu)
        {
            _fika.Clear();
            // Only use objects referenced by Fika. Other mods also create
            // siblings named "UserInterface".
            foreach(var component in menu.GetComponents<MonoBehaviour>())
            {
                if(!component || component.GetType().FullName!="Fika.Core.UI.Custom.MainMenuUIScript")continue;
                foreach(string field in new[]{"_userInterface","_mainMenuUI"})
                {
                    object value=component.GetType().GetField(field,Fields)?.GetValue(component);
                    var go=MainMenuCast.As<GameObject>(value) ?? MainMenuCast.As<Component>(value)?.gameObject;
                    if(go && go!=menu.gameObject && !menu.transform.IsChildOf(go.transform))_fika.Add(go);
                }
            }
            var clone=menu.transform.Find("MainMenuUI(Clone)");
            if(clone)
                foreach(var owner in clone.GetComponents<MonoBehaviour>())
                    if(owner && owner.GetType().FullName=="Fika.Core.UI.Custom.MainMenuUI")_fika.Add(clone.gameObject);
        }

        // At confirmed process shutdown Unity can unload the team's shared
        // font before MaskableGraphic.OnDisable has released its fallback
        // submeshes. Run that disable path once while the parent can still
        // supply the material's cull mode. Never destroy shared resources.
        internal void RetireTeamText(MenuScreen menu)
        {
            if(!menu || !menu.gameObject.activeInHierarchy)return;
            FindFika(menu);
            foreach(var root in _fika)
            {
                if(!root || !root.activeInHierarchy)continue;
                foreach(var child in root.GetComponentsInChildren<TMP_SubMeshUI>(false))
                {
                    if(!child || !child.isActiveAndEnabled)continue;
                    var owner=child.textComponent;
                    if(owner && owner.fontSharedMaterial)child.enabled=false;
                }
            }
        }

        public void PeriodicScan(MenuScreen menu)
        {
            if(Time.unscaledTime>=_nextScanTime)RefreshNow(menu);
        }

        public void RefreshNow(MenuScreen menu)
        {
            if(menu==null || !Il2CppBridge.SameObject(_owner,menu) || !Plugin.IsBridgeActive)return;
            _nextScanTime=Time.unscaledTime+.85f;
            try
            {
                NeutralizeConflictingThirdPartyMenuOverhaul(menu);
                var bar=Bar;
                FindFika(menu);
                SyncMasks(menu,bar);
                Discover(menu,bar);
                bool changed=_previousMenu.Count!=DiscoveredEntries.Count;
                for(int i=0;i<DiscoveredEntries.Count;i++)
                {
                    var entry=DiscoveredEntries[i];
                    string signature=entry.Key+"|"+entry.Label;
                    if(i>=_previousMenu.Count)_previousMenu.Add(signature);
                    else if(_previousMenu[i]!=signature)
                    {
                        _previousMenu[i]=signature;
                        changed=true;
                    }
                }
                if(_previousMenu.Count>DiscoveredEntries.Count)
                    _previousMenu.RemoveRange(DiscoveredEntries.Count,_previousMenu.Count-DiscoveredEntries.Count);
                if(changed)Revision++;
            }
            catch(Exception ex){_log.LogWarning("[Bridge] Optional menu controls: "+ex.Message);}
        }

        private void NeutralizeConflictingThirdPartyMenuOverhaul(MenuScreen menuScreen)
        {
            if (menuScreen == null) return;
            try
            {
                if (!_moxoChecked)
                {
                    _moxoChecked = true;
                    foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        if (asm.GetName().Name != "MoxoPixel.MenuOverhaul") continue;
                        _moxoPresent = true;
                        var policyType = asm.GetType("MoxoPixel.MenuOverhaul.Helpers.MenuScreenVisibilityPolicy");
                        _moxoHideCustomElements = policyType?.GetMethod("HideCustomElements", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                        break;
                    }
                }
                if (!_moxoPresent) return;
                var moxoClone = menuScreen.transform.Find("MainMenuPlayerModelView");
                if (moxoClone != null && moxoClone.gameObject.activeSelf)
                    moxoClone.gameObject.SetActive(false);
                _moxoHideCustomElements?.Invoke(null, null);
            }
            catch { }
        }

        private void Discover(MenuScreen menu,MenuTaskBar bar)
        {
            DiscoveredEntries.Clear();
            _seen.Clear();
            _stockToggles.Clear();
            UnreadMailCount=0;
            foreach(var go in _fika)
            {
                if(!go || !go.activeInHierarchy)continue;
                DiscoveredEntries.Add(new DiscoveredModEntry{
                    Key="fika_online_panel", Label=ExiliumLanguage.Display(_fikaPinned?"收起":"展开")+ExiliumLanguage.Display(" Fika 在线玩家"),
                    SourceHint="Fika.Core",TargetObject=go,IsPanelToggle=true,
                    InvokeAction=()=>{
                        if(!Owns(menu))return;
                        _fikaPinned=!_fikaPinned;
                        RefreshNow(menu);
                    }
                });
                break;
            }

            if(bar)
            {
                UnreadMailCount=Mathf.Max(0,bar._newMessagesCount+bar._newAttachmentsMessagesCount);
                if(bar._toggleButtons!=null)
                    foreach(var pair in bar._toggleButtons)
                        if(pair.Value && Enum.IsDefined(typeof(EMenuType),pair.Key))_stockToggles.Add(pair.Value.gameObject);
                Collect(menu,bar.transform,false);
            }
            Collect(menu,menu.transform,true);
        }


        private bool IsExtension(GameObject go,Transform root,bool onMenu)
        {
            if(!go || !go.activeInHierarchy || !root || !go.transform.IsChildOf(root))return false;
            for(Transform t=go.transform;t && t!=root;t=t.parent)
            {
                if(_fika.Contains(t.gameObject) || _stockToggles.Contains(t.gameObject))return false;
                if(onMenu && _nativeMenuObjects.Contains(t.gameObject))return false;
                if(onMenu && t.parent==root && (MenuControls.Contains(t.name) || t.name=="ElmoBridgeHudRoot" ||
                   t.name=="MainMenuPlayerModelView"))return false;
                if(!onMenu && BarControls.Contains(t.name))return false;
            }
            return true;
        }

        private void Collect(MenuScreen menu,Transform root,bool onMenu)
        {
            // Never proxy arbitrary selectables such as input fields, scrollbars
            // or sliders. An inactive ancestor is enough to disqualify a button.
            for(int i=0;i<root.childCount;i++)
            {
                var child=root.GetChild(i);
                if(!child || !IsExtension(child.gameObject,root,onMenu))continue;
                foreach(var control in child.GetComponentsInChildren<DefaultUIButton>(false))
                    if(control)AddControl(menu,root,onMenu,control);
                foreach(var control in child.GetComponentsInChildren<Selectable>(false))
                    if(control && (control.TryCast<Button>()!=null || control.TryCast<Toggle>()!=null))AddControl(menu,root,onMenu,control);
            }
        }

        private void AddControl(MenuScreen menu,Transform root,bool onMenu,Behaviour control)
        {
            var go=control.gameObject;
            if(!control.isActiveAndEnabled || !IsExtension(go,root,onMenu) || !_seen.Add(go))return;
            if(!Permitted(control,out _))return;
            string label=ExtractButtonLabel(go,go.name);
            if(string.IsNullOrWhiteSpace(label))return;
            DiscoveredEntries.Add(new DiscoveredModEntry{
                Key=(onMenu?"menuscreen_":"taskbar_")+go.name+"_"+go.GetInstanceID(),
                Label=label,TargetObject=go,SourceHint=onMenu?"主界面扩展":"底栏扩展",
                InvokeAction=()=>{
                    if(!Owns(menu) || !control || !IsExtension(go,root,onMenu))return;
                    if(!onMenu && (!Bar || Bar.transform!=root))return;
                    Forward(control);
                }
            });
        }

        private bool Owns(MenuScreen menu)=>Plugin.IsBridgeActive && Il2CppBridge.SameObject(menu,_owner) && BridgeNavigation.OwnsMenu(menu);

        private static Behaviour NativeControl(MenuScreen menu,EMenuType type)
        {
            switch(type)
            {
                case EMenuType.Play: return menu._playButton;
                case EMenuType.Player: return menu._playerButton;
                case EMenuType.Trade: return menu._tradeButton;
                case EMenuType.Hideout: return menu._hideoutButton;
                case EMenuType.Exit: return menu._exitButton;
            }
            var bar=Bar;
            return bar && bar._toggleButtons!=null && bar._toggleButtons.TryGetValue(type,out var toggle)
                ?toggle:null;
        }

        internal bool CanForwardNative(MenuScreen menu,EMenuType type)
        {
            if(!Owns(menu))return false;
            if(type==EMenuType.Seasons)
                return menu._seasonWidget!=null && menu._seasonWidget.gameObject.activeInHierarchy;
            var control=NativeControl(menu,type);
            return control==null || Permitted(control,out _);
        }

        internal void ForwardNative(MenuScreen menu,EMenuType type)
        {
            if(!Owns(menu))return;
            if(type==EMenuType.Seasons)
            {
                if(menu._seasonWidget!=null && menu._seasonWidget.gameObject.activeInHierarchy)
                    menu.HandleSeasonWidgetClick();
                else
                    menu.Click(type);
                return;
            }
            var control=NativeControl(menu,type);
            if(control)Forward(control);
            else menu.Click(type);
        }

        private bool Permitted(Behaviour control,out CanvasGroup gate)
        {
            gate=null;
            if(!control || !control.isActiveAndEnabled)return false;
            var sel=control.TryCast<Selectable>();
            if(sel!=null && !sel.IsInteractable())return false;
            var direct=control.TryCast<DefaultUIButton>();
            if(direct!=null && !direct.Interactable)return false;
            for(var p=control.transform;p!=null;p=p.parent)
            {
                if(!_masks.TryGetValue(p.gameObject,out var hidden))continue;
                if(!hidden.AllowsInput)return false;
                if(gate==null)gate=hidden.Group;
            }
            return Permitted(control.gameObject,gate,_masks);
        }

        private void Forward(Behaviour control)
        {
            if(_forwarding || !control || !control.isActiveAndEnabled)return;
            var go=control.gameObject;
            var owner=_owner;
            var events=EventSystem.current;
            var previousFocus=events?events.currentSelectedGameObject:null;
            if(!Permitted(control,out var gate))return;
            _forwarding=true;
            try
            {
                var direct=control.TryCast<DefaultUIButton>();
                if(direct!=null)
                {
                    direct.OnClick?.Invoke();
                    return;
                }
                var target=control.TryCast<Selectable>();
                if(target==null || !EventSystem.current)return;
                var rect=target.transform.TryCast<RectTransform>();
                var canvas=target.GetComponentInParent<Canvas>();
                var point=RectTransformUtility.WorldToScreenPoint(
                    canvas && canvas.renderMode!=RenderMode.ScreenSpaceOverlay?canvas.worldCamera:null,
                    rect?rect.TransformPoint(rect.rect.center):target.transform.position);
                var data=new PointerEventData(EventSystem.current){
                    button=PointerEventData.InputButton.Left, position=point,pressPosition=point,
                    pointerPress=go, rawPointerPress=go, clickCount=1,eligibleForClick=true
                };
                data.pointerCurrentRaycast=new RaycastResult{gameObject=go,screenPosition=point};
                data.pointerPressRaycast=data.pointerCurrentRaycast;
                ExecuteEvents.Execute(go,data,ExecuteEvents.pointerDownHandler);
                if(go)ExecuteEvents.Execute(go,data,ExecuteEvents.pointerUpHandler);
                if(Owns(owner) && target && Permitted(target,out _) && data.eligibleForClick)
                    ExecuteEvents.Execute(go,data,ExecuteEvents.pointerClickHandler);
            }
            catch(Exception e){_log.LogWarning("[Bridge] Native button failed: "+e);}
            finally
            {
                _forwarding=false;
                if(events && go && events.currentSelectedGameObject==go && gate && gate.enabled && Owns(owner))
                    events.SetSelectedGameObject(previousFocus && previousFocus.activeInHierarchy?previousFocus:null);
            }
        }

        internal static bool Permitted(GameObject target,CanvasGroup gate)=>Permitted(target,gate,null);

        private static bool Permitted(GameObject target,CanvasGroup gate,Dictionary<GameObject,TemporaryMask> ownedMasks)
        {
            for(Transform p=target.transform;p;p=p.parent)
            {
                bool stop=false;
                foreach(var group in p.GetComponents<CanvasGroup>())
                {
                    if(!group || !group.isActiveAndEnabled || group==gate)continue;
                    if(ownedMasks!=null && ownedMasks.TryGetValue(p.gameObject,out var mask) &&
                       mask.Group==group && mask.AllowsInput)continue;
                    if(!group.interactable || !group.blocksRaycasts || group.alpha<=.001f)return false;
                    stop|=group.ignoreParentGroups;
                }
                if(stop)break;
            }
            return true;
        }

        private static string ExtractButtonLabel(GameObject go,string fallback)
        {
            foreach(var tmp in go.GetComponentsInChildren<TMP_Text>(true))
                if(tmp && !string.IsNullOrWhiteSpace(tmp.text) && !int.TryParse(tmp.text,out _))return tmp.text.Trim();
            foreach(var text in go.GetComponentsInChildren<Text>(true))
                if(text && !string.IsNullOrWhiteSpace(text.text) && !int.TryParse(text.text,out _))return text.text.Trim();
            return fallback.Replace("Button","").Trim();
        }
    }
}
