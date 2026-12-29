using System;
using System.Collections.Generic;
using JsonType;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Form=Gfl2.MainMenu.BridgeChartGraphic.Form;
using Lang=ExiliumLanguage;

namespace Gfl2.MainMenu
{
    internal sealed partial class SchemeADeckHud
    {
        private sealed class Pin
        {
            public HoloSectorNode Node;
            public int Number;
            public TextMeshProUGUI Name,Title;
            public Image Landmark;
            public BridgeChartGraphic Row,Tag,Marker,Stem,Leader,Lock;
            public Vector2 Origin;
            public Rect Rect;
            public float Width;
        }
        private const float RailW=310, InfoW=376, RowStep=52;
        private static readonly Color Ice=new Color(.43f,.923f,.965f);
        private static readonly Color Snow=new Color(.92f,.975f,1);
        private static readonly Color Copper=new Color(1,.635f,.254f);
        private static readonly Color Dusk=new Color(.016f,.043f,.063f,.95f);
        private static readonly Color Muted=new Color(.58f,.707f,.746f);
        private static readonly Color Thin=new Color(.48f,.79f,.885f,.24f);
        private static readonly Color Deep=new Color(.032f,.08f,.107f,.95f);
        private static readonly Color Faint=new Color(.32f,.718f,.81f,.145f);
        private static readonly Color Edged=new Color(.156f,.77f,.885f,.78f);
        private RectTransform _chart,_rails,_list,_tips,_details,_action,_steps,_leaderRoot,_locatorRoot;
        private ScrollRect _siteScroll;
        private TextMeshProUGUI _siteCount,_siteName,_status,_description,_metaTime,_people,_actors,_locationTime,
            _clockHeading,_clock0,_clock1,_cta,_ctaSummary,_available,_locked;
        private BridgeChartGraphic _time0,_time1,_go,_badge,_regionZone;
        private Func<DateTime> _getTime;
        private LocationSettings.Location _nightFactory;
        private readonly List<Pin> _pins=new List<Pin>();
        private Pin _activePin,_hoverPin;
        private Vector2 _lastViewport;
        private float _lastProgress=-1;
        private bool _layoutChanged=true;

        private static RectTransform Box(RectTransform t,float x,float y,float width,float height)
        {
            t.anchorMin=t.anchorMax=t.pivot=new Vector2(0,1);
            t.anchoredPosition=new Vector2(x,-y);
            t.sizeDelta=new Vector2(width,height);
            return t;
        }
        private static RectTransform ChartRoot(string name,Transform parent)
        {
            var go=new GameObject(name);
            var t=go.AddComponent<RectTransform>();
            t.SetParent(parent,false);
            return t;
        }
        private static BridgeChartGraphic Surface(string name,Transform parent,Form form,float x,float y,float w,float h,
            Color color,Color edge=default,Color accent=default,float cut=0)
        {
            var go=new GameObject(name);
            go.AddComponent<RectTransform>();
            go.AddComponent<CanvasRenderer>();
            var g=go.AddComponent<BridgeChartGraphic>();
            go.transform.SetParent(parent,false);
            g.raycastTarget=false;g.Style=form;g.Cut=cut;g.Tint(color,edge,accent);
            Box(g.rectTransform,x,y,w,h);
            return g;
        }
        private static Button BindChart(BridgeChartGraphic g,Action action)
        {
            var b=g.gameObject.AddComponent<Button>();
            b.targetGraphic=g;g.raycastTarget=true;
            var c=b.colors;
            c.normalColor=Color.white;c.highlightedColor=new Color(1.25f,1.38f,1.42f,1);
            c.pressedColor=new Color(.76f,.82f,.885f);c.disabledColor=Color.white;
            c.selectedColor=Color.white;c.fadeDuration=.085f;
            b.colors=c;
            b.onClick.AddListener((UnityEngine.Events.UnityAction)action);
            b.navigation=new Navigation{mode=Navigation.Mode.None};
            return b;
        }
        private TextMeshProUGUI TypeAt(Transform parent,string value,float x,float y,float w,float h,
            float size,Color col,bool bold=false,TextAlignmentOptions align=TextAlignmentOptions.MidlineLeft)
        {
            var label=bold?CreateModernTmp("Label",parent,value,size,align):CreateTmp("Label",parent,value,size,align);
            Box(label.rectTransform,x,y,w,h);
            label.color=col;label.enableWordWrapping=false;
            label.enableAutoSizing=true;label.fontSizeMin=Mathf.Max(11,size*.72f);label.fontSizeMax=size;
            label.overflowMode=TextOverflowModes.Ellipsis;
            return label;
        }
        private static void Rule(Transform t,float x,float y,float w,Color color)=>
            Surface("Rule",t,Form.Rule,x,y,w,1,color);

