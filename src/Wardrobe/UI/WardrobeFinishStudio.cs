using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using static Gfl2.Destroyer.LockerDraw;

namespace Gfl2.Destroyer
{
    internal sealed class FinishRailScroll : MonoBehaviour, IScrollHandler
    {
        public FinishRailScroll(IntPtr ptr) : base(ptr) { }
        internal Action<int> Flip;
        private float last=-1;
        public void OnScroll(PointerEventData e)
        {
            if(Time.unscaledTime-last<.14f || Mathf.Abs(e.scrollDelta.y)<.01f)return;
            last=Time.unscaledTime;
            Flip?.Invoke(e.scrollDelta.y<0?1:-1);
            e.Use();
        }
    }

    internal sealed partial class WardrobePage
    {
        private const float StudioX=28f,StudioY=125f;
        private const float FinishHeaderCenter=526f,FinishRailCenter=628f,FinishActionCenter=736f;
        private const float FinishCardWidth=156f,FinishCardHeight=112f;
        private int browseFilter;
        private bool studioAutoHome=true;
        private readonly List<SocketWire> studioWires = new List<SocketWire>();
        private sealed class SocketWire
        {
            internal int Slot;
            internal Vector2 Start,Previous;
            internal RectTransform Line,Pin;
        }

        private void BuildSignatureScreen(RectTransform area)
        {
            Surface(area,"armory",0,0,LogicW,StageH);
            Surface(area,"shade",0,0,LogicW,StageH);
            var show=Box(area,"Studio",StudioX,StudioY,1152,360);
            show.gameObject.AddComponent<RectMask2D>();
            var raw=Box(show,"InteractiveWeapon",0,0,1152,360).gameObject.AddComponent<RawImage>();
            raw.raycastTarget=true;
            try
            {
                signatureViewer=new SignatureViewer(raw){AutoHome=studioAutoHome};
            }
            catch (Exception ex)
            {
                Rendering.Plugin.Log?.LogError("[SignatureStudio] Failed to create SignatureViewer: " + ex);
                signatureViewer = null;
            }
            // rail.png is 2x art. Its two horizontal rules sit at logical y=76 and 226.
            // Keep their spacing and extend only the clamped, solid bottom edge to the foot of the stage.
            const float railTop=FinishRailCenter-152f;
            const float railHeight=StageH-railTop,uvHeight=railHeight/305f;
            var rail=Surface(area,"rail",0,railTop,LogicW,railHeight);
            if(rail)rail.uvRect=new Rect(0,1f-uvHeight,1,uvHeight);
            signatureControls=Box(area,"SignatureControls",0,0,LogicW,StageH);
            RefreshSignaturePreview(true);
            DrawSignatureControls();
        }

        private void TickStudioWires()
        {
            if(signatureViewer==null)return;
            foreach(var wire in studioWires)
            {
                if(!wire.Line || !wire.Pin)continue;
                bool found=signatureViewer.ProjectSlot(wire.Slot,out var loc);
                if(wire.Line.gameObject.activeSelf!=found)
                {
                    wire.Line.gameObject.SetActive(found);
                    wire.Pin.gameObject.SetActive(found);
                }
                if(!found)continue;
                Vector2 pin=new Vector2(StudioX+loc.x,-StudioY-loc.y);
                if((wire.Previous-pin).sqrMagnitude<.025f)continue;
                wire.Previous=pin;
                var offset=pin-wire.Start;
                wire.Line.sizeDelta=new Vector2(offset.magnitude,wire.Line.sizeDelta.y);
                wire.Line.localRotation=Quaternion.Euler(0,0,Mathf.Atan2(offset.y,offset.x)*Mathf.Rad2Deg);
                wire.Pin.anchoredPosition=pin;
            }
        }
        private void SocketLeader(RectTransform root,int slot,float x,float y,bool selected)
        {
            var ink=selected ? C(255,159,68,210):C(174,223,226,119);
            var line=Image(root,"Wire_"+slot,x,y,1,selected?1.5f:1,ink).rectTransform;
            line.pivot=new Vector2(0,.5f);
            var mark=Image(root,"SocketMark_"+slot,0,0,6,6,ink).rectTransform;
            mark.pivot=Vector2.one*.5f;
            mark.localRotation=Quaternion.Euler(0,0,45);
            studioWires.Add(new SocketWire{Slot=slot,Start=line.anchoredPosition,Line=line,Pin=mark});
        }

