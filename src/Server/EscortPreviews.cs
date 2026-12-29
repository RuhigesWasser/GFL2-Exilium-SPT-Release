using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using SPTarkov.Common.Models.Logging;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;

namespace Gfl2.CharacterAppearance.Server
{
    public sealed record EscortPreview(string profileId,string equipmentId,string nickname,int seat);

    // Optional MCS API. Resolve lazily, after SPT loads the mods. Query only
    // this authenticated leader's hires and group, never an account supplied by the client.
    internal sealed class EscortPreviews
    {
        private readonly IServiceProvider services;
        private readonly ISptLogger<AppearanceRegistry> log;
        private readonly object gate=new();
        private bool bound,warned;
        private Func<MongoId,List<SptProfile>>? hires,group;

        internal EscortPreviews(IServiceProvider services,ISptLogger<AppearanceRegistry> log){
            this.services=services;this.log=log;
        }
        private Func<MongoId,List<SptProfile>> Bind(Assembly assembly,string typeName,string methodName){
            var type=assembly.GetType("MiyakoCarryService.Server.Controllers."+typeName,true)!;
            var target=services.GetService(type)??throw new InvalidOperationException(typeName+" is unavailable");
            return type.GetMethod(methodName,new[]{typeof(MongoId)})!.CreateDelegate<Func<MongoId,List<SptProfile>>>(target);
        }
        internal EscortPreview[] Read(MongoId leader){
            lock(gate){
                try{
                    if(!bound){
                        var assembly=AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a=>a.GetName().Name=="Himesamanoyume.MiyakoCarryServiceServer");
                        if(assembly!=null){
                            hires=Bind(assembly,"ProfileController","GetAllMcsBotPlayerProfileByBossId");
                            group=Bind(assembly,"RaidController","GetAllGroupMemberProfiles");
                        }
                        bound=true;
                    }
                    if(hires==null||group==null)return Array.Empty<EscortPreview>();
                    var owned=hires(leader);
                    if(owned.Count==0)return Array.Empty<EscortPreview>();
                    var active=group(leader);
                    var result=new List<EscortPreview>(owned.Count*2);
                    AddSide(result,owned,active,p=>p.CharacterData?.PmcData);
                    AddSide(result,owned,active,p=>p.CharacterData?.ScavData);
                    return result.ToArray();
                }catch(Exception e){
                    if(!warned){log.Warning("Could not read Miyako's wardrobe preview roster.",e);warned=true;}
                    return Array.Empty<EscortPreview>();
                }
            }
        }
        private static void AddSide(List<EscortPreview> result,List<SptProfile> owned,List<SptProfile> active,Func<SptProfile,PmcData?> side){
            // MCS 1.1.4 assigns radio callsigns 5+ in ascending raid profile ID order.
            var groupIds=active.Select(p=>side(p)?.Id?.ToString()).OfType<string>()
                .Distinct(StringComparer.Ordinal).OrderBy(id=>id,StringComparer.Ordinal).ToList();
            foreach(var hire in owned){
                var profile=side(hire);
                string? id=profile?.Id?.ToString();
                if(string.IsNullOrEmpty(id))continue;
                int seat=groupIds.IndexOf(id)+1;
                result.Add(new EscortPreview(id,profile?.Inventory?.Equipment?.ToString()??"",profile?.Info?.Nickname??"",seat));
            }
        }
    }
}
