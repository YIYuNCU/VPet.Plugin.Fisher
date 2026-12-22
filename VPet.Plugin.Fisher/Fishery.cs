using System;
using System.Collections.Generic;

namespace VPet.Plugin.Fisher;

internal enum FishBehavior { Legacy, Gentle, Drift, Sprint, StopGo, Endurance, Cunning, King }
internal enum Landing { Any, Shallow, Mid, Deep }
internal enum TimePref { None, Dawn, Day, Afternoon, Dusk, Night, DawnDusk }
internal enum TidePref { None, High, Low }
internal enum WeatherPref { None, Rain, Sun }

internal record Species(int Index, string Name, int Min, int Max)
{
    public string Id => Index.ToString("D2", System.Globalization.CultureInfo.InvariantCulture);
    public string SiteId => Index switch { < 10 => "lake", < 20 => "creek", _ => "coast" };
    public int Rank => (Index % 10) switch { < 3 => 0, < 5 => 1, < 7 => 2, 7 => 3, 8 => 4, _ => 5 };
    public int Energy => Rank switch { 0 => 50, 1 => 80, 2 => 120, 3 => 180, 4 => 260, _ => 400 };
    public double Reaction => Rank switch { 0 => 2.5, 1 => 2, 2 => 1.6, 3 => 1.3, 4 => 1, _ => .8 };

    // Stable IDs are shared by journal.json and Art/Fish. Never renumber existing species.
    public static readonly Species[] All =
    [
        new(0, "白条鱼", 100, 500), new(1, "鲫鱼", 200, 1500), new(2, "草鱼", 1000, 6000), new(3, "鲤鱼", 1000, 8000),
        new(4, "泥鳅", 50, 300), new(5, "鳜鱼", 500, 4000), new(6, "锦鲤", 1000, 10000), new(7, "樱花金鱼", 200, 1000),
        new(8, "月白锦鲤", 3000, 15000), new(9, "春樱湖主", 15000, 40000),
        new(10, "溪哥", 50, 400), new(11, "马口鱼", 60, 600), new(12, "麦穗鱼", 10, 80), new(13, "香鱼", 80, 500),
        new(14, "花鳅", 30, 160), new(15, "虹鳟", 500, 6000), new(16, "山女鱼", 200, 2500), new(17, "红叶鳟", 900, 7000),
        new(18, "琥珀溪灵", 1200, 9600), new(19, "枫焰龙鳟", 8000, 26000),
        new(20, "沙丁鱼", 60, 350), new(21, "竹荚鱼", 120, 900), new(22, "鲻鱼", 300, 3000), new(23, "河豚", 200, 1600),
        new(24, "小丑鱼", 20, 120), new(25, "鲷鱼", 500, 6500), new(26, "金枪鱼", 5000, 90000), new(27, "翻车鱼", 50000, 600000),
        new(28, "虹光飞鱼", 200, 1700), new(29, "苍蓝剑皇", 30000, 120000),
    ];
}

internal readonly record struct FishRule(double Pull, int Energy, double Reaction, double BandFactor,
    FishBehavior Behavior, double Period, double Amplitude, int Wear, int Star, string PreferredBait,
    Landing LandingPref, TimePref TimePref, TidePref TidePref, WeatherPref WeatherPref);

// 0.7.0 frozen first-pass built-in rule table. Keep IDs aligned with Species.All.
internal static class BuiltinRules
{
    public static readonly int[] PriceBase = [8, 18, 45, 130, 450, 1500];
    public static readonly int[] XpBase = [5, 10, 25, 60, 150, 500];
    // Rarity distribution before pity modifiers, from docs/08 section 7.1.
    public static readonly double[] TierWeights = [55, 25, 13, 5, 1.8, .2];

