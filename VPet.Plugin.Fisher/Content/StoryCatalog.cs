using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace VPet.Plugin.Fisher;

internal enum StoryObjectiveKind
{
    ManualCatchAtSite,
    SpeciesAtSite,
    SellFromSite,
    ManualRareAtSite,
    TideCatchAtSite
}

internal sealed record StoryObjectiveDef(string Id, StoryObjectiveKind Kind, string SiteId, int Count,
    bool ManualOnly, string Text);

internal sealed record StoryRewardDef(string Id, long Coins = 0, string BaitId = null, int BaitUses = 0,
    bool AutoDevice = false, string CollectibleId = null, string TitleId = null, int BagCapacity = 0);

internal sealed record StoryChapterDef(string Id, string SiteId, string Title, string Npc,
    string[] Prerequisites, StoryObjectiveDef[] Objectives, StoryRewardDef Reward,
    string[] IntroLines, string[] CompleteLines, string Clue, string Review,
    string KeepsakeId, string PostcardId)
{
    public string IntroEventId => Id + ".intro";
    public string CompleteEventId => Id + ".complete";
}

internal sealed record StoryFishGuide(string Id, string Clue, string Hint, string Note);

internal sealed record StoryCollectibleDef(string Id, string Kind, string Name, string Description);

internal static class StoryCatalog
{
    public const string VolumeId = "vol1";
    public const string VolumeTitle = "远游渔记 · 第一卷：从樱岸到灯塔";
    public const string PrologueEvent = "vol1.prologue";
    public const string EpilogueEvent = "vol1.epilogue";
    public const string AfterwordEvent = "vol1.afterword";
    public const string MultiplayerIntroEvent = "vol1.multiplayer.intro";
    public const string PrologueTitle = "旧渡口的失物箱";
    public const string EpilogueTitle = "旧船票的背面";
    public const string AfterwordTitle = "灯塔之外的风";
    public static string MultiplayerIntroTitle => MatchStoryTexts.Title;
    public static string[] MultiplayerIntroLines => MatchStoryTexts.Lines;

    public const string Ch1Id = "vol1.ch1";
    public const string Ch2Id = "vol1.ch2";
    public const string Ch2CompleteEvent = "vol1.ch2.complete";
    public const string Ch3Id = "vol1.ch3";
    public const string LakeSiteId = "lake";
    public const string CreekSiteId = "creek";
    public const string CoastSiteId = "coast";

    public const string TitleAlongTheWay = "title:along_the_way";
    public const string TitleMessenger = "title:ferry_messenger";
    public const string TitleVolumeComplete = "title:vol1_complete";
    public static readonly string[] GuardianIds = ["09", "19", "29"];

    public static readonly string[] PrologueLines =
    [
        "【旁白】旧渡口的木栈桥边搁着一只斑驳的失物箱。拨开积尘，最底层静静躺着一本夹有干樱瓣的《远游渔记》。",
        "【旁白】纸页间绘着四季流转的水岸，唯独水面之下的鱼影被温柔留白。扉页夹着一张泛黄的旧船票，背面墨痕犹新：",
        "【船票背面】「下一站的水岸，等你来落笔。」",
        "【旁白】页脚另有一行淡得像水汽的小字：「别只顾着看浮漂——水岸原本慢悠悠的调子，若哪天悄然赶了拍、扬了调，便把耳朵再贴近些。」",
        "【行动引导】捎上青竹竿与面包屑，从樱影微晃的萝莉湖畔，落下第一行字吧。"
    ];

    public static readonly string[] EpilogueLines =
    [
        "【旁白】你将春樱湖主、枫焰龙鳟与苍蓝剑皇的三张鱼王拓印并排叠在旧船票背面，迎着灯塔温热的琥珀光举起。",
        "【旁白】微光穿透纸纹，一层层叠印的历任签名悄然浮现——从樱岸渡口、红叶山溪到潮汐海岸，原来每一段忽急忽高、暗藏鼓点的风声里，都有人曾循着水岸的曲调，替下一程留过墨痕。",
        "【日记结语】「旅程从无终章。合上这一卷，风已翻开下一页崭新的空白。」"
    ];

