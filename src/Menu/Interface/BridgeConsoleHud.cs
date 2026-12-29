using System;
using EFT.UI;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;


namespace Gfl2.MainMenu
{
    // Layout inside an authored plate in its design units. The parent keeps
    // the original anchors, so the text, hit test and aperture move together.
    internal sealed class PlateSpace : MonoBehaviour
    {
        public PlateSpace(IntPtr ptr) : base(ptr) { }
        private RectTransform bounds,canvas;
        internal void Size(float w,float h)
        {
            canvas=GetComponent<RectTransform>();
            bounds=canvas.parent?canvas.parent.GetComponent<RectTransform>():null;
            canvas.anchorMin=canvas.anchorMax=canvas.pivot=new Vector2(.5f,.5f);
            canvas.sizeDelta=new Vector2(w,h);
            canvas.anchoredPosition=Vector2.zero;
            OnRectTransformDimensionsChange();
        }
        private void OnRectTransformDimensionsChange(){
            if(!canvas||!bounds)return;
            var s=bounds.rect.size;
            if(s.x<=0||s.y<=0)return;
            var next=new Vector3(s.x/canvas.sizeDelta.x,s.y/canvas.sizeDelta.y,1);
            if((next-canvas.localScale).sqrMagnitude>1e-8f)canvas.localScale=next;
        }
    }