    public static readonly FishRule[] Fish =
    [
        new(4.0, 38, 3.0, 1.10, FishBehavior.Gentle, 4.0, .08, 1, 1, ContentSnapshot.Bread, Landing.Shallow, TimePref.Dawn, TidePref.None, WeatherPref.None),
        new(4.5, 44, 2.9, 1.08, FishBehavior.Gentle, 4.4, .10, 1, 1, ContentSnapshot.Worm, Landing.Shallow, TimePref.None, TidePref.None, WeatherPref.Rain),
        new(5.0, 50, 2.8, 1.06, FishBehavior.Drift, 5.0, .15, 1, 1, ContentSnapshot.Corn, Landing.Shallow, TimePref.Day, TidePref.None, WeatherPref.None),
        new(5.5, 82, 2.3, 1.00, FishBehavior.Endurance, 5.2, .12, 2, 2, ContentSnapshot.Corn, Landing.Deep, TimePref.Dusk, TidePref.None, WeatherPref.None),
        new(6.0, 65, 2.2, .98, FishBehavior.StopGo, 3.0, .38, 1, 2, ContentSnapshot.Worm, Landing.Deep, TimePref.Night, TidePref.None, WeatherPref.Rain),
        new(7.0, 108, 1.9, .94, FishBehavior.Cunning, 3.4, .36, 2, 3, ContentSnapshot.Shrimp, Landing.Deep, TimePref.Dusk, TidePref.None, WeatherPref.None),
        new(6.7, 115, 1.8, .93, FishBehavior.Drift, 4.8, .25, 2, 3, ContentSnapshot.Nectar, Landing.Mid, TimePref.Day, TidePref.None, WeatherPref.None),
        new(8.0, 156, 1.5, .88, FishBehavior.Sprint, 3.2, .45, 2, 3, ContentSnapshot.Nectar, Landing.Shallow, TimePref.Dawn, TidePref.None, WeatherPref.Sun),
        new(9.0, 225, 1.25, .82, FishBehavior.Cunning, 3.0, .42, 2, 4, ContentSnapshot.Nectar, Landing.Mid, TimePref.Night, TidePref.None, WeatherPref.None),
        new(10.0, 340, 1.05, .76, FishBehavior.King, 3.6, .46, 3, 5, ContentSnapshot.Nectar, Landing.Any, TimePref.DawnDusk, TidePref.None, WeatherPref.None),
        new(5.6, 55, 2.6, 1.03, FishBehavior.Drift, 3.8, .20, 1, 2, ContentSnapshot.Bread, Landing.Shallow, TimePref.Dawn, TidePref.None, WeatherPref.Rain),
        new(6.0, 58, 2.5, 1.01, FishBehavior.Sprint, 3.1, .26, 1, 2, ContentSnapshot.Shrimp, Landing.Mid, TimePref.Day, TidePref.None, WeatherPref.None),
        new(5.8, 54, 2.55, 1.02, FishBehavior.StopGo, 3.3, .28, 1, 2, ContentSnapshot.Bread, Landing.Shallow, TimePref.Dusk, TidePref.None, WeatherPref.None),
        new(6.6, 88, 2.05, .95, FishBehavior.Drift, 3.6, .30, 1, 2, ContentSnapshot.Corn, Landing.Shallow, TimePref.Day, TidePref.None, WeatherPref.None),
        new(7.1, 91, 2.0, .94, FishBehavior.StopGo, 2.8, .42, 2, 3, ContentSnapshot.Worm, Landing.Deep, TimePref.Night, TidePref.None, WeatherPref.Rain),
        new(8.2, 128, 1.65, .88, FishBehavior.Sprint, 2.8, .48, 2, 3, ContentSnapshot.Worm, Landing.Mid, TimePref.Dawn, TidePref.None, WeatherPref.None),
        new(8.0, 136, 1.60, .89, FishBehavior.Cunning, 3.1, .40, 2, 3, ContentSnapshot.Shrimp, Landing.Deep, TimePref.Dusk, TidePref.None, WeatherPref.None),
        new(9.4, 186, 1.35, .82, FishBehavior.Sprint, 2.6, .51, 2, 4, ContentSnapshot.Worm, Landing.Mid, TimePref.Afternoon, TidePref.None, WeatherPref.None),
        new(10.8, 264, 1.05, .76, FishBehavior.Cunning, 2.8, .48, 3, 5, ContentSnapshot.Nectar, Landing.Deep, TimePref.Night, TidePref.None, WeatherPref.None),
        new(12.1, 402, .85, .69, FishBehavior.King, 3.1, .54, 3, 5, ContentSnapshot.Worm, Landing.Any, TimePref.DawnDusk, TidePref.None, WeatherPref.None),
        new(6.5, 62, 2.35, .98, FishBehavior.Drift, 3.2, .26, 1, 2, ContentSnapshot.Bread, Landing.Shallow, TimePref.Day, TidePref.None, WeatherPref.Sun),
        new(7.0, 66, 2.25, .96, FishBehavior.Sprint, 2.7, .35, 1, 3, ContentSnapshot.Shrimp, Landing.Shallow, TimePref.Dawn, TidePref.None, WeatherPref.Sun),
        new(6.8, 74, 2.30, .97, FishBehavior.Endurance, 4.6, .18, 1, 2, ContentSnapshot.Corn, Landing.Deep, TimePref.None, TidePref.Low, WeatherPref.Rain),
        new(7.8, 102, 1.9, .91, FishBehavior.StopGo, 2.6, .46, 2, 3, ContentSnapshot.Shrimp, Landing.Shallow, TimePref.None, TidePref.Low, WeatherPref.Rain),
        new(8.2, 98, 1.8, .90, FishBehavior.Cunning, 2.9, .38, 1, 3, ContentSnapshot.Worm, Landing.Mid, TimePref.Day, TidePref.None, WeatherPref.Sun),
        new(9.2, 158, 1.45, .84, FishBehavior.Endurance, 4.2, .22, 2, 4, ContentSnapshot.Shrimp, Landing.Deep, TimePref.None, TidePref.High, WeatherPref.None),
        new(9.8, 149, 1.40, .82, FishBehavior.Sprint, 2.5, .55, 3, 4, ContentSnapshot.Shrimp, Landing.Mid, TimePref.Dawn, TidePref.None, WeatherPref.None),
        new(11.0, 252, 1.2, .76, FishBehavior.Endurance, 4.8, .24, 3, 4, ContentSnapshot.Corn, Landing.Shallow, TimePref.Afternoon, TidePref.None, WeatherPref.Sun),
        new(12.0, 306, .90, .69, FishBehavior.Sprint, 2.3, .60, 3, 5, ContentSnapshot.Shrimp, Landing.Shallow, TimePref.Dusk, TidePref.None, WeatherPref.Sun),
        new(14.0, 470, .70, .62, FishBehavior.King, 2.8, .62, 3, 5, ContentSnapshot.Shrimp, Landing.Any, TimePref.DawnDusk, TidePref.High, WeatherPref.None),
    ];

