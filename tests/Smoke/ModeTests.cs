using System;
using System.Collections.Generic;
using System.Linq;
using VPet.Plugin.Fisher;

internal static class ModeTests
{
    static void R(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    static bool Near(double a, double b) => Math.Abs(a - b) < 1e-9;

    public static void Run(ContentSnapshot content)
    {
        var lake = new Waters("lake", ContentSnapshot.Bread, 0, false, false) { Hour = 12 };
        var coast = new Waters("coast", ContentSnapshot.Shrimp, 0, true, true) { Hour = 18 };
        var bamboo = content.Rods[0];
        var seaRod = content.Rods[^1];
        var minnow = content.Fish[0];
        var mandarin = content.Fish[5];
        var sailfish = content.Fish[29];
        var bread = content.Baits[0];
        var shrimp = content.Baits[4];

        // 1. Mode profiles, custom clamping and wait time ranges.
        var storyP = FishingModeProfile.For(FishingMode.Story);
        var easyP = FishingModeProfile.For(FishingMode.Easy);
        var hardP = FishingModeProfile.For(FishingMode.Hard);
        var nightP = FishingModeProfile.For(FishingMode.Nightmare);
        var customCfg = new FishingModeConfig(FishingMode.Custom, 35, 12, 99).Normalized();
        var customP = customCfg.Profile;
        var customOdds = new WeatherOdds(10, 20, 30, 0, 5, 35);
        var customWeatherCfg = new FishingModeConfig(FishingMode.Custom, 8, 20, 8, customOdds).Normalized();

        R(storyP.WaitMin == 5 && storyP.WaitMax == 13 && storyP.UnhookBase == 0 && storyP.MaxNibbles == 1 && storyP.AllowsAutoFishing && storyP.BarSpeed == 0.90, "Story profile");
        R(easyP.WaitMin == 6 && easyP.WaitMax == 18 && easyP.UnhookBase == 8 && easyP.MaxNibbles == 5 && easyP.AllowsAutoFishing && easyP.BarSpeed == 1.00, "Easy profile");
        R(hardP.WaitMin == 10 && hardP.WaitMax == 24 && hardP.UnhookBase == 36 && hardP.MaxNibbles == 12 && !hardP.AllowsAutoFishing && hardP.BarSpeed == 1.28, "Hard profile");
        R(nightP.WaitMin == 10 && nightP.WaitMax == 26 && nightP.UnhookBase == 60 && nightP.MaxNibbles == int.MaxValue && !nightP.AllowsAutoFishing && nightP.BarSpeed == 1.35, "Nightmare profile");
        R(hardP.RecoverRate == 4 && hardP.ShallowPenalty == 36 && hardP.DirectBiteChance == 0.10 && hardP.NibbleLambda == 0.18, "Hard 0.7.4 tuning");
        R(nightP.RecoverRate == 1 && nightP.ShallowPenalty == 40 && nightP.DirectBiteChance == 0.08 && nightP.NibbleLambda == 0.20, "Nightmare 0.7.4 tuning");
        R(hardP.CoinMultiplier == 1.15m && hardP.XpMultiplier == 1.40 && nightP.CoinMultiplier == 1.40m && nightP.XpMultiplier == 1.75, "Difficulty reward multipliers");
        R(hardP.RankWeightFactor(2) == 2.3 && hardP.RankWeightFactor(5) == 1.5 && hardP.WeightBeta() == .50 &&
          nightP.RankWeightFactor(4) == 4.0 && nightP.RankWeightFactor(5) == 1.5 && nightP.WeightBeta() == .40 &&
          storyP.RankWeightFactor(2) == 1.0 && storyP.WeightBeta() == 1.0 &&
          storyP.RankWeightFactor(2, true) == .70 && storyP.WeightBeta(true) == 1.18 &&
          easyP.RankWeightFactor(4, true) == .48 && easyP.WeightBeta(true) == 1.18, "Quality and weight factors");
        R(new WeatherOdds(100, 0, 0, 0, 0, 0).Roll(99) == 0 &&
          new WeatherOdds(0, 0, 0, 0, 0, 100).Roll(0) == 5 &&
          Enumerable.Range(0, 50).All(r => new WeatherOdds(50, 50, 0, 0, 0, 0).Roll(r) == 0) &&
          Enumerable.Range(50, 50).All(r => new WeatherOdds(50, 50, 0, 0, 0, 0).Roll(r) == 1) &&
          new WeatherOdds(0, 0, 0, 0, 0, 0).Roll(0) == 0,
          "Weather odds roll boundaries and zero fallback");
        R(customCfg.CustomWaitMin == 12 && customCfg.CustomWaitMax == 35 && customCfg.CustomUnhookBase == 40 && customP.AllowsAutoFishing && customP.CoinMultiplier == 1m && customP.XpMultiplier == 1.0 && Near(customP.BarSpeed, 1.40), "Custom normalization");
        R(customP.Weather == WeatherOdds.Default && customWeatherCfg.Profile.Weather == customOdds &&
          new FishingModeConfig(FishingMode.Custom, 8, 20, 8, new WeatherOdds(0, 0, 0, 0, 0, 0)).Normalized().Profile.Weather == WeatherOdds.Default,
          "Custom weather odds normalization");

        // 2. Decoupled nibbles & per-mode wait/nibble bounds.
        var mandarinPool = BaitResolver.Filter([mandarin], bread, lake);
        var rng = new Random(2026072);
        foreach (var (cfg, expectMax) in new[]
        {
            (new FishingModeConfig(FishingMode.Story), 1),
            (new FishingModeConfig(FishingMode.Easy), 5),
            (new FishingModeConfig(FishingMode.Hard), 12),
            (new FishingModeConfig(FishingMode.Nightmare), int.MaxValue),
            (new FishingModeConfig(FishingMode.Custom, 12, 24, 8), int.MaxValue)
        })
        {
            int zeros = 0, maxSeen = 0;
            var prof = cfg.Profile;
            for (int i = 0; i < 400; i++)
            {
                var round = new FishingRound();
                round.Cast(content, lake, bamboo, mandarinPool, rng, false, Landing.Mid, null, true, 0.5, cfg);
                R(round.NibbleCount <= expectMax, $"{cfg.Mode} exceeded max nibbles: {round.NibbleCount} > {expectMax}");
                if (round.NibbleCount == 0) zeros++;
                if (round.NibbleCount > maxSeen) maxSeen = round.NibbleCount;
                double waited = 0;
                while (round.State == Phase.Waiting && waited < 130)
                {
                    round.Tick(0.05, false);
                    waited += 0.05;
                }
                R(round.State == Phase.Bite, $"{cfg.Mode} should reach Bite");
                R(waited >= prof.WaitMin - 0.1 && waited <= prof.WaitMax + 0.1,
                    $"{cfg.Mode} wait out of range: {waited:F2} not in [{prof.WaitMin}, {prof.WaitMax}]");
            }
            R(zeros > 0, $"{cfg.Mode} must allow 0-nibble direct bite");
            if (cfg.Mode == FishingMode.Story) R(maxSeen == 1, "Story mode should allow 1 nibble");
            if (cfg.Mode == FishingMode.Easy) R(maxSeen >= 2 && maxSeen <= 5, $"Easy max nibbles expected 2..5, got {maxSeen}");
            if (cfg.Mode == FishingMode.Hard) R(maxSeen >= 4 && maxSeen <= 12, $"Hard max nibbles expected 4..12, got {maxSeen}");
            if (cfg.Mode == FishingMode.Nightmare) R(maxSeen >= 6, $"Nightmare expected unbounded nibbles, maxSeen={maxSeen}");
        }

        // Pressing during a nibble fails with FailureReason.Nibble.
        bool nibbleTested = false;
        for (int seed = 1; seed < 50 && !nibbleTested; seed++)
        {
            var r = new FishingRound();
            r.Cast(content, lake, bamboo, mandarinPool, new Random(seed), false, Landing.Mid, null, true, 0.5, new FishingModeConfig(FishingMode.Hard));
            if (r.NibbleCount == 0) continue;
            for (int step = 0; step < 600 && r.State == Phase.Waiting; step++)
            {
                r.Tick(0.05, false);
                if (r.TestingBait)
                {
                    r.Press();
                    R(r.State == Phase.Escaped && r.Failure == FailureReason.Nibble, "Pressing during nibble must escape with Nibble");
                    nibbleTested = true;
                    break;
                }
            }
        }
        R(nibbleTested, "Failed to encounter nibble for press test");

        // 3. Unhook factor monotonicity and threshold判定.
        var sailBands = BandResolver.Resolve(Scene.From(content.SiteAt("coast")), bamboo, sailfish, sailfish.Max);
        R(UnhookMath.TensionFactor(50, sailBands) == 0, "Green zone tension factor must be 0");
        R(UnhookMath.TensionFactor(sailBands.A + 1, sailBands) > UnhookMath.TensionFactor(sailBands.D - 1, sailBands), "Left yellow higher risk than right yellow");
        R(UnhookMath.TensionFactor(sailBands.A - 5, sailBands) > UnhookMath.TensionFactor(sailBands.A + 1, sailBands), "Red zone higher risk than yellow");
        R(UnhookMath.SpeciesFactor(sailfish) > UnhookMath.SpeciesFactor(mandarin) &&
          UnhookMath.SpeciesFactor(mandarin) > UnhookMath.SpeciesFactor(minnow), "Species factor ordering");
        R(UnhookMath.SpeciesFactor(minnow, FishingMode.Nightmare) == 1.875 &&
          UnhookMath.SpeciesFactor(minnow, FishingMode.Nightmare) == UnhookMath.SpeciesFactor(minnow) * 2.5,
          "Nightmare lifts ordinary fish pressure");
        R(UnhookMath.SpeciesFactor(sailfish, FishingMode.Nightmare) > UnhookMath.SpeciesFactor(sailfish) * 1.4,
          "Nightmare scales high-rank fish too");
        R(NightmareDifficulty.StaminaScale(nightP, minnow) == 2.6 && NightmareDifficulty.BandScale(nightP, minnow) == 0.58m &&
          NightmareDifficulty.StaminaScale(nightP, sailfish) == 1.0 && NightmareDifficulty.BandScale(nightP, sailfish) == 1.0m &&
          NightmareDifficulty.StaminaScale(hardP, minnow) == 1.0 && NightmareDifficulty.BandScale(hardP, minnow) == 1m,
          "Nightmare ordinary-fish stamina/band modifiers");
        var hardBand = BandResolver.Resolve(Scene.From(content.SiteAt("lake")), bamboo, minnow, minnow.Min, hardP);
        var nightBand = BandResolver.Resolve(Scene.From(content.SiteAt("lake")), bamboo, minnow, minnow.Min, nightP);
        R(nightBand.C - nightBand.B < hardBand.C - hardBand.B && nightBand.B > hardBand.B && nightBand.C < hardBand.C,
          "Nightmare narrows common fish bands");
        R(NightmareDifficulty.BehaviorPeriodScale(nightP, minnow) == 0.85 &&
          NightmareDifficulty.BehaviorPeriodScale(nightP, sailfish) == 1.0 &&
          NightmareDifficulty.BehaviorPeriodScale(hardP, minnow) == 1.0 &&
          Near(NightmareDifficulty.BehaviorPull(nightP, minnow, 5, 0.4, 1), 12.0) &&
          NightmareDifficulty.BehaviorPull(nightP, minnow, 5, 0.4, -1) == 0 &&
          Near(NightmareDifficulty.BehaviorPull(nightP, sailfish, 5, 0.4, 1), 7.0) &&
          Near(NightmareDifficulty.BehaviorPull(hardP, minnow, 5, 0.4, -1), 3.0),
          "Nightmare strengthens ordinary sprint/release swings without overloading kings");
        R(UnhookMath.WeightFactor(sailfish, sailfish.Max) > UnhookMath.WeightFactor(sailfish, sailfish.Min), "Heavier fish higher weight factor");
        R(UnhookMath.RodFactor(bamboo) > UnhookMath.RodFactor(seaRod), "Better rod lowers rod factor");

        // Story mode: UnhookProgress remains 0 even on shallow hook and outside green zone.
        var sailPool = BaitResolver.Filter([sailfish], shrimp, coast);
        FishingRound StartFight(FishingMode mode, RodDef rod, double reactionWaitRatio, int seed = 7)
        {
            var round = new FishingRound();
            round.Cast(content, coast, rod, sailPool, new Random(seed), false, Landing.Mid, null, true, 0.5, new FishingModeConfig(mode));
            while (round.State == Phase.Waiting) round.Tick(0.05, false);
            R(round.State == Phase.Bite, "Expected Bite");
            double delay = sailfish.Reaction * reactionWaitRatio;
            if (delay > 0) round.Tick(delay, false);
            round.Press();
            R(round.State == Phase.Fighting, "Expected Fighting");
            return round;
        }

        var tensionStory = StartFight(FishingMode.Story, seaRod, 0.15);
        var tensionHard = StartFight(FishingMode.Hard, seaRod, 0.15);
        var tensionNight = StartFight(FishingMode.Nightmare, seaRod, 0.15);
        tensionStory.Tick(0.1, true);
        tensionHard.Tick(0.1, true);
        tensionNight.Tick(0.1, true);
        R(tensionStory.Tension < tensionHard.Tension && tensionHard.Tension < tensionNight.Tension,
            $"Bar speed scales tension rate: {tensionStory.Tension:F2}/{tensionHard.Tension:F2}/{tensionNight.Tension:F2}");

        var storyShallow = StartFight(FishingMode.Story, bamboo, 0.85);
        R(storyShallow.Hook == HookQuality.Shallow && storyShallow.UnhookProgress == 0, "Story shallow hook keeps 0 unhook");
        storyShallow.Tick(0.4, false);
        R(storyShallow.UnhookProgress == 0, "Story mode never accumulates unhook progress");

        var nightPerfect = StartFight(FishingMode.Nightmare, seaRod, 0.15);
        R(nightPerfect.Hook == HookQuality.Perfect && nightPerfect.UnhookProgress == 0, "Perfect hook quality");
        var nightShallow = StartFight(FishingMode.Nightmare, seaRod, 0.85);
        R(nightShallow.Hook == HookQuality.Shallow && nightShallow.UnhookProgress == 40, "Nightmare shallow hook starts at 40");

        // Nightmare + bamboo + deliberate sloppy control (hovering near left yellow/red without hitting <10 slack for 1.5s) triggers Unhooked.
        var sloppy = StartFight(FishingMode.Nightmare, bamboo, 0.85);
        for (int i = 0; i < 600 && sloppy.State == Phase.Fighting; i++)
            sloppy.Tick(0.02, sloppy.Tension < 22);
        R(sloppy.State == Phase.Escaped && sloppy.Failure == FailureReason.Unhooked,
            $"Expected Unhooked on sloppy Nightmare king fight, got {sloppy.State}/{sloppy.Failure} (unhook={sloppy.UnhookProgress:F1})");

        // 4. Hard/Nightmare reward multipliers & Auto-fishing mode gating.
        var testRoot = VPet_Simulator.Windows.Interface.ExtensionValue.Root;
        VPet_Simulator.Windows.Interface.ExtensionValue.Current = testRoot.CreateSubdirectory("mode_tests");
        var store = new ContentStore();
        ModStorage.Save(new Journal
        {
            Experience = 0,
            Rods = [new(ContentSnapshot.Bamboo, 100)],
            AutoDeviceDurability = 100,
            BaitUses = new() { [ContentSnapshot.Bread] = 100 }
        });
        var pet = new PetStatus(new object(), "");
        double clock = 0;
        var session = new FishingSession(store, () => pet, new Random(11), () => clock, () => true);

        session.ConfigureMode(new FishingModeConfig(FishingMode.Story));
        R(session.AllowsAutoFishing && session.Available, "Story allows auto fishing");
        session.ConfigureMode(new FishingModeConfig(FishingMode.Easy));
        R(session.AllowsAutoFishing && session.Available, "Easy allows auto fishing");
        session.ConfigureMode(new FishingModeConfig(FishingMode.Hard));
        R(!session.AllowsAutoFishing && !session.Available, "Hard disallows auto fishing");
        session.Start(ContentSnapshot.Bread, 15, false);
        R(!session.Running, "Hard mode must refuse auto Start");
        session.ConfigureMode(new FishingModeConfig(FishingMode.Nightmare));
        R(!session.AllowsAutoFishing && !session.Available, "Nightmare disallows auto fishing");
        session.ConfigureMode(new FishingModeConfig(FishingMode.Custom, 5, 10, 0));
        R(session.AllowsAutoFishing && session.Available, "Custom allows auto fishing");
        var unlockJournal = new Journal();
        R(!StoryEngine.AutoFishingUnlocked(unlockJournal), "Auto fishing locked before chapters");
        unlockJournal.Story = new StoryState();
        unlockJournal.Story.CompletedChapters.Add(StoryCatalog.Ch1Id);
        unlockJournal.Story.CompletedChapters.Add(StoryCatalog.Ch2Id);
        R(!StoryEngine.AutoFishingUnlocked(unlockJournal), "Auto fishing still locked after two chapters");
        unlockJournal.Story.CompletedChapters.Add(StoryCatalog.Ch3Id);
        R(StoryEngine.AutoFishingUnlocked(unlockJournal), "Auto fishing unlocks after three chapters");
        var lockedSession = new FishingSession(store, () => pet, new Random(11), () => clock, () => false);
        lockedSession.ConfigureMode(new FishingModeConfig(FishingMode.Story));
        R(!lockedSession.AllowsAutoFishing && !lockedSession.Available && lockedSession.AutoFishingUnlocked == false,
            "Non-fixture save needs three chapters for auto fishing");
        lockedSession.Start(ContentSnapshot.Bread, 15, false);
        R(!lockedSession.Running, "Locked auto fishing refuses start");

        // Site-scoped mode unlocks: each site keeps Story until all chapters for that site are complete.
        var blankGate = new Journal();
        R(!StoryEngine.SiteModesUnlocked(blankGate, "lake", false) &&
          !StoryEngine.SiteModesUnlocked(blankGate, "creek", false) &&
          !StoryEngine.SiteModesUnlocked(blankGate, "coast", false) &&
          StoryEngine.SiteModesUnlocked(blankGate, "extension.pond:pond", false),
          "Site mode gates start locked; sites without story remain open");
        var storyGate = new Journal { Story = new StoryState() };
        storyGate.Story.CompletedChapters.Add(StoryCatalog.Ch1Id);
        R(StoryEngine.SiteModesUnlocked(storyGate, "lake", false) &&
          !StoryEngine.SiteModesUnlocked(storyGate, "creek", false) &&
          !StoryEngine.SiteModesUnlocked(storyGate, "coast", false),
          "Chapter 1 unlocks lake modes only");
        storyGate.Story.CompletedChapters.Add(StoryCatalog.Ch2Id);
        R(StoryEngine.SiteModesUnlocked(storyGate, "lake", false) &&
          StoryEngine.SiteModesUnlocked(storyGate, "creek", false) &&
          !StoryEngine.SiteModesUnlocked(storyGate, "coast", false),
          "Chapter 2 unlocks creek modes only");
        storyGate.Story.CompletedChapters.Add(StoryCatalog.Ch3Id);
        R(StoryEngine.SiteModesUnlocked(storyGate, "coast", false), "Chapter 3 unlocks coast modes");

        var gateRoot = testRoot.CreateSubdirectory("mode_gate");
        VPet_Simulator.Windows.Interface.ExtensionValue.Current = gateRoot;
        ModStorage.Save(new Journal
        {
            Experience = 410,
            Rods = [new(ContentSnapshot.Bamboo, 100)],
            AutoDeviceDurability = 100,
            BaitUses = new() { [ContentSnapshot.Bread] = 100 }
        });
        var gateStore = new ContentStore();
        var gateSession = new FishingSession(gateStore, () => pet, new Random(11), () => clock, () => false);
        gateSession.ConfigureMode(new FishingModeConfig(FishingMode.Nightmare));
        R(!gateSession.SiteModesUnlocked && gateSession.Mode == FishingMode.Story &&
          gateSession.ModeConfig.Profile.Mode == FishingMode.Story,
          "Locked lake falls back to Story before chapter 1");
        ModStorage.Update(j =>
        {
            j.Story ??= new StoryState();
            j.Story.CompletedChapters.Add(StoryCatalog.Ch1Id);
            return true;
        });
        var gateAfterLake = new FishingSession(gateStore, () => pet, new Random(11), () => clock, () => false);
        gateAfterLake.ConfigureMode(new FishingModeConfig(FishingMode.Nightmare));
        R(gateAfterLake.SiteModesUnlocked && gateAfterLake.Mode == FishingMode.Nightmare &&
          gateAfterLake.ModeConfig.Profile.Mode == FishingMode.Nightmare,
          "Completing chapter 1 unlocks lake Nightmare");
        gateAfterLake.SiteId = "creek";
        R(!gateAfterLake.SiteModesUnlocked && gateAfterLake.Mode == FishingMode.Story &&
          gateAfterLake.ModeConfig.Profile.Mode == FishingMode.Story,
          "Creek stays Story-only until its own story completes");
        gateAfterLake.SiteId = "lake";
        R(gateAfterLake.Mode == FishingMode.Nightmare, "Lake Nightmare restored when switching back");
        R(session.SiteModesUnlocked, "Test fixture bypasses site mode gates");

        // Switching running auto session from Easy to Custom keeps it, then Hard pauses with ModeDisallowed.
        session.ConfigureMode(new FishingModeConfig(FishingMode.Easy));
        session.Start(ContentSnapshot.Bread, 15, false);
        R(session.Running && session.Pause == PauseReason.None, "Easy mode starts auto fishing");
        session.ConfigureMode(new FishingModeConfig(FishingMode.Custom, 5, 10, 0));
        R(session.Running && session.Pause == PauseReason.None, "Switching to Custom keeps auto running");
        session.ConfigureMode(new FishingModeConfig(FishingMode.Hard));
        R(session.Pause == PauseReason.ModeDisallowed, "Switching to Hard pauses running auto session");
        session.Stop();

        // Settlement reward multipliers on Hard & Nightmare vs Story.
        var baseFish = content.Fish[5]; // Mandarin: PriceBase=45, XpBase=25
        int midG = (baseFish.Min + baseFish.Max) / 2;
        var fStory = session.Settlement.Commit(Guid.NewGuid(), baseFish, new Random(1), FishOrigin.Manual, midG, "lake", false, false, FishingMode.Story);
        int xpStory = session.Settlement.LastXp;
        var fHard = session.Settlement.Commit(Guid.NewGuid(), baseFish, new Random(1), FishOrigin.Manual, midG, "lake", false, false, FishingMode.Hard);
        int xpHard = session.Settlement.LastXp;
        var fNight = session.Settlement.Commit(Guid.NewGuid(), baseFish, new Random(1), FishOrigin.Manual, midG, "lake", false, false, FishingMode.Nightmare);
        int xpNight = session.Settlement.LastXp;
        R(xpStory == 20 && xpHard == 35 && xpNight == 44, $"Mode XP mismatch: {xpStory}/{xpHard}/{xpNight}");
        R(fHard.PriceAtCatch > fStory.PriceAtCatch && fNight.PriceAtCatch > fHard.PriceAtCatch,
            $"Mode price mismatch: {fStory.PriceAtCatch}/{fHard.PriceAtCatch}/{fNight.PriceAtCatch}");

        // 1.0.13 economy rules: level cap Lv15 / 4305 XP, catch-up XP x1.25, endgame coin decay 5%/level.
        VPet_Simulator.Windows.Interface.ExtensionValue.Current = testRoot.CreateSubdirectory("economy_rules");
        R(JournalRules.MaxLevel(content) == 15 && JournalRules.MaxExperience(content) == 4305 &&
          JournalRules.Level(4305, content) == 15 && JournalRules.Level(999999, content) == 15 &&
          JournalRules.IntoLevel(999999, content) == 0, "Level cap 15 and XP cap 4305");
        ModStorage.Save(new Journal
        {
            Experience = 155,
            Story = new StoryState { CompletedChapters = { StoryCatalog.Ch1Id } },
            Rods = [new(ContentSnapshot.Bamboo, 100)],
            AutoDeviceDurability = 100,
            BaitUses = new() { [ContentSnapshot.Bread] = 100 }
        });
        var ruleSvc = new SettlementService(() => new ContentStore().Current, () => false);
        var ruleFish = content.Fish[5];
        int ruleGrams = ruleFish.Min;
        var ruleCatch = ruleSvc.Commit(Guid.NewGuid(), ruleFish, new Random(1), FishOrigin.Manual, ruleGrams, "lake");
        R(ruleSvc.LastXp == 25 && ruleSvc.Journal.Experience == 180 &&
          ruleCatch.PriceAtCatch == Economy.Price(ruleFish, ruleGrams, ruleCatch.Shiny, FishOrigin.Manual, 0.80m, 1m),
            "Story cleared reward + lake catch-up XP x1.25 restores x1.0 XP and applies 0.80 coin");
        ModStorage.Save(new Journal
        {
            Experience = 4305,
            Story = new StoryState { CompletedChapters = { StoryCatalog.Ch1Id } },
            Rods = [new(ContentSnapshot.Bamboo, 100)],
            AutoDeviceDurability = 100,
            BaitUses = new() { [ContentSnapshot.Bread] = 100 }
        });
        var capSvc = new SettlementService(() => new ContentStore().Current, () => false);
        var capCatch = capSvc.Commit(Guid.NewGuid(), ruleFish, new Random(1), FishOrigin.Manual, ruleGrams, "lake");
        R(capSvc.LastXp == 0 && capSvc.Journal.Experience == 4305 &&
          capCatch.PriceAtCatch == Economy.Price(ruleFish, ruleGrams, capCatch.Shiny, FishOrigin.Manual, 0.80m, 0.75m),
            "Max level XP is discarded and Lv15 coin multiplier is 0.75x");

        VPet_Simulator.Windows.Interface.ExtensionValue.Current = testRoot;
        Console.WriteLine("PASS 0.7.3 modes, site-scoped mode unlock, wait ranges, decoupled nibbles, unhook math, hook linkage, bar speed, sprint/release force, reward multipliers, level cap, catch-up XP and endgame coin decay");
    }
}