        private BridgeReliefScope _overviewScope,_siteScope;
        private readonly RawImage[] _teamFaces=new RawImage[4];
        private TextMeshProUGUI _intelNote,_overviewTitle,_overviewHint;
        private Image _overviewSymbol;
        private BridgeChartGraphic _overviewLocator;
        private ScrollRect _intelScroll;
        private RectTransform _intelPosition;
        private Image _lockedBoard,_siteSymbol,_firstHour,_secondHour;
        private static readonly Color OnCopper=new Color(.128f,.092f,.059f);
        private static string Landmark(string id){
            // Host IDs only select artwork. Unknown locations keep their own labels and controls.
            switch((id??"").ToLowerInvariant()){
                case "factory4_day":case "factory4_night":return "tool_site_factory";
                case "terminal":return "tool_site_tarkovterminal";
                case "sandbox_high":return "tool_site_sandbox";
                case "bigmap":case "woods":case "lighthouse":case "shoreline":case "laboratory":
                case "icebreaker":case "rezervbase":case "interchange":case "tarkovstreets":case "labyrinth":case "sandbox":
                    return "tool_site_"+id.ToLowerInvariant();
                default:return "tool_site_other";
            }
        }
        private static BridgeReliefScope Scope(RectTransform p){
            var go=Box(ChartRoot("LocalRelief",p),24,99,InfoW-48,98);
            var scope=go.gameObject.AddComponent<BridgeReliefScope>();
            scope.raycastTarget=false;
            return scope;
        }
        private void ChartCrew()
        {
            if(!_stage || !_teamFaces[0])return;
            var looks=_stage.RosterImages();
            for(int i=0;i<4;i++){
                var texture=string.IsNullOrEmpty(looks[i])?null:DutyTexture("Cards/"+looks[i]);
                var r=_teamFaces[i];r.texture=texture;r.enabled=texture;
            }
        }