    public static readonly string[] AfterwordLines =
    [
        "【旁白】灯塔的琥珀光慢慢垂落，你将旧船票连同那张未描完的航线图轻轻夹回《远游渔记》。纸页间还留着樱瓣、枫影与海盐的气息，仿佛整卷风声都替这一程落了款。",
        "阿澄：「真好呀，旅程从无终章呢。什么时候想再听一听浅水轻拍木栈桥的声音，渡口的风和那只小铜铃，随时都替你留着位子哦。」",
        "小岚：「别急着把笔收起来——你看航线图边缘那几道虚线，内陆的湿地和孤湖还没人量过水尺呢。下回风向正好时，我先替你把坐标校对好！」",
        "望叔：「潮会再涨，灯会常亮。远海的群岛还藏在雾后头，不急着一时赶路——先把这一程稳稳收好，等你想扬帆的时候，再来灯塔下领一张新船票。」",
        "【旁白】海风掠过窗沿，轻轻翻开了合上的日记。在更远的水岸、远海群岛与内陆湿地之间，那些尚未谱完的新调子与未描完的航线正静静等候——待哪天风声再紧、鼓点又起，下一卷，等你一起继续画下去。",
        "【日记附言】「谢谢你陪这本小日记从樱岸一路走到灯塔。如果这一程让你觉得好玩又放松，欢迎去 Steam 给本模组点个赞或留条好评。下一卷，我们风里再见。」"
    ];

