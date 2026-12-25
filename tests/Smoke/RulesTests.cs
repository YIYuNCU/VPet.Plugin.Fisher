using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using VPet.Plugin.Fisher;

internal static class RulesTests
{
    sealed class BareRng(double value) : Random
    {
        public override double NextDouble() => value;
        public override int Next(int maxValue) => 0;
        public override int Next(int minValue, int maxValue) => minValue;
    }

    static void R(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
    static bool Near(double a, double b, double eps = 1e-9) => Math.Abs(a - b) <= eps;

    public static void Run(ContentSnapshot content)
    {
        R(content.Fish.Length == 30 && content.Rods.Length == 5 && content.Baits.Length == 6,
            "Built-in catalog size");
        R(content.Rods.Select(r => r.Id).SequenceEqual(new[] {
            ContentSnapshot.Bamboo, ContentSnapshot.WoodRod, ContentSnapshot.FiberRod,
            ContentSnapshot.CarbonRod, ContentSnapshot.SeaRod }), "Rod ids");
        R(content.Rods.Select(r => r.YellowRight).SequenceEqual(new[] { 15, 17, 19, 21, 23 }), "Rod right edges");
        R(content.Rods.Select(r => r.MaxDurability).SequenceEqual(new[] { 60, 100, 160, 240, 360 }), "Rod durability");
        R(content.Rods.Select(r => r.Price).SequenceEqual(new[] { 0, 200, 800, 2500, 6000 }), "Rod prices");
        R(content.Rods.Select(r => r.RepairPrice).SequenceEqual(new[] { 0, 100, 160, 240, 360 }), "Rod repairs");
        R(content.Rods.Select(r => r.UnlockLevel).SequenceEqual(new[] { 1, 1, 1, 5, 10 }) &&
            content.Rods.Select(r => r.RequiresChapter).SequenceEqual(new string[] { null, null, null, StoryCatalog.Ch1Id, StoryCatalog.Ch2Id }),
            "Rod unlock gates");
        R(content.Baits.Select(b => b.Id).SequenceEqual(new[] {
            ContentSnapshot.Bread, ContentSnapshot.Worm, ContentSnapshot.Nectar,
            ContentSnapshot.Corn, ContentSnapshot.Shrimp, ContentSnapshot.BareHook }), "Bait ids");
        R(content.Baits.Select(b => b.UsesPerPortion).SequenceEqual(new[] { 30, 20, 10, 20, 20, 0 }), "Bait portions");
        R(content.Baits.Select(b => b.Price).SequenceEqual(new[] { 0, 40, 150, 80, 100, 0 }), "Bait prices");
        R(content.Baits[^1] is { Infinite: true, Builtin: true, Purchasable: false }, "Bare hook bait flags");

        // Frozen per-fish table, landing candidates, preference fields and 5x30 bait table.
        var expectedBaitCounts = new Dictionary<string,int>
        {
            [ContentSnapshot.Bread] = 4, [ContentSnapshot.Worm] = 7, [ContentSnapshot.Nectar] = 5,
            [ContentSnapshot.Corn] = 5, [ContentSnapshot.Shrimp] = 9
        };
        var baitCounts = content.Baits.ToDictionary(b => b.Id, _ => 0);
        var rainFish = new HashSet<int> { 1, 4, 10, 14, 22, 23 };
        var sunFish = new HashSet<int> { 7, 20, 21, 24, 27, 28 };
        var shallow = new HashSet<int> { 0, 1, 2, 7, 10, 12, 13, 20, 21, 23, 27, 28 };
        var mid = new HashSet<int> { 6, 8, 11, 15, 17, 24, 26 };
        var deep = new HashSet<int> { 3, 4, 5, 14, 16, 18, 22, 25 };
        for (int i = 0; i < 30; i++)
        {
            var rule = BuiltinRules.Rule(i);
            var fish = content.Fish[i];
            R(fish.SaveId == i.ToString("D2") && fish.Builtin && fish.Rank == Species.All[i].Rank, "Fish identity " + i);
            R(Near(fish.PullSpeed, rule.Pull) && fish.Energy == rule.Energy &&
                Near(fish.Reaction, rule.Reaction) && (double)fish.BandFactor == rule.BandFactor, "Fish combat " + i);
            R(fish.Behavior == rule.Behavior && fish.Period == rule.Period && fish.Amplitude == rule.Amplitude &&
                fish.Wear == rule.Wear && fish.Star == rule.Star, "Fish behavior " + i);
            R(fish.PriceBase == BuiltinRules.PriceBase[fish.Rank] && fish.XpBase == BuiltinRules.XpBase[fish.Rank],
                "Fish economy " + i);
            if (fish.Rank == 5)
            {
                R(fish.LandingPref == Landing.Any, "King landing " + i);
                R(fish.PreferredBait == rule.PreferredBait, "King bait " + i);
            }
            else if (shallow.Contains(i)) R(fish.LandingPref == Landing.Shallow, "Shallow map " + i);
            else if (mid.Contains(i)) R(fish.LandingPref == Landing.Mid, "Mid map " + i);
            else if (deep.Contains(i)) R(fish.LandingPref == Landing.Deep, "Deep map " + i);
            else R(false, "Unmapped landing " + i);
            R((fish.WeatherPref == WeatherPref.Rain) == rainFish.Contains(i), "Rain preference " + i);
            R((fish.WeatherPref == WeatherPref.Sun) == sunFish.Contains(i), "Sun preference " + i);
            R(!(rainFish.Contains(i) && sunFish.Contains(i)), "Overlapping weather preference " + i);
            if (fish.Rank == 5) baitCounts[fish.PreferredBait]++;
            else baitCounts[fish.PreferredBait]++;
            foreach (var bait in content.Baits)
            {
                double expected = fish.Rank == 5
                    ? (rule.PreferredBait == bait.Id ? 1.3 : 0)
                    : (bait.Id == ContentSnapshot.Bread
                        ? (BuiltinRules.BreadAllowed(i) ? 1.0 : 0)
                        : (rule.PreferredBait == bait.Id ? 1.3 : 0));
                R(Near(BaitResolver.Rate(fish, bait), expected), $"Bait table {i}/{bait.Id}");
                if (i == 0) R(Near(ContentSnapshot.Bread == bait.Id ? 1.0 : 0, expected), "Bait table mismatch");
            }
            foreach (var bait in content.Baits)
            {
                if (fish.Rank == 5 && bait.Id != ContentSnapshot.BareHook)
                {
                    R(fish.BaitRates[bait.Id] == (rule.PreferredBait == bait.Id ? 1.3 : 0), "King explicit rates " + i);
                }
            }
            foreach (var siteId in fish.Sites)
            {
                double upper = FishDifficulty.Pull(fish, fish.Max) * Scene.From(content.SiteAt(siteId)).Pull * (1 + fish.Amplitude);
                R(upper < 32, "Pull upper bound with weight " + i);
            }
        }
        R(expectedBaitCounts.All(p => baitCounts[p.Key] == p.Value), "Preferred bait counts " +
            string.Join(",", baitCounts.Select(p => p.Key + "=" + p.Value)));

        // Bread eligibility by volume: Vol1 100% (9/9 non-kings), Vol2 5/9 (~50%), Vol3 2/9 (~25%).
        R(Enumerable.Range(0, 9).All(i => content.Fish[i].BaitRates[ContentSnapshot.Bread] == 1.0) &&
            content.Fish[9].BaitRates[ContentSnapshot.Bread] == 0, "Lake bread eligibility 100%");
        R(Enumerable.Range(10, 9).Count(i => content.Fish[i].BaitRates[ContentSnapshot.Bread] > 0) == 5 &&
            content.Fish[19].BaitRates[ContentSnapshot.Bread] == 0, "Creek bread eligibility 50%");
        R(Enumerable.Range(20, 9).Count(i => content.Fish[i].BaitRates[ContentSnapshot.Bread] > 0) == 2 &&
            content.Fish[29].BaitRates[ContentSnapshot.Bread] == 0, "Coast bread eligibility 25%");
        R(Enumerable.Range(0, 30).Where(i => i % 10 != 9 && !BuiltinRules.BreadAllowed(i))
            .All(i => content.Fish[i].BaitRates[ContentSnapshot.Bread] == 0 &&
                content.Fish[i].BaitRates[content.Fish[i].PreferredBait] == 1.3),
            "Non-bread fish are exclusive to their preferred bait");
        var barePool = BaitResolver.Resolve(content,
            new Waters("lake", ContentSnapshot.BareHook, 4, false, false) { Hour = 12 });
        R(barePool.Fit == Fit.Available && barePool.BareHook && barePool.Matches.Length == 10 &&
            barePool.Matches.Any(m => m.Fish.Rank == 5), "Bare hook includes boss at all times");
        R(Near(BareHookMath.Chance(content.Fish[2], new Waters("lake", ContentSnapshot.BareHook, 0, false, false) { Hour = 12 }),
                BareHookMath.NormalChance) &&
            Near(BareHookMath.Chance(content.Fish[0], new Waters("lake", ContentSnapshot.BareHook, 0, false, false) { Hour = 12 }),
                BareHookMath.OutsideTimeChance) &&
            Near(BareHookMath.Chance(content.Fish[9], new Waters("lake", ContentSnapshot.BareHook, 4, false, false) { Hour = 6 }),
                BareHookMath.BossChance) &&
            Near(BareHookMath.Chance(content.Fish[9], new Waters("lake", ContentSnapshot.BareHook, 4, false, false) { Hour = 12 }),
                BareHookMath.OutsideTimeChance),
            "Bare hook chance tiers");
        R(Near(BareHookMath.ExpectedWaitSeconds, 300) &&
            Near(BareHookMath.WaitRate, 1.0 / 300) &&
            Near(BareHookMath.LuckPerSecond, 1 - Math.Exp(-1.0 / 300), 1e-12) &&
            Near(BareHookMath.ProbabilityWithin(60), 1 - Math.Exp(-0.2), 1e-9) &&
            BareHookMath.ProbabilityWithin(0) == 0 &&
            Near(BareHookMath.RollWaitSeconds(new BareRng(0.0)), 0) &&
            BareHookMath.RollWaitSeconds(new BareRng(0.999999)) > 3000,
            "Bare hook pure-luck wait math (expected 300s, P60 ≈ 18.13%, unbounded)");
        var bareWaitWater = new Waters("lake", ContentSnapshot.BareHook, 0, false, false) { Hour = 12 };
        var bareWaitPool = BaitResolver.Resolve(content, bareWaitWater);
        var bareStory = new FishingRound();
        bareStory.Cast(content, bareWaitWater, content.Rods[0], bareWaitPool, new BareRng(0.5), false,
            Landing.Any, null, true, 0.5, new FishingModeConfig(FishingMode.Story));
        R(bareStory.State == Phase.Ready && !bareStory.BareHook, "Bare hook cast is rejected outside Nightmare");
        var bareWait = new FishingRound();
        bareWait.Cast(content, bareWaitWater, content.Rods[0], bareWaitPool, new BareRng(0.999999), false,
            Landing.Any, null, true, 0.5, new FishingModeConfig(FishingMode.Nightmare));
        R(bareWait.State == Phase.Waiting && bareWait.BareHook && bareWait.Target == null &&
            bareWait.NibbleCount == 0 && !bareWait.TestingBait,
            "Bare hook enters pure-luck waiting without nibbles and defers species selection");
        bareWait.Tick(1000, false);
        R(bareWait.State == Phase.Waiting && bareWait.Target == null, "Bare hook is not force-retrieved while waiting");
        for (int i = 0; i < 60000 && bareWait.State == Phase.Waiting; i++) bareWait.Tick(0.1, false);
        R(bareWait.State == Phase.Bite && bareWait.Target != null && bareWait.Grams > 0,
            "Bare hook bites after a long unbounded wait");
        var bareDawnFish = content.Fish.First(f => f.TimePref == TimePref.Dawn);
        var bareDayFish = content.Fish.First(f => f.TimePref == TimePref.Day);
        var bareTimePool = new Pool(Fit.Available, [new Match(bareDawnFish, 1.0), new Match(bareDayFish, 1.0)],
            bareWaitWater, Landing.Any, BareHook: true);
        var bareDawnRound = new FishingRound();
        bareDawnRound.Cast(content, bareWaitWater, content.Rods[0], bareTimePool, new BareRng(0.5), false,
            Landing.Any, null, true, 0.5, new FishingModeConfig(FishingMode.Nightmare));
        bareDawnRound.Tick(208, false, 6);
        R(bareDawnRound.State == Phase.Bite && bareDawnRound.Target == bareDawnFish,
            "Bare hook selects species using the bite-time dawn window");
        var bareDayRound = new FishingRound();
        bareDayRound.Cast(content, bareWaitWater, content.Rods[0], bareTimePool, new BareRng(0.5), false,
            Landing.Any, null, true, 0.5, new FishingModeConfig(FishingMode.Nightmare));
        bareDayRound.Tick(208, false, 12);
        R(bareDayRound.State == Phase.Bite && bareDayRound.Target == bareDayFish,
            "Bare hook selects species using the bite-time day window");
        var bareQuick = new FishingRound();
        bareQuick.Cast(content, bareWaitWater, content.Rods[0], bareWaitPool, new BareRng(0.0), false,
            Landing.Any, null, true, 0.5, new FishingModeConfig(FishingMode.Nightmare));
        bareQuick.Tick(0.01, false);
        R(bareQuick.State == Phase.Bite, "Luckiest bare hook can bite immediately");
        var bareRetrieve = new FishingRound();
        bareRetrieve.Cast(content, bareWaitWater, content.Rods[0], bareWaitPool, new BareRng(0.999999), false,
            Landing.Any, null, true, 0.5, new FishingModeConfig(FishingMode.Nightmare));
        bareRetrieve.Press();
        R(bareRetrieve.State == Phase.Retrieved && bareRetrieve.Failure == FailureReason.None && bareRetrieve.RetrievedEarly,
            "Bare hook can be retrieved manually while waiting");
        var bambooRod = content.Rods[0];
        var seabreezeRod = content.Rods[^1];
        var creekSite = content.SiteAt("creek");
        var creekHeavy = content.Fish[17];
        R(RodStress.ExtraWear(bambooRod, content.Fish[0], content.Fish[0].Max, content.SiteAt("lake")) == 0 &&
            RodStress.ExtraWear(bambooRod, creekHeavy, creekHeavy.Max, creekSite) > 0 &&
            RodStress.ExtraWear(bambooRod, content.Fish[24], content.Fish[24].Max, content.SiteAt("coast")) > 0 &&
            RodStress.ExtraWear(seabreezeRod, creekHeavy, creekHeavy.Max, creekSite) == 0,
            "Rod stress gradient punishes low-tier rods in later volumes");

        // Individual weight scales built-in difficulty from 0.90 (min) to 1.10 (max).
        var weighted = content.Fish.First(f => f.SaveId == "03");
        int midGrams = (weighted.Min + weighted.Max) / 2;
        R(Near(FishDifficulty.SizeFactor(weighted, weighted.Min), .90) &&
            Near(FishDifficulty.SizeFactor(weighted, weighted.Max), 1.10) &&
            Near(FishDifficulty.SizeFactor(weighted, midGrams), 1.0, 1e-4), "Weight factor range");
        R(FishDifficulty.Pull(weighted, weighted.Max) > FishDifficulty.Pull(weighted, weighted.Min) &&
            FishDifficulty.Energy(weighted, weighted.Max) > FishDifficulty.Energy(weighted, weighted.Min) &&
            FishDifficulty.BandFactor(weighted, weighted.Max) < FishDifficulty.BandFactor(weighted, weighted.Min) &&
            FishDifficulty.AutoPenalty(weighted, Scene.From(content.SiteAt("lake")), weighted.Max) > FishDifficulty.AutoPenalty(weighted, Scene.From(content.SiteAt("lake")), weighted.Min),
            "Heavier fish harder");
        var lightBands = BandResolver.Resolve(Scene.From(content.SiteAt("lake")), content.Rods[0], weighted, weighted.Min);
        var heavyBands = BandResolver.Resolve(Scene.From(content.SiteAt("lake")), content.Rods[0], weighted, weighted.Max);
        R(heavyBands.A > lightBands.A && heavyBands.B > lightBands.B &&
            heavyBands.C < lightBands.C && heavyBands.D < lightBands.D, "Heavier fish narrows bands");
        var externalFish = weighted with { Builtin = false, WeightMin = 1, WeightMax = 1, ModernAuto = false };
        R(Near(FishDifficulty.SizeFactor(externalFish, externalFish.Max), 1.0) &&
            Near(FishDifficulty.AutoPenalty(externalFish, Scene.From(content.SiteAt("lake")), externalFish.Max), 0.0) &&
            FishDifficulty.Energy(externalFish, externalFish.Max) == externalFish.Energy &&
            FishDifficulty.Pull(externalFish, externalFish.Max) == externalFish.PullSpeed, "External API1 fish weight compatibility");
        var modernExternal = weighted with { Builtin = false };
        R(Near(FishDifficulty.SizeFactor(modernExternal, modernExternal.Min), .90) &&
            Near(FishDifficulty.SizeFactor(modernExternal, modernExternal.Max), 1.10) &&
            FishDifficulty.AutoPenalty(modernExternal, Scene.From(content.SiteAt("lake")), modernExternal.Max) > FishDifficulty.AutoPenalty(modernExternal, Scene.From(content.SiteAt("lake")), modernExternal.Min),
            "External API1.1 weight rules");

        // Explicit zero never falls back to default rate and cannot be revived by pity.
        var zeroFish = content.Fish.First(f => f.SaveId == "01") with { BaitRates = ImmutableDictionary<string,double>.Empty };
        var zeroBread = content.Baits.First(b => b.Id == ContentSnapshot.Bread) with { DefaultRate = 0 };
        var refused = BaitResolver.Filter([zeroFish], zeroBread);
        R(refused.Fit == Fit.Refused && !refused.CanStart && refused.Matches.Length == 0, "Explicit zero");
        R(BaitResolver.Filter([], zeroBread).Fit == Fit.Empty, "Empty candidate pool");
        R(BaitResolver.Resolve(content, new Waters("lake", "missing", 0, false, false)).Fit == Fit.Invalid, "Missing bait");
        var partial = BaitResolver.Resolve(content, new Waters("lake", ContentSnapshot.Nectar, 0, false, false));
        R(partial.Fit == Fit.Partial && partial.Matches.Length > 0 && partial.Matches.All(m => m.Fish.Rank != 5),
            "Boss excluded outside hard window and partial refusal");
        var lakeBoss = new Waters("lake", ContentSnapshot.Nectar, 2, true, false);
        R(lakeBoss.BossAllowed && !BaitResolver.Resolve(content, lakeBoss, automatic: true).Matches.Any(m => m.Fish.Rank == 5) &&
            BaitResolver.Resolve(content, lakeBoss).Matches.Any(m => m.Fish.Rank == 5), "Boss manual/auto hard condition");
        R(!new Waters("lake", ContentSnapshot.Nectar, 3, true, false).BossAllowed &&
            !new Waters("creek", ContentSnapshot.Worm, 0, false, false).BossAllowed &&
            !new Waters("coast", ContentSnapshot.Shrimp, 0, true, false).BossAllowed &&
            !new Waters("coast", ContentSnapshot.Shrimp, 0, false, true).BossAllowed &&
            new Waters("coast", ContentSnapshot.Shrimp, 0, true, true).BossAllowed, "Boss windows");

        // Landing boundaries and weights.
        R(Waters.LandingFromPower(0) == Landing.Shallow &&
            Waters.LandingFromPower(1.0 / 3 - 1e-9) == Landing.Shallow &&
            Waters.LandingFromPower(1.0 / 3) == Landing.Mid &&
            Waters.LandingFromPower(2.0 / 3 - 1e-9) == Landing.Mid &&
            Waters.LandingFromPower(2.0 / 3) == Landing.Deep &&
            Waters.LandingFromPower(1) == Landing.Deep, "Landing boundaries");
        var continuous = new FishingRound();
        continuous.Cast(content, new Waters("creek", ContentSnapshot.Bread, 0, false, true) { Hour = 12 }, content.Rods[0],
            new Pool(Fit.Available, [new Match(content.Fish.First(f => f.SaveId == "10"), 1)]), new Random(19),
            false, Landing.Any, null, true, .90);
        R(Near(continuous.CastPower, .90) && continuous.Landing == Landing.Deep, "Continuous cast power");
        var landA = content.Fish.First(f => f.SaveId == "10") with
        {
            TimePref = TimePref.None, TidePref = TidePref.None, WeatherPref = WeatherPref.None, Weight = 1
        };
        var landB = content.Fish.First(f => f.SaveId == "11") with
        {
            TimePref = TimePref.None, TidePref = TidePref.None, WeatherPref = WeatherPref.None, Weight = 1
        };
        R(landA.LandingPref == Landing.Shallow && landB.LandingPref == Landing.Mid, "Landing fixture");
        var landWater = new Waters("creek", ContentSnapshot.Bread, 0, false, true) { Hour = 12 };
        var landPool = new Pool(Fit.Available, [new Match(landA, 1), new Match(landB, 1)], landWater, Landing.Shallow);
        var rng = new Random(17);
        int match = 0, total = 20000;
        for (int n = 0; n < total; n++) if (landPool.Choose(rng).Fish.SaveId == "10") match++;
        R(match / (double)total > .585 && match / (double)total < .615, "Landing x1.5 weight");
        var neutralPool = landPool with { Landing = Landing.Any };
        match = 0;
        for (int n = 0; n < total; n++) if (neutralPool.Choose(rng).Fish.SaveId == "10") match++;
        R(match / (double)total > .485 && match / (double)total < .515, "Landing unmatched x1.0 weight");

        // Environment preference weights are applied per matched dimension, never to kings.
        var dawnFish = content.Fish.First(f => f.SaveId == "00");
        R(Near(dawnFish.ActiveWeight(new Waters("lake", ContentSnapshot.Bread, 0, false, false) { Hour = 6 }), 1.5) &&
            Near(dawnFish.ActiveWeight(new Waters("lake", ContentSnapshot.Bread, 0, false, false) { Hour = 12 }), 1.0),
            "Time preference weight");
        var rainFishDef = content.Fish.First(f => f.SaveId == "01");
        R(Near(rainFishDef.ActiveWeight(new Waters("lake", ContentSnapshot.Bread, 2, false, false) { Hour = 12 }), 1.5) &&
            Near(rainFishDef.ActiveWeight(new Waters("lake", ContentSnapshot.Bread, 3, false, false) { Hour = 12 }), 1.5) &&
            Near(rainFishDef.ActiveWeight(new Waters("lake", ContentSnapshot.Bread, 0, false, false) { Hour = 12 }), 1.0),
            "Weather preference weight");
        var multiFish = content.Fish.First(f => f.SaveId == "04");
        R(Near(multiFish.ActiveWeight(new Waters("lake", ContentSnapshot.Bread, 2, false, false) { Hour = 22 }), 2.25),
            "Multiple active preferences multiply");
        var moonFish = content.Fish.First(f => f.SaveId == "25");
        R(Near(moonFish.ActiveWeight(new Waters("coast", ContentSnapshot.Shrimp, 0, false, true) { Hour = 12 }), 1.5) &&
            Near(moonFish.ActiveWeight(new Waters("coast", ContentSnapshot.Shrimp, 0, false, false) { Hour = 12 }), 1.0),
            "Tide preference weight");
        foreach (var king in content.Fish.Where(f => f.Rank == 5))
            R(Near(king.ActiveWeight(new Waters(king.Sites[0], ContentSnapshot.Shrimp, 2, true, true) { Hour = 6 }), 1.0),
                "King ignores environment weight");
        R(Near(dawnFish.ActiveWeight(new Waters("lake", ContentSnapshot.Bread, 0, false, false) { Hour = 6 }) *
            (dawnFish.LandingPref == Landing.Shallow ? 1.5 : 1.0), 2.25), "Landing and environment multiply");
        R(Near(new Match(dawnFish, 1.3).Wait(new FixedDouble(.5)), 8 / 1.3 * 1.0), "Wait formula");

        // Behavior wave values are frozen and bounded.
        foreach (var behavior in new[] { FishBehavior.Gentle, FishBehavior.Drift, FishBehavior.Sprint,
            FishBehavior.StopGo, FishBehavior.Endurance, FishBehavior.Cunning })
            for (int i = 0; i <= 200; i++)
            {
                double w = FishBehaviorMath.Wave(behavior, i / 200.0);
                R(w >= -1.0000001 && w <= 1.0000001, "Wave range " + behavior);
            }
        R(Near(FishBehaviorMath.Wave(FishBehavior.Gentle, .25), .5) &&
            Near(FishBehaviorMath.Wave(FishBehavior.Drift, .25), 1) &&
            Near(FishBehaviorMath.Wave(FishBehavior.Sprint, .45), 0) &&
            Near(FishBehaviorMath.Wave(FishBehavior.Sprint, .60), 1) &&
            Near(FishBehaviorMath.Wave(FishBehavior.Sprint, .75), 0) &&
            Near(FishBehaviorMath.Wave(FishBehavior.StopGo, .5499), .5) &&
            Near(FishBehaviorMath.Wave(FishBehavior.StopGo, .55), -1) &&
            Near(FishBehaviorMath.Wave(FishBehavior.StopGo, .8), -1) &&
            Near(FishBehaviorMath.Wave(FishBehavior.StopGo, 1), .5) &&
            Near(FishBehaviorMath.Wave(FishBehavior.Endurance, .599), .6) &&
            Near(FishBehaviorMath.Wave(FishBehavior.Endurance, .6), -.3) &&
            Near(FishBehaviorMath.Wave(FishBehavior.Cunning, .35), .6) &&
            Near(FishBehaviorMath.Wave(FishBehavior.Cunning, .55), -1) &&
            Near(FishBehaviorMath.Wave(FishBehavior.Cunning, .775), 1),
            "Wave sample values");
        R(FishBehaviorMath.KingPhase(0) == FishBehavior.Drift && FishBehaviorMath.KingPhase(1) == FishBehavior.Cunning &&
            FishBehaviorMath.KingPhase(2) == FishBehavior.Sprint, "King phases");

        // Warning timing: at least the last 0.4 seconds before a transition, earliest event first.
        var baseWarn = content.Fish.First(f => f.SaveId == "12");
        string Warn(FishBehavior b, double p, double t, int phase = 0, double stamina = 100, double max = 100, double drain = 10) =>
            FishBehaviorMath.Warning(baseWarn with { Behavior = b, Period = p }, t, stamina, max, drain, phase);
        R(Warn(FishBehavior.StopGo, 3.0, .55 * 3 - .41) == null && Warn(FishBehavior.StopGo, 3.0, .55 * 3 - .4) == "release" &&
            Warn(FishBehavior.StopGo, 3.0, .55 * 3 - .01) == "release" && Warn(FishBehavior.StopGo, 3.0, .55 * 3 + .01) == null,
            "StopGo warning window");
        R(Warn(FishBehavior.Sprint, 3.2, .45 * 3.2 - .4) == "sprint" &&
            Warn(FishBehavior.Sprint, 3.2, .75 * 3.2 - .4) == "release", "Sprint warnings");
        R(Warn(FishBehavior.Endurance, 4.2, 4.2 - .4) == "sprint" &&
            Warn(FishBehavior.Endurance, 4.2, .6 * 4.2 - .4) == "release", "Endurance step warnings");
        R(Warn(FishBehavior.Cunning, 3.0, .45 * 3 - .4) == "release" &&
            Warn(FishBehavior.Cunning, 3.0, .65 * 3 - .4) == "sprint", "Cunning double-peak warnings");
        R(Warn(FishBehavior.Sprint, 1.0, .44) == "sprint" && Warn(FishBehavior.Sprint, 1.0, .74) == "release",
            "Chronological first warning");
        R(Warn(FishBehavior.Gentle, 4, 1) == null && Warn(FishBehavior.Legacy, 2, 1) == null, "Smooth no-warning");
        R(Warn(FishBehavior.King, 3.6, 0, 0, 100 * 2 / 3 + .2 * 10, 100, 10) != null &&
            Warn(FishBehavior.King, 3.6, 0, 0, 100 * 2 / 3 + .5 * 10, 100, 10) == null &&
            Warn(FishBehavior.King, 3.6, 0, 1, 100 / 3 + .2 * 10, 100, 10) != null,
            "King phase transition warning priority");

        // All 30 species are catchable with a skilled constant-band strategy.
        var combat = new Random(71);
        foreach (var fish in content.Fish)
        {
            string site = fish.Sites[0];
            string bait = fish.PreferredBait;
            Waters water;
            if (fish.Rank == 5)
            {
                water = site switch
                {
                    "lake" => new Waters("lake", bait, 2, true, false) { Hour = 6 },
                    "creek" => new Waters("creek", bait, 0, true, false) { Hour = 6 },
                    _ => new Waters("coast", bait, 0, true, true) { Hour = 6 }
                };
            }
            else water = new Waters(site, bait, 0, false, false) { Hour = 12 };
            var baitDef = content.Baits.First(b => b.Id == bait);
            var pool = BaitResolver.Filter([fish], baitDef, water,
                fish.LandingPref == Landing.Any ? Landing.Mid : fish.LandingPref);
            R(pool.CanStart && pool.Matches.Single().Fish == fish && (fish.Rank != 5 || water.BossAllowed),
                "Single fish pool " + fish.SaveId);
            var round = new FishingRound();
            var rod = content.Rods.First(r => r.Id == ContentSnapshot.Bamboo);
            round.Cast(content, water, rod, pool, combat, false,
                fish.LandingPref == Landing.Any ? Landing.Mid : fish.LandingPref, null, true);
            R(round.Grams >= fish.Min && round.Grams <= fish.Max, "Encounter weight " + fish.SaveId);
            for (int n = 0; n < 2000 && round.State == Phase.Waiting; n++) round.Tick(.1, false);
            R(round.State == Phase.Bite, "Bite for " + fish.SaveId + " got " + round.State);
            round.Press();
            int frames = 0;
            while (round.State == Phase.Fighting && frames++ < 30 * 240)
            {
                bool hold = round.Tension < 50;
                round.Tick(1d / 30, hold);
            }
            R(round.State == Phase.Caught && round.CatchCount == 1,
                $"Catch {fish.SaveId} failed at {round.State} after {frames} frames, stamina {round.Stamina}");
        }
        Console.WriteLine("PASS 30 fish table, 5x30 bait table, landing/environment/weight scaling, wave warnings and skilled capture");
    }

    sealed class FixedDouble : Random
    {
        readonly double value;
        public FixedDouble(double value) => this.value = value;
        public override double NextDouble() => value;
    }
}