        private void BuildHoloSandtableOverlay(Transform parent)
        {
            _chart=ChartRoot("Bridge.RegionUI",parent);
            _chart.anchorMin=_chart.anchorMax=_chart.pivot=Vector2.one*.5f;
            _chart.sizeDelta=new Vector2(1920,1080);
            _leaderRoot=ChartRoot("Leaders",_chart);StretchFull(_leaderRoot);
            _locatorRoot=ChartRoot("Locations",_chart);StretchFull(_locatorRoot);
            // Keep large controls outside the main relief. The sequence and
            // region code are the same keys used by the native match flow.
            var back=Surface("BackBridgeBtn",_chart,Form.Tag,36,38,210,60,Dusk);
            back.Artwork(Master("back"));
            BindChart(back,BackFromTable);
            Ink(back.transform,"Return","返回舰桥",57,0,122,59,21,Snow,TextAlignmentOptions.MidlineLeft,true);
            _steps=Box(ChartRoot("Route",_chart),0,32,648,70);
            Art(_steps,"steps",0,0,648,70);
            string[] titles={"选择地点","选择身份","出击准备"};
            for(int i=0;i<3;i++){
                if(Lang.Active){
                    // Center the number and title together within each slanted segment.
                    // The plate and ink colors already distinguish the current step.
                    var step=Ink(_steps,"Step","0"+(i+1)+"   "+Lang.Display(titles[i]),
                        30+i*210,1,170,66,20,i==0?OnCopper:Muted,TextAlignmentOptions.Center);
                    Lang.MenuFace(step);
                    continue;
                }
                int x=38+i*211;
                Ink(_steps,"Index","0"+(i+1),x,1,34,66,19,i==0?OnCopper:Muted,TextAlignmentOptions.Center,true);
                Ink(_steps,"Step",titles[i],x+46,1,128,66,22,i==0?OnCopper:Muted,TextAlignmentOptions.MidlineLeft,i==0);
            }
            _regionZone=Surface("Local",_chart,Form.Tag,0,32,256,70,Dusk);
            _regionZone.Artwork(Master("local"));
            Ink(_regionZone.transform,"Label","当地时间",81,17,72,35,15.4f,EtchedInk);
            _locationTime=Ink(_regionZone.transform,"Time","--:--",151,5,87,58,24.5f,Snow,TextAlignmentOptions.Center,true);

            _rails=Surface("HoloSectorRailCard",_chart,Form.Panel,36,138,RailW,856,Dusk).rectTransform;
            var rail=_rails.GetComponent<BridgeChartGraphic>();rail.Artwork(Master("sectors"));rail.raycastTarget=true;
            Ink(_rails,"Title",Lang.Choice("行动区域","Raid Areas"),29,22,170,59,29,Snow,TextAlignmentOptions.MidlineLeft,true);
            _siteCount=Ink(_rails,"Count","",188,28,86,46,19,CloudInk,TextAlignmentOptions.MidlineRight,true);
            const float height=678;
            var viewport=Box(ChartRoot("RailViewport",_rails),20,105,RailW-32,height);
            viewport.gameObject.AddComponent<RectMask2D>();
            _list=Box(ChartRoot("HoloPinsArea",viewport),0,0,RailW-32,height);
            _siteScroll=viewport.gameObject.AddComponent<ScrollRect>();
            _siteScroll.viewport=viewport;_siteScroll.content=_list;
            _siteScroll.horizontal=false;_siteScroll.vertical=true;
            _siteScroll.scrollSensitivity=RowStep*1.35f;_siteScroll.movementType=ScrollRect.MovementType.Clamped;
            Surface("Signal",_rails,Form.Signal,31,810,22,23,Ice);
            Ink(_rails,"RailNote","全息战术沙盘",64,800,171,40,16,EtchedInk);

            _tips=Surface("Brief",_chart,Form.Panel,0,0,InfoW,336,Dusk).rectTransform;
            _tips.GetComponent<BridgeChartGraphic>().Artwork(Master("survey"));
            _overviewLocator=Surface("Locator",_tips,Form.Target,22,29,42,42,Ice);
            _overviewSymbol=Art(_tips,"tool_site_other",22,27,43,43,LightInk);
            _overviewSymbol.enabled=false;
            _overviewTitle=Ink(_tips,"Name","地点情报",76,25,267,47,27,Snow,TextAlignmentOptions.MidlineLeft,true);
            _overviewScope=Scope(_tips);
            _overviewHint=Ink(_tips,"Hint","",26,204,323,42,17.7f,Snow);
            if(Lang.Active)_overviewHint.enableWordWrapping=true;
            _available=Ink(_tips,"Available","",39,267,157,39,19,Ice,TextAlignmentOptions.MidlineLeft,true);
            Surface("Lock",_tips,Form.Lock,200,276,20,20,Muted);
            _locked=Ink(_tips,"Locked","",231,267,115,39,17,EtchedInk);

            _details=Surface("HoloBriefingCard",_chart,Form.Panel,0,0,InfoW,718,Dusk).rectTransform;
            var panel=_details.GetComponent<BridgeChartGraphic>();
            panel.Artwork(Master("brief"));panel.raycastTarget=true;
            _siteSymbol=Art(_details,"tool_site_other",20,25,47,47,AmberInk);
            var divider=Surface("NameRule",_details,Form.Rule,75,33,1.2f,31,new Color(.66f,.83f,.89f,.61f));
            divider.rectTransform.localRotation=Quaternion.Euler(0,0,-19);
            _siteName=Ink(_details,"RegionName","",94,19,254,59,29,Snow,TextAlignmentOptions.MidlineLeft,true);
            _siteScope=Scope(_details);
            _badge=Surface("Availability",_details,Form.Tag,198,161,149,30,Dusk,Thin,Ice,9);
            _status=Ink(_badge.transform,"State","",5,0,137,29,15,Ice,TextAlignmentOptions.Center,true);
            Art(_details,"tool_timelimit",25,211,21,21,LightInk);
            Art(_details,"tool_people",141,211,21,21,LightInk);
            Art(_details,"tool_roles",238,211,21,21,LightInk);
            Ink(_details,"TimeCap","时限",49,209,72,25,15,EtchedInk);
            Ink(_details,"PeopleCap","人数",166,209,52,25,15,EtchedInk);
            Ink(_details,"ActorsCap","可选身份",263,209,86,25,15,EtchedInk);
            _metaTime=Ink(_details,"RaidDuration","",26,234,91,35,19.5f,Snow,TextAlignmentOptions.MidlineLeft,true);
            _people=Ink(_details,"TeamSize","",140,234,69,35,20,Snow,TextAlignmentOptions.MidlineLeft,true);
            _actors=Ink(_details,"Roles","",239,234,112,35,18,Snow,TextAlignmentOptions.MidlineLeft,true);
            _intelNote=Ink(_details,"Intro","区域简报",36,282,313,31,17f,Ice,TextAlignmentOptions.MidlineLeft,true);
            var clip=Box(ChartRoot("IntelViewport",_details),27,324,321,149);
            var field=clip.gameObject.AddComponent<Image>();field.color=Color.clear;
            clip.gameObject.AddComponent<RectMask2D>();
            _intelScroll=clip.gameObject.AddComponent<ScrollRect>();
            _intelScroll.horizontal=false;_intelScroll.vertical=true;_intelScroll.viewport=clip;
            _intelScroll.scrollSensitivity=47;
            _intelScroll.movementType=ScrollRect.MovementType.Clamped;
            _description=Ink(clip,"Details","",0,0,309,149,17,new Color(.801f,.859f,.89f),TextAlignmentOptions.TopLeft);
            _description.enableAutoSizing=false;
            _description.overflowMode=TextOverflowModes.Overflow;
            _intelScroll.content=_description.rectTransform;
            _intelPosition=Surface("IntelPosition",_details,Form.Rule,348,324,2,50,Ice).rectTransform;
            _intelScroll.onValueChanged.AddListener((UnityEngine.Events.UnityAction<Vector2>)(_=>UpdateIntelScroll()));
            _description.enableWordWrapping=true;_description.lineSpacing=10;
            _description.fontSizeMin=14.5f;
            _lockedBoard=Art(_details,"restricted",25,530,325,65);
            Ink(_lockedBoard.transform,"LockCaption","等待解锁",61,0,187,65,19,Muted,TextAlignmentOptions.MidlineLeft,true);
            _clockHeading=Ink(_details,"Windows","",35,488,305,37,17,EtchedInk,TextAlignmentOptions.MidlineLeft,true);
            _time0=Surface("Time0",_details,Form.Tag,25,530,156,59,Deep);
            _time1=Surface("Time1",_details,Form.Tag,194,530,156,59,Deep);
            BindChart(_time0,()=>SelectHoloDateTime(EDateTime.CURR));
            BindChart(_time1,()=>SelectHoloDateTime(EDateTime.PAST));
            _firstHour=Art(_time0.transform,"tool_sun",11,16,27,27);
            _secondHour=Art(_time1.transform,"tool_moon",11,16,27,27);
            _clock0=Ink(_time0.transform,"First","",38,1,108,55,20,Snow,TextAlignmentOptions.Center,true);
            _clock1=Ink(_time1.transform,"Second","",38,1,108,55,20,Snow,TextAlignmentOptions.Center,true);
            _holoEscortTmp=Ink(_details,"Team","",27,637,103,41,17,EtchedInk,TextAlignmentOptions.MidlineLeft,true);
            for(int i=0;i<4;i++){
                var cell=Surface("Escort"+i,_details,Form.Tag,139+i*54,630,49,52,Deep,Thin,Color.clear,6);
                Ink(cell.transform,"Slot","0"+(i+1),0,0,49,52,14,Muted,TextAlignmentOptions.Center);
                _teamFaces[i]=DutyArt(cell.transform,"Face",null,2,3,45,45);
            }

            _action=ChartRoot("Next",_chart);_action.sizeDelta=new Vector2(InfoW,114);
            _go=Surface("ConfirmSectorBtn",_action,Form.Panel,0,0,InfoW,114,Dusk);
            _go.Artwork(Master("next_off"));
            _confirmHolo=BindChart(_go,ConfirmHoloSectorAndEnterNativeSideSelection);
            _cta=Ink(_action,"Action","",32,23,230,46,27,Snow,TextAlignmentOptions.MidlineLeft,true);
            _ctaSummary=Ink(_action,"Foot","",33,68,225,28,16,EtchedInk);
            _details.gameObject.SetActive(false);
        }