    public static readonly StoryChapterDef[] Chapters =
    [
        new(
            Ch1Id, LakeSiteId, "春樱初遇", "阿澄",
            [],
            [
                new("vol1.ch1.manual_first", StoryObjectiveKind.ManualCatchAtSite, LakeSiteId, 1, true,
                    "亲手钓获一条湖畔鱼"),
                new("vol1.ch1.species_3", StoryObjectiveKind.SpeciesAtSite, LakeSiteId, 3, false,
                    "在湖畔发现 3 种内置鱼"),
                new("vol1.ch1.first_sell_lake", StoryObjectiveKind.SellFromSite, LakeSiteId, 1, false,
                    "成功出售一条湖畔鱼")
            ],
            new("reward:vol1.ch1.complete", AutoDevice: true, BaitId: ContentSnapshot.Worm, BaitUses: 20, BagCapacity: 60),
            [
                "阿澄：「呀，又有人把这本旧日记翻出来了呢。不急着往湖心甩竿，先吹吹风、听一会儿浅水轻拍栈桥的声音吧。」",
                "阿澄：「平时湖风吹出来的调子总是慢吞吞的；可若哪回风里的曲子忽然轻快了一拍、调门悄悄抬高，水底那位害羞的大朋友，兴许正顺着雨声靠过来呢。」",
                "阿澄：「嘘，先别急着收线呢。你看浮漂旁那片落樱，等漂影比花瓣沉得更低时，再轻轻提竿就好。」",
                "阿澄：「老渡口的木桩上缠着柔柔的水草，浅滩里常有鱼群晃着尾巴游过。试着亲手钓起第一条，认认湖里的老邻居，再挑一条多余的拿去镇上换些渔币，慢慢添置行囊吧。」"
            ],
            [
                "阿澄：「手稳下来了，眼睛也亮起来了呢。看来这本《远游渔记》，终于等到下一位肯静下心来动笔的人了。」",
                "阿澄：「把这个带在身边吧——我把渡口那只陪我听了许多年雨声的旧铜铃，改成了自动钓鱼装置。往后忙着别的事时，把它架在岸边，它会替你听风、看漂、候第一道水纹。」",
                "阿澄：「还有这盒蚯蚓，一并捎上吧。等你升到 Lv.5、想顺着清溪往枫叶山里走时，风会把路替你吹开的——对了，若耳畔隐约沉下几声稳稳的鼓点，先别慌，那多半是水里的老主人醒啦。」"
            ],
            "阿澄说，清晨或黄昏的小雨里，给花蜜团沾一片樱瓣，若风里的湖调悄然转急、拔高又沉下轻鼓，春樱湖主或许就会顺声现身。",
            "铃铛第一次响起时，我把自己的名字写在了船票背面。",
            "keepsake:lake_bottle",
            "postcard:lake"),
        new(
            Ch2Id, CreekSiteId, "逆流寻枫", "小岚",
            [Ch1Id],
            [
                new("vol1.ch2.species_5", StoryObjectiveKind.SpeciesAtSite, CreekSiteId, 5, false,
                    "在溪谷发现 5 种内置鱼"),
                new("vol1.ch2.manual_rare_1", StoryObjectiveKind.ManualRareAtSite, CreekSiteId, 1, true,
                    "亲手钓获 1 条溪谷稀有及以上鱼")
            ],
            new("reward:vol1.ch2.complete", Coins: 100, BaitId: ContentSnapshot.Shrimp, BaitUses: 20,
                CollectibleId: "collectible:creek_gauge_rubbing", BagCapacity: 100),
            [
                "小岚：「你就是带着渡口旧日记来的记录员？来得正巧，我刚测完上游那根旧水尺的刻度。」",
                "小岚：「听见水声骤然一轻没？那是鱼贴着石背借力卸劲呢——手别跟着松，立刻把线补紧！」",
                "小岚：「还有个有意思的观测记号——平日里溪水哼的都是舒缓老调；一旦步子忽然变急、音调高了一截，连水底都像擂起了重鼓，那说明下游要来大家伙了，握稳竿子就是！」",
                "小岚：「急流与石后回水，藏着两套完全不同的生态。替我在这段溪谷核实五种鱼，再亲手拉起一条稀有以上的硬家伙——这幅水尺拓印，我就交给你夹进日记。」"
            ],
            [
                "小岚：「干得漂亮！急流里那一下骤然卸力都被你稳稳接住了——看来溪谷的脾气，已经被你摸了个透。」",
                "小岚：「诺，新鲜拓好的水尺归你了，外加一份路费和一盒小虾，往海边走正好趁手。背面藏着个灯塔记号——等你升到 Lv.10，替我去晴空海岸核实下海况吧。」",
                "小岚：「去海岸也记得竖起耳朵——听说那边每逢调子转紧、鼓点一沉，浪花里翻出来的，可比溪谷里还要大得多呢。」"
            ],
            "小岚在观测本页边疾书：晨昏换上蚯蚓守在红叶下游，若水声里的调子骤紧拔高、鼓点沉下来，小心枫焰龙鳟的第二次爆发。",
            "水尺背后刻着和船票一样的灯塔。原来上一位记录员也走过这条路。",
            "keepsake:creek_diary",
            "postcard:creek"),
        new(
            Ch3Id, CoastSiteId, "潮汐彼岸", "望叔",
            [Ch2Id],
            [
                new("vol1.ch3.species_7", StoryObjectiveKind.SpeciesAtSite, CoastSiteId, 7, false,
                    "在海岸发现 7 种内置鱼"),
                new("vol1.ch3.catch_high_tide", StoryObjectiveKind.TideCatchAtSite, CoastSiteId, 1, false,
                    "涨潮时在海岸成功钓获 1 条鱼"),
                new("vol1.ch3.catch_low_tide", StoryObjectiveKind.TideCatchAtSite, CoastSiteId, 1, false,
                    "退潮时在海岸成功钓获 1 条鱼")
            ],
            new("reward:vol1.ch3.complete", Coins: 200, TitleId: "title:lighthouse_recorder",
                CollectibleId: "collectible:route_map", BagCapacity: 120),
            [
                "望叔：「顺着旧水尺寻到灯塔来了？递过来瞧瞧——嗯，墨迹是新的，脚下踩的，倒是同一条老海路。」",
                "望叔：「礁上那道发白的线不是浪沫，是上回大潮晒干的盐。海有呼吸，涨一次，落一次——两回水位都记全了，才算懂了岸。」",
                "望叔：「老守灯人还传下一句口诀：湖有湖的歌，溪有溪的谣，海也有海自己的老调。往常都缓着来；哪天听见它忽然加快、拔高，浪底下又擂起沉甸甸的潮鼓——别走神，海里的王就要巡到灯影底下了。」",
                "望叔：「海风可不似湖溪那般温顺。在这片礁岸摸清七种海鱼，再赶在涨潮与退潮各落一竿——等这两头对上了，旧航线图才算续得起来。」"
            ],
            [
                "望叔：「涨落两潮，一笔不落。好孩子，这张守了半辈子的旧航线图，你如今够格翻到背面瞧瞧了。」",
                "望叔：「瞧这图边，还留着几道未收笔的虚线——远海的群岛也好，内陆的湿地与孤湖也罢，往后风向顺了再慢慢去。拿好这份酬劳，还有这枚『灯塔记录员』的印章。」",
                "望叔：「对了，这张没写终点的空白船票，也交到你手里了。往后不管走到哪片水岸，记得先听听它的调子——王要现身的时候，风会先替你敲响那几声鼓的。」"
            ],
            "望叔朝礁石外侧抬了抬下巴：晨昏涨潮那阵，若海风把调子吹急吹高、礁底响起沉稳潮鼓，苍蓝剑皇就会顺着灯塔碎影破浪而过。",
            "望叔递来一张没写目的地的船票。这回，我知道该把它夹在哪一页了。",
            "keepsake:coast_key",
            "postcard:coast")
    ];

