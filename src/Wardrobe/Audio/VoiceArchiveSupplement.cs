using System;
using System.Collections.Generic;

namespace Gfl2.Destroyer
{
    // Manual playback only. Wave captions follow the original lines.
    // Radio subtitles stay in subtitles-zh.
    // Do not put these in sourcePhrases or any random raid/standby pool.
    internal static class VoiceArchiveSupplement
    {
        internal readonly struct Take
        {
            internal readonly string File, Title, Caption, RadioSpeaker;
            internal Take(string file, string title, string caption, string radioSpeaker = null)
            {
                File = file;
                Title = title;
                Caption = caption;
                RadioSpeaker = radioSpeaker;
            }
        }

        // The card quotes the original Obtain line, not the raid greeting.
        // Resolve by character because several bank names differ from character slugs.
        internal static readonly Dictionary<string, Take> Arrival =
            new Dictionary<string, Take>(StringComparer.Ordinal)
        {
            ["gfl2.agent.cn29186"] = new Take("Archive/JP/VO_Agent_Obtain.wav", "入列报到", "让您久等了，主人。代理人，再次响应您的召唤。"),
            ["gfl2.alva.cn29186"] = new Take("Archive/JP/VO_Alva_Obtain.wav", "入列报到", "埃芙向您报到，指挥官……过去的AN94已经不在了，但我会用新的名字，新的身份，继续为您与公理而战。"),
            ["gfl2.andoris.cn29186"] = new Take("Archive/JP/VO_Andoris_Obtain.wav", "入列报到", "终于见到您了，指挥官。404的大家都和我说起过您哦，与您共事，我很期待呢。"),
            ["gfl2.asteria.cn29186"] = new Take("Archive/JP/VO_Asteria_Obtain.wav", "入列报到", "终于轮到我了吗？指挥官，很荣幸能再次与您并肩作战。请像从前一样，毫不犹豫地对我下达命令吧。"),
            ["gfl2.balthilde.cn29186"] = new Take("Archive/JP/VO_Balthilde_Obtain.wav", "入列报到", "你眼中的破铜烂铁，对我来说不是垃圾，而是宝藏。"),
            ["gfl2.basti.cn29186"] = new Take("Archive/JP/VO_Basti_Obtain.wav", "入列报到", "Darling！捉迷藏结束了哦，我终于找到你了！"),
            ["gfl2.biyoca.cn29186"] = new Take("Archive/JP/VO_Biyoca_Obtain.wav", "入列报到", "嗨，指挥官，还记得我吗！我是……嘻嘻，姐姐给我取了新名字，现在要叫我比悠卡了哟！"),
            ["gfl2.cecilia.cn29186"] = new Take("Archive/JP/VO_Cecilia_Obtain.wav", "入列报到", "指挥官！您安然无恙真是太好了。呜……我以后都会好好保护您的。"),
            ["gfl2.centaureissi.cn29186"] = new Take("Archive/JP/VO_Centaureissi_Obtain.wav", "入列报到", "桑朵莱希，为您服务，长官，今天的红茶请放心交给我吧。"),
            ["gfl2.charolic.cn29186"] = new Take("Archive/JP/VO_Charolic_Obtain.wav", "入列报到", "吃惊什么，第一次见？用刀才厉害好吧！"),
            ["gfl2.cheeta.cn29186"] = new Take("Archive/JP/VO_Cheeta_Obtain.wav", "入列报到", "怎么又要工作啊……是饲养员？真没办法，就让本世纪最伟大的天才来帮帮您吧。"),
            ["gfl2.cheyanne.cn29186"] = new Take("Archive/JP/VO_Cheyenne_Obtain.wav", "入列报到", "指挥官，还记得我吗？我一直追逐着您的身影，如今终于找到您了。夏安，再次向您报到。"),
            ["gfl2.clukay.cn29186"] = new Take("Archive/JP/VO_Clukay_Obtain.wav", "入列报到", "H.I.D.E.404，现役队长，精英人形·可露凯，成功抵达。好久不见了，指挥官。"),
            ["gfl2.colphne.cn29186"] = new Take("Archive/JP/VO_Colphne_Obtain.wav", "入列报到", "唔哇~是有不得了的大——麻烦出现了吗~？人家可以考虑帮忙解决哦~"),
            ["gfl2.colphnedoppelgaenger.cn29186"] = new Take("Archive/JP/VO_ColphneDoppelgaenger_Obtain.wav", "入列报到", "哎呀，是指挥官呢～放心啦，这次人家的心可是完·完·全·全都在指挥官这边哦～"),
            ["gfl2.daiyan.cn29186"] = new Take("Archive/JP/VO_Daiyan_Obtain.wav", "入列报到", "与长官的重逢，将会谱写出怎样的旋律呢？我很期待。"),
            ["gfl2.destroyer.cn29186"] = new Take("Archive/JP/VO_Destroyer_Obtain.wav", "入列报到", "尽情命令我吧，指挥官！我的枪管在等待战斗的理由！"),
            ["gfl2.dusevnyj.cn29186"] = new Take("Archive/JP/VO_Dusevnyj_Obtain.wav", "入列报到", "看到了吗？火光正从黑暗中迸发，而我，站立于此。"),
            ["gfl2.eagletta.cn29186"] = new Take("Archive/JP/VO_Eagletta_Obtain.wav", "入列报到", "伊格蕾塔，曾经是个演员，现在是个探险家，指挥官，这次我想和您一同面对这个未知的世界。"),
            ["gfl2.faelynn.cn29186"] = new Take("Archive/JP/VO_Faelynn_Obtain.wav", "入列报到", "主人！我终于回到您的身边啦~为了帮上您，我会继续努力变强的！"),
            ["gfl2.faye.cn29186"] = new Take("Archive/JP/VO_Faye_Obtain.wav", "入列报到", "阻挡在长官面前的东西，我会统统干掉。"),
            ["gfl2.florence.cn29186"] = new Take("Archive/JP/VO_Florence_Obtain.wav", "入列报到", "哈喽，指挥官！芙洛伦前来报到，我会为你带来最刺激与愉悦的体验，所以，再兴奋一点吧？"),
            ["gfl2.groza.cn29186"] = new Take("Archive/JP/VO_Groza_Obtain.wav", "入列报到", "一切都在可控范围内，有我在，指挥官不用担心。"),
            ["gfl2.harpsy.cn29186"] = new Take("Archive/JP/VO_Harpsy_Obtain.wav", "入列报到", "呼，新的改装套组大功告成……噫呀呀呀不要揪我的尾巴啊！是、是指挥官？"),
            ["gfl2.helen.cn29186"] = new Take("Archive/JP/VO_Helen_Obtain.wav", "入列报到", "终于能再次和您相遇，请让我永远追随在您的身边。这一次，我一定会守护好您。"),
            ["gfl2.igla.cn29186"] = new Take("Archive/JP/VO_Igla_Obtain.wav", "入列报到", "以我的全部向您宣誓，阁下，我将会如同对待大小姐一样，守护您直至时间的尽头。"),
            ["gfl2.jiangyu.cn29186"] = new Take("Archive/JP/VO_Jiangyu_Obtain.wav", "入列报到", "长官，遇到麻烦啦？放心大胆地交给我吧！"),
            ["gfl2.koleda.cn29186"] = new Take("Archive/JP/VO_Koleda_Obtain.wav", "入列报到", "好久不见，指挥官，我是克莱妲。高兴吧，我来了，就代表春天将要复苏了。"),
            ["gfl2.ksenia.cn29186"] = new Take("Archive/JP/VO_Ksenia_Obtain.wav", "入列报到", "雇主……是指挥官？这样的话……报酬给您打个折，然后，我们签订长期雇佣协议怎么样？"),
            ["gfl2.lene.cn29186"] = new Take("Archive/JP/VO_Lene_Obtain.wav", "入列报到", "指挥官，这可是我第一次加入人类的队伍，接下来的日子，就请您多多关照咯！"),
            ["gfl2.lenna.cn29186"] = new Take("Archive/JP/VO_Lenna_Obtain.wav", "入列报到", "嘿嘿久等啦，接下来就交给我吧♪"),
            ["gfl2.leva.cn29186"] = new Take("Archive/JP/VO_Leva_Obtain.wav", "入列报到", "接下来，我们的合作将会更加紧密哟，期不期待呀，指挥官？"),
            ["gfl2.lewis.cn29186"] = new Take("Archive/JP/VO_Lewis_Obtain.wav", "入列报到", "锵锵锵锵~战术人形兼玩具设计师刘易斯带领玩具大军前来报告！好久不见了~指挥官！"),
            ["gfl2.lind.cn29186"] = new Take("Archive/JP/VO_Lind_Obtain.wav", "入列报到", "那种正经到有点恶心的自我介绍就免了吧，又不是第一天认识了……名字？叫我琳德就好。"),
            ["gfl2.littara.cn29186"] = new Take("Archive/JP/VO_Littara_Obtain.wav", "入列报到", "啊——！指、指挥挥官，非常高兴见、见到你你，有什么是我可可以、以帮帮忙的吗？！"),
            ["gfl2.liushih.cn29186"] = new Take("Archive/JP/VO_Liushih_Obtain.wav", "入列报到", "好久不见，长官。为了能再次成为您的助力，我已经准备很久了——接下来，就算是再险峻的道路，我也会为了您全力以赴！"),
            ["gfl2.loreley.cn29186"] = new Take("Archive/JP/VO_Lorelei_Obtain.wav", "入列报到", "好久不见，指挥官，您还是和过去一样呢，呵呵……来，试着叫我的新名字吧……对，是罗蕾莱哦。不记得也没关系，我会让您用身体去习惯这个名字的……"),
            ["gfl2.lotta.cn29186"] = new Take("Archive/JP/VO_Lotta_Obtain.wav", "入列报到", "这就是艾莫号吧？我还是第一次搭乘这么威风的载具……指挥官，我可以拍张照片吗？"),
            ["gfl2.macqiato.cn29186"] = new Take("Archive/JP/VO_Macqiato_Obtain.wav", "入列报到", "哈……哈……总算……找到你了，快让我上车啦！"),
            ["gfl2.mishty.cn29186"] = new Take("Archive/JP/VO_Mechty_Obtain.wav", "入列报到", "是，是，没脾气又好用的米什缇在此……指挥官，我的行李应该已经提前送到了吧？"),
            ["gfl2.mityl.cn29186"] = new Take("Archive/JP/VO_Mityl_Obtain.wav", "入列报到", "“在象征幸福的鸟儿指引下……”P90归队！指挥官，从今天开始叫我米蒂尔吧～无论你去哪里，我都会飞～到你身边哦！"),
            ["gfl2.mosinnagant.cn29186"] = new Take("Archive/JP/VO_Mosinnagant_Obtain.wav", "入列报到", "我是治安人形队长莫辛纳甘，请您……嗯？这……不是指挥官同志嘛！这么久没见，您都去哪啦？"),
            ["gfl2.nagant.cn29186"] = new Take("Archive/JP/VO_Nagant_Obtain.wav", "入列报到", "老兵纳甘，前来报到！不错不错，指挥官看起来也成熟了不少嘛。"),
            ["gfl2.nemesis.cn29186"] = new Take("Archive/JP/VO_Nemesis_Obtain.wav", "入列报到", "……纸页……轻拂的山风……延伸……"),
            ["gfl2.nemesisgnosis.cn29186"] = new Take("Archive/JP/VO_NemesisGnosis_Obtain.wav", "入列报到", "昔日散射的衍光，终于在今日交汇……指挥官，纳美西丝，归队。"),
            ["gfl2.nikketa.cn29186"] = new Take("Archive/JP/VO_Nikketa_Obtain.wav", "入列报到", "要和我一起守卫正义吗，BOSS？"),
            ["gfl2.ots14.cn29186"] = new Take("Archive/JP/VO_OTs14_Obtain.wav", "入列报到", "终于回到了你的身边呢，指挥官，未来的路还很长，让我们愉快相处吧？"),
            ["gfl2.papasha.cn29186"] = new Take("Archive/JP/VO_Papasha_Obtain.wav", "入列报到", "虽然还有很多要学习的东西……但既然指挥官需要我，我就绝不会辜负您的期望！"),
            ["gfl2.peri.cn29186"] = new Take("Archive/JP/VO_Peri_Obtain.wav", "入列报到", "佩莉前来报到！相比以前，我可是成长了很多哦！欸？您，您从暗商那听过这个名字吗？"),
            ["gfl2.peritya.cn29186"] = new Take("Archive/JP/VO_Peritya_Obtain.wav", "入列报到", "您的邀请，我听到了哦。"),
            ["gfl2.phaetusa.cn29186"] = new Take("Archive/JP/VO_Phaetusa_Obtain.wav", "入列报到", "……终于见到您了，指挥官，您和我想象中，一模一样。"),
            ["gfl2.qiongjiu.cn29186"] = new Take("Archive/JP/VO_Qiongjiu_Obtain.wav", "入列报到", "很高兴能与您再度合作，指挥官，希望我能成为您手中的养人美玉，而不是那块无光璞石。"),
            ["gfl2.qiuhua.cn29186"] = new Take("Archive/JP/VO_Qiuhua_Obtain.wav", "入列报到", "太好了，是野生香料和蛋白质……长官？您来得正是时候，今天您可有口福啦！"),
            ["gfl2.robella.cn29186"] = new Take("Archive/JP/VO_Robella_Obtain.wav", "入列报到", "终于再见到您了。请您下令，指挥官，洛贝拉听候您的差遣，一如从前。"),
            ["gfl2.sabrina.cn29186"] = new Take("Archive/JP/VO_Sabrina_Obtain.wav", "入列报到", "锵锵！这里是塞布丽娜，我来做“美食调研”了哦，帮指挥官宣传的话……能不能……就是，免单？"),
            ["gfl2.sakura.cn29186"] = new Take("Archive/JP/VO_Sakura_Obtain.wav", "入列报到", "您的快件已准时送达！“樱花吉运”配送员——樱花，向您报到！"),
            ["gfl2.sextans.cn29186"] = new Take("Archive/JP/VO_SextansSSR_Obtain.wav", "入列报到", "您愿意收留一件废弃的“容器”？只怕阁下的善意……会滋养出连您自己都无法控制的怪物。"),
            ["gfl2.sharkry.cn29186"] = new Take("Archive/JP/VO_Sharkry_Obtain.wav", "入列报到", "嘻嘻，准备就绪♥被夏克里“击中”的幸运儿会是谁呢？"),
            ["gfl2.soppo.cn29186"] = new Take("Archive/JP/VO_Soppo_Obtain.wav", "入列报到", "呜哇~指挥官快接住我——！嘿嘿，还认得出我是谁吗？"),
            ["gfl2.springfield.cn29186"] = new Take("Archive/JP/VO_Springfield_Obtain.wav", "入列报到", "指挥官，很高兴能再次与您并肩作战。这里就是艾莫号吗？我一直期待能来看一看呢。"),
            ["gfl2.suomi.cn29186"] = new Take("Archive/JP/VO_Suomi_Obtain.wav", "入列报到", "原来风雪的尽头……是您的身影呀。指挥官，很高兴与您重逢。索米，向您报到。"),
            ["gfl2.tololo.cn29186"] = new Take("Archive/JP/VO_Tololo_Obtain.wav", "入列报到", "引力改变了星的轨迹，将我牵引到这里。托洛洛，入队。"),
            ["gfl2.ullrid.cn29186"] = new Take("Archive/JP/VO_Ullrid_Obtain.wav", "入列报到", "指挥官，请为我的箭矢指引方向。"),
            ["gfl2.vector.cn29186"] = new Take("Archive/JP/VO_Vector_Obtain.wav", "入列报到", "长……官？没想到真的还能再见面。但……能看到您……我很高兴。"),
            ["gfl2.vepley.cn29186"] = new Take("Archive/JP/VO_Vepley_Obtain.wav", "入列报到", "要有新的演出了吗？维普蕾，超·级·期·待☆！"),
            ["gfl2.voymastina.cn29186"] = new Take("Archive/JP/VO_Voymastina_Obtain.wav", "入列报到", "让您久等了，指挥官。比起“最强二代人形”的虚名，我更希望您将重点放在一些实际的地方。"),
            ["gfl2.welrod.cn29186"] = new Take("Archive/JP/VO_Welrod_Obtain.wav", "入列报到", "指挥官，你可以放心了。最卓越的侦探，将成为你专属的战术人形。"),
            ["gfl2.yoohee.cn29186"] = new Take("Archive/JP/VO_YooHee_Obtain.wav", "入列报到", "表情、姿态……嗯，没问题，登台的时候要……诶？指、指挥官，您也来看我的舞蹈吗！"),
            ["gfl2.zhaohui.cn29186"] = new Take("Archive/JP/VO_ZhaoHui_Obtain.wav", "入列报到", "初次见面，我是朝晖，既然黛烟、绛雨还有绯都叫你“长官”，那我也这么叫了？"),
        };

