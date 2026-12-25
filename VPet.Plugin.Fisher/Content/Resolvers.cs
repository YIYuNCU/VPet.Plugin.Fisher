using System;
using System.Collections.Generic;
using System.Linq;

namespace VPet.Plugin.Fisher;

internal readonly record struct Scene(int Left, double Pull)
{
    public static Scene From(SiteDef site) => new(site.LeftYellow, site.PullFactor);
}
internal readonly record struct Bands(double A, double B, double C, double D)
{
    public int Drain(double t) => t < A || t > D ? 0 : t >= B && t <= C ? 18 : 12;
    public string Hint(double t) => t < B ? "收线" : t > C ? "放线" : "保持";
    public double[] Edges => [A,B,C,D];
}
internal static class BandResolver
{
    public static Bands Resolve(Scene scene, RodDef rod, FishDef fish = null)
    {
        decimal k = fish?.BandFactor ?? 1m;
        return Build(scene, rod, k);
    }
    public static Bands Resolve(Scene scene, RodDef rod, FishDef fish, int grams, FishingModeProfile? profile = null)
    {
        decimal k = fish == null ? 1m : (decimal)FishDifficulty.BandFactor(fish, grams);
        if (profile is { } mode) k *= NightmareDifficulty.BandScale(mode, fish);
        return Build(scene, rod, k);
    }
    static Bands Build(Scene scene, RodDef rod, decimal k) =>
        new((double)(50-(10+scene.Left)*k), (double)(50-10*k), (double)(50+10*k), (double)(50+(10+rod.YellowRight)*k));
}
internal enum Fit { Available, Partial, Refused, Empty, Invalid }
internal record Match(FishDef Fish, double Rate)
{
    public double Wait(Random rng) => Math.Clamp(Fish.BaseWait / Rate * (.85 + .3*rng.NextDouble()), 2, 180);
}
internal record Pool(Fit Fit, Match[] Matches, Waters? Water = null, Landing Landing = Landing.Any, bool BareHook = false)
{
    public bool CanStart => Fit is Fit.Available or Fit.Partial;
    public Match Choose(Random rng, PityState pity = null, bool manual = false,
        FishingModeProfile? profile = null, bool storyCleared = false)
    {
        if (!CanStart) throw new InvalidOperationException();
        double RankFactor(int rank) => profile is { } p ? p.RankWeightFactor(rank, storyCleared) : 1.0;
        double Weight(Match m)
        {
            double w = m.Fish.Weight;
            if (m.Fish.Builtin && m.Fish.Rank != 5)
            {
                if (Landing != Landing.Any && m.Fish.LandingPref == Landing) w *= 1.5;
                if (Water is Waters water) w *= m.Fish.ActiveWeight(water);
            }
            return w;
        }
        Match[] pool = Matches;
        if (manual && pity != null)
        {
            if (pity.Boss >= 300)
            {
                var boss = Matches.Where(m => m.Fish.Rank == 5).ToArray();
                if (boss.Length > 0) return PickWeighted(boss, Weight, rng);
            }
            if (pity.Legendary >= 100)
            {
                var high = Matches.Where(m => m.Fish.Rank >= 4).ToArray();
                if (high.Length > 0) return PickByTier(high, Weight, rng, false, RankFactor);
            }
            if (pity.Epic >= 30)
            {
                var epic = Matches.Where(m => m.Fish.Rank >= 3).ToArray();
                if (epic.Length > 0) return PickByTier(epic, Weight, rng, false, RankFactor);
            }
        }
        return PickByTier(pool, Weight, rng, manual && pity != null && pity.Rare >= 10, RankFactor);
    }
    Match PickByTier(Match[] items, Func<Match,double> weight, Random rng, bool doubleRare,
        Func<int,double> rankFactor = null)
    {
        var groups = items.GroupBy(m => m.Fish.Rank).ToArray();
        double TierWeight(IGrouping<int,Match> g) =>
            BuiltinRules.TierWeights[g.Key] * (rankFactor?.Invoke(g.Key) ?? 1.0) *
            (doubleRare && g.Key >= 2 ? 2.0 : 1);
        var tier = Pick(groups, TierWeight, rng);
        return PickWeighted(tier.ToArray(), weight, rng);
    }
    static Match PickWeighted(Match[] items, Func<Match,double> weight, Random rng) => Pick(items, weight, rng);
    static T Pick<T>(T[] items, Func<T,double> weight, Random rng)
    {
        double roll = rng.NextDouble()*items.Sum(weight);
        foreach (var item in items) if ((roll -= weight(item)) < 0) return item;
        return items[^1];
    }
}
internal static class BareHookMath
{
    public const double NormalChance = 0.005;
    public const double BossChance = 0.0001;
    public const double OutsideTimeChance = 0.00005;
    // Pure luck wait with a 300s expected value: exponential rate λ = 1/300 per second.
    // Per-second chance = 1 - e^(-1/300) ≈ 0.3327%; P(hook within 60s) = 1 - e^(-0.2) ≈ 18.13%;
    // median wait = ln(2) * 300 ≈ 207.94s; no maximum wait.
    public const double ExpectedWaitSeconds = 300;
    public static readonly double WaitRate = 1.0 / ExpectedWaitSeconds;
    public static readonly double LuckPerSecond = 1 - Math.Exp(-WaitRate);