    public static readonly StoryFishGuide[] FishGuides =
    [
        new("00", "清晨的浅水表层常泛起细碎涟漪，似乎爱吃最普通的碎屑。", "短按找节拍即可稳住。", "水面结群，清晨活跃，偏爱浅水与面包屑。"),
        new("01", "芦苇根间的浅水全天都有轻晃，细雨落在水面时，它似乎格外贪恋淡淡的土腥味。", "性子耐得住试探，务必等浮漂彻底沉水再扬竿。", "贴着苇根轻啄觅食，全天可见，雨天尤偏爱蚯蚓。"),
        new("02", "昼日里水草浅滩常漾开宽缓涟漪，一阵甜谷香飘过，便能引来慢悠悠的身影。", "拉力像呼吸般起伏平稳，顺着它长长的摆尾节奏收放即可。", "浅滩啃草游弋，白天活跃，偏爱浅水与玉米。"),
        new("03", "暮色漫过旧石阶，深水处会慢吞吞翻起串串泥泡，撒下谷粒便有厚影靠拢。", "筋骨厚实耐缠斗，留几分余力稳稳拉磨。", "暮色里在石阶下拱泥觅食，黄昏活跃，偏爱深水与玉米。"),
        new("04", "夜色沉入湖底，深泥里偶有细长水痕游走；赶上雨夜，蚯蚓气息最易将它引来。", "猛拧一阵便会骤然卸力，别愣神，赶紧把松线补回。", "藏身软泥之间，夜间与雨天活跃，偏爱深水与蚯蚓。"),
        new("05", "黄昏斜影没入沉木，水底暗处藏着不轻举妄动的伏击客，唯对鲜活小虾动心。", "擅用虚晃一枪，盯紧它第二次变向后再发力。", "沉木暗影里静候猎物，黄昏活跃，偏爱深水与小虾。"),
        new("06", "日影清朗时，旧桥柱中层常有一抹锦色从容巡游，闻见花蜜甜香便肯缓步相迎。", "绕圈摆幅舒展宽大，分段稳步往回收最省心。", "绕着旧桥柱悠然巡游，白天活跃，偏爱中水与花蜜团。"),
        new("07", "晴朗清晨，浅水浮着碎樱光影，偶有一抹粉绯如落瓣掠过，只追甜润花香而来。", "发力干脆又灵巧，水面一起浪纹便先松手避锋。", "在花影涟漪间轻盈穿行，晴朗清晨活跃，偏爱浅水与花蜜团。"),
        new("08", "深夜万籁俱寂，湖心中层浮起一缕月白银辉，仿佛循着幽微花蜜悄然游近。", "莫急着跟上第一拍虚冲，静候第二拍再稳稳控线。", "枕着月色静游觅食，夜间活跃，偏爱中水与花蜜团。"),
        new("09", "渡口旧传：晨昏小雨霏霏时，若湖岸缓调忽然转急扬高、水底隐现轻鼓，以花蜜作引，水色深处便可见逆雨逐樱的庞然芳影。", "换段之前先将张力稳回绿区中央，万莫贪收。", "逆雨逐樱的湖畔之主，仅现身于晨昏小雨，唯认花蜜团；临近时湖调转急升高，隐有轻鼓相随。"),
        new("10", "清晨浅溪迎水处，细碎银影常结成薄雾般的鱼阵，落雨时分更添雀跃。", "手感清脆轻快，小幅轻点顺流带回便是。", "逆着浅流闪耀成群，清晨与雨天活跃，偏爱面包屑。"),
        new("11", "白日碎石中段水势急切，总有几道机灵快影破浪去追跳动的小虾。", "避开它短促锐利的急冲，力歇一瞬立刻抢收。", "于急流碎石间逐食，昼间活跃，偏爱中水与小虾。"),
        new("12", "黄昏石弯回水处总泛起细小水花，轻轻洒落些许面包碎，群影便簇拥过来。", "游着游着会忽地顿住卸力，可别放任鱼线垂松。", "浅滩回水里成群嬉游，黄昏活跃，偏爱浅水与面包屑。"),
        new("13", "阳光透亮的白天，溪石浅面留着一排排啃苔细痕，几粒清香玉米便能将它唤出急流。", "贴石左右游移幅宽，顺势轻放一线再稳稳回引。", "清流石上舔食青苔，白天活跃，偏爱浅水与玉米。"),
        new("14", "夜阑人静或雨声入潭，深处砾石缝间偶有轻响，偏偏对蚯蚓全无防备。", "骤然松劲来得极快，放线可千万别拖久了。", "隐没于深潭砾石之下，夜间与雨天活跃，偏爱深水与蚯蚓。"),
        new("15", "清晨薄雾笼罩浅瀑，下方中层急流里游弋着一身劲道的彩影，对蚯蚓情有独钟。", "浪纹预兆初现便先松手卸压，给爆发留足余地。", "迎着浅瀑飞跃穿流，清晨活跃，偏爱中水与蚯蚓。"),
        new("16", "黄昏拉长岩壁暗影，深潭边潜着眸色敏锐的溪间猎手，见了小虾既警觉又难忍。", "谨防它忽快忽慢的连环变速，宁可求稳莫要抢拍。", "潜伏岩影静候猎物，黄昏活跃，偏爱深水与小虾。"),
        new("17", "午后红枫逐流而下，却有一道身影偏逆着落叶穿行中层，似乎只肯为新鲜蚯蚓停驻。", "冲劲雄浑刚烈，不妨短收长放，徐徐磨去它的锐气。", "逆着飘零枫叶游动，午后活跃，偏爱中水与蚯蚓。"),
        new("18", "深夜深涧幽寂，石隙间偶有一缕琥珀微光晃过，唯独甜润花蜜能将它轻轻唤出暗影。", "看清两段冲锋与中间骤然卸力，千万别闷头死按。", "石隙深处映着琥珀微光，夜间活跃，偏爱深水与花蜜团。"),
        new("19", "观测传闻：晨昏暮色染透红叶下游，若溪谷曲调骤紧拔高、鼓声沉入石底，汹涌湍流里唯有一尾蚯蚓能惊动那道逆瀑而上的火影。", "收尾一冲最为凛冽，务必替右侧红区留足缓冲。", "逆瀑跃焰的溪谷之主，仅于晨昏现身，独认蚯蚓；现身前溪调变急拔高，石底如擂重鼓。"),
        new("20", "晴日浅岸波光银亮，面包碎一落水，便能看见成片银弧闪着微光聚拢。", "合着海浪的轻盈节拍短收即可。", "沿浅岸结成银群，晴朗白天活跃，偏爱浅水与面包屑。"),
        new("21", "晴朗清晨的礁边碎浪里，银青快影贴着浪尖穿梭，专逐跳跃的鲜虾。", "浪头将起、冲刺未发前先提前松线。", "沿着礁边碎浪疾追，晴朗清晨活跃，偏爱浅水与小虾。"),
        new("22", "退潮时分或阴雨天，港口深水底层常传来沉甸甸的咬口，对甜谷香气情有独钟。", "节奏稳如潮水拍岸，匀速收放慢慢磨耗。", "潜行于港口底层，退潮与雨天活跃，偏爱深水与玉米。"),
        new("23", "退潮让潮池一点点露出水面，浅石缝间躲着爱啃小虾的圆滚身影，雨天尤易得见。", "当心它圆滚滚地突然卸力，动作一松立刻补线。", "匿身浅礁潮池，退潮与雨天活跃，偏爱浅水与小虾。"),
        new("24", "晴朗白昼的礁石中层闪着暖橙色泽，总在珊瑚摇影间灵巧折返，寻觅新鲜蚯蚓。", "最爱虚晃假冲，稳住心神等第二拍再接招。", "珊瑚影里折返游弋，晴朗昼间活跃，偏爱中水与蚯蚓。"),
        new("25", "涨潮拍打礁坡时，深处常传来沉稳厚重的咬口——一只鲜虾，便是它最难拒却的邀请。", "底气深厚沉稳，切勿一直满收以免张力过载。", "贴着礁坡沉潜觅食，涨潮活跃，偏爱深水与小虾。"),
        new("26", "清晨外海微亮，中层偶见一道破浪疾驰的银弧，正紧咬着鲜虾群不放。", "狂飙冲刺时须干脆松手，万万不可硬扛海力。", "外海破浪追逐鱼群，清晨活跃，偏爱中水与小虾。"),
        new("27", "晴朗午后的浅海面浮着暖光，偶有宽大而悠慢的圆影侧身晒暖，遇见甜玉米也不拒口。", "当心它漫长而沉甸甸的深海下潜。", "浮于海面悠然晒暖，晴朗午后活跃，偏爱浅水与玉米。"),
        new("28", "晴朗黄昏的浅浪尖上，常掠过一道七彩弧光，一只鲜虾便能唤它破水而飞。", "腾空爆发电光石火，待它落水回稳再稳稳收线。", "贴着霞色浪尖飞掠，晴朗黄昏活跃，偏爱浅水与小虾。"),
        new("29", "灯塔传闻：晨昏涨潮之时，若海调骤急扬高、礁外响起沉稳潮鼓，暖灯碎影间便会掠过一道苍蓝寒芒，破浪紧追鲜虾而去。", "终段绿区窄如刃线，务必分次点放、严守中央。", "逐灯破浪的海岸之主，仅于晨昏涨潮现身，独认小虾；临近时海调更急更高，潮鼓沉沉拍岸。")
    ];