        private void RebuildHoloPinButtons()
        {
            _activePin=_hoverPin=null;
            // Session state is refreshed on every visit. Reuse stable controls
            // so re-opening a map never leaves two sets of callbacks alive.
            bool same=_pins.Count>0 && _pins.Count==_sectorNodes.Count;
            for(int i=0;same && i<_pins.Count;i++){
                var previous=_pins[i].Node;
                var current=_sectorNodes[i];
                same=previous.Id==current.Id && previous.LocalizedName==current.LocalizedName &&
                     previous.Locked==current.Locked;
            }
            if(same){
                for(int i=0;i<_pins.Count;i++)_pins[i].Node=_sectorNodes[i];
                _layoutChanged=true;
                _siteScroll.StopMovement();_list.anchoredPosition=Vector2.zero;
                return;
            }
            foreach(var p in _pins){
                foreach(var part in new[]{p.Row,p.Marker,p.Tag,p.Stem,p.Leader}){
                    part.gameObject.SetActive(false);Destroy(part.gameObject);
                }
            }
            _pins.Clear();_layoutChanged=true;
            float step=Mathf.Clamp(681f/Mathf.Max(1,_sectorNodes.Count),RowStep,62f);
            float height=step-4f;
            _list.sizeDelta=new Vector2(RailW-32,Mathf.Max(678,_sectorNodes.Count*step-4));
            _siteScroll.StopMovement();_list.anchoredPosition=Vector2.zero;
            int number=0,locked=0;
            foreach(var n in _sectorNodes){
                string site=n.Id;
                var p=new Pin{Number=++number,Node=n};_pins.Add(p);
                p.Row=Surface("HoloPin_"+site,_list,Form.Row,0,(number-1)*step,RailW-32,height,Deep);
                BindChart(p.Row,()=>SelectHoloLocation(site));
                p.Landmark=Art(p.Row.transform,Landmark(site),11,(height-34)*.5f,34,34,EtchedInk);
                p.Name=TypeAt(p.Row.transform,n.LocalizedName,57,0,181,height,20.6f,Snow,true);
                if(n.Locked){
                    locked++;
                    Surface("Lock",p.Row.transform,Form.Lock,242,(height-23)*.5f,22,23,Muted);
                }
                p.Marker=Surface("Site_"+site,_locatorRoot,Form.Marker,0,0,35,35,Ice,Edged);
                BindChart(p.Marker,()=>SelectHoloLocation(site));
                p.Width=Mathf.Clamp(p.Name.GetPreferredValues(n.LocalizedName).x+37+(n.Locked?17:0),83,194);
                p.Stem=Surface("Stem",_leaderRoot,Form.Rule,0,0,1,1,Ice);
                p.Leader=Surface("Leader",_leaderRoot,Form.Rule,0,0,1,1,Ice);
                p.Tag=Surface("Locator_"+site,_locatorRoot,Form.Tag,0,0,p.Width,37,Deep,Thin,Ice,7);
                BindChart(p.Tag,()=>SelectHoloLocation(site));
                p.Row.Pointed=p.Marker.Pointed=p.Tag.Pointed=over=>Highlight(p,over);
                if(n.Locked)p.Lock=Surface("Lock",p.Tag.transform,Form.Lock,8,7,22,23,Muted);
                p.Title=TypeAt(p.Tag.transform,n.LocalizedName,n.Locked?29:7,0,p.Width-(n.Locked?35:14),36,19,Snow,true,TextAlignmentOptions.Center);
            }
            _siteCount.text=number+Lang.Choice(" 处",number==1?" map":" maps");
            _available.text=(number-locked)+Lang.Display("  处可选");
            _locked.text=locked+Lang.Display("  处未解锁");
        }

