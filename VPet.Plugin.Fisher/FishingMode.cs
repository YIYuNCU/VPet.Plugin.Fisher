using System;
using System.Collections.Generic;

namespace VPet.Plugin.Fisher;

public enum FishingMode { Story, Easy, Hard, Nightmare, Custom }
internal enum HookQuality { None, Normal, Perfect, Shallow }

internal readonly record struct FishingModeConfig(
    FishingMode Mode = FishingMode.Story,
    int CustomWaitMin = 8,
    int CustomWaitMax = 20,
    int CustomUnhookBase = 8,
    WeatherOdds Weather = default)
{
    public const int MinAllowedWait = 2;
    public const int MaxAllowedWait = 120;
    public const int MinAllowedUnhookBase = 0;
    public const int MaxAllowedUnhookBase = 40;

    public static FishingModeConfig Default => new();

    public static FishingMode ParseMode(string value) =>
        Enum.TryParse<FishingMode>(value, true, out var parsed) && Enum.IsDefined(parsed)
            ? parsed
            : FishingMode.Story;

    public FishingModeConfig Normalized()
    {
        int min = Math.Clamp(CustomWaitMin, MinAllowedWait, MaxAllowedWait);
        int max = Math.Clamp(CustomWaitMax, MinAllowedWait, MaxAllowedWait);
        if (min > max) (min, max) = (max, min);
        int unhook = Math.Clamp(CustomUnhookBase, MinAllowedUnhookBase, MaxAllowedUnhookBase);
        return new(Enum.IsDefined(Mode) ? Mode : FishingMode.Story, min, max, unhook, Weather.Normalized());
    }

    public FishingModeProfile Profile => FishingModeProfile.For(this);
}