    public static readonly StoryCollectibleDef[] Collectibles =
    [
        new("collectible:creek_gauge_rubbing", "collectible", "水尺拓印", "记入日记，不占鱼篓、无耐久"),
        new("collectible:route_map", "collectible", "未描完的航线图",
            "日记展开一张航线图，地图边缘仍有几条未描完的航线。"),
        new("keepsake:lake_bottle", "keepsake", "漂流瓶",
            "收线时，一只塞着软木塞的玻璃漂流瓶顺着花瓣漂到了脚边。"),
        new("keepsake:creek_diary", "keepsake", "旧日记碎片",
            "落叶被水流掀开一角，石缝里夹着半页浸过溪水的旧日记纸。"),
        new("keepsake:coast_key", "keepsake", "遗失的铜钥匙",
            "退潮的礁石缝里卡着一枚沾满盐霜的黄铜钥匙。"),
        new("postcard:lake", "postcard", "樱岸明信片", "收录萝莉湖畔全部 10 种原生鱼影，风过樱落尽在页间。"),
        new("postcard:creek", "postcard", "枫溪明信片", "收录枫叶溪谷全部 10 种原生鱼影，溪水与红叶一同入画。"),
        new("postcard:coast", "postcard", "灯塔明信片", "收录晴空海岸全部 10 种原生鱼影，潮声与灯火遥遥相映。"),
        new("title:lighthouse_recorder", "title", "灯塔记录员", "完成第三章「潮汐彼岸」，接过守灯人的旧航线图。"),
        new(TitleAlongTheWay, "title", "沿途拾光", "发现首卷全部 30 种原生鱼，将沿途每一缕水光拾进日记。"),
        new(TitleMessenger, "title", "渡口传书人", "走完首卷三章并拓印三王图鉴，替历任记录员再传一程。"),
        new(TitleVolumeComplete, "title", "远游执笔人", "集齐首卷全部 30 种原生鱼并完成隐藏尾声「旧船票的背面」，在琥珀灯光下为这一卷留住水声与墨痕。"),
        new("collectible:barehook_ordinary", "collectible", "空钩余韵",
            "在噩梦难度用空竿直钩钓获任意非鱼王鱼，获得 600 渔币与 5 份花蜜团。"),
        new("collectible:barehook_boss", "collectible", "无饵之证",
            "在噩梦难度用空竿直钩钓获鱼王，获得 3000 渔币与 15 份花蜜团。")
    ];