        private string CommanderImpact()
        {
            if(commanderPlan==null)return "";
            int paused=!commanderPlan.enabled?commanderTypes.Count(n=>n!=commanderType && commanderPlan.For(n).enabled):0;
            return paused==0?"仅改变本机同类武器的外观":ExiliumLanguage.Choice("应用时也将恢复另 "+paused+" 类已暂停的幻化","Also resumes "+paused+" paused classes.");
        }
        private void SaveCommanderSwitch(bool whole)
        {
            if(!IsCommanderSignature || SignatureDirty)return;
            var prior=commanderSaved;
            var type=commanderType;
            bool resume=whole && !prior.enabled;
            string title=whole?(resume?"恢复指挥官幻化":"暂停全部幻化"):CategoryName(type)+ExiliumLanguage.Choice("恢复原枪"," · Restore original");
            AskOnDesk(title,whole?(resume?"恢复之前启用的武器类别，保留各自搭配。":"所有类别将显示原枪，已选的外观和配件会保留。"):
                "该类别将显示塔科夫原枪。其他类别不受影响，当前搭配会保留。",resume?"恢复幻化":whole?"暂停全部":"恢复原枪",()=>{
                if(!IsCommanderSignature || prior!=commanderSaved || type!=commanderType)return;
                var next=prior.Copy();
                if(whole)next.enabled=resume;
                else next.For(type).enabled=false;
                try
                {
                    commanderStore.Save(next);
                    commanderSaved=next;
                    commanderPlan=next.Copy();
                    plugin.RefreshCommanderAppearance();
                    SetCommanderCategory(type);
                    EnqueueSystemToast("指挥官幻化",title,CommanderSummary(),"ok");
                }
                catch(Exception e){Rendering.Plugin.Log?.LogWarning("Refit switch: "+e);Notify("切换失败，请检查本地配置。");}
            });
        }

        private void SwitchStudioCategory(int type)
        {
            if(type==commanderType)return;
            GuardLeaveCurrentScreen(()=>{
                // Discard only the previous category's unsaved preview when navigating.
                commanderPlan=commanderSaved.Copy();
                commanderPreviewErrors.Clear();
                SetCommanderCategory(type);
                RenderActiveModals();
            });
        }

        private void SelectSocket(SignatureBook.Socket slot)
        {
            signatureSlot=slot;
            commanderPickBase=false;
            browseFilter=0;
            commanderQuery="";
            FocusSelectedFinish();
            DrawSignatureControls();
        }

        private void ResetStudio(bool undo)
        {
            if(IsCommanderSignature)
            {
                if(undo){commanderPlan=commanderSaved.Copy();commanderPreviewErrors.Clear();}
                else CommanderEntry.look=new SignatureBook.Look{skin=CommanderEntry.baseSkin};
                SetCommanderCategory(commanderType);
            }
            else
            {
                signatureLook=undo?signatureSaved.Copy():new SignatureBook.Look {skin=signatureDoll.skinId};
                signatureSlot=null; commanderQuery="";browseFilter=0;
                FocusSelectedFinish(); RefreshSignaturePreview(true); DrawSignatureControls();
            }
        }

