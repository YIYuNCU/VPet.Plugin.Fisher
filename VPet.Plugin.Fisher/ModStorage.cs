using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using VPet_Simulator.Windows.Interface;

namespace VPet.Plugin.Fisher;

internal sealed class JournalReadOnlyException(string message) : IOException(message);
internal sealed class JournalFullException() : InvalidOperationException(JournalMessages.Full);
internal sealed class TradeRejectedException(string code) : InvalidOperationException(code);

internal static class ModStorage
{
    static readonly object writer = new();
    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    const string FileName = "journal.json";
    const string RollingBackupName = "journal.json.bak";
    const string V1BackupName = "journal.v1.backup.json";
    const string Rev1BackupName = "journal.v2r1.backup.json";
    internal const string Rev2BackupName = "journal.v2r2.backup.json";
    internal const string Rev3BackupName = "journal.rev3.backup.json";
    internal const string Rev4BackupName = "journal.rev4.backup.json";

    static string Folder => ExtensionValue.GetMODStorage("Fisher");
    static string JournalPath(string folder) => Path.Combine(folder, FileName);
    static string AutoBackupPath(string folder) => Path.Combine(folder, RollingBackupName);
    static string V1BackupPath(string folder) => Path.Combine(folder, V1BackupName);
    static string Rev1BackupPath(string folder) => Path.Combine(folder, Rev1BackupName);
    internal static string Rev2BackupPath(string folder) => Path.Combine(folder, Rev2BackupName);
    internal static string Rev3BackupPath(string folder) => Path.Combine(folder, Rev3BackupName);
    internal static string Rev4BackupPath(string folder) => Path.Combine(folder, Rev4BackupName);
    static string TempPath(string folder) => Path.Combine(folder, FileName + ".tmp");

    static bool JsonError(Exception e) =>
        e is JsonException or InvalidDataException or IOException or UnauthorizedAccessException or NotSupportedException;

    static string ReasonKey(Exception e) => e is JsonException or InvalidDataException
        ? JournalMessages.ParseFailed : JournalMessages.ValidationFailed;

