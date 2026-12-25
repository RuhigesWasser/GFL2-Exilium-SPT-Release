using System;
using UnityEngine;
using UnityEngine.UI;
using static Gfl2.Destroyer.LockerDraw;

namespace Gfl2.Destroyer
{
    internal sealed partial class WardrobePage
    {
        private static readonly Color ConsoleTeal = C(125,232,217);
        private static readonly Color ConsolePale = C(237,238,235);
        private static readonly Color ConsoleAmber = C(255,173,90);
        private static readonly Color ConsoleSoft = C(171,191,200);
        private static readonly Color ConsoleBlack = C(22,30,36);
        private Texture2D PanelArt(string key) => EmbeddedArt("RefitRoomR1."+key+".png",false);

        private Texture2D EmbeddedArt(string id,bool finish)
        {
            if(images.TryGetValue(id,out var cached) && cached)
            {
                if(finish)age[id]=++clock;
                return cached;
            }
            if(missing.Contains(id))return null;
            Texture2D tex=null;
            try
            {
                using(var stream=typeof(WardrobePage).Assembly.GetManifestResourceStream(id))
                {
                    if(stream==null)throw new System.IO.FileNotFoundException(id);
                    var bytes=new byte[checked((int)stream.Length)];
                    for(int i=0;i<bytes.Length;)
                    {
                        int read=stream.Read(bytes,i,bytes.Length-i);
                        if(read<=0)throw new System.IO.EndOfStreamException();
                        i+=read;
                    }
                    tex=new Texture2D(2,2,TextureFormat.RGBA32,finish);
                    if(!WardrobeIl2CppCompat.LoadImageBytes(tex,bytes,true))throw new System.IO.InvalidDataException(id);
                }
                tex.name=id;
                tex.filterMode=finish?FilterMode.Trilinear:FilterMode.Bilinear;
                tex.wrapMode=TextureWrapMode.Clamp;
                images[id]=tex;
                if(finish)
                {
                    residentFinishes.Add(id);
                    age[id]=++clock;
                }
                else pinnedThemeKeys.Add(id);
                return tex;
            }
            catch(Exception ex)
            {
                if(tex)UnityEngine.Object.Destroy(tex);
                missing.Add(id);
                Rendering.Plugin.Log?.LogWarning("Refit art "+id+": "+ex.Message);
                return null;
            }
        }
        private RawImage Surface(Transform root,string key,float x,float y,float w,float h,float opacity=1f) =>
            RawIcon(root,key,PanelArt(key),x,y,w,h,new Color(1,1,1,opacity),false);
        private RawImage Mark(Transform root,string key,float x,float y,float size,Color color) =>
            RawIcon(root,"Glyph_"+key,PanelArt("i_"+key),x,y,size,size,color);

        // Measure with the active CJK typeface. No wrapping into a lower control and no font-size churn on update.
        private Text ConsoleText(Transform root,string name,string value,float x,float y,float w,float h,int size,
            Color color,TextAnchor align=TextAnchor.MiddleLeft,bool bold=true,int floor=11)
        {
            var l = V5Label(root,name,value??"",x,y,w,h,size,color,align,bold,false,0);
            FitLine(l, w, size, floor);
            return l;
        }

        private static void FitLine(Text l,float w,int size,int floor)
        {
            if (!l || w<=0 || string.IsNullOrEmpty(l.text)) return;
            l.resizeTextForBestFit=false;
            l.horizontalOverflow=HorizontalWrapMode.Overflow;
            var measured=l.preferredWidth;
            if (measured <= w-2) return;
            l.fontSize=Mathf.Clamp(Mathf.FloorToInt(size*(w-2)/measured),Math.Min(size,floor),size);
            if(l.preferredWidth<=w-1) return;
            string src=l.text;
            int lo=0,hi=src.Length;
            while(lo<hi)
            {
                int mid=(lo+hi+1)/2;
                l.text=src.Substring(0,mid)+"…";
                if(l.preferredWidth<=w-1)lo=mid;else hi=mid-1;
            }
            l.text=src.Substring(0,lo)+"…";
        }

