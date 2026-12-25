using System;
using System.Collections.Generic;

namespace VPet.Plugin.Fisher;

// Generated from docs/1.1.0/texts.json (authored by the yapi-gemini/gemini-helium text pass).
// Keys are simplified Chinese source strings resolved through the four language packs.
internal static class MatchItemTexts
{
    static readonly Dictionary<string, (string Name, string Description)> Texts = new(StringComparer.Ordinal)
    {
        ["DEF-1"] = ("清流净手巾", "瞬发清除全部干扰；INF-4预警期间可抵消待生效干扰。不清加速与经济代价。"),
        ["DEF-2a"] = ("轻苇护漂", "10秒内抵挡下一次干扰，到期未触发失效；不挡加速与经济代价，同族刷新不叠加。"),
        ["DEF-2b"] = ("青竹护漂", "30秒内抵挡下一次干扰，到期未触发失效；不挡加速与经济代价，同族刷新不叠加。"),
        ["DEF-2c"] = ("磐石护漂", "60秒内抵挡下一次干扰，到期未触发失效；不挡加速与经济代价，同族刷新不叠加。"),
        ["DEF-3a"] = ("稳线松香", "10秒内断线容忍0.5→0.8秒，脱钩累积−35%、张力变化−15%，无代价；同族刷新。"),
        ["DEF-3b"] = ("沉坠铅豆", "10秒内断线容忍0.5→0.8秒，脱钩−35%、张力−15%，代价候鱼速度−15%；同族刷新。"),
        ["INT-1a"] = ("碎涟石子", "12秒内令对手候鱼速度−10%（仅候鱼生效）；可被防御挡或清，同族刷新不叠加。"),
        ["INT-1b"] = ("搅波浮木", "12秒内令对手候鱼速度−15%（仅候鱼生效）；可被防御挡或清，同族刷新不叠加。"),
        ["INT-1c"] = ("急流竹筏", "12秒内令对手候鱼速度−20%（封顶，仅候鱼生效）；可被防御挡或清，同族刷新。"),
        ["INT-2a"] = ("绊线浮萍", "10秒内令对手张力变化+10%、脱钩累积+10%；可被防御挡或清，同族刷新不叠加。"),
        ["INT-2b"] = ("绕涡水草", "10秒内令对手张力变化+15%、脱钩累积+15%；可被防御挡或清，同族刷新不叠加。"),
        ["INT-2c"] = ("激流漩泥", "10秒内令对手张力变化+20%、脱钩累积+20%；可被防御挡或清，同族刷新不叠加。"),
        ["INT-3"] = ("溪雾纸灯", "8秒内隐藏对手行为与脱钩预警及咬钩环，浮漂仍可见；可被防御挡或清。"),
        ["ACC-1"] = ("顺流羽漂", "12秒内候鱼速度+35%；代价：反应窗口−20%、受干扰时长+25%；加速类互斥。"),
        ["ACC-2"] = ("急旋摇柄", "10秒内收线鱼体力消耗+30%；代价：张力变化+20%、脱钩累积+15%；加速类互斥。"),
        ["ACC-3"] = ("枫焰强弦", "8秒内体力消耗+50%、积分+10%；张力+35%、脱钩+30%、窗口−10%；加速互斥。"),
        ["INF-1"] = ("望水竹筒", "查看对手已用与生效中的信息/经济/加速及剩余次数；不显示携带与未用项，不公开提示。"),
        ["INF-2"] = ("水尺速写", "准备阶段开启，开局显示对手携带构成快照；占1携带位与1次使用，不公开提示。"),
        ["INF-3"] = ("擂台明镜", "准备阶段开启，全程显示对手携带及已用剩余；占1携带位与1次使用，开启时全房广播。"),
        ["INF-4a"] = ("听风铜铃", "10秒内延迟下一次干扰3秒并红圈预警，可用任意防御抵消；每局限1次，触发即止。"),
        ["INF-4b"] = ("候潮风铃", "30秒内延迟下一次干扰3秒并红圈预警，可用任意防御抵消；每局限1次，触发即止。"),
        ["INF-4c"] = ("守溪警钟", "60秒内延迟下一次干扰3秒并红圈预警，可用任意防御抵消；每局限1次，触发即止。"),
        ["ECO-1"] = ("鎏金鱼秤", "本竿或下一竿收线积分+20%；代价：鱼体力+15%、脱钩+15%；失败仍耗，经济互斥。"),
        ["ECO-2"] = ("溪谷赏签", "25秒内收线积分+30%；代价：候鱼−15%、体力+15%、脱钩+15%；经济类互斥。"),
        ["ECO-3"] = ("擂台锦帖", "15秒内收线积分+50%；代价：张力+25%、脱钩+25%、反应窗口−15%；经济互斥。"),
    };