        private void Highlight(Pin p,bool over)
        {
            if(!_stage || !_stage.IsHoloModeTarget || !_pins.Contains(p))return;
            var old=_hoverPin;
            if(over)_hoverPin=p;
            else if(old==p)_hoverPin=null;
            if(old==_hoverPin)return;
            if(old!=null)PaintSite(old);
            if(_hoverPin!=null)PaintSite(_hoverPin);
            if(_activePin==null)SurveySite(_hoverPin);
        }
        private void SurveySite(Pin preview){
            // Hover updates the visual inset only. Explicit click is required to
            // change the host selection, time or availability of the next step.
            var site=preview?.Node;
            _overviewScope.Set(_stage,_sectorNodes,site);
            _overviewLocator.enabled=site==null;
            _overviewSymbol.enabled=site!=null;
            _overviewTitle.text=site?.LocalizedName??Lang.Display("地点情报");
            if(site==null){_overviewHint.text=Lang.Display("点选地标或左侧列表，查看区域情报");return;}
            _overviewSymbol.sprite=preview.Landmark.sprite;
            _overviewSymbol.color=site.Locked?Muted:LightInk;
            if(site.Locked){_overviewHint.text=Lang.Display("该区域尚未开放，可点选查看解锁条件");return;}
            var roles=site.DisabledForScav?"PMC":!site.PmcAllowed?"SCAV":"PMC / SCAV";
            string cap=site.EscapeTimeLimit>0?site.EscapeTimeLimit+Lang.Display(" 分钟　"):"";
            string n=site.MaxPlayers>0?(site.MinPlayers>0 && site.MinPlayers<site.MaxPlayers?site.MinPlayers+"–":"")+site.MaxPlayers+Lang.Display(" 人　"):"";
            _overviewHint.text=cap+n+roles;
        }
        private void PaintSite(Pin p)
        {
            bool active=p==_activePin,locked=p.Node.Locked,hot=p==_hoverPin;
            Color mark=locked?Muted:active?Copper:hot?Color.white:Ice;
            Color rim=active?Copper:hot?Ice:locked?Muted:Edged;
            Color fill=active?new Color(.28f,.159f,.062f,.945f):hot?new Color(.047f,.237f,.29f,.98f):
                p.Number%2==0?Deep:new Color(.045f,.101f,.134f,.9f);
            p.Row.Artwork(Master(locked?(active||hot?"row_closed":"row_held"):active?"row_active":hot?"row_hot":"row_base"));
            p.Name.color=locked?(active?CloudInk:Muted):active?OnCopper:Snow;
            p.Landmark.color=locked?Muted:active?OnCopper:hot?Ice:new Color(.61f,.795f,.83f);
            p.Tag.Tint(active?new Color(.22f,.103f,.031f,.964f):hot?fill:new Color(.009f,.033f,.05f,.92f),
                rim,mark,active);
            p.Marker.Tint(mark,rim,Color.clear,active||hot);
            p.Title.color=active?Copper:locked?new Color(.745f,.798f,.819f):Snow;
            p.Leader.color=p.Stem.color=mark;
        }