    public static FishRule Rule(int index) => Fish[index];
    public static FishRule Rule(string saveId) => Fish[Parse(saveId)];

    // Volume bread eligibility (ordinary native fish): Vol1 100% (9/9), Vol2 5/9 (~50%), Vol3 2/9 (~25%).
    // The other native fish are exclusive to their preferred non-bread bait; kings remain clue-bait only.
    public static bool BreadAllowed(int index) => index switch
    {
        < 10 => index is >= 0 and <= 8,
        < 20 => index is 10 or 11 or 12 or 13 or 15,
        < 30 => index is 20 or 22,
        _ => false
    };
    public static bool TryParse(string saveId, out int index)
    {
        index = -1;
        if (saveId is not { Length: 2 }) return false;
        return int.TryParse(saveId, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out index)
            && index is >= 0 and < 30;
    }
    public static int Parse(string saveId) => TryParse(saveId, out var i) ? i : throw new ArgumentOutOfRangeException(nameof(saveId));
}

// Built-in fish difficulty follows individual weight: lighter is easier, heavier is harder.
// External API 1 fish keep their package values unchanged for compatibility.
internal static class RodCost
{
    public static bool AllowedAtSite(string rodId, string siteId) =>
        rodId != ContentSnapshot.Bamboo || siteId == "lake";

    public static int MapStage(Journal journal, ContentSnapshot data)
    {
        if (journal == null) return 1;
        var sites = data != null && data.SiteIds.Length > 0 ? data.SiteIds : ContentSnapshot.Sites;
        int unlocked = 0;
        foreach (var site in sites)
            if (JournalRules.IsSiteUnlocked(journal, site, false, data)) unlocked++;
        return Math.Max(1, unlocked);
    }