        internal static readonly Dictionary<string, Take[]> ByCharacter =
            new Dictionary<string, Take[]>(StringComparer.Ordinal)
        {
            ["gfl2.agent.cn29186"] = new[]
            {
                new Take("agent/jp/wave-009.wav", "原声片段 01", "开始清扫。"),
            },
            ["gfl2.andoris.cn29186"] = new[]
            {
                new Take("andoris/jp/wave-026.wav", "原声片段 01", "这样就能帮到大家了。"),
            },
            ["gfl2.asteria.cn29186"] = new[]
            {
                new Take("asteria/jp/wave-009.wav", "原声片段 01", "敌方数量已确认。"),
            },
            ["gfl2.basti.cn29186"] = new[]
            {
                new Take("basti/jp/wave-009.wav", "原声片段 01", "先说好了，求饶是没用的。"),
            },
            ["gfl2.biyoca.cn29186"] = new[]
            {
                new Take("biyoca/jp/wave-020.wav", "原声片段 01", "嘻，看这招！"),
            },
            ["gfl2.centaureissi.cn29186"] = new[]
            {
                new Take("centaureissi/jp/wave-013.wav", "原声片段 01", "行动中。"),
                new Take("centaureissi/jp/wave-015.wav", "原声片段 02", "职责所在。"),
                new Take("centaureissi/jp/wave-017.wav", "原声片段 03", "乐意效劳。"),
                new Take("centaureissi/jp/wave-019.wav", "原声片段 04", "收到，长官。"),
                new Take("centaureissi/jp/wave-020.wav", "原声片段 05", "没问题。"),
            },
            ["gfl2.charolic.cn29186"] = new[]
            {
                new Take("charolic/jp/wave-013.wav", "原声片段 01", "呵！"),
            },
            ["gfl2.cheeta.cn29186"] = new[]
            {
                new Take("cheeta/jp/wave-079.wav", "原声片段 01", "よし！"),
                new Take("cheeta/jp/wave-080.wav", "原声片段 02", "じゃじゃーん！これより登場しますは、今世紀最も偉大な天才、万能人形チータでございます！"),
            },
            ["gfl2.cheyanne.cn29186"] = new[]
            {
                new Take("cheyanne/jp/wave-009.wav", "原声片段 01", "久违的实战，我很期待。"),
            },
            ["gfl2.clukay.cn29186"] = new[]
            {
                new Take("clukay/jp/wave-029.wav", "原声片段 01", "怕了吗？"),
            },
            ["gfl2.colphne.cn29186"] = new[]
            {
                new Take("colphne/jp/wave-013.wav", "原声片段 01", "biu~"),
                new Take("colphne/jp/wave-017.wav", "原声片段 02", "让开。"),
                new Take("colphne/jp/wave-018.wav", "原声片段 03", "哼。"),
                new Take("colphne/jp/wave-019.wav", "原声片段 04", "哪里~？"),
                new Take("colphne/jp/wave-020.wav", "原声片段 05", "这里吗。"),
                new Take("colphne/jp/wave-021.wav", "原声片段 06", "天真。"),
            },
            ["gfl2.colphnedoppelgaenger.cn29186"] = new[]
            {
                new Take("colphnedoppelgaenger/jp/wave-009.wav", "原声片段 01", "别想过来！"),
            },
            ["gfl2.daiyan.cn29186"] = new[]
            {
                new Take("daiyan/jp/wave-013.wav", "原声片段 01", "开场了。"),
                new Take("daiyan/jp/wave-014.wav", "原声片段 02", "凝神。"),
                new Take("daiyan/jp/wave-015.wav", "原声片段 03", "跟上节拍！"),
                new Take("daiyan/jp/wave-018.wav", "原声片段 04", "気を楽にしてください。"),
            },
            ["gfl2.destroyer.cn29186"] = new[]
            {
                new Take("destroyer/jp/wave-010.wav", "原声片段 01", "来啊，打我！"),
            },
            ["gfl2.dusevnyj.cn29186"] = new[]
            {
                new Take("dusevnyj/jp/wave-015.wav", "原声片段 01", "开始。"),
            },
            ["gfl2.eagletta.cn29186"] = new[]
            {
                new Take("eagletta/jp/wave-009.wav", "原声片段 01", "我不会轻敌。"),
            },
            ["gfl2.faelynn.cn29186"] = new[]
            {
                new Take("faelynn/jp/wave-009.wav", "原声片段 01", "发现敌人，消灭吧！"),
            },
            ["gfl2.faye.cn29186"] = new[]
            {
                new Take("faye/jp/wave-028.wav", "原声片段 01", "我不会输！"),
            },
            ["gfl2.florence.cn29186"] = new[]
            {
                new Take("florence/jp/wave-010.wav", "原声片段 01", "我上了！"),
            },
            ["gfl2.groza.cn29186"] = new[]
            {
                new Take("groza/jp/wave-013.wav", "原声片段 01", "嗯。"),
            },
            ["gfl2.harpsy.cn29186"] = new[]
            {
                new Take("harpsy/jp/wave-009.wav", "原声片段 01", "不能害怕！"),
            },
            ["gfl2.helen.cn29186"] = new[]
            {
                new Take("helen/jp/wave-009.wav", "原声片段 01", "出发吧。"),
            },
            ["gfl2.igla.cn29186"] = new[]
            {
                new Take("igla/jp/wave-009.wav", "原声片段 01", "不要占用我的侍奉时间。"),
            },
            ["gfl2.jiangyu.cn29186"] = new[]
            {
                new Take("jiangyu/jp/wave-020.wav", "原声片段 01", "我来开路~"),
            },
            ["gfl2.koleda.cn29186"] = new[]
            {
                new Take("koleda/jp/wave-009.wav", "原声片段 01", "狼来了。"),
            },
            ["gfl2.ksenia.cn29186"] = new[]
            {
                new Take("ksenia/jp/wave-019.wav", "原声片段 01", "开工！"),
            },
            ["gfl2.lene.cn29186"] = new[]
            {
                new Take("lene/jp/wave-009.wav", "原声片段 01", "出发咯！"),
            },
            ["gfl2.lenna.cn29186"] = new[]
            {
                new Take("lenna/jp/wave-042.wav", "原声片段 01", "嗯哼♪今天也迅速地完成工作吧~"),
            },
            ["gfl2.lewis.cn29186"] = new[]
            {
                new Take("lewis/jp/wave-009.wav", "原声片段 01", "把坏人通通干掉！"),
            },
            ["gfl2.lind.cn29186"] = new[]
            {
                new Take("lind/jp/wave-009.wav", "原声片段 01", "文明地解决吧。"),
            },
            ["gfl2.littara.cn29186"] = new[]
            {
                new Take("littara/jp/wave-017.wav", "原声片段 01", "小心！"),
            },
            ["gfl2.liushih.cn29186"] = new[]
            {
                new Take("liushih/jp/wave-009.wav", "原声片段 01", "不好意思，请不要挡路！"),
            },
            ["gfl2.loreley.cn29186"] = new[]
            {
                new Take("loreley/jp/wave-009.wav", "原声片段 01", "我会享受这场游戏的……"),
            },
            ["gfl2.macqiato.cn29186"] = new[]
            {
                new Take("macqiato/jp/wave-020.wav", "原声片段 01", "这种程度？"),
            },
            ["gfl2.mishty.cn29186"] = new[]
            {
                new Take("mishty/jp/wave-028.wav", "原声片段 01", "勘弁してよ。"),
            },
            ["gfl2.mityl.cn29186"] = new[]
            {
                new Take("mityl/jp/wave-005.wav", "原声片段 01", "冲呀冲呀，不要停！"),
            },
            ["gfl2.mosinnagant.cn29186"] = new[]
            {
                new Take("mosinnagant/jp/wave-013.wav", "原声片段 01", "出发。"),
            },
            ["gfl2.nagant.cn29186"] = new[]
            {
                new Take("nagant/jp/wave-013.wav", "原声片段 01", "嗯！"),
                new Take("nagant/jp/wave-017.wav", "原声片段 02", "哼哼~"),
            },
            ["gfl2.nemesis.cn29186"] = new[]
            {
                new Take("nemesis/jp/wave-013.wav", "原声片段 01", "……嗯……"),
            },
            ["gfl2.nemesisgnosis.cn29186"] = new[]
            {
                new Take("nemesisgnosis/jp/wave-005.wav", "原声片段 01", "ふっ！"),
            },
            ["gfl2.nikketa.cn29186"] = new[]
            {
                new Take("nikketa/jp/wave-019.wav", "原声片段 01", "束手就擒吧！"),
            },
            ["gfl2.ots14.cn29186"] = new[]
            {
                new Take("ots14/jp/wave-009.wav", "原声片段 01", "目标确认。"),
            },
            ["gfl2.papasha.cn29186"] = new[]
            {
                new Take("papasha/jp/wave-021.wav", "原声片段 01", "绝不退缩！"),
            },
            ["gfl2.peritya.cn29186"] = new[]
            {
                new Take("peritya/jp/wave-012.wav", "原声片段 01", "唔。"),
                new Take("peritya/jp/wave-013.wav", "原声片段 02", "哼。"),
                new Take("peritya/jp/wave-014.wav", "原声片段 03", "呵。"),
                new Take("peritya/jp/wave-015.wav", "原声片段 04", "呼。"),
                new Take("peritya/jp/wave-016.wav", "原声片段 05", "哎呀。"),
                new Take("peritya/jp/wave-019.wav", "原声片段 06", "小心。"),
                new Take("peritya/jp/wave-020.wav", "原声片段 07", "再见。"),
                new Take("peritya/jp/wave-021.wav", "原声片段 08", "消除。"),
            },
            ["gfl2.phaetusa.cn29186"] = new[]
            {
                new Take("phaetusa/jp/wave-009.wav", "原声片段 01", "已启动作战模式。"),
            },
            ["gfl2.qiongjiu.cn29186"] = new[]
            {
                new Take("qiongjiu/jp/wave-013.wav", "原声片段 01", "了解。"),
            },
            ["gfl2.qiuhua.cn29186"] = new[]
            {
                new Take("qiuhua/jp/wave-009.wav", "原声片段 01", "尝尝我的厉害！"),
            },
            ["gfl2.robella.cn29186"] = new[]
            {
                new Take("robella/jp/wave-009.wav", "原声片段 01", "这场战斗，必须胜利！"),
            },
            ["gfl2.sabrina.cn29186"] = new[]
            {
                new Take("sabrina/jp/wave-012.wav", "原声片段 01", "行动！"),
                new Take("sabrina/jp/wave-013.wav", "原声片段 02", "索敌。"),
                new Take("sabrina/jp/wave-014.wav", "原声片段 03", "嚯。"),
                new Take("sabrina/jp/wave-015.wav", "原声片段 04", "呀。"),
                new Take("sabrina/jp/wave-016.wav", "原声片段 05", "开播！"),
                new Take("sabrina/jp/wave-021.wav", "原声片段 06", "迅速完成！"),
            },
            ["gfl2.sakura.cn29186"] = new[]
            {
                new Take("sakura/jp/wave-009.wav", "原声片段 01", "不许伤害大家！"),
                new Take("interactions/btr_sakura/sakura/alight_farewell_01.wav", "下车道别 01", null, "樱花"),
                new Take("interactions/btr_sakura/sakura/alight_farewell_02.wav", "下车道别 02", null, "樱花"),
                new Take("interactions/btr_sakura/sakura/alight_farewell_03.wav", "下车道别 03", null, "樱花"),
                new Take("interactions/btr_sakura/sakura/approaching_stop_01.wav", "到站提醒 01", null, "樱花"),
                new Take("interactions/btr_sakura/sakura/approaching_stop_02.wav", "到站提醒 02", null, "樱花"),
                new Take("interactions/btr_sakura/sakura/board_firsttime_01.wav", "初次乘车 01", null, "樱花"),
                new Take("interactions/btr_sakura/sakura/board_firsttime_02.wav", "初次乘车 02", null, "樱花"),
                new Take("interactions/btr_sakura/sakura/board_regular_01.wav", "再次乘车 01", null, "樱花"),
                new Take("interactions/btr_sakura/sakura/board_regular_02.wav", "再次乘车 02", null, "樱花"),
                new Take("interactions/btr_sakura/sakura/board_regular_03.wav", "再次乘车 03", null, "樱花"),
                new Take("interactions/btr_sakura/sakura/cover_fire_confirm_01.wav", "掩护射击 01", null, "樱花"),
                new Take("interactions/btr_sakura/sakura/cover_fire_confirm_02.wav", "掩护射击 02", null, "樱花"),
                new Take("interactions/btr_sakura/sakura/depart_holdtight_01.wav", "发车提醒 01", null, "樱花"),
                new Take("interactions/btr_sakura/sakura/depart_holdtight_02.wav", "发车提醒 02", null, "樱花"),
                new Take("interactions/btr_sakura/sakura/depart_holdtight_03.wav", "发车提醒 03", null, "樱花"),
                new Take("interactions/btr_sakura/sakura/friendlyfire_hull_01.wav", "误击车体 01", null, "樱花"),
                new Take("interactions/btr_sakura/sakura/friendlyfire_hull_02.wav", "误击车体 02", null, "樱花"),
                new Take("interactions/btr_sakura/sakura/friendlyfire_hull_03.wav", "误击车体 03", null, "樱花"),
                new Take("interactions/btr_sakura/truck_senpai/cabin_full.wav", "满员", null, "货车前辈"),
                new Take("interactions/btr_sakura/truck_senpai/door_busy_underfire.wav", "交火中", null, "货车前辈"),
                new Take("interactions/btr_sakura/truck_senpai/door_busy_wait.wav", "请稍候", null, "货车前辈"),
                new Take("interactions/btr_sakura/truck_senpai/proxy_sakura_onfoot_depart.wav", "准备发车", null, "货车前辈"),
                new Take("interactions/btr_sakura/truck_senpai/proxy_sakura_onfoot_greet.wav", "乘车问候", null, "货车前辈"),
                new Take("interactions/btr_sakura/truck_senpai/proxy_sakura_onfoot_ticket.wav", "车票", null, "货车前辈"),
                new Take("interactions/btr_sakura/truck_senpai/stop_streets_citycenter.wav", "中心长廊", null, "货车前辈"),
                new Take("interactions/btr_sakura/truck_senpai/stop_streets_collapsedcrane.wav", "街区坍塌塔吊", null, "货车前辈"),
                new Take("interactions/btr_sakura/truck_senpai/stop_streets_pinewoodhotel.wav", "松木酒店", null, "货车前辈"),
                new Take("interactions/btr_sakura/truck_senpai/stop_streets_rodinacinema.wav", "祖国影院", null, "货车前辈"),
                new Take("interactions/btr_sakura/truck_senpai/stop_streets_scavcheckpoint.wav", "街垒检查站", null, "货车前辈"),
                new Take("interactions/btr_sakura/truck_senpai/stop_streets_tramway.wav", "有轨电车路口", null, "货车前辈"),
                new Take("interactions/btr_sakura/truck_senpai/stop_woods_checkpoint.wav", "林区检查站", null, "货车前辈"),
                new Take("interactions/btr_sakura/truck_senpai/stop_woods_oldsawmill.wav", "老锯木厂", null, "货车前辈"),
                new Take("interactions/btr_sakura/truck_senpai/stop_woods_sawmill.wav", "森林伐木场", null, "货车前辈"),
                new Take("interactions/btr_sakura/truck_senpai/stop_woods_scavbunker.wav", "林间掩体中转站", null, "货车前辈"),
            },
            ["gfl2.sextans.cn29186"] = new[]
            {
                new Take("sextans/jp/wave-009.wav", "原声片段 01", "我会尽量克制的。"),
            },
            ["gfl2.sharkry.cn29186"] = new[]
            {
                new Take("sharkry/jp/wave-013.wav", "原声片段 01", "耶~"),
                new Take("sharkry/jp/wave-020.wav", "原声片段 02", "来啦来啦！"),
                new Take("sharkry/jp/wave-021.wav", "原声片段 03", "好——"),
            },
            ["gfl2.soppo.cn29186"] = new[]
            {
                new Take("soppo/jp/wave-009.wav", "原声片段 01", "嘻嘻嘻……快开始吧！"),
            },
            ["gfl2.springfield.cn29186"] = new[]
            {
                new Take("springfield/jp/wave-024.wav", "原声片段 01", "随时出击。"),
            },
            ["gfl2.suomi.cn29186"] = new[]
            {
                new Take("suomi/jp/wave-019.wav", "原声片段 01", "请下命令。"),
            },
            ["gfl2.tololo.cn29186"] = new[]
            {
                new Take("tololo/jp/wave-013.wav", "原声片段 01", "哈。"),
                new Take("tololo/jp/wave-017.wav", "原声片段 02", "目标确认。"),
                new Take("tololo/jp/wave-018.wav", "原声片段 03", "排除します。"),
                new Take("tololo/jp/wave-019.wav", "原声片段 04", "好的。"),
                new Take("tololo/jp/wave-020.wav", "原声片段 05", "碎裂吧。"),
                new Take("tololo/jp/wave-021.wav", "原声片段 06", "逃不掉的。"),
            },
            ["gfl2.ullrid.cn29186"] = new[]
            {
                new Take("ullrid/jp/wave-014.wav", "原声片段 01", "开始狩猎。"),
            },
            ["gfl2.vector.cn29186"] = new[]
            {
                new Take("vector/jp/wave-028.wav", "原声片段 01", "了解。"),
            },
            ["gfl2.vepley.cn29186"] = new[]
            {
                new Take("vepley/jp/wave-013.wav", "原声片段 01", "嘿呀！"),
                new Take("vepley/jp/wave-016.wav", "原声片段 02", "有空隙！"),
                new Take("vepley/jp/wave-017.wav", "原声片段 03", "注视我吧！"),
                new Take("vepley/jp/wave-019.wav", "原声片段 04", "动作完美！"),
            },
            ["gfl2.voymastina.cn29186"] = new[]
            {
                new Take("voymastina/jp/wave-009.wav", "原声片段 01", "就只有这些吗？"),
            },
            ["gfl2.welrod.cn29186"] = new[]
            {
                new Take("welrod/jp/wave-009.wav", "原声片段 01", "正义制裁。"),
            },
            ["gfl2.yoohee.cn29186"] = new[]
            {
                new Take("yoohee/jp/wave-009.wav", "原声片段 01", "舞台就绪。"),
            },
            ["gfl2.zhaohui.cn29186"] = new[]
            {
                new Take("zhaohui/jp/wave-013.wav", "原声片段 01", "有趣。"),
            },
        };
    }
}
