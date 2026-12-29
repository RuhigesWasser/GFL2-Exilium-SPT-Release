using System;
using System.Collections;
using System.Reflection;
using BepInEx.Unity.IL2CPP;
using BepInEx.Unity.IL2CPP.Utils.Collections;
using BepInEx.Configuration;
using EFT;
using EFT.Hideout;
using EFT.UI;
using EFT.UI.Screens;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object=UnityEngine.Object;

namespace Gfl2.MainMenu
{
    // One request, owned by the menu which initiated it. Never change the
    // default behaviour of another mod's Hideout button or of the task bar.
    internal static class BridgePort
    {
        private sealed class Visit
        {
            internal MenuScreen Menu;
            internal Type Expansion,Zone;
            internal MethodInfo Travel;
            internal PropertyInfo Instance,Current;
            internal object Lounge;
            internal object Host;
            internal bool Dispatched,Left,Arrived,Entered,Walking;
            internal float Deadline,WaitAt,Next;
        }
        private static Visit _intent,_opening;
        internal static bool Pending=>_intent!=null;
        internal static void Cancel(){_intent=null;}
        private static Visit Resolve(){
            if(!IL2CPPChainloader.Instance.Plugins.TryGetValue("com.gfl2.hideoutexpansion",out var data)||data.Instance==null)return null;
            var type=data.Instance.GetType();
            bool On(string field)=>!(AccessTools.Field(type,field)?.GetValue(null)is ConfigEntry<bool> setting)||setting.Value;
            if(!On("EnableDrydock")||!On("EnableElmoLounge"))return null;
            var expansion=type.Assembly.GetType("Gfl2HideoutExpansion.ElmoDrydockController");
            var zone=expansion?.GetNestedType("ZoneState",BindingFlags.Public|BindingFlags.NonPublic);
            if(zone==null || !Enum.IsDefined(zone,"ElmoLounge"))return null;
            var mi=AccessTools.Method(expansion,"TransitionToZoneCoroutine",new[]{typeof(HideoutPlayer),zone});
            var comp=AccessTools.Property(expansion,"Instance");
            var state=AccessTools.Property(expansion,"CurrentZone");
            if(mi==null || !typeof(IEnumerator).IsAssignableFrom(mi.ReturnType)||comp==null||state==null)return null;
            return new Visit{Expansion=expansion,Zone=zone,Travel=mi,Instance=comp,Current=state,Lounge=Enum.Parse(zone,"ElmoLounge")};
        }
        internal static bool Available{
            get{return false;}
        }
        // Only a native hideout call accepted during this very click can
        // arm a lounge trip. A blocked command cannot own a future visit.
        internal static void AfterMenuDispatch(EMenuType __0,bool __1,bool __runOriginal){
            if(__0!=EMenuType.Hideout || !__1 || !__runOriginal)return;
            if(_opening!=null)_opening.Dispatched=true;
            else if(_intent!=null&&!_intent.Arrived)Cancel();
        }
        internal static bool Open(MenuScreen menu,bool lounge){
            if(_opening!=null||Pending||BridgeInput.Held||!BridgeNavigation.OwnsMenu(menu)||
               !Plugin.Controls.CanForwardNative(menu,EMenuType.Hideout))return false;
            var request=lounge?Resolve():new Visit();
            if(request==null)return false;
            if(lounge){
                request.Menu=menu;request.Deadline=Time.realtimeSinceStartup+150;
                request.WaitAt=Time.realtimeSinceStartup+4;
                // Screen changes may run synchronously inside the button.
                _intent=request;
            }
            _opening=request;
            try{
                BridgeNavigation.Open(menu,EMenuType.Hideout);
                if(request.Dispatched)Plugin.Log.LogInfo("[Port] Destination "+(lounge?"lounge":"native bunker"));
                return request.Dispatched;
            }finally{
                _opening=null;
                if(!request.Dispatched&&ReferenceEquals(_intent,request))Cancel();
            }
        }
        internal static void Screen(EEftScreenType current){
            Visit x=_intent;if(x==null)return;
            if(current==EEftScreenType.Hideout){
                if(x.Walking)Cancel();
                else{x.Arrived=true;x.Left=true;}
                return;
            }
            if(current==EEftScreenType.BattleUI && x.Entered && x.Host!=null){x.Walking=true;return;}
            if(current==EEftScreenType.None && (!x.Arrived||x.Entered)){x.Left=true;return;}
            if(x.Left||current!=EEftScreenType.MainMenu)Cancel();
        }
        internal static void Tick(){
            var x=_intent;if(x==null)return;
            try{
                float now=Time.realtimeSinceStartup;
                if(!Plugin.CfgEnableOverhaul.Value||now>x.Deadline){Cancel();return;}
                if(now<x.Next)return;
                x.Next=now+.06f;
                var current=EftScreenManager.Instance?.CurrentScreenController;
                if(current==null||current.ScreenType==EEftScreenType.None){
                    if(x.Arrived&&!x.Entered)Cancel();else x.Left=true;
                    return;
                }
                bool inside=current.ScreenType==EEftScreenType.BattleUI && x.Entered && x.Host!=null;
                if(current.ScreenType!=EEftScreenType.Hideout&&!inside){
                    if(x.Left||now>x.WaitAt||current.ScreenType!=EEftScreenType.MainMenu||!BridgeNavigation.OwnsMenu(x.Menu))Cancel();
                    return;
                }
                x.Arrived=x.Left=true;
                var host=MainMenuCast.As<MonoBehaviour>(x.Instance.GetValue(null));
                if(host==null||!host.isActiveAndEnabled)return;
                if(x.Host!=null&&!ReferenceEquals(x.Host,host)){Cancel();return;}
                x.Host=host;
                if(Equals(x.Current.GetValue(host),x.Lounge)){Cancel();return;}
                var owner=Object.FindObjectOfType<HideoutPlayerOwner>();
                if(owner==null||owner.HideoutPlayer==null || owner.InShootingRange)return;
                if(!x.Entered){
                    var rear=Object.FindObjectOfType<HideoutScreenRear>();
                    if(!rear)return;
                    if(!owner.FirstPersonMode){
                        // Never acknowledge player messages or terms on the player's behalf.
                        if(DialogVisible())return;
                        // EnterHideoutMode sends a synchronous BattleUI screen
                        // change. Only this exact first-person visit can consume it.
                        x.Entered=true;
                        rear.EnterHideoutMode(true,false,null);
                        var overview=Object.FindObjectOfType<HideoutScreenOverlay>();
                        if(overview&&overview.gameObject.activeInHierarchy)overview.Close();
                        // Closing the overview can re-enable its task bar after the
                        // player's POV callback. Until the deferred input check,
                        // the bar then swallows the first Escape. Finish this
                        // handoff now, only for our own direct visit to BattleUI.
                        if(ReferenceEquals(x,_intent) && owner && owner.FirstPersonMode &&
                           EftScreenManager.Instance?.CurrentScreenController?.ScreenType==EEftScreenType.BattleUI &&
                           PreloaderUI.Instantiated && PreloaderUI.Instance != null)
                            PreloaderUI.Instance.SetMenuTaskBarVisibility(false);
                    }
                    x.Walking|=owner.FirstPersonMode;
                    x.WaitAt=now+5;x.Next=now+.22f;x.Entered=true;return;
                }
                if(!owner.FirstPersonMode){if(x.Walking||now>x.WaitAt)Cancel();return;}
                if(x.Current.GetValue(host).ToString()!="VanillaBunker"){Cancel();return;}
                if(AccessTools.Field(x.Expansion,"_isTransitioning")?.GetValue(host) is bool moving && moving)return;
                if(Resolve()==null){Cancel();return;}
                var sequence=(IEnumerator)x.Travel.Invoke(host,new object[]{owner.HideoutPlayer,x.Lounge});
                // The expansion owns the airlock fade, return position, ambience,
                // furniture, player camera, and any work still needed on a cold load.
                Cancel();
                host.StartCoroutine(ElmoMainMenuApi.FromBridge(sequence).WrapToIl2Cpp());
                Plugin.Log.LogInfo("[Port] Direct lounge handoff");
            }catch(Exception e){
                Cancel();Plugin.Log.LogWarning("[Port] Native hideout retained: "+e.GetBaseException().Message);
            }
        }
        private static bool DialogVisible(){
            // HideoutScreenOverlay queues the first-visit welcome through
            // ItemUiContext. Entering first person underneath that window
            // locks the pointer and leaves it holding the next Escape.
            var items=ItemUiContext.Instance;
            if(items){
                var prompt=items.GetComponentInChildren<DelayTypeWindow>(false);
                if(prompt&&prompt.isActiveAndEnabled)return true;
            }
            if(!CommonUI.Instantiated)return false;
            foreach(var w in CommonUI.Instance.GetComponentsInChildren<MonoBehaviour>(false)){
                if(!w||!w.isActiveAndEnabled)continue;
                string name=w.GetIl2CppType()?.Name ?? w.GetType().Name;
                if(w.TryCast<DelayTypeWindow>()!=null||name=="MessageWindow"||name=="DialogWindow"||name=="ErrorScreen")return true;
            }
            return false;
        }
    }