    internal static bool ValidSpecies(string id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 129) return false;
        if (id.Length == 2) return id[0] is >= '0' and <= '2' && id[1] is >= '0' and <= '9';
        return id.IndexOf(':') is > 0 and <= 80 && !id.StartsWith("core.", StringComparison.Ordinal) &&
            Regex.IsMatch(id, @"\A[a-z][a-z0-9_-]{0,30}(\.[a-z][a-z0-9_-]{0,30})+:[a-z][a-z0-9_-]{0,47}\z");
    }

    static void ValidateStory(StoryState story)
    {
        const int Limit = 100_000;
        if (story == null || story.CompletedChapters == null || story.SeenEvents == null ||
            story.ClaimedRewards == null || story.Collectibles == null || story.SiteProgress == null ||
            story.PendingNotices == null)
            throw new InvalidDataException();
        if (story.CompletedChapters.Count > Limit || story.SeenEvents.Count > Limit ||
            story.ClaimedRewards.Count > Limit || story.Collectibles.Count > Limit ||
            story.SiteProgress.Count > Limit || story.PendingNotices.Count > Limit)
            throw new InvalidDataException();
        static void ValidateIds(HashSet<string> ids)
        {
            foreach (var id in ids)
                if (string.IsNullOrWhiteSpace(id)) throw new InvalidDataException();
        }
        ValidateIds(story.CompletedChapters);
        ValidateIds(story.SeenEvents);
        ValidateIds(story.ClaimedRewards);
        ValidateIds(story.Collectibles);
        foreach (var pair in story.SiteProgress)
        {
            if (!JournalRules.ValidSiteId(pair.Key) || pair.Value == null) throw new InvalidDataException();
            var progress = pair.Value;
            if (progress.CaughtSpecies == null || progress.CaughtSpecies.Count > Limit ||
                progress.ManualCatches < 0 || progress.ManualCatches > 1_000_000_000 ||
                progress.ManualRareCatches < 0 || progress.ManualRareCatches > 1_000_000_000 ||
                progress.HighTideCatches < 0 || progress.HighTideCatches > 1_000_000_000 ||
                progress.LowTideCatches < 0 || progress.LowTideCatches > 1_000_000_000 ||
                progress.SoldFishCount < 0 || progress.SoldFishCount > 1_000_000_000)
                throw new InvalidDataException();
            foreach (var speciesId in progress.CaughtSpecies)
                if (string.IsNullOrWhiteSpace(speciesId))
                    throw new InvalidDataException();
        }
        foreach (var notice in story.PendingNotices)
            if (notice == null || string.IsNullOrWhiteSpace(notice.Id) || string.IsNullOrWhiteSpace(notice.Kind) ||
                notice.At == default)
                throw new InvalidDataException();
    }

    static void ValidateMultiplayer(MultiplayerState state)
    {
        const int HistoryLimit = 50;
        const int SettledLimit = 128;
        if (state == null || state.Items == null || state.Stats == null || state.History == null ||
            state.SettledMatchIds == null)
            throw new InvalidDataException();
        if (state.Items.Count > MatchItems.All.Length) throw new InvalidDataException();
        foreach (var pair in state.Items)
        {
            if (!MatchItems.IsValidId(pair.Key) || pair.Value < 0 || pair.Value > MatchItems.MaxStockPerItem)
                throw new InvalidDataException();
        }
        var stats = state.Stats;
        const long ScoreLimit = 1_000_000_000_000_000L;
        if (stats.Matches < 0 || stats.Matches > 1_000_000_000 || stats.Wins < 0 || stats.Wins > stats.Matches ||
            stats.TotalScore < 0 || stats.TotalScore > ScoreLimit || stats.BestScore < 0 ||
            stats.BestScore > stats.TotalScore || stats.BestCatchGrams < 0 || stats.BestCatchGrams > 1_000_000_000)
            throw new InvalidDataException();
        if (state.History.Count > HistoryLimit) throw new InvalidDataException();
        foreach (var entry in state.History)
        {
            if (entry == null || string.IsNullOrWhiteSpace(entry.MatchId) || entry.MatchId.Length > 64 ||
                entry.At == default || !MatchConfig.AllowedSites.Contains(entry.SiteId) ||
                !MatchConfig.AllowedDurations.Contains(entry.DurationMinutes) ||
                entry.OpponentCount is < 1 or > 3 || entry.Rank is < 1 or > 4 ||
                entry.Score < 0 || entry.Fee < 0 || entry.Prize < 0)
                throw new InvalidDataException();
        }
        if (state.SettledMatchIds.Count > SettledLimit) throw new InvalidDataException();
        var settled = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in state.SettledMatchIds)
        {
            if (string.IsNullOrWhiteSpace(id) || id.Length > 64 || !settled.Add(id))
                throw new InvalidDataException();
        }
    }

    static void Validate(Journal journal)
    {
        if (journal is not { Version: Journal.CurrentVersion, Revision: Journal.CurrentRevision } ||
            journal.SaveId == Guid.Empty || journal.Sequence < 0 || journal.UpdatedAt == default ||
            journal.Inventory == null || journal.Codex == null || journal.UnlockedSites == null ||
            journal.Rods == null || journal.BaitUses == null || journal.Pity == null || journal.Transactions == null ||
            journal.Story == null || journal.Orders == null || journal.Multiplayer == null ||
            journal.Coins < 0 || journal.Experience < 0)
            throw new InvalidDataException();
        ValidateStory(journal.Story);
        if (!OrderEngine.Validate(journal.Orders)) throw new InvalidDataException();
        ValidateMultiplayer(journal.Multiplayer);
        if (journal.UnlockedSites.Count == 0 || journal.UnlockedSites.Distinct().Count() != journal.UnlockedSites.Count ||
            journal.UnlockedSites.Any(s => !JournalRules.ValidSiteId(s)))
            throw new InvalidDataException();
        var rodIds = new HashSet<string>();
        foreach (var rod in journal.Rods)
        {
            if (rod == null || string.IsNullOrWhiteSpace(rod.Id) || !rodIds.Add(rod.Id) ||
                rod.Durability < 0 || rod.Durability > 1_000_000)
                throw new InvalidDataException();
        }
        foreach (var pair in journal.BaitUses)
        {
            if (string.IsNullOrWhiteSpace(pair.Key) || pair.Value < 0 || pair.Value > 1_000_000_000)
                throw new InvalidDataException();
        }
        if (journal.AutoDeviceDurability is < 0 or > 1_000_000) throw new InvalidDataException();
        if (journal.Pity is not { } pity || pity.Rare < 0 || pity.Epic < 0 || pity.Legendary < 0 || pity.Boss < 0 ||
            pity.Rare > 10_000_000 || pity.Epic > 10_000_000 || pity.Legendary > 10_000_000 || pity.Boss > 10_000_000)
            throw new InvalidDataException();
        if (journal.ActiveRound is { } active &&
            (active.RoundId == Guid.Empty || string.IsNullOrWhiteSpace(active.RodId) ||
             string.IsNullOrWhiteSpace(active.BaitId) || active.WearApplied < 0 || active.StartedAt == default))
            throw new InvalidDataException();
        if (journal.Transactions.Count > 4096) throw new InvalidDataException();
        foreach (var tr in journal.Transactions)
        {
            if (tr == null || tr.Id == Guid.Empty || string.IsNullOrWhiteSpace(tr.Kind) || tr.At == default)
                throw new InvalidDataException();
        }
        var ids = new HashSet<Guid>();
        foreach (var fish in journal.Inventory)
        {
            if (fish == null || fish.Id == Guid.Empty || !ValidSpecies(fish.SpeciesId) || fish.Grams <= 0 ||
                fish.CaughtAt == default || !Enum.IsDefined(fish.Origin) || !Enum.IsDefined(fish.Location) ||
                fish.PriceAtCatch < 0 ||
                (!string.IsNullOrEmpty(fish.CaughtSiteId) && !JournalRules.ValidSiteId(fish.CaughtSiteId)) ||
                !ids.Add(fish.Id))
                throw new InvalidDataException();
        }
        var species = new HashSet<string>();
        var codex = new Dictionary<string, CodexEntry>();
        foreach (var entry in journal.Codex)
        {
            if (entry == null || !ValidSpecies(entry.SpeciesId) || !species.Add(entry.SpeciesId) ||
                entry.Count < 0 || entry.ShinyCount < 0 || !entry.Encountered ||
                (entry.RecordAt is { } recordAt && recordAt == default))
                throw new InvalidDataException();
            if (entry.Count == 0)
            {
                if (entry.MaxGrams != 0 || entry.ShinyCount != 0 || entry.FirstCaughtAt != default || entry.RecordAt != null)
                    throw new InvalidDataException();
            }
            else if (entry.MaxGrams <= 0 || entry.FirstCaughtAt == default || entry.ShinyCount > entry.Count)
                throw new InvalidDataException();
            codex[entry.SpeciesId] = entry;
        }
        foreach (var group in journal.Inventory.Where(f => f.Origin != FishOrigin.Custom).GroupBy(f => f.SpeciesId))
        {
            if (!codex.TryGetValue(group.Key, out var entry) || entry.Count < group.Count() ||
                entry.MaxGrams < group.Max(f => f.Grams) || entry.ShinyCount < group.Count(f => f.Shiny))
                throw new InvalidDataException();
        }
    }

    static bool Same(Journal a, Journal b) =>
        JsonSerializer.SerializeToUtf8Bytes(a, Json).AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(b, Json));

    static (int Version, int? Revision) ReadHeader(byte[] bytes)
    {
        using var document = JsonDocument.Parse(bytes);
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException();
        if (!document.RootElement.TryGetProperty("Version", out var version) ||
            version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var value))
            throw new InvalidDataException();
        int? revision = null;
        if (document.RootElement.TryGetProperty("Revision", out var declared) &&
            declared.ValueKind == JsonValueKind.Number && declared.TryGetInt32(out var number))
            revision = number;
        return (value, revision);
    }

    static Journal ParseV2(byte[] bytes)
    {
        using (var document = JsonDocument.Parse(bytes))
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.TryGetProperty("Story", out _) ||
                !document.RootElement.TryGetProperty("Orders", out _) ||
                !document.RootElement.TryGetProperty("Multiplayer", out _))
                throw new InvalidDataException();
        }
        var journal = JsonSerializer.Deserialize<Journal>(bytes, Json);
        if (journal == null) throw new InvalidDataException();
        Validate(journal);
        return journal;
    }

    // Exact 0.6.0 revision-1 schema. Converted to revision 2 after an independent backup.
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    sealed class JournalV2R1
    {
        public int Version { get; set; }
        public int Revision { get; set; }
        public Guid SaveId { get; set; }
        public long Sequence { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
        public List<FishV2R1> Inventory { get; set; }
        public List<CodexEntry> Codex { get; set; }
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    sealed class FishV2R1
    {
        public Guid Id { get; set; }
        public string SpeciesId { get; set; }
        public int Grams { get; set; }
        public DateTimeOffset CaughtAt { get; set; }
        public bool Shiny { get; set; }
        public FishOrigin Origin { get; set; }
        public FishLocation Location { get; set; }
        public bool Locked { get; set; }
    }

    static void ValidateV2R1(JournalV2R1 journal)
    {
        if (journal == null || journal.Version != 2 || journal.Revision != 1 || journal.SaveId == Guid.Empty ||
            journal.Sequence < 0 || journal.UpdatedAt == default || journal.Inventory == null || journal.Codex == null)
            throw new InvalidDataException();
        var ids = new HashSet<Guid>();
        foreach (var fish in journal.Inventory)
        {
            if (fish == null || fish.Id == Guid.Empty || !ValidSpecies(fish.SpeciesId) || fish.Grams <= 0 ||
                fish.CaughtAt == default || !Enum.IsDefined(fish.Origin) || !Enum.IsDefined(fish.Location) ||
                !ids.Add(fish.Id))
                throw new InvalidDataException();
        }
        var species = new HashSet<string>();
        var codex = new Dictionary<string, CodexEntry>();
        foreach (var entry in journal.Codex)
        {
            if (entry == null || !ValidSpecies(entry.SpeciesId) || !species.Add(entry.SpeciesId) ||
                entry.Count <= 0 || entry.MaxGrams <= 0 || entry.FirstCaughtAt == default ||
                entry.ShinyCount < 0 || entry.ShinyCount > entry.Count)
                throw new InvalidDataException();
            codex[entry.SpeciesId] = entry;
        }
        foreach (var group in journal.Inventory.Where(f => f.Origin != FishOrigin.Custom).GroupBy(f => f.SpeciesId))
        {
            if (!codex.TryGetValue(group.Key, out var entry) || entry.Count < group.Count() ||
                entry.MaxGrams < group.Max(f => f.Grams) || entry.ShinyCount < group.Count(f => f.Shiny))
                throw new InvalidDataException();
        }
    }

    static JournalV2R1 ParseV2R1(byte[] bytes)
    {
        var journal = JsonSerializer.Deserialize<JournalV2R1>(bytes, Json);
        ValidateV2R1(journal);
        return journal;
    }

    static Journal ConvertV2R1(JournalV2R1 old, ContentSnapshot snapshot)
    {
        // Revision migrations preserve each fish's Origin; never convert 0.7.x+ fish to Legacy.
        var inventory = old.Inventory.Select(f =>
        {
            var def = snapshot?.Fish.FirstOrDefault(x => x.SaveId == f.SpeciesId);
            long price = f.Origin == FishOrigin.Legacy ? 0 : Economy.Price(def, f.Grams, f.Shiny, f.Origin);
            return new FishInstance(f.Id, f.SpeciesId, f.Grams, f.CaughtAt, f.Shiny, f.Origin, f.Location, f.Locked,
                price, "");
        }).ToList();
        var codex = old.Codex.Select(c => new CodexEntry(c.SpeciesId, c.Count, c.MaxGrams, c.FirstCaughtAt,
            c.ShinyCount, true, c.Count > 0 ? c.FirstCaughtAt : null)).ToList();
        return new Journal
        {
            Version = Journal.CurrentVersion,
            Revision = Journal.CurrentRevision,
            SaveId = old.SaveId,
            Sequence = old.Sequence,
            UpdatedAt = old.UpdatedAt,
            Inventory = inventory,
            Codex = codex,
            Coins = 0,
            Experience = 0,
            UnlockedSites = ["lake"],
            Rods = [new(ContentSnapshot.Bamboo, 60)],
            AutoDeviceDurability = null,
            BaitUses = new() { [ContentSnapshot.Bread] = 30 },
            Pity = new(),
            Transactions = [],
            Story = new()
        };
    }

    // Exact 0.7.0 revision-2 schema. Converted to revision 3 after an independent backup.
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    sealed class JournalV2R2
    {
        public int Version { get; set; }
        public int Revision { get; set; }
        public Guid SaveId { get; set; }
        public long Sequence { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
        public List<FishV2R2> Inventory { get; set; }
        public List<CodexV2R2> Codex { get; set; }
        public long Coins { get; set; }
        public long Experience { get; set; }
        public List<string> UnlockedSites { get; set; }
        public List<RodState> Rods { get; set; }
        public int? AutoDeviceDurability { get; set; }
        public Dictionary<string, int> BaitUses { get; set; }
        public PityState Pity { get; set; }
        public RoundStage ActiveRound { get; set; }
        public List<TransactionRecord> Transactions { get; set; }
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    sealed class FishV2R2
    {
        public Guid Id { get; set; }
        public string SpeciesId { get; set; }
        public int Grams { get; set; }
        public DateTimeOffset CaughtAt { get; set; }
        public bool Shiny { get; set; }
        public FishOrigin Origin { get; set; }
        public FishLocation Location { get; set; }
        public bool Locked { get; set; }
        public long PriceAtCatch { get; set; }
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    sealed class CodexV2R2
    {
        public string SpeciesId { get; set; }
        public int Count { get; set; }
        public int MaxGrams { get; set; }
        public DateTimeOffset FirstCaughtAt { get; set; }
        public int ShinyCount { get; set; }
    }

    static void ValidateV2R2(JournalV2R2 journal)
    {
        if (journal == null || journal.Version != 2 || journal.Revision != 2 || journal.SaveId == Guid.Empty ||
            journal.Sequence < 0 || journal.UpdatedAt == default || journal.Inventory == null || journal.Codex == null ||
            journal.UnlockedSites == null || journal.Rods == null || journal.BaitUses == null ||
            journal.Pity == null || journal.Transactions == null || journal.Coins < 0 || journal.Experience < 0)
            throw new InvalidDataException();
        if (journal.UnlockedSites.Count == 0 || journal.UnlockedSites.Distinct().Count() != journal.UnlockedSites.Count ||
            journal.UnlockedSites.Any(s => !JournalRules.ValidSiteId(s)))
            throw new InvalidDataException();
        var rodIds = new HashSet<string>();
        foreach (var rod in journal.Rods)
        {
            if (rod == null || string.IsNullOrWhiteSpace(rod.Id) || !rodIds.Add(rod.Id) ||
                rod.Durability < 0 || rod.Durability > 1_000_000)
                throw new InvalidDataException();
        }
        foreach (var pair in journal.BaitUses)
        {
            if (string.IsNullOrWhiteSpace(pair.Key) || pair.Value < 0 || pair.Value > 1_000_000_000)
                throw new InvalidDataException();
        }
        if (journal.AutoDeviceDurability is < 0 or > 1_000_000) throw new InvalidDataException();
        if (journal.Pity is not { } pity || pity.Rare < 0 || pity.Epic < 0 || pity.Legendary < 0 || pity.Boss < 0 ||
            pity.Rare > 10_000_000 || pity.Epic > 10_000_000 || pity.Legendary > 10_000_000 || pity.Boss > 10_000_000)
            throw new InvalidDataException();
        if (journal.ActiveRound is { } active &&
            (active.RoundId == Guid.Empty || string.IsNullOrWhiteSpace(active.RodId) ||
             string.IsNullOrWhiteSpace(active.BaitId) || active.WearApplied < 0 || active.StartedAt == default))
            throw new InvalidDataException();
        if (journal.Transactions.Count > 4096) throw new InvalidDataException();
        foreach (var tr in journal.Transactions)
        {
            if (tr == null || tr.Id == Guid.Empty || string.IsNullOrWhiteSpace(tr.Kind) || tr.At == default)
                throw new InvalidDataException();
        }
        var ids = new HashSet<Guid>();
        foreach (var fish in journal.Inventory)
        {
            if (fish == null || fish.Id == Guid.Empty || !ValidSpecies(fish.SpeciesId) || fish.Grams <= 0 ||
                fish.CaughtAt == default || !Enum.IsDefined(fish.Origin) || !Enum.IsDefined(fish.Location) ||
                fish.PriceAtCatch < 0 || !ids.Add(fish.Id))
                throw new InvalidDataException();
        }
        var species = new HashSet<string>();
        var codex = new Dictionary<string, CodexV2R2>();
        foreach (var entry in journal.Codex)
        {
            if (entry == null || !ValidSpecies(entry.SpeciesId) || !species.Add(entry.SpeciesId) ||
                entry.Count <= 0 || entry.MaxGrams <= 0 || entry.FirstCaughtAt == default ||
                entry.ShinyCount < 0 || entry.ShinyCount > entry.Count)
                throw new InvalidDataException();
            codex[entry.SpeciesId] = entry;
        }
        foreach (var group in journal.Inventory.Where(f => f.Origin != FishOrigin.Custom).GroupBy(f => f.SpeciesId))
        {
            if (!codex.TryGetValue(group.Key, out var entry) || entry.Count < group.Count() ||
                entry.MaxGrams < group.Max(f => f.Grams) || entry.ShinyCount < group.Count(f => f.Shiny))
                throw new InvalidDataException();
        }
    }

    static JournalV2R2 ParseV2R2(byte[] bytes)
    {
        var journal = JsonSerializer.Deserialize<JournalV2R2>(bytes, Json);
        ValidateV2R2(journal);
        return journal;
    }

    static Journal ConvertV2R2(JournalV2R2 old)
    {
        // Revision migrations preserve each fish's Origin; never convert 0.7.x+ fish to Legacy.
        var inventory = old.Inventory.Select(f => new FishInstance(f.Id, f.SpeciesId, f.Grams, f.CaughtAt, f.Shiny,
            f.Origin, f.Location, f.Locked, f.PriceAtCatch, "")).ToList();
        var codex = old.Codex.Select(c => new CodexEntry(c.SpeciesId, c.Count, c.MaxGrams, c.FirstCaughtAt,
            c.ShinyCount, true, c.Count > 0 ? c.FirstCaughtAt : null)).ToList();
        return new Journal
        {
            Version = Journal.CurrentVersion,
            Revision = Journal.CurrentRevision,
            SaveId = old.SaveId,
            Sequence = old.Sequence,
            UpdatedAt = old.UpdatedAt,
            Inventory = inventory,
            Codex = codex,
            Coins = old.Coins,
            Experience = old.Experience,
            UnlockedSites = old.UnlockedSites.ToList(),
            Rods = old.Rods.Select(r => new RodState(r.Id, r.Durability)).ToList(),
            AutoDeviceDurability = old.AutoDeviceDurability,
            BaitUses = new Dictionary<string, int>(old.BaitUses),
            Pity = new PityState(old.Pity.Rare, old.Pity.Epic, old.Pity.Legendary, old.Pity.Boss),
            ActiveRound = old.ActiveRound,
            Transactions = old.Transactions.ToList(),
            Story = new()
        };
    }

    // Exact 0.7.2-0.7.4 revision-3 schema. Converted to revision 4 after an independent
    // journal.rev3.backup.json backup; every fish keeps its Origin and existing fields.
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    sealed class JournalV2R3
    {
        public int Version { get; set; }
        public int Revision { get; set; }
        public Guid SaveId { get; set; }
        public long Sequence { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
        public List<FishInstance> Inventory { get; set; }
        public List<CodexEntry> Codex { get; set; }
        public long Coins { get; set; }
        public long Experience { get; set; }
        public List<string> UnlockedSites { get; set; }
        public List<RodState> Rods { get; set; }
        public int? AutoDeviceDurability { get; set; }
        public Dictionary<string, int> BaitUses { get; set; }
        public PityState Pity { get; set; }
        public RoundStage ActiveRound { get; set; }
        public List<TransactionRecord> Transactions { get; set; }
        public StoryState Story { get; set; }
    }

    static Journal ConvertV2R3(JournalV2R3 old)
    {
        return new Journal
        {
            Version = Journal.CurrentVersion,
            Revision = Journal.CurrentRevision,
            SaveId = old.SaveId,
            Sequence = old.Sequence,
            UpdatedAt = old.UpdatedAt,
            Inventory = old.Inventory.Select(f => f with { }).ToList(),
            Codex = old.Codex.Select(c => c with { }).ToList(),
            Coins = old.Coins,
            Experience = old.Experience,
            UnlockedSites = old.UnlockedSites.ToList(),
            Rods = old.Rods.Select(r => new RodState(r.Id, r.Durability)).ToList(),
            AutoDeviceDurability = old.AutoDeviceDurability,
            BaitUses = new Dictionary<string, int>(old.BaitUses),
            Pity = new PityState(old.Pity.Rare, old.Pity.Epic, old.Pity.Legendary, old.Pity.Boss),
            ActiveRound = old.ActiveRound,
            Transactions = old.Transactions.ToList(),
            Story = old.Story,
            Orders = new OrderState()
        };
    }

    static JournalV2R3 ParseV2R3(byte[] bytes)
    {
        var old = JsonSerializer.Deserialize<JournalV2R3>(bytes, Json);
        if (old == null || old.Version != 2 || old.Revision != 3) throw new InvalidDataException();
        var candidate = ConvertV2R3(old);
        Validate(candidate);
        return old;
    }

    // Exact 1.0.0-1.0.13 revision-4 schema. Converted to revision 5 after an independent
    // journal.rev4.backup.json backup; multiplayer starts empty and every prior field is preserved.
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    sealed class JournalV2R4
    {
        public int Version { get; set; }
        public int Revision { get; set; }
        public Guid SaveId { get; set; }
        public long Sequence { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
        public List<FishInstance> Inventory { get; set; }
        public List<CodexEntry> Codex { get; set; }
        public long Coins { get; set; }
        public long Experience { get; set; }
        public List<string> UnlockedSites { get; set; }
        public List<RodState> Rods { get; set; }
        public int? AutoDeviceDurability { get; set; }
        public Dictionary<string, int> BaitUses { get; set; }
        public PityState Pity { get; set; }
        public RoundStage ActiveRound { get; set; }
        public List<TransactionRecord> Transactions { get; set; }
        public StoryState Story { get; set; }
        public OrderState Orders { get; set; }
    }

    static Journal ConvertV2R4(JournalV2R4 old)
    {
        return new Journal
        {
            Version = Journal.CurrentVersion,
            Revision = Journal.CurrentRevision,
            SaveId = old.SaveId,
            Sequence = old.Sequence,
            UpdatedAt = old.UpdatedAt,
            Inventory = old.Inventory.Select(f => f with { }).ToList(),
            Codex = old.Codex.Select(c => c with { }).ToList(),
            Coins = old.Coins,
            Experience = old.Experience,
            UnlockedSites = old.UnlockedSites.ToList(),
            Rods = old.Rods.Select(r => new RodState(r.Id, r.Durability)).ToList(),
            AutoDeviceDurability = old.AutoDeviceDurability,
            BaitUses = new Dictionary<string, int>(old.BaitUses),
            Pity = new PityState(old.Pity.Rare, old.Pity.Epic, old.Pity.Legendary, old.Pity.Boss),
            ActiveRound = old.ActiveRound,
            Transactions = old.Transactions.ToList(),
            Story = old.Story,
            Orders = old.Orders,
            Multiplayer = new MultiplayerState()
        };
    }

    static JournalV2R4 ParseV2R4(byte[] bytes)
    {
        var old = JsonSerializer.Deserialize<JournalV2R4>(bytes, Json);
        if (old == null || old.Version != 2 || old.Revision != 4) throw new InvalidDataException();
        var candidate = ConvertV2R4(old);
        Validate(candidate);
        return old;
    }

    static void WriteAtomic(string folder, Journal journal)
    {
        Validate(journal);
        var file = JournalPath(folder);
        var temp = TempPath(folder);
        var backup = AutoBackupPath(folder);
        try
        {
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(journal, Json));
            var staged = ParseV2(File.ReadAllBytes(temp));
            if (!Same(staged, journal)) throw new InvalidDataException();
            if (File.Exists(file)) File.Replace(temp, file, backup);
            else File.Move(temp, file);
            var written = ParseV2(File.ReadAllBytes(file));
            if (!Same(written, journal)) throw new InvalidDataException();
        }
        catch
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            throw;
        }
    }

    static JournalOpen Failed(string reason, string folder)
    {
        bool rolling = false, v1 = false, rev = false, rev2 = false, rev3 = false, rev4 = false;
        try
        {
            rolling = File.Exists(AutoBackupPath(folder));
            v1 = File.Exists(V1BackupPath(folder));
            rev = File.Exists(Rev1BackupPath(folder));
            rev2 = File.Exists(Rev2BackupPath(folder));
            rev3 = File.Exists(Rev3BackupPath(folder));
            rev4 = File.Exists(Rev4BackupPath(folder));
        }
        catch { }
        return JournalOpen.Failed(reason, rolling, v1, rev, rev2, rev3, rev4);
    }

    internal static JournalOpen Open(ContentSnapshot snapshot = null)
    {
        lock (writer) return OpenUnlocked(snapshot);
    }

    static bool Exists(string path) { try { return File.Exists(path); } catch { return false; } }

    static JournalOpen OpenUnlocked(ContentSnapshot snapshot)
    {
        string folder;
        try { folder = Folder; } catch { return JournalOpen.Failed(JournalMessages.ValidationFailed, false, false); }
        try
        {
            Directory.CreateDirectory(folder);
            var file = JournalPath(folder);
            bool rolling = File.Exists(AutoBackupPath(folder));
            bool v1 = File.Exists(V1BackupPath(folder));
            bool rev = File.Exists(Rev1BackupPath(folder));
            bool rev2 = File.Exists(Rev2BackupPath(folder));
            bool rev3 = File.Exists(Rev3BackupPath(folder));
            bool rev4 = File.Exists(Rev4BackupPath(folder));
            if (!File.Exists(file))
                return new(new Journal(), false, "", null, rolling, v1, rev, rev2, rev3, rev4);

            var bytes = File.ReadAllBytes(file);
            (int version, int? revision) header;
            try { header = ReadHeader(bytes); }
            catch (Exception e) when (JsonError(e))
            {
                return JournalOpen.Failed(ReasonKey(e), rolling, v1, rev, rev2, rev3, rev4);
            }
            if (header.version == 1)
                return MigrateUnlocked(folder, bytes, snapshot, rolling, v1, rev, rev2, rev3, rev4);
            if (header.version == 2)
            {
                if (header.revision is > Journal.CurrentRevision)
                    return JournalOpen.Failed(JournalMessages.Future, rolling, v1, rev, rev2, rev3, rev4);
                if (header.revision == 1)
                    return MigrateRevisionUnlocked(folder, bytes, snapshot, rolling, v1, rev, rev2, rev3, rev4);
                if (header.revision == 2)
                    return MigrateV2R2Unlocked(folder, bytes, rolling, v1, rev, rev2, rev3, rev4);
                if (header.revision == 3)
                    return MigrateV2R3Unlocked(folder, bytes, rolling, v1, rev, rev2, rev3, rev4);
                if (header.revision == 4)
                    return MigrateV2R4Unlocked(folder, bytes, rolling, v1, rev, rev2, rev3, rev4);
                if (header.revision != Journal.CurrentRevision)
                    return JournalOpen.Failed(JournalMessages.ValidationFailed, rolling, v1, rev, rev2, rev3, rev4);
                try
                {
                    var journal = ParseV2(bytes);
                    return new(journal, false, "", null, rolling, v1, rev, rev2, rev3, rev4);
                }
                catch (Exception e) when (JsonError(e))
                {
                    return JournalOpen.Failed(ReasonKey(e), rolling, v1, rev, rev2, rev3, rev4);
                }
            }
            if (header.version > Journal.CurrentVersion)
                return JournalOpen.Failed(JournalMessages.Future, rolling, v1, rev, rev2, rev3, rev4);
            return JournalOpen.Failed(JournalMessages.ValidationFailed, rolling, v1, rev, rev2, rev3, rev4);
        }
        catch (Exception e) when (JsonError(e))
        {
            return Failed(ReasonKey(e), folder);
        }
    }

    static bool WriteIndependentBackup(string backupPath, byte[] originalBytes)
    {
        if (File.Exists(backupPath))
            return File.ReadAllBytes(backupPath).AsSpan().SequenceEqual(originalBytes);
        var temp = backupPath + ".tmp";
        try
        {
            File.WriteAllBytes(temp, originalBytes);
            File.Move(temp, backupPath);
            return true;
        }
        catch
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            throw;
        }
    }

    static JournalOpen MigrateRevisionUnlocked(string folder, byte[] originalBytes, ContentSnapshot snapshot,
        bool rolling, bool v1, bool rev, bool rev2, bool rev3, bool rev4)
    {
        Journal journal;
        try
        {
            var old = ParseV2R1(originalBytes);
            journal = ConvertV2R1(old, snapshot);
        }
        catch (Exception e) when (JsonError(e))
        {
            return JournalOpen.Failed(ReasonKey(e), rolling, v1, rev, rev2, rev3, rev4);
        }
        var backupPath = Rev1BackupPath(folder);
        try
        {
            if (!WriteIndependentBackup(backupPath, originalBytes))
                return JournalOpen.Failed(JournalMessages.BackupConflict, rolling, v1, rev, rev2, rev3, rev4);
        }
        catch (Exception e) when (JsonError(e))
        {
            return JournalOpen.Failed(JournalMessages.RevisionBackupFailed, rolling, v1, rev, rev2, rev3, rev4);
        }
        try { WriteAtomic(folder, journal); }
        catch (Exception e) when (JsonError(e))
        {
            try
            {
                var file = JournalPath(folder);
                if (File.Exists(file) && !File.ReadAllBytes(file).AsSpan().SequenceEqual(originalBytes))
                    File.WriteAllBytes(file, originalBytes);
            }
            catch { }
            return JournalOpen.Failed(JournalMessages.RevisionMigrationFailed, rolling, v1, rev, rev2, rev3, rev4);
        }
        return new JournalOpen(journal, false, "", null, File.Exists(AutoBackupPath(folder)),
            File.Exists(V1BackupPath(folder)), File.Exists(Rev1BackupPath(folder)), File.Exists(Rev2BackupPath(folder)),
            File.Exists(Rev3BackupPath(folder)), File.Exists(Rev4BackupPath(folder)));
    }

    static JournalOpen MigrateV2R2Unlocked(string folder, byte[] originalBytes, bool rolling, bool v1, bool rev,
        bool rev2, bool rev3, bool rev4)
    {
        Journal journal;
        try
        {
            journal = ConvertV2R2(ParseV2R2(originalBytes));
        }
        catch (Exception e) when (JsonError(e))
        {
            return JournalOpen.Failed(ReasonKey(e), rolling, v1, rev, rev2, rev3, rev4);
        }
        var backupPath = Rev2BackupPath(folder);
        try
        {
            if (!WriteIndependentBackup(backupPath, originalBytes))
                return JournalOpen.Failed(JournalMessages.BackupConflict, rolling, v1, rev, rev2, rev3, rev4);
        }
        catch (Exception e) when (JsonError(e))
        {
            return JournalOpen.Failed(JournalMessages.RevisionBackupFailed, rolling, v1, rev, rev2, rev3, rev4);
        }
        try { WriteAtomic(folder, journal); }
        catch (Exception e) when (JsonError(e))
        {
            try
            {
                var file = JournalPath(folder);
                if (File.Exists(file) && !File.ReadAllBytes(file).AsSpan().SequenceEqual(originalBytes))
                    File.WriteAllBytes(file, originalBytes);
            }
            catch { }
            return JournalOpen.Failed(JournalMessages.RevisionMigrationFailed, rolling, v1, rev, rev2, rev3, rev4);
        }
        return new JournalOpen(journal, false, "", null, File.Exists(AutoBackupPath(folder)),
            File.Exists(V1BackupPath(folder)), File.Exists(Rev1BackupPath(folder)), File.Exists(Rev2BackupPath(folder)),
            File.Exists(Rev3BackupPath(folder)), File.Exists(Rev4BackupPath(folder)));
    }

    static JournalOpen MigrateV2R3Unlocked(string folder, byte[] originalBytes, bool rolling, bool v1, bool rev,
        bool rev2, bool rev3, bool rev4)
    {
        Journal journal;
        try
        {
            journal = ConvertV2R3(ParseV2R3(originalBytes));
        }
        catch (Exception e) when (JsonError(e))
        {
            return JournalOpen.Failed(ReasonKey(e), rolling, v1, rev, rev2, rev3, rev4);
        }
        var backupPath = Rev3BackupPath(folder);
        try
        {
            if (!WriteIndependentBackup(backupPath, originalBytes))
                return JournalOpen.Failed(JournalMessages.BackupConflict, rolling, v1, rev, rev2, rev3, rev4);
        }
        catch (Exception e) when (JsonError(e))
        {
            return JournalOpen.Failed(JournalMessages.RevisionBackupFailed, rolling, v1, rev, rev2, rev3, rev4);
        }
        try { WriteAtomic(folder, journal); }
        catch (Exception e) when (JsonError(e))
        {
            try
            {
                var file = JournalPath(folder);
                if (File.Exists(file) && !File.ReadAllBytes(file).AsSpan().SequenceEqual(originalBytes))
                    File.WriteAllBytes(file, originalBytes);
            }
            catch { }
            return JournalOpen.Failed(JournalMessages.RevisionMigrationFailed, rolling, v1, rev, rev2, rev3, rev4);
        }
        return new JournalOpen(journal, false, "", null, File.Exists(AutoBackupPath(folder)),
            File.Exists(V1BackupPath(folder)), File.Exists(Rev1BackupPath(folder)), File.Exists(Rev2BackupPath(folder)),
            File.Exists(Rev3BackupPath(folder)), File.Exists(Rev4BackupPath(folder)));
    }

    static JournalOpen MigrateV2R4Unlocked(string folder, byte[] originalBytes, bool rolling, bool v1, bool rev,
        bool rev2, bool rev3, bool rev4)
    {
        Journal journal;
        try
        {
            journal = ConvertV2R4(ParseV2R4(originalBytes));
        }
        catch (Exception e) when (JsonError(e))
        {
            return JournalOpen.Failed(ReasonKey(e), rolling, v1, rev, rev2, rev3, rev4);
        }
        var backupPath = Rev4BackupPath(folder);
        try
        {
            if (!WriteIndependentBackup(backupPath, originalBytes))
                return JournalOpen.Failed(JournalMessages.BackupConflict, rolling, v1, rev, rev2, rev3, rev4);
        }
        catch (Exception e) when (JsonError(e))
        {
            return JournalOpen.Failed(JournalMessages.RevisionBackupFailed, rolling, v1, rev, rev2, rev3, rev4);
        }
        try { WriteAtomic(folder, journal); }
        catch (Exception e) when (JsonError(e))
        {
            try
            {
                var file = JournalPath(folder);
                if (File.Exists(file) && !File.ReadAllBytes(file).AsSpan().SequenceEqual(originalBytes))
                    File.WriteAllBytes(file, originalBytes);
            }
            catch { }
            return JournalOpen.Failed(JournalMessages.RevisionMigrationFailed, rolling, v1, rev, rev2, rev3, rev4);
        }
        return new JournalOpen(journal, false, "", null, File.Exists(AutoBackupPath(folder)),
            File.Exists(V1BackupPath(folder)), File.Exists(Rev1BackupPath(folder)), File.Exists(Rev2BackupPath(folder)),
            File.Exists(Rev3BackupPath(folder)), File.Exists(Rev4BackupPath(folder)));
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    sealed class JournalV1
    {
        public int Version { get; set; }
        public List<FishV1> Catches { get; set; }
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    sealed class FishV1
    {
        public Guid Id { get; set; }
        public string SpeciesId { get; set; }
        public int Grams { get; set; }
        public DateTimeOffset CaughtAt { get; set; }
        public bool Shiny { get; set; }
    }

    static bool SameV1(FishV1 a, FishV1 b) =>
        a.Id == b.Id && a.SpeciesId == b.SpeciesId && a.Grams == b.Grams &&
        a.CaughtAt == b.CaughtAt && a.Shiny == b.Shiny;

    static bool BuildV1(byte[] bytes, ContentSnapshot snapshot, out Journal journal,
        out MigrationReport report, out string reason)
    {
        journal = null;
        report = null;
        reason = null;
        JournalV1 legacy;
        try { legacy = JsonSerializer.Deserialize<JournalV1>(bytes, Json); }
        catch (Exception e) when (JsonError(e))
        {
            reason = e is JsonException or InvalidDataException ? JournalMessages.ParseFailed : JournalMessages.InvalidLegacy;
            return false;
        }
        if (legacy == null || legacy.Version != 1 || legacy.Catches == null)
        {
            reason = JournalMessages.InvalidLegacy;
            return false;
        }
        var seen = new Dictionary<Guid, FishV1>();
        var unique = new List<FishV1>();
        var duplicateIds = new HashSet<Guid>();
        int duplicates = 0;
        foreach (var fish in legacy.Catches)
        {
            if (fish == null || fish.Id == Guid.Empty || !ValidSpecies(fish.SpeciesId) ||
                fish.Grams <= 0 || fish.CaughtAt == default)
            {
                reason = JournalMessages.InvalidLegacy;
                return false;
            }
            if (seen.TryGetValue(fish.Id, out var same))
            {
                if (!SameV1(same, fish))
                {
                    reason = JournalMessages.Conflict;
                    return false;
                }
                duplicates++;
                duplicateIds.Add(fish.Id);
                continue;
            }
            seen[fish.Id] = fish;
            unique.Add(fish);
        }
        var codex = unique.GroupBy(f => f.SpeciesId)
            .Select(g => new CodexEntry(g.Key, g.Count(), g.Max(f => f.Grams),
                g.Min(f => f.CaughtAt), g.Count(f => f.Shiny)))
            .ToList();
        var entries = codex.ToDictionary(c => c.SpeciesId);
        var inventory = new List<FishInstance>();
        foreach (var fish in unique)
        {
            var entry = entries[fish.SpeciesId];
            // Only the v1 -> v2 migration marks catches as Legacy.
            var original = new FishInstance(fish.Id, fish.SpeciesId, fish.Grams, fish.CaughtAt, fish.Shiny,
                FishOrigin.Legacy, FishLocation.FishBag, false, 0);
            bool first = fish.CaughtAt == entry.FirstCaughtAt;
            bool record = fish.Grams == entry.MaxGrams;
            int? rank = JournalRules.Rank(snapshot, fish.SpeciesId);
            inventory.Add(original with
            {
                Locked = JournalRules.DefaultLocked(rank, original, first, record)
            });
        }
        var created = new Journal
        {
            Version = Journal.CurrentVersion,
            Revision = Journal.CurrentRevision,
            SaveId = Guid.NewGuid(),
            Sequence = 1,
            UpdatedAt = DateTimeOffset.Now,
            Inventory = inventory,
            Codex = codex
        };
        try { Validate(created); }
        catch (InvalidDataException)
        {
            reason = JournalMessages.ValidationFailed;
            return false;
        }
        int external = inventory.Count(f => f.SpeciesId.Length > 2);
        int uninstalled = 0;
        if (snapshot != null)
        {
            var installed = snapshot.Fish.Select(f => f.SaveId).ToHashSet();
            uninstalled = inventory.Count(f => !installed.Contains(f.SpeciesId));
        }
        journal = created;
        report = new MigrationReport(legacy.Catches.Count, inventory.Count, duplicates, duplicateIds.Count,
            external, uninstalled, codex.Count,
            Math.Max(0, inventory.Count(f => f.Origin != FishOrigin.Legacy) - JournalRules.BaseCapacity));
        return true;
    }

    static JournalOpen MigrateUnlocked(string folder, byte[] originalBytes, ContentSnapshot snapshot,
        bool rolling, bool v1, bool rev, bool rev2, bool rev3, bool rev4)
    {
        if (!BuildV1(originalBytes, snapshot, out var journal, out var report, out var reason))
            return JournalOpen.Failed(reason, rolling, v1, rev, rev2, rev3, rev4);
        var backupPath = V1BackupPath(folder);
        try
        {
            if (!WriteIndependentBackup(backupPath, originalBytes))
                return JournalOpen.Failed(JournalMessages.BackupConflict, rolling, v1, rev, rev2, rev3, rev4);
        }
        catch (Exception e) when (JsonError(e))
        {
            return JournalOpen.Failed(JournalMessages.BackupFailed, rolling, v1, rev, rev2, rev3, rev4);
        }
        try { WriteAtomic(folder, journal); }
        catch (Exception e) when (JsonError(e))
        {
            try
            {
                var file = JournalPath(folder);
                if (File.Exists(file) && !File.ReadAllBytes(file).AsSpan().SequenceEqual(originalBytes))
                    File.WriteAllBytes(file, originalBytes);
            }
            catch { }
            return JournalOpen.Failed(JournalMessages.MigrationFailed, rolling, v1, rev, rev2, rev3, rev4);
        }
        return new JournalOpen(journal, false, "", report, File.Exists(AutoBackupPath(folder)),
            File.Exists(V1BackupPath(folder)), File.Exists(Rev1BackupPath(folder)), File.Exists(Rev2BackupPath(folder)),
            File.Exists(Rev3BackupPath(folder)), File.Exists(Rev4BackupPath(folder)));
    }

    public static Journal Load(ContentSnapshot snapshot = null)
    {
        var opened = Open(snapshot);
        if (opened.ReadOnly) throw new JournalReadOnlyException(opened.Reason);
        return opened.Journal;
    }

    public static void Save(Journal journal)
    {
        lock (writer)
        {
            var folder = Folder;
            Directory.CreateDirectory(folder);
            WriteAtomic(folder, journal);
        }
    }

    public static (Journal Journal, T Result) Update<T>(Func<Journal, T> change, ContentSnapshot snapshot = null,
        Guid? expectedSaveId = null, long? expectedSequence = null)
    {
        lock (writer)
        {
            var folder = Folder;
            Directory.CreateDirectory(folder);
            bool existed = File.Exists(JournalPath(folder));
            var opened = OpenUnlocked(snapshot);
            if (opened.ReadOnly) throw new JournalReadOnlyException(opened.Reason);
            var journal = opened.Journal;
            if (existed && expectedSaveId is Guid expected && journal.SaveId != expected)
                throw new InvalidDataException();
            if (expectedSequence is long expectedSeq && journal.Sequence != expectedSeq)
                throw new TradeRejectedException("存档序号已变化，请刷新状态后重试");
            var result = change(journal);
            journal.Sequence++;
            journal.UpdatedAt = DateTimeOffset.Now;
            WriteAtomic(folder, journal);
            return (journal, result);
        }
    }

    internal static void DeleteJournalFiles()
    {
        lock (writer)
        {
            string folder = Folder;
            if (!Directory.Exists(folder)) return;
            foreach (var path in Directory.GetFiles(folder, "journal*"))
                File.Delete(path);
        }
    }

    public static Journal Append(FishInstance fish, ContentSnapshot snapshot = null, Guid? expectedSaveId = null)
    {
        lock (writer)
        {
            var directory = Folder;
            bool existed = File.Exists(JournalPath(directory));
            var opened = OpenUnlocked(snapshot);
            if (opened.ReadOnly) throw new JournalReadOnlyException(opened.Reason);
            var journal = opened.Journal;
            if (existed && expectedSaveId is Guid expected && journal.SaveId != expected)
                throw new InvalidDataException();
            var existing = journal.Inventory.Find(c => c.Id == fish.Id);
            if (existing != null) return journal;
            if (fish == null || fish.Id == Guid.Empty || !ValidSpecies(fish.SpeciesId) || fish.Grams <= 0 ||
                fish.CaughtAt == default || !Enum.IsDefined(fish.Origin) || !Enum.IsDefined(fish.Location) ||
                fish.PriceAtCatch < 0 ||
                (!string.IsNullOrEmpty(fish.CaughtSiteId) && !JournalRules.ValidSiteId(fish.CaughtSiteId)))
                throw new InvalidDataException();
            if (fish.Location == FishLocation.FishBag && fish.Origin != FishOrigin.Legacy && journal.Full)
                throw new JournalFullException();

            journal.Inventory.Add(fish);
            var index = journal.Codex.FindIndex(c => c.SpeciesId == fish.SpeciesId);
            if (index < 0)
            {
                journal.Codex.Add(new CodexEntry(fish.SpeciesId, 1, fish.Grams, fish.CaughtAt,
                    fish.Shiny ? 1 : 0, true, fish.CaughtAt));
            }
            else
            {
                var entry = journal.Codex[index];
                if (entry.Count == 0)
                {
                    journal.Codex[index] = new CodexEntry(fish.SpeciesId, 1, fish.Grams, fish.CaughtAt,
                        fish.Shiny ? 1 : 0, true, fish.CaughtAt);
                }
                else
                {
                    bool record = fish.Grams > entry.MaxGrams;
                    journal.Codex[index] = entry with
                    {
                        Count = entry.Count + 1,
                        MaxGrams = Math.Max(entry.MaxGrams, fish.Grams),
                        FirstCaughtAt = entry.FirstCaughtAt == default || fish.CaughtAt < entry.FirstCaughtAt
                            ? fish.CaughtAt : entry.FirstCaughtAt,
                        ShinyCount = entry.ShinyCount + (fish.Shiny ? 1 : 0),
                        Encountered = true,
                        RecordAt = record ? fish.CaughtAt : entry.RecordAt
                    };
                }
            }
            journal.Sequence++;
            journal.UpdatedAt = DateTimeOffset.Now;
            WriteAtomic(directory, journal);
            return journal;
        }
    }

    public static Journal SetLocked(Guid id, bool locked, ContentSnapshot snapshot = null, Guid? expectedSaveId = null)
    {
        lock (writer)
        {
            var directory = Folder;
            bool existed = File.Exists(JournalPath(directory));
            var opened = OpenUnlocked(snapshot);
            if (opened.ReadOnly) throw new JournalReadOnlyException(opened.Reason);
            var journal = opened.Journal;
            if (existed && expectedSaveId is Guid expected && journal.SaveId != expected)
                throw new InvalidDataException();
            var index = journal.Inventory.FindIndex(f => f.Id == id);
            if (index < 0) throw new KeyNotFoundException();
            if (journal.Inventory[index].Locked == locked) return journal;
            journal.Inventory[index] = journal.Inventory[index] with { Locked = locked };
            journal.Sequence++;
            journal.UpdatedAt = DateTimeOffset.Now;
            WriteAtomic(directory, journal);
            return journal;
        }
    }

    public static JournalOpen Recover(string source, ContentSnapshot snapshot = null)
    {
        lock (writer)
        {
            string folder;
            try { folder = Folder; Directory.CreateDirectory(folder); }
            catch (Exception e) when (JsonError(e)) { return JournalOpen.Failed(JournalMessages.RecoveryFailed, false, false); }
            bool rolling = false, v1 = false, rev = false, rev2 = false, rev3 = false, rev4 = false;
            try
            {
                rolling = File.Exists(AutoBackupPath(folder));
                v1 = File.Exists(V1BackupPath(folder));
                rev = File.Exists(Rev1BackupPath(folder));
                rev2 = File.Exists(Rev2BackupPath(folder));
                rev3 = File.Exists(Rev3BackupPath(folder));
                rev4 = File.Exists(Rev4BackupPath(folder));
            }
            catch (Exception e) when (JsonError(e)) { return JournalOpen.Failed(JournalMessages.RecoveryFailed, false, false); }
            string sourcePath = source switch
            {
                "bak" => AutoBackupPath(folder),
                "v1" => V1BackupPath(folder),
                "rev" => Rev1BackupPath(folder),
                "rev2" => Rev2BackupPath(folder),
                "rev3" => Rev3BackupPath(folder),
                "rev4" => Rev4BackupPath(folder),
                _ => null
            };
            if (sourcePath == null || !File.Exists(sourcePath))
                return JournalOpen.Failed(JournalMessages.NoBackup, rolling, v1, rev, rev2, rev3, rev4);

            byte[] candidate;
            try
            {
                candidate = File.ReadAllBytes(sourcePath);
                (int version, int? revision) header = ReadHeader(candidate);
                if (header.version == 1)
                {
                    if (!BuildV1(candidate, snapshot, out _, out _, out var reason))
                        return JournalOpen.Failed(reason, rolling, v1, rev, rev2, rev3, rev4);
                    if (File.Exists(V1BackupPath(folder)) &&
                        !File.ReadAllBytes(V1BackupPath(folder)).AsSpan().SequenceEqual(candidate))
                        return JournalOpen.Failed(JournalMessages.BackupConflict, rolling, v1, rev, rev2, rev3, rev4);
                }
                else if (header.version == 2)
                {
                    if (header.revision is > Journal.CurrentRevision)
                        return JournalOpen.Failed(JournalMessages.Future, rolling, v1, rev, rev2, rev3, rev4);
                    if (header.revision == 1)
                    {
                        ParseV2R1(candidate);
                        if (File.Exists(Rev1BackupPath(folder)) &&
                            !File.ReadAllBytes(Rev1BackupPath(folder)).AsSpan().SequenceEqual(candidate))
                            return JournalOpen.Failed(JournalMessages.BackupConflict, rolling, v1, rev, rev2, rev3, rev4);
                    }
                    else if (header.revision == 2)
                    {
                        ParseV2R2(candidate);
                        if (File.Exists(Rev2BackupPath(folder)) &&
                            !File.ReadAllBytes(Rev2BackupPath(folder)).AsSpan().SequenceEqual(candidate))
                            return JournalOpen.Failed(JournalMessages.BackupConflict, rolling, v1, rev, rev2, rev3, rev4);
                    }
                    else if (header.revision == 3)
                    {
                        ParseV2R3(candidate);
                        if (File.Exists(Rev3BackupPath(folder)) &&
                            !File.ReadAllBytes(Rev3BackupPath(folder)).AsSpan().SequenceEqual(candidate))
                            return JournalOpen.Failed(JournalMessages.BackupConflict, rolling, v1, rev, rev2, rev3, rev4);
                    }
                    else if (header.revision == 4)
                    {
                        ParseV2R4(candidate);
                        if (File.Exists(Rev4BackupPath(folder)) &&
                            !File.ReadAllBytes(Rev4BackupPath(folder)).AsSpan().SequenceEqual(candidate))
                            return JournalOpen.Failed(JournalMessages.BackupConflict, rolling, v1, rev, rev2, rev3, rev4);
                    }
                    else if (header.revision == Journal.CurrentRevision) ParseV2(candidate);
                    else return JournalOpen.Failed(JournalMessages.ValidationFailed, rolling, v1, rev, rev2, rev3, rev4);
                }
                else if (header.version > Journal.CurrentVersion)
                    return JournalOpen.Failed(JournalMessages.Future, rolling, v1, rev, rev2, rev3, rev4);
                else
                    return JournalOpen.Failed(JournalMessages.RecoveryFailed, rolling, v1, rev, rev2, rev3, rev4);
            }
            catch (Exception e) when (JsonError(e))
            {
                return JournalOpen.Failed(JournalMessages.RecoveryFailed, rolling, v1, rev, rev2, rev3, rev4);
            }

            var file = JournalPath(folder);
            byte[] original = null;
            try { if (File.Exists(file)) original = File.ReadAllBytes(file); }
            catch (Exception e) when (JsonError(e))
            {
                return JournalOpen.Failed(JournalMessages.RecoveryFailed, rolling, v1, rev, rev2, rev3, rev4);
            }
            if (original != null)
            {
                try
                {
                    int suffix = 0;
                    string copy;
                    do
                    {
                        copy = Path.Combine(folder,
                            $"journal.readonly.{DateTime.Now:yyyyMMdd-HHmmss}-{suffix++}.json");
                    } while (File.Exists(copy));
                    File.Copy(file, copy);
                }
                catch (Exception e) when (JsonError(e))
                {
                    return JournalOpen.Failed(JournalMessages.CorruptCopyFailed, rolling, v1, rev, rev2, rev3, rev4);
                }
            }
            var restoreTemp = Path.Combine(folder, "journal.restore.tmp");
            try
            {
                File.WriteAllBytes(restoreTemp, candidate);
                if (File.Exists(file)) File.Replace(restoreTemp, file, null);
                else File.Move(restoreTemp, file);
            }
            catch (Exception e) when (JsonError(e))
            {
                try { if (File.Exists(restoreTemp)) File.Delete(restoreTemp); } catch { }
                return JournalOpen.Failed(JournalMessages.RecoveryFailed, rolling, v1, rev, rev2, rev3, rev4);
            }

            var opened = OpenUnlocked(snapshot);
            if (opened.ReadOnly)
            {
                try
                {
                    if (original != null)
                    {
                        File.WriteAllBytes(restoreTemp, original);
                        File.Replace(restoreTemp, file, null);
                    }
                    else if (File.Exists(file)) File.Delete(file);
                }
                catch { }
                return JournalOpen.Failed(JournalMessages.RecoveryFailed, rolling, v1, rev, rev2, rev3, rev4);
            }
            return opened;
        }
    }
}