    // Pointer response is deliberately separate from the controller's
    // position, so the pointer can hold one control while the emitter moves.
    internal sealed class OpticalButton : MonoBehaviour,IPointerEnterHandler, IPointerExitHandler,
        IPointerDownHandler,IPointerUpHandler,ICanvasRaycastFilter,ISelectHandler,IDeselectHandler
    {
        public OpticalButton(IntPtr ptr) : base(ptr) { }
        internal RectTransform Rect;
        internal Button Button;
        internal Graphic Light,Icon,Switch;
        internal float Force,Pressed,Flash=1;
        internal BridgeDiffraction Film;
        internal BridgeWatchKey Watch;
        internal Graphic WarmEdge;
        internal BridgeSheet Sheet;
        private Vector2 last,previousPointer;
        private bool tracking;
        private int eventFrame;
        private bool inside,down,focus;
        internal bool OverGlass {get;private set;}
        internal Vector2 GlassPoint {get;private set;}
        private Camera ui;
        private Color cold;
        internal void Init(Button button,Graphic light,Graphic icon,Graphic indicator)
        {
            Button=button;Rect=button.GetComponent<RectTransform>();Light=light;Icon=icon;Switch=indicator;
            if(Icon)cold=Icon.color;
            Apply();
        }
        public bool IsRaycastLocationValid(Vector2 point,Camera camera)
        {
            return Film==null || (At(point,camera,out var p)&&Film.Contains(p));
        }
        private bool At(Vector2 screen,Camera camera,out Vector2 p)
        {
            p=Vector2.zero;
            if(Sheet!=null && Sheet.Ready)return Sheet.Intersect(screen,out p);
            if(!Rect || Film==null || !RectTransformUtility.ScreenPointToLocalPointInRectangle(Rect,screen,camera,out var local))return false;
            var rect=Rect.rect;
            if(rect.width<=0||rect.height<=0)return false;
            p=new Vector2((local.x-rect.xMin)*Film.Size.x/rect.width,(rect.yMax-local.y)*Film.Size.y/rect.height);
            return true;
        }
        private void Sweep(Vector2 point,bool press=false){
            if(!At(point,ui,out Vector2 p))return;
            // Sliding the sheet under a parked pointer should not continuously
            // carve a trail. The stored cell state remains fixed to the plate.
            if(!press && tracking && (point-previousPointer).sqrMagnitude<.12f && Film.Contains(p))return;
            previousPointer=point;
            bool valid=Film.Contains(p);
            if(valid && OverGlass)GlassPoint=point;
            if(press && valid)Film.Stamp(p,p,true);
            else if(tracking){
                // Avoid re-energising a stationary cell through subpixel canvas movement.
                if((p-last).sqrMagnitude<1.5f && valid)return;
                Film.Stamp(last,p,false);
            }else if(valid)Film.Stamp(p,p,false);
            last=p;tracking=valid;
        }
        public void OnPointerEnter(PointerEventData ev){
            if(Film!=null && ev.button==PointerEventData.InputButton.Left){
                OverGlass=true;GlassPoint=ev.position;
            }
            if(!Button||!Button.IsInteractable())return;
            inside=true;ui=ev.enterEventCamera;eventFrame=Time.frameCount;
            tracking=false;
            if(Film!=null && ev.delta.sqrMagnitude>.5f && At(ev.position-ev.delta,ui,out var from)){
                last=from;previousPointer=ev.position-ev.delta;tracking=true;
            }
            Sweep(ev.position);
        }
        public void OnPointerExit(PointerEventData ev){
            OverGlass=false;
            if(inside && tracking)Sweep(ev.position);
            tracking=inside=down=false;
        }
        public void OnPointerDown(PointerEventData ev){
            if(ev.button!=PointerEventData.InputButton.Left||!Button||!Button.IsInteractable())return;
            ui=ev.pressEventCamera;eventFrame=Time.frameCount;Sweep(ev.position,true);
            down=true;Flash=0;Pressed=1;Apply();
        }
        public void OnPointerUp(PointerEventData ev){down=false;}
        public void OnSelect(BaseEventData ev){if(ev==null||ev.TryCast<PointerEventData>()==null)focus=true;}
        public void OnDeselect(BaseEventData ev){focus=false;}
        internal void ClearFilm(){OverGlass=tracking=inside=focus=down=false;Force=Pressed=0;Flash=1;Film?.Reset();Apply();}
        private void OnDisable(){ClearFilm();}
        private void OnDestroy(){Film?.Release();Film=null;Sheet?.Release();Sheet=null;}
        private void Apply(){
            if(Watch)Watch.Illuminate(Force,Pressed);
            if(WarmEdge)WarmEdge.color=new Color(1,1,1,Mathf.Max(Pressed,Mathf.Lerp(.38f,1f,Force)));
            if(Light)Light.color=new Color(1,1,1,Mathf.Max(Force*(Film!=null?.47f:.94f),Pressed));
            if(Switch)Switch.color=Color.Lerp(new Color(1f,.94f,.88f,.88f),Color.white,Force);
            if(Icon){
                Icon.color=Color.Lerp(cold,Color.white,Force);
                Icon.rectTransform.localScale=Vector3.one*(1f+.061f*Force-.09f*Pressed);
            }
        }
        private void Update(){
            if(!Button)return;
            bool hot=(inside||focus)&&Button.IsInteractable();
            if(!hot&&Force==0 && Pressed==0 && Flash>=1 && (Film==null||!Film.Active))return;
            float dt=Mathf.Min(.067f,Time.unscaledDeltaTime);
            if(Film!=null){
                if(inside && hot && Input.mousePresent && eventFrame!=Time.frameCount)Sweep(Input.mousePosition);
                Film.Advance(dt);
            }
            Force=Mathf.MoveTowards(Force,hot?1f:0f,dt*(hot?7.8f:5.2f));
            Pressed=Mathf.MoveTowards(Pressed,down&&hot?1:0,dt*9f);
            Flash=Mathf.Min(1,Flash+dt*2.8f);
            Apply();
        }
    }

