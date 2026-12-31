using System.Linq;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using DutyChoice=Gfl2.MainMenu.BridgeSceneStage.CharacterOptionItem;
using Form=Gfl2.MainMenu.BridgeChartGraphic.Form;

namespace Gfl2.MainMenu
{
    internal sealed partial class SchemeADeckHud
    {
        private TMP_InputField _dutySearch;
        private GameObject _dutyClear,_dutyEmpty;
        private DutyTeam _dutyTeam,_dutyReturnTeam;
        private DutyChoice _dutySingleMatch;
        private readonly HashSet<DutyChoice> _dutyMatches=new HashSet<DutyChoice>();
        private string _dutyQuery="", _dutyReturnKey;
        private float _dutyReturnY;
        private int _dutySearchEndFrame=-1,_dutyEditFrame=-1,_dutyCompositionFrame=-2;

        // TMP can process Escape before EFT or the HUD observes the same key.
        internal bool EditingDutySearch=>DutyOpen && _dutySearch && _dutySearch.isActiveAndEnabled &&
            (_dutySearch.isFocused || _dutySearchEndFrame==Time.frameCount) && BridgeNavigation.OwnsMenu(_menuScreen);

        private void BlurDutySearch(){
            if(!_dutySearch)return;
            var events=EventSystem.current;
            if(events && events.currentSelectedGameObject==_dutySearch.gameObject)
                events.SetSelectedGameObject(null);
            if(_dutySearch.isFocused)_dutySearch.DeactivateInputField(false);
        }

        private void BuildDutySearch(RectTransform panel){
            const float width=510, height=48, pad=18;
            var plate=Surface("DollSearch",panel,Form.Row,294,39,width,height,
                new Color(.035f,.075f,.11f,.92f),new Color(.44f,.67f,.75f,.64f),AmberInk,8);
            // Bind text, viewport and callbacks before TMP creates its native caret.
            var obj=plate.gameObject;
            obj.SetActive(false);
            plate.raycastTarget=true;

            var viewport=Box(ChartRoot("TextArea",plate.transform),pad,0,width-pad-46,height);
            viewport.gameObject.AddComponent<RectMask2D>();
            // TMP's geometry alignment centers the caret on local y=0, the top edge of this viewport.
            // Use the line metrics for both labels, including an empty field or IME composition.
            var hint=Ink(viewport,"Hint",ExiliumLanguage.Choice("搜索人形","Search Dolls"),0,0,width-pad-46,height,19,EtchedInk,TextAlignmentOptions.Left);
            var value=Ink(viewport,"Query","",0,0,width-pad-46,height,19,CloudInk,TextAlignmentOptions.Left);
            hint.enableAutoSizing=value.enableAutoSizing=false;
            value.overflowMode=TextOverflowModes.Overflow;
            value.richText=false;
            var field=_dutySearch=obj.AddComponent<TMP_InputField>();
            field.navigation=new Navigation{mode=Navigation.Mode.None};
            field.transition=Selectable.Transition.None;
            field.targetGraphic=plate;
            field.textViewport=viewport;
            field.textComponent=value;
            field.placeholder=hint;
            field.richText=false;
            field.characterLimit=64;
            field.lineType=TMP_InputField.LineType.SingleLine;
            field.restoreOriginalTextOnEscape=false;
            field.customCaretColor=true;
            field.caretColor=AmberInk;
            field.caretWidth=2;
            field.selectionColor=new Color(.35f,.85f,1f,.34f);

            void Focus(bool active){
                plate.Tint(new Color(.035f,.075f,.11f,.92f),
                    active?LightInk:new Color(.44f,.67f,.75f,.64f),AmberInk);
            }
            field.onSelect.AddListener(_=>Focus(true));
            field.onEndEdit.AddListener(_=>{
                _dutySearchEndFrame=Time.frameCount;
                Focus(false);
            });
            field.onValueChanged.AddListener(ChangeDutySearch);
            field.onSubmit.AddListener(_=>SubmitDutySearch());

            void Clear(){
                if(!DutyOpen)return;
                field.text="";
                field.Select();
                field.ActivateInputField();
            }
            var clear=Surface("ClearDollSearch",plate.transform,Form.Row,width-44,4,40,40,Color.clear);
            Ink(clear.transform,"Clear","×",0,0,40,40,25,CloudInk,TextAlignmentOptions.Center);
            _dutyClear=clear.gameObject;
            BindChart(clear,Clear);
            _dutyClear.SetActive(false);
            obj.SetActive(true);

            var empty=Box(ChartRoot("NoMatchingDolls",panel),294,414,800,128);
            Ink(empty,"Empty",ExiliumLanguage.Choice("未找到匹配的人形","No matching Dolls"),0,0,800,45,22,EtchedInk,TextAlignmentOptions.Center);
            PlateButton(empty,"ResetSearch","cancel",ExiliumLanguage.Choice("清空搜索","Clear search"),305,62,190,52,Clear);
            _dutyEmpty=empty.gameObject;
            _dutyEmpty.SetActive(false);
        }