        private Button ConsoleTap(RectTransform rect,Action action,bool enabled=true)
        {
            var button=HitButton(rect);
            button.interactable=enabled && action!=null;
            if(!button.interactable)
            {
                var cg=rect.gameObject.AddComponent<CanvasGroup>();
                cg.alpha=.74f;
                return button;
            }
            var highlight=Image(rect,"HoverTint",3,3,Mathf.Max(1,rect.rect.width-6),Mathf.Max(1,rect.rect.height-6),Color.clear);
            var underline=Image(rect,"Contact",6,rect.rect.height-3,Mathf.Max(1,rect.rect.width-12),1.5f,Color.clear);
            var hover=rect.gameObject.AddComponent<Gfl2HoverCallbacks>();
            hover.OnEnter=()=>{ if(highlight)highlight.color=C(255,235,184,28); if(underline)underline.color=ConsoleAmber; };
            hover.OnExit=()=>{if(highlight)highlight.color=Color.clear;if(underline)underline.color=Color.clear;};
            button.onClick.AddListener(()=>{
                if(button && button.isActiveAndEnabled && button.interactable)
                {
                    try { action(); }
                    catch (Exception ex) { Rendering.Plugin.Log?.LogError("[WardrobeUI] ConsoleTap action failed: " + ex); }
                }
            });
            return button;
        }
        private RectTransform ConsoleButton(Transform host,string id,string skin,float x,float y,float w,float h,
            string glyph,string label,Action action,int fontSize=14,bool enabled=true,Color? tint=null)
        {
            var root=Box(host,id,x,y,w,h);
            Surface(root,skin,0,0,w,h);
            bool pale=skin=="hero_lounge"||skin=="bay_lounge"||skin=="bay_pick"||skin=="class_on"||skin=="grow_on"||skin=="sub_active"||skin=="dispatch"||skin=="recharge";
            var ink=tint??(pale?ConsoleBlack:skin=="bay_train"?C(255,227,177):skin=="hero_bag"||skin=="bay_pack"?C(208,249,249):ConsolePale);
            float sym=string.IsNullOrEmpty(glyph)?0:Mathf.Min(fontSize+6,h-12);
            float space=sym>0?(w<100?3:7):0;
            float budget=w-(w<105?12:20)-sym-space;
            var title=ConsoleText(root,"Caption",label,0,0,budget,h,fontSize,ink,TextAnchor.MiddleCenter,true,w<100?10:11);
            float realWidth=Mathf.Min(budget,Mathf.Ceil(title.preferredWidth)+3);
            float start=(w-realWidth-sym-space)*.5f;
            if(sym>0)Mark(root,glyph,start,(h-sym)*.5f,sym,ink);
            title.rectTransform.anchoredPosition=new Vector2(start+sym+space,0);
            title.rectTransform.sizeDelta=new Vector2(realWidth,h);
            ConsoleTap(root,action,enabled);
            return root;
        }

        private RawImage realmPlate;
        private Text realmLocation,realmFunction,realmCaption;
        private bool? plateIsHostile;
        private void BuildRoomIdentification()
        {
            // Keep one set of live glyphs over both original gantries. No text is crossfaded.
            var insert=Box(bridgeHost,"RoomIdentification",32,17,368,42);
            realmPlate=Surface(insert,"plate_friend",0,0,368,42);
            realmLocation=ConsoleText(insert,"Location","",49,3,118,24,18,Color.white);
            realmFunction=ConsoleText(insert,"Destination","",187,3,115,24,18,Color.white);
            realmCaption=V5Label(insert,"Legend","",50,25,145,12,8,ConsoleAmber,TextAnchor.MiddleLeft,false,true,0);
            // Render small Latin letters at double the logical size.
            realmCaption.fontSize=16;
            realmCaption.rectTransform.sizeDelta=new Vector2(290,32);
            realmCaption.rectTransform.localScale=Vector3.one*.5f;
            plateIsHostile=null;
            SetRoomIdentification();
        }
        private void SetRoomIdentification()
        {
            if(!realmPlate || !realmLocation)return;
            bool cloud=IsHostileScreen(screenState);
            if(plateIsHostile==cloud)return;
            plateIsHostile=cloud;
            realmPlate.texture=PanelArt(cloud?"plate_cloud":"plate_friend");
            realmLocation.text=ExiliumLanguage.Display(cloud?"艾莫号云机房":"艾莫号整备室");
            realmFunction.text=ExiliumLanguage.Display(cloud?"敌人档案":"外勤小队");
            FitLine(realmLocation,118,18,12);
            FitLine(realmFunction,115,18,12);
            realmCaption.text=cloud?"ELMO CLOUD  /  HOSTILE ARCHIVE":"ELMO MBV  /  SQUAD & DOLL HUB";
            realmCaption.color=cloud?C(250,120,128):ConsoleAmber;
        }