    // Projected captions use the same design coordinates for lettering and picking.
    internal sealed class MarketLegend : MonoBehaviour,ICanvasRaycastFilter,IPointerEnterHandler,
        IPointerExitHandler,IPointerDownHandler,IPointerUpHandler
    {
        public MarketLegend(IntPtr ptr) : base(ptr) { }
        internal OpticalButton Surface;
        internal TextMeshProUGUI Text;
        internal Button Owner;
        internal Color Cold;
        public bool IsRaycastLocationValid(Vector2 p,Camera ui)
        {
            if(!Surface||!Owner||!Text)return false;
            var sheet=Surface.Sheet;
            var link=GetComponent<RectTransform>();
            if(!link)return false;
            if(sheet==null||!sheet.Ready)return RectTransformUtility.RectangleContainsScreenPoint(link,p,ui);
            if(!sheet.Intersect(p,out var q))return false;
            return new Rect(link.anchoredPosition.x,-link.anchoredPosition.y,link.rect.width,link.rect.height).Contains(q);
        }
        public void OnPointerEnter(PointerEventData e){if(Text && Owner && Owner.IsInteractable())Text.color=new Color(1,.81f,.48f);}
        public void OnPointerExit(PointerEventData e){if(Text)Text.color=Cold;}
        public void OnPointerDown(PointerEventData e){if(Surface && Owner && Owner.IsInteractable())Surface.OnPointerDown(e);}
        public void OnPointerUp(PointerEventData e){if(Surface)Surface.OnPointerUp(e);}
        private void OnDisable(){if(Text)Text.color=Cold;}
    }

    internal sealed partial class SchemeADeckHud
    {
        private TextMeshProUGUI _slotReadout;
        private readonly OpticalButton[] _sensors=new OpticalButton[4];
        private static readonly Color CloudInk=new Color(.925f,.974f,1f);
        private static readonly Color EtchedInk=new Color(.699f,.814f,.859f);
        private static readonly Color AmberInk=new Color(1f,.694f,.36f);
        private static readonly Color LightInk=new Color(.48f,.938f,1f);
        private static Sprite Master(string key)=>V4SpriteBank.Get("x22_"+key+".png");
        private static RectTransform Plate(string name,Transform parent,float w,float h){
            var rt=ChartRoot(name,parent);
            rt.gameObject.AddComponent<PlateSpace>().Size(w,h);
            return rt;
        }
        private static Image Art(Transform parent,string key,float x,float y,float w,float h,Color col=default){
            Sprite sprite=key.StartsWith("v4_",StringComparison.Ordinal)?V4SpriteBank.Get(key+".png"):Master(key);
            var image=CreateSpriteImage(key,parent,sprite,false).GetComponent<Image>();
            image.raycastTarget=false;
            image.color=col==default?Color.white:col;
            Box(image.rectTransform,x,y,w,h);
            return image;
        }
        private TextMeshProUGUI Ink(Transform p,string name,string text,float x,float y,float w,float h,
            float size,Color color,TextAlignmentOptions anchor=TextAlignmentOptions.MidlineLeft,bool bold=false){
            var t=CreateModernTmp(name,p,text,size,anchor);
            Box(t.rectTransform,x,y,w,h);
            t.color=color;t.fontStyle=ExiliumTypography.Style(t.font,bold);
            t.enableWordWrapping=false;t.enableAutoSizing=true;
            t.fontSizeMax=size;t.fontSizeMin=Mathf.Max(9.5f,size*.73f);
            t.overflowMode=TextOverflowModes.Ellipsis;
            return t;
        }
        private static Button ActionButton(GameObject owner,Graphic target,Action click){
            var button=owner.AddComponent<Button>();
            target.raycastTarget=true;
            button.targetGraphic=target;button.transition=Selectable.Transition.None;
            button.navigation=new Navigation{mode=Navigation.Mode.None};
            button.onClick.AddListener((UnityEngine.Events.UnityAction)(()=>click?.Invoke()));
            return button;
        }