        private void DrawSignatureControls()
        {
            if(!signatureControls)return;
            var root=signatureControls;
            Clear(root);
            studioWires.Clear();
            var book=plugin.Signatures;
            var skin=book.Skin(signatureLook.skin);
            bool commander=IsCommanderSignature;
            bool applied=!commander || (commanderSaved.enabled && commanderSaved.For(commanderType).enabled);
            bool dirty=SignatureDirty;
            bool isPart=signatureSlot!=null;
            string person=commander?ExiliumLanguage.Display("指挥官"):ExiliumLanguage.Term("doll/"+signatureDoll.id, signatureDoll.name);
            int type=commander?commanderType:signatureDoll.type;
            string group=CategoryName(type);
            var basis=book.Skin(commander?CommanderEntry.baseSkin:signatureDoll.skinId)??skin;
            string titleSkin=CommanderTitle(basis);
            var showSlot=signatureSlots;
            var supported=showSlot.Where(s=>SignatureVisual.Supports(skin.model,s.slot,null)).ToArray();
            if(isPart && !supported.Contains(signatureSlot)){signatureSlot=null;isPart=false;signaturePage=0;}

            Image(root,"TitleRule",30,71,1148,1,C(131,170,172,110));
            var badge=Box(root,"ModelBadge",30,14,84,50);
            Surface(badge,"finish_badge",0,0,84,50);
            Image(badge,"Rarity",6,45,72,2,basis.rank>=5?C(249,182,51):basis.rank==4?C(194,147,240):C(123,187,218));
            DrawFinishArt(badge,"ModelSymbol",basis,5,5,74,37);
            ConsoleText(root,"Type",person+"   /   "+group+ExiliumLanguage.Choice("幻化    ·    专武原型"," Skin    ·    Base Weapon"),127,8,452,23,13,ConsoleSoft);
            signatureTitle=ConsoleText(root,"WeaponTitle",titleSkin,126,29,460,36,25,Color.white);
            string state=!signaturePreviewReady?"预览不可用":dirty?"正在预览":!applied?"正在使用原枪":commander?"本类已启用":"已应用";
            float statusWidth=!commander && IsEscortPreview ? 578f : 240f;
            ConsoleText(root,"AppliedState",state,600,13,statusWidth,23,15,dirty?ConsoleAmber:applied?ConsoleTeal:ConsoleSoft,TextAnchor.MiddleRight);
            if(commander)
            {
                ConsoleText(root,"Scope",ExiliumLanguage.Choice("指挥官第一人称  /  ","First person  /  ")+ExiliumLanguage.Display(CommanderSummary()),510,36,330,23,12,ConsoleSoft,TextAnchor.MiddleRight,false);
                bool any=commanderTypes.Any(i=>commanderSaved.For(i).enabled);
                if(!any)
                    ConsoleText(root,"Tip","选中款式后，点击下方「应用并启用」",856,14,319,46,14,ConsoleTeal,TextAnchor.MiddleRight);
                else
                {
                    if(applied)ConsoleButton(root,"CommanderEnabled","secondary",865,17,148,40,"resetlook","本类用原枪",()=>SaveCommanderSwitch(false),13,!dirty);
                    ConsoleButton(root,"CommanderMaster","secondary",1029,17,148,40,null,commanderSaved.enabled?"暂停全部":"恢复全部",()=>SaveCommanderSwitch(true),13,!dirty);
                }
                for(int i=0;i<commanderTypes.Length;i++)
                {
                    int t=commanderTypes[i];
                    bool now=t==commanderType;
                    float step=1148f/commanderTypes.Length;
                    var tab=ConsoleButton(root,"Category_"+t,now?"class_on":"class",30+step*i,80,step-6,38,null,CategoryName(t),()=>SwitchStudioCategory(t),14);
                    if(commanderSaved.For(t).enabled)Image(tab,"Equipped",13,16,6,6,commanderSaved.enabled?C(39,189,164):C(165,156,121));
                }
            }
            else
            {
                ConsoleText(root,"Scope",ExiliumLanguage.Choice("仅调整 "+person+" 的专武外观","Weapon appearance for "+person+" only"),IsEscortPreview?600:495,36,IsEscortPreview?statusWidth:345,25,13,ConsoleSoft,TextAnchor.MiddleRight,false);
                if(!IsEscortPreview)
                    ConsoleText(root,"NativeSlot","主战席维持实际持械",866,14,311,46,16,ConsoleTeal,TextAnchor.MiddleRight);
                if(loungeChoice!=null)RawIcon(root,"OwnerAvatar",HeadTexture(loungeChoice.Character,loungeChoice.Skin),32,80,38,38,Color.white);
                ConsoleText(root,"Doll",person,80,79,240,40,18,ConsolePale);
                ConsoleText(root,"Note",IsEscortPreview?"左侧同步试穿，应用后随人形保存":"仅预览该人形的专武外观",346,80,830,38,14,ConsoleSoft,TextAnchor.MiddleRight,false);
            }

            if(isPart)
            {
                var leaders=Box(root,"Connectors",0,0,LogicW,StageH);
                foreach(var s in supported)
                {
                    var slot=s;
                    bool chosen=slot==signatureSlot;
                    bool top=slot.slot==2 || slot.slot==4;
                    float px=slot.slot==1?74:slot.slot==2?718:slot.slot==3?837:237;
                    float py=top?133:432;
                    var tag=Box(root,"Socket_"+slot.slot,px,py,242,40);
                    Surface(tag,chosen?"tag_on":"tag",0,0,242,40);
                    string glyph=slot.name.Contains("刀")?"blade":slot.name.Contains("脚架")?"legs":slot.slot==1?"muzzle":slot.slot==2?"scope":slot.slot==3?"grip":"under";
                    Mark(tag,glyph,7,7,26,chosen?ConsoleAmber:ConsolePale);
                    var v=signatureLook.At(slot.slot);
                    var part=book.Part(v);
                    string note=part!=null?CommanderTitle(part):(v<0?"隐藏":"随武器");
                    ConsoleText(tag,"Group",SocketTitle(slot,true)+"   "+ExiliumLanguage.Display(note),47,0,163,40,13,chosen?ConsoleAmber:ConsolePale);
                    ConsoleTap(tag,()=>SelectSocket(slot));
                    SocketLeader(leaders,slot.slot,px+121,top?py+40:py,chosen);
                }
                TickStudioWires();
            }
            signatureHint=ConsoleText(root,"Guide",signaturePreviewReady?"拖动旋转    /    滚轮缩放":"外观加载失败，请重新选择",31,472,370,30,13,signaturePreviewReady?ConsoleSoft:ConsoleAmber,TextAnchor.MiddleLeft,false);
            if(!signaturePreviewReady)
                ConsoleText(root,"FailedPreview","未能读取模型，请切换外观或撤销",244,261,720,58,22,ConsolePale,TextAnchor.MiddleCenter);
            var auto=Box(root,"AutoHome",837,474,196,28);
            Mark(auto,"rotate",3,3,21,studioAutoHome?ConsoleTeal:ConsoleSoft);
            ConsoleText(auto,"AutoText",studioAutoHome?"自动归位   开":"自动归位   关",31,0,157,28,14,studioAutoHome?ConsoleTeal:ConsoleSoft);
            ConsoleTap(auto,()=>{ studioAutoHome=!studioAutoHome;if(signatureViewer!=null)signatureViewer.AutoHome=studioAutoHome; DrawSignatureControls();});
            var reset=Box(root,"ResetView",1049,474,127,28);
            Mark(reset,"reset",4,4,19,ConsolePale);
            ConsoleText(reset,"Label","视角复位",30,0,97,28,14,ConsolePale);
            ConsoleTap(reset,()=>signatureViewer?.Reset());

            int selected=SelectedSignatureFinish;
            var chosenFinish=isPart?book.Part(selected):skin;
            string activeName=chosenFinish==null?(selected<0?"隐藏配件":"随武器显示"):CommanderTitle(chosenFinish);
            ConsoleText(root,"ChoiceName",(isPart?SocketTitle(signatureSlot):ExiliumLanguage.Display("武器涂装"))+"   /   "+ExiliumLanguage.Display(activeName),32,FinishHeaderCenter-18,isPart?545:822,36,20,ConsolePale);
            if(isPart)
            {
                ConsoleButton(root,"Inherit",selected==0?"sub_active":"sub",589,FinishHeaderCenter-18.5f,118,37,null,"随武器显示",()=>ChooseSignatureFinish(0),13);
                ConsoleButton(root,"Hide",selected<0?"sub_active":"sub",713,FinishHeaderCenter-18.5f,118,37,null,"隐藏配件",()=>ChooseSignatureFinish(-1),13);
            }
            ConsoleButton(root,"WeaponTab",isPart?"class":"class_on",875,FinishHeaderCenter-19.5f,146,39,"weapon","武器涂装",()=>SelectSocket(null),14);
            ConsoleButton(root,"PartsTab",isPart?"class_on":"class",1030,FinishHeaderCenter-19.5f,146,39,"scope",supported.Length==0?"无配件位":"配件涂装",()=>{
                if(!isPart && supported.Length>0) SelectSocket(supported[0]);
            },14,supported.Length>0);

            commanderGrid=Box(root,"CatalogResults",0,0,LogicW,StageH);
            // The parts catalog has no weapon filters. Use their space for the search field.
            float searchWidth=isPart?432f:214f;
            InputField input=null;
            RectTransform clear=null;
            input=Input(root,"按名称查找",32,FinishActionCenter-20,searchWidth,40,commanderQuery,true,q=>{
                commanderQuery=q;
                signaturePage=0;
                if(clear)clear.gameObject.SetActive(!string.IsNullOrEmpty(q));
                // onValueChanged runs before InputField updates its placeholder.
                // Settle the label before measuring titles can rebuild the font atlas.
                if(input) input.ForceLabelUpdate();
                RefreshSignaturePage();
            });
            input.placeholder.color=ConsoleSoft;
            clear=Box(root,"清空",32+searchWidth-30,FinishActionCenter-15,30,30);
            Mark(clear,"close",6,6,18,ConsoleSoft);
            ConsoleTap(clear,()=>{if(input)input.text="";});
            clear.gameObject.SetActive(!string.IsNullOrEmpty(commanderQuery));
            if(!isPart)
            {
                // Keep every filter visible; a selection changes only the list, never a stored look.
                string[] names={"全部","原型","涂装"};
                for(int i=0;i<names.Length;i++)
                {
                    int filter=i;
                    ConsoleButton(root,"Filter_"+filter,browseFilter==filter?"sub_active":"sub",
                        258+i*70,FinishActionCenter-20,66,40,null,names[i],()=>{
                            browseFilter=filter;
                            commanderPickBase=commander && browseFilter==1;
                            FocusSelectedFinish();
                            DrawSignatureControls();
                        },13);
                }
            }
            ConsoleButton(root,"ResetLook","secondary",654,FinishActionCenter-20,148,40,"resetlook",commander?"还原原型":"恢复默认",()=>ResetStudio(false),13);
            ConsoleButton(root,"Undo","secondary",813,FinishActionCenter-20,148,40,"back","撤销试用",()=>ResetStudio(true),13,dirty||!signaturePreviewReady);
            bool canApply=signaturePreviewReady && (dirty||!applied);
            string apply=canApply?(commander?(commanderSaved.enabled?ExiliumLanguage.Choice("应用到","Apply to ")+group:commanderTypes.Any(i=>i!=commanderType&&commanderSaved.For(i).enabled)?"应用并恢复全部":"应用并启用"):ExiliumLanguage.Choice("应用到","Apply to ")+person):signaturePreviewReady?"已应用":"不可应用";
            ConsoleButton(root,"ApplyFinish",canApply?"dispatch":signaturePreviewReady?"saved":"inactive",980,FinishActionCenter-24,196,48,"check",apply,()=>{
                if(SaveSignature())DrawSignatureControls();
            },16,canApply);
            var last=commander?commanderSaved.For(commanderType).look:signatureSaved;
            var oldSkin=book.Skin(last.skin);
            string appliedName=applied?CommanderTitle(oldSkin):ExiliumLanguage.Display("塔科夫原枪");
            if(isPart && applied)
            {
                var v=last.At(signatureSlot.slot);
                var prev=book.Part(v);
                appliedName+= "    /    "+SocketTitle(signatureSlot,true)+" · "+(prev==null?ExiliumLanguage.Display(v<0?"隐藏":"随武器"):CommanderTitle(prev));
            }
            ConsoleText(root,"Current",ExiliumLanguage.Choice("当前使用  /  ","Equipped  /  ")+appliedName,32,FinishActionCenter+29,680,26,14,ConsoleTeal,TextAnchor.MiddleLeft,false);
            string tip=commander?CommanderImpact():"仅改变外观，不影响出击配装与战斗属性";
            ConsoleText(root,"ApplyScope",tip,730,FinishActionCenter+29,446,26,13,ConsoleSoft,TextAnchor.MiddleRight,false);
            RefreshSignaturePage();
        }


