using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using VPet.Plugin.Fisher;
using VPet_Simulator.Windows.Interface;

internal static class UpgradeChainTests
{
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

    static byte[] JsonBytes(object value) =>
        JsonSerializer.SerializeToUtf8Bytes(value,
            new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } });

    static byte[] V1Bytes(params (Guid Id, string SpeciesId, int Grams, DateTimeOffset CaughtAt, bool Shiny)[] fish) =>
        JsonBytes(new
        {
            Version = 1,
            Catches = fish.Select(f => new { f.Id, f.SpeciesId, f.Grams, f.CaughtAt, f.Shiny }).ToArray()
        });

    static void V1(DirectoryInfo root, ContentSnapshot content)
    {
        var file = Fresh(root, "chain-v1", out var folder);
        var stamp = new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.FromHours(8));
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var original = V1Bytes((first, "00", 120, stamp, false), (second, "29", 4500, stamp.AddMinutes(1), true));
        File.WriteAllBytes(file, original);
        var opened = ModStorage.Open(content);
        R(!opened.ReadOnly && opened.Journal.Version == 2 && opened.Journal.Revision == Journal.CurrentRevision &&
            Journal.CurrentRevision == 5 && opened.Report is { Input: 2, Kept: 2, CodexSpecies: 2 },
            "v1 -> v2 Rev4 header and report");
        R(opened.Journal.Inventory.Count == 2 &&
            opened.Journal.Inventory.All(f => f.Origin == FishOrigin.Legacy && f.PriceAtCatch == 0 &&
                f.Location == FishLocation.FishBag && f.CaughtSiteId == "") &&
            opened.Journal.Inventory.Single(f => f.Id == second) is { SpeciesId: "29", Grams: 4500, Shiny: true, Locked: true },
            "v1 migration creates Legacy fish only");
        R(opened.Journal.Coins == 0 && opened.Journal.Experience == 0 &&
            opened.Journal.UnlockedSites.SequenceEqual(["lake"]) &&
            opened.Journal.Rods.Single() == new RodState(ContentSnapshot.Bamboo, 60) &&
            opened.Journal.BaitUses[ContentSnapshot.Bread] == 30 &&
            opened.Journal.Story is { CompletedChapters.Count: 0, SeenEvents.Count: 0, ClaimedRewards.Count: 0,
                Collectibles.Count: 0, SiteProgress.Count: 0, PendingNotices.Count: 0 } &&
            opened.Journal.Orders is { Day: "", Orders.Count: 0, Stamps.Count: 0 },
            "v1 migration default progress");
        R(File.ReadAllBytes(Path.Combine(folder, "journal.v1.backup.json")).SequenceEqual(original),
            "v1 exact backup");
        var again = ModStorage.Open(content);
        R(!again.ReadOnly && again.Report == null && again.Journal.SaveId == opened.Journal.SaveId &&
            again.Journal.Sequence == opened.Journal.Sequence, "v1 migrated file reloads without re-migration");
    }

    static void Rev1(DirectoryInfo root, ContentSnapshot content)
    {
        var file = Fresh(root, "chain-rev1", out var folder);
        var stamp = new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.FromHours(8));
        var saveId = Guid.NewGuid();
        var legacy = Guid.NewGuid();
        var manual = Guid.NewGuid();
        var auto = Guid.NewGuid();
        var original = JsonBytes(new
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
                new { SpeciesId = "01", Count = 1, MaxGrams = 500, FirstCaughtAt = stamp, ShinyCount = 0 },
                new { SpeciesId = "00", Count = 1, MaxGrams = 250, FirstCaughtAt = stamp, ShinyCount = 0 },
                new { SpeciesId = "07", Count = 1, MaxGrams = 300, FirstCaughtAt = stamp, ShinyCount = 1 }
            }
        });
        File.WriteAllBytes(file, original);
        var opened = ModStorage.Open(content);
        R(!opened.ReadOnly && opened.Journal.Version == 2 && opened.Journal.Revision == 5 &&
            opened.Journal.SaveId == saveId && opened.Journal.Sequence == 7 &&
            opened.Journal.Inventory.Count == 3 && opened.Journal.Codex.Count == 3,
            "Rev1 -> Rev5 header and inventory");
        var fish = opened.Journal.Inventory.ToDictionary(f => f.Id);
        R(fish[legacy] is { Origin: FishOrigin.Legacy, PriceAtCatch: 0, CaughtSiteId: "" } &&
            fish[manual] is { Origin: FishOrigin.Manual, Grams: 250, CaughtSiteId: "" } &&
            fish[auto] is { Origin: FishOrigin.Automatic, Grams: 300, Shiny: true, CaughtSiteId: "" } &&
            fish[manual].PriceAtCatch == Economy.Price(content.Fish.First(f => f.SaveId == "00"), 250, false, FishOrigin.Manual) &&
            fish[auto].PriceAtCatch == Economy.Price(content.Fish.First(f => f.SaveId == "07"), 300, true, FishOrigin.Automatic),
            "Rev1 origins and prices preserved");
        R(opened.Journal.Codex.All(c => c.Encountered && c.RecordAt == c.FirstCaughtAt) &&
            opened.Journal.Coins == 0 && opened.Journal.Experience == 0 &&
            opened.Journal.Rods.Single() == new RodState(ContentSnapshot.Bamboo, 60) &&
            opened.Journal.BaitUses[ContentSnapshot.Bread] == 30 &&
            opened.Journal.Story is { CompletedChapters.Count: 0, SiteProgress.Count: 0, PendingNotices.Count: 0 } &&
            opened.Journal.Orders is { Day: "", Orders.Count: 0, Stamps.Count: 0 },
            "Rev1 defaults and story/orders initialization");
        R(File.ReadAllBytes(Path.Combine(folder, "journal.v2r1.backup.json")).SequenceEqual(original),
            "Rev1 exact backup");
        R(!opened.HasRev2Backup && !opened.HasRev3Backup && !opened.HasRev4Backup && ModStorage.Open(content).Journal.Sequence == 7,
            "Rev1 reload does not re-migrate");
    }

    static void Rev2(DirectoryInfo root, ContentSnapshot content)
    {
        var file = Fresh(root, "chain-rev2", out var folder);
        var stamp = new DateTimeOffset(2026, 12, 19, 10, 30, 0, TimeSpan.FromHours(8));
        var saveId = Guid.NewGuid();
        var legacy = Guid.NewGuid();
        var manual = Guid.NewGuid();
        var auto = Guid.NewGuid();
        var txId = Guid.NewGuid();
        var original = JsonBytes(new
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
        });
        File.WriteAllBytes(file, original);
        var opened = ModStorage.Open(content);
        R(!opened.ReadOnly && opened.Journal.Version == 2 && opened.Journal.Revision == 5 &&
            opened.Journal.SaveId == saveId && opened.Journal.Sequence == 11 &&
            opened.Journal.UpdatedAt == stamp && opened.Journal.Coins == 123 &&
            opened.Journal.Experience == 410 &&
            opened.Journal.UnlockedSites.SequenceEqual(["lake", "creek"]) &&
            opened.Journal.Rods.SequenceEqual([new RodState(ContentSnapshot.Bamboo, 58), new RodState(ContentSnapshot.WoodRod, 100)]) &&
            opened.Journal.AutoDeviceDurability == 120 &&
            opened.Journal.BaitUses[ContentSnapshot.Bread] == 30 && opened.Journal.BaitUses[ContentSnapshot.Worm] == 7 &&
            opened.Journal.Pity == new PityState(1, 2, 3, 4) &&
            opened.Journal.Transactions.Single() ==
                new TransactionRecord(txId, "catch", manual.ToString(), 8, 10, "00", stamp.AddMinutes(1)),
            "Rev2 -> Rev5 fields preserved");
        var fish = opened.Journal.Inventory.ToDictionary(f => f.Id);
        R(fish[legacy] is { Origin: FishOrigin.Legacy, PriceAtCatch: 0, CaughtSiteId: "" } &&
            fish[manual] is { Origin: FishOrigin.Manual, Grams: 250, PriceAtCatch: 8, CaughtSiteId: "" } &&
            fish[auto] is { Origin: FishOrigin.Automatic, Grams: 300, Shiny: true, PriceAtCatch: 450, CaughtSiteId: "" },
            "Rev2 origins/prices preserved");
        R(opened.Journal.Codex.Count == 3 &&
            opened.Journal.Codex.All(c => c.Encountered && c.RecordAt == c.FirstCaughtAt) &&
            opened.Journal.Story is { CompletedChapters.Count: 0, SiteProgress.Count: 0, PendingNotices.Count: 0 } &&
            opened.Journal.Orders is { Day: "", Orders.Count: 0, Stamps.Count: 0 },
            "Rev2 story/orders defaults");
        R(File.ReadAllBytes(Path.Combine(folder, "journal.v2r2.backup.json")).SequenceEqual(original),
            "Rev2 exact backup");
        R(ModStorage.Open(content).Journal.Sequence == 11, "Rev2 reload does not re-migrate");
    }

    static void Rev3(DirectoryInfo root, ContentSnapshot content)
    {
        var file = Fresh(root, "chain-rev3", out var folder);
        var stamp = new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.FromHours(8));
        var legacy = Guid.NewGuid();
        var manual = Guid.NewGuid();
        var auto = Guid.NewGuid();
        var custom = Guid.NewGuid();
        var saveId = Guid.NewGuid();
        var story = new StoryState
        {
            CompletedChapters = [StoryCatalog.Ch1Id],
            SeenEvents = { StoryCatalog.PrologueEvent },
            ClaimedRewards = { "reward:vol1.ch1.complete" },
            Collectibles = { "title:along_the_way" },
            SiteProgress = { ["lake"] = new SiteProgress { ManualCatches = 3 } }
        };
        var original = JsonBytes(new
        {
            Version = 2, Revision = 3, SaveId = saveId, Sequence = 42, UpdatedAt = stamp,
            Inventory = new[]
            {
                new FishInstance(legacy, "00", 120, stamp, false, FishOrigin.Legacy, FishLocation.FishBag, true, 0, "lake"),
                new FishInstance(manual, "01", 240, stamp.AddMinutes(1), false, FishOrigin.Manual, FishLocation.FishBag, false, 16, "lake"),
                new FishInstance(auto, "07", 360, stamp.AddMinutes(2), true, FishOrigin.Automatic, FishLocation.FishBag, true, 40, "lake"),
                new FishInstance(custom, "10", 180, stamp.AddMinutes(3), false, FishOrigin.Custom, FishLocation.FishBag, false, 12, "creek")
            },
            Codex = new[]
            {
                new CodexEntry("00", 1, 120, stamp, 0, true, stamp),
                new CodexEntry("01", 1, 240, stamp.AddMinutes(1), 0, true, stamp.AddMinutes(1)),
                new CodexEntry("07", 1, 360, stamp.AddMinutes(2), 1, true, stamp.AddMinutes(2))
            },
            Coins = 777L, Experience = 155L,
            UnlockedSites = new[] { "lake", "creek" },
            Rods = new[] { new RodState(ContentSnapshot.Bamboo, 50), new RodState(ContentSnapshot.WoodRod, 88) },
            AutoDeviceDurability = (int?)90,
            BaitUses = new Dictionary<string, int> { [ContentSnapshot.Bread] = 12, [ContentSnapshot.Worm] = 8 },
            Pity = new PityState(4, 5, 6, 7),
            ActiveRound = (RoundStage)null,
            Transactions = Array.Empty<TransactionRecord>(),
            Story = story
        });
        File.WriteAllBytes(file, original);
        var opened = ModStorage.Open(content);
        R(!opened.ReadOnly && opened.Journal.Version == 2 && opened.Journal.Revision == 5 &&
            opened.Journal.SaveId == saveId && opened.Journal.Sequence == 42 &&
            opened.Journal.Coins == 777 && opened.Journal.Experience == 155,
            "Rev3 -> Rev5 header and progress");
        var fish = opened.Journal.Inventory.ToDictionary(f => f.Id);
        R(fish[legacy] == new FishInstance(legacy, "00", 120, stamp, false, FishOrigin.Legacy,
                FishLocation.FishBag, true, 0, "lake") &&
            fish[manual] == new FishInstance(manual, "01", 240, stamp.AddMinutes(1), false,
                FishOrigin.Manual, FishLocation.FishBag, false, 16, "lake") &&
            fish[auto] == new FishInstance(auto, "07", 360, stamp.AddMinutes(2), true,
                FishOrigin.Automatic, FishLocation.FishBag, true, 40, "lake") &&
            fish[custom] == new FishInstance(custom, "10", 180, stamp.AddMinutes(3), false,
                FishOrigin.Custom, FishLocation.FishBag, false, 12, "creek"),
            "Rev3 preserves all four Origins and every field");
        R(opened.Journal.Rods.SequenceEqual([new RodState(ContentSnapshot.Bamboo, 50), new RodState(ContentSnapshot.WoodRod, 88)]) &&
            opened.Journal.AutoDeviceDurability == 90 && opened.Journal.Pity == new PityState(4, 5, 6, 7) &&
            opened.Journal.Story.CompletedChapters.Contains(StoryCatalog.Ch1Id) &&
            opened.Journal.Story.SiteProgress["lake"].ManualCatches == 3 &&
            opened.Journal.Orders is { Day: "", Orders.Count: 0, Stamps.Count: 0 },
            "Rev3 story and empty orders preserved");
        R(File.ReadAllBytes(Path.Combine(folder, "journal.rev3.backup.json")).SequenceEqual(original),
            "Rev3 exact backup");
        R(ModStorage.Open(content).Journal.Inventory.Count == 4, "Rev3 reload does not re-migrate");
    }

    static void Rev4(DirectoryInfo root, ContentSnapshot content)
    {
        var file = Fresh(root, "chain-rev4", out var folder);
        var stamp = new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.FromHours(8));
        var day = "2026-12-23";
        var saveId = Guid.NewGuid();
        var legacy = Guid.NewGuid();
        var manual = Guid.NewGuid();
        var auto = Guid.NewGuid();
        var custom = Guid.NewGuid();
        var journal = new Journal
        {
            Version = 2,
            Revision = 4,
            SaveId = saveId,
            Sequence = 77,
            UpdatedAt = stamp,
            Inventory =
            [
                new FishInstance(legacy, "00", 120, stamp, false, FishOrigin.Legacy, FishLocation.FishBag, true, 0, "lake"),
                new FishInstance(manual, "01", 240, stamp.AddMinutes(1), false, FishOrigin.Manual, FishLocation.FishBag, false, 16, "lake"),
                new FishInstance(auto, "07", 360, stamp.AddMinutes(2), true, FishOrigin.Automatic, FishLocation.FishBag, true, 40, "lake"),
                new FishInstance(custom, "10", 180, stamp.AddMinutes(3), false, FishOrigin.Custom, FishLocation.FishBag, false, 12, "creek")
            ],
            Codex =
            [
                new CodexEntry("00", 1, 120, stamp, 0, true, stamp),
                new CodexEntry("01", 1, 240, stamp.AddMinutes(1), 0, true, stamp.AddMinutes(1)),
                new CodexEntry("07", 1, 360, stamp.AddMinutes(2), 1, true, stamp.AddMinutes(2)),
                new CodexEntry("10", 1, 180, stamp.AddMinutes(3), 0, true, stamp.AddMinutes(3))
            ],
            Coins = 888,
            Experience = 155,
            UnlockedSites = ["lake", "creek", "coast"],
            Rods = [new(ContentSnapshot.Bamboo, 50), new(ContentSnapshot.WoodRod, 88)],
            AutoDeviceDurability = 77,
            BaitUses = new() { [ContentSnapshot.Bread] = 9, [ContentSnapshot.Worm] = 6 },
            Pity = new PityState(4, 5, 6, 7),
            Transactions =
            [
                new TransactionRecord(Guid.NewGuid(), "catch", manual.ToString(), 8, 10, "01", stamp.AddMinutes(1))
            ],
            Story = new StoryState
            {
                CompletedChapters = [StoryCatalog.Ch1Id, StoryCatalog.EpilogueEvent],
                SeenEvents = { StoryCatalog.PrologueEvent, StoryCatalog.EpilogueEvent },
                ClaimedRewards = { "reward:vol1.ch1.complete", StoryEngine.EndgameReward.Id },
                Collectibles = { "title:along_the_way", StoryCatalog.TitleVolumeComplete },
                SiteProgress = { ["lake"] = new SiteProgress { ManualCatches = 4, CaughtSpecies = { "00", "01" } } }
            },
            Orders = new OrderState
            {
                Day = day,
                LatestDay = day,
                CompletedDay = day,
                NextNumber = 3,
                CompletedTotal = 3,
                CompletedToday = 1,
                CompletedBySite = { ["lake"] = 3 },
                Stamps = { OrderCatalog.FirstStamp, OrderCatalog.LakeStamp },
                ExchangedCoinsToday = 5,
                ExchangeState = HostPayoutState.None,
                Orders =
                [
                    new DailyOrder
                    {
                        Id = "order:00000", Day = day, Slot = 0, Kind = OrderKind.Species, SpeciesId = "00",
                        SiteId = "lake", Count = 1, MinRank = 0, RewardCoins = 26, RewardXp = 12,
                        RewardBaitId = ContentSnapshot.Worm, RewardBaitUses = 3, Accepted = true, Submitted = true,
                        AcceptedAt = stamp, SubmittedAt = stamp.AddMinutes(1)
                    },
                    new DailyOrder
                    {
                        Id = "order:00001", Day = day, Slot = 1, Kind = OrderKind.Site, SpeciesId = "",
                        SiteId = "lake", Count = 2, MinRank = 0, RewardCoins = 40, RewardXp = 20,
                        RewardBaitId = ContentSnapshot.Worm, RewardBaitUses = 4
                    },
                    new DailyOrder
                    {
                        Id = "order:00002", Day = day, Slot = 2, Kind = OrderKind.Quality, SpeciesId = "",
                        SiteId = "lake", Count = 1, MinRank = 1, RewardCoins = 50, RewardXp = 25,
                        RewardBaitId = ContentSnapshot.Worm, RewardBaitUses = 5
                    }
                ]
            }
        };
        // Frozen Rev4 schema predates Multiplayer and must not contain it.
        var serialized = JsonBytes(journal);
        var frozen = JsonNode.Parse(serialized)!.AsObject();
        frozen["Revision"] = 4;
        frozen.Remove("Multiplayer");
        var original = JsonSerializer.SerializeToUtf8Bytes(frozen);
        File.WriteAllBytes(file, original);
        var opened = ModStorage.Open(content);
        R(!opened.ReadOnly && opened.Report == null && opened.Journal.Version == 2 &&
            opened.Journal.Revision == Journal.CurrentRevision && opened.Journal.Revision == 5 &&
            opened.Journal.SaveId == saveId && opened.Journal.Sequence == 77 &&
            opened.Journal.Coins == 888 && opened.Journal.Experience == 155 &&
            opened.Journal.UnlockedSites.SequenceEqual(["lake", "creek", "coast"]) &&
            opened.Journal.Rods.SequenceEqual([new RodState(ContentSnapshot.Bamboo, 50), new RodState(ContentSnapshot.WoodRod, 88)]) &&
            opened.Journal.AutoDeviceDurability == 77 && opened.Journal.Pity == new PityState(4, 5, 6, 7) &&
            opened.Journal.Transactions.Single().SpeciesId == "01" &&
            opened.Journal.Multiplayer is { Items.Count: 0, History.Count: 0, SettledMatchIds.Count: 0 } &&
            opened.Journal.Multiplayer.Stats is { Matches: 0, Wins: 0, TotalScore: 0, BestScore: 0, BestCatchGrams: 0 },
            "Rev4 -> Rev5 formal save fields preserved and multiplayer defaults initialized");
        var fish = opened.Journal.Inventory.ToDictionary(f => f.Id);
        R(fish[legacy].Origin == FishOrigin.Legacy && fish[manual].Origin == FishOrigin.Manual &&
            fish[auto].Origin == FishOrigin.Automatic && fish[custom].Origin == FishOrigin.Custom &&
            fish[custom].CaughtSiteId == "creek" && fish[custom].PriceAtCatch == 12,
            "Rev4 preserves all four Origins and fields");
        R(opened.Journal.Story.Collectibles.Contains(StoryCatalog.TitleVolumeComplete) &&
            opened.Journal.Story.CompletedChapters.Contains(StoryCatalog.EpilogueEvent) &&
            opened.Journal.Story.SiteProgress["lake"].ManualCatches == 4,
            "Rev4 story and endgame collectible preserved");
        R(opened.Journal.Orders.Day == day && opened.Journal.Orders.Orders.Count == 3 &&
            opened.Journal.Orders.Orders.Single(o => o.Slot == 0) is { Accepted: true, Submitted: true } &&
            opened.Journal.Orders.Stamps.SetEquals([OrderCatalog.FirstStamp, OrderCatalog.LakeStamp]) &&
            opened.Journal.Orders.ExchangedCoinsToday == 5 &&
            opened.Journal.Orders.ExchangeState == HostPayoutState.None,
            "Rev4 orders, stamps and exchange state preserved");
        R(!opened.HasV1Backup && !opened.HasRevisionBackup && !opened.HasRev2Backup && !opened.HasRev3Backup &&
            opened.HasRev4Backup &&
            File.ReadAllBytes(ModStorage.Rev4BackupPath(folder)).SequenceEqual(original),
            "Rev4 -> Rev5 migration writes exact rev4 backup");
        using (var doc = JsonDocument.Parse(File.ReadAllBytes(file)))
        {
            var keys = doc.RootElement.EnumerateObject().Select(p => p.Name).ToHashSet();
            R(keys.SetEquals(["Version", "Revision", "SaveId", "Sequence", "UpdatedAt", "Inventory", "Codex",
                    "Coins", "Experience", "UnlockedSites", "Rods", "AutoDeviceDurability", "BaitUses",
                    "Pity", "ActiveRound", "Transactions", "Story", "Orders", "Multiplayer"]) &&
                doc.RootElement.GetProperty("Version").GetInt32() == 2 &&
                doc.RootElement.GetProperty("Revision").GetInt32() == 5,
                "Migrated v2 Rev5 root schema");
        }
        // Recovering from the rev4 backup must re-migrate cleanly.
        File.WriteAllBytes(file, "{\"Version\":2,\"Revision\":5,\"Broken\":true}"u8.ToArray());
        var damaged = ModStorage.Open(content);
        R(damaged.ReadOnly && damaged.Reason == JournalMessages.ParseFailed && damaged.HasRev4Backup,
            "Damaged Rev5 exposes rev4 backup");
        var recovered = ModStorage.Recover("rev4", content);
        R(!recovered.ReadOnly && recovered.Journal.Revision == 5 && recovered.Journal.SaveId == saveId &&
            recovered.Journal.Coins == 888 &&
            File.ReadAllBytes(ModStorage.Rev4BackupPath(folder)).SequenceEqual(original),
            "Rev4 backup recovery re-migrates to Rev5");
        var again = ModStorage.Open(content);
        R(!again.ReadOnly && again.Report == null && again.Journal.SaveId == saveId &&
            again.Journal.Sequence == 77, "Rev5 reload is stable");
    }

    public static void Run(ContentSnapshot content)
    {
        var previous = ExtensionValue.Current;
        var root = Directory.CreateTempSubdirectory("fisher-upgrade-chain-");
        try
        {
            V1(root, content);
            Rev1(root, content);
            Rev2(root, content);
            Rev3(root, content);
            Rev4(root, content);
            Console.WriteLine("PASS 1.0.0 formal upgrade chain: v1 and v2 Rev1-Rev4 to frozen v2 Rev4 with backups and field retention");
        }
        finally
        {
            ExtensionValue.Current = previous;
            root.Delete(true);
        }
    }
}
