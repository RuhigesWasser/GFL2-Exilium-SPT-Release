using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Il2CppInterop.Runtime.Injection;
using Comfort.Common;
using EFT;
using EFT.UI;
using EFT.UI.Screens;
using UnityEngine;
using UnityEngine.Audio;
using static Gfl2.ElmoAudio.ElmoMusicApi;

namespace Gfl2.ElmoAudio
{
    internal sealed class AudioPluginHost : MonoBehaviour
    {
        public AudioPluginHost(IntPtr ptr) : base(ptr) { }
        internal AudioPlugin Owner;
        void LateUpdate() => Owner?.OnLateUpdate();
        void OnDisable() => Owner?.OnHostDisable();
        void OnDestroy() => Owner?.OnHostDestroy();
    }

    [BepInPlugin(Id,PluginName,PluginVersion)]
    [BepInProcess("EscapeFromTarkov.exe")]
    [BepInDependency("com.gfl2.mainmenuoverhaul",BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("com.gfl2.hideoutexpansion",BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("com.gfl2.animatedtraders",BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("local.gfl2.destroyerappearance",BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class AudioPlugin : BasePlugin
    {
        public const string Id="com.gfl2.elmoaudio";
        private const string PluginVersion="1.0.10";
        private const string PluginName="Exilium • Elmo audio";
        internal ManualLogSource Logger => base.Log;
        AudioPluginHost hostRunner;
        ConfigEntry<int> home,room;
        ConfigEntry<string> homeMode,roomMode,homePlaylist,roomPlaylist;
        ConfigEntry<bool> enabledSetting;
        sealed class QueueState
        {
            public readonly List<int> Raw=new List<int>();
            public readonly List<int> ShuffleBag=new List<int>();
            public readonly List<int> History=new List<int>();
        }
        readonly QueueState bridgeQueue=new QueueState(), loungeQueue=new QueueState();
        readonly System.Random shuffleRng=new System.Random();
        internal ConfigEntry<bool> HoverSoundEnabled;
        internal ConfigEntry<float> MusicLoudnessScale;
        internal ConfigEntry<float> CabinAmbienceScale;
        internal Catalog Library;
        internal TarkovDisc Tarkov;
        internal NativeMix Mix;
        internal MusicPlayer Player;
        internal AudioLinks Links;
        internal readonly SpeechFocus Speech=new SpeechFocus();
        internal bool Ready{get;private set;}
        internal bool OnMainThread=>Thread.CurrentThread.ManagedThreadId==thread;
        internal bool Active=>Ready&&hostRunner&&hostRunner.isActiveAndEnabled&&enabledSetting.Value;
        int thread,preview,game,result;
        int homeGood,roomGood;
        string previewScope,area,mode="native";
        GameObject host;
        bool dirty,known,prevZero,wasRaid,resultBegun;
        float inventoryAt,menuGap=-1f;
        volatile bool rebuild;
        EEftScreenType lastScreen;
        internal string Mode=>mode;
        internal string Area=>area;
        internal int GameId=>game;
        internal void Changed()=>dirty=true;
        internal void Warn(string s)=>Logger.LogWarning("[ElmoAudio] "+s);
        internal void LoggerNote(string s)=>Logger.LogInfo("[ElmoAudio] "+s);
        internal static AudioSource MakeSource(GameObject host,AudioMixerGroup group)
        {
            if(!group)throw new InvalidOperationException("No native mixer");
            var s=host.AddComponent<AudioSource>();
            s.playOnAwake=false;s.spatialBlend=0;s.ignoreListenerPause=true;
            s.outputAudioMixerGroup=group;s.priority=64;s.dopplerLevel=0;s.volume=0;
            return s;
        }
        public override void Load()
        {
            ExiliumLanguage.Initialize();
            ClassInjector.RegisterTypeInIl2Cpp<AudioPluginHost>();
            ClassInjector.RegisterTypeInIl2Cpp<HoverCue>();
            hostRunner=AddComponent<AudioPluginHost>();
            hostRunner.Owner=this;
            Initialize(hostRunner.transform, Path.GetDirectoryName(typeof(AudioPlugin).Assembly.Location));
        }
        void Initialize(Transform parentTransform, string pluginFolder)
        {
            thread=Thread.CurrentThread.ManagedThreadId;
            try{
                Library=Catalog.Open(pluginFolder);
                Tarkov=new TarkovDisc(this);
                enabledSetting=Config.Bind("Audio","Enabled",true,"艾莫号音频总开关。启用舰桥音乐和界面反馈音，音量仍受游戏声音设置控制。\nUse Elmo music and bridge feedback. Volume stays under the game sound controls.");
                HoverSoundEnabled=Config.Bind("Audio","HoverSoundEnabled",true,"悬停提示音。鼠标移到舰桥按钮上时播放提示音。\nPlay UI hover highlight cue (1020292) when moving the cursor over bridge controls.");
                MusicLoudnessScale=Config.Bind("Audio","MusicLoudnessScale",4.5f,new ConfigDescription("艾莫号音乐音量。与游戏整体和音乐音量叠乘，立即生效。0 静音，1 原始音量，默认 4.5。\nElmo records on top of EFT Overall and Music. 0 = mute, 1 = original level, 4.5 = SPT 5.0 default. Applies immediately.",new AcceptableValueRange<float>(0f,6.0f)));
                CabinAmbienceScale=Config.Bind("Audio","CabinAmbienceScale",2.0f,new ConfigDescription("舰桥舱内环境音量。与游戏整体和菜单环境音量叠乘。0 静音，1 原始音量，默认 2。\nBridge cabin ambience on top of EFT Overall and Menu Ambient. 0 = mute, 1 = original level, 2 = SPT 5.0 default.",new AcceptableValueRange<float>(0f,5.0f)));
                home=Config.Bind("Records","Bridge",30027,"舰桥主菜单播放的曲目编号（AudioId）。\nMain menu record AudioId.");
                room=Config.Bind("Records","Lounge",30155,"休息室曲目编号（AudioId），也用于街机选择界面。\nOne record for the entire Elmo lounge, including the arcade selector.");
                homeMode=Config.Bind("Records","BridgePlayMode",ModeSingle,"舰桥播放模式。single 单曲，sequence 顺序播放，shuffle 随机播放。\nBridge jukebox playback mode: single, sequence, or shuffle.");
                roomMode=Config.Bind("Records","LoungePlayMode",ModeSingle,"休息室播放模式。single 单曲，sequence 顺序播放，shuffle 随机播放。\nLounge jukebox playback mode: single, sequence, or shuffle.");
                homePlaylist=Config.Bind("Records","BridgePlaylist","","舰桥播放列表。顺序或随机播放时用英文逗号分隔曲目编号，留空使用全部可用曲目。\nOptional comma-separated AudioIds for bridge sequential/shuffle playback. Empty = all available tracks.");
                roomPlaylist=Config.Bind("Records","LoungePlaylist","","休息室播放列表。顺序或随机播放时用英文逗号分隔曲目编号，留空使用全部可用曲目。\nOptional comma-separated AudioIds for lounge sequential/shuffle playback. Empty = all available tracks.");
                LoadQueueState(bridgeQueue,homePlaylist.Value);
                LoadQueueState(loungeQueue,roomPlaylist.Value);
                homeGood=Pick(Bridge);roomGood=Pick(Lounge);
                host=new GameObject("Elmo native mix");host.transform.SetParent(parentTransform,false);
                Mix=new NativeMix(host,Library,this);
                Player=new MusicPlayer(this,host,Mix);
                Links=new AudioLinks(this);
                Links.Install();
                AudioSettings.OnAudioConfigurationChanged+=DeviceChanged;
                Ready=true;ElmoMusicApi.Owner=this;dirty=true;
                Logger.LogInfo("[ElmoAudio] records "+Library.Records.Length+" / albums "+Library.Albums.Length+" / game mixer only.");
            }catch(Exception e){Logger.LogError("[ElmoAudio] Setup failed; retaining native sound. "+e);TearDown();}
        }
        internal int Pick(string scope)
        {
            int id=scope==Bridge?home.Value:room.Value;
            if(Library.CanSelect(scope,id))return id;
            int def=scope==Bridge?30027:30155;
            return Library.Available(def)?def:0;
        }
        internal void Failed(int id)
        {
            if(preview==id)ClearPreview();
            if(home.Value==id){
                if(GetPlayMode(Bridge)==ModeSingle||!AdvanceAfterEnd(Bridge,id))
                    if(homeGood!=id&&Library.Available(homeGood))home.Value=homeGood;
            }
            if(room.Value==id){
                if(GetPlayMode(Lounge)==ModeSingle||!AdvanceAfterEnd(Lounge,id))
                    if(roomGood!=id&&Library.Available(roomGood))room.Value=roomGood;
            }
            Changed();
        }
        static bool SameSelection(int a,int b)=>a==b||(a==30027||a==30028)&&(b==30027||b==30028);
        static string NormalizePlayMode(string mode)
        {
            if(string.Equals(mode,ModeSequence,StringComparison.OrdinalIgnoreCase))return ModeSequence;
            if(string.Equals(mode,ModeShuffle,StringComparison.OrdinalIgnoreCase))return ModeShuffle;
            return ModeSingle;
        }
        QueueState QueueFor(string scope)=>scope==Bridge?bridgeQueue:loungeQueue;
        ConfigEntry<string> ModeConfigFor(string scope)=>scope==Bridge?homeMode:roomMode;
        ConfigEntry<string> PlaylistConfigFor(string scope)=>scope==Bridge?homePlaylist:roomPlaylist;
        static void LoadQueueState(QueueState q,string raw)
        {
            q.Raw.Clear();q.ShuffleBag.Clear();q.History.Clear();
            if(string.IsNullOrWhiteSpace(raw))return;
            var seen=new HashSet<int>();
            foreach(var part in raw.Split(new[]{',',';',' ','\t','\r','\n'},StringSplitOptions.RemoveEmptyEntries)){
                if(int.TryParse(part,NumberStyles.Integer,CultureInfo.InvariantCulture,out int id)&&id>0&&id!=TarkovDisc.Off&&seen.Add(id))
                    q.Raw.Add(id);
            }
        }
        void SavePlaylist(string scope,QueueState q)
        {
            q.ShuffleBag.Clear();
            try{PlaylistConfigFor(scope).Value=string.Join(",",q.Raw);}
            catch(Exception e){Warn("Could not save playlist: "+e.Message);}
            Changed();
        }
        bool CanQueue(string scope,int id)=>id>0&&id!=TarkovDisc.Off&&Library.CanSelect(scope,id);
        List<int> AllPlayableIds(string scope)
        {
            var albums=ElmoMusicApi.GetAlbums(scope);
            var ordered=albums
                .Select(a=>new{
                    Album=a,
                    MinOrder=a.Tracks!=null&&a.Tracks.Length>0?a.Tracks.Where(t=>t!=null&&t.Available).Select(t=>t.Order).DefaultIfEmpty(int.MaxValue).Min():int.MaxValue
                })
                .OrderBy(x=>x.MinOrder).ThenBy(x=>x.Album.CdId);
            var ids=new List<int>();
            var seen=new HashSet<int>();
            foreach(var item in ordered){
                if(item.Album.Tracks==null)continue;
                foreach(var tr in item.Album.Tracks.Where(t=>t!=null&&t.Available).OrderBy(t=>t.Slot)){
                    if(CanQueue(scope,tr.AudioId)&&seen.Add(tr.AudioId))ids.Add(tr.AudioId);
                }
            }
            return ids;
        }
        List<int> ActiveQueue(string scope)
        {
            var q=QueueFor(scope);
            var custom=new List<int>(q.Raw.Count);
            var seen=new HashSet<int>();
            foreach(int id in q.Raw)if(CanQueue(scope,id)&&seen.Add(id))custom.Add(id);
            return custom.Count>0?custom:AllPlayableIds(scope);
        }
        internal string GetPlayMode(string scope)=>NormalizePlayMode(ModeConfigFor(scope)?.Value);
        internal bool SetPlayMode(string scope,string mode)
        {
            if(!Active)return false;
            string norm=NormalizePlayMode(mode);
            var cfg=ModeConfigFor(scope);
            if(cfg==null)return false;
            try{cfg.Value=norm;}
            catch(Exception e){Warn("Could not save play mode: "+e.Message);return false;}
            QueueFor(scope).ShuffleBag.Clear();
            Changed();
            return true;
        }
        internal string CyclePlayMode(string scope)
        {
            string cur=GetPlayMode(scope);
            string next=cur==ModeSingle?ModeSequence:cur==ModeSequence?ModeShuffle:ModeSingle;
            SetPlayMode(scope,next);
            return next;
        }
        internal int[] GetPlaylist(string scope)
        {
            var q=QueueFor(scope);
            var result=new List<int>(q.Raw.Count);
            var seen=new HashSet<int>();
            foreach(int id in q.Raw)if(CanQueue(scope,id)&&seen.Add(id))result.Add(id);
            return result.ToArray();
        }
        internal bool TogglePlaylistTrack(string scope,int id)
        {
            if(!Active||!CanQueue(scope,id))return false;
            var q=QueueFor(scope);
            int idx=q.Raw.IndexOf(id);
            if(idx>=0)q.Raw.RemoveAt(idx);
            else q.Raw.Add(id);
            SavePlaylist(scope,q);
            return true;
        }
        internal bool SetPlaylistAlbum(string scope,int cdId,bool include)
        {
            if(!Active)return false;
            var album=ElmoMusicApi.GetAlbums(scope).FirstOrDefault(a=>a!=null&&a.CdId==cdId);
            if(album==null||album.Tracks==null)return false;
            var tracks=album.Tracks.Where(t=>t!=null&&t.Available&&CanQueue(scope,t.AudioId)).OrderBy(t=>t.Slot).Select(t=>t.AudioId).ToList();
            if(tracks.Count==0)return false;
            var q=QueueFor(scope);
            bool modified=false;
            if(include){
                var existing=new HashSet<int>(q.Raw);
                foreach(int id in tracks){
                    if(existing.Add(id)){q.Raw.Add(id);modified=true;}
                }
            }else{
                var remove=new HashSet<int>(tracks);
                int removed=q.Raw.RemoveAll(id=>remove.Contains(id));
                modified=removed>0;
            }
            if(modified)SavePlaylist(scope,q);
            return true;
        }
        internal bool ClearPlaylist(string scope)
        {
            if(!Active)return false;
            var q=QueueFor(scope);
            if(q.Raw.Count==0)return true;
            q.Raw.Clear();
            SavePlaylist(scope,q);
            return true;
        }
        void PushHistory(QueueState q,int id)
        {
            if(id<=0||id==TarkovDisc.Off)return;
            if(q.History.Count>0&&SameSelection(q.History[q.History.Count-1],id))return;
            q.History.Add(id);
            if(q.History.Count>64)q.History.RemoveAt(0);
        }
        void EnsureShuffleBag(QueueState q,List<int> queue,int current)
        {
            var valid=new HashSet<int>(queue);
            for(int i=q.ShuffleBag.Count-1;i>=0;i--){
                if(!valid.Contains(q.ShuffleBag[i])||(queue.Count>1&&SameSelection(q.ShuffleBag[i],current)))
                    q.ShuffleBag.RemoveAt(i);
            }
            if(q.ShuffleBag.Count>0)return;
            foreach(int id in queue){
                if(queue.Count>1&&SameSelection(id,current))continue;
                q.ShuffleBag.Add(id);
            }
            for(int i=q.ShuffleBag.Count-1;i>0;i--){
                int j=shuffleRng.Next(i+1);
                int tmp=q.ShuffleBag[i];q.ShuffleBag[i]=q.ShuffleBag[j];q.ShuffleBag[j]=tmp;
            }
        }
        bool ShouldAutoAdvance(string scope,int current)
        {
            if(GetPlayMode(scope)==ModeSingle)return false;
            var queue=ActiveQueue(scope);
            if(queue.Count==0)return false;
            if(queue.Count==1&&SameSelection(queue[0],current))return false;
            return true;
        }
        int PeekNextTrack(string scope,int current)
        {
            var queue=ActiveQueue(scope);
            if(queue.Count==0)return 0;
            if(queue.Count==1)return queue[0];
            string pm=GetPlayMode(scope);
            if(pm==ModeShuffle){
                var q=QueueFor(scope);
                EnsureShuffleBag(q,queue,current);
                return q.ShuffleBag.Count>0?q.ShuffleBag[q.ShuffleBag.Count-1]:queue[0];
            }
            int idx=queue.FindIndex(x=>SameSelection(x,current));
            return queue[idx>=0?(idx+1)%queue.Count:0];
        }
        int PopNextTrack(string scope,int current)
        {
            var queue=ActiveQueue(scope);
            if(queue.Count==0)return 0;
            if(queue.Count==1)return queue[0];
            string pm=GetPlayMode(scope);
            if(pm==ModeShuffle){
                var q=QueueFor(scope);
                EnsureShuffleBag(q,queue,current);
                if(q.ShuffleBag.Count==0)return queue[0];
                int last=q.ShuffleBag.Count-1;
                int picked=q.ShuffleBag[last];
                q.ShuffleBag.RemoveAt(last);
                return picked;
            }
            int idx=queue.FindIndex(x=>SameSelection(x,current));
            return queue[idx>=0?(idx+1)%queue.Count:0];
        }
        bool AdvanceAfterEnd(string scope,int current)
        {
            int next=PopNextTrack(scope,current);
            if(next<=0||SameSelection(next,current))return false;
            PushHistory(QueueFor(scope),current);
            return SelectInternal(scope,next,recordHistory:false);
        }
        internal bool NextTrack(string scope)
        {
            if(!Active)return false;
            int current=Pick(scope);
            int next=PopNextTrack(scope,current);
            if(next<=0)return false;
            PushHistory(QueueFor(scope),current);
            return SelectInternal(scope,next,recordHistory:false);
        }
        internal bool PreviousTrack(string scope)
        {
            if(!Active)return false;
            int current=Pick(scope);
            var q=QueueFor(scope);
            while(q.History.Count>0){
                int last=q.History.Count-1;
                int prev=q.History[last];
                q.History.RemoveAt(last);
                if(CanQueue(scope,prev)&&!SameSelection(prev,current))
                    return SelectInternal(scope,prev,recordHistory:false);
            }
            var queue=ActiveQueue(scope);
            if(queue.Count==0)return false;
            int idx=queue.FindIndex(x=>SameSelection(x,current));
            int target=queue[idx>=0?(idx-1+queue.Count)%queue.Count:queue.Count-1];
            return SelectInternal(scope,target,recordHistory:false);
        }
        internal bool Select(string scope,int id)=>SelectInternal(scope,id,recordHistory:true);
        bool SelectInternal(string scope,int id,bool recordHistory)
        {
            if(!Active||!Library.CanSelect(scope,id))return false;
            var cfg=scope==Bridge?home:room;
            if(previewScope==scope){Player.FinishPreview(scope,id);ClearPreview();}
            if(cfg.Value==id)return true;
            if(recordHistory)PushHistory(QueueFor(scope),cfg.Value);
            try{cfg.Value=id;}
            catch(Exception e){Warn("Could not save selection: "+e.Message);return false;}
            Player.Forget(scope);Changed();
            return true;
        }
        bool PreviewAllowed(string scope)=>Active&&scope==area&&Mix.Valid&&(mode=="home"||mode=="inventory"||mode=="lounge");
        internal bool Preview(string scope,int id)
        {
            if(!PreviewAllowed(scope)||!Library.CanSelect(scope,id))return false;
            previewScope=scope;preview=id;Changed();return true;
        }
        internal bool Cancel(string scope)
        {
            if(previewScope!=scope)return false;
            ClearPreview();return true;
        }
        internal bool Commit(string scope)=>previewScope==scope&&preview!=0&&PreviewAllowed(scope)&&Select(scope,preview);
        void ClearPreview(){preview=0;previewScope=null;Changed();}
        internal PlaybackState Snapshot(string scope)
        {
            int id=Pick(scope);
            bool active=area==scope&&Active;
            int current=active?Player.Current:0;
            bool silent=(previewScope==scope&&active?preview:id)==TarkovDisc.Off;
            var playlist=GetPlaylist(scope);
            return new PlaybackState{
                Area=scope,SelectedId=id,SelectedTitle=Library.Title(id),PreviewId=previewScope==scope?preview:0,
                Context=mode,Active=active,CanPreview=PreviewAllowed(scope),PlayingId=current,CurrentTitle=Library.Title(current),
                PendingId=active?Player.Pending:0,Muted=Mix.MusicZero||!Mix.Valid||silent,Playing=active&&Player.Running,
                Seconds=active?Player.Elapsed:0,Length=active?Player.Duration:0,
                PlayMode=GetPlayMode(scope),PlaylistCount=playlist.Length,PlaylistIds=playlist};
        }
        internal bool HandleGame(int id)
        {
            if(!Active)return false;
            if(id!=0&&id!=30156&&id!=30088&&id!=30094)return false;
            if(id==0){game=0;Changed();return false;}
            if(!Links.InLounge||!Library.Available(id==30156?Pick(Lounge):id))return false;
            // 30156 is Ruby's legacy selector theme. Return control to the
            // current lounge record instead, including when entering the UI.
            game=id==30156?0:id;
            if(game!=0&&previewScope==Lounge)ClearPreview();
            Changed();return true;
        }
        internal void Result(ExitStatus status)
        {
            if(!Active)return;
            result=status==ExitStatus.Survived?30016:status==ExitStatus.Killed||status==ExitStatus.MissingInAction?30017:0;
            resultBegun=false;
        }
        static EEftScreenType Screen()
        {
            var manager=EftScreenManager.Instance;
            return manager?.CurrentScreenController?.ScreenType??EEftScreenType.None;
        }
        static bool HideoutWorld()=>Singleton<GameWorld>.Instantiated&&Singleton<GameWorld>.Instance.TryCast<HideoutGameWorld>()!=null;
        static bool Raid()=>Singleton<AbstractGame>.Instantiated&&Singleton<AbstractGame>.Instance.InRaid&&!HideoutWorld();
        static bool Startup(EEftScreenType x)=>x==EEftScreenType.Login||x==EEftScreenType.Welcome||
               x==EEftScreenType.ProfileLoading||x==EEftScreenType.ValidateDeviceId||x==EEftScreenType.SetNickname||
               x==EEftScreenType.SelectPlayerSide||x==EEftScreenType.RestorePassword;
        static bool HideoutPage(EEftScreenType x)=>x==EEftScreenType.Hideout||x==EEftScreenType.HideoutAreaItemsTransfer||
               x==EEftScreenType.HideoutAreaMannequinEquipment||x==EEftScreenType.HideoutCircleOfCultists;
        internal bool LoadingMenu=>!known||mode=="startup"||mode=="hideout-load"||Startup(Screen());
        static bool Trading(EEftScreenType screen)=>screen==EEftScreenType.Trader||screen==EEftScreenType.Traders||
               screen==EEftScreenType.TraderDialog||screen==EEftScreenType.FleaMarket;
        static bool End(EEftScreenType x)=>x==EEftScreenType.ExitStatus||x==EEftScreenType.KillList||
               x==EEftScreenType.SessionStatistics||x==EEftScreenType.SessionExperience||x==EEftScreenType.HealthTreatment;
        static bool SetupScreen(EEftScreenType x)=>x==EEftScreenType.SelectRaidSide||x==EEftScreenType.SelectLocation||
               x==EEftScreenType.MapPoints||x==EEftScreenType.MatchMakerAccept||x==EEftScreenType.Insurance||
               x==EEftScreenType.OfflineRaid||x==EEftScreenType.KeyAccess;
        void SetMode(string value,string scope)
        {
            if(area==scope&&value==mode)return;
            mode=value;area=scope;dirty=true;
            if(preview!=0&&!PreviewAllowed(previewScope))ClearPreview();
        }
        void Native(string state,bool hard=false,bool holdMenu=false)
        {
            SetMode(state,null);
            if(!hard && state=="native" && Player.FadingOut()){
                Mix.Bed(false,false,true);
                return;
            }
            Player.Halt(true,hard,holdMenu);
            Mix.Bed(false,false,true);
            if(hard)Mix.Silence();
        }
        internal void HoldForLoad(string state)
        {
            game=0;menuGap=-1f;Speech.Reset();
            // Cancel previews and both streaming voices, keeping the record's
            // bookmark. The click and other UI sounds must be left alone.
            Native(state,holdMenu:Links.MenuEnabled);
        }
        void ResolveScene()
        {
            if(!Active){if(mode!="disabled")Reset();return;}
            if(Mix.Resolve())Player.Halt(true,holdMenu:Mix.Claimed);
            Tarkov.Sync(Mix.Menu);
            Links.PollHud();
            if(prevZero!=Mix.MusicZero){prevZero=Mix.MusicZero;dirty=true;}
            var screen=Screen();
            bool departing=screen==EEftScreenType.FinalCountdown||screen==EEftScreenType.Reconnect||
                           screen==EEftScreenType.TimeHasCome;
            departing|=screen==EEftScreenType.TransferItemsInRaid||screen==EEftScreenType.Spectator;
            bool leaving=departing||Raid();
            bool gap=screen==EEftScreenType.None||(screen==EEftScreenType.MainMenu&&!Links.BridgeActive);
            bool startup=Startup(screen)||(!known&&(screen==EEftScreenType.None||
                (screen==EEftScreenType.MainMenu&&(!Links.BridgeActive||Links.StartupVisible))));
            bool bunker=HideoutPage(screen);
            // The destination can start its own score as soon as it opens.
            // Do not leave a fading record behind, even with a stale lounge zone.
            if(screen==EEftScreenType.FinalStatistics||screen==EEftScreenType.EventDialog||
               screen==EEftScreenType.IntroVideo||screen==EEftScreenType.CutsceneSubtitles||
               screen==EEftScreenType.Credits){
                Links.SyncBunker(true);
                menuGap=-1f;game=0;Speech.Reset();
                Native("native",true);return;
            }
            if(screen==EEftScreenType.CharacterSelection||screen==EEftScreenType.ScavInventory){
                Links.SyncBunker(true);
                menuGap=-1f;game=0;
                Native("native");return;
            }
            int zone=Links.SyncBunker(leaving||startup||bunker||Trading(screen)||End(screen)||
                                     (screen==EEftScreenType.MainMenu&&Links.BridgeActive));
            if(lastScreen!=screen){
                if(screen==EEftScreenType.Inventory)inventoryAt=Time.unscaledTime;
                lastScreen=screen;
            }
            // Foreground loading wins even if the previous menu is still
            // visible or a saved lounge zone has already been restored.
            // Hideout sets InRaid before its GameWorld can be identified.
            if(!departing&&(!leaving||!Singleton<GameWorld>.Instantiated)&&!End(screen)){
                if(Links.LoadingHideout||(gap&&(mode=="hideout-load"||mode=="hideout"||mode=="drydock"))){
                    HoldForLoad("hideout-load");return;
                }
                if(startup){
                    known=false;HoldForLoad("startup");return;
                }
            }
            // The results screen may already be playing its score while the
            // previous GameWorld is still shutting down.
            Speech.Tick(Mix,Time.unscaledDeltaTime,End(screen)||(!leaving&&zone!=1));
            if(End(screen)){
                game=0;wasRaid=false;
                if(!Mix.Results||result==0){Native("native");return;}
                if(!resultBegun){Player.Halt(false,true);resultBegun=true;}
                SetMode("result",null);Mix.Bed(false,false,true);Player.Tick(result,"result");return;
            }
            // Both Elmo zones use BattleUI. Keep the native bunker bed suppressed
            // during the whole crossing, independently of record playback.
            // Shared pages (settings, inventory, modding...) can also be
            // opened inside the ordinary hideout, without an Elmo zone.
            if(zone==0&&screen!=EEftScreenType.MainMenu&&!Trading(screen)&&
               (mode=="hideout"||mode=="hideout-load"||mode=="drydock")&&HideoutWorld())
                bunker=true;
            if(!leaving&&(zone==1||bunker||(screen==EEftScreenType.BattleUI&&zone==0&&HideoutWorld()))){
                // On a warm entry the overlay can disappear before EFT's
                // two-second stock music fade. Wait for the actual source.
                game=0;Native(zone==1?"drydock":"hideout",holdMenu:Links.MenuEnabled&&Mix.MenuFading);return;
            }
            if((screen==EEftScreenType.BattleUI&&zone!=2)||leaving){
                if(!wasRaid){game=0;Links.Holo=false;wasRaid=true;resultBegun=false;}
                Native("raid",true);return;
            }
            if(zone==2){
                if(!Links.ArcadeOpen)game=0;
                int activeGame=game;
                SetMode(activeGame==0?"lounge":"arcade",Lounge);Mix.Bed(false,false,true);
                PlaySelection(activeGame,activeGame!=0?MusicPlayer.Mini:Lounge);
                return;
            }
            game=0;
            if(!Links.MenuEnabled){Native("native");return;}
            // A page change can briefly detach both controllers. Keep the
            // same streaming voice through that gap, never across raid entry.
            if(!gap)menuGap=-1f;
            if(Trading(screen)){
                // Vendor flow shares the selected home record and its cursor.
                // Only the cabin bed stays on the ship.
                known=true;
                SetMode("trader",Bridge);Mix.Bed(false,false,true);
                PlaySelection(0,Bridge);return;
            }
            if(screen==EEftScreenType.MainMenu&&Links.BridgeActive){
                known=true;result=0;resultBegun=false;wasRaid=false;
                bool map=Links.Holo;
                SetMode(map?"map":"home",Bridge);Mix.Bed(true,map);
                PlaySelection(map?30014:0,map?"prepare":Bridge);return;
            }
            // A modal can hide the bridge for longer than the short controller
            // handoff window. Keep the chosen record for the whole menu session.
            if(known && screen==EEftScreenType.MainMenu){
                SetMode("home",Bridge);Mix.Bed(false);PlaySelection(0,Bridge);return;
            }
            if(gap&&area==Bridge){
                if(menuGap<0)menuGap=Time.unscaledTime;
                Mix.Bed(false);
                if(Time.unscaledTime-menuGap<.75f){
                    bool preparing=mode=="map"||mode=="prepare";
                    PlaySelection(preparing?30014:0,preparing?"prepare":Bridge);
                }else if(!Player.FadingOut()){
                    // No controller owns the screen yet. Keep stock sources
                    // held until the destination has identified itself.
                    Player.Halt(true,holdMenu:true);
                }
                return;
            }
            if(known&&SetupScreen(screen)){
                SetMode("prepare",Bridge);Mix.Bed(false);PlaySelection(30014,"prepare");return;
            }
            if(known&&screen==EEftScreenType.Inventory){
                SetMode("inventory",Bridge);Mix.Bed(false);PlaySelection(0,Bridge);return;
            }
            // The inbox floats over the current page. Both mail attachment
            // buttons switch to the native TransferItems page. Keep the
            // existing bridge record and its playhead, including on the
            // unclaimed-items confirmation. Raid and hideout transfers are
            // separate screen types and keep their original ownership.
            if(known&&(screen==EEftScreenType.TransferItems||screen==EEftScreenType.EditBuild||screen==EEftScreenType.WeaponModding||
                screen==EEftScreenType.Handbook||screen==EEftScreenType.EquipmentBuilds||
                screen==EEftScreenType.Settings||screen==EEftScreenType.OtherPlayerProfile
                ||screen==EEftScreenType.Seasons||screen==EEftScreenType.SeasonsIntro||
                screen==EEftScreenType.SeasonsLeaguesTutorial||screen==EEftScreenType.SeasonsChangeRank||
                screen==EEftScreenType.Expansions||screen==EEftScreenType.NewsHub||screen==EEftScreenType.Browser||
                screen==EEftScreenType.ObtainPrestige||screen==EEftScreenType.ProfileEditor||
                screen==EEftScreenType.DressRoom
                )){
                SetMode("utility",Bridge);Mix.Bed(false);PlaySelection(0,Bridge);return;
            }
            Native("native");
        }
        void PlaySelection(int forced,string bus)
        {
            int selection=Pick(area);
            int id=forced!=0&&selection!=TarkovDisc.Off?forced:selection;
            bool autoQueue=forced==0&&preview==0&&bus==area&&selection!=TarkovDisc.Off&&ShouldAutoAdvance(area,selection);
            if(preview!=0&&PreviewAllowed(previewScope)){id=preview;bus=MusicPlayer.Try;autoQueue=false;}
            else if(id==30027&&mode=="inventory"&&(Links.Refit||Time.unscaledTime-inventoryAt>=.6f)&&Library.Available(30028))
                id=30028;
            int upcoming=autoQueue?PeekNextTrack(area,selection):0;
            Player.Tick(id,bus,autoQueue,upcoming);
            if(autoQueue&&Player.EndReached&&AdvanceAfterEnd(area,selection)){
                int nextSel=Pick(area);
                int nextId=nextSel;
                if(nextId==30027&&mode=="inventory"&&(Links.Refit||Time.unscaledTime-inventoryAt>=.6f)&&Library.Available(30028))
                    nextId=30028;
                Player.Tick(nextId,bus,ShouldAutoAdvance(area,nextSel),PeekNextTrack(area,nextSel));
            }
            if(id==TarkovDisc.Off&&bus==Bridge)homeGood=id;
            if(Player.Current==id&&Player.Running&&bus==area){
                if(area==Bridge)homeGood=Pick(Bridge);else roomGood=Pick(Lounge);
            }
        }
        void DeviceChanged(bool deviceChanged){rebuild=true;}
        internal void OnLateUpdate() => TickLateUpdate();
        internal void OnHostDisable() { if (Ready) Reset(); }
        internal void OnHostDestroy() => TearDown();
        void TickLateUpdate()
        {
            if(!Ready||Time.unscaledTime<faultUntil)return;
            try{
                if(rebuild){
                    rebuild=false;
                    bool held=Mix.Claimed;
                    Player.Halt(true,holdMenu:held);
                    Speech.Reset();
                    Mix.DeviceReset(keepClaim:held);
                    Tarkov.Invalidate();
                    Changed();
                }
                // Lounge sources exist even with the jukebox option turned off.
                if(!Active&&Mix.HasRoutes)Mix.Resolve();
                ResolveScene();
                if(dirty){dirty=false;ElmoMusicApi.Notify(Bridge);ElmoMusicApi.Notify(Lounge);}
                faultStreak=0;
            }
            catch(Exception e){
                if(!fault){fault=true;Warn("Native handoff: "+e);}
                if(++faultStreak>=5){Ready=false;Warn("Native handoff disabled after repeated failures.");}
                else faultUntil=Time.unscaledTime+2f;
                try{Reset();}catch{}
                if(dirty){
                    dirty=false;
                    try{ElmoMusicApi.Notify(Bridge);}catch{}
                    try{ElmoMusicApi.Notify(Lounge);}catch{}
                }
            }
        }
        bool fault;
        int faultStreak;
        float faultUntil;
        void Reset(){
            Links?.Bunker.Release();
            Speech.Reset();menuGap=-1f;
            game=0;preview=0;previewScope=null;area=null;mode="disabled";known=false;result=0;wasRaid=false;
            Player?.Halt(true,true);Mix?.Silence();Mix?.Release();dirty=true;
        }
        void TearDown(){
            Ready=false;
            AudioSettings.OnAudioConfigurationChanged-=DeviceChanged;
            if(ElmoMusicApi.Owner==this)ElmoMusicApi.Detach();
            Speech.Clear();
            Links?.Dispose();Links=null;Player?.Dispose();Player=null;Mix?.Dispose();Mix=null;
            Tarkov?.Dispose();Tarkov=null;
            if(host)UnityEngine.Object.Destroy(host);
        }
    }

    internal static class ElmoAudioBool
    {
        [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Cdecl)]
        delegate byte Bool0Delegate();
        [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Cdecl)]
        delegate byte BoolPtrDelegate(IntPtr self);
        static T Resolve<T>(string icall) where T : Delegate
        {
            IntPtr ptr = Il2CppInterop.Runtime.IL2CPP.il2cpp_resolve_icall(icall);
            return ptr != IntPtr.Zero ? System.Runtime.InteropServices.Marshal.GetDelegateForFunctionPointer<T>(ptr) : null;
        }
        static readonly Bool0Delegate _audioPause = Resolve<Bool0Delegate>("UnityEngine.AudioListener::get_pause");
        static readonly BoolPtrDelegate _isVirtual = Resolve<BoolPtrDelegate>("UnityEngine.AudioSource::get_isVirtual_Injected");
        static readonly BoolPtrDelegate _ignorePause = Resolve<BoolPtrDelegate>("UnityEngine.AudioSource::get_ignoreListenerPause_Injected");
        static bool CallPtr(BoolPtrDelegate fn, UnityEngine.Object obj, bool fallback)
        {
            if (obj == null) return false;
            if (fn == null) return fallback;
            IntPtr native = UnityEngine.Object.MarshalledUnityObject.MarshalNotNull(obj);
            return native != IntPtr.Zero && fn(native) != 0;
        }
        internal static bool AudioListenerPause() => _audioPause != null && _audioPause() != 0;
        internal static bool AudioSourceIsVirtual(AudioSource s) => CallPtr(_isVirtual, s, false);
        internal static bool AudioSourceIgnoreListenerPause(AudioSource s) => CallPtr(_ignorePause, s, false);
    }

    internal static class ElmoAudioCast
    {
        internal static T As<T>(object obj) where T : class
        {
            if (obj == null) return null;
            if (obj is T direct) return direct;
            if (obj is Il2CppInterop.Runtime.InteropTypes.IIl2CppObjectBase il2 &&
                il2.Pointer != IntPtr.Zero &&
                Il2CppInterop.Runtime.Il2CppClassPointerStore<T>.NativeClassPtr != IntPtr.Zero)
                return il2.TryCast<T>();
            return null;
        }
    }
}
