using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using BepInEx.Logging;
using EFT;
using SPT.Common.Http;
using UnityEngine;

namespace Gfl2.Destroyer
{
    // Shared SPT backend, not a peer-specific Fika packet. Both preview equipment
    // IDs and world profile IDs identify the same appearance without changing gear.
    internal sealed class AppearanceSync
    {
        internal const string ModelId="gfl2.destroyer.cn29186";
        [Serializable] internal sealed class Selection { public string profileId,equipmentId,model; }
        [Serializable] internal sealed class Escort { public string profileId,equipmentId,nickname; public int seat; }
        [Serializable] private sealed class Snapshot { public int protocol;public long revision;public string error,selfProfileId;public Selection[] players;public Escort[] escorts; }
        [Serializable] private sealed class Publish { public int protocol=1;public string model,scavModel; }
        private readonly Dictionary<string,Selection> profiles=new Dictionary<string,Selection>(StringComparer.Ordinal);
        private readonly Dictionary<string,Selection> equipment=new Dictionary<string,Selection>(StringComparer.Ordinal);
        private readonly Dictionary<string,Escort> escortProfiles=new Dictionary<string,Escort>(StringComparer.Ordinal);
        private readonly Dictionary<string,Escort> escortEquipment=new Dictionary<string,Escort>(StringComparer.Ordinal);
        private readonly Dictionary<string,Escort> localEscortProfiles=new Dictionary<string,Escort>(StringComparer.Ordinal);
        private readonly Dictionary<string,Escort> localEscortEquipment=new Dictionary<string,Escort>(StringComparer.Ordinal);
        private readonly ManualLogSource log;
        private Task<string> pending;
        private double next;
        private double lastImmediateSync;
        private string sentProfile,sentModel,sentScavModel;
        private string lastEscortSignature="";
        private bool warned;
        private long revision=-1;
        internal bool Available {get;private set;}
        internal string SelfProfileId {get;private set;}
        internal bool IsPending {get{return pending!=null&&!pending.IsCompleted;}}
        internal AppearanceSync(ManualLogSource logger){log=logger;}
        internal string Resolve(string profileId,string equipmentId){
            Selection value;
            // Use equipment as a surrogate only for a preview with no profile ID.
            // A known other profile (including a bot with copied gear) must not inherit a human registration.
            if(!string.IsNullOrEmpty(profileId))return profiles.TryGetValue(profileId,out value)?value.model:null;
            return !string.IsNullOrEmpty(equipmentId)&&equipment.TryGetValue(equipmentId,out value)?value.model:null;
        }
        internal string ProfileForEquipment(string equipmentId){
            if(string.IsNullOrEmpty(equipmentId))return null;
            if(escortEquipment.TryGetValue(equipmentId,out var escort))return escort.profileId;
            if(localEscortEquipment.TryGetValue(equipmentId,out var localEsc))return localEsc.profileId;
            return equipment.TryGetValue(equipmentId,out var player)?player.profileId:null;
        }
        internal Escort FindEscort(string profileId,string equipmentId){
            Escort escort;
            if(!string.IsNullOrEmpty(profileId)){
                if(escortProfiles.TryGetValue(profileId,out escort))return escort;
                if(localEscortProfiles.TryGetValue(profileId,out escort))return escort;
                return null;
            }
            if(!string.IsNullOrEmpty(equipmentId)){
                if(escortEquipment.TryGetValue(equipmentId,out escort))return escort;
                if(localEscortEquipment.TryGetValue(equipmentId,out escort))return escort;
            }
            return null;
        }
        internal void RegisterLocalEscortImmediate(string profileId,string equipmentId,string nickname,int seat){
            if(string.IsNullOrEmpty(profileId))return;
            var e=new Escort{profileId=profileId,equipmentId=equipmentId??"",nickname=nickname??"",seat=seat};
            localEscortProfiles[profileId]=e;
            escortProfiles[profileId]=e;
            if(!string.IsNullOrEmpty(equipmentId)){
                localEscortEquipment[equipmentId]=e;
                escortEquipment[equipmentId]=e;
            }
        }
        internal void Invalidate(){next=0;sentModel=null;sentScavModel=null;}
        internal void RequestImmediateSync(Profile profile,string selected,string scavSelected=""){
            double now=Time.unscaledTimeAsDouble;
            if(now-lastImmediateSync<0.75)return;
            lastImmediateSync=now;
            next=0;
            if(profile==null||pending!=null)return;
            string id=profile.Id,model=selected??"",scavModel=scavSelected??"";
            pending=RequestHandler.PostJsonAsync("/character-appearance/v1/sync",Newtonsoft.Json.JsonConvert.SerializeObject(new Publish{model=model,scavModel=scavModel}));
            bool inBattleRaid=Comfort.Common.Singleton<GameWorld>.Instantiated&&!Gfl2Cast.Is<HideoutGameWorld>(Comfort.Common.Singleton<GameWorld>.Instance);
            sentProfile=id;sentModel=model;sentScavModel=scavModel;next=now+(inBattleRaid?20.0:8.0);
        }
        internal bool Tick(Profile profile,string selected,string scavSelected=""){
            bool changed=false;
            if(pending!=null&&pending.IsCompleted){
                try{
                    string json=pending.GetAwaiter().GetResult();
                    var state=Newtonsoft.Json.JsonConvert.DeserializeObject<Snapshot>(json);
                    if(state==null||state.protocol!=1||state.players==null||!string.IsNullOrEmpty(state.error))throw new InvalidOperationException("Appearance registry is unavailable.");
                    Available=true;
                    SelfProfileId=state.selfProfileId;
                    // Group membership changes independently of selections.json.
                    escortProfiles.Clear();escortEquipment.Clear();
                    var escortSigList=new List<string>(state.escorts!=null?state.escorts.Length:0);
                    if(state.escorts!=null)foreach(var escort in state.escorts){
                        if(escort==null||string.IsNullOrEmpty(escort.profileId))continue;
                        escortProfiles[escort.profileId]=escort;
                        if(!string.IsNullOrEmpty(escort.equipmentId))escortEquipment[escort.equipmentId]=escort;
                        escortSigList.Add(escort.profileId+"|"+(escort.equipmentId??"")+"|"+escort.seat+"|"+(escort.nickname??""));
                    }
                    escortSigList.Sort(StringComparer.Ordinal);
                    string escortSig=string.Join(";",escortSigList);
                    if(escortSig!=lastEscortSignature){
                        lastEscortSignature=escortSig;
                        changed=true;
                    }
                    if(state.revision!=revision){
                        profiles.Clear();equipment.Clear();
                        foreach(var item in state.players){
                            if(item==null||string.IsNullOrEmpty(item.profileId)||string.IsNullOrEmpty(item.model))continue;
                            profiles[item.profileId]=item;
                            if(!string.IsNullOrEmpty(item.equipmentId))equipment[item.equipmentId]=item;
                        }
                        revision=state.revision;changed=true;
                    }
                }catch(Exception e){
                    Available=false;next=Time.unscaledTimeAsDouble+30;
                    if(!warned){warned=true;log.LogWarning("Shared appearance service not available; local appearance remains usable. Install CharacterAppearance.Server on the shared SPT server. "+e.GetBaseException().Message);}
                }
                pending=null;
            }
            if(profile==null||pending!=null)return changed;
            string id=profile.Id,model=selected??"",scavModel=scavSelected??"";
            bool selectionChanged=id!=sentProfile||model!=sentModel||scavModel!=sentScavModel;
            if(!selectionChanged&&Time.unscaledTimeAsDouble<next)return changed;
            // RequestHandler's asynchronous API never blocks the Unity render thread.
            pending=RequestHandler.PostJsonAsync("/character-appearance/v1/sync",Newtonsoft.Json.JsonConvert.SerializeObject(new Publish{model=model,scavModel=scavModel}));
            bool inBattleRaid=Comfort.Common.Singleton<GameWorld>.Instantiated&&!Gfl2Cast.Is<HideoutGameWorld>(Comfort.Common.Singleton<GameWorld>.Instance);
            sentProfile=id;sentModel=model;sentScavModel=scavModel;next=Time.unscaledTimeAsDouble+(inBattleRaid?20.0:8.0);
            return changed;
        }
    }
}