        private void RefreshSignaturePage()
        {
            if(!commanderGrid)return;
            Clear(commanderGrid);
            var items=SignatureOptions();
            int pages=Math.Max(1,(items.Length+FinishesPerPage-1)/FinishesPerPage);
            signaturePage=Mathf.Clamp(signaturePage,0,pages-1);
            int selected=SelectedSignatureFinish;
            bool enabled=!IsCommanderSignature || (commanderSaved.enabled && commanderSaved.For(commanderType).enabled);
            var saved=IsCommanderSignature?commanderSaved.For(commanderType).look:signatureSaved;
            int equipped=saved.At(signatureSlot?.slot??0);
            int home=IsCommanderSignature?CommanderEntry.baseSkin:signatureDoll.skinId;
            const float pitch=FinishCardWidth+8f;
            const float rowWidth=(FinishesPerPage-1)*pitch+FinishCardWidth;
            const float side=(LogicW-rowWidth)*.5f;
            const float top=FinishRailCenter-FinishCardHeight*.5f;
            var row=Box(commanderGrid,"FinishRail",side,top,rowWidth,FinishCardHeight);
            var scroll=row.gameObject.AddComponent<FinishRailScroll>();
            void Flip(int step)
            {
                int next=Mathf.Clamp(signaturePage+step,0,pages-1);
                if(next==signaturePage)return;
                signaturePage=next;RefreshSignaturePage();
            }
            scroll.Flip=Flip;
            if(items.Length==0)
            {
                ConsoleText(row,"Empty",string.IsNullOrWhiteSpace(commanderQuery)?"暂无可选涂装，请切换筛选类别":"没有符合的款式，请清空或更换关键词",0,0,rowWidth,FinishCardHeight,18,ConsoleSoft,TextAnchor.MiddleCenter);
            }
            for(int i=0;i<FinishesPerPage;i++)
            {
                int index=signaturePage*FinishesPerPage+i;
                if(index>=items.Length)break;
                var item=items[index];
                bool ready=plugin.Signatures.Installed(item);
                bool chosen=item.id==selected;
                var cell=Box(row,"Finish_"+item.id,i*pitch,0,FinishCardWidth,FinishCardHeight);
                Surface(cell,chosen?"swatch_selected":"swatch_plain",0,0,FinishCardWidth,FinishCardHeight);
                // Keep the active check, status and title outside every thumbnail's artwork.
                DrawFinishArt(cell,"Art",item,7,23,142,54);
                Color rank=item.rank>=5?C(249,182,51):item.rank==4?C(194,147,240):C(123,187,218);
                Image(cell,"Grade",6,104,144,3,rank);
                ConsoleText(cell,"Name",CommanderTitle(item),7,78,142,24,13,chosen?ConsoleAmber:ConsolePale,TextAnchor.MiddleCenter,true,10);
                string flag=!ready?"缺少资源":enabled && item.id==equipped?"使用中":signatureSlot==null && item.id==home?(IsCommanderSignature?"原型":"默认"):"";
                if(flag!="")
                {
                    float tagWidth=ready?56:94;
                    Image(cell,"Tag",5,4,tagWidth,17,C(9,22,28,234));
                    ConsoleText(cell,"State",flag,5,4,tagWidth,17,11,flag=="使用中"?ConsoleTeal:ConsoleSoft,TextAnchor.MiddleCenter);
                }
                ConsoleTap(cell,()=>ChooseSignatureFinish(item.id),ready);
            }
            for(int i=0;i<2;i++)
            {
                bool back=i==0;
                var turn=Box(commanderGrid,back?"上一页":"下一页",back?0:LogicW-side,top,side,FinishCardHeight);
                Mark(turn,back?"prev":"next",(side-24)*.5f,(FinishCardHeight-24)*.5f,24,ConsolePale);
                ConsoleTap(turn,()=>Flip(back?-1:1),back?signaturePage>0:signaturePage+1<pages);
            }
            ConsoleText(commanderGrid,"Page",(signaturePage+1)+"  /  "+pages+ExiliumLanguage.Choice("     共 "+items.Length+" 款","     "+items.Length+" total"),473,FinishActionCenter-20,173,40,13,ConsoleSoft,TextAnchor.MiddleCenter);
            PruneImages();
        }
    }
}