        private void BuildCommanderDeck(RectTransform hero,WardrobeChoice choice,float w,float y)
        {
            var deck=Box(hero,"HeroConsole",0,y,w,206);
            Surface(deck,"hero_base",0,0,w,206);
            bool personal=plugin.AppearanceEnabled && choice?.Character!=null && !choice.Character.selfOnly;
            var name=plugin.AppearanceEnabled?(choice?.Character?.name??"指挥官"):"塔科夫原版";
            var outfit=plugin.AppearanceEnabled?(choice?.Skin?.name??"标准作战素体"):"原生 PMC 装备";
            ConsoleText(deck,"HeroName",plugin.AppearanceEnabled ? ExiliumLanguage.Term("doll/"+choice?.Character?.id,name) : name,10,5,235,29,23,Color.white);
            ConsoleText(deck,"HeroSkin",plugin.AppearanceEnabled ? ExiliumLanguage.Clothing(choice?.Character?.id+"/"+choice?.Skin?.id,outfit) : outfit,11,31,151,19,12,ConsoleSoft,TextAnchor.MiddleLeft,false);
            var rules=Box(deck,"RulesLink",166,28,88,24);
            Mark(rules,"info",0,5,14,ConsoleSoft);
            ConsoleText(rules,"Title","铭契规则",18,0,62,24,11,ConsoleSoft);
            ConsoleTap(rules,()=>{PlayUiSfx(ElmoSfx.PickerTick,.55f);EnqueueSystemToast("铭契规则","暂未实装","Demo 版暂未开放铭契与契合系统","muted");});
            ConsoleButton(deck,"SwapDollBtn","switch",265,13,92,31,"swap","更换人形",()=>OpenCharacterPicker(SelfKey),12);

            var scav=Box(deck,"ScavOledBar",0,54,364,42);
            Surface(scav,"scav",0,0,364,42);
            var mode=plugin.Assignments.GetOwnScavMode();
            var pool=plugin.Assignments.GetCustomPool(WardrobeAssignments.OwnScav);
            var own=pool.Length>0?plugin.Catalog.FindPlayable(pool[0]):null;
            bool custom=mode==OwnScavMode.Custom;
            Color state=custom?ConsoleAmber:mode==OwnScavMode.SyncWithPmc?ConsoleTeal:ConsoleSoft;
            string current=custom?(own?.Character?.name??"独立选择"):mode==OwnScavMode.SyncWithPmc?"与 PMC 同步":"塔科夫原版";
            ConsoleText(scav,"Lbl","Scav 伪装策略",23,0,121,41,13,C(215,222,225));
            Image(scav,"Indicator",164,18,5,5,state);
            ConsoleText(scav,"Val",current,177,0,custom?87:138,41,13,state,TextAnchor.MiddleLeft,true,10);
            var cycle=Box(scav,"CycleMode",0,0,custom?265:364,42);
            ConsoleTap(cycle,()=>{PlayUiSfx(ElmoSfx.PickerTick,.72f);CycleOwnScavModeV5(choice,own);});
            if(custom)
            {
                var arrow=Box(scav,"CycleArrow",327,0,37,42);
                ConsoleTap(arrow,()=>CycleOwnScavModeV5(choice,own));
                var pick=Box(scav,"ScavPickBtn",266,6,57,29);
                Image(pick,"Divider",0,4,1,21,BorderBright);
                ConsoleText(pick,"Choose","换人",3,0,51,29,12,ConsoleAmber,TextAnchor.MiddleCenter);
                ConsoleTap(pick,()=>OpenCharacterPicker(WardrobeAssignments.OwnScav));
            }

            ConsoleButton(deck,"指挥官幻化",personal?"hero_half":"hero_finish",0,103,personal?179:364,42,"finish","专武幻化",()=>{PlayUiSfx(ElmoSfx.PickerTick,.55f);EnqueueSystemToast("指挥官专武幻化","暂未实装","Demo 版暂未开放指挥官专武幻化","muted");},15,true,ConsoleAmber);
            if(personal)
                ConsoleButton(deck,"人形专武","hero_half",185,103,179,42,"weapon","人形幻化",()=>OpenSignature(SelfKey,choice),15);
            if(personal)
            {
                ConsoleButton(deck,"HeroLoungeHatch","hero_lounge",0,152,215,54,"hanger","进入休息室",()=>OpenDollHub(SelfKey,choice,DollHubTab.Outfit,RefitScreen.L1_Friendly),17);
                ConsoleButton(deck,"HeroPackHatch","hero_bag",221,152,143,54,"pack","携行包",()=>{PlayUiSfx(ElmoSfx.PickerTick,.55f);EnqueueSystemToast("整备室携行包","暂未实装","战局内近身按 F 可正常使用战局背包","muted");},16);
            }
            else
            {
                var hatch=Box(deck,"HeroLoungeHatch",0,152,w,54);
                V5Sliced(hatch,"HatchPlate",0,0,w,54,"cnc_lounge_swipe_hatch",new Vector4(56,48,168,48),Color.white,true,ppu:280f);
                Mark(hatch,"hanger",22,14,26,ConsoleBlack);
                ConsoleText(hatch,"Title","进入休息室",58,0,132,54,17,ConsoleBlack);
                ConsoleText(hatch,"Sub","衣装   /   档案",176,0,116,54,12,C(82,72,60),TextAnchor.MiddleRight);
                ConsoleTap(hatch,()=>{if(choice!=null)OpenDollHub(SelfKey,choice,DollHubTab.Outfit,RefitScreen.L1_Friendly);},choice!=null);
            }
        }
        private void BuildAppearanceShelf(RectTransform deck,WardrobeChoice choice,string slot)
        {
            var book=plugin.Signatures;
            var doll=book?.Find(choice.Character.id);
            var applied=doll==null ? null : book.Skin(book.Read(doll).skin);
            var inset=Box(deck,"SignatureAppearance",5,78,168,53);
            Surface(inset,"bay_finish",0,0,168,53);
            // Reflect only the saved appearance, never the transient preview.
            if(DrawFinishArt(inset,"CurrentFinish",applied,4,4,51,40))
            {
                var grade=applied.rank==5 ? C(255,193,89) : applied.rank==4 ? C(198,164,249) : C(117,219,228);
                Image(inset,"Grade",3,47,42,2,grade);
            }
            else Mark(inset,"weapon",13,10,35,ConsoleBlack);
            Mark(inset,"finish",145,6,18,ConsoleTeal);
            ConsoleText(inset,"Action",ExiliumLanguage.Choice("专武幻化","Skins"),68,4,72,23,14,Color.white,TextAnchor.MiddleLeft);
            ConsoleText(inset,"FinishName",applied==null?"查看外观":CommanderTitle(applied),63,26,88,21,12,C(175,205,209),TextAnchor.MiddleLeft,false,10);
            var button=HitButton(inset);
            var light=Image(inset,"Hover",54,50,110,1.6f,Color.clear);
            var hover=inset.gameObject.AddComponent<Gfl2HoverCallbacks>();
            hover.OnEnter=()=>{ if(light)light.color=ConsoleTeal; };
            hover.OnExit=()=>{ if(light)light.color=Color.clear; };
            button.onClick.AddListener(()=>{
                try { OpenSignature(slot,choice); }
                catch (Exception ex) { Rendering.Plugin.Log?.LogError("[WardrobeUI] OpenSignature failed: " + ex); }
            });
        }