        private TextMeshProUGUI _operatorLevel;
        private RawImage _operatorBust;
        private Image _operatorFallback;
        private string _operatorChoice;
        private RectTransform _nameRail,_commandRail;
        private Vector2 _identitySize;
        private Vector2 _instrumentSize;
        private int _instrumentPixels;
        private void FitInstruments(){
            var size=_hudRoot.rect.size;
            if(!_nameRail||!_commandRail||size.x<1||size.y<1||(_instrumentSize==size && _instrumentPixels==Screen.height))return;
            _instrumentSize=size;_instrumentPixels=Screen.height;
            // Normal design height at 1080p and above. At lower resolution,
            // spend the free space between the two rails on legible type.
            float factor=Mathf.Clamp(856f/Mathf.Max(1,Screen.height),1f,1.16f);
            float unit=Mathf.Min(size.y/1440f*factor,size.x/2060f);
            void Place(RectTransform frame,float x,float top,float w,float h){
                frame.anchorMin=new Vector2(x/size.x,1-(top+h)/size.y);
                frame.anchorMax=new Vector2((x+w)/size.x,1-top/size.y);
                frame.offsetMin=frame.offsetMax=Vector2.zero;
            }
            float gutter=Mathf.Min(size.x/2560f,size.y/1440f);
            // The logo and wallet share a taller plate than the tool rail.
            // Limit its low-resolution boost to keep the moving projector clear.
            // The projected stack also grows with the aspect ratio. Taper
            // the allowance only for short, wide windows. Do not alter its
            // physical motion, the command rail, or the normal 1080p layout.
            float wide=Mathf.InverseLerp(16f/9f,2.5f,size.x/size.y);
            float shortWindow=Mathf.Clamp01((1080f-Screen.height)/360f);
            float identityCap=1.08f-.15f*wide*shortWindow;
            float identityUnit=Mathf.Min(unit,size.y/1440f*identityCap);
            Place(_nameRail,47*gutter,41*gutter,_identitySize.x*identityUnit,_identitySize.y*identityUnit);
            Place(_commandRail,size.x-48*gutter-_railWidth*unit,40*gutter,_railWidth*unit,96*unit);
            if(_deployHoverState!=null && _deployHoverState.Target){
                // A uniform physical scale keeps both the static graticule and
                // the emitted sweep circular at 4:3 and ultra-wide aspect ratios.
                float scale=Mathf.Min(size.y/1440f,size.x/1920f);
                float w=684*scale,h=224*scale;
                float x=size.x-46*gutter-w,top=size.y-62*gutter-h;
                var state=_deployHoverState;
                Place(state.Target,x,top,w,h);
                state.BasePos=state.Target.anchoredPosition;
                state.BaseUvRect=new Rect(x/size.x,(size.y-top-h)/size.y,w/size.x,h/size.y);
                if(state.FrostedBlurRaw)state.FrostedBlurRaw.uvRect=state.BaseUvRect;
            }
        }
        private void BuildIdentity(Transform parent){
            // A partial asset update can leave an older UI folder beside
            // this DLL. In that case keep the previous, complete layout.
            if(!Master("nbe_plate")||!Master("nbe_mark")){
                BuildClassicIdentity(parent);
                return;
            }
            _identitySize=new Vector2(724,168);
            var r=_nameRail=ChartRoot("Bridge.Identity",parent);
            SetPxBox2560(r,47,41,_identitySize.x,_identitySize.y);
            var p=Plate("Identity",r,_identitySize.x,_identitySize.y);
            Art(p,"nbe_plate",0,0,_identitySize.x,_identitySize.y);
            // Anchor the ink at (29,20). Keep the complete 664 x 265 title
            // including its transparent margins and the skyline fade.
            const float scale=.462f;
            var mark=Art(p,"nbe_mark",29-34*scale,20-37*scale,664*scale,265*scale);
            mark.preserveAspect=true;
            _operatorLevel=Ink(p,"Level","",412,18,82,34,21,AmberInk,TextAlignmentOptions.MidlineLeft,true);
            _commanderRankTmp=Ink(p,"Player","",363,53,322,43,28,CloudInk,TextAlignmentOptions.MidlineLeft,true);
            _commanderRankTmp.fontSizeMin=15;
            _rubTmp=Balance("Val_RUB",62,168);
            _usdTmp=Balance("Val_USD",292,150);
            _eurTmp=Balance("Val_EUR",504,147);

            TextMeshProUGUI Balance(string key,float x,float width){
                var value=Ink(p,key,"",x,117,width,37,22,CloudInk);
                value.enableAutoSizing=false;
                value.richText=false;
                return value;
            }
        }