    public static int MapFactor(Journal journal, ContentSnapshot data) =>
        MapStage(journal, data) switch { <= 1 => 1, 2 => 10, 3 => 20, var stage => 20 + (stage - 3) * 10 };

    static decimal RepairPerDurability(RodDef rod) => rod?.Id switch
    {
        ContentSnapshot.Bamboo => 0m,
        ContentSnapshot.WoodRod => 1m,
        ContentSnapshot.FiberRod => 2m,
        ContentSnapshot.CarbonRod => 4m,
        ContentSnapshot.SeaRod => 6m,
        _ => rod != null && rod.MaxDurability > 0
            ? Math.Max(0m, (decimal)rod.RepairPrice / rod.MaxDurability)
            : 0m
    };

    public static long Purchase(RodDef rod, Journal journal, ContentSnapshot data)
    {
        if (rod == null || rod.Price <= 0) return 0;
        decimal cost = (decimal)rod.Price * MapFactor(journal, data);
        return cost >= long.MaxValue ? long.MaxValue : (long)Math.Ceiling(cost);
    }

    public static long Repair(RodDef rod, int missing, Journal journal, ContentSnapshot data)
    {
        if (rod == null || missing <= 0) return 0;
        decimal cost = RepairPerDurability(rod) * missing * MapFactor(journal, data);
        if (cost <= 0) return 0;
        return cost >= long.MaxValue ? long.MaxValue : (long)Math.Ceiling(cost);
    }
}

internal static class FishDifficulty
{
    public const double MinSizeFactor = 0.90;
    public const double SizeSpan = 0.20;
    public static double SizeFactor(FishDef fish, int grams)
    {
        if (fish == null) return 1;
        int span = fish.Max - fish.Min;
        double t = span <= 0 ? .5 : Math.Clamp((grams - fish.Min) / (double)span, 0, 1);
        return fish.WeightMin + (fish.WeightMax - fish.WeightMin) * t;
    }
    public static int RollGrams(FishDef fish, Random rng) =>
        Math.Clamp(rng.Next(fish.Min, fish.Max + 1), fish.Min, fish.Max);
    public static double Pull(FishDef fish, int grams) => fish.PullSpeed * SizeFactor(fish, grams);
    public static double Energy(FishDef fish, int grams) => fish.Energy * SizeFactor(fish, grams);
    public static double BandFactor(FishDef fish, int grams) =>
        fish == null ? 1 : (double)fish.BandFactor / SizeFactor(fish, grams);
    public static double AutoPenalty(FishDef fish, Scene scene, int grams)
    {
        if (fish == null || !fish.ModernAuto) return 0;
        return Math.Max(0,
            (18 - scene.Left) / 2.0 +
            (Pull(fish, grams) * scene.Pull - 5) / 2.0 +
            10 * (1 - BandFactor(fish, grams)) +
            3 * fish.Amplitude);
    }
}

internal static class RodStress
{
    public const double BaseCapacity = 8.5;
    public const double CapacityPerYellow = 0.8;

    public static double Capacity(RodDef rod) =>
        BaseCapacity + (Math.Clamp(rod?.YellowRight ?? 15, 10, 30) - 15) * CapacityPerYellow;

    public static double Load(FishDef fish, int grams, SiteDef site) =>
        fish == null ? 0 : FishDifficulty.Pull(fish, Math.Max(1, grams)) * (site?.PullFactor ?? 1.0);

    public static int ExtraWear(RodDef rod, FishDef fish, int grams, SiteDef site)
    {
        double excess = Load(fish, grams, site) - Capacity(rod);
        if (excess <= 0) return 0;
        return Math.Min(6, (int)Math.Ceiling(excess / 2.0));
    }
}

internal static class FishBehaviorMath
{
    static double Pulse(double u, double a, double b)
    {
        if (u < a || u > b) return 0;
        double mid = (a + b) / 2;
        return u <= mid ? (u - a) / (mid - a) : (b - u) / (b - mid);
    }

