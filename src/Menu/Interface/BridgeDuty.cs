using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using DutyChoice=Gfl2.MainMenu.BridgeSceneStage.CharacterOptionItem;

namespace Gfl2.MainMenu
{
    internal sealed partial class SchemeADeckHud
    {
        // One member per identity, one image per current outfit. Squad order,
        // insignia and translations are the installed wardrobe's own assets.
        private sealed class DutyTeam
        {
            public string key="",name="",shortName="",logo="",en="";
            public bool selfOnlySquad=false;
            [JsonIgnore] internal Button Tab;
            [JsonIgnore] internal Image Surface;
            [JsonIgnore] internal TextMeshProUGUI Title;
            [JsonIgnore] internal TextMeshProUGUI Count;
            [JsonIgnore] internal readonly List<DutyChoice> Members=new List<DutyChoice>();
        }
        private sealed class Membership {public string squad="";}
        private sealed class DutyMeta
        {
            public DutyTeam[] squads=Array.Empty<DutyTeam>();
            public Dictionary<string,Membership> characters=new Dictionary<string,Membership>();
        }
        private sealed class DutyTile
        {
            internal DutyChoice Choice;
            internal RectTransform Root;
            internal RawImage Portrait;
            internal CanvasGroup Visibility;
            internal bool Resolved;
            internal float Elapsed;
            internal Image Rim,Back;
            internal TextMeshProUGUI Text;
        }
        private readonly List<DutyTeam> _teams=new List<DutyTeam>();
        private readonly List<DutyTile> _tiles=new List<DutyTile>();
        private readonly List<DutyChoice> _dutyOptions=new List<DutyChoice>();
        private readonly Dictionary<string,Texture2D> _dutyArt=new Dictionary<string,Texture2D>(StringComparer.Ordinal);
        private RectTransform _dutyPanel,_dutyTeams,_dutyThumb;
        private TextMeshProUGUI _dutyName,_dutyGroup,_dutyScope,_dutyCount,_dutyFollowText;
        private RawImage _dutyCrest,_scopeInsignia;
        private GameObject _teamSeal;
        private TextMeshProUGUI _unitCallsign;
        private float _gridRowStep;
        private Image _dutyFollow;
        private Button _dutyApply;
        private ScrollRect _dutyScroll;
        private Vector2 _dutySize;
        private string _dutyKey;
        private int _preloadCursor;
        private bool _revealing;
        private const float CrewW=1128,CrewH=954,GridH=676,StepY=169,StepX=160.5f;
        private const int DutyColumns=5;

        private Texture2D DutyTexture(string relative)
        {
            var basePath=BridgeOutfits.ArtFolder;
            if(string.IsNullOrEmpty(relative)||string.IsNullOrEmpty(basePath))return null;
            if(_dutyArt.TryGetValue(relative,out var cache))return cache;
            Texture2D tex=null;
            try{
                var file=Path.GetFullPath(Path.Combine(basePath,relative+".png"));
                if(!file.StartsWith(Path.GetFullPath(basePath)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase) ||
                   !File.Exists(file)){_dutyArt[relative]=null;return null;}
                tex=new Texture2D(2,2,TextureFormat.RGBA32,true);
                if(!ImageConversion.LoadImage(tex,File.ReadAllBytes(file),true))throw new InvalidDataException("Invalid portrait");
                tex.name="Bridge.Duty."+relative;
                tex.wrapMode=TextureWrapMode.Clamp;tex.filterMode=FilterMode.Trilinear;
            }catch(Exception e){
                if(tex)Destroy(tex);tex=null;
                Plugin.Log?.LogWarning("[Bridge] Roster image "+relative+" "+e.Message);
            }
            _dutyArt[relative]=tex;return tex;
        }
        private void ReleaseDutyBusts()
        {
            // Retain small insignia and the four in-use dispatch portraits.
            if(_dutyArt.Count<28)return;
            var keep=new HashSet<Texture2D>();
            if(_operatorBust && _operatorBust.texture!=null){var duty=_operatorBust.texture.TryCast<Texture2D>();if(duty!=null)keep.Add(duty);}
            foreach(var r in _teamFaces)if(r && r.texture!=null){var tex=r.texture.TryCast<Texture2D>();if(tex!=null)keep.Add(tex);}
            foreach(var card in _tiles){
                if(card.Portrait && card.Portrait.texture!=null){
                    var t=card.Portrait.texture.TryCast<Texture2D>();
                    if(t!=null && !keep.Contains(t)){
                        card.Portrait.texture=null;card.Portrait.enabled=false;card.Resolved=false;
                    }
                }
            }
            var remove=new List<string>();
            foreach(var item in _dutyArt){
                if(!item.Key.StartsWith("Cards/",StringComparison.Ordinal)||keep.Contains(item.Value))continue;
                if(item.Value)Destroy(item.Value);
                remove.Add(item.Key);
            }
            foreach(var key in remove)_dutyArt.Remove(key);
        }
        private void ReleaseDutyTextures(){
            foreach(var texture in _dutyArt.Values)if(texture)Destroy(texture);
            _dutyArt.Clear();
        }