        // Measure only changed values. Local grouping separators and the
        // active font both affect the width. Never move the currency icons.
        private static void ShowBalance(TextMeshProUGUI field,long amount){
            if(!field)return;
            string text=amount.ToString("N0");
            if(field.text==text)return;
            if(!field.enableAutoSizing){
                float size=field.fontSizeMax;
                field.fontSize=size;
                float available=field.rectTransform.rect.width-2;
                float needed=field.GetPreferredValues(text,4096,128).x;
                if(available>0&&needed>available)
                    field.fontSize=Mathf.Floor(size*available/needed*10)*.1f;
            }
            field.text=text;
        }

        private void BuildClassicIdentity(Transform parent){
            _identitySize=new Vector2(690,140);
            var r=_nameRail=ChartRoot("Bridge.Identity",parent);
            SetPxBox2560(r,47,41,690,140);
            var p=Plate("Identity",r,690,140);
            Art(p,"identity",0,0,690,140);
            Ink(p,"Title","逃离塔科夫：追放",105,20,232,53,28,CloudInk,TextAlignmentOptions.MidlineLeft,true);
            _operatorLevel=Ink(p,"Level","",485,19,164,22,15.8f,AmberInk,TextAlignmentOptions.MidlineLeft,true);
            _commanderRankTmp=Ink(p,"Player","",479,40,183,32,22.5f,CloudInk,TextAlignmentOptions.MidlineLeft,true);
            _rubTmp=Ink(p,"Val_RUB","",60,87,152,36,21.5f,CloudInk);
            _usdTmp=Ink(p,"Val_USD","",269,87,126,36,21.5f,CloudInk);
            _eurTmp=Ink(p,"Val_EUR","",453,87,126,36,21.5f,CloudInk);
        }

        private void RefreshWatch(){
            if(!_adjutantBtnTmp || !_stage)return;
            var id=_stage.CurrentPortraitId;
            var label=_stage.ActiveAdjutantDisplayName;
            _adjutantBtnTmp.text=string.IsNullOrWhiteSpace(label)?ExiliumLanguage.Choice("更换看板","Change Doll"):ExiliumTypography.Display(label);
            if(!_operatorBust || (_operatorChoice==id && _operatorBust.texture))return;
            _operatorChoice=id;
            int cut=string.IsNullOrEmpty(id)?-1:id.LastIndexOf('.');
            var key=cut<=0?null:id.Substring(0,cut);
            var tex=key==null?null:DutyTexture("Cards/"+key)??DutyTexture(key);
            _operatorBust.texture=tex;
            _operatorBust.enabled=tex;
            if(_operatorFallback)_operatorFallback.enabled=!tex;
        }

