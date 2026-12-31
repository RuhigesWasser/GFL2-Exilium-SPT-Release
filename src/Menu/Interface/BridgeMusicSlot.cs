using System;
using UnityEngine;
using UnityEngine.UI;

namespace Gfl2.MainMenu
{
    public static partial class ElmoMainMenuApi
    {
        internal static Func<RectTransform,Action> MusicEntry {get; private set;}
        private static string musicOwner;

        // The provider owns the complete native control, track title, picker
        // and audio session. It mounts on the Unity thread, returns an unmount
        // callback, and may unregister by id. It cannot replace another owner.
        public static bool RegisterMusicEntry(string id,Func<RectTransform,Action> mount)
        {
            if(string.IsNullOrWhiteSpace(id)||mount==null)return false;
            if(musicOwner!=null&&!string.Equals(musicOwner,id,StringComparison.OrdinalIgnoreCase))return false;
            if(MusicEntry==mount)return true;
            musicOwner=id;MusicEntry=mount;NotifyRegistry();
            return true;
        }
        private static bool ReleaseMusicSlot(string id)
        {
            if(musicOwner==null||!string.Equals(musicOwner,id,StringComparison.OrdinalIgnoreCase))return false;
            musicOwner=null;MusicEntry=null;return true;
        }
    }

    internal sealed partial class SchemeADeckHud
    {
        private RectTransform _musicSlot,_musicPlate;
        private Button _musicKey,_musicNative;
        private Image _record,_nativeRecord;
        private Text _trackName;
        private TMPro.TMP_Text _sourceTitle;
        private TMPro.TextMeshProUGUI _trackInk;
        private string _lastTrack;
        private Func<RectTransform,Action> _musicEntry;
        private Action _musicDetach;
        private float _musicNextPoll;
        private int _musicSelectedId;
        private string _musicSelectedTitle;
        private bool _musicPlaying;
        private bool _musicMuted;