        private void SelectHoloLocation(string locationId)
        {
            var selection=_pins.Find(p=>p.Node.Id==locationId);
            _selectedLocationId=selection?.Node.Id;
            _activePin=selection;
            _stage?.SyncHoloBeacons(_sectorNodes,_selectedLocationId);
            foreach(var p in _pins)PaintSite(p);
            var node=selection?.Node;
            _tips.gameObject.SetActive(node==null);
            _details.gameObject.SetActive(node!=null);
            bool ready=node!=null && !node.Locked;
            _confirmHolo.interactable=ready;
            _go.Artwork(Master(ready?"next_go":node!=null?"next_lock":"next_off"));
            _cta.color=ready?Snow:Muted;
            _ctaSummary.color=ready?AmberInk:Muted;
            if(node==null)SurveySite(_hoverPin);
            else{_siteScope.Set(_stage,_sectorNodes,node);ChartCrew();}
            _cta.text=Lang.Display(ready?"选择身份":node==null?"选择地点":"地点未解锁");
            _ctaSummary.text=ready?node.LocalizedName:node==null?Lang.Display("下一步　选择身份"):
                node.IsIcebreaker?Lang.Choice("继续推进破冰船任务","Continue Icebreaker tasks"):
                node.QuestLocked?Lang.Choice("完成前置任务后解锁","Complete prerequisite tasks"):
                node.LevelLocked?Lang.Choice($"需要 PMC {node.MinLevel}–{node.MaxLevel} 级",$"Requires PMC level {node.MinLevel}–{node.MaxLevel}"):Lang.Display("当前进度尚未开放");
            _selectedDateTime=EDateTime.CURR;
            if(node==null){UpdateClock();return;}
            _siteSymbol.sprite=selection.Landmark.sprite;
            _siteName.text=node.LocalizedName;
            string badge=ExiliumTypography.Clean(ElmoMainMenuApi.TryGetSectorBadge(node.Id));
            _status.text=Lang.Display(node.Locked?"未解锁":!string.IsNullOrEmpty(badge)?badge:
                node.HasAccessKeyRequirement?"需要通行凭证":!node.PmcAllowed?"PMC 等级受限":node.IsModMap?"扩展区域":"已开放");
            _status.color=node.Locked?Muted:node.HasAccessKeyRequirement||!node.PmcAllowed?Copper:Ice;
            _actors.text=node.Locked?"--":node.DisabledForScav?"PMC":!node.PmcAllowed?"SCAV":"PMC / SCAV";
            _description.text=node.Locked?(
                node.IsIcebreaker?Lang.Display("完成破冰船的前置任务后可选择此地。"):
                node.QuestLocked?Lang.Choice("完成对应前置任务后方可解锁并进入该区域。","Complete the prerequisite tasks to unlock this area."):
                node.LevelLocked?Lang.Choice($"当前等级无法进入该区域（需要 PMC {node.MinLevel} 至 {node.MaxLevel} 级）。",$"This area requires a PMC of level {node.MinLevel}–{node.MaxLevel}."):
                Lang.Display("尚未满足该地点的进入条件。")):
                (!node.PmcAllowed?Lang.Choice($"PMC 需要 {node.MinLevel} 至 {node.MaxLevel} 级。\n",$"Requires PMC level {node.MinLevel}–{node.MaxLevel}.\n"):"")+node.Description;
            _intelNote.text=Lang.Display(node.Locked?"解锁条件":"区域简报");
            _lockedBoard.gameObject.SetActive(node.Locked);
            float ih=_description.GetPreferredValues(_description.text,309,8192).y;
            _description.rectTransform.sizeDelta=new Vector2(309,Mathf.Max(149,ih+5));
            _intelScroll.StopMovement();
            _description.rectTransform.anchoredPosition=Vector2.zero;
            UpdateIntelScroll();
            _time1.gameObject.SetActive(node.TimeChoice && ready);
            _time0.rectTransform.anchoredPosition=new Vector2(node.TimeChoice?25:106,-530);
            _badge.Tint(Dusk,Thin,node.Locked?Muted:node.HasAccessKeyRequirement||!node.PmcAllowed?Copper:Ice);
            _time0.gameObject.SetActive(ready);
            _time0.GetComponent<Button>().interactable=node.TimeChoice && ready;
            _clockHeading.text=Lang.Display(node.Locked?"出击限制":node.TimeChoice?"选择当地时段":"出击时段");
            SelectHoloDateTime(EDateTime.CURR);
        }

