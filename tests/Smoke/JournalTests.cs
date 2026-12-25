using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using VPet.Plugin.Fisher;
using VPet_Simulator.Windows.Interface;

internal static class JournalTests
{
    static byte[] V1Bytes(params (Guid Id, string SpeciesId, int Grams, DateTimeOffset CaughtAt, bool Shiny)[] fish) =>
        JsonSerializer.SerializeToUtf8Bytes(new
        {
            Version = 1,
            Catches = fish.Select(f => new { f.Id, f.SpeciesId, f.Grams, f.CaughtAt, f.Shiny }).ToArray()
        });

    sealed class Scripted : Random
    {
        readonly int grams, shiny;
        public Scripted(int grams, int shiny) { this.grams = grams; this.shiny = shiny; }
        public override int Next(int minValue, int maxValue) => grams;
        // SettlementService.Commit uses Next(200) == 0 for shiny; pass nonzero for a normal fish.
        public override int Next(int maxValue) => maxValue == 200 ? shiny : base.Next(maxValue);
    }

    static void Require(bool condition, string message)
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

    static void NoForbiddenFields(JsonElement element, string[] allowed, string message)
    {
        Require(element.ValueKind == JsonValueKind.Object, message);
        var keys = element.EnumerateObject().Select(p => p.Name).ToHashSet();
        Require(keys.SetEquals(allowed), message + ": " + string.Join(",", keys));
    }