        private RawImage DutyArt(Transform parent,string name,string file,float x,float y,float w,float h)
        {
            var art=Box(ChartRoot(name,parent),x,y,w,h).gameObject.AddComponent<RawImage>();
            art.texture=DutyTexture(file);
            art.enabled=art.texture;art.raycastTarget=false;
            return art;
        }

        private Button PlateButton(Transform parent,string key,string plate,string label,float x,float y,float w,float h,Action click)
        {
            var go=CreateSpriteImage(key,parent,Master(plate),false);
            var img=go.GetComponent<Image>();
            Box(img.rectTransform,x,y,w,h);
            var action=ActionButton(go,img,click);
            if(!string.IsNullOrEmpty(label)){
                float left=plate=="follow"?40:0;
                float end=plate=="confirm"?48:0;
                var t=Ink(go.transform,"Text",label,left,0,w-left-end,h,18,CloudInk,TextAlignmentOptions.Center,true);
                if(plate=="follow")_dutyFollowText=t;
            }
            var fx=go.AddComponent<OpticalButton>();
            // The amber cap and both cut corners are part of the hit plate.
            var lit=plate=="confirm"?Art(go.transform,"confirm_hot",0,0,w,h):
                Art(go.transform,"tabhot",4,3,w-8,h-6);
            lit.rectTransform.SetSiblingIndex(0);
            if(plate=="exit")lit.enabled=false;
            fx.Init(action,lit,null,null);
            return action;
        }
        private void BuildAdjutantModal(Transform parent)
        {
            _adjutantModal=CreatePanel("AdjutantPickerModal",parent,new Color(.006f,.016f,.023f,.015f));
            var screen=_adjutantModal.GetComponent<RectTransform>();
            StretchFull(screen);
            var wash=CreateSpriteImage("PreviewShade",screen,Master("veil"),false).GetComponent<Image>();
            StretchFull(wash.rectTransform);
            wash.rectTransform.anchorMax=new Vector2(.765f,1);
            wash.raycastTarget=false;
            var p=_dutyPanel=Box(ChartRoot("Bridge.Duty",screen),0,0,CrewW,CrewH);
            Art(p,"crew",0,0,CrewW,CrewH);
            Ink(p,"Title","舰桥",34,35,207,56,34,CloudInk,TextAlignmentOptions.MidlineLeft,true);
            var follow=PlateButton(p,"Duty_Follow","follow","跟随主战",824,37,192,51,()=>PreviewDuty(BridgeSceneStage.FollowPmcKey));
            _dutyFollow=follow.GetComponent<Image>();
            PlateButton(p,"Pill_CloseAdjModal","exit","",1030,35,60,56,()=>CloseDuty(false));
            _dutyTeams=Box(ChartRoot("Duty.Squads",p),26,119,241,733);
            _dutyScope=Ink(p,"Group","",299,125,560,39,22,CloudInk,TextAlignmentOptions.MidlineLeft,true);
            _dutyCount=Ink(p,"Count","",877,125,206,39,16.4f,LightInk,TextAlignmentOptions.MidlineRight);
            var stamp=Box(ChartRoot("SquadSeal",p),606,582,480,228);
            _teamSeal=stamp.gameObject;
            Art(stamp,"crest_dial",0,0,480,228,new Color(1f,1f,1f,.50f));
            _scopeInsignia=DutyArt(stamp,"UnitMark",null,260,53,163,163);
            _scopeInsignia.color=new Color(.73f,.933f,.99f,.115f);
            _unitCallsign=Ink(stamp,"Callsign","",0,158,224,28,16,new Color(.68f,.871f,.95f,.38f),TextAlignmentOptions.MidlineRight);
            _unitCallsign.characterSpacing=3.4f;
            var viewport=Box(ChartRoot("PortraitViewport",p),294,167,800,GridH);
            var field=viewport.gameObject.AddComponent<Image>();field.color=Color.clear;
            viewport.gameObject.AddComponent<RectMask2D>();
            _adjutantListContainer=Box(ChartRoot("DollPortraits",viewport),0,0,800,GridH);
            _dutyScroll=viewport.gameObject.AddComponent<ScrollRect>();
            _dutyScroll.horizontal=false;_dutyScroll.vertical=true;_dutyScroll.inertia=true;
            _dutyScroll.decelerationRate=.105f;_dutyScroll.scrollSensitivity=86;
            _dutyScroll.movementType=ScrollRect.MovementType.Clamped;
            _dutyScroll.viewport=viewport;_dutyScroll.content=_adjutantListContainer;
            _dutyScroll.onValueChanged.AddListener((UnityEngine.Events.UnityAction<Vector2>)(_=>UpdateDutyScroll()));
            Surface("Track",p,BridgeChartGraphic.Form.Rule,1100,168,2,GridH,new Color(.36f,.57f,.63f,.28f));
            _dutyThumb=Surface("Visible",p,BridgeChartGraphic.Form.Rule,1099,168,4,148,LightInk).rectTransform;
            var rail=CreatePanel("RosterScroller",p,Color.clear);
            Box(rail.GetComponent<RectTransform>(),1092,168,18,GridH);
            rail.AddComponent<DutyScrollHandle>().Initialize(_dutyScroll);
            BuildDutySearch(p);
            _dutyCrest=DutyArt(p,"DutyCrest",null,42,872,57,57);
            _dutyName=Ink(p,"DollName","",116,867,403,37,24.5f,CloudInk,TextAlignmentOptions.MidlineLeft,true);
            _dutyGroup=Ink(p,"DollSquad","",117,904,394,23,15.5f,EtchedInk);
            PlateButton(p,"Duty_Cancel","cancel","取消",706,873,143,55,()=>CloseDuty(false));
            _dutyApply=PlateButton(p,"Duty_Confirm","confirm","确认",861,873,230,55,()=>CloseDuty(true));
            _adjutantModal.SetActive(false);
        }

