using System;
using System.Collections.Generic;
using System.Linq;

namespace VPet.Plugin.Fisher;

internal readonly record struct Scene(int Left, double Pull)
{
    public static Scene At(int site) => site switch
    {
        0 => new(15,1), 1 => new(10,1.2), 2 => new(12,1.1), _ => throw new ArgumentOutOfRangeException(nameof(site))
    };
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
        return new((double)(50-(10+scene.Left)*k), (double)(50-10*k), (double)(50+10*k), (double)(50+(10+rod.YellowRight)*k));
    }
}
internal enum Fit { Available, Partial, Refused, Empty, Invalid }
internal record Match(FishDef Fish, double Rate)
{
    public double Wait(Random rng) => Math.Clamp(Fish.BaseWait / Rate * (.85 + .3*rng.NextDouble()), 2, 180);
}
internal record Pool(Fit Fit, Match[] Matches)
{
    static readonly double[] TierWeights = [55,25,13,5,1.8,.2];
    public bool CanStart => Fit is Fit.Available or Fit.Partial;
    public Match Choose(Random rng)
    {
        if (!CanStart) throw new InvalidOperationException();
        var groups = Matches.GroupBy(m=>m.Fish.Rank).ToArray();
        var tier = Pick(groups, g=>TierWeights[g.Key], rng);
        return Pick(tier.ToArray(), m=>m.Fish.Weight, rng);
    }
    static T Pick<T>(T[] items, Func<T,double> weight, Random rng)
    {
        double roll = rng.NextDouble()*items.Sum(weight);
        foreach (var item in items) if ((roll -= weight(item)) < 0) return item;
        return items[^1];
    }
}
internal static class BaitResolver
{
    public static double Rate(FishDef fish, BaitDef bait) => bait.FishRates.TryGetValue(fish.Id, out var rate) ? rate :
        fish.BaitRates.TryGetValue(bait.Id, out rate) ? rate : bait.DefaultRate;

    public static Pool Resolve(ContentSnapshot snapshot, Waters water, bool automatic = false)
    {
        var bait = snapshot.Baits.FirstOrDefault(b=>b.Id == water.Bait);
        if (bait == null || water.Site is <0 or >2) return new(Fit.Invalid, []);
        return Filter(snapshot.At(water.Site).Where(f=>f.Rank != 5 || (!automatic && water.BossAllowed)), bait);
    }
    internal static Pool Filter(IEnumerable<FishDef> candidates, BaitDef bait)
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
        return new(matches.Count == 0 ? (refused ? Fit.Refused : Fit.Empty) : (refused ? Fit.Partial : Fit.Available), [..matches]);
    }
}