    public static void Run(ContentSnapshot content)
    {
        var previous = ExtensionValue.Current;
        var root = Directory.CreateTempSubdirectory("fisher-journal-");
        try
        {
            var stamp = new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.FromHours(8));

            // Empty legacy file migrates once, writes header and keeps an exact dedicated backup.
            var file = Fresh(root, "empty", out var folder);
            var emptyV1 = V1Bytes();
            File.WriteAllBytes(file, emptyV1);
            var opened = ModStorage.Open(content);
            Require(!opened.ReadOnly && opened.Report is { Input: 0, Kept: 0, DuplicateEntries: 0, Overflow: 0 },
                "Empty v1 migration");
            Require(opened.Journal.Version == 2 && opened.Journal.Revision == Journal.CurrentRevision &&
                opened.Journal.SaveId != Guid.Empty && opened.Journal.Sequence == 1 &&
                opened.Journal.Inventory.Count == 0 && opened.Journal.Codex.Count == 0 &&
                opened.Journal.Coins == 0 && opened.Journal.Experience == 0 &&
                opened.Journal.UnlockedSites.SequenceEqual(["lake"]) &&
                opened.Journal.Rods.Single() == new RodState(ContentSnapshot.Bamboo, 60) &&
                opened.Journal.AutoDeviceDurability == null &&
                opened.Journal.BaitUses[ContentSnapshot.Bread] == 30 &&
                opened.Journal.Pity == new PityState() && opened.Journal.Transactions.Count == 0 &&
                opened.Journal.Story is { CompletedChapters.Count: 0, SeenEvents.Count: 0, ClaimedRewards.Count: 0,
                    Collectibles.Count: 0, SiteProgress.Count: 0, PendingNotices.Count: 0 } &&
                !opened.HasRev2Backup, "v2 header");
            Require(File.ReadAllBytes(Path.Combine(folder, "journal.v1.backup.json")).SequenceEqual(emptyV1),
                "Exact v1 backup");
            using (var doc = JsonDocument.Parse(File.ReadAllBytes(file)))
            {
                NoForbiddenFields(doc.RootElement,
                    ["Version", "Revision", "SaveId", "Sequence", "UpdatedAt", "Inventory", "Codex",
                     "Coins", "Experience", "UnlockedSites", "Rods", "AutoDeviceDurability", "BaitUses",
                     "Pity", "ActiveRound", "Transactions", "Story", "Orders", "Multiplayer"], "v2 root fields");
            }
            var again = ModStorage.Open(content);
            Require(!again.ReadOnly && again.Report == null && again.Journal.SaveId == opened.Journal.SaveId &&
                again.Journal.Sequence == 1 && again.Journal.UpdatedAt == opened.Journal.UpdatedAt,
                "Reload after migration does not migrate again");

            // Single fish: Legacy origin, fish bag, default protected, exact header.
            file = Fresh(root, "single", out folder);
            var single = (Guid.NewGuid(), "01", 500, stamp, true);
            var singleV1 = V1Bytes(single);
            File.WriteAllBytes(file, singleV1);
            opened = ModStorage.Open(content);
            Require(!opened.ReadOnly && opened.Report is { Input: 1, Kept: 1, External: 0, Uninstalled: 0 },
                "Single migration");
            var legacy = opened.Journal.Inventory.Single();
            Require(legacy.Id == single.Item1 && legacy.SpeciesId == "01" && legacy.Grams == 500 &&
                legacy.Shiny && legacy.Origin == FishOrigin.Legacy && legacy.Location == FishLocation.FishBag &&
                legacy.Locked && legacy.PriceAtCatch == 0 && legacy.CaughtSiteId == "", "Legacy fish fields");
            var codex = opened.Journal.Codex.Single();
            Require(codex.SpeciesId == "01" && codex.Count == 1 && codex.MaxGrams == 500 &&
                codex.FirstCaughtAt == stamp && codex.ShinyCount == 1 &&
                codex.Encountered && codex.RecordAt == null, "Legacy codex");
            using (var doc = JsonDocument.Parse(File.ReadAllBytes(file)))
            {
                NoForbiddenFields(doc.RootElement.GetProperty("Inventory")[0],
                    ["Id", "SpeciesId", "Grams", "CaughtAt", "Shiny", "Origin", "Location", "Locked", "PriceAtCatch", "CaughtSiteId"],
                    "inventory fields");
                NoForbiddenFields(doc.RootElement.GetProperty("Codex")[0],
                    ["SpeciesId", "Count", "MaxGrams", "FirstCaughtAt", "ShinyCount", "Encountered", "RecordAt"], "codex fields");
                Require(doc.RootElement.GetProperty("Inventory")[0].GetProperty("Origin").GetString() == "Legacy" &&
                    doc.RootElement.GetProperty("Inventory")[0].GetProperty("Location").GetString() == "FishBag" &&
                    doc.RootElement.GetProperty("Codex")[0].GetProperty("Encountered").GetBoolean() &&
                    doc.RootElement.GetProperty("Codex")[0].GetProperty("RecordAt").ValueKind == JsonValueKind.Null,
                    "Enum strings");
            }

            // All 30 built-in species keep their IDs, weights and maxima.
            file = Fresh(root, "full30", out folder);
            var all = Enumerable.Range(0, 30)
                .Select(i => (Guid.NewGuid(), i.ToString("D2"), 200 + i * 37, stamp.AddMinutes(-i), i % 5 == 0))
                .ToArray();
            File.WriteAllBytes(file, V1Bytes(all));
            opened = ModStorage.Open(content);
            Require(!opened.ReadOnly && opened.Journal.Inventory.Count == 30 && opened.Journal.Codex.Count == 30 &&
                opened.Journal.Inventory.Select(f => f.Id).ToHashSet().SetEquals(all.Select(f => f.Item1)),
                "30 species inventory");
            foreach (var species in opened.Journal.Codex)
            {
                var expected = all.Where(f => f.Item2 == species.SpeciesId).ToArray();
                Require(species.Count == expected.Length && species.MaxGrams == expected.Max(f => f.Item3) &&
                    species.ShinyCount == expected.Count(f => f.Item5), "30 species max/weight");
            }

            // 1000 legacy fish: no loss, all maxima match, overflow is reported and blocks additions.
            file = Fresh(root, "thousand", out folder);
            var thousand = Enumerable.Range(0, 1000)
                .Select(i => (Guid.NewGuid(), (i % 30).ToString("D2"),
                    100 + ((i * 7919) % 90000), stamp.AddSeconds(-i), i % 97 == 0))
                .ToArray();
            File.WriteAllBytes(file, V1Bytes(thousand));
            opened = ModStorage.Open(content);
            Require(!opened.ReadOnly && opened.Journal.Inventory.Count == 1000 &&
                opened.Journal.Inventory.Select(f => f.Id).ToHashSet().SetEquals(thousand.Select(f => f.Item1)) &&
                opened.Report is { Kept: 1000, Overflow: 0, CodexSpecies: 30 } &&
                opened.Journal.BagCount == 0 && !opened.Journal.Full, "1000 legacy fish migration");
            foreach (var entry in opened.Journal.Codex)
            {
                var group = thousand.Where(f => f.Item2 == entry.SpeciesId).ToArray();
                Require(entry.Count == group.Length && entry.MaxGrams == group.Max(f => f.Item3) &&
                    entry.ShinyCount == group.Count(f => f.Item5), "1000 max weight/count");
            }
            var afterLegacy = ModStorage.Append(new FishInstance(Guid.NewGuid(), "00", 123, stamp, false), content);
            Require(afterLegacy.Inventory.Count == 1001 && afterLegacy.BagCount == 1 && !afterLegacy.Full,
                "Legacy fish no longer block new catches");

            // Duplicate IDs: identical rows collapse and report counts; conflicting rows stop untouched.
            file = Fresh(root, "duplicate", out folder);
            var duplicateId = Guid.NewGuid();
            var duplicate = V1Bytes((duplicateId, "01", 500, stamp, false),
                (duplicateId, "01", 500, stamp, false));
            File.WriteAllBytes(file, duplicate);
            opened = ModStorage.Open(content);
            Require(!opened.ReadOnly && opened.Journal.Inventory.Count == 1 &&
                opened.Report is { Input: 2, Kept: 1, DuplicateEntries: 1, DuplicateIds: 1 } &&
                opened.Journal.Codex.Single().Count == 1 &&
                File.ReadAllBytes(Path.Combine(folder, "journal.v1.backup.json")).SequenceEqual(duplicate),
                "Duplicate collapse and report");

            file = Fresh(root, "conflict", out folder);
            var conflict = V1Bytes((duplicateId, "01", 500, stamp, false),
                (duplicateId, "01", 501, stamp, false));
            File.WriteAllBytes(file, conflict);
            opened = ModStorage.Open(content);
            Require(opened.ReadOnly && opened.Reason == JournalMessages.Conflict &&
                File.ReadAllBytes(file).SequenceEqual(conflict) &&
                !File.Exists(Path.Combine(folder, "journal.v1.backup.json")), "Conflict stops migration");

            // Missing but valid external species stays as a full-ID placeholder.
            file = Fresh(root, "missingpack", out folder);
            var externalId = "example.river:amber_dace";
            var externalV1 = V1Bytes((Guid.NewGuid(), externalId, 777, stamp, false));
            File.WriteAllBytes(file, externalV1);
            opened = ModStorage.Open(content);
            Require(!opened.ReadOnly && opened.Report is { External: 1, Uninstalled: 1 } &&
                opened.Journal.Inventory.Single().SpeciesId == externalId &&
                opened.Journal.Inventory.Single().Origin == FishOrigin.Legacy &&
                opened.Journal.Codex.Single().SpeciesId == externalId &&
                ModStorage.Open(content).Journal.Inventory.Single().SpeciesId == externalId,
                "Missing pack placeholder");

            // Invalid species enters manual read-only review without touching the file.
            foreach (var invalid in new[] { "core:01", "30", "bad", "" })
            {
                file = Fresh(root, "invalid-" + invalid.GetHashCode(), out folder);
                var bytes = V1Bytes((Guid.NewGuid(), invalid, 100, stamp, false));
                File.WriteAllBytes(file, bytes);
                opened = ModStorage.Open(content);
                Require(opened.ReadOnly && opened.Reason == JournalMessages.InvalidLegacy &&
                    File.ReadAllBytes(file).SequenceEqual(bytes) &&
                    !File.Exists(Path.Combine(folder, "journal.v1.backup.json")), "Invalid legacy id");
            }

            // Truncated, malformed and future journals are read-only and never overwritten.
            file = Fresh(root, "truncated", out folder);
            var truncated = "{\"Version\":1,\"Catches\":["u8.ToArray();
            File.WriteAllBytes(file, truncated);
            opened = ModStorage.Open(content);
            Require(opened.ReadOnly && opened.Reason == JournalMessages.ParseFailed &&
                File.ReadAllBytes(file).SequenceEqual(truncated), "Truncated v1");

            file = Fresh(root, "future3", out folder);
            var future3 = "{\"Version\":3,\"Revision\":1,\"Any\":true}"u8.ToArray();
            File.WriteAllBytes(file, future3);
            opened = ModStorage.Open(content);
            Require(opened.ReadOnly && opened.Reason == JournalMessages.Future &&
                File.ReadAllBytes(file).SequenceEqual(future3), "Future version");
            Require(!opened.HasRollingBackup && !opened.HasV1Backup, "No writes on future version");

            file = Fresh(root, "future2", out folder);
            var future2 = "{\"Version\":2,\"Revision\":99,\"SaveId\":\"" +
                Guid.NewGuid().ToString() + "\",\"Sequence\":1,\"UpdatedAt\":\"" + stamp.ToString("O") +
                "\",\"Inventory\":[],\"Codex\":[],\"Currency\":1}";
            var futureBytes = System.Text.Encoding.UTF8.GetBytes(future2);
            File.WriteAllBytes(file, futureBytes);
            opened = ModStorage.Open(content);
            Require(opened.ReadOnly && opened.Reason == JournalMessages.Future &&
                File.ReadAllBytes(file).SequenceEqual(futureBytes), "Future revision");

            file = Fresh(root, "bad-v2", out folder);
            var badV2 = "{\"Version\":2,\"Revision\":1,\"SaveId\":\"" + Guid.NewGuid() +
                "\",\"Sequence\":1,\"UpdatedAt\":\"" + stamp.ToString("O") +
                "\",\"Inventory\":[],\"Codex\":[],\"Currency\":1}";
            var badBytes = System.Text.Encoding.UTF8.GetBytes(badV2);
            File.WriteAllBytes(file, badBytes);
            opened = ModStorage.Open(content);
            Require(opened.ReadOnly && opened.Reason == JournalMessages.ParseFailed &&
                File.ReadAllBytes(file).SequenceEqual(badBytes), "Future placeholder field rejected");

            // Backup failure and write failure never overwrite the original.
            file = Fresh(root, "backupfail", out folder);
            var backupFailBytes = V1Bytes((Guid.NewGuid(), "01", 500, stamp, false));
            File.WriteAllBytes(file, backupFailBytes);
            Directory.CreateDirectory(Path.Combine(folder, "journal.v1.backup.json"));
            opened = ModStorage.Open(content);
            Require(opened.ReadOnly && opened.Reason == JournalMessages.BackupFailed &&
                File.ReadAllBytes(file).SequenceEqual(backupFailBytes) &&
                !File.Exists(Path.Combine(folder, "journal.json.tmp")), "Backup failure");
            Directory.Delete(Path.Combine(folder, "journal.v1.backup.json"));

            file = Fresh(root, "writefail", out folder);
            var writeFailBytes = V1Bytes((Guid.NewGuid(), "01", 500, stamp, false));
            File.WriteAllBytes(file, writeFailBytes);
            Directory.CreateDirectory(Path.Combine(folder, "journal.json.tmp"));
            opened = ModStorage.Open(content);
            Require(opened.ReadOnly && File.ReadAllBytes(file).SequenceEqual(writeFailBytes),
                "Migration write failure keeps original");
            Directory.Delete(Path.Combine(folder, "journal.json.tmp"));

            // v2 operations: sequence, idempotent round ID, lock, codex history separation.
            file = Fresh(root, "operations", out folder);
            var first = new FishInstance(Guid.NewGuid(), "00", 120, stamp, false);
            var journal = ModStorage.Append(first, content);
            Require(journal.Version == 2 && journal.Sequence == 1 && journal.Inventory.Single() == first &&
                journal.Codex.Single() is { SpeciesId: "00", Count: 1, MaxGrams: 120, ShinyCount: 0,
                    Encountered: true, RecordAt: var firstRecord } && firstRecord == stamp,
                "First v2 append");
            var saveId = journal.SaveId;
            var duplicateRound = ModStorage.Append(first, content);
            Require(duplicateRound.Inventory.Count == 1 && duplicateRound.Sequence == 1 &&
                duplicateRound.SaveId == saveId, "Duplicate round is idempotent");
            var second = new FishInstance(Guid.NewGuid(), "00", 80, stamp.AddMinutes(1), true);
            journal = ModStorage.Append(second, content);
            Require(journal.Sequence == 2 && journal.Inventory.Count == 2 &&
                journal.Codex.Single() is { Count: 2, MaxGrams: 120, FirstCaughtAt: var caughtAt, ShinyCount: 1,
                    Encountered: true, RecordAt: var keptRecord } && caughtAt == stamp && keptRecord == stamp,
                "Codex aggregation");
            journal = ModStorage.SetLocked(second.Id, true, content);
            Require(journal.Sequence == 3 && journal.Inventory.Single(f => f.Id == second.Id).Locked, "Lock persists");
            var lockFile = File.ReadAllBytes(file);
            journal = ModStorage.SetLocked(second.Id, true, content);
            Require(journal.Sequence == 3 && File.ReadAllBytes(file).SequenceEqual(lockFile), "Lock idempotent");
            try
            {
                ModStorage.SetLocked(Guid.NewGuid(), false, content);
                throw new Exception("Missing fish should fail");
            }
            catch (KeyNotFoundException) { }
            Require(ModStorage.Load(content).SaveId == saveId && ModStorage.Load(content).Sequence == 3,
                "SaveId stable and lock persisted");

            // Removing live fish (a future sale/release) must not reduce codex history.
            var current = ModStorage.Load(content);
            var historyOnly = new Journal
            {
                SaveId = current.SaveId, Sequence = current.Sequence + 1, UpdatedAt = DateTimeOffset.Now,
                Inventory = [], Codex = current.Codex
            };
            ModStorage.Save(historyOnly);
            var afterHistory = ModStorage.Load(content);
            Require(afterHistory.Inventory.Count == 0 &&
                afterHistory.Codex.Single() is { Count: 2, MaxGrams: 120, ShinyCount: 1 },
                "Codex history survives inventory removal");

            // A transaction bound to an old SaveId cannot write into a replaced journal file.
            var staleSaveId = afterHistory.SaveId;
            var replacement = new Journal
            {
                SaveId = Guid.NewGuid(), Sequence = 0, UpdatedAt = DateTimeOffset.Now
            };
            ModStorage.Save(replacement);
            var replacedBytes = File.ReadAllBytes(file);
            try
            {
                ModStorage.Append(new FishInstance(Guid.NewGuid(), "03", 901, stamp, false), content, staleSaveId);
                throw new Exception("Mismatched SaveId should fail");
            }
            catch (InvalidDataException) { }
            Require(File.ReadAllBytes(file).SequenceEqual(replacedBytes) &&
                ModStorage.Load(content).SaveId == replacement.SaveId &&
                ModStorage.Load(content).Inventory.Count == 0, "SaveId mismatch does not cross journals");

            // Default protection for new manual/automatic catches.
            file = Fresh(root, "protection", out folder);
            var settlement = new SettlementService(() => content);
            var common = content.Fish.First(f => f.SaveId == "00");
            var epic = content.Fish.First(f => f.Rank == 3);
            var firstCatch = settlement.Commit(Guid.NewGuid(), common, new Scripted(120, 1), FishOrigin.Manual);
            Require(firstCatch.Locked && firstCatch.Origin == FishOrigin.Manual && settlement.LastRecord, "First protected");
            var lower = settlement.Commit(Guid.NewGuid(), common, new Scripted(80, 1), FishOrigin.Manual);
            Require(!lower.Locked && !settlement.LastRecord, "Normal duplicate unprotected");
            var record = settlement.Commit(Guid.NewGuid(), common, new Scripted(200, 1), FishOrigin.Automatic);
            Require(record.Locked && settlement.LastRecord && record.Origin == FishOrigin.Automatic, "Record protected");
            var shiny = settlement.Commit(Guid.NewGuid(), common, new Scripted(90, 1), FishOrigin.Manual);
            Require(!shiny.Locked && !shiny.Shiny, "Low normal roll");
            var shinyCatch = settlement.Commit(Guid.NewGuid(), common, new Scripted(90, 0), FishOrigin.Manual);
            Require(shinyCatch.Shiny && shinyCatch.Locked, "Shiny protected");
            var epicFirst = settlement.Commit(Guid.NewGuid(), epic, new Scripted(epic.Min, 1), FishOrigin.Manual);
            var epicSecond = settlement.Commit(Guid.NewGuid(), epic, new Scripted(epic.Min, 1), FishOrigin.Manual);
            Require(epicFirst.Locked && epicSecond.Locked, "Epic protected");
            var duplicateCatch = settlement.Commit(firstCatch.Id, common, new Scripted(999, 1), FishOrigin.Manual);
            Require(duplicateCatch.Id == firstCatch.Id && settlement.Journal.Inventory.Count(f => f.Id == firstCatch.Id) == 1 &&
                ModStorage.Load(content).Inventory.Count == settlement.Journal.Inventory.Count, "Round dedupe service");

            // Capacity blocks new catches and pauses an active automatic session at the initial 30.
            file = Fresh(root, "capacity", out folder);
            var sessionPet = new PetStatus(new object(), "");
            double clock = 0;
            var store = new ContentStore();
            var session = new FishingSession(store, () => sessionPet, new Random(1), () => clock, () => true);
            session.Start(ContentSnapshot.Bread, 0, false);
            Require(session.Running, "Start below capacity");
            session.Stop();
            for (int i = 0; i < JournalRules.BaseCapacity; i++)
                ModStorage.Append(new FishInstance(Guid.NewGuid(), (i % 30).ToString("D2"), 100 + i,
                    stamp.AddSeconds(i), false), content);
            var fullBefore = File.ReadAllBytes(file);
            try
            {
                ModStorage.Append(new FishInstance(Guid.NewGuid(), "00", 100, stamp, false), content);
                throw new Exception("Full capacity should reject");
            }
            catch (JournalFullException) { }
            Require(File.ReadAllBytes(file).SequenceEqual(fullBefore), "Full capacity untouched");
            var fullSettlement = new SettlementService(() => content);
            Require(fullSettlement.Full && fullSettlement.Commit(Guid.NewGuid(), common,
                new Scripted(100, 1), FishOrigin.Manual) == null && !fullSettlement.Error &&
                ModStorage.Load(content).Inventory.Count == JournalRules.BaseCapacity, "Settlement refuses full bag");
            file = Fresh(root, "pausefull", out folder);
            for (int i = 0; i < JournalRules.BaseCapacity - 1; i++)
                ModStorage.Append(new FishInstance(Guid.NewGuid(), (i % 30).ToString("D2"), 100 + i,
                    stamp.AddSeconds(i), false), content);
            clock = 0;
            store = new ContentStore();
            sessionPet = new PetStatus(new object(), "");
            session = new FishingSession(store, () => sessionPet, new ScriptedZero(), () => clock, () => true);
            session.Start(ContentSnapshot.Bread, 0, false);
            for (int i = 0; i < 40 && session.Caught == 0; i++) { clock++; session.Pulse(); }
            Require(session.Caught == 1 && session.Pause == PauseReason.Full && session.Running,
                "Automatic pauses when the 30th catch fills the bag");
            Require(session.Attempts == 1 && session.Journal.Inventory.Count == JournalRules.BaseCapacity,
                "Full pause has no extra cast");
            var unlockedForSale = session.Journal.Inventory.FirstOrDefault(f => !f.Locked);
            Require(unlockedForSale != null && session.Sell([unlockedForSale.Id]).Ok &&
                session.Journal.Inventory.Count == JournalRules.BaseCapacity - 1 &&
                session.Pause == PauseReason.Full && session.Running,
                "Paused automatic session can free bag space before confirmed resume");
            session.Stop();

            // Legacy fish are excluded from bag count and can be cleared in one step.
            file = Fresh(root, "legacy-cleanup", out folder);
            var legacyId = Guid.NewGuid();
            var manualId = Guid.NewGuid();
            ModStorage.Save(new Journal
            {
                Inventory =
                [
                    new FishInstance(legacyId, "00", 120, stamp, false, FishOrigin.Legacy, FishLocation.FishBag, true, 0),
                    new FishInstance(manualId, "00", 180, stamp.AddSeconds(1), false, FishOrigin.Manual,
                        FishLocation.FishBag, false, 8)
                ],
                Codex = [new CodexEntry("00", 2, 180, stamp, 0)]
            });
            var loadedLegacy = ModStorage.Load(content);
            Require(loadedLegacy.BagCount == 1 && loadedLegacy.Capacity == JournalRules.BaseCapacity && !loadedLegacy.Full,
                "Legacy fish do not count toward bag capacity");
            var cleaner = new SettlementService(() => content);
            var cleared = cleaner.ClearLegacyFish();
            Require(cleared.Ok && cleared.Amount == 1 && cleaner.Journal.Inventory.Count == 1 &&
                cleaner.Journal.Inventory.Single().Id == manualId &&
                cleaner.Journal.Inventory.Single().Origin == FishOrigin.Manual &&
                cleaner.Journal.Codex.Single().Count == 2, "One-click legacy cleanup preserves normal fish and codex");
            var clearedAgain = cleaner.ClearLegacyFish();
            Require(!clearedAgain.Ok && clearedAgain.Error == "没有可清理的旧档鱼" && cleaner.Journal.Inventory.Count == 1,
                "Legacy cleanup without legacy fish is a no-op");

            // Story chapters expand the bag 30 -> 60 -> 100 -> 120.
            var capJournal = new Journal();
            Require(capJournal.Capacity == 30 && capJournal.BagCount == 0, "Initial bag capacity");
            capJournal.Story = new StoryState();
            capJournal.Story.CompletedChapters.Add(StoryCatalog.Ch1Id);
            Require(capJournal.Capacity == 60, "Chapter 1 bag capacity");
            capJournal.Story.CompletedChapters.Add(StoryCatalog.Ch2Id);
            Require(capJournal.Capacity == 100, "Chapter 2 bag capacity");
            capJournal.Story.CompletedChapters.Add(StoryCatalog.Ch3Id);
            Require(capJournal.Capacity == 120, "Chapter 3 bag capacity");

            // 0.7.1+ (current v2r3) fish keep Manual/Automatic through reload; only v1 migration creates Legacy.
            file = Fresh(root, "origin-boundary", out folder);
            var originLegacy = Guid.NewGuid();
            var originManual = Guid.NewGuid();
            var originAuto = Guid.NewGuid();
            ModStorage.Save(new Journal
            {
                Inventory =
                [
                    new FishInstance(originLegacy, "00", 100, stamp, false, FishOrigin.Legacy, FishLocation.FishBag, true, 0),
                    new FishInstance(originManual, "00", 200, stamp.AddSeconds(1), false, FishOrigin.Manual,
                        FishLocation.FishBag, false, 8),
                    new FishInstance(originAuto, "00", 300, stamp.AddSeconds(2), false, FishOrigin.Automatic,
                        FishLocation.FishBag, true, 5)
                ],
                Codex = [new CodexEntry("00", 3, 300, stamp, 0)]
            });
            var originReloaded = ModStorage.Load(content);
            Require(originReloaded.Inventory.Single(f => f.Id == originLegacy).Origin == FishOrigin.Legacy &&
                originReloaded.Inventory.Single(f => f.Id == originManual).Origin == FishOrigin.Manual &&
                originReloaded.Inventory.Single(f => f.Id == originAuto).Origin == FishOrigin.Automatic,
                "Only v1-migrated fish remain Legacy; 0.7.1+ fish preserve origin");
            Require(originReloaded.BagCount == 2 && !originReloaded.Full,
                "0.7.1+ fish count toward bag while Legacy does not");

            // Clear-all removes journal, every backup and read-only copies, then starts fresh.
            file = Fresh(root, "clear-all", out folder);
            ModStorage.Save(new Journal
            {
                Coins = 500, Experience = 200,
                Inventory = [new FishInstance(Guid.NewGuid(), "01", 300, stamp, false)],
                Codex = [new CodexEntry("01", 1, 300, stamp, 0)]
            });
            File.WriteAllText(Path.Combine(folder, "journal.json.bak"), "backup");
            File.WriteAllText(Path.Combine(folder, "journal.v1.backup.json"), "v1");
            File.WriteAllText(Path.Combine(folder, "journal.v2r1.backup.json"), "r1");
            File.WriteAllText(Path.Combine(folder, "journal.v2r2.backup.json"), "r2");
            File.WriteAllText(Path.Combine(folder, "journal.readonly.1.json"), "ro");
            var clearSvc = new SettlementService(() => content);
            Require(clearSvc.ClearAllData() && !clearSvc.ReadOnly &&
                clearSvc.Journal.Inventory.Count == 0 && clearSvc.Journal.Codex.Count == 0 &&
                clearSvc.Journal.Coins == 0 && clearSvc.Journal.Experience == 0 &&
                clearSvc.Journal.Story.CompletedChapters.Count == 0 &&
                Directory.GetFiles(folder, "journal*").Length == 0,
                "Clear all data resets journal and removes all backups");
            File.WriteAllBytes(file, "not a journal"u8.ToArray());
            var corruptClear = new SettlementService(() => content);
            Require(corruptClear.ReadOnly && corruptClear.ClearAllData() && !corruptClear.ReadOnly &&
                corruptClear.Journal.Inventory.Count == 0 && !File.Exists(file),
                "Clear all data recovers a corrupted read-only save");

            // Read-only mode disables manual, automatic and lock writes, and leaves bytes untouched.
            file = Fresh(root, "readonly", out folder);
            var corrupt = "not a journal"u8.ToArray();
            File.WriteAllBytes(file, corrupt);
            var roStore = new ContentStore();
            var roPet = new PetStatus(new object(), "");
            var ro = new FishingSession(roStore, () => roPet, new Random(1), () => clock);
            Require(ro.ReadOnly && !ro.Available && ro.JournalIssue == JournalMessages.ParseFailed,
                "Read-only state");
            ro.Start(ContentSnapshot.Bread, 30, false);
            Require(!ro.Running, "Auto disabled in read-only");
            var lakeWater = Waters.At("lake", ContentSnapshot.Bread, DateTime.Now);
            ro.Cast(lakeWater, content.Rods[0], BaitResolver.Resolve(content, lakeWater), false);
            Require(ro.Manual.State == Phase.Ready, "Manual cast disabled in read-only");
            Require(!ro.SetLocked(Guid.NewGuid(), true) && !ro.Recover("bak"), "Read-only locks and missing recovery");
            Require(File.ReadAllBytes(file).SequenceEqual(corrupt), "Read-only bytes untouched");

            // Recovery preserves the damaged copy, restores a matching backup and revalidates.
            file = Fresh(root, "recover-bak", out folder);
            var fishA = new FishInstance(Guid.NewGuid(), "01", 300, stamp, false);
            ModStorage.Append(fishA, content);
            ModStorage.Append(new FishInstance(Guid.NewGuid(), "02", 400, stamp.AddMinutes(1), false), content);
            var damaged = "\"future damage\""u8.ToArray();
            File.WriteAllBytes(file, damaged);
            opened = ModStorage.Open(content);
            Require(opened.ReadOnly && opened.HasRollingBackup, "Rolling backup available");
            opened = ModStorage.Recover("bak", content);
            Require(!opened.ReadOnly && opened.Journal.Inventory.Count == 1 &&
                opened.Journal.Inventory.Single().Id == fishA.Id, "Rolling backup restored");
            var copies = Directory.GetFiles(folder, "journal.readonly.*.json");
            Require(copies.Length == 1 && File.ReadAllBytes(copies[0]).SequenceEqual(damaged),
                "Damaged copy preserved");
            Require(!ModStorage.Open(content).ReadOnly, "Recovered journal revalidates");

            file = Fresh(root, "recover-v1", out folder);
            var v1Ids = new[] { Guid.NewGuid(), Guid.NewGuid() };
            var v1Two = V1Bytes((v1Ids[0], "00", 250, stamp, false), (v1Ids[1], "10", 450, stamp.AddSeconds(1), false));
            File.WriteAllBytes(file, v1Two);
            opened = ModStorage.Open(content);
            Require(!opened.ReadOnly, "Baseline migration for recovery");
            var future = "{\"Version\":9,\"Revision\":1}"u8.ToArray();
            File.WriteAllBytes(file, future);
            opened = ModStorage.Open(content);
            Require(opened.ReadOnly && opened.Reason == JournalMessages.Future && opened.HasV1Backup, "Future read-only");
            opened = ModStorage.Recover("v1", content);
            Require(!opened.ReadOnly && opened.Journal.Inventory.Count == 2 &&
                opened.Journal.Inventory.Select(f => f.Id).ToHashSet().SetEquals(v1Ids) &&
                opened.Journal.Inventory.All(f => f.Origin == FishOrigin.Legacy), "v1 backup restored and migrated");
            Require(Directory.GetFiles(folder, "journal.readonly.*.json").Any(p => File.ReadAllBytes(p).SequenceEqual(future)),
                "Future damaged copy preserved");

            file = Fresh(root, "recover-missing", out folder);
            File.WriteAllBytes(file, corrupt);
            opened = ModStorage.Recover("bak", content);
            Require(opened.ReadOnly && opened.Reason == JournalMessages.NoBackup &&
                File.ReadAllBytes(file).SequenceEqual(corrupt), "Missing backup leaves file");
            // 0.8.0 v2 Rev3 -> Rev4 migration keeps all four Origin values and every existing field.
            file = Fresh(root, "rev3-to-rev4", out folder);
            var rev3Stamp = new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.FromHours(8));
            var rev3Legacy = Guid.NewGuid();
            var rev3Manual = Guid.NewGuid();
            var rev3Auto = Guid.NewGuid();
            var rev3Custom = Guid.NewGuid();
            var rev3Save = Guid.NewGuid();
            var rev3Story = new StoryState
            {
                CompletedChapters = [StoryCatalog.Ch1Id],
                SeenEvents = { StoryCatalog.PrologueEvent },
                ClaimedRewards = { "reward:vol1.ch1.complete" },
                Collectibles = { "title:along_the_way" },
                SiteProgress = { ["lake"] = new SiteProgress { ManualCatches = 3 } }
            };
            var rev3Root = new
            {
                Version = 2,
                Revision = 3,
                SaveId = rev3Save,
                Sequence = 42,
                UpdatedAt = rev3Stamp,
                Inventory = new[]
                {
                    new FishInstance(rev3Legacy, "00", 120, rev3Stamp, false, FishOrigin.Legacy, FishLocation.FishBag, true, 0, "lake"),
                    new FishInstance(rev3Manual, "01", 240, rev3Stamp.AddMinutes(1), false, FishOrigin.Manual, FishLocation.FishBag, false, 16, "lake"),
                    new FishInstance(rev3Auto, "07", 360, rev3Stamp.AddMinutes(2), true, FishOrigin.Automatic, FishLocation.FishBag, true, 40, "lake"),
                    new FishInstance(rev3Custom, "10", 180, rev3Stamp.AddMinutes(3), false, FishOrigin.Custom, FishLocation.FishBag, false, 12, "creek")
                },
                Codex = new[]
                {
                    new CodexEntry("00", 1, 120, rev3Stamp, 0, true, rev3Stamp),
                    new CodexEntry("01", 1, 240, rev3Stamp.AddMinutes(1), 0, true, rev3Stamp.AddMinutes(1)),
                    new CodexEntry("07", 1, 360, rev3Stamp.AddMinutes(2), 1, true, rev3Stamp.AddMinutes(2))
                },
                Coins = 777L,
                Experience = 155L,
                UnlockedSites = new[] { "lake", "creek" },
                Rods = new[] { new RodState(ContentSnapshot.Bamboo, 50), new RodState(ContentSnapshot.WoodRod, 88) },
                AutoDeviceDurability = (int?)90,
                BaitUses = new Dictionary<string, int> { [ContentSnapshot.Bread] = 12, [ContentSnapshot.Worm] = 8 },
                Pity = new PityState(4, 5, 6, 7),
                ActiveRound = (RoundStage)null,
                Transactions = Array.Empty<TransactionRecord>(),
                Story = rev3Story
            };
            var rev3Bytes = JsonSerializer.SerializeToUtf8Bytes(rev3Root, new JsonSerializerOptions
            {
                Converters = { new JsonStringEnumConverter() }
            });
            File.WriteAllBytes(file, rev3Bytes);
            opened = ModStorage.Open(content);
            Require(!opened.ReadOnly && opened.Journal.Revision == 5 && opened.Journal.Version == 2 &&
                opened.HasRev3Backup && File.ReadAllBytes(Path.Combine(folder, "journal.rev3.backup.json")).SequenceEqual(rev3Bytes),
                "Rev3 -> Rev5 migration with exact rev3 backup");
            var rev4Fish = opened.Journal.Inventory.ToDictionary(f => f.Id);
            Require(rev4Fish[rev3Legacy] == new FishInstance(rev3Legacy, "00", 120, rev3Stamp, false, FishOrigin.Legacy,
                    FishLocation.FishBag, true, 0, "lake") &&
                rev4Fish[rev3Manual] == new FishInstance(rev3Manual, "01", 240, rev3Stamp.AddMinutes(1), false,
                    FishOrigin.Manual, FishLocation.FishBag, false, 16, "lake") &&
                rev4Fish[rev3Auto] == new FishInstance(rev3Auto, "07", 360, rev3Stamp.AddMinutes(2), true,
                    FishOrigin.Automatic, FishLocation.FishBag, true, 40, "lake") &&
                rev4Fish[rev3Custom] == new FishInstance(rev3Custom, "10", 180, rev3Stamp.AddMinutes(3), false,
                    FishOrigin.Custom, FishLocation.FishBag, false, 12, "creek"),
                "Rev3 migration preserves Legacy/Manual/Automatic/Custom and every field");
            Require(opened.Journal.SaveId == rev3Save && opened.Journal.Sequence == 42 &&
                opened.Journal.Coins == 777 && opened.Journal.Experience == 155 &&
                opened.Journal.Rods.SequenceEqual([new RodState(ContentSnapshot.Bamboo, 50), new RodState(ContentSnapshot.WoodRod, 88)]) &&
                opened.Journal.AutoDeviceDurability == 90 && opened.Journal.Pity == new PityState(4, 5, 6, 7) &&
                opened.Journal.Story.CompletedChapters.Contains(StoryCatalog.Ch1Id) &&
                opened.Journal.Story.SiteProgress["lake"].ManualCatches == 3 &&
                opened.Journal.Orders is { Day: "", Orders.Count: 0, Stamps.Count: 0 },
                "Rev3 migration preserves progress and initializes empty orders");
            var rev4Again = ModStorage.Open(content);
            Require(!rev4Again.ReadOnly && rev4Again.Journal.Revision == 5 && rev4Again.HasRev3Backup &&
                rev4Again.Journal.Inventory.Count == 4, "Rev4 reload does not re-migrate");
            var rev4Damaged = "{\"Version\":2,\"Revision\":4,\"Broken\":true}"u8.ToArray();
            File.WriteAllBytes(file, rev4Damaged);
            opened = ModStorage.Open(content);
            Require(opened.ReadOnly && opened.HasRev3Backup, "Rev4 damage exposes rev3 backup");
            opened = ModStorage.Recover("rev3", content);
            Require(!opened.ReadOnly && opened.Journal.Revision == 5 &&
                opened.Journal.Inventory.Select(f => f.Id).ToHashSet().SetEquals([rev3Legacy, rev3Manual, rev3Auto, rev3Custom]) &&
                opened.Journal.Inventory.Single(f => f.Id == rev3Custom).Origin == FishOrigin.Custom &&
                opened.Journal.Coins == 777, "Recovery from rev3 backup re-migrates to Rev4");
            Console.WriteLine("PASS v4 migration (empty/single/30/1000/overflow/rev3 origin), duplicates, placeholders, backup/write failure, read-only, capacity, codex history, recovery");
        }
        finally
        {
            ExtensionValue.Current = previous;
            root.Delete(true);
        }
    }

    sealed class ScriptedZero : Random
    {
        public override int Next(int minValue, int maxValue) => minValue;
        public override int Next(int maxValue) => maxValue == 200 ? 1 : 0;
        public override double NextDouble() => .5;
    }
}
