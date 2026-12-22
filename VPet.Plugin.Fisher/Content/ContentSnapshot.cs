using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace VPet.Plugin.Fisher;

internal record LocalName(string Core, JsonElement Values = default)
{
    public string Text(string language, Func<string,string> translate)
    {
        if (Core != null) return translate(Core);
        if (Values.TryGetProperty(language, out var text)) return text.GetString();
        return Values.GetProperty("zh-Hans").GetString();
    }
}

internal record FishDef(string Id, LocalName Name, string Image, ImmutableArray<string> Sites, int Rank,
    double Weight, int Min, int Max, int Energy, double Reaction, decimal BandFactor, double PullSpeed,
    double BaseWait, ImmutableDictionary<string,double> BaitRates)
{
    public string SaveId => Id.StartsWith("core:", StringComparison.Ordinal) ? Id[5..] : Id;
    public bool Builtin { get; init; }
    public string Group { get; init; } = "default";
    public FishBehavior Behavior { get; init; } = FishBehavior.Legacy;
    public double Period { get; init; } = 2;
    public double Amplitude { get; init; } = .25;
    public int Wear { get; init; } = 1;
    public int Star { get; init; } = 1;
    public string PreferredBait { get; init; }
    public Landing LandingPref { get; init; } = Landing.Any;
    public TimePref TimePref { get; init; } = TimePref.None;
    public TidePref TidePref { get; init; } = TidePref.None;
    public WeatherPref WeatherPref { get; init; } = WeatherPref.None;
    public int PriceBase { get; init; } = 8;
    public int XpBase { get; init; } = 5;
    public double WeightMin { get; init; } = 1;
    public double WeightMax { get; init; } = 1;
    public bool ModernAuto { get; init; }
    public double ActiveWeight(Waters water)
    {
        // Kings use their hard encounter conditions and never receive landing/environment weights.
        if (!Builtin || Rank == 5) return 1;
        double w = 1;
        bool timeMatch = TimePref switch
        {
            TimePref.Dawn => water.Hour is >= 5 and < 8,
            TimePref.Day => water.Hour is >= 8 and < 17,
            TimePref.Afternoon => water.Hour is >= 12 and < 17,
            TimePref.Dusk => water.Hour is >= 17 and < 20,
            TimePref.Night => water.Hour >= 20 || water.Hour < 5,
            TimePref.DawnDusk => water.Hour is >= 5 and < 8 or >= 17 and < 20,
            _ => false
        };
        if (timeMatch) w *= 1.5;
        bool tideMatch = TidePref switch { TidePref.High => water.HighTide, TidePref.Low => !water.HighTide, _ => false };
        if (tideMatch) w *= 1.5;
        bool weatherMatch = WeatherPref switch
        {
            WeatherPref.Rain => water.Weather is 2 or 3,
            WeatherPref.Sun => water.Weather == 0,
            _ => false
        };
        if (weatherMatch) w *= 1.5;
        return w;
    }
}
internal record RodDef(string Id, LocalName Name, string Icon, int YellowRight)
{
    public bool Builtin { get; init; }
    public int MaxDurability { get; init; } = 100;
    public int RepairPrice { get; init; } = 20;
    public int Price { get; init; } = 0;
    public bool Purchasable { get; init; }
    public int MaxWear { get; init; } = 3;
    public int UnlockLevel { get; init; } = 1;
    public string RequiresChapter { get; init; }
}
internal record BaitDef(string Id, LocalName Name, string Icon, double DefaultRate, ImmutableDictionary<string,double> FishRates)
{
    public bool Builtin { get; init; }
    public int UsesPerPortion { get; init; } = 20;
    public int Price { get; init; } = 40;
    public bool FreeRefill { get; init; }
    public bool Infinite { get; init; }
    public bool Purchasable { get; init; } = true;
}
internal record BossRule(string FishId, bool DawnDusk, WeatherPref Weather, int? ExactWeather, TidePref Tide, string Bait);
internal record SiteDef(string Id, LocalName Name, string Image, int LeftYellow, double PullFactor,
    int UnlockLevel, string RequiresChapter, ImmutableArray<string> AllowedGroups,
    int PetPlaceX, int PetPlaceY, int PetOffset, bool ShowTide, BossRule Boss)
{
    public bool Builtin { get; init; }
}
internal record AnimationDef(string Id, string PetId, JsonElement Actions, ImmutableDictionary<string,string> Resources);
internal record OrderDef(string Id, LocalName Requirement, OrderKind Kind, string SpeciesId, string SiteId,
    int Count, int MinRank, long RewardCoins, int RewardXp, string RewardBaitId, int RewardBaitUses,
    double Weight, string PackId);
internal record PackInfo(string Id, LocalName Name, string Version, bool Enabled,
    string ApiVersion = "1.0", string Status = "Ok", bool Outdated = false);