        private const float _railWidth=1095;
        private void BuildBridgeTools(Transform parent){
            var edge=_commandRail=ChartRoot("Bridge.Commands",parent);
            SetPxBox2560(edge,2512-_railWidth,40,_railWidth,96);
            var bar=Plate("CommandSurface",edge,_railWidth,96);
            Art(bar,"tray",0,0,_railWidth,96);
            void Key(string name,float left,float width,string glyph,string copy,float inset,string focus,Action cmd){
                var o=CreatePanel(name,bar,Color.clear);
                var hit=o.GetComponent<Image>();
                Box(hit.rectTransform,left,16,width,65);
                var b=ActionButton(o,hit,cmd);
                bool warn=glyph=="exit",single=string.IsNullOrEmpty(copy);
                var hot=warn?Art(o.transform,"tabhot",1,4,width-4,55):
                    Art(o.transform,"key_"+focus,-5,0,width+10,65);
                float size=single?36:32;
                var ic=Art(o.transform,"tool_"+glyph,single?(width-size)*.5f:inset,32-size*.5f,size,size,
                    warn?new Color(1,.59f,.51f):new Color(.77f,.888f,.93f));
                ic.preserveAspect=true;
                if(!single){
                    var label=Ink(o.transform,"Lbl",copy,inset+40,0,width-inset-48,64,21.5f,
                        warn?new Color(1,.80f,.76f):CloudInk,TextAlignmentOptions.MidlineLeft);
                    ExiliumLanguage.MenuFace(label);
                    if(ExiliumLanguage.Active)label.fontSizeMax=19f;
                }
                o.AddComponent<OpticalButton>().Init(b,hot,ic,null);
            }
            BuildWatch(bar);
            Key("Pill_Season",292,209,"roles",ExiliumLanguage.Choice("赛季通行证","Season Pass"),20,"mods",()=>TriggerMenuType(EMenuType.Seasons));
            Key("Pill_ModDock",501,145,"utility",ExiliumLanguage.Choice("模组","Mods"),24,"mods",ToggleModDockModal);
            Key("Pill_PureView",646,145,"view",ExiliumLanguage.Choice("纯享","Hide UI"),24,"settings",()=>SetPureView(true));
            Key("Pill_Settings",791,145,"system","设置",ExiliumLanguage.Active?17:24,"settings",()=>TriggerMenuType(EMenuType.Settings));
            Key("Pill_Exit",936,145,"exit","退出",25,null,()=>TriggerMenuType(EMenuType.Exit));
        }

        private void BuildProjectionControls(Transform parent)
        {
            string[] keys={"Stash","Wardrobe","Hideout","Traders"};
            string[] titles={"角色仓库","整备室","艾莫号基地","联络商网"};
            string[] subtitles={null,"护航编队",ExiliumLanguage.Choice("藏身处　原版入口","Hideout   EFT Menu"),"跳蚤市场"};
            Action[] actions={ ()=>TriggerMenuType(EMenuType.Player), OpenElmoWardrobeDirectly,
                ShowPort, ()=>TriggerMenuType(EMenuType.Trade) };
            float[] x={115,140,164,189}, y={270,390,510,629};
            for(int i=0;i<4;i++){
                var go=CreateFrostedPlate2560("Blade_0"+(i+1)+"_"+keys[i],parent,
                    x[i]-8,y[i]-8,462,107,"x22_blade.png",null,true,out var plate,out var blur,out var uv);
                var button=ActionButton(go,plate,actions[i]);
                var space=Plate("OpticalSurface",go.transform,462,107);
                var hot=Art(space,"blade_hot",0,0,462,107);
                // The copper filament starts on the active side of the sloped edge.
                // Its bright core must also fall inside the receiver texture.
                var fin=Art(space,"catch",1.75f,0,34,107);
                var icon=Art(space,"v4_ico_"+keys[i].ToLowerInvariant(),47,27,52,52);
                icon.preserveAspect=true;
                var title=Ink(space,"Name",titles[i],139,14,248,45,32.5f,CloudInk,TextAlignmentOptions.MidlineLeft,true);
                ExiliumLanguage.MenuFace(title,true);
                title.characterSpacing=ExiliumLanguage.Active?.35f:2.1f;
                var labelColor=new Color(.768f,.916f,.939f);
                var fx=go.AddComponent<OpticalButton>();
                fx.Init(button,hot,icon,fin);_sensors[i]=fx;
                if(i==0){
                    LayFilm(fx,plate,hot,icon,fin,title);
                    StashShortcuts(space,fx,labelColor);
                }else
                {
                    var sub=Ink(space,"Description",subtitles[i],144,58,i==3?80:247,29,17.4f,labelColor);
                    ExiliumLanguage.MenuFace(sub);
                    if(i==1)_slotReadout=sub;
                    TextMeshProUGUI merchant=null;
                    if(i==3)merchant=Ink(space,"Visit","商人拜访",232,58,118,29,17.4f,labelColor);
                    if(merchant)ExiliumLanguage.MenuFace(merchant);
                    LayFilm(fx,plate,hot,icon,fin,title,sub,merchant);
                    if(i==3)CaptionShortcut(space,fx,sub,"Merchant_Flea",136,86,()=>TriggerMenuType(EMenuType.RagFair));
                }
                _projectedPlates[i]=RegisterHoverSlide(go.GetComponent<RectTransform>(),Vector2.zero,plate,
                    plate.sprite,plate.sprite,fin,blur,uv);
            }
            ProjectionKey(parent,"SubChip_Mail",ExiliumLanguage.Choice("邮件","Mail"),214,()=>TriggerMenuType(EMenuType.Chat));
            ProjectionKey(parent,"SubChip_Tasks","任务",358,()=>{
                PortCue("SubChip_Tasks",true);
                BridgeNavigation.Open(_menuScreen,EMenuType.Player,tasks:true);
            });
            ProjectionKey(parent,"SubChip_Music","音乐",502,OpenMusic);
            BuildProjectionSurface(parent.parent);
        }