    public static StoryChapterDef Chapter(string id) => Chapters.FirstOrDefault(c => c.Id == id);

    public static StoryChapterDef ChapterForSite(string siteId) =>
        Chapters.FirstOrDefault(c => c.SiteId == siteId);

    public static StoryFishGuide FishGuide(string id) =>
        FishGuides.FirstOrDefault(g => g.Id == id) ?? new(id, "尚未记录的鱼种。", "", "");

    public static string[] NativeSpecies(string siteId) => siteId switch
    {
        LakeSiteId => NativeRange(0),
        CreekSiteId => NativeRange(10),
        CoastSiteId => NativeRange(20),
        _ => []
    };

    static string[] NativeRange(int start) =>
        Enumerable.Range(start, 10).Select(i => i.ToString("D2")).ToArray();

    public static StoryCollectibleDef Collectible(string id) =>
        Collectibles.FirstOrDefault(c => c.Id == id);

    public static string GuardianSite(string speciesId) => speciesId switch
    {
        "09" => LakeSiteId,
        "19" => CreekSiteId,
        "29" => CoastSiteId,
        _ => ""
    };

    public static string GuardianRubbing(string speciesId) => speciesId switch
    {
        "09" => "Endgame/king_09.png",
        "19" => "Endgame/king_19.png",
        "29" => "Endgame/king_29.png",
        _ => null
    };