internal readonly record struct FishingModeProfile(
    FishingMode Mode,
    double WaitMin,
    double WaitMax,
    double UnhookBase,
    double RecoverRate,
    int MaxNibbles,
    double DirectBiteChance,
    double NibbleLambda,
    double ShallowPenalty,
    decimal CoinMultiplier,
    double XpMultiplier,
    bool AllowsAutoFishing,
    double BarSpeed,
    WeatherOdds Weather)
{
    public static FishingModeProfile For(FishingMode mode) => For(new FishingModeConfig(mode));

    public static FishingModeProfile For(FishingModeConfig raw)
    {
        var cfg = raw.Normalized();
        return cfg.Mode switch
        {
            FishingMode.Story => new(
                FishingMode.Story,
                WaitMin: 5, WaitMax: 13,
                UnhookBase: 0, RecoverRate: 0,
                MaxNibbles: 1, DirectBiteChance: 0.40, NibbleLambda: 0,
                ShallowPenalty: 0,
                CoinMultiplier: 1.00m, XpMultiplier: 1.00,
                AllowsAutoFishing: true, BarSpeed: 0.90, Weather: WeatherOdds.Default),
            FishingMode.Easy => new(
                FishingMode.Easy,
                WaitMin: 6, WaitMax: 18,
                UnhookBase: 8, RecoverRate: 14,
                MaxNibbles: 5, DirectBiteChance: 0.25, NibbleLambda: 0.11,
                ShallowPenalty: 10,
                CoinMultiplier: 1.00m, XpMultiplier: 1.00,
                AllowsAutoFishing: true, BarSpeed: 1.00, Weather: WeatherOdds.Default),
            FishingMode.Hard => new(
                FishingMode.Hard,
                WaitMin: 10, WaitMax: 24,
                UnhookBase: 36, RecoverRate: 4,
                MaxNibbles: 12, DirectBiteChance: 0.10, NibbleLambda: 0.18,
                ShallowPenalty: 36,
                CoinMultiplier: 1.15m, XpMultiplier: 1.40,
                AllowsAutoFishing: false, BarSpeed: 1.28, Weather: WeatherOdds.Default),
            FishingMode.Nightmare => new(
                FishingMode.Nightmare,
                WaitMin: 10, WaitMax: 26,
                UnhookBase: 60, RecoverRate: 1,
                MaxNibbles: int.MaxValue, DirectBiteChance: 0.08, NibbleLambda: 0.20,
                ShallowPenalty: 40,
                CoinMultiplier: 1.40m, XpMultiplier: 1.75,
                AllowsAutoFishing: false, BarSpeed: 1.35, Weather: WeatherOdds.Default),
            FishingMode.Custom => BuildCustom(cfg),
            _ => For(FishingMode.Story)
        };
    }

    static FishingModeProfile BuildCustom(FishingModeConfig cfg)
    {
        double u = cfg.CustomUnhookBase;
        double recover = u <= 0 ? 0 : u <= 8 ? 14 : u <= 16 ? 10 : 6;
        double shallow = u <= 0 ? 0 : u <= 8 ? 10 : u <= 16 ? 18 : 25;
        return new(
            FishingMode.Custom,
            WaitMin: cfg.CustomWaitMin, WaitMax: cfg.CustomWaitMax,
            UnhookBase: u, RecoverRate: recover,
            MaxNibbles: int.MaxValue, DirectBiteChance: 0.22, NibbleLambda: 0.12,
            ShallowPenalty: shallow,
            CoinMultiplier: 1.00m, XpMultiplier: 1.00,
            AllowsAutoFishing: true, BarSpeed: 0.90 + 0.0125 * u, Weather: cfg.Weather.Normalized());
    }

    static readonly double[] HardQuality = [1.0, 1.2, 2.3, 2.6, 2.9, 1.5];
    static readonly double[] NightmareQuality = [1.0, 1.3, 3.0, 3.5, 4.0, 1.5];
    static readonly double[] RelaxedQuality = [1.0, 1.0, 0.70, 0.58, 0.48, 0.50];

    // storyCleared=true 表示当前地图剧情已完成（剧情通关后 / 简单模式使用低品质低鱼重）。
    public double RankWeightFactor(int rank, bool storyCleared = false)
    {
        int r = Math.Clamp(rank, 0, 5);
        return Mode switch
        {
            FishingMode.Hard => HardQuality[r],
            FishingMode.Nightmare => NightmareQuality[r],
            FishingMode.Story or FishingMode.Easy when storyCleared => RelaxedQuality[r],
            _ => 1.0
        };
    }

    public double WeightBeta(bool storyCleared = false) => Mode switch
    {
        FishingMode.Hard => 0.50,
        FishingMode.Nightmare => 0.40,
        FishingMode.Story or FishingMode.Easy when storyCleared => 1.18,
        _ => 1.0
    };
}

internal static class AutoFishingRules
{
    public const decimal SaleShare = 0.50m;
    public const double XpShare = 0.25;
    public const double WaitMultiplier = 2.5;
}

internal static class EconomyBalanceRules
{
    public const decimal StoryClearedMultiplier = 0.80m;
    public const double CatchUpXpMultiplier = 1.25;
    public const double EndgameCoinDecayPerLevel = 0.05;
    public const int MaxLevelOffset = 5;

    public static decimal ManualCoinMultiplier(FishingModeProfile profile, FishingMode mode, bool storyCleared)
    {
        decimal value = profile.CoinMultiplier;
        if (mode == FishingMode.Story && storyCleared) value *= StoryClearedMultiplier;
        return value;
    }

    public static double ManualXpMultiplier(FishingModeProfile profile, FishingMode mode, bool storyCleared)
    {
        double value = profile.XpMultiplier;
        if (mode == FishingMode.Story && storyCleared) value *= (double)StoryClearedMultiplier;
        return value;
    }
}

internal static class NightmareDifficulty
{
    static int Rank(FishDef fish) => Math.Clamp(fish?.Rank ?? 0, 0, 5);

    public static decimal BandScale(FishingModeProfile profile, FishDef fish) =>
        profile.Mode != FishingMode.Nightmare || fish == null
            ? 1m
            : Rank(fish) switch { 0 => 0.58m, 1 => 0.66m, 2 => 0.76m, 3 => 0.85m, 4 => 0.92m, _ => 1.00m };