        private void StashShortcuts(Transform space,OpticalButton receiver,Color color)
        {
            var film=_emission[_emission.Count-1];
            void Add(int index,string id,string text,EInventoryTab tab){
                const float width=54f;
                float x=134f+index*width;
                var caption=Ink(space,id+"_Label",text,x,58,width,29,17.4f,color,TextAlignmentOptions.Midline);
                ExiliumLanguage.MenuFace(caption);
                film.Add(caption,4);
                CaptionShortcut(space,receiver,caption,id,x,width,
                    ()=>BridgeNavigation.Open(_menuScreen,EMenuType.Player,stashTab:tab));
            }
            Add(0,"Stash_Gear",ExiliumLanguage.Choice("装备","Gear"),EInventoryTab.Gear);
            Add(1,"Stash_Tasks",ExiliumLanguage.Choice("任务","Tasks"),EInventoryTab.Quests);
            Add(2,"Stash_Skills",ExiliumLanguage.Choice("技能","Skills"),EInventoryTab.Skills);
        }
        private void CaptionShortcut(Transform space,OpticalButton receiver,TextMeshProUGUI caption,
            string id,float x,float width,Action action)
        {
            var holder=CreatePanel(id,space,Color.clear);
            var hit=holder.GetComponent<Image>();
            Box(hit.rectTransform,x,56,width,35);
            hit.raycastPadding=Vector4.one*(-180f);
            var key=ActionButton(holder,hit,action);
            var link=holder.AddComponent<MarketLegend>();
            link.Surface=receiver;link.Owner=key;link.Text=caption;link.Cold=caption.color;
        }

        private TextMeshProUGUI _mailText;
        private Image _envelope;
        private int _mailShown=-1;
        private void ProjectionKey(Transform parent,string id,string title,float x,Action action){
            var go=CreateFrostedPlate2560(id,parent,x,732,149,58,"x22_chip.png",null,
                true,out var art,out var blur,out var uv);
            var b=ActionButton(go,art,action);
            var space=Plate("Key",go.transform,149,58);
            var hot=Art(space,"chip_hot",0,0,149,58);
            var label=Ink(space,"Lbl",title,66,5,43,48,19.5f,CloudInk,TextAlignmentOptions.Center,true);
            ExiliumLanguage.MenuFace(label);
            var fx=go.AddComponent<OpticalButton>();fx.Init(b,hot,null,null);
            LayFilm(fx,art,hot,null,null,label);
            if(id=="SubChip_Mail"){
                _mailText=label;
                BuildReadout(space);
            }else if(id=="SubChip_Tasks"){
                var agenda=Art(space,"helm_tasks",33,15,28,27);
                _emission[_emission.Count-1].Add(agenda,1);
            }else{
                BuildMusicKey(space,b,label);
            }
            RegisterHoverSlide(go.GetComponent<RectTransform>(),Vector2.zero,art,art.sprite,art.sprite,null,blur,uv);
        }

    }
}