    public static double ProbabilityWithin(double seconds) =>
        seconds <= 0 ? 0 : 1 - Math.Exp(-WaitRate * seconds);

    public static double RollWaitSeconds(Random rng)
    {
        double u = Math.Max(1e-15, 1 - rng.NextDouble());
        return -Math.Log(u) / WaitRate;
    }

    public static bool InTime(FishDef fish, Waters water)
    {
        if (fish == null) return false;
        return fish.TimePref switch
        {
            TimePref.None => true,
            TimePref.Dawn => water.Hour is >= 5 and < 8,
            TimePref.Day => water.Hour is >= 8 and < 17,
            TimePref.Afternoon => water.Hour is >= 12 and < 17,
            TimePref.Dusk => water.Hour is >= 17 and < 20,
            TimePref.Night => water.Hour >= 20 || water.Hour < 5,
            TimePref.DawnDusk => water.Hour is >= 5 and < 8 or >= 17 and < 20,
            _ => false
        };
    }

    public static double Chance(FishDef fish, Waters water)
    {
        if (fish == null) return 0;
        if (!InTime(fish, water)) return OutsideTimeChance;
        return fish.Rank == 5 ? BossChance : NormalChance;
    }

    // Species luck weights keep the ordinary / king-in-window / outside-window hierarchy;
    // the wait time itself is independent and purely the player's luck.
    public static FishDef Pick(Pool pool, Waters water, Random rng)
    {
        if (pool?.Matches == null || pool.Matches.Length == 0) return null;
        double total = 0;
        foreach (var match in pool.Matches) total += Chance(match.Fish, water);
        if (total <= 0) return pool.Matches[0].Fish;
        double roll = rng.NextDouble() * total, acc = 0;
        foreach (var match in pool.Matches)
        {
            acc += Chance(match.Fish, water);
            if (roll < acc) return match.Fish;
        }
        return pool.Matches[^1].Fish;
    }
}

internal static class BaitResolver
{
    public static double Rate(FishDef fish, BaitDef bait) => bait.FishRates.TryGetValue(fish.Id, out var rate) ? rate :
        fish.BaitRates.TryGetValue(bait.Id, out rate) ? rate : bait.DefaultRate;

    public static Pool Resolve(ContentSnapshot snapshot, Waters water, bool automatic = false, Landing landing = Landing.Any)
    {
        var bait = snapshot.Baits.FirstOrDefault(b=>b.Id == water.Bait);
        var site = water.SiteDef ?? snapshot.SiteAt(water.SiteId);
        if (bait == null || site == null) return new(Fit.Invalid, []);
        var effective = water with { SiteDef = site };
        if (bait.Id == ContentSnapshot.BareHook)
        {
            var all = snapshot.At(water.SiteId).Select(f => new Match(f, 1.0)).ToArray();
            return new(all.Length > 0 ? Fit.Available : Fit.Empty, all, effective, landing, BareHook: true);
        }
        var bossId = site.Boss?.FishId;
        return Filter(snapshot.At(water.SiteId).Where(f=>f.Rank != 5 || (!automatic && effective.BossAllowed && (bossId == null || f.Id == bossId))), bait, effective, landing);
    }
    internal static Pool Filter(IEnumerable<FishDef> candidates, BaitDef bait, Waters? water = null, Landing landing = Landing.Any)
    {
        var matches = new List<Match>();
        bool refused = false;
        foreach (var fish in candidates)
        {
            double rate = Rate(fish,bait);
            if (rate == 0) refused = true;
            else if (rate is >=.1 and <=4) matches.Add(new(fish,rate));
            else return new(Fit.Invalid, []);
        }
        return new(matches.Count == 0 ? (refused ? Fit.Refused : Fit.Empty) : (refused ? Fit.Partial : Fit.Available), [..matches], water, landing);
    }
}
