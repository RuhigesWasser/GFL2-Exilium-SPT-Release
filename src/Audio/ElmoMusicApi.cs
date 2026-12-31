using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gfl2.ElmoAudio
{
    public sealed class RecordInfo
    {
        public int AudioId, CdId, Slot, Order, SourceId, UnlockType, UnlockId;
        public string Title, Album, CoverKey;
        public double Length, LoopStart;
        public bool Available;
    }
    public sealed class AlbumInfo
    {
        public int CdId;
        public string Title, CoverKey;
        public RecordInfo[] Tracks;
    }
    public sealed class PlaybackState
    {
        public string Area, Context, SelectedTitle, CurrentTitle, PlayMode;
        public int SelectedId, PreviewId, PlayingId, PendingId, PlaylistCount;
        public int[] PlaylistIds;
        public bool Active, CanPreview, Playing, Muted;
        public double Seconds, Length;
    }

    // Public contract for the two UI owners. Keys are AudioData IDs, not per-panel row IDs.
    // All calls, including subscription management, belong on Unity's main thread.
    public static class ElmoMusicApi
    {
        public const int Version=1;
        public const string Bridge="bridge", Lounge="lounge";
        public const string ModeSingle="single", ModeSequence="sequence", ModeShuffle="shuffle";
        internal static readonly JsonSerializerOptions JsonOpts = new JsonSerializerOptions
        {
            IncludeFields = true,
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        };
        internal static AudioPlugin Owner;
        public static bool Ready=>Owner!=null && Owner.Ready && Owner.OnMainThread;
        public static event Action<string> Changed;
        public static AlbumInfo[] GetAlbums(string area)
        {
            if(!Ready||!Valid(area))return Array.Empty<AlbumInfo>();
            var albums=Owner.Library.AlbumsFor(area);
            return area==Bridge?Owner.Tarkov.WithMenuDisc(albums):albums;
        }
        // Borrowed sprite. The audio plugin owns its lifetime, including across menu rebuilds.
        public static UnityEngine.Sprite GetAlbumArt(string key)
            => Ready && key == TarkovDisc.Key ? Owner.Tarkov?.Art() : null;
        public static string GetCatalogJson(string area)=>JsonSerializer.Serialize(GetAlbums(area), JsonOpts);
        public static PlaybackState GetState(string area)=>Ready && Valid(area)?Owner.Snapshot(area):null;
        public static string GetStateJson(string area)=>JsonSerializer.Serialize(GetState(area), JsonOpts);
        public static bool SelectTrack(string area,int audioId)=>Ready && Valid(area) && Owner.Select(area,audioId);
        public static bool PreviewTrack(string area,int audioId)=>Ready && Valid(area) && Owner.Preview(area,audioId);
        public static bool CancelPreview(string area)=>Ready && Valid(area) && Owner.Cancel(area);
        public static bool CommitPreview(string area)=>Ready && Valid(area) && Owner.Commit(area);
        public static bool ResetTrack(string area)=>SelectTrack(area,area==Bridge?30027:30155);
        public static string GetPlayMode(string area)=>Ready && Valid(area)?Owner.GetPlayMode(area):ModeSingle;
        public static bool SetPlayMode(string area,string mode)=>Ready && Valid(area) && Owner.SetPlayMode(area,mode);
        public static string CyclePlayMode(string area)=>Ready && Valid(area)?Owner.CyclePlayMode(area):ModeSingle;
        public static int[] GetPlaylist(string area)=>Ready && Valid(area)?Owner.GetPlaylist(area):Array.Empty<int>();
        public static bool TogglePlaylistTrack(string area,int audioId)=>Ready && Valid(area) && Owner.TogglePlaylistTrack(area,audioId);
        public static bool SetPlaylistAlbum(string area,int cdId,bool include)=>Ready && Valid(area) && Owner.SetPlaylistAlbum(area,cdId,include);
        public static bool ClearPlaylist(string area)=>Ready && Valid(area) && Owner.ClearPlaylist(area);
        public static bool NextTrack(string area)=>Ready && Valid(area) && Owner.NextTrack(area);
        public static bool PreviousTrack(string area)=>Ready && Valid(area) && Owner.PreviousTrack(area);
        // Optional for future dialogue providers. The source stays owned by
        // its creator and must be reserved for speech until unregistered.
        public static bool RegisterSpeechSource(UnityEngine.AudioSource source)=>Ready&&Owner.Speech.Watch(source);
        public static bool UnregisterSpeechSource(UnityEngine.AudioSource source)=>Ready&&Owner.Speech.Forget(source);
        internal static bool Valid(string area)=>area==Bridge||area==Lounge;
        internal static void Notify(string area)
        {
            var callbacks=Changed;
            if(callbacks==null)return;
            foreach(Action<string> cb in callbacks.GetInvocationList())
                try{cb(area);}catch(Exception ex){Owner?.Warn("Music view: "+ex.Message);}
        }
        internal static void Detach(){Owner=null;Changed=null;}
    }

#pragma warning disable 0649
    internal sealed class Position {public int SourceId,Order,Slot,UnlockType,UnlockId;}
    internal sealed class Song {public int AudioId,CdId;public string Title;public Position Bridge,Lounge;}
    internal sealed class Asset
    {
        public int AudioId,Frames,LoopStart,Bytes,Channels;
        public bool Loop;
        public string Name,Sha256;
        public float Gain;
        [JsonIgnore]internal string File;
        [JsonIgnore]internal bool Available;
        [JsonIgnore]internal UnityEngine.AudioClip NativeClip;
        [JsonIgnore]internal int Rate=48000;
        internal byte[] Load()
        {
            byte[] buffer=System.IO.File.ReadAllBytes(File);
            if(buffer.Length!=Bytes)throw new InvalidDataException("Length "+AudioId);
            using(var h=SHA256.Create()){
                var hash=BitConverter.ToString(h.ComputeHash(buffer)).Replace("-","");
                if(!string.Equals(hash,Sha256,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Checksum "+AudioId);
            }
            return buffer;
        }
        internal int Clamp(long frame)
        {
            if(frame<0)return 0;
            if(frame<Frames)return (int)frame;
            if(!Loop)return Frames;
            return LoopStart+(int)((frame-LoopStart)%(Frames-LoopStart));
        }
    }
    internal sealed class Catalog
    {
        public int Format;
        public Asset[] Tracks,Sounds;
        public AlbumInfo[] Albums;
        public Song[] Records;
        internal Dictionary<int,Asset> Scores;
        internal Dictionary<int,Song> Selectable;
        internal static Catalog Open(string folder)
        {
            var c=JsonSerializer.Deserialize<Catalog>(File.ReadAllText(Path.Combine(folder,"Records.json")), ElmoMusicApi.JsonOpts);
            if(c==null||c.Format!=1||c.Records==null||c.Tracks==null||c.Sounds==null||c.Albums==null)
                throw new InvalidDataException("Invalid record list");
            c.Scores=c.Tracks.ToDictionary(a=>a.AudioId);
            c.Selectable=c.Records.ToDictionary(a=>a.AudioId);
            foreach(var a in c.Tracks.Concat(c.Sounds))
            {
                if(a.Frames<=0||a.Frames>48000*1200||a.LoopStart<0||a.LoopStart>=a.Frames||!(a.Gain>0&&a.Gain<=1)||
                    a.Bytes<1||a.Bytes>64000000||a.AudioId<=0)throw new InvalidDataException("Bad audio metadata");
                bool score=c.Scores.ContainsKey(a.AudioId);
                a.File=Path.Combine(folder,score?"Records":"UI",a.AudioId+(score?".eop":".pcm"));
                var file=new FileInfo(a.File);
                a.Available=file.Exists&&file.Length==a.Bytes;
            }
            foreach(var r in c.Records)
                if(r.Bridge==null||r.Lounge==null||!c.Scores.ContainsKey(r.AudioId)||!c.Albums.Any(a=>a.CdId==r.CdId))
                    throw new InvalidDataException("Orphan audio "+r.AudioId);
            return c;
        }
        internal bool Available(int id)=>id==TarkovDisc.Off||(Scores.TryGetValue(id,out var a)&&a.Available&&
            (!TarkovDisc.IsTrack(id)||a.NativeClip));
        internal bool CanSelect(string scope,int id)=>Available(id)&&
            (Selectable.ContainsKey(id)||(scope==ElmoMusicApi.Bridge&&(id==TarkovDisc.Off||TarkovDisc.IsTrack(id))));
        internal string Title(int id)=>Selectable.TryGetValue(id,out var r)?ExiliumLanguage.Display(r.Title):
            id==TarkovDisc.Off?ExiliumLanguage.Choice("无","Off"):TarkovDisc.IsTrack(id)?TarkovDisc.Label(id):
            id==30028?ExiliumLanguage.Display("远途"):id==30014?ExiliumLanguage.Display("出击准备"):
            id==30016?ExiliumLanguage.Choice("胜利","Victory"):id==30017?ExiliumLanguage.Choice("失败","Defeat"):
            id==30020?ExiliumLanguage.Choice("标题","Title"):"";
        internal AlbumInfo[] AlbumsFor(string area)
        {
            bool home=area==ElmoMusicApi.Bridge;
            return Albums.OrderBy(cd=>cd.CdId).Select(cd=>new AlbumInfo {
                CdId=cd.CdId,Title=ExiliumLanguage.Display(cd.Title),CoverKey=cd.CoverKey,
                Tracks=Records.Where(r=>r.CdId==cd.CdId).Select(r=>{
                    Position p=home?r.Bridge:r.Lounge;
                    Asset a=Scores[r.AudioId];
                    return new RecordInfo {AudioId=r.AudioId,Title=ExiliumLanguage.Display(r.Title),CdId=r.CdId,Album=ExiliumLanguage.Display(cd.Title),CoverKey=cd.CoverKey,
                        SourceId=p.SourceId,Slot=p.Slot,Order=p.Order,UnlockId=p.UnlockId,UnlockType=p.UnlockType,
                        Available=a.Available,Length=a.Frames/48000d,LoopStart=a.LoopStart/48000d};
                }).OrderBy(x=>x.Slot).ToArray()
            }).ToArray();
        }
    }
#pragma warning restore 0649
}