    internal sealed partial class SchemeADeckHud
    {
        private GameObject _portScreen;
        private RectTransform _portMount,_portBack;
        private Button _loungeDoor;
        private CanvasGroup _portView;
        private float _openSeconds;
        private bool PortShown=>_portScreen&&_portScreen.activeSelf;
        private void BuildPort(Transform parent){
            _portScreen=CreatePanel("Bridge.BaseDestinations",parent,Color.white);
            var backdrop=_portScreen.GetComponent<Image>();
            backdrop.sprite=Master("port_case");
            StretchFull(backdrop.rectTransform);
            _portView=_portScreen.AddComponent<CanvasGroup>();
            ActionButton(_portScreen,backdrop,HidePort);
            var back=CreatePanel("Base_Return",_portScreen.transform,Color.clear);
            _portBack=back.GetComponent<RectTransform>();
            Box(_portBack,0,0,104,80);
            var btn=ActionButton(back,back.GetComponent<Image>(),()=>{PortCue(back.name,true);HidePort();});
            var art=Art(_portBack,"port_back",0,0,104,80);
            var glyph=Art(_portBack,"port_glyph",0,0,104,80);
            var focus=Art(_portBack,"port_back_focus",0,0,104,80);
            BindPortPlate(2,btn,art,focus,glyph,null);
            _portMount=ChartRoot("BaseSelector",_portScreen.transform);
            _portMount.anchorMin=_portMount.anchorMax=_portMount.pivot=new Vector2(.5f,.5f);
            _portMount.sizeDelta=new Vector2(484,239);
            BuildDoor(false,0);BuildDoor(true,131);
            _portScreen.SetActive(false);
        }
        private void BuildDoor(bool lounge,float y){
            var key=lounge?"port_lounge":"port_bunker";
            var entry=CreatePanel(lounge?"Base_Lounge":"Base_Bunker",_portMount,Color.clear);
            Box(entry.GetComponent<RectTransform>(),0,y,484,108);
            var glass=Art(entry.transform,key,0,0,484,108);
            var hot=Art(entry.transform,key+"_focus",0,0,484,108);
            var button=ActionButton(entry,entry.GetComponent<Image>(),()=>ChooseDoor(lounge));
            var text=Ink(entry.transform,"Destination",lounge?ExiliumLanguage.Choice("活动室 · 暂未实装","Activity Room · Coming soon"):"藏身处",27,3,430,97,34,Snow,TextAlignmentOptions.Midline,true);
            text.characterSpacing=lounge?2:7;
            BindPortPlate(lounge?1:0,button,glass,hot,null,text);
            if(lounge)_loungeDoor=button;
        }
        private void ShowPort(){
            if(PortShown||DutyOpen||_pureViewActive||!_stage||_stage.IsHoloModeTarget||_stage.FaceBusy||
              !BridgeNavigation.OwnsMenu(_menuScreen)||BridgePort.Pending)return;
            _portScreen.SetActive(true);_portScreen.transform.SetAsLastSibling();
            _l1Group.interactable=_l1Group.blocksRaycasts=false;
            _openSeconds=0;
            var available=BridgePort.Available;
            _loungeDoor.interactable=available;
            (_loungeDoor.GetComponent<CanvasGroup>()??_loungeDoor.gameObject.AddComponent<CanvasGroup>()).alpha=available?1f:.5f;
            PlacePort(.001f);
            BridgeInput.Bind(this);
        }
        private void HidePort(){
            if(!PortShown)return;
            _portScreen.SetActive(false);BridgeInput.Release(this);
        }
        private void ChooseDoor(bool lounge){
            if(!PortShown||lounge&&!BridgePort.Available)return;
            PortCue(lounge?"Base_Lounge":"Base_Bunker",false);
            HidePort();
            BridgePort.Open(_menuScreen,lounge);
        }
        private void PlacePort(float dt){
            _openSeconds+=dt;
            var size=_hudRoot.rect.size;
            float fit=Mathf.Min(size.x/1450f,size.y/1030f);
            _portBack.localScale=Vector3.one*fit;
            _portBack.anchoredPosition=new Vector2(42,-35)*fit;
            float t=Mathf.SmoothStep(0,1,_openSeconds/.17f);
            _portMount.localScale=Vector3.one*fit;
            _portMount.anchoredPosition=new Vector2(-size.x*.254f-(1-t)*14*fit,14*fit);
            _portView.alpha=t;
            UpdatePortFilm(dt);
        }
    }
}
