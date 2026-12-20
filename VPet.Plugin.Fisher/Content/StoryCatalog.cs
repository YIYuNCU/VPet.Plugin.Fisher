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
    bool AutoDevice = false, string CollectibleId = null, string TitleId = null);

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
    public const string PrologueTitle = "旧渡口的失物箱";
    public const string EpilogueTitle = "旧船票的背面";

    public const string Ch1Id = "vol1.ch1";
    public const string Ch2Id = "vol1.ch2";
    public const string Ch3Id = "vol1.ch3";
    public const string LakeSiteId = "lake";
    public const string CreekSiteId = "creek";
    public const string CoastSiteId = "coast";

    public const string TitleAlongTheWay = "title:along_the_way";
    public const string TitleMessenger = "title:ferry_messenger";

    public static readonly string[] PrologueLines =
    [
        "【旁白】旧渡口的木栈桥边摆着一只掉漆的失物箱。翻开最底层，是一本夹着干樱瓣的《远游渔记》。",
        "【旁白】每一页都画着一段水岸，唯独水下的鱼影被留成了空白轮廓。扉页里夹着一张泛黄的旧船票，背面留着一行字：",
        "【船票背面】「下一站，等你填。」",
        "【行动引导】带上青竹竿和面包屑，从萝莉湖畔开始写下第一页吧。"
    ];

    public static readonly string[] EpilogueLines =
    [
        "【旁白】你将春樱湖主、枫焰龙鳟与苍蓝剑皇的三张鱼王拓印并排叠在旧船票背面，对着灯塔的暖光举起。",
        "【旁白】纸纹间透出一串叠印在一起的历任记录员签名——从渡口、山溪到海岸，每一代人都在同一张船票上留过墨痕。",
        "【日记结语】「旅程没有终点页。这一卷合上，下一卷的空白正在风里翻动。」"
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
            new("reward:vol1.ch1.complete", AutoDevice: true, BaitId: ContentSnapshot.Worm, BaitUses: 20),
            [
                "阿澄：「又有人把那本旧日记翻出来了呀。别急着往远处甩，先在这里听一会儿水声。」",
                "阿澄：「先别收线。看那片花瓣，浮漂沉得比它还低时，才轮到你。」",
                "阿澄：「废弃渡口的木桩长满水草，浅滩里常有鱼群巡游。先试着亲手钓上一条，顺便认认湖里的老住客，再挑一条多出来的拿去镇上换点渔币吧。」"
            ],
            [
                "阿澄：「手稳了，眼也亮了。看来这本《远游渔记》终于等到了下一位肯动笔的人。」",
                "阿澄：「把这个带走吧——我把渡口那只旧铜铃改成了自动钓鱼装置。忙着别的事时，把它架在栈桥上，它会替你听漂声。」",
                "阿澄：「顺便捎上这盒蚯蚓。等你升到 Lv.5、准备好沿着溪流往山里走时，枫叶溪谷的路就为你敞开了。」"
            ],
            "阿澄说，清晨或黄昏的小雨里，给花蜜团沾一片樱瓣，春樱湖主或许会现身。",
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
                CollectibleId: "collectible:creek_gauge_rubbing"),
            [
                "小岚：「你就是带着旧渡口日记来的人？正好，我刚抄完上游的旧水尺。」",
                "小岚：「水声突然轻了？那是鱼躲进了石头背后。别跟着它一起松劲。」",
                "小岚：「急流和石后回水养着截然不同的鱼群。帮我在这段溪谷记下五种鱼，再亲手拉上一条稀罕家伙，我就把水尺拓印送你夹进日记里。」"
            ],
            [
                "小岚：「漂亮！能在急流里稳住这一下突然卸力，看来你已经摸清溪谷的脾气了。」",
                "小岚：「这是刚拓好的旧水尺，还有一点路费和一盒小虾——往海边去用得上。水尺背面刻着一座灯塔的印记，等升到 Lv.10，去晴空海岸看看吧。」"
            ],
            "小岚在观测本边缘记着：晨昏用蚯蚓守在红叶下游，留意枫焰龙鳟的第二次发力。",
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
                CollectibleId: "collectible:route_map"),
            [
                "望叔：「顺着水尺找到灯塔来了？把日记翻开我瞧瞧——嗯，笔迹换人了，可走的还是那条老路。」",
                "望叔：「那道白线不是浪头，是上一次涨潮留下的盐。把两次水位都记下来吧。」",
                "望叔：「海风不像湖水和溪水讲客气。在这片岸边记下七种海鱼，再把涨潮与退潮各记上一竿，这张航线图才算接得上。」"
            ],
            [
                "望叔：「涨潮、退潮都记全了。灯塔的旧航线图，你现在有资格翻到背面。」",
                "望叔：「瞧，图边还留着几条没画完的虚线——群岛也好，内陆的湿地和远湖也好，都是以后才去的地方。收下这份酬劳和『灯塔记录员』的章吧。」",
                "望叔：「还有，这张没写目的地的空白船票归你了。」"
            ],
            "望叔指着礁石外侧：晨昏的涨潮时分，苍蓝剑皇会追着灯影掠过礁石。",
            "望叔递来一张没写目的地的船票。这回，我知道该把它夹在哪一页了。",
            "keepsake:coast_key",
            "postcard:coast")
    ];

    public static readonly StoryFishGuide[] FishGuides =
    [
        new("00", "清晨的浅水表层常泛起细碎涟漪，似乎爱吃最普通的碎屑。", "短按找节拍即可稳住。", "水面结群，清晨活跃，偏爱浅水与面包屑。"),
        new("01", "芦苇根下的浅水区全天都有动静，小雨天似乎更愿意靠近土腥味。", "试探期较长，等浮漂完全沉下再提竿。", "芦苇根下觅食，全天出没，雨天偏爱蚯蚓。"),
        new("02", "白天浅滩水草边常有轻缓水纹，对甜谷香味很有兴趣。", "拉力起伏平稳，顺着长摆节奏收放。", "浅滩啃草，白天活跃，偏爱浅水与玉米。"),
        new("03", "黄昏时分旧石阶下的深水处会翻起泥泡，闻见谷粒便会游近。", "体力偏厚，留出余力稳定收线。", "石阶翻泥，黄昏活跃，偏爱深水与玉米。"),
        new("04", "夜晚深泥底偶尔钻出细长水痕，雨夜里常循着蚯蚓气味现身。", "发力后会突然卸力，留意及时补线。", "泥底钻洞，夜间与雨天活跃，偏爱深水与蚯蚓。"),
        new("05", "黄昏沉木阴影下的深处藏着伏击者，只对鲜活小饵动心。", "容易出现假动作，留意第二次变向。", "沉木伏击，黄昏活跃，偏爱深水与小虾。"),
        new("06", "白天常有鲜亮影子绕着旧桥柱中层巡游，闻到花香便会停步。", "回游幅度较大，适合分段稳步收线。", "绕桥柱巡游，白天活跃，偏爱中水与花蜜团。"),
        new("07", "晴朗清晨的浅水花影里偶见粉光闪过，只追寻甜润花香。", "爆发来得干脆，见浪纹先松手。", "花影中穿行，晴朗清晨活跃，偏爱浅水与花蜜团。"),
        new("08", "深夜湖心偏中层映着淡银微光，似乎循着幽淡花蜜味游弋。", "别急着追第一下假冲，等第二拍稳住。", "借月光觅食，夜间活跃，偏爱中水与花蜜团。"),
        new("09", "渡口传闻：晨昏小雨时分，以花香为引，可见逆雨逐花的巨大身影。", "换段前先回到安全区中央，切勿贪收。", "逆雨逐花的湖畔之主，仅在晨昏小雨现身，独认花蜜团。"),
        new("10", "清晨浅溪迎流处常有成群银影闪动，雨天里尤为活跃。", "节奏轻快，小幅点按顺流收线。", "浅水迎流，清晨与雨天活跃，偏爱面包屑。"),
        new("11", "白天碎石边中段水流急促，有敏捷身影专追小虾而去。", "等它短促冲刺过后再迅速收线。", "碎石边追食，昼间活跃，偏爱中水与小虾。"),
        new("12", "黄昏浅滩回水区常聚着小小水花，撒点面包碎便会靠拢。", "会突然停顿卸力，别让鱼线过松。", "回水区聚群，黄昏活跃，偏爱浅水与面包屑。"),
        new("13", "白天溪石浅面常留有啃藻细痕，清香谷粒能把它引离水流。", "游移幅度大，顺势轻放再回拉。", "石面刮藻，白天活跃，偏爱浅水与玉米。"),
        new("14", "夜深或雨落时，深潭砾石间常有钻动声，对蚯蚓最没有防备。", "卸力来得急，松手切忌过久。", "钻砾藏身，夜间与雨天活跃，偏爱深水与蚯蚓。"),
        new("15", "清晨浅瀑下方的中层急流里，有劲道十足的身影偏好蚯蚓。", "预兆一出现便先放线，留足张力余量。", "跃过浅瀑，清晨活跃，偏爱中水与蚯蚓。"),
        new("16", "黄昏岩影深潭处常有敏锐猎手潜伏，对小虾格外警觉。", "防范连续变速，宁稳勿急。", "躲岩影捕食，黄昏活跃，偏爱深水与小虾。"),
        new("17", "午后逆着漂落枫叶游动的中层身影，似乎只认新鲜蚯蚓。", "爆发强劲，采用短收长放消耗体力。", "追落叶逆流，午后活跃，偏爱中水与蚯蚓。"),
        new("18", "深夜深涧石隙偶现琥珀微光，甜润花香才能将它唤出暗影。", "辨清双峰与中间卸力，切忌盲目按住。", "石隙微光，夜间活跃，偏爱深水与花蜜团。"),
        new("19", "观测传闻：晨昏红叶下游的湍流里，唯有蚯蚓能引动逆瀑之影。", "末段冲刺猛烈，务必留出右侧余量。", "逆瀑跃水的溪谷之主，仅在晨昏现身，独认蚯蚓。"),
        new("20", "晴朗白天的浅岸水色银亮，碎屑撒下便能看见成片游影。", "随海浪节拍短收即可。", "沿岸结群，晴天白天活跃，偏爱浅水与面包屑。"),
        new("21", "晴朗清晨的礁边浅浪里，有快影逐浪追逐鲜虾。", "浪起冲刺前先提前放线。", "礁边逐浪，晴朗清晨活跃，偏爱浅水与小虾。"),
        new("22", "退潮或雨天时，港口深水底层常有沉稳咬口，偏爱谷物香气。", "保持匀速收放，稳步磨耗体力。", "港口底层，退潮与雨天活跃，偏爱深水与玉米。"),
        new("23", "退潮露出潮池时，浅石缝间藏着爱啃小虾的圆滚身影，雨天更常见。", "时刻提防突然卸力，迅速补线。", "潮池藏身，退潮与雨天活跃，偏爱浅水与小虾。"),
        new("24", "晴朗昼间的礁石中层闪着暖橙色彩，会在珊瑚影间折返寻觅蚯蚓。", "容易假冲，稳住节奏等第二拍。", "珊瑚间折返，晴朗昼间活跃，偏爱中水与蚯蚓。"),
        new("25", "涨潮时礁坡深处传来厚重咬口，鲜虾是它最难拒绝的诱惑。", "体力深厚，别持续满收以免过载。", "礁坡下潜，涨潮活跃，偏爱深水与小虾。"),
        new("26", "清晨外海偏中层偶见高速破浪的银弧，紧追鲜虾群而来。", "冲刺阶段须完整松手，莫硬扛拉力。", "外海追群，清晨活跃，偏爱中水与小虾。"),
        new("27", "晴朗午后浅海面偶见宽大慢影晒暖，对甜玉米并不抗拒。", "留意它漫长而沉重的下潜阶段。", "海面晒暖，晴朗午后活跃，偏爱浅水与玉米。"),
        new("28", "晴朗黄昏的浅浪尖上掠过七彩弧光，常被鲜虾引出水面。", "爆发极快，待其落水回稳后再收线。", "掠过浪尖，晴朗黄昏活跃，偏爱浅水与小虾。"),
        new("29", "灯塔传闻：晨昏涨潮时分，礁外灯影里会有蓝芒破浪追逐鲜虾。", "末段张力极窄，须分次放线严守中心。", "灯影中突进的海岸之主，仅在晨昏涨潮现身，独认小虾。")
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
        new("postcard:lake", "postcard", "樱岸明信片", "集齐萝莉湖畔 10 种原生鱼。"),
        new("postcard:creek", "postcard", "枫溪明信片", "集齐枫叶溪谷 10 种原生鱼。"),
        new("postcard:coast", "postcard", "灯塔明信片", "集齐晴空海岸 10 种原生鱼。"),
        new("title:lighthouse_recorder", "title", "灯塔记录员", "完成第三章「潮汐彼岸」。"),
        new(TitleAlongTheWay, "title", "沿途拾光", "首卷原生 30 种鱼全部发现。"),
        new(TitleMessenger, "title", "渡口传书人", "完成首卷三章并登记三王图鉴。")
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
            "瓶里卷着半张旧船票存根，日期早已晕开，只剩渡口印章和一行小字：『樱落时莫急着收线，好鱼总在第二阵风后咬钩。』",
        "keepsake:creek_diary" =>
            "纸页记着一串工整的水尺读数，末尾补了一句：『顺流漂来的枫叶转弯处，石下必有回水。上一站是湖，下一站听见了海风。』",
        "keepsake:coast_key" =>
            "用它打开旧灯室的铁盒，里面是一本薄薄的留言册。不同年代的笔迹只写着同一句话：『潮会再涨，灯会常亮，替我们把没画完的鱼画下去。』",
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