        private void ResetDutySearch(){
            _dutyQuery="";
            _dutyReturnKey=null;
            _dutyTeam=_dutyReturnTeam=null;
            _dutySingleMatch=null;
            _dutyMatches.Clear();
            _dutySearchEndFrame=-1;
            _dutyEditFrame=-1;
            _dutyCompositionFrame=-2;
            _dutySearch.SetTextWithoutNotify("");
            _dutyClear.SetActive(false);
            _dutyEmpty.SetActive(false);
        }

        private void SubmitDutySearch(){
            if(!DutyOpen || _dutySearch.wasCanceled || _dutySingleMatch==null || _dutyEditFrame==Time.frameCount ||
               !string.IsNullOrEmpty(Input.compositionString) || Time.frameCount-_dutyCompositionFrame<=1)return;
            if(Input.GetKeyDown(KeyCode.Return)||Input.GetKeyDown(KeyCode.KeypadEnter)){
                _dutySearchEndFrame=Time.frameCount;
                PreviewDuty(_dutySingleMatch.RoleId);
            }
        }

        private void ChangeDutySearch(string raw){
            if(!DutyOpen || _teams.Count==0)return;
            _dutyEditFrame=Time.frameCount;
            _dutyClear.SetActive(!string.IsNullOrEmpty(raw));
            var next=ExiliumLanguage.NormalizeDollSearch(raw);
            if(next==_dutyQuery)return;
            // Start across all squads. A subsequent tab click narrows the results.
            var team=_dutyTeam??_teams[0];
            if(_dutyQuery.Length==0){
                _dutyReturnTeam=team;
                _dutyReturnKey=_dutyKey;
                _dutyReturnY=_adjutantListContainer.anchoredPosition.y;
                team=_teams[0];
            }else if(next.Length==0){
                team=_dutyReturnTeam??_teams[0];
                _dutyReturnTeam=null;
            }
            _dutyQuery=next;
            _dutyMatches.Clear();
            if(next.Length!=0){
                foreach(var item in _dutyOptions)
                    if(ExiliumLanguage.MatchesDollSearch(next,item.RoleId,item.CharacterName))
                        _dutyMatches.Add(item);
            }
            SelectTeam(team);
            if(next.Length==0){
                _adjutantListContainer.anchoredPosition=new Vector2(0f,_dutyReturnY);
                UpdateDutyScroll();
                PreviewDuty(_dutyReturnKey);
                _dutyReturnKey=null;
            }
        }

        private bool MatchesDutyQuery(DutyChoice item)=>_dutyQuery.Length==0 || _dutyMatches.Contains(item);

        private int FilterDutyTeam(DutyTeam team){
            _dutyTeam=team;
            int size=0;
            foreach(var other in _teams){
                int count=_dutyQuery.Length==0?other.Members.Count:other.Members.Count(MatchesDutyQuery);
                if(other.Count)other.Count.text=count.ToString();
                if(other==team)size=count;
            }
            _dutySingleMatch=size==1 && _dutyQuery.Length!=0?team.Members.First(MatchesDutyQuery):null;
            _dutyEmpty.SetActive(_dutyQuery.Length!=0 && size==0);
            return size;
        }
    }
}
