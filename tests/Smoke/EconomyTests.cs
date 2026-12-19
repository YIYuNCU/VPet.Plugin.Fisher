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
        R(Economy.Price(rare, large, false, FishOrigin.Manual) == 63 &&
            Economy.Price(rare, large, false, FishOrigin.Automatic) == 40 &&
            Economy.Price(rare, large, true, FishOrigin.Automatic) == 204 &&
            Economy.Price(rare, large, true, FishOrigin.Manual) == 315 &&
            Economy.Price(rare, large, false, FishOrigin.Legacy) == 0, "Sell price formula");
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
        R(JournalRules.IsSiteUnlocked(journal, "creek", false), "Persisted unlock survives without fixture");
        journal.Experience = lv10;
        R(JournalRules.IsSiteUnlocked(journal, "coast", true) && !JournalRules.IsSiteUnlocked(journal, "coast", false),
            "Coast dual gate");
        var sync = new Journal { Experience = 410 };
        R(!JournalRules.SyncUnlocks(sync, false) && sync.UnlockedSites.SequenceEqual(["lake"]), "No unlocks without chapter");
        sync.Experience = lv10;
        R(JournalRules.SyncUnlocks(sync, true) && sync.UnlockedSites.Contains("creek") && sync.UnlockedSites.Contains("coast"),
            "Fixture unlocks at level thresholds");
        R(!JournalRules.SyncUnlocks(sync, true), "Unlock sync idempotent");
        Console.WriteLine("PASS price/size formula, levels, dual unlock gates and fixture sync");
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
            s.Journal.AutoDeviceDurability == 1 && s.Journal.Experience == target.XpBase &&
            s.Journal.Pity == new PityState() && s.Journal.Transactions.Last().Kind == "auto_catch", "Auto success cost/progress");
        seq = s.Journal.Sequence;
        R(s.CompleteAuto(ra, target, ContentSnapshot.Bamboo, ContentSnapshot.Bread, new FixedRandom(), true, out var af2) &&
            af2.Id == ra && s.Journal.Sequence == seq && s.Journal.Experience == target.XpBase &&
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
        Console.WriteLine("PASS manual/auto phase accounting, idempotency, early retrieve, free bread, round preview and encounter weight");
    }

    static void Trades(DirectoryInfo root, ContentSnapshot content)
    {
        Fresh(root, "shop", out var folder);
        var stamp = new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.FromHours(8));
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
        R(repair.Ok && repair.Amount == 16 && s.Journal.Coins == 404 &&
            s.Journal.Rods.First(r => r.Id == ContentSnapshot.FiberRod).Durability == 160, "Repair formula example 16");
        R(!s.RepairRod(ContentSnapshot.FiberRod).Ok && s.Journal.Coins == 404, "Full rod repair rejected");
        var dev = s.RepairDevice();
        R(dev.Ok && dev.Amount == 60 && s.Journal.Coins == 344 && s.Journal.AutoDeviceDurability == 120, "Repair device quote");
        R(!s.RepairDevice().Ok && s.Journal.Coins == 344, "Full device repair rejected");
        ModStorage.Update(j => { j.Rods[0] = new(ContentSnapshot.Bamboo, 0); return true; });
        s.Reload();
        var free = s.RepairRod(ContentSnapshot.Bamboo);
        R(free.Ok && free.Amount == 0 && s.Journal.Coins == 344 && s.Journal.Rods[0].Durability == 60,
            "Free bamboo repair recovers from zero");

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

        // 0.6.0 revision 1 -> 0.7.0 revision 2 with independent exact backup.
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
        R(!opened.ReadOnly && opened.Journal.Revision == Journal.CurrentRevision &&
            opened.Journal.SaveId == saveId && opened.Journal.Sequence == 7 &&
            opened.Journal.Inventory.Count == 3 && opened.Journal.Codex.Count == 3 &&
            opened.Journal.Coins == 0 && opened.Journal.Experience == 0 &&
            opened.Journal.UnlockedSites.SequenceEqual(["lake"]) &&
            opened.Journal.Rods.Single() == new RodState(ContentSnapshot.Bamboo, 60) &&
            opened.Journal.AutoDeviceDurability == null &&
            opened.Journal.BaitUses[ContentSnapshot.Bread] == 30 &&
            opened.Journal.Pity == new PityState() && opened.Journal.Transactions.Count == 0, "Rev1 -> Rev2 migration");
        R(File.ReadAllBytes(Path.Combine(folder, "journal.v2r1.backup.json")).SequenceEqual(originalBytes),
            "Exact rev1 backup");
        var migratedLegacy = opened.Journal.Inventory.First(f => f.Id == legacy);
        var migratedManual = opened.Journal.Inventory.First(f => f.Id == manual);
        var migratedAuto = opened.Journal.Inventory.First(f => f.Id == auto);
        R(migratedLegacy.PriceAtCatch == 0 && migratedLegacy.Origin == FishOrigin.Legacy, "Rev1 Legacy unsellable");
        R(migratedManual.PriceAtCatch == Economy.Price(content.Fish.First(f => f.SaveId == "00"), 250, false, FishOrigin.Manual) &&
            migratedAuto.PriceAtCatch == Economy.Price(content.Fish.First(f => f.SaveId == "07"), 300, true, FishOrigin.Automatic),
            "Rev1 prices assigned");
        var again = ModStorage.Open(content);
        R(!again.ReadOnly && again.Report == null && again.Journal.Sequence == 7 && again.Journal.SaveId == saveId,
            "Rev2 reload does not migrate again");

        var corrupt = "{\"Version\":2,\"Revision\":2,\"Broken\":true}"u8.ToArray();
        File.WriteAllBytes(file, corrupt);
        opened = ModStorage.Open(content);
        R(opened.ReadOnly && opened.HasRevisionBackup, "Rev1 backup recovery available");
        opened = ModStorage.Recover("rev", content);
        R(!opened.ReadOnly && opened.Journal.Revision == Journal.CurrentRevision &&
            opened.Journal.Inventory.Select(f => f.Id).ToHashSet().SetEquals([legacy, manual, auto]) &&
            File.ReadAllBytes(Path.Combine(folder, "journal.v2r1.backup.json")).SequenceEqual(originalBytes),
            "Rev1 backup recovery re-migrates");
        R(Directory.GetFiles(folder, "journal.readonly.*.json").Any(p => File.ReadAllBytes(p).SequenceEqual(corrupt)),
            "Damaged rev2 copy preserved");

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
        Console.WriteLine("PASS fixture device ownership, Rev1->Rev2 migration, exact backup, conflict/failure and rev recovery");
    }

    public static void Run(ContentSnapshot content)
    {
        var previous = ExtensionValue.Current;
        var root = Directory.CreateTempSubdirectory("fisher-economy-");
        try
        {
            EconomyRules(content);
            PityRules(content);
            ManualAndAuto(root, content);
            Trades(root, content);
            FixtureAndMigration(root, content);
        }
        finally
        {
            ExtensionValue.Current = previous;
            root.Delete(true);
        }
    }
}