        private void UpdateIntelScroll(){
            if(!_intelPosition||!_description)return;
            float length=_description.rectTransform.sizeDelta.y;
            float range=Mathf.Clamp(149*149/length,25,149);
            _intelPosition.gameObject.SetActive(length>150f);
            _intelPosition.sizeDelta=new Vector2(2,range);
            _intelPosition.anchoredPosition=new Vector2(348,-324-(149-range)*Mathf.Clamp01(_description.rectTransform.anchoredPosition.y/Mathf.Max(1,length-149)));
        }
        private void SelectHoloDateTime(EDateTime value)
        {
            var n=_activePin?.Node;
            _selectedDateTime=n!=null && n.TimeChoice && !n.Locked?value:EDateTime.CURR;
            if(n==null)return;
            bool first=_selectedDateTime==EDateTime.CURR;
            var loc=n.Id=="factory4_day" && !first?_nightFactory:null;
            int lo=loc?.MinPlayers??n.MinPlayers,hi=loc?.MaxPlayers??n.MaxPlayers;
            int duration=loc?.EscapeTimeLimit??n.EscapeTimeLimit;
            _metaTime.text=duration<=0?"--":duration+Lang.Display(" 分钟");
            _people.text=hi<=0?"--":lo>0 && lo<hi?lo+"–"+hi:hi.ToString();
            void Style(BridgeChartGraphic g,TextMeshProUGUI t,bool chosen){
                g.Artwork(Master(chosen?"time_on":"time_off"));
                t.color=chosen?OnCopper:EtchedInk;
                (g==_time0?_firstHour:_secondHour).color=t.color;
            }
            Style(_time0,_clock0,first);Style(_time1,_clock1,!first);
            UpdateClock();
        }
        private void UpdateClock()
        {
            if(_getTime==null || !_locationTime)return;
            try{
                var now=_getTime();
                _locationTime.text=now.ToString("HH:mm");
                var n=_activePin?.Node;if(n==null)return;
                void Icon(Image target,int hour){
                    var glyph=Master(hour>=6&&hour<18?"tool_sun":"tool_moon");
                    if(target.sprite!=glyph)target.sprite=glyph;
                }
                if(!n.TimeChoice){_clock0.text=Lang.Display("固定时段");_firstHour.sprite=Master("tool_timelimit");return;}
                Icon(_firstHour,n.Id=="factory4_day"?15:now.Hour);
                Icon(_secondHour,n.Id=="factory4_day"?3:now.AddHours(-12).Hour);
                if(n.Id=="factory4_day"){
                    _clock0.text=Lang.Display("日间  15:28");_clock1.text=Lang.Display("夜间  03:28");return;
                }
                _clock0.text=now.ToString("HH:mm:ss");
                _clock1.text=now.AddHours(-12).ToString("HH:mm:ss");
            }catch(Exception){_locationTime.text="--:--";_clock0.text=Lang.Display("时段 Ⅰ");_clock1.text=Lang.Display("时段 Ⅱ");}
        }

