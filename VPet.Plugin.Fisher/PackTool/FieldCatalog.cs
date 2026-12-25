using System;
using System.Collections.Generic;
using System.Linq;

namespace VPet.Plugin.Fisher.PackTool;

internal sealed class FieldOption
{
    public string Value;
    public string Label;
    public override string ToString() => Label ?? Value;
}

internal sealed class FieldSpec
{
    public string Path;
    public string Label;
    public string Group = "基础";
    public string Type = "text";
    public string Hint = "";
    public string Folder = "";
    public bool Required;
    public bool Full;
    public bool Integer;
    public double? Min;
    public double? Max;
    public List<FieldOption> Options;
}

internal static class FieldCatalog
{
    private static FieldSpec F(string path, string label, string group, string type = "text", bool required = false,
        string hint = "", bool full = false, double? min = null, double? max = null, bool integer = false)
    {
        return new FieldSpec
        {
            Path = path, Label = label, Group = group, Type = type, Required = required, Hint = hint,
            Full = full, Min = min, Max = max, Integer = integer
        };
    }

    private static FieldSpec Num(string path, string label, string group, bool required, double? min, double? max,
        string hint = "", bool integer = false)
    {
        var f = F(path, label, group, "number", required, hint, false, min, max, integer);
        return f;
    }

    private static FieldSpec Sel(string path, string label, string group, bool required, params string[] options)
    {
        return new FieldSpec
        {
            Path = path, Label = label, Group = group, Type = "select", Required = required,
            Options = options.Select(v => new FieldOption { Value = v, Label = Display(v) }).ToList()
        };
    }

    public static string Display(string value)
    {
        switch (value)
        {
            case "common": return "common · 普通";
            case "fine": return "fine · 优良";
            case "rare": return "rare · 稀有";
            case "epic": return "epic · 史诗";
            case "legendary": return "legendary · 传说";
            case "king": return "king · 鱼王";
            case "legacy": return "legacy · 旧版节奏";
            case "gentle": return "gentle · 温和";
            case "drift": return "drift · 漂流";
            case "sprint": return "sprint · 冲刺";
            case "stop_go": return "stop_go · 走走停停";
            case "endurance": return "endurance · 耐力";
            case "cunning": return "cunning · 狡猾";
            case "any": return "any · 不限";
            case "shallow": return "shallow · 浅水";
            case "mid": return "mid · 中水";
            case "deep": return "deep · 深水";
            case "none": return "none · 不限";
            case "dawn": return "dawn · 清晨";
            case "day": return "day · 白天";
            case "afternoon": return "afternoon · 午后";
            case "dusk": return "dusk · 黄昏";
            case "night": return "night · 夜晚";
            case "dawn_dusk": return "dawn_dusk · 清晨与黄昏";
            case "high": return "high · 满潮";
            case "low": return "low · 干潮";
            case "rain": return "rain · 雨天";
            case "sun": return "sun · 晴天";
            case "species": return "species · 指定鱼种";
            case "site": return "site · 指定场地";
            case "quality": return "quality · 指定品质";
            case "1": return "1 · 普通及以上";
            case "2": return "2 · 优良及以上";
            case "3": return "3 · 稀有及以上";
            case "4": return "4 · 史诗及以上";
            case "true": return "是";
            case "false": return "否";
            default: return value;
        }
    }