        private void BuildEscortDeck(RectTransform cradle, EscortBayV5Runtime rt,float bayW,float cradleH)
        {
            var choice=rt.Choice;
            var slot=rt.SlotKey;
            var deck=Box(cradle,"BayFootDock",0,cradleH-180,bayW,180);
            Surface(deck,"bay_base",0,0,bayW,180);
            var label=ConsoleText(deck,"DollName",rt.IsAssigned?(choice?.Character?.name??"人形"):"未派遣",6,0,bayW-12,30,17,Color.white,TextAnchor.MiddleCenter);
            AddCrispShadow(label,Color.black);
            if(!rt.IsAssigned || choice?.Character==null)
            {
                ConsoleText(deck,"Hint","选择人形后整备",6,64,bayW-12,28,14,ConsoleSoft,TextAnchor.MiddleCenter);
                ConsoleButton(deck,"ChooseDoll","bay_pick",7,102,164,44,"plus","选择人形",()=>OpenCharacterPicker(slot),15);
                return;
            }
            ConsoleButton(deck,"LoungeEntry","bay_lounge",7,39,80,35,"hanger","休息室",()=>OpenDollHub(slot,choice,DollHubTab.Outfit,RefitScreen.L1_Friendly),13);
            ConsoleButton(deck,"PackEntry","bay_pack",91,39,80,35,"pack","携行包",()=>{PlayUiSfx(ElmoSfx.PickerTick,.55f);EnqueueSystemToast("整备室携行包","暂未实装","战局内近身按 F 可正常使用战局背包","muted");},13);
            BuildAppearanceShelf(deck,choice,slot);
            ConsoleButton(deck,"GrowthEntry","bay_train",7,136,164,39,"grow","人形养成",()=>{PlayUiSfx(ElmoSfx.PickerTick,.55f);EnqueueSystemToast("人形养成","暂未实装","Demo 版暂未开放独立养成与职业技能","muted");},16);
        }
    }
}
