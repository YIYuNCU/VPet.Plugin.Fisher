using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using VPet.Plugin.Fisher;
using VPet_Simulator.Windows.Interface;

internal static class EconomyTests
{
    sealed class FixedRandom : Random
    {
        public override int Next(int maxValue) => maxValue == 200 ? 1 : 0;
        public override int Next(int minValue, int maxValue) => minValue;
        public override double NextDouble() => .5;
    }

    static void R(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    static string Fresh(DirectoryInfo root, string name, out string folder)
    {
        var sub = root.CreateSubdirectory(name);
        ExtensionValue.Current = sub;
        folder = ExtensionValue.GetMODStorage("Fisher");
        return Path.Combine(folder, "journal.json");
    }

    static void Seed(string folder, Journal journal)
    {
        Directory.CreateDirectory(folder);
        ModStorage.Save(journal);
    }

    static void EconomyRules(ContentSnapshot content)
    {
        var rare = content.Fish.First(f => f.Rank == 2);
        int large = (int)Math.Round(rare.Min + (rare.Max - rare.Min) * .80);
        R((rare.Min + (rare.Max - rare.Min) * .80) >= rare.Min + (rare.Max - rare.Min) * .70, "Large test grams");
        R(Economy.SizeMultiplier(rare, rare.Min) == .7m && Economy.SizeMultiplier(rare, large) == 1.4m &&
            Economy.SizeMultiplier(rare, rare.Max) == 3m, "Size tiers");
        R(Economy.Price(rare, large, false, FishOrigin.Manual) == 50 &&
            Economy.Price(rare, large, false, FishOrigin.Automatic) == 25 &&
            Economy.Price(rare, large, true, FishOrigin.Automatic) == 126 &&
            Economy.Price(rare, large, true, FishOrigin.Manual) == 252 &&
            Economy.Price(rare, large, false, FishOrigin.Legacy) == 0, "Sell price formula");
        R(BuiltinRules.PriceBase.SequenceEqual(new[] { 8, 16, 36, 60, 80, 320 }), "Recalculated fish price table");
        R(JournalRules.Need(1) == 67 && JournalRules.Need(2) == 88 && JournalRules.Need(3) == 113 && JournalRules.Need(4) == 142,
            "Level thresholds");
        R(JournalRules.Level(0) == 1 && JournalRules.IntoLevel(66) == 66 && JournalRules.Level(67) == 2 &&
            JournalRules.IntoLevel(67) == 0 && JournalRules.Level(155) == 3 && JournalRules.Level(410) == 5,
            "Level progression");
        long lv10 = 0;
        for (int level = 1; level < 10; level++) lv10 += JournalRules.Need(level);
        var journal = new Journal { Experience = 155 };
        R(!JournalRules.IsSiteUnlocked(journal, "creek", true), "Creek level gate");
        journal.Experience = 410;
        R(JournalRules.IsSiteUnlocked(journal, "creek", true) && !JournalRules.IsSiteUnlocked(journal, "creek", false),
            "Creek requires both level and chapter fixture");
        R(!JournalRules.IsSiteUnlocked(journal, "coast", true), "Coast level gate");
        journal.UnlockedSites.Add("creek");
        R(!JournalRules.IsSiteUnlocked(journal, "creek", false), "Stale unlock cache cannot bypass chapter gate");
        journal.Story.CompletedChapters.Add(StoryCatalog.Ch1Id);
        R(JournalRules.IsSiteUnlocked(journal, "creek", false), "Completed chapter unlocks creek");
        journal.Experience = lv10;
        R(JournalRules.IsSiteUnlocked(journal, "coast", true) && !JournalRules.IsSiteUnlocked(journal, "coast", false),
            "Coast dual gate");
        var sync = new Journal { Experience = 410 };
        R(!JournalRules.SyncUnlocks(sync, false) && sync.UnlockedSites.SequenceEqual(["lake"]), "No unlocks without chapter");
        sync.Experience = lv10;
        R(JournalRules.SyncUnlocks(sync, true) && sync.UnlockedSites.Contains("creek") && sync.UnlockedSites.Contains("coast"),
            "Fixture unlocks at level thresholds");
        R(!JournalRules.SyncUnlocks(sync, true), "Unlock sync idempotent");
        var storySync = new Journal { Experience = lv10 };
        R(!JournalRules.SyncUnlocks(storySync, false, content) && storySync.UnlockedSites.SequenceEqual(["lake"]),
            "No external site unlock without completed chapters");
        storySync.Story.CompletedChapters.Add(StoryCatalog.Ch1Id);
        R(JournalRules.SyncUnlocks(storySync, false, content) && storySync.UnlockedSites.Contains("creek") &&
            !storySync.UnlockedSites.Contains("coast"), "Completed chapter 1 unlocks creek only");
        storySync.Story.CompletedChapters.Add(StoryCatalog.Ch2Id);
        R(JournalRules.SyncUnlocks(storySync, false, content) && storySync.UnlockedSites.Contains("coast"),
            "Completed chapter 2 unlocks coast");
        R(!JournalRules.SyncUnlocks(storySync, false, content), "Story unlock sync idempotent");
        var storyFallback = new Journal { Experience = lv10 };
        R(!JournalRules.SyncUnlocks(storyFallback, false) && !storyFallback.UnlockedSites.Contains("creek") &&
            !storyFallback.UnlockedSites.Contains("coast"), "No fallback unlock without completed chapters");
        storyFallback.Story.CompletedChapters.Add(StoryCatalog.Ch1Id);
        R(JournalRules.SyncUnlocks(storyFallback, false) && storyFallback.UnlockedSites.Contains("creek") &&
            !storyFallback.UnlockedSites.Contains("coast"), "Fallback chapter 1 unlock");
        storyFallback.Story.CompletedChapters.Add(StoryCatalog.Ch2Id);
        R(JournalRules.SyncUnlocks(storyFallback, false) && storyFallback.UnlockedSites.Contains("coast"),
            "Fallback chapter 2 unlock");
        var mapJ = new Journal();
        R(RodCost.Purchase(content.Rods[1]) == 200 && RodCost.Purchase(content.Rods[4]) == 6000 &&
            RodCost.Repair(content.Rods[1], 100) == 100 && RodCost.Repair(content.Rods[2], 41) == 41 &&
            RodCost.Repair(content.Rods[4], 360) == 360 && RodCost.Repair(content.Rods[0], 60) == 0,
            "Flat rod purchase and repair costs");
        R(RodCost.Unlocked(content.Rods[1], mapJ, false) && RodCost.Unlocked(content.Rods[2], mapJ, false) &&
            !RodCost.Unlocked(content.Rods[3], mapJ, false) && !RodCost.Unlocked(content.Rods[4], mapJ, false),
            "Initial rod unlock gates");
        mapJ.Experience = 410;
        mapJ.Story.CompletedChapters.Add(StoryCatalog.Ch1Id);
        R(RodCost.Unlocked(content.Rods[3], mapJ, false) && !RodCost.Unlocked(content.Rods[4], mapJ, false) &&
            RodCost.Purchase(content.Rods[3]) == 2500 && RodCost.Repair(content.Rods[3], 41) == 41,
            "Carbon rod unlocks with Lv.5 and chapter 1, still flat-priced");
        mapJ.Experience = lv10;
        mapJ.Story.CompletedChapters.Add(StoryCatalog.Ch2Id);
        R(RodCost.Unlocked(content.Rods[4], mapJ, false) &&
            RodCost.Purchase(content.Rods[1]) == 200 && RodCost.Purchase(content.Rods[4]) == 6000 &&
            RodCost.Repair(content.Rods[1], 100) == 100 && RodCost.Repair(content.Rods[4], 360) == 360,
            "Sea rod unlocks with Lv.10 and chapter 2; costs do not scale with unlocked maps");
        R(RodCost.AllowedAtSite(ContentSnapshot.Bamboo, "lake") &&
            !RodCost.AllowedAtSite(ContentSnapshot.Bamboo, "creek") &&
            !RodCost.AllowedAtSite(ContentSnapshot.Bamboo, "coast") &&
            RodCost.AllowedAtSite(ContentSnapshot.WoodRod, "coast"),
            "Bamboo rod is lake-only");
        Console.WriteLine("PASS price/size, levels, dual unlock gates (fixture and chapter story), flat rod costs and unlock gates");
    }

    static void PityRules(ContentSnapshot content)
    {
        var water = new Waters("lake", ContentSnapshot.Bread, 2, true, false) { Hour = 12 };
        var pool = BaitResolver.Resolve(content, water);
        var rng = new Random(123);
        int rareBase = 0, rareDouble = 0, n = 30000;
        for (int i = 0; i < n; i++)
        {
            if (pool.Choose(rng, new PityState(), true).Fish.Rank >= 2) rareBase++;
            if (pool.Choose(rng, new PityState(Rare: 10), true).Fish.Rank >= 2) rareDouble++;
        }
        R(rareBase / (double)n is > .18 and < .22, "Base rarity distribution");
        R(rareDouble / (double)n is > .31 and < .35, "Rare pity doubles weight");
        var nectar = new Waters("lake", ContentSnapshot.Nectar, 2, true, false) { Hour = 6 };
        var nectarPool = BaitResolver.Resolve(content, nectar);
        R(nectarPool.Matches.Any(m => m.Fish.Rank == 5), "Boss candidate window");
        R(nectarPool.Choose(rng, new PityState(Boss: 300), true).Fish.Rank == 5, "Boss pity guarantee");
        R(nectarPool.Choose(rng, new PityState(Legendary: 100), true).Fish.Rank >= 4, "Legendary pity guarantee");
        R(nectarPool.Choose(rng, new PityState(Epic: 30), true).Fish.Rank >= 3, "Epic pity guarantee");
        R(pool.Choose(rng, new PityState(Epic: 30), true).Fish.Rank >= 3, "Epic pity without king candidate");
        var autoPool = BaitResolver.Resolve(content, nectar, automatic: true);
        R(!autoPool.Matches.Any(m => m.Fish.Rank == 5), "Automatic never offers kings");
        Console.WriteLine("PASS pity priority, double rare weight and automatic king exclusion");
    }

    static void ManualAndAuto(DirectoryInfo root, ContentSnapshot content)
    {
        Fresh(root, "manual", out var folder);
        Seed(folder, new Journal
        {
            Rods = [new(ContentSnapshot.Bamboo, 60)],
            AutoDeviceDurability = 120,
            BaitUses = new() { [ContentSnapshot.Bread] = 2 }
        });
        var s = new SettlementService(() => content, () => false);
        var w2 = content.Fish.First(f => f.SaveId == "03");
        R(w2.Wear == 2 && w2.XpBase == 10, "Wear2 fixture");
        var r1 = Guid.NewGuid();
        R(s.BeginManualRound(r1, ContentSnapshot.Bamboo, ContentSnapshot.Bread, false), "Manual cast starts");
        R(s.Journal.BaitUses[ContentSnapshot.Bread] == 1 && s.Journal.Rods[0].Durability == 59 &&
            s.Journal.ActiveRound?.RoundId == r1 && s.Journal.ActiveRound.WearApplied == 1, "Manual cast cost");
        long seq = s.Journal.Sequence;
        R(s.BeginManualRound(r1, ContentSnapshot.Bamboo, ContentSnapshot.Bread, false) && s.Journal.Sequence == seq,
            "Duplicate cast is idempotent");
        R(s.OnManualBite(r1, w2), "Manual bite");
        R(s.Journal.Rods[0].Durability == 58 && s.Journal.ActiveRound.PityApplied &&
            s.Journal.ActiveRound.WearApplied == 2 && s.Journal.Pity == new PityState(1, 1, 1, 0), "Bite wear and pity");
        seq = s.Journal.Sequence;
        R(s.OnManualBite(r1, w2) && s.Journal.Sequence == seq && s.Journal.Rods[0].Durability == 58,
            "Duplicate bite is idempotent");
        R(s.OnManualBroken(r1, w2), "Manual break");
        R(s.Journal.Rods[0].Durability == 57 && s.Journal.ActiveRound.BrokenApplied, "Break adds capped wear");
        seq = s.Journal.Sequence;
        R(s.OnManualBroken(r1, w2) && s.Journal.Sequence == seq && s.Journal.Rods[0].Durability == 57,
            "Duplicate break is idempotent");
        var fish = s.Commit(r1, w2, new FixedRandom(), FishOrigin.Manual);
        R(fish != null && fish.Origin == FishOrigin.Manual && fish.Grams == w2.Min &&
            fish.PriceAtCatch == Economy.Price(w2, w2.Min, false, FishOrigin.Manual) &&
            fish.Locked && s.LastRecord, "Manual catch commit");
        R(s.Journal.Experience == 10 && s.Journal.Inventory.Count == 1 && s.Journal.Codex.Single().Count == 1 &&
            s.Journal.ActiveRound == null && s.Journal.Pity == new PityState(1, 1, 1, 0), "Manual catch progress");
        seq = s.Journal.Sequence;
        var duplicate = s.Commit(r1, w2, new FixedRandom(), FishOrigin.Manual);
        R(duplicate.Id == r1 && s.Journal.Sequence == seq && s.Journal.Experience == 10 && s.Journal.Inventory.Count == 1,
            "Duplicate catch idempotent");

        // Valid water entry followed by early retrieve keeps costs and skips formal encounter/pity.
        var r2 = Guid.NewGuid();
        R(s.BeginManualRound(r2, ContentSnapshot.Bamboo, ContentSnapshot.Bread, false), "Second cast");
        R(s.ClaimBread().Ok == false, "Cannot claim bread while round active");
        s.ClearActiveRound();
        R(s.Journal.BaitUses[ContentSnapshot.Bread] == 0 && s.Journal.Rods[0].Durability == 56 &&
            s.Journal.ActiveRound == null && s.Journal.Pity == new PityState(1, 1, 1, 0), "Early retrieve costs");
        var claim = s.ClaimBread();
        R(claim.Ok && claim.Amount == 30 && s.Journal.BaitUses[ContentSnapshot.Bread] == 30, "Free bread refill");
        seq = s.Journal.Sequence;
        R(!s.ClaimBread().Ok && s.Journal.Sequence == seq && s.Journal.BaitUses[ContentSnapshot.Bread] == 30,
            "No duplicate bread refill");

        // Auto attempt: success and failure each consume one bait, device wear and fish wear.
        Fresh(root, "auto", out folder);
        Seed(folder, new Journal
        {
            Rods = [new(ContentSnapshot.Bamboo, 60)],
            AutoDeviceDurability = 2,
            BaitUses = new() { [ContentSnapshot.Bread] = 5 }
        });
        s = new SettlementService(() => content, () => false);
        var target = content.Fish.First(f => f.SaveId == "03");
        var ra = Guid.NewGuid();
        R(s.CompleteAuto(ra, target, ContentSnapshot.Bamboo, ContentSnapshot.Bread, new FixedRandom(), true, out var af), "Auto success");
        R(af != null && af.Origin == FishOrigin.Automatic && af.Id == ra &&
            af.PriceAtCatch == Economy.Price(target, af.Grams, af.Shiny, FishOrigin.Automatic) &&
            s.Journal.BaitUses[ContentSnapshot.Bread] == 4 && s.Journal.Rods[0].Durability == 58 &&
            s.Journal.AutoDeviceDurability == 1 && s.Journal.Experience == 3 &&
            s.Journal.Pity == new PityState() && s.Journal.Transactions.Last().Kind == "auto_catch", "Auto success cost/progress");
        seq = s.Journal.Sequence;
        R(s.CompleteAuto(ra, target, ContentSnapshot.Bamboo, ContentSnapshot.Bread, new FixedRandom(), true, out var af2) &&
            af2.Id == ra && s.Journal.Sequence == seq && s.Journal.Experience == 3 &&
            s.Journal.BaitUses[ContentSnapshot.Bread] == 4 && s.Journal.Rods[0].Durability == 58 &&
            s.Journal.AutoDeviceDurability == 1 && s.Journal.Inventory.Count == 1, "Duplicate auto attempt idempotent");
        var rb = Guid.NewGuid();
        R(s.CompleteAuto(rb, target, ContentSnapshot.Bamboo, ContentSnapshot.Bread, new FixedRandom(), false, out var missed) &&
            missed == null && s.Journal.BaitUses[ContentSnapshot.Bread] == 3 && s.Journal.Rods[0].Durability == 56 &&
            s.Journal.AutoDeviceDurability == 0 && s.Journal.Inventory.Count == 1 && s.Journal.Pity == new PityState() &&
            s.Journal.Transactions.Last().Kind == "auto_miss", "Auto failure still costs resources");
        seq = s.Journal.Sequence;
        R(!s.CompleteAuto(Guid.NewGuid(), target, ContentSnapshot.Bamboo, ContentSnapshot.Bread, new FixedRandom(), true, out _) &&
            s.Journal.Sequence == seq && s.Journal.BaitUses[ContentSnapshot.Bread] == 3 &&
            s.Journal.Rods[0].Durability == 56 && s.Journal.AutoDeviceDurability == 0, "Broken device blocks auto without extra cost");

        // Auto round preview range uses rod D and existing device/bait limits.
        Fresh(root, "preview", out folder);
        Seed(folder, new Journal { Rods = [new(ContentSnapshot.Bamboo, 10)], AutoDeviceDurability = 7, BaitUses = new() { [ContentSnapshot.Bread] = 20 } });
        var store = new ContentStore();
        var pet = new PetStatus(new object(), "");
        var session = new FishingSession(store, () => pet, new FixedRandom(), () => 0, () => false);
        R(session.AutoRoundsPreview(ContentSnapshot.Bamboo, ContentSnapshot.Bread) == (4, 7), "Auto preview D range");
        Fresh(root, "preview2", out folder);
        Seed(folder, new Journal { Rods = [new(ContentSnapshot.Bamboo, 60)], AutoDeviceDurability = 120, BaitUses = new() { [ContentSnapshot.Bread] = 30 } });
        store = new ContentStore();
        session = new FishingSession(store, () => pet, new FixedRandom(), () => 0, () => false);
        R(session.AutoRoundsPreview(ContentSnapshot.Bamboo, ContentSnapshot.Bread) == (20, 30), "Auto preview combines device/bait");
        // Encounter weight is the same weight committed for manual and automatic catches.
        Fresh(root, "weight-commit", out folder);
        Seed(folder, new Journal
        {
            Rods = [new(ContentSnapshot.Bamboo, 60)],
            AutoDeviceDurability = 10,
            BaitUses = new() { [ContentSnapshot.Bread] = 10 }
        });
        var weighted = content.Fish.First(f => f.SaveId == "03");
        int chosenGrams = weighted.Min + (weighted.Max - weighted.Min) / 3;
        s = new SettlementService(() => content, () => false);
        var wm = s.Commit(Guid.NewGuid(), weighted, new FixedRandom(), FishOrigin.Manual, chosenGrams);
        R(wm != null && wm.Grams == chosenGrams && wm.PriceAtCatch == Economy.Price(weighted, chosenGrams, false, FishOrigin.Manual),
            "Manual commit keeps encounter weight");
        var wa = s.CompleteAuto(Guid.NewGuid(), weighted, ContentSnapshot.Bamboo, ContentSnapshot.Bread,
            new FixedRandom(), true, out var weightedAuto, chosenGrams);
        R(wa && weightedAuto != null && weightedAuto.Grams == chosenGrams &&
            weightedAuto.PriceAtCatch == Economy.Price(weighted, chosenGrams, false, FishOrigin.Automatic),
            "Automatic commit keeps encounter weight");

        // Bread refill opens below 15 remaining instead of only at zero.
        Fresh(root, "bread-threshold", out folder);
        Seed(folder, new Journal { BaitUses = new() { [ContentSnapshot.Bread] = ContentSnapshot.BreadRefillThreshold } });
        var breadSvc = new SettlementService(() => content, () => false);
        long breadSeq = breadSvc.Journal.Sequence;
        R(!breadSvc.ClaimBread().Ok && breadSvc.Journal.Sequence == breadSeq &&
            breadSvc.Journal.BaitUses[ContentSnapshot.Bread] == ContentSnapshot.BreadRefillThreshold,
            "Bread refill stays locked at 15");
        ModStorage.Update(j => { j.BaitUses[ContentSnapshot.Bread] = ContentSnapshot.BreadRefillThreshold - 1; return true; });
        breadSvc.Reload();
        var breadClaim = breadSvc.ClaimBread();
        R(breadClaim.Ok && breadClaim.Amount == 30 && breadSvc.Journal.BaitUses[ContentSnapshot.Bread] == 30,
            "Bread refill opens below 15");

        // Custom mode catches stay in the bag but do not unlock codex/story progress.
        Fresh(root, "custom-sandbox", out folder);
        Seed(folder, new Journal
        {
            Rods = [new(ContentSnapshot.Bamboo, 60)],
            AutoDeviceDurability = 120,
            BaitUses = new() { [ContentSnapshot.Bread] = 30 }
        });
        var customSvc = new SettlementService(() => content, () => false);
        var customDef = content.Fish.First(f => f.SaveId == "03");
        var customRound = Guid.NewGuid();
        R(customSvc.BeginManualRound(customRound, ContentSnapshot.Bamboo, ContentSnapshot.Bread, false) &&
            customSvc.OnManualBite(customRound, customDef, "lake", FishingMode.Custom) &&
            customSvc.Journal.Codex.Count == 0 && customSvc.Journal.Story.SiteProgress.Count == 0,
            "Custom bite does not record encounter");
        customSvc.ClearActiveRound();
        var customId = Guid.NewGuid();
        var customFish = customSvc.Commit(customId, customDef, new FixedRandom(), FishOrigin.Manual, null, "lake",
            null, false, FishingMode.Custom);
        R(customFish != null && customFish.Origin == FishOrigin.Custom && customSvc.Journal.Inventory.Count == 1 &&
            customSvc.Journal.Codex.Count == 0 && customSvc.Journal.Story.SiteProgress.Count == 0 &&
            customSvc.Journal.Story.CompletedChapters.Count == 0, "Custom catch skips story and codex");
        var customReloaded = ModStorage.Load(content);
        R(customReloaded.Inventory.Single().Origin == FishOrigin.Custom && customReloaded.Codex.Count == 0,
            "Custom fish persists without codex entry");
        var customSale = customSvc.Sell([customId], out var customSaleTotal);
        R(!customSale.Ok && customSale.Error == "自定义渔获不能出售，只能捐赠" && customSaleTotal == 0 &&
            customSvc.Journal.Inventory.Count == 1 && customSvc.Journal.Coins == 0 &&
            customSvc.Journal.Story.SiteProgress.Count == 0 && customSvc.Journal.Story.CompletedChapters.Count == 0,
            "Custom fish cannot be sold");
        R(customSvc.SetLocked(customId, true), "Lock custom fish");
        var lockedDonate = customSvc.Donate([customId]);
        R(!lockedDonate.Ok && lockedDonate.Error == "锁定的鱼不能捐赠" &&
            customSvc.Journal.Inventory.Count == 1, "Locked custom fish cannot be donated");
        R(customSvc.SetLocked(customId, false), "Unlock custom fish");
        var customDonate = customSvc.Donate([customId]);
        R(customDonate.Ok && customDonate.Amount == 1 && customSvc.Journal.Coins == 0 &&
            customSvc.Journal.Inventory.Count == 0 && customSvc.Journal.Story.SiteProgress.Count == 0 &&
            customSvc.Journal.Story.CompletedChapters.Count == 0 &&
            customSvc.Journal.Transactions.Any(t => t.Kind == "donate" && t.Coins == 0 && t.Experience == 0),
            "Donating custom fish grants no coins, XP or progress");
        var emptyDonate = customSvc.Donate([]);
        R(!emptyDonate.Ok && emptyDonate.Error == "没有可捐赠的鱼", "Donate rejects empty selection");
        var customAutoRound = Guid.NewGuid();
        R(customSvc.CompleteAuto(customAutoRound, customDef, ContentSnapshot.Bamboo, ContentSnapshot.Bread,
              new FixedRandom(), true, out var customAuto, 1500, "lake", false, FishingMode.Custom) &&
            customAuto is { Origin: FishOrigin.Custom, Grams: 1500 } &&
            customSvc.Journal.Codex.Count == 0 && customSvc.Journal.Story.SiteProgress.Count == 0,
            "Custom auto catch skips story and codex");
        Fresh(root, "custom-donate-origin", out folder);
        Seed(folder, new Journal { Rods = [new(ContentSnapshot.Bamboo, 60)], BaitUses = new() { [ContentSnapshot.Bread] = 30 } });
        var donateOriginSvc = new SettlementService(() => content, () => false);
        var manualFish = donateOriginSvc.Commit(Guid.NewGuid(), customDef, new FixedRandom(), FishOrigin.Manual, null,
            "lake", null, false, FishingMode.Story);
        var wrongDonate = donateOriginSvc.Donate([manualFish.Id]);
        R(!wrongDonate.Ok && wrongDonate.Error == "只能捐赠自定义渔获" &&
            donateOriginSvc.Journal.Inventory.Any(f => f.Id == manualFish.Id), "Only custom fish can be donated");

        // Rod stress: bamboo rod takes extra durability loss on a heavy creek fish.
        Fresh(root, "rod-stress", out folder);
        Seed(folder, new Journal
        {
            Rods = [new(ContentSnapshot.Bamboo, 60)],
            BaitUses = new() { [ContentSnapshot.Bread] = 30 }
        });
        var stressSvc = new SettlementService(() => content, () => false);
        var stressRound = Guid.NewGuid();
        var creekHeavy = content.Fish.First(f => f.SaveId == "17");
        R(stressSvc.BeginManualRound(stressRound, ContentSnapshot.Bamboo, ContentSnapshot.Bread, false) &&
            stressSvc.OnManualBite(stressRound, creekHeavy, "creek", FishingMode.Story, creekHeavy.Max),
            "Rod stress bite");
        R(stressSvc.Journal.Rods[0].Durability == 56,
            $"Bamboo should take extra stress wear, durability={stressSvc.Journal.Rods[0].Durability}");

        // Nightmare bare hook: unlimited bait, boss outside conditions, one-time rich rewards.
        Fresh(root, "barehook-reward", out folder);
        Seed(folder, new Journal
        {
            Rods = [new(ContentSnapshot.SeaRod, 360)],
            BaitUses = new()
        });
        var bareSvc = new SettlementService(() => content, () => false);
        var bareRejectedRound = Guid.NewGuid();
        R(!bareSvc.BeginManualRound(bareRejectedRound, ContentSnapshot.SeaRod, ContentSnapshot.BareHook, false) &&
            bareSvc.Journal.Rods[0].Durability == 360 && !bareSvc.Journal.BaitUses.ContainsKey(ContentSnapshot.BareHook) &&
            !bareSvc.Journal.Transactions.Any(), "Bare hook cast is rejected outside Nightmare without side effects");
        R(!bareSvc.CompleteAuto(Guid.NewGuid(), content.Fish.First(f => f.SaveId == "10"), ContentSnapshot.SeaRod,
            ContentSnapshot.BareHook, new FixedRandom(), false, out _, siteId: "creek", mode: FishingMode.Story),
            "Bare hook auto catch is rejected outside Nightmare");
        var bareNormalRound = Guid.NewGuid();
        var bareNormal = content.Fish.First(f => f.SaveId == "10");
        R(bareSvc.BeginManualRound(bareNormalRound, ContentSnapshot.SeaRod, ContentSnapshot.BareHook, false, FishingMode.Nightmare) &&
            !bareSvc.Journal.BaitUses.ContainsKey(ContentSnapshot.BareHook),
            "Bare hook cast consumes no bait stock");
        R(bareSvc.OnManualBite(bareNormalRound, bareNormal, "creek", FishingMode.Nightmare, bareNormal.Max) &&
            bareSvc.Commit(bareNormalRound, bareNormal, new FixedRandom(), FishOrigin.Manual, bareNormal.Max,
                "creek", null, false, FishingMode.Nightmare) is { } bareNormalCatch &&
            bareSvc.Journal.Coins == 600 && bareSvc.Journal.BaitUses[ContentSnapshot.Nectar] == 50 &&
            bareSvc.Journal.Story.Collectibles.Contains(StoryEngine.BareHookOrdinaryCollectible) &&
            bareSvc.Journal.Story.PendingNotices.Any(n => n.Id == StoryEngine.BareHookOrdinaryCollectible),
            "Bare hook ordinary fish reward");
        var bareBossRound = Guid.NewGuid();
        var bareBoss = content.Fish.First(f => f.SaveId == "09");
        R(bareSvc.BeginManualRound(bareBossRound, ContentSnapshot.SeaRod, ContentSnapshot.BareHook, false, FishingMode.Nightmare) &&
            bareSvc.OnManualBite(bareBossRound, bareBoss, "lake", FishingMode.Nightmare, bareBoss.Max) &&
            bareSvc.Commit(bareBossRound, bareBoss, new FixedRandom(), FishOrigin.Manual, bareBoss.Max,
                "lake", null, false, FishingMode.Nightmare) is { } bareBossCatch &&
            bareSvc.Journal.Coins == 3600 && bareSvc.Journal.BaitUses[ContentSnapshot.Nectar] == 200 &&
            bareSvc.Journal.Story.Collectibles.Contains(StoryEngine.BareHookBossCollectible),
            "Bare hook boss reward");
        var bareRepeatRound = Guid.NewGuid();
        R(bareSvc.BeginManualRound(bareRepeatRound, ContentSnapshot.SeaRod, ContentSnapshot.BareHook, false, FishingMode.Nightmare) &&
            bareSvc.OnManualBite(bareRepeatRound, bareNormal, "creek", FishingMode.Nightmare, bareNormal.Max) &&
            bareSvc.Commit(bareRepeatRound, bareNormal, new FixedRandom(), FishOrigin.Manual, bareNormal.Max,
                "creek", null, false, FishingMode.Nightmare) != null &&
            bareSvc.Journal.Coins == 3600 && bareSvc.Journal.Story.Collectibles.Count(c => c == StoryEngine.BareHookOrdinaryCollectible) == 1,
            "Bare hook reward is one-time per tier");
        Console.WriteLine("PASS manual/auto phase accounting, idempotency, early retrieve, free bread, round preview and encounter weight");
    }

    static void Trades(DirectoryInfo root, ContentSnapshot content)
    {
        Fresh(root, "shop", out var folder);
        var stamp = new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.FromHours(8));
        long lv10 = 0;
        for (int level = 1; level < 10; level++) lv10 += JournalRules.Need(level);
        Seed(folder, new Journal
        {
            Coins = 1000,
            Rods = [new(ContentSnapshot.Bamboo, 60), new(ContentSnapshot.FiberRod, 119)],
            AutoDeviceDurability = 60,
            BaitUses = new() { [ContentSnapshot.Bread] = 30 }
        });
        var s = new SettlementService(() => content, () => false);
        var buy = s.BuyRod(ContentSnapshot.WoodRod);
        R(buy.Ok && buy.Amount == 200 && s.Journal.Coins == 800 && s.Journal.Rods.Any(r => r.Id == ContentSnapshot.WoodRod && r.Durability == 100),
            "Buy rod");
        R(!s.BuyRod(ContentSnapshot.WoodRod).Ok && s.Journal.Coins == 800, "Duplicate rod purchase rejected");
        R(!s.BuyRod(ContentSnapshot.CarbonRod).Ok && s.Journal.Coins == 800, "Insufficient coins rejected");
        var nb = s.BuyBait(ContentSnapshot.Nectar);
        R(nb.Ok && nb.Amount == 150 && s.Journal.Coins == 650 && s.Journal.BaitUses[ContentSnapshot.Nectar] == 10,
            "Buy bait adds portion uses");
        R(s.BuyBait(ContentSnapshot.Nectar).Ok && s.Journal.BaitUses[ContentSnapshot.Nectar] == 20 && s.Journal.Coins == 500,
            "Bait stock merges");
        R(s.BuyBait(ContentSnapshot.Corn).Ok && s.Journal.BaitUses[ContentSnapshot.Corn] == 20 && s.Journal.Coins == 420,
            "Buy another bait");
        R(!s.BuyBait(ContentSnapshot.Bread).Ok && !s.BuyBait("missing").Ok && s.Journal.Coins == 420, "Invalid bait purchase rejected");
        var repair = s.RepairRod(ContentSnapshot.FiberRod);
        R(repair.Ok && repair.Amount == 41 && s.Journal.Coins == 379 &&
            s.Journal.Rods.First(r => r.Id == ContentSnapshot.FiberRod).Durability == 160, "Repair formula example 41");
        R(!s.RepairRod(ContentSnapshot.FiberRod).Ok && s.Journal.Coins == 379, "Full rod repair rejected");
        var dev = s.RepairDevice();
        R(dev.Ok && dev.Amount == 60 && s.Journal.Coins == 319 && s.Journal.AutoDeviceDurability == 120, "Repair device quote");
        R(!s.RepairDevice().Ok && s.Journal.Coins == 319, "Full device repair rejected");
        ModStorage.Update(j => { j.Rods[0] = new(ContentSnapshot.Bamboo, 0); return true; });
        s.Reload();
        var free = s.RepairRod(ContentSnapshot.Bamboo);
        R(free.Ok && free.Amount == 0 && s.Journal.Coins == 319 && s.Journal.Rods[0].Durability == 60,
            "Free bamboo repair recovers from zero");

        Fresh(root, "rod-unlock", out folder);
        Seed(folder, new Journal { Coins = 10000, Experience = 410 });
        var gate = new SettlementService(() => content, () => false);
        R(!gate.BuyRod(ContentSnapshot.CarbonRod).Ok && gate.Journal.Coins == 10000 &&
            gate.Journal.Rods.Count == 1, "Locked rod rejected before chapter");
        ModStorage.Update(j => { j.Story.CompletedChapters.Add(StoryCatalog.Ch1Id); return true; });
        gate.Reload();
        var carbon = gate.BuyRod(ContentSnapshot.CarbonRod);
        R(carbon.Ok && carbon.Amount == 2500 && gate.Journal.Coins == 7500, "Carbon rod buy after Lv.5 and chapter 1");
        R(!gate.BuyRod(ContentSnapshot.SeaRod).Ok && gate.Journal.Coins == 7500, "Sea rod locked before chapter 2");
        ModStorage.Update(j =>
        {
            j.Experience = lv10;
            j.Story.CompletedChapters.Add(StoryCatalog.Ch2Id);
            return true;
        });
        gate.Reload();
        var sea = gate.BuyRod(ContentSnapshot.SeaRod);
        var wood = gate.BuyRod(ContentSnapshot.WoodRod);
        R(sea.Ok && sea.Amount == 6000 && wood.Ok && wood.Amount == 200 && gate.Journal.Coins == 1300 &&
            gate.Journal.Rods.Count == 4, "Sea rod flat price after all sites unlocked");

        Fresh(root, "sell", out folder);
        var legacyId = Guid.NewGuid(); var lockedId = Guid.NewGuid();
        var commonId = Guid.NewGuid(); var autoId = Guid.NewGuid();
        Seed(folder, new Journal
        {
            Inventory =
            [
                new(legacyId, "00", 500, stamp, false, FishOrigin.Legacy, FishLocation.FishBag, false, 0),
                new(lockedId, "00", 200, stamp, true, FishOrigin.Manual, FishLocation.FishBag, true, 12),
                new(commonId, "00", 120, stamp, false, FishOrigin.Manual, FishLocation.FishBag, false, 8),
                new(autoId, "00", 100, stamp, false, FishOrigin.Automatic, FishLocation.FishBag, false, 5)
            ],
            Codex = [new CodexEntry("00", 4, 500, stamp, 1)]
        });
        s = new SettlementService(() => content, () => false);
        R(!s.Sell([legacyId], out _).Ok && s.Journal.Coins == 0, "Legacy fish cannot be sold");
        R(!s.Sell([lockedId], out _).Ok && s.Journal.Coins == 0, "Locked fish cannot be sold");
        R(!s.Sell([commonId, lockedId], out _).Ok && s.Journal.Inventory.Count == 4, "Mixed invalid order rejected atomically");
        var sold = s.Sell([commonId, autoId], out var total);
        R(sold.Ok && total == 13 && s.Journal.Coins == 13 && s.Journal.Inventory.Count == 2 &&
            s.Journal.Inventory.All(f => f.Id == legacyId || f.Id == lockedId), "Sell common and automatic fish");
        R(s.Journal.Codex.Single() is { Count: 4, MaxGrams: 500, ShinyCount: 1 }, "Sale preserves codex history");
        R(!s.Sell([commonId, autoId], out _).Ok && s.Journal.Coins == 13, "Duplicate sale rejected");
        R(s.SetLocked(lockedId, false) && s.Sell([lockedId], out var final) is { Ok: true } && final == 12 &&
            s.Journal.Coins == 25, "Unlocked fish sells only on an explicit new request");
        Console.WriteLine("PASS shops, bait stock, repairs, free recovery, atomic sale, Legacy/locked rejection and codex history");
    }

