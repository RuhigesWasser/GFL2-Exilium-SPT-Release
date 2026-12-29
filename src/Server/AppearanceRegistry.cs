using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services;
using SPTarkov.Server.Core.Utils;

namespace Gfl2.CharacterAppearance.Server
{
    public sealed class AppearanceRequest : IRequestData
    {
        public int protocol {get;set;}
        public string model {get;set;}="";
        public string scavModel {get;set;}="";
    }
    public sealed class Selection
    {
        public string profileId {get;set;}="";
        public string equipmentId {get;set;}="";
        public string model {get;set;}="";
    }
    [Injectable(InjectionType.Singleton)]
    public sealed class AppearanceRegistry
    {
        private readonly SaveServer saves;
        private readonly EscortPreviews escorts;
        private readonly EchelonServerService echelonService;
        private readonly object gate=new object();
        private readonly string file;
        private readonly Dictionary<string,Selection> selections;
        private long revision=DateTime.UtcNow.Ticks;
        public AppearanceRegistry(SaveServer saveServer,EchelonServerService echelon,IServiceProvider services,ISptLogger<AppearanceRegistry> log){
            saves=saveServer;echelonService=echelon;escorts=new EscortPreviews(services,log);
            file=Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)!,"selections.json");
            selections=File.Exists(file)?JsonSerializer.Deserialize<Dictionary<string,Selection>>(File.ReadAllText(file))??new():new();
        }
        public string Sync(MongoId session,AppearanceRequest request){
            if(request.protocol!=1)return JsonSerializer.Serialize(new{protocol=1,error="unsupported protocol",players=Array.Empty<Selection>()});
            string model=request.model??"";
            string scavModel=request.scavModel??"";
            if(model.Length>96||model.Any(c=>!(char.IsAsciiLetterOrDigit(c)||c=='.'||c=='-'||c=='_')))
                return JsonSerializer.Serialize(new{protocol=1,error="invalid model identifier",players=Array.Empty<Selection>()});
            if(scavModel.Length>96||scavModel.Any(c=>!(char.IsAsciiLetterOrDigit(c)||c=='.'||c=='-'||c=='_')))
                return JsonSerializer.Serialize(new{protocol=1,error="invalid scav model identifier",players=Array.Empty<Selection>()});
            // The authenticated session owns its selection. No client-supplied
            // profile or equipment identifier can replace another player's entry.
            // MCS patches GetProfile to return the escort while its warehouse is
            // open. Publish only for the real account, even during that switch.
            if(!saves.ProfileExists(session))return JsonSerializer.Serialize(new{protocol=1,error="profile not ready",players=Array.Empty<Selection>()});
            var actual=saves.GetProfile(session);
            if(actual?.CharacterData?.PmcData?.Id?.ToString()!=session.ToString())
                saves.GetProfiles().TryGetValue(session,out actual);
            var profile=actual?.CharacterData?.PmcData;
            var scavProfile=actual?.CharacterData?.ScavData;
            string? id=profile?.Id.ToString(),equipment=profile?.Inventory?.Equipment.ToString();
            string? scavId=scavProfile?.Id?.ToString(),scavEquipment=scavProfile?.Inventory?.Equipment?.ToString();
            if(string.IsNullOrEmpty(id)||string.IsNullOrEmpty(equipment))return JsonSerializer.Serialize(new{protocol=1,error="profile not ready",players=Array.Empty<Selection>()});
            var mcsRoster=escorts.Read(session);
            var echelonRoster=echelonService.GetActiveSessionEscorts(session);
            var roster=mcsRoster.Length>0&&echelonRoster.Length>0
                ?mcsRoster.Concat(echelonRoster).GroupBy(x=>x.profileId,StringComparer.Ordinal).Select(g=>g.First()).ToArray()
                :(mcsRoster.Length>0?mcsRoster:echelonRoster);
            lock(gate){
                bool changed=false;
                if(model.Length==0){if(selections.Remove(id))changed=true;}
                else if(!selections.TryGetValue(id,out var old)||old.model!=model||old.equipmentId!=equipment){
                    selections[id]=new Selection{profileId=id,equipmentId=equipment,model=model};changed=true;
                }
                if(!string.IsNullOrEmpty(scavId)&&scavId!=id){
                    if(scavModel.Length==0){if(selections.Remove(scavId))changed=true;}
                    else if(!selections.TryGetValue(scavId,out var oldScav)||oldScav.model!=scavModel||oldScav.equipmentId!=(scavEquipment??"")){
                        selections[scavId]=new Selection{profileId=scavId,equipmentId=scavEquipment??"",model=scavModel};changed=true;
                    }
                }
                if(changed){
                    revision++;
                    string temporary=file+".tmp";
                    File.WriteAllText(temporary,JsonSerializer.Serialize(selections));
                    File.Move(temporary,file,true);
                }
                return JsonSerializer.Serialize(new{protocol=1,revision,selfProfileId=id,escorts=roster,players=selections.Values.ToArray()});
            }
        }
    }
    [Injectable(InjectionType.Singleton)]
    public sealed class AppearanceRouter : StaticRouter
    {
        public AppearanceRouter(JsonUtil json,AppearanceRegistry registry):base(json,new RouteAction[]{
            new RouteAction<AppearanceRequest>("/character-appearance/v1/sync",(url,request,session,output,cancellation)=>new ValueTask<string>(registry.Sync(session,request)))
        }){}
    }

    // Runs after GFLVoices (PostDBModLoader + 2) and before database cutoff:
    // 1) Strips civilian Scav_1..6 voices from Raiders (pmcbot) so Raiders only speak military USEC/BEAR lines through B3 helmet DSP.
    // 2) Keeps AI USEC, ExUSEC and BEAR bot tables on authentic male EFT voices while preserving all custom voices for player & escorts.
    [Injectable(TypePriority = 200500)]
    public sealed class EnemyBotVoiceSanitizer : IOnLoad
    {
        private static readonly HashSet<string> NativeUsecVoices=new(StringComparer.OrdinalIgnoreCase){
            "5fc1223595572123ae7384a3","5fc614f40b735e7b024c76e9","5fc615110b735e7b024c76ea",
            "6284d6a28e4092597733b7a6","6284d6ab8e4092597733b7a7","668677330ae95580780867c6","684696e8199c6a77dc0f9bc8",
            "690d4eda458927196f0775f8","6a1d7767b27e39cbd4054a37","6a57a9a7115aad3e1c000e30"
        };
        private static readonly HashSet<string> NativeBearVoices=new(StringComparer.OrdinalIgnoreCase){
            "5fc1221a95572123ae7384a2","5fc50bddb4965a7a2f48c5af","5fc614da00efd824885865c2",
            "6284d67f8e4092597733b7a4","6284d6948e4092597733b7a5","6846990ed5d969efe3078408",
            "690d4eef8cef6e31cb0d7b88","6a57a87c86d1b3f59a039fbd","6abc1725b750ab704b028037"
        };
        private static readonly HashSet<string> NativeRaiderVoices=new(StringComparer.OrdinalIgnoreCase){
            "5fc1221a95572123ae7384a2","5fc1223595572123ae7384a3","5fc50bddb4965a7a2f48c5af",
            "5fc614da00efd824885865c2","5fc614f40b735e7b024c76e9","5fc615110b735e7b024c76ea"
        };
        private readonly BotTable botTable;
        private readonly ISptLogger<EnemyBotVoiceSanitizer> logger;
        public EnemyBotVoiceSanitizer(BotTable botTable,ISptLogger<EnemyBotVoiceSanitizer> logger){
            this.botTable=botTable;
            this.logger=logger;
        }
        public Task OnLoadAsync(CancellationToken cancellationToken){
            cancellationToken.ThrowIfCancellationRequested();
            var types=botTable?.Types;
            if(types==null)return Task.CompletedTask;
            int removed=0;
            removed+=RestrictVoices(types,"pmcbot",NativeRaiderVoices);
            removed+=RestrictVoices(types,"usec",NativeUsecVoices);
            removed+=RestrictVoices(types,"pmcusec",NativeUsecVoices);
            removed+=RestrictVoices(types,"exusec",NativeUsecVoices);
            removed+=RestrictVoices(types,"bear",NativeBearVoices);
            removed+=RestrictVoices(types,"pmcbear",NativeBearVoices);
            if(removed>0)
                logger.Info($"[GFL2-CharacterAppearance] Sanitized {removed} non-military/custom voice entries from Raider/USEC/ExUSEC/BEAR AI bot pools.");
            return Task.CompletedTask;
        }
        private static int RestrictVoices(IDictionary<string,SPTarkov.Server.Core.Models.Eft.Common.Tables.BotType?> types,string roleKey,HashSet<string> allowed){
            if(!types.TryGetValue(roleKey,out var bt)||bt?.BotAppearance?.Voice==null)return 0;
            var voiceDict=bt.BotAppearance.Voice;
            var toRemove=voiceDict.Keys.Where(k=>!allowed.Contains(k.ToString())).ToList();
            if(toRemove.Count==0||toRemove.Count>=voiceDict.Count)return 0;
            foreach(var k in toRemove)voiceDict.Remove(k);
            return toRemove.Count;
        }
    }
}