        private void BuildMusicKey(RectTransform parent,Button key,TMPro.TextMeshProUGUI caption){
            _musicPlate=parent;_musicKey=key;_trackInk=caption;
            // In the key's 149 x 58 design space the logo owns the same
            // 26 x 26 cell for every record. Spin about the cell centre.
            _record=Art(parent,"helm_record",23,16,26,26);
            _record.preserveAspect=true;
            var disc=_record.rectTransform;
            disc.pivot=Vector2.one*.5f;
            disc.anchoredPosition=new Vector2(36,-29);
            Box(_trackInk.rectTransform,54,6,76,46);
            _trackInk.fontSizeMin=10.5f;
            _trackInk.lineSpacing=-6;
            _emission[_emission.Count-1].Add(_record,1);
            _trackInk.richText=false;
            _musicKey.interactable=false;
            SyncTrack();
        }
        private void ReleaseMusic(){
            var release=_musicDetach;
            _musicDetach=null;_musicEntry=null;
            _musicNative=null;_nativeRecord=null;_trackName=null;_sourceTitle=null;
            _lastTrack=null;
            if(_record){
                _record.sprite=Master("helm_record");
                _record.rectTransform.localRotation=Quaternion.identity;
            }
            try{release?.Invoke();}
            catch(Exception e){Plugin.Log?.LogWarning("[Bridge] Music entry detach: "+e.Message);}
            if(_musicSlot){
                _musicSlot.gameObject.SetActive(false);
                Destroy(_musicSlot.gameObject);
            }
            _musicSlot=null;
        }
        private void RefreshMusic(){
            var attach=ElmoMainMenuApi.MusicEntry;
            if(!_musicPlate||attach==_musicEntry)return;
            ReleaseMusic();
            if(attach!=null){
                // The provider keeps its own control, change event and modal.
                // Its unprojected rectangle cannot receive a second click.
                _musicSlot=Box(ChartRoot("Music.Entry",_musicPlate),0,0,175,65);
                var source=_musicSlot.gameObject.AddComponent<CanvasGroup>();
                source.alpha=0;source.blocksRaycasts=false;
                try{
                    _musicDetach=attach(_musicSlot);
                    _musicNative=_musicSlot.GetComponentInChildren<Button>(true);
                    if(!_musicNative){ReleaseMusic();}
                    else{
                        _musicEntry=attach;
                        var owner=_musicNative.transform;
                        _trackName=owner.Find("Root/GrpMaskText/Text_Name")?.GetComponent<Text>()
                            ??owner.GetComponentInChildren<Text>(true);
                        if(!_trackName)_sourceTitle=owner.GetComponentInChildren<TMPro.TMP_Text>(true);
                        _nativeRecord=owner.Find("Root/GrpIcon/ImgIcon1")?.GetComponent<Image>();
                    }
                }catch(Exception ex){
                    Plugin.Log?.LogWarning("[Bridge] Music entry unavailable: "+ex.Message);
                    ReleaseMusic();
                }
            }
            SyncTrack();
        }
        private void SyncTrack(){
            if(!_musicKey)return;
            bool nativeAvail=_musicNative && _musicNative.isActiveAndEnabled && _musicNative.IsInteractable();
            bool fallbackAvail=!nativeAvail && BridgeMusicFallback.Ready;
            bool available=nativeAvail || fallbackAvail;
            if(_musicKey.interactable!=available)_musicKey.interactable=available;

            string track=null;
            if(nativeAvail){
                if(_nativeRecord && _nativeRecord.sprite){
                    if(_record.sprite!=_nativeRecord.sprite)_record.sprite=_nativeRecord.sprite;
                    _record.rectTransform.localRotation=Quaternion.Inverse(_musicSlot.rotation)*_nativeRecord.transform.rotation;
                }
                track=_trackName?_trackName.text:_sourceTitle?_sourceTitle.text:null;
            }else if(fallbackAvail){
                if(Time.unscaledTime>=_musicNextPoll){
                    _musicNextPoll=Time.unscaledTime+0.30f;
                    BridgeMusicFallback.TryReadState(out _musicSelectedId,out _musicSelectedTitle,out _musicPlaying,out _musicMuted);
                    OnMusicPolledStateChanged();
                }
                track=_musicSelectedTitle;
                if(MusicModalOpen)TickMusicTurntable();
                if(_record){
                    if(_musicPlaying && !_musicMuted)
                        _record.rectTransform.Rotate(0f,0f,-32f*Mathf.Min(0.05f,Time.unscaledDeltaTime));
                }
            }

            track=ExiliumTypography.Display(string.IsNullOrWhiteSpace(track)?"音乐":track);
            _trackInk.color=available?CloudInk:EtchedInk;
            var tint=available?LightInk:EtchedInk;
            if(_record.color!=tint)_record.color=tint;
            if(track==_lastTrack)return;
            _lastTrack=track;
            // Only the label may adapt. A short name, a long Chinese title
            // and a two-line English title all share the same boundaries.
            _trackInk.enableWordWrapping=false;
            _trackInk.fontSize=_trackInk.fontSizeMax=19.5f;
            float width=_trackInk.GetPreferredValues(track).x;
            if(width>_trackInk.rectTransform.rect.width*(19.5f/11.9f)){
                track=BalanceTitle(track);
                _trackInk.fontSizeMax=15.5f;
            }
            _trackInk.text=track;
        }

        private string BalanceTitle(string title){
            // TMP's automatic wrap may put a single English word on a third
            // line. Measure legal splits once when a new song is selected,
            // then let TMP fit the longer of the two lines to the fixed well.
            string best=title;
            float span=float.PositiveInfinity;
            bool byWord=title.IndexOf(' ')>0;
            for(int i=1;i<title.Length;i++){
                if(byWord&&!char.IsWhiteSpace(title[i]))continue;
                if(char.IsLowSurrogate(title[i])||"（(《「".IndexOf(title[i-1])>=0||
                    "）)》」。，！？".IndexOf(title[i])>=0)continue;
                string a=title.Substring(0,i).TrimEnd(),b=title.Substring(i).TrimStart();
                if(a.Length==0||b.Length==0)continue;
                float side=Mathf.Max(_trackInk.GetPreferredValues(a).x,_trackInk.GetPreferredValues(b).x);
                if(side>=span)continue;
                span=side;best=a+"\n"+b;
            }
            return best;
        }
        private void OpenMusic(){
            if(!Plugin.IsBridgeActive||BridgeInput.Held)return;
            if(_musicNative && _musicNative.isActiveAndEnabled && _musicNative.IsInteractable()){
                PortCue("SubChip_Music",true);
                _musicNative.onClick.Invoke();
                return;
            }
            if(BridgeMusicFallback.Ready){
                PortCue("SubChip_Music",true);
                ToggleMusicModal();
            }
        }
    }
}
