using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SPT.Common.Http;
using UnityEngine;
using UnityEngine.UI;
using static Gfl2.Destroyer.LockerDraw;

namespace Gfl2.Destroyer
{
    // Reads the active server contract. The wardrobe does not own tiers, skill rules or material deductions.
    internal sealed partial class WardrobePage
    {
        private enum GrowthPane { Frame, Fixed, Common, Role }
        private GrowthPane growthPane;
        private bool growthSubpage;
        private int growthSeat, commonSlot;
        private string growthChar, growthError, keyQuery="", commonFocus="";
        private bool onlyUnlocked;
        private JObject rosterData, growthData;
        private Task<string> growthJob;
        private string growthRequest, growthReceipt;
        private float growthSentAt;
        private bool growthWarned;
        private RectTransform growthCanvas, commonEntries, commonPreview;
        private int gearPage;
        private bool GrowthBusy => growthJob!=null;
        private bool CanGrow => growthData!=null && rosterData!=null && growthError==null && !GrowthBusy &&
            string.Equals((string)rosterData["progressionMode"],"ExiliumProgression",StringComparison.OrdinalIgnoreCase);
        private static readonly string[] GrowthTabs={"素体与专武","专属固键","心智共键","职业升级"};
        private static readonly string[] GrowthIcons={"body","core","link","role"};
        private static readonly string[] AxisNames={"frame","fixed","","role"};
        private static readonly BindingFlags GrowthBinding=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
        private static Type GrowthApiType
        {
            get {
                if(BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue("local.gfl2.exiliumprogression",out var info) && info?.Instance!=null)
                    return info.Instance.GetType().Assembly.GetType("Gfl2.ExiliumProgression.Client.ExiliumSquadGrowthUI");
                return null;
            }
        }
        private static T GrowthInfo<T>(string method,object param,T fallback)
        {
            try
            {
                var f=GrowthApiType?.GetMethod(method,GrowthBinding);
                if(f!=null && f.IsStatic && f.Invoke(null,new[]{param}) is T value)return value;
            }
            catch(Exception){}
            return fallback;
        }
        private static bool GrowthFree
        {
            get {
                try {
                    if(!BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue("local.gfl2.exiliumprogression",out var info) || info?.Instance==null)return false;
                    var property=info.Instance.GetType().GetField("CfgVeteranFreeUpgrade",GrowthBinding);
                    return (property?.GetValue(info.Instance) as BepInEx.Configuration.ConfigEntry<bool>)?.Value==true;
                } catch(Exception){return false;}
            }
        }
        private bool GrowthLocked()
        {
            if(!GrowthBusy || growthRequest=="roster")return false;
            Notify("正在等待操作结果，请稍候。");
            return true;
        }
        private int AffinityForDesk=>Mathf.Clamp(plugin.Affinity?.GetLevel(growthChar)??1,1,5);
        private static string ReadName(JToken src,string key,string fallback="")
        {
            var text=(string)src?[key];
            return string.IsNullOrWhiteSpace(text)?fallback:text.Trim();
        }
        private string GrowthName(string key,string fallback="") => ReadName(growthData,key,fallback);
        private int LevelOf(string key,int fallback=1)=>Math.Max(1,(int?)growthData?[key]??fallback);
        private void OpenGrowthDesk(string slot,int seat,WardrobeChoice choice)
        {
            PlayUiSfx(ElmoSfx.PickerTick,.55f);
            EnqueueSystemToast("全队等级","请在整备室切换全队等级","素体、职业与专武同步切换","muted");
            return;
        }
        private void ReleaseGrowthDesk()
        {
            if(growthJob!=null)
            {
                var pending=growthJob;
                if(pending.IsFaulted){var ignored=pending.Exception;}
                else if(!pending.IsCompleted)pending.ContinueWith(t=>{var ignored=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);
            }
            growthJob=null;
            AllChips=Array.Empty<JObject>();
            growthCanvas=commonEntries=commonPreview=null;
            growthChar=null;rosterData=growthData=null;
            growthSubpage=false;
        }
        private bool CorrectGrowthOwner()
        {
            return screenState==RefitScreen.L2_Growth && activeSlotKey=="escort."+growthSeat &&
                ResolveCurrentEquippedChoiceForSlot(activeSlotKey)?.Character?.id==growthChar;
        }
        private void StartGrowth(string request,object payload,string receipt)
        {
            if(GrowthBusy || screenState!=RefitScreen.L2_Growth)return;
            if(!CorrectGrowthOwner()){growthError="此席位的人形已变更，请返回小队重新选择。";growthData=null; RedrawGrowth();return;}
            if(request!="roster" && !CanGrow)return;
            growthError=null;growthRequest=request;growthReceipt=receipt;
            growthWarned=false;growthSentAt=Time.unscaledTime;
            try
            {
                growthJob=RequestHandler.PostJsonAsync("/exilium/v1/growth/"+request,JsonConvert.SerializeObject(payload));
            }
            catch(Exception ex)
            {
                growthData=rosterData=null;
                growthError="无法连接养成服务。请确认本机服务已就绪。";
                Rendering.Plugin.Log?.LogWarning("Refit growth: "+ex.Message);
            }
            if(growthCanvas)RedrawGrowth();
        }
        private void ReloadGrowth()=>StartGrowth("roster",new {protocol=1},null);
        private void PollGrowthDesk()
        {
            if(screenState!=RefitScreen.L2_Growth || growthJob==null)return;
            if(!growthJob.IsCompleted)
            {
                if(!growthWarned && Time.unscaledTime-growthSentAt>10f)
                {
                    growthWarned=true;
                    EnqueueSystemToast("人形养成","等待服务端响应","请勿重复提交。本次响应后将自动同步。","muted");
                }
                return;
            }
            var job=growthJob;growthJob=null;
            try
            {
                var result=JObject.Parse(job.GetAwaiter().GetResult()??"");
                if(!CorrectGrowthOwner())throw new InvalidOperationException("人形已离开该席位");
                if((bool?)result["ok"]!=true)
                {
                    var reason=ReadName(result,"error","服务端未完成操作，请重新同步。");
                    if(growthRequest=="roster"){growthError=reason;rosterData=growthData=null;}
                    else { EnqueueSystemToast("操作未完成",reason,"正在刷新当前状态","muted");ReloadGrowth();return; }
                }
                else if(growthRequest=="roster")
                {
                    if((int?)result["protocol"]!=1)throw new InvalidOperationException("Unsupported growth response");
                    var cards=result["dolls"] as JArray;
                    var doll=cards?.OfType<JObject>().FirstOrDefault(a=>string.Equals((string)a["charId"],growthChar,StringComparison.OrdinalIgnoreCase));
                    rosterData=result;growthData=doll;
                    if(doll==null || string.IsNullOrEmpty(GrowthName("slug")))
                    {
                        growthData=null;growthError="养成名册中没有这位人形。";
                    }
                }
                else
                {
                    string unlocked=ReadName(result,"unlockedCommonKeyName");
                    EnqueueSystemToast("人形养成",growthReceipt??"已保存",unlocked==""?"正在读取最新状态":"新共键 · "+unlocked,"ok");
                    ReloadGrowth();
                    return;
                }
            }
            catch(Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("Refit growth "+growthRequest+": "+e.GetBaseException().Message);
                growthError=growthRequest=="roster"?"无法读取养成名册，请检查成长服务后重试。":"未收到有效回执。请先同步，再决定是否重试。";
                rosterData=growthData=null;
            }
            RedrawGrowth();
        }
        private void RedrawGrowth()
        {
            if(!growthCanvas || screenState!=RefitScreen.L2_Growth)return;
            Clear(growthCanvas);
            commonEntries=commonPreview=null;
            DrawGrowthCards(growthCanvas);
            RefreshTopGantryState();
            PruneImages();
        }

        private void BuildGrowthDesk(RectTransform area)
        {
            Surface(area,"calibration",0,0,LogicW,StageH);
            var stand=Box(area,"GrowthPortrait",18,49,481,688);
            stand.gameObject.AddComponent<RectMask2D>();
            UniformStandeeRaw(stand,"Doll",loungeChoice,481,688,Color.white,desiredTallH:695,desiredTopY:26);
            Surface(area,"footer",0,514,1208,286);
            growthCanvas=Box(area,"GrowthConsole",0,0,LogicW,StageH);
            RedrawGrowth();
        }
        private void DrawGrowthCards(RectTransform root)
        {
            var name=loungeChoice.Character.name;
            var role=GrowthInfo("ClassShortLabel",GrowthName("tacticalClass"),GrowthName("tacticalClass",""));
            if(growthData==null)role="";
            Surface(root,"band",27,604,360,52);
            ConsoleText(root,"Seat","护航 0"+growthSeat+"    /    "+(role==""?"人形养成":role),47,607,308,46,18,ConsolePale);
            var l=ConsoleText(root,"Callsign",name,28,655,440,64,40,Color.white);
            AddCrispShadow(l,Color.black);
            ConsoleText(root,"Squad",GrowthName("squadName",loungeChoice.Skin?.name??"")+"     契合度  Lv."+AffinityForDesk,34,724,445,34,16,ConsoleSoft);
            ConsoleText(root,"DeskName","人形养成",510,16,204,52,29,Color.white);
            bool pure=rosterData!=null && ReadName(rosterData,"progressionMode")!="ExiliumProgression";
            string status=GrowthBusy?"正在同步…":growthError!=null?"同步失败":pure?"纯净模式 · 仅浏览":"仓库  ₽  "+((int?)rosterData?["stashRoubles"]??0).ToString("N0");
            ConsoleText(root,"Balance",status,691,25,335,32,15,pure||growthError!=null?ConsoleAmber:ConsoleSoft,TextAnchor.MiddleRight);
            ConsoleButton(root,"Sync","sub",1056,23,118,37,"refresh","同步",ReloadGrowth,13,!GrowthBusy);
            for(int i=0;i<4;i++)
            {
                var pane=(GrowthPane)i;
                bool selected=pane==growthPane;
                ConsoleButton(root,"GrowthTab_"+i,selected?"grow_on":"grow",510+i*168,83,159,52,GrowthIcons[i],GrowthTabs[i],()=>{
                    growthPane=pane;growthSubpage=false;gearPage=0;
                    PlayUiSfx(ElmoSfx.PickerTick,.65f);
                    RedrawGrowth();
                },15);
            }
            var panel=Box(root,"Detail",510,154,664,438);
            if(growthSubpage){DrawDeploymentDetail(panel);return;}
            if(growthData==null)
            {
                Surface(panel,"slate",0,0,664,438);
                Mark(panel,GrowthBusy?"refresh":"info",300,89,64,ConsoleTeal);
                ConsoleText(panel,"Status",growthError??"正在同步人形资料…",32,171,600,44,19,ConsolePale,TextAnchor.MiddleCenter);
                ConsoleButton(panel,"Retry","secondary",258,250,148,40,"refresh","重新同步",ReloadGrowth,14,!GrowthBusy);
                DeploymentBar(panel,456);
                return;
            }
            if(growthPane==GrowthPane.Common){DrawCommonDesk(panel);return;}
            Surface(panel,"slate",0,0,664,438);
            if(growthPane==GrowthPane.Frame)DrawFrameDesk(panel);
            else if(growthPane==GrowthPane.Fixed)DrawFixedDesk(panel);
            else DrawRoleDesk(panel,role);
            DrawCostPanel(panel);
        }
        private int CurrentTier=>growthPane==GrowthPane.Fixed?LevelOf("fixedKeyTier"):growthPane==GrowthPane.Role?LevelOf("effectiveRoleTier"):LevelOf("effectiveFrameTier");
        private int TierLimit=>growthPane==GrowthPane.Fixed?LevelOf("fixedKeyMaxTier",3):6;
        private void TierHeader(RectTransform parent,string title,int personal)
        {
            int tier=CurrentTier, max=TierLimit;
            ConsoleText(parent,"Heading",title,26,17,413,40,22,ConsolePale);
            ConsoleText(parent,"Level","Lv."+tier+" / "+max,462,16,172,40,22,ConsoleAmber,TextAnchor.MiddleRight);
            for(int i=0;i<max;i++)
            {
                float w=612f/max;
                Image(parent,"Step"+i,26+i*w,67,w-5,6,i<tier?(i<personal?ConsoleAmber:ConsoleTeal):C(59,77,89));
            }
            string mark=GrowthName("fixedKeyId")==""?"本角色尚无专属固键":GrowthName("fixedPrereqHint")==""?"专属槽已装配 · 随人形自动生效":"专属槽已装配 · 达到职业条件后生效";
            string badge=growthPane==GrowthPane.Fixed?mark:personal<tier?
                "个人 Lv."+personal+"    ·    车队保底 Lv."+tier+" 已生效":
                "个人 Lv."+personal+"    ·    车队保底 Lv."+((int?)rosterData["fleetBaselineTier"]??1);
            ConsoleText(parent,"Effective",badge,27,80,610,28,14,ConsoleSoft,TextAnchor.MiddleLeft,false);
        }
        private void DrawFrameDesk(RectTransform parent)
        {
            TierHeader(parent,"素体与专武同步强化",LevelOf("frameTier"));
            var book=plugin.Signatures;
            var doll=book?.Find(growthChar);
            var weapon=doll==null?null:book.Skin(book.Read(doll).skin);
            string weaponName=weapon!=null?CommanderTitle(weapon):GrowthName("weaponLoreName");
            if(weaponName=="" || weaponName=="无")weaponName=weapon==null?"专属武器":CommanderTitle(weapon);
            var card=Box(parent,"IssuedWeapon",26,118,611,134);
            Image(card,"Ink",0,0,611,134,C(9,18,25,218));
            Image(card,"Accent",0,0,3,134,ConsoleTeal);
            Surface(card,"finish_issued",4,4,158,126);
            DrawFinishArt(card,"WeaponArt",weapon,11,13,143,105);
            ConsoleText(card,"Family",GrowthName("weaponClass")+"   /   专武外观     Lv."+CurrentTier,165,13,264,27,14,ConsoleTeal);
            ConsoleText(card,"Model",weaponName,165,43,275,43,21,ConsolePale);
            ConsoleText(card,"Info","升级素体时，专武同步提升",165,90,421,30,14,ConsoleSoft,TextAnchor.MiddleLeft,false);
            bool enabled=(bool?)growthData["useSignatureWeapon"]??true;
            ConsoleButton(card,"ToggleIssue",enabled?"sub_active":"sub",471,35,118,37,null,enabled?"专武已启用":"专武已停用",()=>{
                var slug=GrowthName("slug");
                AskOnDesk(enabled?"停用专武效果":"启用专武效果",
                    "仅影响 "+loungeChoice.Character.name+" 的专武外观与弹药。使用自定义配装时仍保留配发的枪械。",
                    enabled?"确认停用":"确认启用",()=>StartGrowth("toggle-siggun",new {protocol=1,dollSlug=slug,useSignatureWeapon=!enabled},enabled?"专武已停用":"专武已启用"));
            },13,CanGrow);
            var desc=GrowthInfo("DescribeFrameAxis",CurrentTier,"");
            string next=CurrentTier<TierLimit?GrowthInfo("DescribeFrameAxis",CurrentTier+1,""):"";
            ConsoleText(parent,"AtLevel","当前   "+(desc==""?"素体 Lv."+CurrentTier:desc),26,263,612,30,15,ConsolePale);
            ConsoleText(parent,"NextLevel",CurrentTier<TierLimit?"下阶   "+(next==""?"素体 Lv."+(CurrentTier+1):next):"素体与专武已满级",26,294,612,30,15,ConsoleTeal);
            DeploymentBar(parent,348);
        }
        private void DeploymentBar(RectTransform root,float y)
        {
            Image(root,"Division",26,y-10,610,1,BorderBright);
            ConsoleText(root,"LoadoutLabel","出击配装    /    实际配发装备",26,y+1,420,26,13,ConsoleSoft);
            ConsoleText(root,"LoadoutName",EchelonSettings.DescribeSlotLoadoutShort(growthSeat,growthChar),26,y+27,433,37,17,ConsolePale);
            ConsoleButton(root,"Deployment","secondary",488,y+11,148,40,"weapon","更换配装",()=>{growthSubpage=true;RedrawGrowth();},14);
        }
        private void DrawRoleDesk(RectTransform parent,string role)
        {
            TierHeader(parent,"职业专精   /   "+role,LevelOf("roleMasteryTier"));
            var skills=GrowthInfo("RoleSkills",GrowthName("tacticalClass"),Array.Empty<string>());
            if(skills.Length==0)
                V5Paragraph(parent,"NoClass","职业明细需要已加载的养成客户端。当前等级和升级消耗以服务端为准。",34,172,590,104,16,ConsoleSoft);
            for(int i=0;i<Math.Min(6,skills.Length);i++)
            {
                bool on=i<CurrentTier, next=i==CurrentTier;
                float y=115+i*50;
                if(next)Image(parent,"NextMark",15,y,632,47,C(95,63,33,165));
                Image(parent,"Rule",26,y+48,606,1,C(81,101,114,90));
                Mark(parent,on?"check":next?"grow":"lock",26,y+12,22,on?ConsoleTeal:next?ConsoleAmber:ConsoleSoft);
                ConsoleText(parent,"Grade","Lv."+(i+1),60,y,60,46,16,next?ConsoleAmber:on?ConsolePale:ConsoleSoft);
                ConsoleText(parent,"Effect",skills[i],120,y,511,46,15,next?ConsoleAmber:on?ConsolePale:ConsoleSoft,TextAnchor.MiddleLeft,false,12);
            }
        }
        private void DrawFixedDesk(RectTransform parent)
        {
            int tier=CurrentTier;
            string key=GrowthName("fixedKeyName","未登记的固键");
            TierHeader(parent,"专属固键   /   "+key,tier);
            Surface(parent,"dial_orange",18,128,169,169);
            Mark(parent,"core",72,181,61,ConsoleAmber);
            int pct=Mathf.RoundToInt(100f*GrowthScale(tier));
            ConsoleText(parent,"Scale","当前倍率   "+pct+"%",190,124,420,34,19,ConsoleAmber);
            V5Paragraph(parent,"FixedDetail","满级效果    "+GrowthName("fixedKeyDesc","请先同步专属固键资料"),190,167,440,79,16,ConsolePale);
            ConsoleText(parent,"Condition",GrowthName("fixedPrereqHint","仅对本人培养计级，不计车队保底"),190,249,440,33,14,ConsoleSoft);
            Image(parent,"Division",26,309,610,1,BorderBright);
            bool shared=(bool?)growthData["commonKeyUnlocked"]==true;
            string unlocked=shared?"已解锁":"升至 Lv."+TierLimit+" 解锁";
            Mark(parent,"link",31,349,38,ConsoleTeal);
            ConsoleText(parent,"Unlock",unlocked+"   ·   "+GrowthName("commonKeyName","心智共键"),88,321,shared?396:543,36,17,ConsoleTeal);
            V5Paragraph(parent,"KeyEffect",GrowthName(UseMelee?"commonMeleeDesc":"commonGunDesc"),88,361,shared?395:538,59,15,ConsoleSoft);
            if(shared)
                ConsoleButton(parent,"OpenSharedKey","sub_active",509,353,118,37,"link","前往装配",()=>{
                    var unlockedId=GrowthName("commonKeyId");
                    if(unlockedId=="")return;
                    commonFocus=unlockedId;
                    commonSlot=CommonAt(1)==unlockedId || (CommonAt(0)!="" && CommonAt(0)!=unlockedId && CommonAt(1)=="") ? 1 : 0;
                    keyQuery=GrowthName("commonKeyName");
                    onlyUnlocked=false;
                    growthPane=GrowthPane.Common;
                    RedrawGrowth();
                },13);
        }
        private static float GrowthScale(int tier)
        {
            try
            {
                var spec=GrowthApiType?.Assembly.GetType("Gfl2.ExiliumProgression.Shared.DollKeyCatalog");
                var f=spec?.GetMethod("FixedTierScale",GrowthBinding);
                if(f!=null)return (float)f.Invoke(null,new object[]{tier});
            }catch(Exception){}
            return tier>=3?1f:tier==2 ? .75f:.50f;
        }


        private void DrawCostPanel(RectTransform parent)
        {
            int axis=(int)growthPane, tier=CurrentTier;
            string cat=GrowthTabs[axis];
            var costs=rosterData[AxisNames[axis]+"Costs"] as JArray;
            bool max=tier>=TierLimit;
            bool priced=costs!=null && tier>=1 && tier<=costs.Count;
            bool free=GrowthFree;
            bool ready=CanGrow && !max && priced && (growthPane!=GrowthPane.Fixed || GrowthName("fixedKeyId")!="");
            string detail=max?"该项已达到最高等级":!priced?"费用未同步，请刷新":free?"已开启体验模式，本次不扣除材料":(string)costs[tier-1];
            string shortage=!max && priced && !free && CanGrow?NeededMaterial(detail):"";
            if(shortage!="")ready=false;
            var shell=Box(parent,"UpgradeCost",0,452,664,128);
            Surface(shell,"note",0,0,664,128);
            int discount=(int?)rosterData["upgradeDiscountPct"]??0;
            string head=max?"培养完成":"升级消耗"+(discount>0&&!free?"    已优惠 "+discount+"%":"");
            if(shortage!="")head+="    /    "+shortage;
            ConsoleText(shell,"PriceTitle",head,24,14,414,30,15,shortage!=""?ConsoleAmber:ConsoleTeal);
            V5Paragraph(shell,"Details",detail,24,50,411,65,15,ConsolePale,1.08f);
            ConsoleButton(shell,"Upgrade",ready?"recharge":"charge_off",452,39,188,48,max?"check":"grow",
                max?"已满级":shortage!=""?"条件未满足":!CanGrow?(GrowthBusy?"同步中":"仅浏览"):"升至 Lv."+(tier+1),()=>{
                    var slug=GrowthName("slug");string target=loungeChoice.Character.name;
                    string tag=AxisNames[axis];
                    AskOnDesk(target+"   /   "+cat,"Lv."+tier+"    →    Lv."+(tier+1)+"\n"+detail+
                        (free?"":"\n确认后将从仓库扣除所需物资。"),"确认升级",()=>{
                        if((int)growthPane!=axis || CurrentTier!=tier || GrowthFree!=free){ReloadGrowth();return;}
                        StartGrowth("upgrade",new{protocol=1,dollSlug=slug,axis=tag,targetTier=tier+1,dollAffinityLevel=AffinityForDesk,veteranFreeUpgrade=free},target+" · "+cat+" Lv."+(tier+1));
                    });
                },16,ready);
            var materials=rosterData["stashMaterials"];
            int Have(string id)=> (int?)materials?[id]??0;
            var info=growthPane==GrowthPane.Fixed?$"校准模组 {Have("weapon_calib")}      神经电容 {Have("neural_cap")}":
                growthPane==GrowthPane.Role?$"电线束 {Have("wires")}      神经电容 {Have("neural_cap")}      急救模组 {Have("medic_stim")}      首领信物 {Have("boss_tokens")}":
                $"螺丝 {Have("screws")}      芳纶 {Have("aramid")}      防弹复合板 {Have("frame_alloy")}      首领信物 {Have("boss_tokens")}";
            ConsoleText(parent,"Materials","库存    /    "+info,4,589,656,36,14,ConsoleSoft,TextAnchor.MiddleLeft,false);
        }

        // The server owns costs. If a future label is unknown, leave validation to the service.
        private string NeededMaterial(string detail)
        {
            var stash=rosterData["stashMaterials"];
            if(stash==null || string.IsNullOrEmpty(detail))return "";
            var msg=new List<string>();
            foreach(string raw in detail.Split('·'))
            {
                var s=raw.Trim();
                int split=s.LastIndexOf('×');
                if(s.Contains("₽"))
                {
                    if(int.TryParse(new string(s.Where(char.IsDigit).ToArray()),out var price) && ((int?)rosterData["stashRoubles"]) is int funds && funds<price)
                        msg.Add("差 "+(price-funds).ToString("N0")+" ₽");
                    continue;
                }
                if(s.StartsWith("契合度",StringComparison.Ordinal))
                {
                    if(int.TryParse(new string(s.Where(char.IsDigit).ToArray()),out var lv) && AffinityForDesk<lv)msg.Add("需契合度 Lv."+lv);
                    continue;
                }
                if(split<0 || !int.TryParse(s.Substring(split+1).Trim(),out var need))continue;
                string name=s.Substring(0,split).Trim();
                string id=name switch{
                    "螺母/螺丝建材"=>"screws","芳纶纤维布"=>"aramid","素体防弹复合板"=>"frame_alloy",
                    "战地急救/战术模组"=>"medic_stim","高密神经电容"=>"neural_cap","电线束"=>"wires",
                    "专武校准模组"=>"weapon_calib","首领信物"=>"boss_tokens",_=>""
                };
                if(id!="" && ((int?)stash[id]) is int count && count<need)
                    msg.Add("缺"+(id=="screws"?"螺丝":name)+" ×"+(need-count));
            }
            return string.Join("、",msg);
        }

        private bool UseMelee=>GrowthName("tacticalClass")=="vanguard_melee" || GrowthName("weaponClass")=="BLADE";
        private string CommonAt(int slot)
        {
            var equips=growthData?["equippedCommonKeys"] as JArray;
            return equips!=null && slot<equips.Count?((string)equips[slot]??""):"";
        }
        private JObject[] AllChips=Array.Empty<JObject>();
        private JObject Chip(string id)=>AllChips.FirstOrDefault(x=>ReadName(x,"id")==id);
        private string ChipEffect(JObject chip)=>ReadName(chip,UseMelee?"meleeDesc":"gunDesc",ReadName(chip,"description"));
        private void DrawCommonDesk(RectTransform parent)
        {
            Surface(parent,"drawer",0,0,664,508);
            AllChips=(rosterData["ownedCommonKeys"] as JArray)?.OfType<JObject>().Where(c=>ReadName(c,"id")!="")
                    .OrderByDescending(c=>(bool?)c["owned"]==true).ThenBy(c=>ReadName(c,"sourceName"),StringComparer.Ordinal).ToArray()??Array.Empty<JObject>();
            int n=AllChips.Count(c=>(bool?)c["owned"]==true);
            ConsoleText(parent,"Heading","心智共键",25,13,255,36,22,ConsolePale);
            ConsoleText(parent,"Count","已解锁 "+n+" / "+AllChips.Length+"     ·     "+(UseMelee?"近战效果":"持枪效果"),288,17,351,31,14,ConsoleTeal,TextAnchor.MiddleRight);
            for(int i=0;i<2;i++)
            {
                int index=i;
                bool chosen=commonSlot==i;
                var k=Chip(CommonAt(i));
                var b=Box(parent,"CommonSlot_"+i,21+316*i,60,306,64);
                Surface(b,chosen?"selection":"slim",0,0,306,64);
                Mark(b,k==null?"plus":"link",17,17,30,chosen?ConsoleAmber:ConsoleSoft);
                ConsoleText(b,"Socket","槽位 "+(i+1)+(chosen?"    正在编辑":""),59,6,228,23,12,chosen?ConsoleAmber:ConsoleSoft);
                ConsoleText(b,"Installed",ReadName(k,"name","未装配"),58,27,228,31,17,ConsolePale);
                ConsoleTap(b,()=>{commonSlot=index;commonFocus=CommonAt(index);RedrawGrowth();});
            }
            var search=Input(parent,"按共键或人形查找",22,142,216,36,keyQuery,true,s=>{keyQuery=s;RedrawCommonList();});
            var clear=Box(parent,"ClearKeyQuery",204,144,31,32);
            Mark(clear,"close",6,7,18,ConsoleSoft);
            ConsoleTap(clear,()=>{ if(search)search.text=""; });
            ConsoleButton(parent,"OnlyOwned",onlyUnlocked?"sub_active":"sub",245,141,97,37,null,onlyUnlocked?"仅已解锁":"全部共键",()=>{
                onlyUnlocked=!onlyUnlocked;RedrawGrowth();
            },13);
            commonEntries=Box(parent,"KeyOptions",20,190,327,300);
            commonPreview=Box(parent,"KeyDetail",356,144,288,346);
            RedrawCommonList();
            ConsoleText(parent,"Guide","先选槽位，再选共键。同一人形的两个槽位不能使用同名共键。",1,521,659,34,14,ConsoleSoft,TextAnchor.MiddleLeft,false);
            ConsoleText(parent,"Source","每位人形的专属固键升至满级后，解锁对应共键供全队使用。",1,555,659,34,14,ConsoleSoft,TextAnchor.MiddleLeft,false);
        }
        private void RedrawCommonList(float savedY=0)
        {
            if(!commonEntries || !commonPreview)return;
            Clear(commonEntries);
            var list=new LockerList(commonEntries,"Chips",0,0,324,298);
            var needle=keyQuery.Trim();
            var filtered=AllChips.Where(k=>(!onlyUnlocked||(bool?)k["owned"]==true) &&
                (needle==""|| (ReadName(k,"name")+" "+ReadName(k,"sourceName")).IndexOf(needle,StringComparison.OrdinalIgnoreCase)>=0)).ToArray();
            if(!filtered.Any(c=>ReadName(c,"id")==commonFocus))
                commonFocus=ReadName(filtered.FirstOrDefault(c=>ReadName(c,"id")==CommonAt(commonSlot))??filtered.FirstOrDefault(),"id");
            if(filtered.Length==0)
                ConsoleText(list.Content,"Empty",onlyUnlocked?"暂无符合条件的已解锁共键":"未找到共键",8,54,293,64,14,ConsoleSoft,TextAnchor.MiddleCenter);
            int i=0;
            foreach(var entry in filtered)
            {
                string key=ReadName(entry,"id");
                bool selected=key==commonFocus;
                bool owned=(bool?)entry["owned"]==true;
                var row=Box(list.Content,"Chip_"+key,1,i*48,309,45);
                if(selected)Image(row,"Selected",0,0,307,44,C(47,80,83));
                else Image(row,"Divider",4,44,300,1,Border);
                Mark(row,owned?(key==CommonAt(0)||key==CommonAt(1)?"check":"link"):"lock",10,12,20,owned?ConsoleTeal:ConsoleSoft);
                ConsoleText(row,"Key",ReadName(entry,"name"),38,0,158,45,14,selected?Color.white:ConsolePale);
                ConsoleText(row,"Source",ReadName(entry,"sourceName"),195,0,106,45,12,ConsoleSoft,TextAnchor.MiddleRight,false);
                ConsoleTap(row,()=>{commonFocus=key;RedrawCommonList(list.Content.anchoredPosition.y);});
                i++;
            }
            list.SetHeight(Mathf.Max(298,48*i));
            list.Content.anchoredPosition=new Vector2(0,Mathf.Clamp(savedY,0,Math.Max(0,48*i-298)));
            DrawChipPreview();
        }
        private void DrawChipPreview()
        {
            Clear(commonPreview);
            var root=commonPreview;
            var k=Chip(commonFocus);
            var existing=Chip(CommonAt(commonSlot));
            bool unlocked=k!=null && (bool?)k["owned"]==true;
            bool other=k!=null && commonFocus==CommonAt(1-commonSlot);
            bool same=k!=null && commonFocus==CommonAt(commonSlot);
            Image(root,"Fill",0,0,288,346,C(6,14,20,185));
            if(k!=null)
            {
                Surface(root,"dial_aqua",105,5,78,78);
                Mark(root,unlocked?"link":"lock",129,29,30,ConsoleTeal);
                ConsoleText(root,"Name",ReadName(k,"name"),10,81,268,31,18,ConsolePale,TextAnchor.MiddleCenter);
                V5Paragraph(root,"Effect",ChipEffect(k),16,122,255,74,14,ConsolePale,1.12f);
                string status=!unlocked?"解锁条件   "+ReadName(k,"sourceName")+"的「"+ReadName(k,"fixedKeyName","固键")+"」满级":
                    other?"另一槽位已装配此共键":same?"此槽位已使用":"来源   "+ReadName(k,"sourceName");
                V5Paragraph(root,"Result",status,16,200,255,58,13,unlocked&&!other?ConsoleTeal:ConsoleAmber,1.05f);
            }
            else ConsoleText(root,"Empty","从左侧选择一枚共键",8,138,272,42,16,ConsoleSoft,TextAnchor.MiddleCenter);
            ConsoleButton(root,"EquipChip",unlocked&&!same&&!other?"recharge":"charge_off",50,252,188,46,"link",same?"已装配":other?"不可重复":!unlocked?"尚未解锁":"装入槽位 "+(commonSlot+1),
                ()=>ChangeCommon(k),15,CanGrow&&unlocked&&!other&&!same);
            var rm=Box(root,"RemoveChip",49,304,190,37);
            ConsoleText(rm,"Label","卸下本槽共键",0,0,190,37,13,ConsoleSoft,TextAnchor.MiddleCenter);
            ConsoleTap(rm,()=>ChangeCommon(null),CanGrow&&existing!=null);
        }
        private void ChangeCommon(JObject next)
        {
            string id=ReadName(next,"id");
            int index=commonSlot;
            string old=ReadName(Chip(CommonAt(index)),"name","空槽");
            var target=GrowthName("slug");
            var name=ReadName(next,"name","空槽");
            AskOnDesk(next==null?"卸下心智共键":"装配心智共键",loungeChoice.Character.name+"  /  槽位 "+(index+1)+"\n"+old+"    →    "+name,
                next==null?"确认卸下":"确认装配",()=>{
                    commonFocus=id;
                    StartGrowth("equip-chip",new{protocol=1,targetSlug=target,slotIndex=index,chipId=id,targetAffinityLevel=AffinityForDesk},
                        next==null?"已卸下 "+old:"已装配 "+name);
                });
        }

        private void DrawDeploymentDetail(RectTransform panel)
        {
            Surface(panel,"drawer",0,0,664,508);
            ConsoleText(panel,"Title","出击配装    /    0"+growthSeat+" 号位",25,18,471,39,22,ConsolePale);
            ConsoleButton(panel,"BackGear","sub",520,17,118,37,"back","养成",()=>{growthSubpage=false; RedrawGrowth();},14);
            DeploymentBarReadOnly(panel);
            string[] pages={"烙印专武","军械库","复刻装备"};
            for(int i=0;i<3;i++)
            {
                var pageNum=i;
                ConsoleButton(panel,"Gear_"+i,gearPage==i?"sub_active":"sub",23+i*207,121,198,39,null,pages[i],()=>{gearPage=pageNum;RedrawGrowth();},15);
            }
            var cfg=EchelonSettings.GetSlot(growthSeat);
            if(gearPage==0)
            {
                var book=plugin.Signatures;
                var doll=book?.Find(growthChar);
                var art=doll==null?null:book.Skin(book.Read(doll).skin);
                Surface(panel,"finish_issued",24,182,247,197);
                DrawFinishArt(panel,"Type",art,33,196,229,165);
                var sig=EchelonSettings.DescribeDollSignature(growthChar);
                ConsoleText(panel,"Gun","配发    "+sig.GunLabel,281,190,345,48,19,ConsolePale);
                V5Paragraph(panel,"Info","左侧为专武外观。切换到标准配装后，素体强化同步提升专武等级。更换幻化不改变装备。",282,255,337,119,16,ConsoleSoft);
                bool on=cfg.LoadoutMode=="signature";
                ConsoleButton(panel,"DefaultGear",on?"saved":"dispatch",281,381,196,48,"check",on?"已配发":"配发专武",()=>ApplyDeployment("signature",null),16,!on&&!EchelonSettings.IsCapturePending);
            }
            else if(gearPage==1)
            {
                var list=new LockerList(panel,"Presets",24,179,617,305);
                int idx=0;
                foreach(var preset in EchelonSettings.ArmoryCatalog)
                {
                    bool current=cfg.LoadoutMode=="armory"&&cfg.ArmoryWeaponTpl==preset.Id;
                    var row=Box(list.Content,"Preset_"+idx,idx%2*304,idx/2*68,295,63);
                    Surface(row,current?"selection":"slim",0,0,295,63);
                    RawIcon(row,"Icon",ThemeTexture("icon_wpn_"+preset.WeaponClass),15,13,38,38,ConsolePale);
                    ConsoleText(row,"Gun",preset.Name,62,7,219,24,14,ConsolePale);
                    ConsoleText(row,"Ammo",preset.Caliber+(current?"    ·    已配发":""),62,31,219,24,12,ConsoleSoft);
                    var item=preset;
                    ConsoleTap(row,()=>ApplyDeployment("armory",item),!EchelonSettings.IsCapturePending);
                    idx++;
                }
                list.SetHeight((idx+1)/2*68);
            }
            else
            {
                for(int i=0;i<2;i++)
                {
                    bool kit=i==1;
                    var box=Box(panel,kit?"FullKit":"HeldGun",25+i*313,186,302,279);
                    Surface(box,"stock",0,0,302,279);
                    string kind=kit?"kit":"weapon";
                    var mode="captured_"+kind;
                    bool saved=!string.IsNullOrEmpty(kit?cfg.CapturedKitJson:cfg.CapturedWeaponJson);
                    ConsoleText(box,"Title",kit?"全套穿戴":"手持主武器",18,20,262,38,18,ConsolePale);
                    V5Paragraph(box,"Saved",saved?(kit?cfg.CapturedKitSummary:cfg.CapturedWeaponSummary):"尚未录入。录入后将作为本席位的出击装备。",18,75,268,81,14,ConsoleSoft);
                    ConsoleButton(box,"Activate","secondary",74,159,148,40,null,cfg.LoadoutMode==mode?"使用中":"启用已存方案",()=>ApplyDeployment(mode,null),14,saved && cfg.LoadoutMode!=mode && !EchelonSettings.IsCapturePending);
                    ConsoleButton(box,"Capture","recharge",55,208,188,48,"check",EchelonSettings.IsCapturePending?"正在读取…":saved?"重新录入":"录入并使用",
                        ()=>AskOnDesk(kit?"复刻指挥官全套装备":"复刻指挥官主武器","将指挥官当前装备记录到 0"+growthSeat+" 号位，并启用本次快照。此前同类快照将被替换。","确认录入",()=>{
                            if(!CorrectGrowthOwner())return;
                            EchelonSettings.RequestCaptureCurrentLoadout(growthSeat,kind,(ok,msg)=>{if(page)Notify(msg);});
                            RedrawGrowth();
                        }),15,!EchelonSettings.IsCapturePending);
                }
            }
            ConsoleText(panel,"Tip","出击配装随席位保存。人形等级与幻化方案保留。",2,529,650,30,14,ConsoleSoft,TextAnchor.MiddleLeft,false);
        }
        private void DeploymentBarReadOnly(RectTransform parent)
        {
            ConsoleText(parent,"LoadoutName","正在使用    "+EchelonSettings.DescribeSlotLoadoutShort(growthSeat,growthChar),27,67,592,32,16,ConsoleTeal);
        }
        private void ApplyDeployment(string mode,ElmoArmoryPreset preset)
        {
            if(!CorrectGrowthOwner() || EchelonSettings.IsCapturePending)return;
            var slot=EchelonSettings.GetSlot(growthSeat);
            if(slot.LoadoutMode==mode && (preset==null || slot.ArmoryWeaponTpl==preset.Id))return;
            string label=preset?.Name??(mode=="signature"?"烙印专武":mode=="captured_weapon"?"已存主武器":"已存整套装备");
            AskOnDesk("更改 0"+growthSeat+" 号位配装","当前    "+EchelonSettings.DescribeSlotLoadoutShort(growthSeat,growthChar)+"\n改用    "+label,"确认配发",()=>{
                if(!CorrectGrowthOwner())return;
                slot.LoadoutMode=mode;
                if(preset!=null){slot.ArmoryWeaponTpl=preset.Id;slot.ArmoryWeaponLabel=preset.Name;}
                EchelonSettings.Save();
                RedrawGrowth();
                EnqueueSystemToast("配装已更新",label,"0"+growthSeat+" 号位","ok");
            });
        }
    }
}