        private void SizeDuty()
        {
            var size=_hudRoot.rect.size;
            if(size.x<1||size.y<1||size==_dutySize)return;
            _dutySize=size;
            float s=Mathf.Min(size.y/1060f,size.x*.604f/CrewW);
            _dutyPanel.localScale=Vector3.one*s;
            _dutyPanel.anchoredPosition=new Vector2(size.x*.02f,-(size.y-CrewH*s)*.5f);
        }

        private void BuildDutyRoster()
        {
            var unsorted=_stage.GetAvailableAdjutantOptions();
            // Reuse portrait controls until an outfit or the roster changes.
            if(_teams.Count>0&&_tiles.Count==unsorted.Count&&unsorted.All(
                x=>_dutyOptions.Exists(old=>old.RoleId==x.RoleId&&old.ChoiceId==x.ChoiceId))){
                SelectTeam(_teams[0]);return;
            }
            foreach(var t in _teams)if(t.Tab){t.Tab.gameObject.SetActive(false);Destroy(t.Tab.gameObject);}
            _teams.Clear();_dutyOptions.Clear();
            var path=Path.Combine(BridgeOutfits.ArtFolder??"","refit-v3-meta.json");
            DutyMeta meta=null;
            try{if(File.Exists(path))meta=Il2CppBridge.DeserializeJson<DutyMeta>(File.ReadAllText(path));}
            catch(Exception e){Plugin.Log?.LogWarning("[Bridge] Squad data unavailable: "+e.Message);}
            var all=new DutyTeam{key="all",name="全部人形",shortName="全部人形",logo="Img_CampLogo_ElmoG"};
            _teams.Add(all);
            foreach(var team in meta?.squads??Array.Empty<DutyTeam>()){
                if(team==null || team.selfOnlySquad || string.IsNullOrEmpty(team.key))continue;
                foreach(var option in unsorted)
                    if(meta.characters!=null && meta.characters.TryGetValue(option.RoleId,out var link) &&
                       link?.squad==team.key && !_dutyOptions.Contains(option))team.Members.Add(option);
                if(team.Members.Count>0){_teams.Add(team);_dutyOptions.AddRange(team.Members);}
            }
            var others=unsorted.Except(_dutyOptions).ToList();
            if(others.Count>0){
                var t=new DutyTeam{key="other",name="其他人形",shortName="其他人形",logo="Img_CampLogo_ElmoG"};
                t.Members.AddRange(others);_teams.Add(t);_dutyOptions.AddRange(others);
            }
            all.Members.AddRange(_dutyOptions);
            float step=Mathf.Min(40.3f,725f/_teams.Count);
            for(int i=0;i<_teams.Count;i++){
                var team=_teams[i];
                var tab=CreateSpriteImage("Squad_"+team.key,_dutyTeams,Master("team"),false);
                var image=tab.GetComponent<Image>();
                team.Surface=image;Box(image.rectTransform,0,i*step,238,step-.7f);
                var btn=team.Tab=tab.AddComponent<Button>();
                btn.targetGraphic=image;btn.navigation=new Navigation{mode=Navigation.Mode.None};
                var col=btn.colors;
                col.highlightedColor=new Color(.65f,1f,1f,1f);col.pressedColor=AmberInk;
                col.fadeDuration=.065f;btn.colors=col;
                btn.onClick.AddListener((UnityEngine.Events.UnityAction)(()=>SelectTeam(team)));
                DutyArt(tab.transform,"Crest","Theme/"+team.logo,12,(step-31)/2,30,30);
                var label=string.IsNullOrEmpty(team.shortName)?team.name:team.shortName;
                team.Title=Ink(tab.transform,"Unit",label,51,0,142,step,16.3f,EtchedInk);
                team.Count=Ink(tab.transform,"Size",team.Members.Count.ToString(),192,0,25,step,15,EtchedInk,TextAlignmentOptions.Center);
            }
            foreach(var card in _tiles)if(card.Root){card.Root.gameObject.SetActive(false);Destroy(card.Root.gameObject);}
            _tiles.Clear();
            foreach(var option in _dutyOptions){
                var owner=GroupOf(option);
                var go=CreateSpriteImage("Adj_"+option.RoleId,_adjutantListContainer,Master("card"),false);
                var tile=new DutyTile{Choice=option,Root=go.GetComponent<RectTransform>(),Back=go.GetComponent<Image>()};
                tile.Visibility=go.AddComponent<CanvasGroup>();
                var b=ActionButton(go,tile.Back,()=>PreviewDuty(option.RoleId));
                var vp=Box(ChartRoot("Portrait",go.transform),7,7,140,116);
                vp.gameObject.AddComponent<RectMask2D>();
                tile.Portrait=DutyArt(vp,"Bust",null,-5,-1,150,150);
                var fx=go.AddComponent<OpticalButton>();
                tile.Rim=Art(go.transform,"cardface",0,0,154,166);
                var glow=Art(go.transform,"portrait_hot",0,0,154,166);
                tile.Text=Ink(go.transform,"Name",option.CharacterName,6,123,142,37,16.6f,CloudInk,TextAlignmentOptions.Center,true);
                var symbol=DutyArt(go.transform,"Squad","Theme/"+owner.logo,11,12,26,26);
                symbol.color=new Color(.86f,.97f,1,.92f);
                fx.Init(b,glow,null,null);
                _tiles.Add(tile);
            }
            SelectTeam(all);
        }