    public static double Wave(FishBehavior behavior, double u) => behavior switch
    {
        FishBehavior.Gentle => .5 * Math.Sin(2 * Math.PI * u),
        FishBehavior.Drift => Math.Sin(2 * Math.PI * u),
        FishBehavior.Sprint => Pulse(u, .45, .75),
        FishBehavior.StopGo => u < .55 ? .5 : u < .80 ? -1 : -1 + (u - .8) / .2 * 1.5,
        FishBehavior.Endurance => u < .6 ? .6 : -.3,
        FishBehavior.Cunning => .6 * Pulse(u, .25, .45) - Pulse(u, .45, .65) + Pulse(u, .65, .90),
        _ => 0
    };

    public static FishBehavior KingPhase(int phase) => phase <= 0 ? FishBehavior.Drift : phase == 1 ? FishBehavior.Cunning : FishBehavior.Sprint;

    public const double WarnLead = .4;

    // Event fractions within one cycle. The first matching event in the next WarnLead seconds
    // wins, so several close transitions are still announced in chronological order.
    static readonly (double At, string Type)[] NoEvents = [];
    static readonly (double At, string Type)[] GentleEvents = [];
    static readonly (double At, string Type)[] DriftEvents = [];
    static readonly (double At, string Type)[] SprintEvents = [(.45, "sprint"), (.75, "release")];
    static readonly (double At, string Type)[] StopGoEvents = [(.55, "release")];
    static readonly (double At, string Type)[] EnduranceEvents = [(.0, "sprint"), (.60, "release")];
    static readonly (double At, string Type)[] CunningEvents = [(.25, "sprint"), (.45, "release"), (.65, "sprint"), (.90, "release")];
    static (double At, string Type)[] Events(FishBehavior behavior) => behavior switch
    {
        FishBehavior.Gentle => GentleEvents,
        FishBehavior.Drift => DriftEvents,
        FishBehavior.Sprint => SprintEvents,
        FishBehavior.StopGo => StopGoEvents,
        FishBehavior.Endurance => EnduranceEvents,
        FishBehavior.Cunning => CunningEvents,
        _ => NoEvents
    };

    public static string Warning(FishDef target, double behaviorTime, double stamina, double maxStamina, double drain,
        int bossPhase, double periodScale = 1.0)
    {
        if (target == null || target.Behavior == FishBehavior.Legacy || target.Period <= 0) return null;
        double period = target.Period * Math.Max(0.05, periodScale);
        if (target.Behavior == FishBehavior.King)
        {
            // King phase changes take priority over the ordinary waveform warning.
            if (bossPhase < 2 && drain > 0)
            {
                double threshold = bossPhase == 0 ? maxStamina * 2.0 / 3.0 : maxStamina / 3.0;
                double left = (stamina - threshold) / drain;
                if (left >= 0 && left <= WarnLead)
                {
                    double u = Phase(behaviorTime, period);
                    double current = Wave(KingPhase(bossPhase), u);
                    double next = Wave(KingPhase(bossPhase + 1), 0);
                    return next >= current ? "sprint" : "release";
                }
            }
            return UpcomingWarning(Events(KingPhase(bossPhase)), behaviorTime, period);
        }
        return UpcomingWarning(Events(target.Behavior), behaviorTime, period);
    }

    static string UpcomingWarning((double At, string Type)[] events, double behaviorTime, double period)
    {
        if (events.Length == 0) return null;
        double u = Phase(behaviorTime, period), best = double.MaxValue;
        string warning = null;
        foreach (var (at, type) in events)
        {
            double dt = ((at - u) % 1.0 + 1.0) % 1.0 * period;
            if (dt <= 1e-9) dt = period;
            if (dt <= WarnLead + 1e-9 && dt < best)
            {
                best = dt;
                warning = type;
            }
        }
        return warning;
    }
    static double Phase(double t, double period) { double u = t / period % 1; return u < 0 ? u + 1 : u; }
}