    public static string KeepsakeForSite(string siteId) => siteId switch
    {
        LakeSiteId => "keepsake:lake_bottle",
        CreekSiteId => "keepsake:creek_diary",
        CoastSiteId => "keepsake:coast_key",
        _ => null
    };

    public static string PostcardForSite(string siteId) => siteId switch
    {
        LakeSiteId => "postcard:lake",
        CreekSiteId => "postcard:creek",
        CoastSiteId => "postcard:coast",
        _ => null
    };

    public static string KeepsakeDiary(string id) => id switch
    {
        "keepsake:lake_bottle" =>
            "瓶中卷着半张潮湿的船票存根，日期早已晕成淡墨，唯余渡口印章与一行清瘦小字：『樱落时莫急着收线，好鱼总在第二阵风后咬钩；若耳畔曲调骤紧扬高，水下那位旧主多半就醒了。』",
        "keepsake:creek_diary" =>
            "纸背列着一串工整的水尺读数，页脚匆匆补了一笔：『顺流漂来的枫叶打转之处，石下必有回水。上一站是樱湖，下一站风里已带着咸味。』",
        "keepsake:coast_key" =>
            "以它旋开旧灯室的锈铁盒，里头静卧着一本薄薄的留言册。几代人深浅不一的字迹，只反复写着同一句话：『潮会再涨，灯会常亮，替我们把没画完的鱼画下去。』",
        _ => null
    };