    public static double StaminaScale(FishingModeProfile profile, FishDef fish) =>
        profile.Mode != FishingMode.Nightmare || fish == null
            ? 1.0
            : Rank(fish) switch { 0 => 2.6, 1 => 2.3, 2 => 1.9, 3 => 1.55, 4 => 1.25, _ => 1.0 };

    public static double BehaviorPeriodScale(FishingModeProfile profile, FishDef fish) =>
        profile.Mode != FishingMode.Nightmare || fish == null
            ? 1.0
            : fish.Rank switch { <= 2 => 0.85, <= 4 => 0.92, _ => 1.0 };

    public static double BehaviorPull(FishingModeProfile profile, FishDef fish, double basePull, double amplitude, double wave)
    {
        if (profile.Mode != FishingMode.Nightmare)
            return basePull * (1 + amplitude * wave);
        // Nightmare makes sprint/release swings decisive for ordinary fish by adding a flat
        // impulse on top of their pull, while high-rank and king swings stay fair.
        int rank = Math.Clamp(fish?.Rank ?? 0, 0, 5);
        double scale = rank switch { 0 => 1.9, 1 => 1.7, 2 => 1.5, 3 => 1.2, 4 => 1.05, _ => 1.0 };
        double flat = rank switch { 0 => 8.0, 1 => 6.5, 2 => 5.0, 3 => 3.0, 4 => 1.0, _ => 0.0 };
        double swing = amplitude * wave * (basePull * scale + flat);
        return Math.Max(0, basePull + swing);
    }
}

internal static class UnhookMath
{
    public const double Threshold = 100.0;
    public const double PerfectHookWindow = 0.40;
    public const double ShallowHookWindow = 0.80;
    public const double PerfectBuffSeconds = 1.50;
    public const double PerfectBuffMultiplier = 0.50;

    public static double TensionFactor(double tension, Bands bands)
    {
        if (tension >= bands.B && tension <= bands.C) return 0;
        if (tension >= bands.A && tension < bands.B)
        {
            double d = (bands.B - tension) / Math.Max(1e-6, bands.B - bands.A);
            return 0.35 + 0.65 * Math.Clamp(d, 0, 1);
        }
        if (tension > bands.C && tension <= bands.D)
        {
            double d = (tension - bands.C) / Math.Max(1e-6, bands.D - bands.C);
            return 0.25 + 0.55 * Math.Clamp(d, 0, 1);
        }
        if (tension < bands.A)
        {
            double d = (bands.A - tension) / Math.Max(1e-6, bands.A);
            return 1.60 + 1.40 * Math.Clamp(d, 0, 1);
        }
        double highD = (tension - bands.D) / Math.Max(1e-6, 100.0 - bands.D);
        return 1.40 + 1.20 * Math.Clamp(highD, 0, 1);
    }

    public static double SpeciesFactor(FishDef fish, FishingMode mode = FishingMode.Story)
    {
        if (fish == null) return 1.0;
        double beh = fish.Behavior switch
        {
            FishBehavior.Gentle => 0.00,
            FishBehavior.Drift => 0.05,
            FishBehavior.Endurance => 0.05,
            FishBehavior.Legacy => 0.05,
            FishBehavior.Sprint => 0.15,
            FishBehavior.StopGo => 0.20,
            FishBehavior.Cunning => 0.25,
            FishBehavior.King => 0.30,
            _ => 0.05
        };
        double factor = 0.75 + 0.13 * Math.Clamp(fish.Rank, 0, 5) + beh;
        if (mode == FishingMode.Nightmare)
        {
            // Nightmare raises the baseline for every fish and lifts the low-rank floor,
            // so ordinary fish are no longer trivial compared with rare or king fish.
            factor = Math.Max(factor, 1.25) * 1.50;
        }
        return factor;
    }

    public static double WeightFactor(FishDef fish, int grams)
    {
        if (fish == null) return 1.0;
        int span = fish.Max - fish.Min;
        double q = span <= 0 ? 0.5 : Math.Clamp((grams - fish.Min) / (double)span, 0, 1);
        double wRel = 0.85 + 0.30 * q;
        double wAbs = 0.85 + 0.08 * Math.Log10(Math.Max(10.0, grams) / 10.0);
        return wRel * wAbs;
    }