internal sealed class ContentSnapshot
{
    public const string Bamboo = "core:bamboo", Bread = "core:bread", Worm = "core:worm", Nectar = "core:nectar", Corn = "core:corn", Shrimp = "core:shrimp";
    public const string BareHook = "core:barehook";
    public const string WoodRod = "core:lightwood", FiberRod = "core:fiberglass", CarbonRod = "core:carbon", SeaRod = "core:seabreeze";
    public const int AutoDeviceMax = 120, AutoDeviceRepair = 120, BreadRefillThreshold = 15;
    public static int FreeRefillThreshold(string baitId) => baitId == Bread ? BreadRefillThreshold : 1;
    // Built-in site IDs retained for old saves and compatibility tests.
    public static readonly ImmutableArray<string> Sites = ["lake", "creek", "coast"];
    static readonly string[] Ranks = ["common", "fine", "rare", "epic", "legendary", "king"];
    public readonly ImmutableArray<SiteDef> SiteDefs;
    public readonly ImmutableArray<string> SiteIds;
    public readonly ImmutableArray<FishDef> Fish;
    public readonly ImmutableArray<RodDef> Rods;
    public readonly ImmutableArray<BaitDef> Baits;
    public readonly ImmutableArray<OrderDef> OrderDefs;
    public readonly ImmutableArray<AnimationDef> Animations;
    public readonly ImmutableArray<PackInfo> Packs;
    public readonly ImmutableArray<PackIssue> Issues;
    readonly ImmutableDictionary<string, byte[]> images;
    readonly ImmutableDictionary<string, SiteDef> siteById;
    public readonly string Version = Guid.NewGuid().ToString("N");
    public Stream OpenImage(string key) => images.TryGetValue(key, out var bytes) ? new MemoryStream(bytes, false) : null;
    public SiteDef SiteAt(string siteId) => siteId != null && siteById.TryGetValue(siteId, out var site) ? site : null;
    public OrderDef OrderDefAt(string id) => string.IsNullOrEmpty(id) ? null : OrderDefs.FirstOrDefault(o => o.Id == id);
    public int SiteIndex(string siteId) => string.IsNullOrEmpty(siteId) ? -1 : SiteIds.IndexOf(siteId);
    public IEnumerable<FishDef> At(string siteId)
    {
        var site = SiteAt(siteId);
        if (site == null) return [];
        var allowed = site.AllowedGroups;
        return Fish.Where(f => f.Sites.Contains(siteId) &&
            (allowed.Length == 0 || allowed.Contains(f.Group, StringComparer.Ordinal)));
    }