    public static List<FieldSpec> For(string kind, PackData pack)
    {
        var list = new List<FieldSpec>();
        switch (kind)
        {
            case "fish":
                list.Add(F("id", "鱼 ID", "基础", required: true, hint: "小写字母/数字/下划线/连字符，以字母开头，≤48 字符；例如 amber_dace"));
                list.Add(new FieldSpec { Path = "name", Label = "名称", Group = "基础", Type = "name", Required = true });
                list.Add(new FieldSpec { Path = "image", Label = "鱼类图片（PNG）", Group = "基础", Type = "image", Required = true, Folder = "fish", Hint = "自动复制到 assets/fish/；PNG ≤2048×2048" });
                list.Add(new FieldSpec { Path = "sites", Label = "分布场地", Group = "基础", Type = "sites", Required = true, Hint = "可勾选内置场地或本包场地；也可填写其他包的 包ID:场地ID" });
                list.Add(Sel("rank", "品质", "基础", true, "common", "fine", "rare", "epic", "legendary", "king"));
                list.Add(F("group", "分组", "基础", hint: "默认 default；用于场地 allowedGroups 过滤"));
                list.Add(Num("weight", "抽中权重", "基础", true, 0.01, 100, "同品质内按权重抽取，默认 1"));
                list.Add(new FieldSpec { Path = "grams", Label = "克重范围（最小 / 最大）", Group = "基础", Type = "pair", Required = true, Integer = true, Min = 1, Max = 1000000, Hint = "闭区间，最小值不能大于最大值" });

                list.Add(Num("energy", "体力", "行为与难度", true, 10, 600, "收线阶段消耗的鱼的体力", integer: true));
                list.Add(Num("reactionSeconds", "咬钩反应窗口（秒）", "行为与难度", true, 0.5, 6, "真咬后可提竿的时间", integer: false));
                list.Add(Num("bandFactor", "容错倍率 bandFactor", "行为与难度", true, 0.5, 1.1, "越小越难，同时收窄左右黄区；1 为标准"));
                list.Add(Num("pullSpeed", "拉力速度 pullSpeed", "行为与难度", true, 1, 18, "1–18；与场地、重量难度上界之积必须 < 32"));
                list.Add(Num("baseWaitSeconds", "基础等待（秒）", "行为与难度", true, 3, 120, "入水到咬钩的平均秒数（标准适配）"));
                list.Add(Sel("behavior", "行为模式", "行为与难度", false, "legacy", "gentle", "drift", "sprint", "stop_go", "endurance", "cunning", "king"));
                list.Add(Num("period", "行为周期（秒）", "行为与难度", false, 0.1, 120, "可选，默认 2"));
                list.Add(Num("amplitude", "行为幅度", "行为与难度", false, 0, 1, "可选，默认 0.25"));
                list.Add(Num("wear", "磨损", "行为与难度", false, 1, 5, "可选，钓竿耐久损耗，默认 1", integer: true));
                list.Add(Num("star", "星级", "行为与难度", false, 1, 5, "可选，图鉴星级，默认 1", integer: true));

                list.Add(Sel("landingPref", "落点偏好", "偏好与经济", false, "any", "shallow", "mid", "deep"));
                list.Add(Sel("timePref", "时段偏好", "偏好与经济", false, "none", "dawn", "day", "afternoon", "dusk", "night", "dawn_dusk"));
                list.Add(Sel("tidePref", "潮汐偏好", "偏好与经济", false, "none", "high", "low"));
                list.Add(Sel("weatherPref", "天气偏好", "偏好与经济", false, "none", "rain", "sun"));
                list.Add(F("preferredBait", "偏好鱼饵 ID", "偏好与经济", hint: "例如 core:worm 或 本包ID:饵ID"));
                list.Add(Num("priceBase", "基础售价", "偏好与经济", false, 0, 1000000000, "渔币基础价，可选", integer: true));
                list.Add(Num("xpBase", "基础经验", "偏好与经济", false, 0, 1000000000, "经验基础值，可选", integer: true));
                list.Add(Num("weightDifficulty.min", "重量难度系数下限", "偏好与经济", false, 0.5, 1.5, "可选，默认 0.90"));
                list.Add(Num("weightDifficulty.max", "重量难度系数上限", "偏好与经济", false, 0.5, 1.5, "可选，默认 1.10；下限不能大于上限", integer: false));

                list.Add(new FieldSpec { Path = "baitRates", Label = "鱼饵咬钩倍率", Group = "鱼饵速率", Type = "rates", Required = true, Full = true, Hint = "每行一条：饵ID=倍率；倍率为 0（不咬钩）或 0.1–4。例如：core:worm=1。内置饵：core:bread / core:worm / core:nectar / core:corn / core:shrimp" });
                break;

            case "rods":
                list.Add(F("id", "钓竿 ID", "基础", required: true, hint: "小写字母开头，≤48 字符；例如 reed_rod"));
                list.Add(new FieldSpec { Path = "name", Label = "名称", Group = "基础", Type = "name", Required = true });
                list.Add(new FieldSpec { Path = "icon", Label = "钓竿图标（PNG）", Group = "基础", Type = "image", Required = true, Folder = "rod", Hint = "自动复制到 assets/rod/" });
                list.Add(Num("yellowRight", "右侧黄区点数", "基础", true, 1, 30, "1–30；越大右侧黄区越宽", integer: true));
                list.Add(Num("maxDurability", "最大耐久", "商店与耐久", false, 1, 1000000, "可选，默认 100", integer: true));
                list.Add(Num("repairPrice", "修理价格", "商店与耐久", false, 0, 1000000000, "可选，默认 20", integer: true));
                list.Add(Num("price", "购买价格", "商店与耐久", false, 0, 1000000000, "可选，默认 0", integer: true));
                list.Add(Sel("purchasable", "可购买", "商店与耐久", false, "true", "false"));
                break;

            case "baits":
                list.Add(F("id", "饵料 ID", "基础", required: true, hint: "小写字母开头，≤48 字符；例如 mayfly"));
                list.Add(new FieldSpec { Path = "name", Label = "名称", Group = "基础", Type = "name", Required = true });
                list.Add(new FieldSpec { Path = "icon", Label = "饵料图标（PNG）", Group = "基础", Type = "image", Required = true, Folder = "bait", Hint = "自动复制到 assets/bait/" });
                list.Add(Num("defaultRate", "默认倍率", "基础", true, 0, 4, "0 或 0.1–4；对其他未配置鱼种的默认咬钩倍率"));
                list.Add(new FieldSpec { Path = "fishRates", Label = "鱼种咬钩倍率", Group = "鱼种速率", Type = "rates", Required = true, Full = true, Hint = "每行一条：鱼ID=倍率；例如 core:01=1.5 或 本包ID:鱼ID=2。内置鱼 ID 为 core:00 至 core:29" });
                list.Add(Num("usesPerPortion", "每份次数", "商店与补充", false, 1, 1000000, "可选，默认 20", integer: true));
                list.Add(Num("price", "购买价格", "商店与补充", false, 0, 1000000000, "可选，默认 40", integer: true));
                list.Add(Sel("purchasable", "可购买", "商店与补充", false, "true", "false"));
                list.Add(Sel("freeRefill", "免费补充", "商店与补充", false, "true", "false"));
                break;

            case "sites":
                list.Add(F("id", "场地 ID", "基础", required: true, hint: "小写字母开头，≤48 字符；完整引用为 包ID:场地ID"));
                list.Add(new FieldSpec { Path = "name", Label = "名称", Group = "基础", Type = "name", Required = true });
                list.Add(new FieldSpec { Path = "image", Label = "场景图片（PNG）", Group = "基础", Type = "image", Required = true, Folder = "site", Hint = "自动复制到 assets/site/；PNG ≤2048×2048" });
                list.Add(Num("leftYellow", "左侧黄区点数", "基础", true, 1, 26, "1–26；越大左侧黄区越宽", integer: true));
                list.Add(Num("pullFactor", "拉力倍率", "基础", true, 0.5, 1.3, "0.5–1.3；影响该场地的鱼拉力"));
                list.Add(Num("unlockLevel", "解锁等级", "基础", false, 1, 99, "可选，默认 1", integer: true));
                list.Add(F("requiresChapter", "需要章节", "基础", hint: "可选，例如 chapter_1；留空表示无章节要求"));
                list.Add(new FieldSpec { Path = "allowedGroups", Label = "允许的鱼分组", Group = "基础", Type = "list", Hint = "英文逗号分隔；留空表示不按组过滤。例如 pond_a, pond_b" });
                list.Add(new FieldSpec { Path = "petPlace", Label = "桌宠站位（X / Y）", Group = "基础", Type = "pair", Min = 0, Max = 2048, Hint = "可选，默认 (260, 650)；场景图片上的像素坐标" });
                list.Add(Num("petOffset", "桌宠水平偏移", "基础", false, -300, 300, "可选，默认 0"));
                list.Add(Sel("showTide", "显示潮汐", "基础", false, "true", "false"));

                list.Add(F("boss.fishId", "鱼王鱼种 ID", "鱼王条件（可选）", hint: "完整鱼 ID，例如 本包ID:king_fish；必须指向本场地内 rank 与 behavior 均为 king 的鱼"));
                list.Add(Sel("boss.time", "鱼王时段", "鱼王条件（可选）", false, "any", "dawn_dusk"));
                list.Add(Sel("boss.weather", "鱼王天气", "鱼王条件（可选）", false, "any", "rain", "sun"));
                list.Add(Sel("boss.tide", "鱼王潮汐", "鱼王条件（可选）", false, "any", "high", "low"));
                list.Add(F("boss.bait", "鱼王指定鱼饵 ID", "鱼王条件（可选）", hint: "可选，例如 core:nectar 或 本包ID:饵ID"));
                break;

            case "orders":
                list.Add(F("id", "委托 ID", "基础", required: true, hint: "小写字母开头，≤48 字符；注册为 包ID:委托ID"));
                list.Add(new FieldSpec { Path = "requirement", Label = "委托要求文案", Group = "基础", Type = "name", Required = true, Hint = "至少填写简体中文，最多 160 字符" });
                list.Add(Sel("kind", "委托类型", "基础", true, "species", "site", "quality"));
                list.Add(F("siteId", "目标场地 ID", "基础", required: true, hint: "内置 lake / creek / coast，或本包场地 包ID:场地ID"));
                list.Add(Num("count", "提交数量", "基础", true, 1, 10, "1–10", integer: true));
                list.Add(Num("rewardCoins", "奖励渔币", "基础", true, 0, 1000000000, "非负整数", integer: true));
                list.Add(Num("rewardXp", "奖励经验", "基础", true, 0, 1000000000, "rewardXp > 0 或 rewardBaitUses > 0 至少满足一项", integer: true));
                list.Add(F("speciesId", "指定鱼种 ID", "条件字段", hint: "仅 kind=species 时生效。例如 core:01 或 本包ID:鱼ID；不得指向鱼王，且必须分布于目标场地"));
                list.Add(Sel("minRank", "最低品质等级", "条件字段", false, "1", "2", "3", "4"));
                list.Add(F("rewardBaitId", "奖励鱼饵 ID", "奖励与权重", hint: "可选，例如 core:worm 或 本包ID:饵ID"));
                list.Add(Num("rewardBaitUses", "奖励鱼饵次数", "奖励与权重", false, 1, 1000000, "可选；填写次数时必须填写奖励鱼饵 ID", integer: true));
                list.Add(Num("weight", "抽取权重", "奖励与权重", false, 0.1, 100, "可选，默认 1；多个外部委托间按权重抽取"));
                break;
        }
        return list;
    }
}