    public static double RodFactor(RodDef rod)
    {
        int yr = rod?.YellowRight ?? 15;
        return Math.Clamp(1.00 - 0.05 * (yr - 15), 0.50, 1.25);
    }

    public static double RatePerSecond(FishingModeProfile profile, double tension, Bands bands,
        FishDef fish, int grams, RodDef rod, HookQuality hook, double elapsed)
    {
        if (profile.UnhookBase <= 0) return 0;
        double kt = TensionFactor(tension, bands);
        if (kt <= 0) return 0;
        double hookResist = hook == HookQuality.Perfect && elapsed <= PerfectBuffSeconds
            ? PerfectBuffMultiplier
            : 1.0;
        return profile.UnhookBase * kt * SpeciesFactor(fish, profile.Mode) * WeightFactor(fish, grams) * RodFactor(rod) * hookResist;
    }
}

internal static class NibblePlanner
{
    public static double BehaviorMultiplier(FishBehavior behavior) => behavior switch
    {
        FishBehavior.Gentle => 0.70,
        FishBehavior.Drift => 0.90,
        FishBehavior.Endurance => 0.85,
        FishBehavior.Legacy => 0.85,
        FishBehavior.Sprint => 0.75,
        FishBehavior.StopGo => 1.25,
        FishBehavior.Cunning => 1.40,
        FishBehavior.King => 1.15,
        _ => 0.90
    };

    public static double RollWait(FishingModeProfile profile, Match pick, bool prefMatch, Random rng)
    {
        if (profile.Mode == FishingMode.Story)
            return Math.Clamp(pick.Wait(rng), profile.WaitMin, profile.WaitMax);

        double baseRatio = pick.Fish.BaseWait / Math.Max(0.1, pick.Rate);
        double fFish = Math.Clamp((baseRatio - 6.0) / 10.0 - (prefMatch ? 0.15 : 0.0), 0.0, 1.0);
        double alpha = 1.4 - 0.8 * fFish;
        double u = Math.Pow(Math.Clamp(rng.NextDouble(), 0.0, 1.0), alpha);
        return profile.WaitMin + (profile.WaitMax - profile.WaitMin) * u;
    }

    public static (double Start, double End)[] Build(FishingModeProfile profile, Match pick, double totalWait, bool prefMatch, Random rng)
    {
        if (profile.MaxNibbles <= 0 || totalWait < 3.0) return [];
        double bm = BehaviorMultiplier(pick.Fish.Behavior);
        double rate = Math.Max(0.1, pick.Rate);
        double pDirect = Math.Clamp(
            profile.DirectBiteChance * Math.Pow(bm, -0.7) * Math.Pow(rate, 0.6) * (prefMatch ? 1.15 : 1.0),
            0.08, 0.65);
        if (rng.NextDouble() < pDirect) return [];

        if (profile.Mode == FishingMode.Story)
        {
            double dur = 0.48 + 0.16 * rng.NextDouble();
            double hi = totalWait - 0.90 - dur;
            if (hi <= 1.20) return [];
            double start = 1.20 + (hi - 1.20) * rng.NextDouble();
            return [(start, start + dur)];
        }

        double lambda = Math.Max(0.02, profile.NibbleLambda * bm * Math.Pow(rate, -0.7) * (prefMatch ? 0.85 : 1.0));
        var list = new List<(double Start, double End)>();
        double t = 1.50;
        while (t < totalWait - 1.60 && list.Count < profile.MaxNibbles)
        {
            double u = Math.Max(1e-9, rng.NextDouble());
            double gap = -Math.Log(u) / lambda;
            t += Math.Max(2.20, gap);
            double dur = 0.45 + 0.25 * rng.NextDouble();
            if (t + dur <= totalWait - 0.80)
            {
                list.Add((t, t + dur));
                t += dur;
            }
            else break;
        }
        return [.. list];
    }
}