    static void FixtureAndMigration(DirectoryInfo root, ContentSnapshot content)
    {
        Fresh(root, "fixture-on", out var folder);
        var on = new SettlementService(() => content, () => true);
        R(on.Journal.AutoDeviceDurability == ContentSnapshot.AutoDeviceMax && on.Journal.Sequence == 1 &&
            on.Journal.Rods.Single() == new RodState(ContentSnapshot.Bamboo, 60) &&
            on.Journal.BaitUses[ContentSnapshot.Bread] == 30, "Fixture grants device exactly once");
        var seq = on.Journal.Sequence;
        on.Reload();
        R(on.Journal.AutoDeviceDurability == ContentSnapshot.AutoDeviceMax && on.Journal.Sequence == seq, "Fixture device not regranted");
        Fresh(root, "fixture-off", out folder);
        var off = new SettlementService(() => content, () => false);
        R(off.Journal.AutoDeviceDurability == null, "Fixture off leaves device unowned");
        ModStorage.Update(j => { j.AutoDeviceDurability = 0; return true; });
        off.Reload();
        R(off.Journal.AutoDeviceDurability == 0, "Zero durability is distinct from unowned");

        // 0.6.0 revision 1 -> current revision 3 with independent exact backup.
        Fresh(root, "rev1", out folder);
        var file = Path.Combine(folder, "journal.json");
        var saveId = Guid.NewGuid();
        var stamp = new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.FromHours(8));
        var legacy = Guid.NewGuid(); var manual = Guid.NewGuid(); var auto = Guid.NewGuid();
        var oldJournal = new
        {
            Version = 2, Revision = 1, SaveId = saveId, Sequence = 7, UpdatedAt = stamp,
            Inventory = new object[]
            {
                new { Id = legacy, SpeciesId = "01", Grams = 500, CaughtAt = stamp, Shiny = false,
                    Origin = FishOrigin.Legacy, Location = FishLocation.FishBag, Locked = true },
                new { Id = manual, SpeciesId = "00", Grams = 250, CaughtAt = stamp, Shiny = false,
                    Origin = FishOrigin.Manual, Location = FishLocation.FishBag, Locked = true },
                new { Id = auto, SpeciesId = "07", Grams = 300, CaughtAt = stamp, Shiny = true,
                    Origin = FishOrigin.Automatic, Location = FishLocation.FishBag, Locked = true }
            },
            Codex = new[]
            {
                new CodexEntry("01", 1, 500, stamp, 0),
                new CodexEntry("00", 1, 250, stamp, 0),
                new CodexEntry("07", 1, 300, stamp, 1)
            }
        };
        var originalBytes = JsonSerializer.SerializeToUtf8Bytes(oldJournal,
            new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } });
        File.WriteAllBytes(file, originalBytes);
        var opened = ModStorage.Open(content);
        R(!opened.ReadOnly && opened.Journal.Revision == Journal.CurrentRevision && Journal.CurrentRevision == 5 &&
            opened.Journal.SaveId == saveId && opened.Journal.Sequence == 7 &&
            opened.Journal.Inventory.Count == 3 && opened.Journal.Codex.Count == 3 &&
            opened.Journal.Coins == 0 && opened.Journal.Experience == 0 &&
            opened.Journal.UnlockedSites.SequenceEqual(["lake"]) &&
            opened.Journal.Rods.Single() == new RodState(ContentSnapshot.Bamboo, 60) &&
            opened.Journal.AutoDeviceDurability == null &&
            opened.Journal.BaitUses[ContentSnapshot.Bread] == 30 &&
            opened.Journal.Pity == new PityState() && opened.Journal.Transactions.Count == 0 &&
            opened.Journal.Story is { CompletedChapters.Count: 0, SeenEvents.Count: 0, ClaimedRewards.Count: 0,
                Collectibles.Count: 0, SiteProgress.Count: 0, PendingNotices.Count: 0 },
            "Rev1 -> Rev5 migration");
        R(File.ReadAllBytes(Path.Combine(folder, "journal.v2r1.backup.json")).SequenceEqual(originalBytes),
            "Exact rev1 backup");
        R(!opened.HasRev2Backup, "No rev2 backup for rev1 migration");
        var migratedLegacy = opened.Journal.Inventory.First(f => f.Id == legacy);
        var migratedManual = opened.Journal.Inventory.First(f => f.Id == manual);
        var migratedAuto = opened.Journal.Inventory.First(f => f.Id == auto);
        R(migratedLegacy.CaughtSiteId == "" && migratedManual.CaughtSiteId == "" && migratedAuto.CaughtSiteId == "",
            "Rev1 fish have empty caught site");
        R(migratedLegacy.PriceAtCatch == 0 && migratedLegacy.Origin == FishOrigin.Legacy, "Rev1 Legacy unsellable");
        R(migratedManual.PriceAtCatch == Economy.Price(content.Fish.First(f => f.SaveId == "00"), 250, false, FishOrigin.Manual) &&
            migratedAuto.PriceAtCatch == Economy.Price(content.Fish.First(f => f.SaveId == "07"), 300, true, FishOrigin.Automatic),
            "Rev1 prices assigned");
        R(opened.Journal.Codex.All(c => c.Encountered && c.RecordAt == c.FirstCaughtAt) &&
            opened.Journal.Codex.Single(c => c.SpeciesId == "07") is { Count: 1, MaxGrams: 300, ShinyCount: 1 },
            "Rev1 codex encounter and record timestamp");
        var again = ModStorage.Open(content);
        R(!again.ReadOnly && again.Report == null && again.Journal.Sequence == 7 && again.Journal.SaveId == saveId,
            "Rev3 reload does not migrate again");

        var corrupt = "{\"Version\":2,\"Revision\":3,\"Broken\":true}"u8.ToArray();
        File.WriteAllBytes(file, corrupt);
        opened = ModStorage.Open(content);
        R(opened.ReadOnly && opened.Reason == JournalMessages.ParseFailed && opened.HasRevisionBackup,
            "Rev1 backup recovery available");
        opened = ModStorage.Recover("rev", content);
        R(!opened.ReadOnly && opened.Journal.Revision == Journal.CurrentRevision &&
            opened.Journal.Inventory.Select(f => f.Id).ToHashSet().SetEquals([legacy, manual, auto]) &&
            opened.Journal.Codex.All(c => c.Encountered && c.RecordAt == c.FirstCaughtAt) &&
            opened.Journal.Story is { CompletedChapters.Count: 0, SiteProgress.Count: 0, PendingNotices.Count: 0 } &&
            File.ReadAllBytes(Path.Combine(folder, "journal.v2r1.backup.json")).SequenceEqual(originalBytes),
            "Rev1 backup recovery re-migrates");
        R(Directory.GetFiles(folder, "journal.readonly.*.json").Any(p => File.ReadAllBytes(p).SequenceEqual(corrupt)),
            "Damaged rev3 copy preserved");

        // Backup conflict and backup failure stop migration read-only without touching the source.
        Fresh(root, "rev1-conflict", out folder);
        file = Path.Combine(folder, "journal.json");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(file, originalBytes);
        File.WriteAllBytes(Path.Combine(folder, "journal.v2r1.backup.json"), "other"u8.ToArray());
        opened = ModStorage.Open(content);
        R(opened.ReadOnly && opened.Reason == JournalMessages.BackupConflict &&
            File.ReadAllBytes(file).SequenceEqual(originalBytes), "Rev1 backup conflict read-only");
        Fresh(root, "rev1-backupfail", out folder);
        file = Path.Combine(folder, "journal.json");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(file, originalBytes);
        Directory.CreateDirectory(Path.Combine(folder, "journal.v2r1.backup.json"));
        opened = ModStorage.Open(content);
        R(opened.ReadOnly && opened.Reason == JournalMessages.RevisionBackupFailed &&
            File.ReadAllBytes(file).SequenceEqual(originalBytes), "Rev1 backup failure read-only");
        Console.WriteLine("PASS fixture device ownership, Rev1->Rev3 migration, exact backup, conflict/failure and rev recovery");
    }

    static StoryChapterDef FakeChapter(string id, string siteId = "lake", string[] prerequisites = null,
        StoryObjectiveDef[] objectives = null) =>
        new(id, siteId, "测试章节", "测试人", prerequisites ?? [],
            objectives ?? [new(id + ".objective", StoryObjectiveKind.SpeciesAtSite, siteId, 1, false, "测试目标")],
            new("reward:" + id + ".complete"), [], [], "", "", null, null);

    static void StoryCatalogRules(ContentSnapshot content)
    {
        void Throws(Action action, string message)
        {
            try { action(); }
            catch (InvalidDataException) { return; }
            throw new Exception(message);
        }

        StoryCatalog.Validate();
        StoryCatalog.Validate(null, new[] { "lake", "creek", "coast" });
        StoryCatalog.Validate(null, content.SiteIds);
        Throws(() => StoryCatalog.Validate(null, new[] { "lake", "creek" }), "Validate rejects missing site id");
        Throws(() => StoryCatalog.Validate(new[] { FakeChapter("a"), FakeChapter("a") }, new[] { "lake" }),
            "Duplicate chapter id rejected");
        Throws(() => StoryCatalog.Validate(new[] { FakeChapter("a", prerequisites: new[] { "missing" }) }, new[] { "lake" }),
            "Missing prerequisite chapter rejected");
        Throws(() => StoryCatalog.Validate(new[]
            {
                FakeChapter("a", prerequisites: new[] { "b" }),
                FakeChapter("b", prerequisites: new[] { "a" })
            }, new[] { "lake" }), "Circular prerequisite rejected");
        Throws(() => StoryCatalog.Validate(new[]
            {
                FakeChapter("a", objectives: new[]
                {
                    new StoryObjectiveDef("shared", StoryObjectiveKind.SpeciesAtSite, "lake", 1, false, "甲")
                }),
                FakeChapter("b", objectives: new[]
                {
                    new StoryObjectiveDef("shared", StoryObjectiveKind.SpeciesAtSite, "lake", 1, false, "乙")
                })
            }, new[] { "lake" }), "Duplicate objective id rejected");
        Throws(() => StoryCatalog.Validate(new[] { FakeChapter("a", objectives: []) }, new[] { "lake" }),
            "Empty objectives rejected");
        Throws(() => StoryCatalog.Validate(new[]
        {
            FakeChapter("a", objectives: new[]
            {
                new StoryObjectiveDef("bad", (StoryObjectiveKind)999, "lake", 1, false, "无效")
            })
        }, new[] { "lake" }), "Invalid objective kind rejected");
        Throws(() => StoryCatalog.Validate(new[]
        {
            FakeChapter("a", objectives: new[]
            {
                new StoryObjectiveDef("zero", StoryObjectiveKind.SpeciesAtSite, "lake", 0, false, "零")
            })
        }, new[] { "lake" }), "Non-positive objective count rejected");
        Throws(() => StoryCatalog.Validate(new[] { FakeChapter("a", siteId: "") }, null),
            "Empty chapter site rejected");
        Throws(() => StoryCatalog.Validate(new[]
        {
            FakeChapter("a", objectives: new[]
            {
                new StoryObjectiveDef("wrong-site", StoryObjectiveKind.SpeciesAtSite, "creek", 1, false, "错场")
            })
        }, new[] { "lake" }), "Objective site outside siteIds rejected");

        R(StoryCatalog.VolumeId == "vol1" && StoryCatalog.VolumeTitle == "远游渔记 · 第一卷：从樱岸到灯塔" &&
            StoryCatalog.PrologueEvent == "vol1.prologue" && StoryCatalog.EpilogueEvent == "vol1.epilogue" &&
            StoryCatalog.PrologueTitle == "旧渡口的失物箱" && StoryCatalog.EpilogueTitle == "旧船票的背面",
            "Story volume constants");
        R(StoryCatalog.PrologueLines.Length == 5 && StoryCatalog.EpilogueLines.Length == 3 &&
            StoryCatalog.PrologueLines.All(l => !string.IsNullOrWhiteSpace(l)) &&
            StoryCatalog.EpilogueLines.All(l => !string.IsNullOrWhiteSpace(l)), "Prologue/epilogue lines");
        R(StoryCatalog.AfterwordEvent == "vol1.afterword" &&
            !string.IsNullOrWhiteSpace(StoryCatalog.AfterwordTitle) &&
            StoryCatalog.AfterwordLines.Length >= 2 &&
            StoryCatalog.AfterwordLines.All(l => !string.IsNullOrWhiteSpace(l)),
            "Afterword constants and lines");
        R(StoryCatalog.Chapters.Length == 3 &&
            StoryCatalog.Chapters.Select(c => c.Id).SequenceEqual(["vol1.ch1", "vol1.ch2", "vol1.ch3"]) &&
            StoryCatalog.Chapters.Select(c => c.Title).SequenceEqual(["春樱初遇", "逆流寻枫", "潮汐彼岸"]) &&
            StoryCatalog.Chapters.Select(c => c.Npc).SequenceEqual(["阿澄", "小岚", "望叔"]) &&
            StoryCatalog.Chapters.Select(c => c.SiteId).SequenceEqual(["lake", "creek", "coast"]) &&
            StoryCatalog.Chapters[1].Prerequisites.SequenceEqual(["vol1.ch1"]) &&
            StoryCatalog.Chapters[2].Prerequisites.SequenceEqual(["vol1.ch2"]),
            "Three chapter headings and prerequisites");

        var ch1 = StoryCatalog.Chapter("vol1.ch1");
        R(ch1 != null && ch1.Prerequisites.Length == 0 &&
            ch1.Objectives.Select(o => o.Id).SequenceEqual(
                ["vol1.ch1.manual_first", "vol1.ch1.species_3", "vol1.ch1.first_sell_lake"]) &&
            ch1.Objectives[0] is { Kind: StoryObjectiveKind.ManualCatchAtSite, SiteId: "lake", Count: 1, ManualOnly: true,
                Text: "亲手钓获一条湖畔鱼" } &&
            ch1.Objectives[1] is { Kind: StoryObjectiveKind.SpeciesAtSite, SiteId: "lake", Count: 3, ManualOnly: false,
                Text: "在湖畔发现 3 种内置鱼" } &&
            ch1.Objectives[2] is { Kind: StoryObjectiveKind.SellFromSite, SiteId: "lake", Count: 1, ManualOnly: false,
                Text: "成功出售一条湖畔鱼" } &&
            ch1.Reward == new StoryRewardDef("reward:vol1.ch1.complete", 0, ContentSnapshot.Worm, 20, true, BagCapacity: 60) &&
            ch1.IntroEventId == "vol1.ch1.intro" && ch1.CompleteEventId == "vol1.ch1.complete" &&
            ch1.IntroLines.Length == 4 && ch1.CompleteLines.Length == 3 &&
            ch1.Clue == "阿澄说，清晨或黄昏的小雨里，给花蜜团沾一片樱瓣，若风里的湖调悄然转急、拔高又沉下轻鼓，春樱湖主或许就会顺声现身。" &&
            ch1.Review == "铃铛第一次响起时，我把自己的名字写在了船票背面。" &&
            ch1.KeepsakeId == "keepsake:lake_bottle" && ch1.PostcardId == "postcard:lake",
            "Chapter 1 objectives, reward, lines and keepsake");

        var ch2 = StoryCatalog.Chapter("vol1.ch2");
        R(ch2 != null &&
            ch2.Objectives.Select(o => o.Id).SequenceEqual(["vol1.ch2.species_5", "vol1.ch2.manual_rare_1"]) &&
            ch2.Objectives[0] is { Kind: StoryObjectiveKind.SpeciesAtSite, SiteId: "creek", Count: 5, ManualOnly: false,
                Text: "在溪谷发现 5 种内置鱼" } &&
            ch2.Objectives[1] is { Kind: StoryObjectiveKind.ManualRareAtSite, SiteId: "creek", Count: 1, ManualOnly: true,
                Text: "亲手钓获 1 条溪谷稀有及以上鱼" } &&
            ch2.Reward == new StoryRewardDef("reward:vol1.ch2.complete", 100, ContentSnapshot.Shrimp, 20, false,
                "collectible:creek_gauge_rubbing", BagCapacity: 100) &&
            ch2.IntroLines.Length == 4 && ch2.CompleteLines.Length == 3 &&
            ch2.Review == "水尺背后刻着和船票一样的灯塔。原来上一位记录员也走过这条路。" &&
            ch2.KeepsakeId == "keepsake:creek_diary" && ch2.PostcardId == "postcard:creek",
            "Chapter 2 objectives, reward, lines and keepsake");

        var ch3 = StoryCatalog.Chapter("vol1.ch3");
        R(ch3 != null &&
            ch3.Objectives.Select(o => o.Id).SequenceEqual(
                ["vol1.ch3.species_7", "vol1.ch3.catch_high_tide", "vol1.ch3.catch_low_tide"]) &&
            ch3.Objectives[0] is { Kind: StoryObjectiveKind.SpeciesAtSite, SiteId: "coast", Count: 7, ManualOnly: false,
                Text: "在海岸发现 7 种内置鱼" } &&
            ch3.Objectives[1] is { Kind: StoryObjectiveKind.TideCatchAtSite, SiteId: "coast", Count: 1, ManualOnly: false,
                Text: "涨潮时在海岸成功钓获 1 条鱼" } &&
            ch3.Objectives[2] is { Kind: StoryObjectiveKind.TideCatchAtSite, SiteId: "coast", Count: 1, ManualOnly: false,
                Text: "退潮时在海岸成功钓获 1 条鱼" } &&
            ch3.Reward == new StoryRewardDef("reward:vol1.ch3.complete", 200, null, 0, false,
                "collectible:route_map", "title:lighthouse_recorder", BagCapacity: 120) &&
            ch3.IntroLines.Length == 4 && ch3.CompleteLines.Length == 3 &&
            ch3.Review == "望叔递来一张没写目的地的船票。这回，我知道该把它夹在哪一页了。" &&
            ch3.KeepsakeId == "keepsake:coast_key" && ch3.PostcardId == "postcard:coast",
            "Chapter 3 objectives, reward, lines and keepsake");
        R(StoryCatalog.Chapter("missing") == null && StoryCatalog.ChapterForSite("lake") == ch1 &&
            StoryCatalog.ChapterForSite("creek") == ch2 && StoryCatalog.ChapterForSite("coast") == ch3 &&
            StoryCatalog.ChapterForSite("missing") == null, "Chapter lookup");

        R(StoryCatalog.FishGuides.Length == 30 &&
            StoryCatalog.FishGuides.Select(g => g.Id).SequenceEqual(
                Enumerable.Range(0, 30).Select(i => i.ToString("D2"))) &&
            StoryCatalog.FishGuides.All(g => !string.IsNullOrWhiteSpace(g.Clue) &&
                !string.IsNullOrWhiteSpace(g.Hint) && !string.IsNullOrWhiteSpace(g.Note)),
            "30 fish guide rows");
        R(StoryCatalog.FishGuide("00") is
            {
                Clue: "清晨的浅水表层常泛起细碎涟漪，似乎爱吃最普通的碎屑。",
                Hint: "短按找节拍即可稳住。",
                Note: "水面结群，清晨活跃，偏爱浅水与面包屑。"
            } && StoryCatalog.FishGuide("29").Clue.StartsWith("灯塔传闻："), "Fish guide content");
        R(StoryCatalog.FishGuide("99") == new StoryFishGuide("99", "尚未记录的鱼种。", "", ""),
            "Unknown fish guide fallback");

        R(StoryCatalog.NativeSpecies("lake").SequenceEqual(Enumerable.Range(0, 10).Select(i => i.ToString("D2"))) &&
            StoryCatalog.NativeSpecies("creek").SequenceEqual(Enumerable.Range(10, 10).Select(i => i.ToString("D2"))) &&
            StoryCatalog.NativeSpecies("coast").SequenceEqual(Enumerable.Range(20, 10).Select(i => i.ToString("D2"))) &&
            StoryCatalog.NativeSpecies("extension.pack:pond").Length == 0 &&
            StoryCatalog.NativeSpecies("lake").SequenceEqual(Species.All.Where(s => s.SiteId == "lake").Select(s => s.Id)) &&
            StoryCatalog.NativeSpecies("creek").SequenceEqual(Species.All.Where(s => s.SiteId == "creek").Select(s => s.Id)) &&
            StoryCatalog.NativeSpecies("coast").SequenceEqual(Species.All.Where(s => s.SiteId == "coast").Select(s => s.Id)),
            "Native species rosters match built-in catalog");

        R(StoryCatalog.Collectibles.Length == 14 &&
            StoryCatalog.Collectibles.Select(c => c.Id).Distinct().Count() == 14 &&
            StoryCatalog.Collectibles.All(c => !string.IsNullOrWhiteSpace(c.Kind) &&
                !string.IsNullOrWhiteSpace(c.Name) && !string.IsNullOrWhiteSpace(c.Description)) &&
            StoryCatalog.Collectible("collectible:creek_gauge_rubbing") is
                { Kind: "collectible", Name: "水尺拓印", Description: "记入日记，不占鱼篓、无耐久" } &&
            StoryCatalog.Collectible("collectible:route_map") is
                { Kind: "collectible", Name: "未描完的航线图", Description: "日记展开一张航线图，地图边缘仍有几条未描完的航线。" } &&
            StoryCatalog.Collectible("missing") == null && StoryCatalog.TitleAlongTheWay == "title:along_the_way" &&
            StoryCatalog.TitleMessenger == "title:ferry_messenger" &&
            StoryCatalog.TitleVolumeComplete == "title:vol1_complete" &&
            StoryCatalog.Collectible(StoryCatalog.TitleMessenger) is { Kind: "title", Name: "渡口传书人" } &&
            StoryCatalog.Collectible(StoryCatalog.TitleVolumeComplete) is
                { Kind: "title", Name: "远游执笔人" } &&
            StoryCatalog.GuardianIds.SequenceEqual(["09", "19", "29"]) &&
            StoryCatalog.GuardianSite("09") == "lake" && StoryCatalog.GuardianSite("19") == "creek" &&
            StoryCatalog.GuardianSite("29") == "coast" && StoryCatalog.GuardianSite("00") == "" &&
            StoryCatalog.GuardianRubbing("09") == "Endgame/king_09.png" &&
            StoryCatalog.GuardianRubbing("19") == "Endgame/king_19.png" &&
            StoryCatalog.GuardianRubbing("29") == "Endgame/king_29.png" &&
            StoryCatalog.GuardianRubbing("00") == null,
            "Collectibles and titles");
        R(StoryCatalog.KeepsakeForSite("lake") == "keepsake:lake_bottle" &&
            StoryCatalog.KeepsakeForSite("creek") == "keepsake:creek_diary" &&
            StoryCatalog.KeepsakeForSite("coast") == "keepsake:coast_key" &&
            StoryCatalog.KeepsakeForSite("missing") == null &&
            StoryCatalog.PostcardForSite("lake") == "postcard:lake" &&
            StoryCatalog.PostcardForSite("creek") == "postcard:creek" &&
            StoryCatalog.PostcardForSite("coast") == "postcard:coast" &&
            StoryCatalog.PostcardForSite("missing") == null, "Site keepsake and postcard mapping");
        R(StoryCatalog.Collectible("keepsake:lake_bottle") is
                { Kind: "keepsake", Name: "漂流瓶", Description: "收线时，一只塞着软木塞的玻璃漂流瓶顺着花瓣漂到了脚边。" } &&
            StoryCatalog.Collectible("keepsake:creek_diary") is
                { Kind: "keepsake", Name: "旧日记碎片", Description: "落叶被水流掀开一角，石缝里夹着半页浸过溪水的旧日记纸。" } &&
            StoryCatalog.Collectible("keepsake:coast_key") is
                { Kind: "keepsake", Name: "遗失的铜钥匙", Description: "退潮的礁石缝里卡着一枚沾满盐霜的黄铜钥匙。" } &&
            StoryCatalog.KeepsakeDiary("keepsake:lake_bottle").Contains("樱落时莫急着收线") &&
            StoryCatalog.KeepsakeDiary("keepsake:creek_diary").Contains("石下必有回水") &&
            StoryCatalog.KeepsakeDiary("keepsake:coast_key").Contains("潮会再涨") &&
            StoryCatalog.KeepsakeDiary("missing") == null, "Keepsake hints and diaries");
        Console.WriteLine("PASS story catalog chapters, objectives, rewards, 30 fish guides, collectibles and validation");
    }

    static void RevisionTwoMigration(DirectoryInfo root, ContentSnapshot content)
    {
        Fresh(root, "rev2", out var folder);
        var file = Path.Combine(folder, "journal.json");
        var backup = ModStorage.Rev2BackupPath(folder);
        var saveId = Guid.NewGuid();
        var stamp = new DateTimeOffset(2026, 12, 19, 10, 30, 0, TimeSpan.FromHours(8));
        var legacy = Guid.NewGuid();
        var manual = Guid.NewGuid();
        var auto = Guid.NewGuid();
        var txId = Guid.NewGuid();
        var oldJournal = new
        {
            Version = 2, Revision = 2, SaveId = saveId, Sequence = 11, UpdatedAt = stamp,
            Inventory = new object[]
            {
                new { Id = legacy, SpeciesId = "01", Grams = 500, CaughtAt = stamp, Shiny = false,
                    Origin = FishOrigin.Legacy, Location = FishLocation.FishBag, Locked = true, PriceAtCatch = 0L },
                new { Id = manual, SpeciesId = "00", Grams = 250, CaughtAt = stamp.AddMinutes(1), Shiny = false,
                    Origin = FishOrigin.Manual, Location = FishLocation.FishBag, Locked = false, PriceAtCatch = 8L },
                new { Id = auto, SpeciesId = "07", Grams = 300, CaughtAt = stamp.AddMinutes(2), Shiny = true,
                    Origin = FishOrigin.Automatic, Location = FishLocation.FishBag, Locked = true, PriceAtCatch = 450L }
            },
            Codex = new[]
            {
                new { SpeciesId = "01", Count = 1, MaxGrams = 500, FirstCaughtAt = stamp, ShinyCount = 0 },
                new { SpeciesId = "00", Count = 1, MaxGrams = 250, FirstCaughtAt = stamp.AddMinutes(1), ShinyCount = 0 },
                new { SpeciesId = "07", Count = 1, MaxGrams = 300, FirstCaughtAt = stamp.AddMinutes(2), ShinyCount = 1 }
            },
            Coins = 123L, Experience = 410L,
            UnlockedSites = new[] { "lake", "creek" },
            Rods = new[] { new RodState(ContentSnapshot.Bamboo, 58), new RodState(ContentSnapshot.WoodRod, 100) },
            AutoDeviceDurability = (int?)120,
            BaitUses = new Dictionary<string, int> { [ContentSnapshot.Bread] = 30, [ContentSnapshot.Worm] = 7 },
            Pity = new PityState(1, 2, 3, 4),
            ActiveRound = (RoundStage)null,
            Transactions = new[]
            {
                new TransactionRecord(txId, "catch", manual.ToString(), 8, 10, "00", stamp.AddMinutes(1))
            }
        };
        var originalBytes = JsonSerializer.SerializeToUtf8Bytes(oldJournal,
            new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } });
        File.WriteAllBytes(file, originalBytes);
        var opened = ModStorage.Open(content);
        R(!opened.ReadOnly && opened.Report == null && opened.Journal.Version == 2 &&
            opened.Journal.Revision == Journal.CurrentRevision && opened.Journal.Revision == 5 &&
            opened.Journal.Orders is { Orders.Count: 0, Stamps.Count: 0, Day: "" },
            "Rev2 -> Rev5 migration");
        R(opened.Journal.SaveId == saveId && opened.Journal.Sequence == 11 && opened.Journal.UpdatedAt == stamp &&
            opened.Journal.Coins == 123 && opened.Journal.Experience == 410 &&
            opened.Journal.UnlockedSites.SequenceEqual(["lake", "creek"]) &&
            opened.Journal.Rods.SequenceEqual([new RodState(ContentSnapshot.Bamboo, 58), new RodState(ContentSnapshot.WoodRod, 100)]) &&
            opened.Journal.AutoDeviceDurability == 120 &&
            opened.Journal.BaitUses.Count == 2 && opened.Journal.BaitUses[ContentSnapshot.Bread] == 30 &&
            opened.Journal.BaitUses[ContentSnapshot.Worm] == 7 &&
            opened.Journal.Pity == new PityState(1, 2, 3, 4) && opened.Journal.ActiveRound == null &&
            opened.Journal.Transactions.Single() == new TransactionRecord(txId, "catch", manual.ToString(), 8, 10, "00", stamp.AddMinutes(1)),
            "Rev2 fields preserved");
        R(!JournalRules.IsSiteUnlocked(opened.Journal, "creek", false, content),
            "Migrated legacy unlock cache cannot bypass chapter gate");
        var inventory = opened.Journal.Inventory.ToDictionary(f => f.Id);
        R(inventory.Count == 3 &&
            inventory[legacy] is { SpeciesId: "01", Grams: 500, PriceAtCatch: 0, Origin: FishOrigin.Legacy, CaughtSiteId: "" } &&
            inventory[manual] is { SpeciesId: "00", Grams: 250, PriceAtCatch: 8, Origin: FishOrigin.Manual, CaughtSiteId: "" } &&
            inventory[auto] is { SpeciesId: "07", Grams: 300, PriceAtCatch: 450, Shiny: true, Origin: FishOrigin.Automatic,
                CaughtSiteId: "" }, "Rev2 inventory preserves prices and clears caught site");
        R(opened.Journal.Codex.Count == 3 &&
            opened.Journal.Codex.All(c => c.Encountered && c.RecordAt == c.FirstCaughtAt) &&
            opened.Journal.Codex.Single(c => c.SpeciesId == "07") is { Count: 1, MaxGrams: 300, ShinyCount: 1 },
            "Rev2 codex encounter and record date");
        R(opened.Journal.Story is
            {
                CompletedChapters.Count: 0, SeenEvents.Count: 0, ClaimedRewards.Count: 0,
                Collectibles.Count: 0, SiteProgress.Count: 0, PendingNotices.Count: 0
            }, "Rev2 starts with empty story");
        R(opened.HasRev2Backup && File.ReadAllBytes(backup).SequenceEqual(originalBytes), "Exact rev2 backup");
        var migratedBytes = File.ReadAllBytes(file);
        using (var doc = JsonDocument.Parse(migratedBytes))
        {
            var rootEl = doc.RootElement;
            R(rootEl.GetProperty("Revision").GetInt32() == 5 && rootEl.TryGetProperty("Story", out var story) &&
                story.ValueKind == JsonValueKind.Object && rootEl.TryGetProperty("Orders", out var orders) &&
                orders.ValueKind == JsonValueKind.Object && rootEl.TryGetProperty("Multiplayer", out var multiplayer) &&
                multiplayer.ValueKind == JsonValueKind.Object, "Migrated rev5 root has Story, Orders and Multiplayer");
            R(rootEl.GetProperty("Inventory")[1].GetProperty("CaughtSiteId").GetString() == "" &&
                !rootEl.GetProperty("Inventory")[1].TryGetProperty("Encountered", out _),
                "Migrated fish has caught site");
            var codexEl = rootEl.GetProperty("Codex")[0];
            R(codexEl.GetProperty("Encountered").GetBoolean() &&
                codexEl.GetProperty("RecordAt").GetDateTimeOffset() == stamp,
                "Migrated codex has encounter and record date");
        }
        var again = ModStorage.Open(content);
        R(!again.ReadOnly && again.Report == null && again.Journal.SaveId == saveId && again.Journal.Sequence == 11 &&
            again.Journal.UpdatedAt == stamp && File.ReadAllBytes(file).SequenceEqual(migratedBytes) &&
            File.ReadAllBytes(backup).SequenceEqual(originalBytes), "Rev4 reload does not re-migrate");

        // Backup conflict and backup failure stop migration read-only without touching the source.
        Fresh(root, "rev2-conflict", out folder);
        file = Path.Combine(folder, "journal.json");
        backup = ModStorage.Rev2BackupPath(folder);
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(file, originalBytes);
        File.WriteAllBytes(backup, "other"u8.ToArray());
        opened = ModStorage.Open(content);
        R(opened.ReadOnly && opened.Reason == JournalMessages.BackupConflict && opened.HasRev2Backup &&
            File.ReadAllBytes(file).SequenceEqual(originalBytes) &&
            File.ReadAllBytes(backup).SequenceEqual("other"u8.ToArray()), "Rev2 backup conflict read-only");

        Fresh(root, "rev2-backupfail", out folder);
        file = Path.Combine(folder, "journal.json");
        backup = ModStorage.Rev2BackupPath(folder);
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(file, originalBytes);
        Directory.CreateDirectory(backup);
        opened = ModStorage.Open(content);
        R(opened.ReadOnly && opened.Reason == JournalMessages.RevisionBackupFailed &&
            File.ReadAllBytes(file).SequenceEqual(originalBytes), "Rev2 backup failure read-only");

        // Recover from the independent Rev2 backup re-migrates after damage.
        Fresh(root, "rev2-recover", out folder);
        file = Path.Combine(folder, "journal.json");
        backup = ModStorage.Rev2BackupPath(folder);
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(file, originalBytes);
        opened = ModStorage.Open(content);
        R(!opened.ReadOnly && File.ReadAllBytes(backup).SequenceEqual(originalBytes), "Rev2 baseline for recovery");
        var damaged = "{\"Version\":2,\"Revision\":3,\"Broken\":true}"u8.ToArray();
        File.WriteAllBytes(file, damaged);
        opened = ModStorage.Open(content);
        R(opened.ReadOnly && opened.Reason == JournalMessages.ParseFailed && opened.HasRev2Backup,
            "Rev2 backup recovery available");
        opened = ModStorage.Recover("rev2", content);
        R(!opened.ReadOnly && opened.Journal.Revision == Journal.CurrentRevision && opened.Journal.SaveId == saveId &&
            opened.Journal.Coins == 123 && opened.Journal.Experience == 410 &&
            opened.Journal.Inventory.Select(f => f.Id).ToHashSet().SetEquals([legacy, manual, auto]) &&
            opened.Journal.Inventory.All(f => f.CaughtSiteId == "") &&
            opened.Journal.Codex.All(c => c.Encountered && c.RecordAt == c.FirstCaughtAt) &&
            opened.Journal.Story is { CompletedChapters.Count: 0, SiteProgress.Count: 0, PendingNotices.Count: 0 } &&
            File.ReadAllBytes(backup).SequenceEqual(originalBytes), "Rev2 backup recovery re-migrates");
        R(Directory.GetFiles(folder, "journal.readonly.*.json").Any(p => File.ReadAllBytes(p).SequenceEqual(damaged)),
            "Damaged rev3 copy preserved after rev2 recovery");
        Console.WriteLine("PASS Rev2->Rev3 migration, field retention, story defaults, exact backup, conflict/failure and rev2 recovery");
    }

    public static void Run(ContentSnapshot content)
    {
        var previous = ExtensionValue.Current;
        var root = Directory.CreateTempSubdirectory("fisher-economy-");
        try
        {
            StoryCatalogRules(content);
            EconomyRules(content);
            PityRules(content);
            ManualAndAuto(root, content);
            Trades(root, content);
            FixtureAndMigration(root, content);
            RevisionTwoMigration(root, content);
        }
        finally
        {
            ExtensionValue.Current = previous;
            root.Delete(true);
        }
    }
}