internal readonly record struct WeatherOdds(int Sunny, int Cloudy, int LightRain, int HeavyRain, int Fog, int Special)
{
    public static WeatherOdds Default => new(35, 25, 20, 10, 7, 3);

    public WeatherOdds Normalized()
    {
        var clamped = new WeatherOdds(
            Math.Clamp(Sunny, 0, 100), Math.Clamp(Cloudy, 0, 100),
            Math.Clamp(LightRain, 0, 100), Math.Clamp(HeavyRain, 0, 100),
            Math.Clamp(Fog, 0, 100), Math.Clamp(Special, 0, 100));
        return clamped.Total > 0 ? clamped : Default;
    }

    public int Total => Sunny + Cloudy + LightRain + HeavyRain + Fog + Special;

    // Maps a 0..99 roll onto the six weather ids (0 sunny, 1 cloudy, 2 light rain,
    // 3 heavy rain, 4 fog, 5 special) using normalized relative weights.
    public int Roll(int percentRoll)
    {
        var odds = Normalized();
        int target = Math.Clamp(percentRoll, 0, 99) * odds.Total / 100;
        int acc = 0;
        if ((acc += odds.Sunny) > target) return 0;
        if ((acc += odds.Cloudy) > target) return 1;
        if ((acc += odds.LightRain) > target) return 2;
        if ((acc += odds.HeavyRain) > target) return 3;
        if ((acc += odds.Fog) > target) return 4;
        return 5;
    }
}

internal readonly record struct Waters(string SiteId, string Bait, int Weather, bool DawnOrDusk, bool HighTide, long Slot = 0)
{
    public const int WeatherBlockHours = 3;
    public int Hour { get; init; } = 12;
    public SiteDef SiteDef { get; init; }
    internal static int WeatherSlotSeed(string siteId, int slot)
    {
        // Keep the three launch sites on their original slot*3+index weather streams.
        int seed = siteId switch { "lake" => 0, "creek" => 1, "coast" => 2, _ => StableSiteSeed(siteId) };
        return unchecked(slot * 3 + seed);
    }
    static int StableSiteSeed(string siteId)
    {
        // FNV-1a over the stable site ID; independent of list order, pack folders or process hash randomization.
        uint hash = 2166136261;
        foreach (char c in siteId ?? "")
        {
            hash ^= c;
            hash *= 16777619;
        }
        int seed = (int)(hash & 0x3fffffff);
        return seed < 3 ? seed + 3 : seed;
    }
    public static Waters At(string siteId, string bait, DateTime local, WeatherOdds? odds = null)
    {
        long weatherSlot = local.Ticks / TimeSpan.FromHours(WeatherBlockHours).Ticks;
        int slot = (int)(weatherSlot % int.MaxValue);
        int roll = new Random(WeatherSlotSeed(siteId, slot)).Next(100);
        int weather = (odds ?? WeatherOdds.Default).Roll(roll);
        return new(siteId,bait,weather,local.Hour is >=5 and <8 or >=17 and <20, local.Minute < 30, weatherSlot) { Hour = local.Hour };
    }
    public static Waters At(ContentSnapshot data, string siteId, string bait, DateTime local, WeatherOdds? odds = null)
    {
        var water = At(siteId, bait, local, odds);
        var site = data?.SiteAt(siteId);
        return site != null ? water with { SiteDef = site } : water;
    }

    public bool BossAllowed
    {
        get
        {
            if (SiteDef != null)
            {
                if (SiteDef.Boss is not { } rule) return false;
                if (rule.DawnDusk && !DawnOrDusk) return false;
                if (rule.ExactWeather is int exact && Weather != exact) return false;
                if (rule.Weather == WeatherPref.Rain && Weather is not (2 or 3)) return false;
                if (rule.Weather == WeatherPref.Sun && Weather != 0) return false;
                if (rule.Tide == TidePref.High && !HighTide) return false;
                if (rule.Tide == TidePref.Low && HighTide) return false;
                if (!string.IsNullOrEmpty(rule.Bait) && Bait != rule.Bait) return false;
                return true;
            }
            return DawnOrDusk && (SiteId switch
            {
                "lake" => Weather == 2 && Bait == ContentSnapshot.Nectar,
                "creek" => Bait == ContentSnapshot.Worm,
                "coast" => HighTide && Bait == ContentSnapshot.Shrimp,
                _ => false
            });
        }
    }

    public static Landing LandingFromPower(double power)
    {
        double p = Math.Max(0, Math.Min(1, power));
        return p < 1.0 / 3 ? Landing.Shallow : p < 2.0 / 3 ? Landing.Mid : Landing.Deep;
    }
}
