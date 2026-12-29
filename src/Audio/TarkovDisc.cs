using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using EFT.UI;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using Object=UnityEngine.Object;

namespace Gfl2.ElmoAudio
{
    // Client-local ids. The GF2 metadata and both sets of unlock rows stay
    // intact. Slot n always means the clip named "track<n>", never array[n].
    internal sealed class TarkovDisc:IDisposable
    {
        internal const int Off=91000000;
        internal const int Cd=9100;
        internal const string Key="Img_MusicAlbum_Tarkov";
        static string AlbumName=>ExiliumLanguage.Choice("塔科夫原声","Tarkov Soundtrack");
        // EFT 0.16.9.5 local menu bank, EBU R128 measured at 48 kHz.
        // Same -28.5 LUFS target and 0.38 gain ceiling as Tools/pack.py.
        static readonly float[] Gains={.199526f,.154882f,.130317f,.113501f,.103514f,
            .144544f,.100000f,.134896f,.160325f,.124451f,.142889f};
        static bool SameObj(object a, object b)
        {
            if(ReferenceEquals(a,b))return true;
            if(a is Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase ia && b is Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase ib)
                return ia.Pointer==ib.Pointer;
            return false;
        }
        Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<AudioClip> bound;
        readonly AudioPlugin owner;
        GUISounds menu;
        Texture2D texture;
        Sprite sprite;
        float retry;
        bool warned;
        internal bool Frontend;
        internal bool SelectedOff=>owner.Active&&owner.Pick(ElmoMusicApi.Bridge)==Off;
        internal TarkovDisc(AudioPlugin plugin){owner=plugin;}
        internal static bool IsTrack(int id)=>id>Off&&id<=Off+Gains.Length;
        internal static string Label(int id)=>"Track "+(id-Off).ToString("D2",CultureInfo.InvariantCulture);

        internal void Invalidate()
        {
            if(bound!=null){
                for(int i=1;i<=Gains.Length;i++)owner.Library.Scores.Remove(Off+i);
                owner.Changed();
            }
            menu=null;bound=null;retry=0;
        }
        internal void Sync(GUISounds gui)
        {
            // GUISounds owns the clips, including their lifetime. It initializes
            // its array asynchronously before the menu and can replace it.
            if(!SameObj(menu,gui)||!gui)Invalidate();
            if(!gui)return;
            if(SameObj(menu,gui)&&Time.unscaledTime<retry)return;
            menu=gui;retry=Time.unscaledTime+(bound==null ? .1f:1f);
            try{
                var bank=gui._menuPlaylist?._baseTracks;
                if(bank==null||bank.Length==0){if(bound!=null)Invalidate();return;}
                if(SameObj(bound,bank))return;
                var clips=new Dictionary<int,Asset>();
                for(int i=0;i<bank.Length;i++){
                    var clip=bank[i];
                    if(!clip||clip.samples<=0||clip.frequency<=0||clip.loadState==AudioDataLoadState.Failed)continue;
                    var key=clip.name;
                    if(string.IsNullOrEmpty(key)||!key.StartsWith("track",StringComparison.OrdinalIgnoreCase)||
                       !int.TryParse(key.Substring(5),NumberStyles.None,CultureInfo.InvariantCulture,out int n)||
                       n<1||n>Gains.Length)continue;
                    int id=Off+n;
                    if(clips.ContainsKey(id))continue;
                    clips.Add(id,new Asset{AudioId=id,Name=key,Rate=clip.frequency,Channels=clip.channels,
                        Frames=clip.samples,Loop=true,LoopStart=0,Gain=Gains[n-1],NativeClip=clip,Available=true});
                }
                for(int i=1;i<=Gains.Length;i++)owner.Library.Scores.Remove(Off+i);
                foreach(var pair in clips)owner.Library.Scores.Add(pair.Key,pair.Value);
                bound=bank;
                owner.LoggerNote("Tarkov disc: "+clips.Count+" native menu tracks + off, bridge only.");
                owner.Changed();
            }catch(Exception ex){
                if(!warned){warned=true;owner.Warn("Menu record lookup: "+ex.Message);}
            }
        }
        internal AlbumInfo[] WithMenuDisc(AlbumInfo[] existing)
        {
            // The 5.0 bridge requests artwork separately. An unavailable sprite
            // must never remove native music or the Off entry from the catalog.
            if(existing.Length==0)return existing;
            if(bound==null&&owner.Mix.Menu){retry=0;Sync(owner.Mix.Menu);}
            var tracks=new List<RecordInfo>(Gains.Length+1);
            for(int n=1;n<=Gains.Length;n++){
                int id=Off+n;
                if(!owner.Library.Available(id))continue;
                var a=owner.Library.Scores[id];
                int seconds=(int)Math.Round(a.Frames/(double)a.Rate);
                string title=Label(id)+"   ·   "+(seconds/60).ToString("D2",CultureInfo.InvariantCulture)+
                    ":"+(seconds%60).ToString("D2",CultureInfo.InvariantCulture);
                tracks.Add(new RecordInfo{AudioId=id,CdId=Cd,Album=AlbumName,CoverKey=Key,Title=title,
                    SourceId=n,Slot=n,Order=2+tracks.Count,Available=true,Length=a.Frames/(double)a.Rate});
            }
            tracks.Add(new RecordInfo{AudioId=Off,CdId=Cd,Album=AlbumName,CoverKey=Key,Title=ExiliumLanguage.Choice("无","Off"),
                Slot=tracks.Count==0?1:Gains.Length+1,Order=2+tracks.Count,Available=true});
            // The existing UI sorts albums by the smallest area Order.
            // Bridge album 1001 starts at 1, the next GF2 album starts at 5.
            var result=new List<AlbumInfo>(existing);
            result.Insert(1,new AlbumInfo{CdId=Cd,Title=AlbumName,CoverKey=Key,Tracks=tracks.ToArray()});
            return result.ToArray();
        }