        // Canvas coordinates here have their origin at top left. The physical
        // surface stays put when a label needs to be moved out of the way.
        private void LayoutProjection(float progress)
        {
            Vector2 actual=_hudRoot.rect.size;
            if(actual.x<1 || actual.y<1)return;
            if(!_layoutChanged && _lastViewport==actual && Mathf.Approximately(_lastProgress,progress))return;
            _lastProgress=progress;_lastViewport=actual;_layoutChanged=false;
            float scale=Mathf.Min(actual.x/1690f,actual.y/1080f);
            Vector2 size=actual/scale;
            _chart.sizeDelta=size;_chart.localScale=new Vector3(scale,scale,1);
            float right=size.x-36-InfoW;
            float y=(size.y-1080)*.5f;
            Box(_steps,(size.x-648)*.5f,32,648,70);
            Box(_regionZone.rectTransform,size.x-292,32,256,70);
            Box(_rails,36,y+138,RailW,856);
            Box(_tips,right,y+513,InfoW,336);
            Box(_details,right,y+138,InfoW,718);
            Box(_action,right,y+876,InfoW,114);
            foreach(var pin in _pins){
                Vector2 point=_stage.ProjectBeaconToViewport01(pin.Node.Id,new Vector2(.5f,.5f));
                pin.Origin=new Vector2(point.x*size.x,(1-point.y)*size.y);
                Box(pin.Marker.rectTransform,pin.Origin.x-17.5f,pin.Origin.y-17.5f,35,35);
                pin.Rect=default;
            }
            foreach(var p in _pins)Locate(p,size,right);
        }

        private static readonly int[] Lanes={-27,26,-55,54,-84,83,-115,115,0,-158,158};
        private void Locate(Pin p,Vector2 size,float right)
        {
            Rect win=default;float score=float.MaxValue;
            int side=p.Origin.x<size.x*.496f?-1:1;
            int target=side;
            for(int pass=0;pass<2;pass++,side=-side)
                foreach(float lift in Lanes)
                    for(int tier=0;tier<3;tier++){
                        float run=36+tier*54+Mathf.Min(40,Mathf.Abs(lift)*.45f);
                        float x=side>0?p.Origin.x+run:p.Origin.x-run-p.Width;
                        float y=p.Origin.y+lift-18.5f;
                        float clampedX=Mathf.Clamp(x,42+RailW+16,right-p.Width-15);
                        float clampedY=Mathf.Clamp(y,102,size.y-83);
                        var r=new Rect(clampedX,clampedY,p.Width,37);
                        float cost=pass*44+tier*39+Mathf.Abs(lift+18)*.35f+
                            (Mathf.Abs(clampedX-x)+Mathf.Abs(clampedY-y))*1.6f;
                        if(cost>=score)continue;
                        var margin=new Rect(r.x-6,r.y-5,r.width+12,r.height+10);
                        foreach(var o in _pins){
                            if(margin.Overlaps(new Rect(o.Origin.x-17,o.Origin.y-17,34,34)))cost+=1100;
                            if(o.Rect.width>0 && margin.Overlaps(o.Rect))cost+=1850;
                        }
                        if(cost>=score)continue;
                        score=cost;win=r;target=side;
                    }
            p.Rect=win;
            Box(p.Tag.rectTransform,win.x,win.y,win.width,win.height);
            Vector2 end=new Vector2(target<0?win.xMax:win.xMin,win.center.y);
            Vector2 mid=end-new Vector2(target*Mathf.Max(11,Mathf.Abs(end.x-p.Origin.x)-Mathf.Abs(end.y-p.Origin.y)),0);
            var a=p.Origin+(mid-p.Origin).normalized*11;
            Segment(p.Stem.rectTransform,a,mid);
            Segment(p.Leader.rectTransform,mid,end);
        }
        private static void Segment(RectTransform g,Vector2 a,Vector2 b)
        {
            var d=b-a;
            g.anchorMin=g.anchorMax=Vector2.up;g.pivot=new Vector2(0,.5f);
            g.anchoredPosition=new Vector2(a.x,-a.y);g.sizeDelta=new Vector2(d.magnitude+.7f,1.4f);
            g.localRotation=Quaternion.Euler(0,0,Mathf.Atan2(-d.y,d.x)*Mathf.Rad2Deg);
        }
    }
}