    public ContentSnapshot(PackScan scan, IReadOnlySet<string> disabled = null)
    {
        var issues = scan.Issues.ToList();
        var fish = new List<FishDef>();
        var rods = new List<RodDef>{
            new(Bamboo, new("青竹竿"), null, 15){Builtin = true, MaxDurability = 60, RepairPrice = 0, Price = 0, Purchasable = false},
            new(WoodRod, new("轻木竿"), null, 17){Builtin = true, MaxDurability=100, RepairPrice=100, Price=200, Purchasable = true},
            new(FiberRod, new("玻纤竿"), null, 19){Builtin = true, MaxDurability=160, RepairPrice=160, Price=800, Purchasable = true},
            new(CarbonRod, new("碳素竿"), null, 21){Builtin = true, MaxDurability=240, RepairPrice=240, Price=2500, Purchasable = true,
                UnlockLevel = 5, RequiresChapter = StoryCatalog.Ch1Id},
            new(SeaRod, new("海风竿"), null, 23){Builtin = true, MaxDurability=360, RepairPrice=360, Price=6000, Purchasable = true,
                UnlockLevel = 10, RequiresChapter = StoryCatalog.Ch2Id}
        };
        var baits = new List<BaitDef>();
        var orderDefs = new List<OrderDef>();
        var animations = new List<AnimationDef>();
        var assets = ImmutableDictionary.CreateBuilder<string,byte[]>();
        var empty = ImmutableDictionary<string,double>.Empty;
        var builtinBaitIds = new[]{Bread,Worm,Nectar,Corn,Shrimp};
        var sites = new List<SiteDef>
        {
            new("lake", new("萝莉湖畔"), "Lake.png", 18, 1.0, 1, null, [], 258, 658, -24, false,
                new BossRule("core:09", true, WeatherPref.None, 2, TidePref.None, Nectar)){ Builtin = true },
            new("creek", new("枫叶溪谷"), "Creek.png", 14, 1.12, 5, StoryCatalog.Ch1Id, [], 268, 662, -12, false,
                new BossRule("core:19", true, WeatherPref.None, null, TidePref.None, Worm)){ Builtin = true },
            new("coast", new("晴空海岸"), "CoastPainted.png", 10, 1.25, 10, StoryCatalog.Ch2Id, [], 270, 552, -133, true,
                new BossRule("core:29", true, WeatherPref.None, null, TidePref.High, Shrimp)){ Builtin = true }
        };
        var sitesById = new Dictionary<string,SiteDef>(StringComparer.Ordinal);
        foreach (var site in sites) sitesById[site.Id] = site;
        foreach (var f in Species.All)
        {
            var rule = BuiltinRules.Rule(f.Index);
            var rates = ImmutableDictionary.CreateBuilder<string,double>();
            foreach (var bait in builtinBaitIds)
            {
                double rate = f.Rank == 5
                    ? (rule.PreferredBait == bait ? 1.3 : 0)
                    : (bait == Bread
                        ? (BuiltinRules.BreadAllowed(f.Index) ? 1.0 : 0)
                        : (rule.PreferredBait == bait ? 1.3 : 0));
                rates[bait] = rate;
            }
            fish.Add(new("core:"+f.Id, new(f.Name), $"Fish/{f.Id}.png", [f.SiteId], f.Rank, 1, f.Min, f.Max, rule.Energy,
                rule.Reaction, (decimal)rule.BandFactor, rule.Pull, 8+f.Rank, rates.ToImmutable())
            {
                Builtin = true, Group = "default", Behavior = rule.Behavior, Period = rule.Period, Amplitude = rule.Amplitude,
                Wear = rule.Wear, Star = rule.Star, PreferredBait = rule.PreferredBait, LandingPref = rule.LandingPref,
                TimePref = rule.TimePref, TidePref = rule.TidePref, WeatherPref = rule.WeatherPref,
                PriceBase = BuiltinRules.PriceBase[f.Rank], XpBase = BuiltinRules.XpBase[f.Rank],
                WeightMin = FishDifficulty.MinSizeFactor, WeightMax = FishDifficulty.MinSizeFactor + FishDifficulty.SizeSpan,
                ModernAuto = true
            });
        }
        baits.Add(new(Bread, new("面包屑"), null, 1, empty){Builtin = true, UsesPerPortion = 30, Price = 0, FreeRefill = true, Purchasable = false});
        baits.Add(new(Worm, new("蚯蚓"), null, 1, empty){Builtin = true, UsesPerPortion = 20, Price = 40, Purchasable = true});
        baits.Add(new(Nectar, new("花蜜团"), null, 1, empty){Builtin = true, UsesPerPortion = 10, Price = 150, Purchasable = true});
        baits.Add(new(Corn, new("玉米"), null, 1, empty){Builtin = true, UsesPerPortion = 20, Price = 80, Purchasable = true});
        baits.Add(new(Shrimp, new("小虾"), null, 1, empty){Builtin = true, UsesPerPortion = 20, Price = 100, Purchasable = true});
        var active = scan.Packs.Where(p => p.Supported && disabled?.Contains(p.Id) != true).ToList();
        static string Get(JsonElement el, string key) => el.GetProperty(key).GetString();
        static LocalName Name(JsonElement el) => new(null, el.GetProperty("name"));
        static LocalName SafeName(JsonElement data) =>
            data.ValueKind == JsonValueKind.Object && data.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.Object && n.TryGetProperty("zh-Hans", out _)
                ? new(null, n) : new("扩展信息无效");
        static string SafeGet(JsonElement data, string key) =>
            data.ValueKind == JsonValueKind.Object && data.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : "";
        // Register both sides before checking references; optional targets may be installed later.
        var fishIds = fish.Select(f=>f.Id).ToHashSet();
        var baitIds = baits.Select(b=>b.Id).ToHashSet();
        foreach (var p in active)
        {
            fishIds.UnionWith(p.Items("fish").Select(x=>p.Id+":"+Get(x,"id")));
            baitIds.UnionWith(p.Items("baits").Select(x=>p.Id+":"+Get(x,"id")));
        }
        bool Check(Pack p, bool local)
        {
            bool valid = true;
            foreach (var (kind, field, ids) in new[]{("fish","baitRates",baitIds), ("baits","fishRates",fishIds)})
            {
                int i = 0;
                foreach (var entry in p.Items(kind))
                {
                    foreach (var rate in entry.GetProperty(field).EnumerateObject())
                    {
                        string owner = rate.Name.Split(':')[0];
                        if (local != (owner == p.Id || owner == "core") || ids.Contains(rate.Name)) continue;
                        issues.Add(new(p.Id, $"$.{kind}[{i}].{field}.{rate.Name}", local ? "引用错误，请核对对象 ID。" : "引用未安装，已忽略。", Warning: !local));
                        if (local) valid = false;
                    }
                    i++;
                }
            }
            return valid;
        }
        foreach (var p in active.Where(p=>!Check(p,true)).ToArray())
        {
            active.Remove(p);
            fishIds.RemoveWhere(id=>id.StartsWith(p.Id+":", StringComparison.Ordinal));
            baitIds.RemoveWhere(id=>id.StartsWith(p.Id+":", StringComparison.Ordinal));
        }
        static ImmutableDictionary<string,double> Rates(JsonElement item,string property,HashSet<string> targets) =>
            item.GetProperty(property).EnumerateObject().Where(pair=>targets.Contains(pair.Name)).ToImmutableDictionary(pair=>pair.Name,pair=>pair.Value.GetDouble());
        static FishBehavior BehaviorOf(JsonElement item) => !item.TryGetProperty("behavior", out var v) ? FishBehavior.Legacy : v.GetString() switch
        {
            "legacy" => FishBehavior.Legacy, "gentle" => FishBehavior.Gentle, "drift" => FishBehavior.Drift,
            "sprint" => FishBehavior.Sprint, "stop_go" => FishBehavior.StopGo, "endurance" => FishBehavior.Endurance,
            "cunning" => FishBehavior.Cunning, "king" => FishBehavior.King, _ => FishBehavior.Legacy
        };
        static Landing LandingOf(JsonElement item) => !item.TryGetProperty("landingPref", out var v) ? Landing.Any : v.GetString() switch
        {
            "shallow" => Landing.Shallow, "mid" => Landing.Mid, "deep" => Landing.Deep, _ => Landing.Any
        };
        static TimePref TimeOf(JsonElement item) => !item.TryGetProperty("timePref", out var v) ? TimePref.None : v.GetString() switch
        {
            "dawn" => TimePref.Dawn, "day" => TimePref.Day, "afternoon" => TimePref.Afternoon, "dusk" => TimePref.Dusk,
            "night" => TimePref.Night, "dawn_dusk" => TimePref.DawnDusk, _ => TimePref.None
        };
        static TidePref TideOf(JsonElement item) => !item.TryGetProperty("tidePref", out var v) ? TidePref.None : v.GetString() switch
        {
            "high" => TidePref.High, "low" => TidePref.Low, _ => TidePref.None
        };
        static WeatherPref WeatherOf(JsonElement item) => !item.TryGetProperty("weatherPref", out var v) ? WeatherPref.None : v.GetString() switch
        {
            "rain" => WeatherPref.Rain, "sun" => WeatherPref.Sun, _ => WeatherPref.None
        };
        // Raw fish declarations are needed to validate site boss references before registering sites.
        var rawFish = new Dictionary<string,(string Rank,string Behavior,HashSet<string> Sites)>(StringComparer.Ordinal);
        for (int i = 0; i < Species.All.Length; i++)
        {
            var sp = Species.All[i];
            string rankName = Ranks[sp.Rank];
            var rule = BuiltinRules.Rule(i);
            string behavior = rule.Behavior == FishBehavior.King ? "king" : rule.Behavior.ToString().ToLowerInvariant();
            rawFish["core:" + sp.Id] = (rankName, behavior, new HashSet<string>(StringComparer.Ordinal) { sp.SiteId });
        }
        foreach (var pack in active)
            foreach (var item in pack.Items("fish"))
            {
                string id = pack.Id + ":" + Get(item, "id");
                string behavior = item.TryGetProperty("behavior", out var b) ? b.GetString() : "legacy";
                rawFish[id] = (Get(item, "rank"), behavior,
                    item.GetProperty("sites").EnumerateArray().Select(x => x.GetString()).ToHashSet(StringComparer.Ordinal));
            }
        // First pass: allocate pack resources and register site definitions before resolving fish sites.
        var resourcesByPack = new Dictionary<Pack, ImmutableDictionary<string,string>>();
        var rejectedPacks = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pack in active)
        {
            Check(pack,false);
            var resources = ImmutableDictionary.CreateBuilder<string,string>();
            foreach (var (file, bytes) in pack.Images)
            {
                string key = $"assets/{Version}/{assets.Count}.png";
                resources.Add(file,key);
                assets.Add(key,bytes);
            }
            var map = resources.ToImmutable();
            resourcesByPack[pack] = map;
            int siteIndex = 0, sitesBefore = sites.Count;
            foreach (var item in pack.Items("sites"))
            {
                string field = $"$.sites[{siteIndex++}]";
                string siteId = pack.Id + ":" + Get(item, "id");
                var groups = item.TryGetProperty("allowedGroups", out var ga)
                    ? ga.EnumerateArray().Select(x => x.GetString()).ToImmutableArray() : ImmutableArray<string>.Empty;
                BossRule boss = null;
                if (item.TryGetProperty("boss", out var bossEl) && bossEl.TryGetProperty("fishId", out var bossFish) && bossFish.ValueKind == JsonValueKind.String)
                {
                    string bossId = bossFish.GetString();
                    if (!rawFish.TryGetValue(bossId, out var rawBoss) || rawBoss.Rank != "king" || rawBoss.Behavior != "king" ||
                        !rawBoss.Sites.Contains(siteId))
                    {
                        issues.Add(new(pack.Id, field + ".boss.fishId",
                            "鱼王必须引用本场地内已声明为 king 行为、rank 为 king 的鱼。", bossId));
                        rejectedPacks.Add(pack.Id);
                        for (int k = sitesBefore; k < sites.Count; k++) sitesById.Remove(sites[k].Id);
                        sites.RemoveRange(sitesBefore, sites.Count - sitesBefore);
                        break;
                    }
                    var weather = !bossEl.TryGetProperty("weather", out var bw) ? "any" : bw.GetString();
                    var tide = !bossEl.TryGetProperty("tide", out var bt) ? "any" : bt.GetString();
                    boss = new BossRule(bossId,
                        bossEl.TryGetProperty("time", out var bt2) && bt2.ValueKind == JsonValueKind.String && bt2.GetString() == "dawn_dusk",
                        weather == "rain" ? WeatherPref.Rain : weather == "sun" ? WeatherPref.Sun : WeatherPref.None, null,
                        tide == "high" ? TidePref.High : tide == "low" ? TidePref.Low : TidePref.None,
                        bossEl.TryGetProperty("bait", out var bb) && bb.ValueKind == JsonValueKind.String ? bb.GetString() : null);
                }
                int petX = item.TryGetProperty("petPlace", out var pp) && pp.GetArrayLength() == 2 ? (int)Math.Round(pp[0].GetDouble()) : 260;
                int petY = item.TryGetProperty("petPlace", out pp) && pp.GetArrayLength() == 2 ? (int)Math.Round(pp[1].GetDouble()) : 650;
                var site = new SiteDef(siteId, Name(item), map[Get(item, "image")],
                    (int)item.GetProperty("leftYellow").GetDecimal(), item.GetProperty("pullFactor").GetDouble(),
                    item.TryGetProperty("unlockLevel", out var ul) ? (int)ul.GetDecimal() : 1,
                    item.TryGetProperty("requiresChapter", out var rc) && rc.ValueKind == JsonValueKind.String ? rc.GetString() : null,
                    groups, petX, petY, item.TryGetProperty("petOffset", out var po) ? (int)Math.Round(po.GetDouble()) : 0,
                    item.TryGetProperty("showTide", out var st) && st.ValueKind == JsonValueKind.True, boss);
                sitesById[siteId] = site;
                sites.Add(site);
            }
        }
        void RemovePackSites(string rejectedId)
        {
            sites.RemoveAll(s => s.Id.StartsWith(rejectedId + ":", StringComparison.Ordinal));
            sitesById.Clear();
            foreach (var site in sites) sitesById[site.Id] = site;
            for (int i = 0; i < fish.Count; i++)
                fish[i] = fish[i] with
                {
                    Sites = fish[i].Sites.Where(sitesById.ContainsKey).Distinct().ToImmutableArray()
                };
        }
        // Second pass: parse fish, rods, baits and animations, rejecting the whole pack on invalid content.
        foreach (var pack in active)
        {
            if (rejectedPacks.Contains(pack.Id)) continue;
            var map = resourcesByPack[pack];
            string Id(JsonElement item) => pack.Id+":"+Get(item,"id");
            var packFish = new List<FishDef>();
            var packRods = new List<RodDef>();
            var packBaits = new List<BaitDef>();
            var packAnimations = new List<AnimationDef>();
            var packIssues = new List<PackIssue>();
            bool valid = true;
            int fishIndex = 0;
            foreach (var item in pack.Items("fish"))
            {
                string field = $"$.fish[{fishIndex++}]";
                var g = item.GetProperty("grams");
                var siteRefs = item.GetProperty("sites").EnumerateArray().Select(s => s.GetString()).ToArray();
                var resolved = new List<string>();
                foreach (var siteRef in siteRefs)
                {
                    if (sitesById.ContainsKey(siteRef)) resolved.Add(siteRef);
                    else if (siteRef.StartsWith(pack.Id + ":", StringComparison.Ordinal) || siteRef is "lake" or "creek" or "coast")
                    {
                        packIssues.Add(new(pack.Id, field + ".sites", "引用的场地不存在。", siteRef));
                        valid = false; break;
                    }
                    else packIssues.Add(new(pack.Id, field + ".sites", "引用的场地未安装，已忽略该鱼。", siteRef, true));
                }
                if (!valid) break;
                if (resolved.Count == 0) continue;
                double Number(string key) => item.GetProperty(key).GetDouble();
                int rank = Array.IndexOf(Ranks, Get(item, "rank"));
                bool modern = pack.ApiMajor > 1 || (pack.ApiMajor == 1 && pack.ApiMinor >= 1);
                double weightMin = 1, weightMax = 1;
                if (modern)
                {
                    weightMin = FishDifficulty.MinSizeFactor;
                    weightMax = FishDifficulty.MinSizeFactor + FishDifficulty.SizeSpan;
                    if (item.TryGetProperty("weightDifficulty", out var wd))
                    {
                        if (wd.TryGetProperty("min", out var wmin)) weightMin = wmin.GetDouble();
                        if (wd.TryGetProperty("max", out var wmax)) weightMax = wmax.GetDouble();
                        if (weightMin > weightMax)
                        {
                            packIssues.Add(new(pack.Id, field + ".weightDifficulty", "重量难度最小值不能大于最大值。", ""));
                            valid = false; break;
                        }
                    }
                }
                var fishDef = new FishDef(Id(item), Name(item), map[Get(item,"image")], resolved.ToImmutableArray(), rank,
                    Number("weight"), (int)g[0].GetDecimal(), (int)g[1].GetDecimal(), (int)Number("energy"), Number("reactionSeconds"),
                    item.GetProperty("bandFactor").GetDecimal(), Number("pullSpeed"), Number("baseWaitSeconds"), Rates(item,"baitRates",baitIds))
                {
                    Builtin = false, Group = item.TryGetProperty("group", out var gr) ? gr.GetString() : "default",
                    Behavior = BehaviorOf(item),
                    Period = item.TryGetProperty("period", out var pe) ? pe.GetDouble() : 2,
                    Amplitude = item.TryGetProperty("amplitude", out var am) ? am.GetDouble() : .25,
                    Wear = item.TryGetProperty("wear", out var we) ? (int)we.GetDecimal() : 1,
                    Star = item.TryGetProperty("star", out var sta) ? (int)sta.GetDecimal() : 1,
                    PreferredBait = item.TryGetProperty("preferredBait", out var pb) && pb.ValueKind == JsonValueKind.String ? pb.GetString() : null,
                    LandingPref = LandingOf(item), TimePref = TimeOf(item), TidePref = TideOf(item), WeatherPref = WeatherOf(item),
                    PriceBase = item.TryGetProperty("priceBase", out var pbase) ? (int)pbase.GetDecimal() : BuiltinRules.PriceBase[rank],
                    XpBase = item.TryGetProperty("xpBase", out var xpbase) ? (int)xpbase.GetDecimal() : BuiltinRules.XpBase[rank],
                    WeightMin = weightMin, WeightMax = weightMax, ModernAuto = modern
                };
                if (rank == 5 && fishDef.Behavior != FishBehavior.King)
                {
                    packIssues.Add(new(pack.Id, field + ".behavior", "鱼王必须使用 king 行为。", ""));
                    valid = false; break;
                }
                foreach (string siteId in fishDef.Sites)
                {
                    var site = sitesById[siteId];
                    double upper = FishDifficulty.Pull(fishDef, fishDef.Max) * site.PullFactor * (1 + fishDef.Amplitude);
                    if (!(upper < 32))
                    {
                        packIssues.Add(new(pack.Id, field + ".pullSpeed",
                            $"重量难度上界 {upper:F2} 不得达到或超过 32。", siteId));
                        valid = false; break;
                    }
                }
                if (!valid) break;
                packFish.Add(fishDef);
            }
            if (!valid)
            {
                rejectedPacks.Add(pack.Id);
                RemovePackSites(pack.Id);
                issues.AddRange(packIssues);
                continue;
            }
            // A king fish must be referenced by a site boss rule in one of its sites.
            foreach (var king in packFish.Where(f => f.Rank == 5))
            {
                bool referenced = false;
                foreach (var site in sites)
                    if (king.Sites.Contains(site.Id) && site.Boss?.FishId == king.Id) { referenced = true; break; }
                if (!referenced)
                {
                    packIssues.Add(new(pack.Id, "$.fish", "rank 为 king 的外部鱼必须被其所在场地的 boss.fishId 引用。", king.Id));
                    valid = false;
                }
            }
            if (!valid)
            {
                rejectedPacks.Add(pack.Id);
                RemovePackSites(pack.Id);
                issues.AddRange(packIssues);
                continue;
            }
            var packOrders = new List<OrderDef>();
            int orderIndex = 0;
            foreach (var item in pack.Items("orders"))
            {
                string field = $"$.orders[{orderIndex++}]";
                OrderKind kind = item.GetProperty("kind").GetString() switch
                {
                    "species" => OrderKind.Species, "quality" => OrderKind.Quality, _ => OrderKind.Site
                };
                string siteId = item.GetProperty("siteId").GetString();
                if (!sitesById.ContainsKey(siteId))
                {
                    if (siteId.StartsWith(pack.Id + ":", StringComparison.Ordinal) || siteId is "lake" or "creek" or "coast")
                    {
                        packIssues.Add(new(pack.Id, field + ".siteId", "引用的场地不存在。", siteId));
                        valid = false; break;
                    }
                    packIssues.Add(new(pack.Id, field + ".siteId", "引用的场地未安装，已忽略该鱼。", siteId, true));
                    continue;
                }
                string speciesRaw = item.TryGetProperty("speciesId", out var sp) && sp.ValueKind == JsonValueKind.String
                    ? sp.GetString() : "";
                string speciesId = "";
                if (kind == OrderKind.Species)
                {
                    if (string.IsNullOrEmpty(speciesRaw))
                    {
                        packIssues.Add(new(pack.Id, field + ".speciesId", "字段无效，请按约束修改。", "species"));
                        valid = false; break;
                    }
                    if (!rawFish.TryGetValue(speciesRaw, out var target))
                    {
                        bool own = speciesRaw.StartsWith(pack.Id + ":", StringComparison.Ordinal) ||
                            speciesRaw.StartsWith("core:", StringComparison.Ordinal);
                        if (own)
                        {
                            packIssues.Add(new(pack.Id, field + ".speciesId", "引用错误，请核对对象 ID。", speciesRaw));
                            valid = false; break;
                        }
                        packIssues.Add(new(pack.Id, field + ".speciesId", "引用未安装，已忽略。", speciesRaw, true));
                        continue;
                    }
                    int targetRank = Array.IndexOf(Ranks, target.Rank);
                    if (targetRank == 5 || !target.Sites.Contains(siteId))
                    {
                        packIssues.Add(new(pack.Id, field + ".speciesId", "引用错误，请核对对象 ID。", speciesRaw + "@" + siteId));
                        valid = false; break;
                    }
                    speciesId = speciesRaw.StartsWith("core:", StringComparison.Ordinal) ? speciesRaw[5..] : speciesRaw;
                }
                else if (kind == OrderKind.Site)
                {
                    if (!rawFish.Any(pair => pair.Value.Sites.Contains(siteId) && pair.Value.Rank != "king"))
                    {
                        packIssues.Add(new(pack.Id, field + ".siteId", "字段无效，请按约束修改。", "没有可钓鱼种"));
                        valid = false; break;
                    }
                }
                else
                {
                    if (!item.TryGetProperty("minRank", out var mr) || mr.ValueKind != JsonValueKind.Number)
                    {
                        packIssues.Add(new(pack.Id, field + ".minRank", "字段无效，请按约束修改。", "quality"));
                        valid = false; break;
                    }
                    int minRank = (int)mr.GetDecimal();
                    bool hasTarget = rawFish.Any(pair =>
                    {
                        if (!pair.Value.Sites.Contains(siteId) || pair.Value.Rank == "king") return false;
                        int rank = Array.IndexOf(Ranks, pair.Value.Rank);
                        return rank >= 0 && rank < 5 && rank >= minRank;
                    });
                    if (!hasTarget)
                    {
                        packIssues.Add(new(pack.Id, field + ".minRank", "字段无效，请按约束修改。", "没有对应品质鱼种"));
                        valid = false; break;
                    }
                }
                string baitRaw = item.TryGetProperty("rewardBaitId", out var baitEl) &&
                    baitEl.ValueKind == JsonValueKind.String ? baitEl.GetString() : "";
                int baitUses = item.TryGetProperty("rewardBaitUses", out var usesEl)
                    ? (int)usesEl.GetDecimal() : 0;
                if (baitUses > 0 && string.IsNullOrEmpty(baitRaw))
                {
                    packIssues.Add(new(pack.Id, field + ".rewardBaitId", "字段无效，请按约束修改。", "缺少鱼饵"));
                    valid = false; break;
                }
                if (!string.IsNullOrEmpty(baitRaw) && !baitIds.Contains(baitRaw))
                {
                    bool own = baitRaw.StartsWith(pack.Id + ":", StringComparison.Ordinal) ||
                        baitRaw.StartsWith("core:", StringComparison.Ordinal);
                    if (own)
                    {
                        packIssues.Add(new(pack.Id, field + ".rewardBaitId", "引用错误，请核对对象 ID。", baitRaw));
                        valid = false; break;
                    }
                    packIssues.Add(new(pack.Id, field + ".rewardBaitId", "引用未安装，已忽略。", baitRaw, true));
                    continue;
                }
                int rewardXp = (int)item.GetProperty("rewardXp").GetDecimal();
                if (rewardXp <= 0 && baitUses <= 0)
                {
                    packIssues.Add(new(pack.Id, field + ".rewardXp", "字段无效，请按约束修改。", "需要经验或鱼饵次数"));
                    valid = false; break;
                }
                int minRankValue = kind == OrderKind.Quality ? (int)item.GetProperty("minRank").GetDecimal() : 0;
                long rewardCoins = (long)item.GetProperty("rewardCoins").GetDecimal();
                int count = (int)item.GetProperty("count").GetDecimal();
                double weight = item.TryGetProperty("weight", out var weightEl) ? weightEl.GetDouble() : 1.0;
                packOrders.Add(new OrderDef(Id(item), new(null, item.GetProperty("requirement")), kind,
                    speciesId, siteId, count, minRankValue, rewardCoins, rewardXp, baitRaw, baitUses, weight, pack.Id));
            }
            if (!valid)
            {
                rejectedPacks.Add(pack.Id);
                RemovePackSites(pack.Id);
                issues.AddRange(packIssues);
                continue;
            }
            foreach (var item in pack.Items("rods"))
            {
                int price = item.TryGetProperty("price", out var pr) ? (int)pr.GetDecimal() : 0;
                bool purchasable = item.TryGetProperty("purchasable", out var pu) ? pu.ValueKind == JsonValueKind.True : price > 0;
                packRods.Add(new(Id(item), Name(item), map[Get(item,"icon")], (int)item.GetProperty("yellowRight").GetDecimal())
                {
                    Builtin = false,
                    MaxDurability = item.TryGetProperty("maxDurability", out var md) ? (int)md.GetDecimal() : 100,
                    RepairPrice = item.TryGetProperty("repairPrice", out var rp) ? (int)rp.GetDecimal() : 20,
                    Price = price, Purchasable = purchasable
                });
            }
            foreach (var item in pack.Items("baits"))
            {
                int price = item.TryGetProperty("price", out var pr) ? (int)pr.GetDecimal() : 40;
                bool free = item.TryGetProperty("freeRefill", out var fr) && fr.ValueKind == JsonValueKind.True;
                bool purchasable = item.TryGetProperty("purchasable", out var pu) ? pu.ValueKind == JsonValueKind.True : price > 0;
                packBaits.Add(new(Id(item), Name(item), map[Get(item,"icon")], item.GetProperty("defaultRate").GetDouble(), Rates(item,"fishRates",fishIds))
                {
                    Builtin = false,
                    UsesPerPortion = item.TryGetProperty("usesPerPortion", out var up) ? (int)up.GetDecimal() : 20,
                    Price = price, FreeRefill = free, Purchasable = purchasable
                });
            }
            int animationIndex=0;
            foreach (var item in pack.Items("animations"))
            {
                var actions=item.GetProperty("actions");
                packAnimations.Add(new(Id(item), Get(item,"petId"), actions, map));
                foreach(var clip in actions.EnumerateObject())
                    if(clip.Value.TryGetProperty("desktopGraph",out var graph))
                        packIssues.Add(new(pack.Id,$"$.animations[{animationIndex}].actions.{clip.Name}.desktopGraph","桌面动作未登记，已跳过。",graph.GetString(),true));
                animationIndex++;
            }
            fish.AddRange(packFish);
            rods.AddRange(packRods);
            baits.AddRange(packBaits);
            orderDefs.AddRange(packOrders);
            animations.AddRange(packAnimations);
            issues.AddRange(packIssues);
        }
        baits.Add(new(BareHook, new("空竿直钩"), null, 0, empty)
        {
            Builtin = true, UsesPerPortion = 0, Price = 0, Infinite = true, Purchasable = false
        });
        // Drop orders whose optional cross-pack targets were rejected or removed.
        orderDefs.RemoveAll(o => !sitesById.ContainsKey(o.SiteId) ||
            (o.Kind == OrderKind.Species && !fish.Any(f => f.SaveId == o.SpeciesId)) ||
            (!string.IsNullOrEmpty(o.RewardBaitId) && !baits.Any(b => b.Id == o.RewardBaitId)));
        SiteDefs = [..sites];
        SiteIds = [..sites.Select(s => s.Id)];
        siteById = sitesById.ToImmutableDictionary(StringComparer.Ordinal);
        Packs = scan.Packs.Select(p => new PackInfo(p.Id, SafeName(p.Data), SafeGet(p.Data, "version"),
            active.Contains(p) && !rejectedPacks.Contains(p.Id), p.ApiVersion, p.Status, p.Status == "Outdated")).ToImmutableArray();
        Fish = [..fish]; Rods = [..rods]; Baits = [..baits]; OrderDefs = [..orderDefs]; Animations = [..animations]; Issues = [..issues]; images = assets.ToImmutable();
    }
}

// Single dispatcher owner. A pending refresh never replaces resources used by an open result card.
internal sealed class ContentStore
{
    public ContentSnapshot Current { get; private set; } = new(new([],[]));
    ContentSnapshot pending;
    public bool Pending => pending != null;
    public event Action Changed;
    public void Refresh(string root, IReadOnlySet<string> disabled, bool idle)
    {
        pending = new(PackLoader.Scan(root), disabled);
        if (idle) Publish();
    }
    public void Publish()
    {
        if (!Pending) return;
        Current = pending;
        pending = null;
        Changed?.Invoke();
    }
}