        private DutyTeam GroupOf(DutyChoice person)=>_teams.FirstOrDefault(t=>t.key!="all"&&t.Members.Contains(person))??_teams[0];
        private void SelectTeam(DutyTeam team)
        {
            foreach(var other in _teams){
                bool active=other==team;
                other.Surface.sprite=Master(active?"team_sel":"team");
                other.Title.color=active?CloudInk:EtchedInk;
                other.Title.fontStyle=ExiliumTypography.Style(other.Title.font,active);
            }
            int size=FilterDutyTeam(team);
            int cols=size<=2 || size==4?2:size<=6?3:size<=8?4:DutyColumns;
            float ratio=Mathf.Min(2f,DutyColumns/(float)cols);
            _gridRowStep=StepY*ratio;
            int rows=(size+cols-1)/cols;
            float offsetX=Mathf.Max(0,(800-(Math.Min(size,cols)*StepX-6.5f)*ratio)*.5f);
            float offsetY=rows==1?82:rows==2&&cols>2?32:0;
            _teamSeal.SetActive(size>0 && size<=15 && offsetY+rows*_gridRowStep<GridH-24);
            if(_teamSeal.activeSelf){
                _teamSeal.GetComponent<RectTransform>().anchoredPosition=new Vector2(606,rows==2 && cols==3?-615:-582);
                _scopeInsignia.texture=DutyTexture("Theme/"+team.logo);
                _scopeInsignia.enabled=_scopeInsignia.texture;
                _unitCallsign.text=ExiliumTypography.Clean(team.en);
            }
            _dutyScope.text=ExiliumTypography.Display(team.name);
            _dutyCount.text=size+(size==1?ExiliumLanguage.Choice(" 名人形"," Doll"):ExiliumLanguage.Display(" 名人形"));
            int shown=0;
            foreach(var tile in _tiles){
                bool active=team==_teams[0] || team.Members.Contains(tile.Choice);
                active=active && MatchesDutyQuery(tile.Choice);
                tile.Root.gameObject.SetActive(active);
                if(!active)continue;
                Box(tile.Root,offsetX+shown%cols*StepX*ratio,offsetY+shown/cols*_gridRowStep,154,166);
                tile.Root.localScale=Vector3.one*ratio;
                tile.Elapsed=-(shown%cols)*.008f;
                tile.Visibility.alpha=0;
                tile.Visibility.blocksRaycasts=false;
                tile.Resolved=tile.Portrait.texture;
                shown++;
            }
            _revealing=true;
            _adjutantListContainer.sizeDelta=new Vector2(800,Mathf.Max(GridH,offsetY+rows*_gridRowStep-3));
            _dutyScroll.StopMovement();_adjutantListContainer.anchoredPosition=Vector2.zero;
            UpdateDutyScroll();
            PaintDutySelection();
        }