        internal Sprite Art()
        {
            if(sprite&&texture)return sprite;
            try{
                ReleaseArtwork();
                using(var s=typeof(TarkovDisc).Assembly.GetManifestResourceStream("Gfl2.ElmoAudio.TarkovDisc.png")){
                    if(s==null||s.Length>1024*1024)throw new InvalidDataException("record cover");
                    using(var reader=new BinaryReader(s)){
                        texture=new Texture2D(424,424,TextureFormat.RGBA32,true,false);
                        var raw=new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<byte>(reader.ReadBytes((int)s.Length));
                        if(!ImageConversion.LoadImage(texture,raw,true)||
                           texture.width!=424||texture.height!=424)throw new InvalidDataException("record size");
                    }
                }
                texture.name=Key;texture.wrapMode=TextureWrapMode.Clamp;texture.filterMode=FilterMode.Bilinear;
                texture.hideFlags=HideFlags.DontUnloadUnusedAsset;
                sprite=Sprite.Create(texture,new Rect(0,0,424,424),new Vector2(.5f,.5f),100,0,SpriteMeshType.FullRect);
                sprite.name=Key;sprite.hideFlags=HideFlags.DontUnloadUnusedAsset;
                return sprite;
            }catch(Exception ex){
                ReleaseArtwork();Frontend=false;
                owner.Warn("Tarkov artwork unavailable: "+ex.Message);return null;
            }
        }
        void ReleaseArtwork()
        {
            if(sprite)Object.Destroy(sprite);
            if(texture)Object.Destroy(texture);
            sprite=null;texture=null;
        }
        public void Dispose(){Invalidate();ReleaseArtwork();}
    }

    internal sealed partial class AudioLinks
    {
        void InstallTarkovDisc()
        {
            var records=Find("Gfl2HideoutExpansion.LoungeRecords");
            var panel=Find("Gfl2HideoutExpansion.LoungeMusic");
            if(records==null||panel==null)return;
            var get=AccessTools.Method(records,"Art",new[]{typeof(string)});
            bool art=get!=null&&get.ReturnType==typeof(Sprite)&&Hook(get,nameof(MenuRecordArt),null);
            bool status=art&&Hook(AccessTools.Method(panel,"Refresh",Type.EmptyTypes),null,nameof(RecordOffDisplay));
            plugin.Tarkov.Frontend=art;
            plugin.LoggerNote("Tarkov disc panel: art="+art+" off display="+status);
        }
        static bool MenuRecordArt(string __0,ref Sprite __result)
        {
            if(__0!=TarkovDisc.Key||self==null)return true;
            __result=self.plugin.Tarkov.Art();
            return false;
        }
        static void RecordOffDisplay(string ___area,Text ___now,RectTransform ___left,List<Animator> ___vinyl,
            int ___index,List<GameObject> ___lines)
        {
            var x=self;
            if(x==null||___area!=ElmoMusicApi.Bridge||!x.plugin.Tarkov.Frontend||!x.plugin.Tarkov.SelectedOff)return;
            // Keep the orange selection line but don't animate a song that
            // isn't playing. Refresh restores these nodes on any real track.
            try{
                if(___now)___now.text=ExiliumLanguage.Choice("背景音乐 - <color=#FFAD00>无</color>","Music - <color=#FFAD00>Off</color>");
                if(___vinyl!=null&&___vinyl.Count>1&&___vinyl[1])___vinyl[1].SetBool("Play",false);
                if(___left)___left.Find("GrpDecoCD/GrpPlaying")?.gameObject.SetActive(false);
                if(___index!=1||___lines==null)return;
                for(int i=___lines.Count-1;i>=0;i--){
                    var row=___lines[i];if(!row||!row.activeSelf)continue;
                    row.transform.Find("Root/GrpState/Trans_GrpPlaying")?.gameObject.SetActive(false);
                    break;
                }
            }catch(Exception ex){x.plugin.Warn("Off display: "+ex.Message);}
        }
    }
}