    public static string Name(string id) => Texts.TryGetValue(id ?? "", out var t) ? t.Name : id ?? "";
    public static string Description(string id) => Texts.TryGetValue(id ?? "", out var t) ? t.Description : "";
}

internal static class MatchStoryTexts
{
    public const string Title = "水尺来笺";
    public const string UnlockHint = "完成第二章「逆流寻枫」结语后开启";
    public static readonly string[] Lines =
    [
        "第二章「逆流寻枫」的结语刚刚落笔不久，一封夹着干枫叶、钤有水尺印记的信笺便悄悄送到了手边，字里行间仍带着溪谷的微凉水气。",
        "小岚：「记录员近来可好？《钓鱼日记》里新辟了一处『溪畔同钓』，我顺手替大家搭好了水尺擂台。得空时来访客表坐坐，咱们与好友同岸切磋几竿吧。」",
        "小岚：「擂台限二至四人同场，计时分胜负。场内统一鱼况与赛事竿饵，不拼旧日家当，只看抛竿手艺与赛事道具的出手时机；每枚道具都要算好次数与冷却。」",
        "小岚：「入场费50渔币，奖池按人数由冠军独得90%/85%/80%，余额回收。赛获不入鱼篓、图鉴、剧情与订单，不发经验，经济道具只折积分。」",
        "小岚：「先到《钓鱼日记》菜单『溪畔同钓』逛商店、理背包：每局带5用3，共享冷却15秒，INF-4限1次；再由主界面互动菜单开访客表『钓鱼对局』。」",
        "小岚：「房主选好钓场与3/5/7/10分钟时长，全员就绪即可开赛。水岸切磋贵在投契，请与可信好友对局。愿各位静听溪声，尽兴而归。」",
    ];
}

internal static class MatchOnlineTexts
{
    public const string ModeName = "溪畔同钓";
    public const string LocalMode = "本地模式";
    public const string OnlineMode = "在线模式";
    public const string Backpack = "背包";
    public const string OpenHome = "前往溪畔同钓主页";
    public const string VisitorHint = "商店与背包已移至「溪畔同钓」主页，此处仅需确认设置、准备并开赛。";
    public const string Tagline = "2–4 人同岸限时垂钓，统一鱼况与竿饵，以积分与道具时机见高下。";
    public const string MainHint = "先在商店置办道具、去背包整理携带栏，再前往主界面访客表开启对局。";
    public const string ShopIntro = "以渔币选购 25 件水尺赛事道具；赛前带齐，方能从容应对风云变幻的鱼情。";
    public const string BackpackIntro = "整理本局携带栏：每场最多携带 5 枚、最多使用 3 枚，共享冷却 15 秒；局外信息道具亦在此查看与调配。";
    public const string GuideTitle = "如何前往访客表开赛";
    public const string GuideNote = "水岸切磋贵在投契，请仅与可信好友对局。比赛渔获不计入鱼篓、图鉴、剧情与订单，也不发放经验，不影响单人存档。";
    public const string CarryCountItem = "携带 ×{0}";
    public const string OwnedCount = "已持有 {0}";
    public const string OpenVisitor = "前往访客表";
    public const string VisitorUnavailable = "请从主界面互动菜单打开访客表";
    public static readonly string[] GuideSteps =
    [
        "在 VPet 主界面的互动菜单中打开访客表，创建或加入好友房间。",
        "切换至访客表的「钓鱼对局」页签，确认房主选择的钓场与 3/5/7/10 分钟时长。",
        "先在背包整理好携带道具，确认全员就绪后，由房主点击开始对局。",
    ];
}