    public static void Validate(IEnumerable<StoryChapterDef> chapters = null, IEnumerable<string> siteIds = null)
    {
        var list = (chapters ?? Chapters).ToList();
        var byId = new Dictionary<string, StoryChapterDef>(StringComparer.Ordinal);
        foreach (var chapter in list)
        {
            if (chapter == null || string.IsNullOrWhiteSpace(chapter.Id) || !byId.TryAdd(chapter.Id, chapter))
                throw new InvalidDataException();
            if (string.IsNullOrWhiteSpace(chapter.SiteId))
                throw new InvalidDataException();
        }

        HashSet<string> knownSites = null;
        if (siteIds != null)
        {
            var siteList = siteIds.ToList();
            knownSites = siteList.Where(s => !string.IsNullOrWhiteSpace(s)).ToHashSet(StringComparer.Ordinal);
            if (knownSites.Count != siteList.Count)
                throw new InvalidDataException();
            foreach (var chapter in list)
                if (!knownSites.Contains(chapter.SiteId))
                    throw new InvalidDataException();
        }

        var objectiveIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var chapter in list)
        {
            if (chapter.Objectives == null || chapter.Objectives.Length == 0)
                throw new InvalidDataException();
            foreach (var objective in chapter.Objectives)
            {
                if (objective == null || string.IsNullOrWhiteSpace(objective.Id) ||
                    !objectiveIds.Add(objective.Id) || !Enum.IsDefined(objective.Kind) ||
                    objective.Count <= 0 || string.IsNullOrWhiteSpace(objective.SiteId))
                    throw new InvalidDataException();
                if (knownSites != null && !knownSites.Contains(objective.SiteId))
                    throw new InvalidDataException();
            }
        }

        foreach (var chapter in list)
        {
            if (chapter.Prerequisites == null) continue;
            foreach (var prerequisite in chapter.Prerequisites)
            {
                if (string.IsNullOrWhiteSpace(prerequisite) || !byId.ContainsKey(prerequisite))
                    throw new InvalidDataException();
            }
        }

        // Detect prerequisite cycles with an explicit three-state DFS.
        var state = new Dictionary<string, int>(StringComparer.Ordinal);
        void Visit(string id)
        {
            if (state.TryGetValue(id, out var s))
            {
                if (s == 1) throw new InvalidDataException();
                if (s == 2) return;
            }
            state[id] = 1;
            foreach (var prerequisite in byId[id].Prerequisites ?? [])
                Visit(prerequisite);
            state[id] = 2;
        }
        foreach (var chapter in list)
            Visit(chapter.Id);
    }
}