        private void UpdateDutyScroll(){
            if(!_dutyThumb||!_adjutantListContainer)return;
            float h=_adjutantListContainer.rect.height;
            float excess=h-GridH;
            float range=Mathf.Clamp(GridH*GridH/Mathf.Max(h,GridH),54,GridH);
            _dutyThumb.gameObject.SetActive(excess>.1f);
            _dutyThumb.sizeDelta=new Vector2(4,range);
            _dutyThumb.anchoredPosition=new Vector2(1099,-168-(GridH-range)*Mathf.Clamp01(_adjutantListContainer.anchoredPosition.y/Mathf.Max(1,excess)));
            _preloadCursor=0;
        }

        private void TickDuty(float dt=0){
            if(!DutyOpen)return;
            if(_dutySearch && _dutySearch.isFocused && !string.IsNullOrEmpty(Input.compositionString))
                _dutyCompositionFrame=Time.frameCount;
            SizeDuty();
            int remaining=5;
            float top=_adjutantListContainer.anchoredPosition.y;
            // Load one row at a time. Never show an unpopulated card, even
            // during the first few frames of a cold start. A missing asset
            // still resolves to a usable named button.
            while(_preloadCursor<_tiles.Count){
                var card=_tiles[_preloadCursor++];
                if(!card.Root.gameObject.activeSelf || card.Resolved)continue;
                float y=-card.Root.anchoredPosition.y;
                if(y>top+GridH+_gridRowStep || y+_gridRowStep<top)continue;
                var tex=DutyTexture("Cards/"+card.Choice.CardId)??DutyTexture(card.Choice.CardId)??DutyTexture("Cards/"+card.Choice.RoleId+".base");
                card.Portrait.texture=tex;card.Portrait.enabled=tex;
                card.Resolved=true;_revealing=true;
                if(--remaining==0)break;
            }
            if(!_revealing||dt<=0)return;
            _revealing=false;
            foreach(var card in _tiles){
                if(!card.Resolved || !card.Root.gameObject.activeSelf || card.Elapsed>=.105f)continue;
                var alpha=Mathf.SmoothStep(0,1,(card.Elapsed+=dt)/.105f);
                card.Visibility.alpha=alpha;
                card.Visibility.blocksRaycasts=alpha>.08f;
                if(alpha<1)_revealing=true;
            }
        }

