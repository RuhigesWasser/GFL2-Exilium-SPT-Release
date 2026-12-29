using System;
using System.IO;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.MainMenu
{
    // The wardrobe owns equipment and dispatch. Remember a person's last
    // confirmed full choice independently of which seat that person used.
    // This class never calls Assign, SelectAppearance or PreviewWardrobeChoice.
    internal static class BridgeOutfits
    {
        private const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Static;
        private static readonly Dictionary<string,string> History=new Dictionary<string,string>(StringComparer.Ordinal);
        private static bool _read,_failed;
        private static string PathToFile=>Path.Combine(BepInEx.Paths.ConfigPath,"com.gfl2.mainmenuoverhaul.outfits.json");
        private static object _wardrobe;
        private static MethodInfo _equipped;
        private static int _seatFrame=-1;
        private static readonly string[] Seats={
            "self","escort.1","escort.2","escort.3","escort.4","self.scav"
        };
        private static readonly string[] Equipped=new string[Seats.Length];
        internal static string ArtFolder { get; private set; }

        private static object Read(object obj,string key){
            if(obj==null)return null;
            var type=obj.GetType();
            return type.GetField(key,F)?.GetValue(obj)??type.GetProperty(key,F)?.GetValue(obj);
        }
        private static bool Friendly(string slot)=>slot=="self"||slot=="self.scav"||
            (slot!=null && slot.Length==8 && slot.StartsWith("escort.",StringComparison.Ordinal) && slot[7]>='1'&&slot[7]<='4');
        private static bool Person(string key)=>!string.IsNullOrEmpty(key)&&key.StartsWith("gfl2.",StringComparison.Ordinal)
            &&!key.StartsWith("gfl2.commandermale.",StringComparison.OrdinalIgnoreCase)
            &&!key.StartsWith("gfl2.enemy.",StringComparison.OrdinalIgnoreCase);
        private static void Warn(string text,Exception ex){
            if(_failed)return;
            _failed=true;
            Plugin.Log?.LogWarning("[Bridge] "+text+" "+ex.GetBaseException().Message);
        }
        private static void Load()
        {
            if(_read)return;
            _read=true;
            try{
                if(!File.Exists(PathToFile))return;
                var values=Il2CppBridge.DeserializeJson<Dictionary<string,string>>(File.ReadAllText(PathToFile,Encoding.UTF8));
                if(values==null)return;
                foreach(var v in values){
                    if(!Person(v.Key) || v.Value==null || v.Value.Length>144 ||
                       !v.Value.StartsWith(v.Key+".",StringComparison.Ordinal))continue;
                    History[v.Key]=v.Value;
                }
            }catch(Exception e){Warn("Could not read the local outfit history.",e);}
        }
        private static void Write(){
            string file=PathToFile;
            string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                Directory.CreateDirectory(BepInEx.Paths.ConfigPath);
                File.WriteAllText(temp,Il2CppBridge.SerializeJson(History,true),new UTF8Encoding(false));
                if(File.Exists(file))File.Replace(temp,file,null);
                else File.Move(temp,file);
            }catch(Exception ex){Warn("Unable to persist confirmed outfits.",ex);}
            finally{try{if(File.Exists(temp))File.Delete(temp);}catch(IOException){}}
        }
        private static string IdOf(object choice)=>Read(choice,"Id") as string;
        private static string Owner(object choice)=>Read(Read(choice,"Character"),"id") as string;
        private static object Find(object catalog,string key,string raw){
            if(catalog==null || string.IsNullOrEmpty(raw) || !raw.StartsWith(key+".",StringComparison.Ordinal))return null;
            var lookup=catalog.GetType().GetMethod("FindNonSelfPlayable",F,null,new[]{typeof(string)},null);
            var choice=lookup!=null?lookup.Invoke(catalog,new object[]{raw}):(Read(catalog,"choices") as IDictionary)?[raw];
            return Owner(choice)==key ? choice:null;
        }

        // A freshly installed bridge has no history. Seed reads from the
        // current player and friendly seats without changing any settings.
        private static void ReadSeats()
        {
            // A picker can request the same six seats for every portrait. Take
            // one snapshot of the actual assigned pools per frame. Resolving a
            // random actor here would manufacture a saved outfit for an empty seat.
            if(_seatFrame==Time.frameCount)return;
            Array.Clear(Equipped,0,Equipped.Length);
            _seatFrame=Time.frameCount;
            Equipped[0]=Read(_wardrobe,"ChoiceId") as string;
            var assignments=Read(_wardrobe,"Assignments");
            var pool=assignments?.GetType().GetMethod("GetCustomPool",F,null,new[]{typeof(string)},null);
            if(pool==null)return;
            for(int i=1;i<Seats.Length;i++){
                var choices=pool.Invoke(assignments,new object[]{Seats[i]}) as string[];
                if(choices!=null && choices.Length>0)Equipped[i]=choices[0];
            }
        }
        internal static object Saved(object catalog,string key)
        {
            if(!Person(key))return null;
            Load();
            try{
                if(History.TryGetValue(key,out var raw)){
                    var remembered=Find(catalog,key,raw);
                    if(remembered!=null)return remembered;
                }
                ReadSeats();
                foreach(string rawId in Equipped){
                    var found=Find(catalog,key,rawId);
                    if(found!=null)return found;
                }
            }catch(Exception ex){Warn("Cannot resolve an existing wardrobe assignment.",ex);}
            return null;
        }

        // Only the ordinary friendly picker calls these overrides. Selecting
        // an outfit drawer, a specific modular part or an enemy is untouched.
        private static bool FriendlyPicker(object page){
            return Plugin.CfgEnableOverhaul?.Value==true && Friendly(Read(page,"activeSlotKey") as string) &&
                string.Equals(Read(page,"screenState")?.ToString(),"L2_CharPicker",StringComparison.Ordinal);
        }
        private static void RestoreSelection<T>(object __instance,object __0,ref T __result) where T:class
        {
            try{
                if(__result==null||!FriendlyPicker(__instance))return;
                var remembered=Saved(Read(_wardrobe,"catalog"),Read(__0,"id") as string);
                if(remembered is T valid)__result=valid;
            }catch(Exception ex){Warn("Picker keeps its native default.",ex);}
        }
        private static void RestoreCard<T>(object __instance,object __0,ref T __1) where T:class
        {
            try{
                if(!FriendlyPicker(__instance))return;
                var remembered=Saved(Read(_wardrobe,"catalog"),Read(__0,"id") as string);
                if(Read(remembered,"Skin") is T skin)__1=skin;
            }catch(Exception ex){Warn("Card keeps its current artwork.",ex);}
        }

        private static void BeforeCommit(object __instance,string __0,out object __state){
            __state=null;
            if(Plugin.CfgEnableOverhaul?.Value!=true || !Friendly(__0))return;
            try{__state=_equipped.Invoke(__instance,new object[]{__0});}
            catch(Exception ex){Warn("Previous wardrobe selection unavailable.",ex);}
        }
        private static void AfterCommit(object __instance,string __0,object __1,object __state)
        {
            if(Plugin.CfgEnableOverhaul?.Value!=true || !Friendly(__0) || __1==null)return;
            try{
                _seatFrame=-1;
                var active=_equipped.Invoke(__instance,new object[]{__0});
                if(active==null || IdOf(active)!=IdOf(__1))return;
                Load();
                bool dirty=false;
                void Remember(object choice,bool replace){
                    string key=Owner(choice),id=IdOf(choice);
                    if(!Person(key) || string.IsNullOrEmpty(id) || !id.StartsWith(key+".",StringComparison.Ordinal))return;
                    if(History.TryGetValue(key,out var prior) && (!replace || prior==id))return;
                    History[key]=id;dirty=true;
                }
                // Preserve an existing outfit when its last seat is reassigned.
                Remember(__state,false);
                Remember(active,true);
                if(dirty)Write();
            }catch(Exception ex){Warn("Outfit commit could not be read back.",ex);}
        }

        internal static void Install(Harmony h)
        {
            if(!IL2CPPChainloader.Instance.Plugins.TryGetValue("local.gfl2.destroyerappearance",out var plugin)||plugin.Instance==null)return;
            _wardrobe=plugin.Instance;
            ArtFolder=Path.Combine(Path.GetDirectoryName(plugin.Location),"WardrobeUI");
            var type=_wardrobe.GetType().Assembly.GetType("Gfl2.Destroyer.WardrobePage");
            var commit=type?.GetMethod("ApplyChoiceToSlot",F);
            _equipped=type?.GetMethod("ResolveCurrentEquippedChoiceForSlot",F);
            var first=type?.GetMethod("FirstVariantChoice",F);
            var thumb=type?.GetMethod("HeadTexture",F);
            if(commit==null || commit.GetParameters().Length!=4 || _equipped==null ||
               first==null || first.GetParameters().Length!=2 || !first.ReturnType.IsClass)
                throw new MissingMethodException("Wardrobe assignment contract changed");
            h.Patch(commit,new HarmonyMethod(typeof(BridgeOutfits),nameof(BeforeCommit)),
                new HarmonyMethod(typeof(BridgeOutfits),nameof(AfterCommit)));
            h.Patch(first,postfix:new HarmonyMethod(typeof(BridgeOutfits).GetMethod(nameof(RestoreSelection),F).MakeGenericMethod(first.ReturnType)));
            if(thumb!=null&&thumb.GetParameters().Length==2 && thumb.GetParameters()[1].ParameterType.IsClass)
                h.Patch(thumb,prefix:new HarmonyMethod(typeof(BridgeOutfits).GetMethod(nameof(RestoreCard),F).MakeGenericMethod(thumb.GetParameters()[1].ParameterType)));
            Plugin.Log?.LogInfo("[Bridge] Friendly wardrobe commit and per-doll selection connected.");
        }
    }

    internal sealed partial class BridgeSceneStage
    {
        private string _previewRole;
        internal string CurrentPortraitId=>_adjutantActor?.ChoiceId;
        private string ResolveRole(object catalog,string raw)
        {
            // Support both 2.1 costume keys and the new character-only keys.
            if(raw==FollowPmcKey || string.IsNullOrEmpty(raw)){
                var app=_daType?.GetField("Instance",AllFlags)?.GetValue(null);
                string pmc=app==null?null:app.GetType().GetProperty("ChoiceId",AllFlags)?.GetValue(app)as string;
                string current=DollChoice(catalog,pmc,out _);
                if(current!=null)return current;
                raw=DefaultDoll;
            }
            // A legacy costume key is only a way to identify the doll. The
            // wardrobe's committed choice always owns her costume and parts.
            var key=DollId(catalog,raw)??raw;
            string saved=RememberedLook(catalog,key);
            if(saved!=null)return saved;
            var people=catalog.GetType().GetProperty("PlayableCharacters",AllFlags)?.GetValue(catalog) as IEnumerable;
            if(people!=null)foreach(var ch in people){
                if(!IsBridgeDoll(ch))continue;
                var id=ch.GetType().GetField("id",AllFlags)?.GetValue(ch)as string;
                if(id!=key && !key.StartsWith(id+".",StringComparison.Ordinal))continue;
                var first=(id==key?null:RememberedLook(catalog,id))??FirstLook(ch,id);
                if(first!=null)return first;
            }
            var fallback=ResolveAdjutant(catalog,DefaultDoll);
            return RememberedLook(catalog,DollId(catalog,fallback))??fallback;
        }
        private static string RememberedLook(object catalog,string key){
            var saved=BridgeOutfits.Saved(catalog,key);
            return saved?.GetType().GetProperty("Id",AllFlags)?.GetValue(saved) as string;
        }
        private static string FirstLook(object ch,string key){
            var skins=ch.GetType().GetField("skins",AllFlags)?.GetValue(ch) as Array;
            if(skins==null)return null;
            foreach(var sk in skins){
                if(sk==null)continue;
                string sid=sk.GetType().GetField("id",AllFlags)?.GetValue(sk) as string;
                var v=sk.GetType().GetField("variants",AllFlags)?.GetValue(sk) as Array;
                if(v==null || v.Length<1 || string.IsNullOrEmpty(sid))continue;
                var first=v.GetValue(0);
                return key+"."+sid+"."+(first?.GetType().GetField("id",AllFlags)?.GetValue(first)as string??"default");
            }
            return null;
        }
        internal void PreviewRole(string role){
            _previewRole=role;
            if(IsLoaded && StageRoot && StageRoot.activeInHierarchy)ForceRefreshDolls();
        }
    }
}