        private void PaintDutySelection(){
            if(_teams.Count==0)return;
            bool sync=_dutyKey==BridgeSceneStage.FollowPmcKey;
            var person=_dutyOptions.FirstOrDefault(o=>o.RoleId==_dutyKey || sync && o.ChoiceId==_stage.CurrentPortraitId);
            if(sync && person==null)person=_dutyOptions.FirstOrDefault(o=>_stage.CurrentPortraitId?.StartsWith(o.RoleId+".",StringComparison.Ordinal)==true);
            foreach(var tile in _tiles){
                bool active=!sync&&tile.Choice==person;
                tile.Back.sprite=Master(active?"card_sel":"card");
                tile.Rim.sprite=Master(active?"cardface_sel":"cardface");
                tile.Text.color=active?AmberInk:CloudInk;
            }
            _dutyFollowText.color=sync?AmberInk:CloudInk;
            _dutyFollow.color=sync?new Color(1,.88f,.64f,1):Color.white;
            _dutyName.text=ExiliumTypography.Display(person?.CharacterName??"暂无可用人形");
            _dutyGroup.text=person==null?"":ExiliumTypography.Display(GroupOf(person).name);
            _dutyCrest.texture=person==null?null:DutyTexture("Theme/"+GroupOf(person).logo);
            _dutyCrest.enabled=_dutyCrest.texture;
            _dutyApply.interactable=person!=null;
            if(_dutyQuery.Length!=0 && (!MatchesDutyQuery(person)||!_dutyTeam.Members.Contains(person)))
                _dutyApply.interactable=false;
        }
        private bool DutyOpen=>_adjutantModal && _adjutantModal.activeSelf;
        private void PreviewDuty(string key){
            if(DutyOpen && key==BridgeSceneStage.FollowPmcKey && _dutySearch)_dutySearch.text="";
            if(!DutyOpen || key==_dutyKey)return;
            _dutyKey=key;
            _stage.PreviewRole(key);
            PaintDutySelection();
        }
        private void CloseDuty(bool confirm){
            if(!DutyOpen)return;
            if(confirm&&_dutyKey!=null&&_dutyApply.interactable && Plugin.CfgAdjutantChoiceId!=null)
                Plugin.CfgAdjutantChoiceId.Value=_dutyKey;
            BlurDutySearch();
            _adjutantModal.SetActive(false);
            _dutyScroll.StopMovement();
            ReleaseDutyBusts();
            if(_stage)_stage.PreviewRole(null);
            if(isActiveAndEnabled)RefreshTelemetryNow();
        }
        private void ToggleAdjutantModal(){
            if(DutyOpen){CloseDuty(false);return;}
            if(_modDockModal)_modDockModal.SetActive(false);
            CloseMusicModal();
            var selected=Plugin.CfgAdjutantChoiceId?.Value;
            _dutyKey=selected;
            _dutySize=Vector2.zero;
            _adjutantModal.SetActive(true);
            ResetDutySearch();
            _l1Group.alpha=0;_l1Group.interactable=false;_l1Group.blocksRaycasts=false;
            SizeDuty();
            BuildDutyRoster();
            if(selected!=BridgeSceneStage.FollowPmcKey){
                var original=_dutyOptions.FirstOrDefault(o=>_stage.CurrentPortraitId?.StartsWith(o.RoleId+".",StringComparison.Ordinal)==true);
                _dutyKey=original?.RoleId;
                PaintDutySelection();
                if(original!=null){
                    int col=_dutyOptions.IndexOf(original);
                    if(col>=DutyColumns*4){
                        float y=Mathf.Clamp(((col/DutyColumns)-2)*StepY,0,_adjutantListContainer.sizeDelta.y-GridH);
                        _adjutantListContainer.anchoredPosition=new Vector2(0,y);
                        UpdateDutyScroll();
                    }
                }
            }
            TickDuty();
        }
    }
}
