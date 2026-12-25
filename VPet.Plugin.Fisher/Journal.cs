using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace VPet.Plugin.Fisher;

// Legacy is assigned only when migrating v1 (0.5.0 and earlier) saves into v2.
// Fish caught in 0.7.1+ keep Manual/Automatic through every future revision migration;
// Custom marks sandbox catches made in Custom mode that do not advance story or codex progress.
public enum FishOrigin { Legacy, Manual, Automatic, Custom }
public enum FishLocation { FishBag, Aquarium }

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record FishInstance(Guid Id, string SpeciesId, int Grams, DateTimeOffset CaughtAt, bool Shiny,
    FishOrigin Origin = FishOrigin.Manual, FishLocation Location = FishLocation.FishBag, bool Locked = false,
    long PriceAtCatch = 0, string CaughtSiteId = "");

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RodState(string Id, int Durability);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PityState(int Rare = 0, int Epic = 0, int Legendary = 0, int Boss = 0);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RoundStage(Guid RoundId, string RodId, string BaitId, int WearApplied, bool PityApplied,
    bool BrokenApplied, bool BossEligible, DateTimeOffset StartedAt);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record TransactionRecord(Guid Id, string Kind, string RoundId, long Coins, long Experience,
    string SpeciesId, DateTimeOffset At);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record CodexEntry(string SpeciesId, int Count, int MaxGrams, DateTimeOffset FirstCaughtAt,
    int ShinyCount, bool Encountered = true, DateTimeOffset? RecordAt = null);

// 0.6.0 migration report. Kept in memory and in tests; it is not player progress.
internal sealed record MigrationReport(int Input, int Kept, int DuplicateEntries, int DuplicateIds, int External,
    int Uninstalled, int CodexSpecies, int Overflow);

internal sealed record JournalOpen(Journal Journal, bool ReadOnly, string Reason, MigrationReport Report,
    bool HasRollingBackup, bool HasV1Backup, bool HasRevisionBackup = false, bool HasRev2Backup = false,
    bool HasRev3Backup = false, bool HasRev4Backup = false)
{
    public static JournalOpen Failed(string reason, bool rolling, bool v1, bool rev = false, bool rev2 = false,
        bool rev3 = false, bool rev4 = false) =>
        new(new Journal(), true, reason, null, rolling, v1, rev, rev2, rev3, rev4);
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed class StoryState
{
    public HashSet<string> CompletedChapters { get; set; } = [];
    public HashSet<string> SeenEvents { get; set; } = [];
    public HashSet<string> ClaimedRewards { get; set; } = [];
    public HashSet<string> Collectibles { get; set; } = [];
    public Dictionary<string, SiteProgress> SiteProgress { get; set; } = new(StringComparer.Ordinal);
    public List<StoryNotice> PendingNotices { get; set; } = [];
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed class SiteProgress
{
    public HashSet<string> CaughtSpecies { get; set; } = [];
    public int ManualCatches { get; set; }
    public int ManualRareCatches { get; set; }
    public int HighTideCatches { get; set; }
    public int LowTideCatches { get; set; }
    public int SoldFishCount { get; set; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record StoryNotice(string Id, string Kind, DateTimeOffset At);

// 1.1.0 multiplayer persistence. Only the local player's item inventory, stats and history are stored;
// other players' Steam IDs and names are never written to the journal.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed class MultiplayerStats
{
    public int Matches { get; set; }
    public int Wins { get; set; }
    public long TotalScore { get; set; }
    public long BestScore { get; set; }
    public int BestCatchGrams { get; set; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record MatchHistoryEntry(string MatchId, DateTimeOffset At, string SiteId, int DurationMinutes,
    int OpponentCount, int Rank, long Score, long Fee, long Prize);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed class MultiplayerState
{
    public Dictionary<string, int> Items { get; set; } = new(StringComparer.Ordinal);
    public MultiplayerStats Stats { get; set; } = new();
    public List<MatchHistoryEntry> History { get; set; } = [];
    public List<string> SettledMatchIds { get; set; } = [];
}

// v2 is the minimal persistence base: header, live inventory, codex history and uninstalled species IDs.
// Do not add later-version currency, shop, equipment or order placeholders here.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed class Journal
{
    public const int CurrentVersion = 2;
    public const int CurrentRevision = 5;

    public int Version { get; init; } = CurrentVersion;
    public int Revision { get; init; } = CurrentRevision;
    public Guid SaveId { get; init; } = Guid.NewGuid();
    public long Sequence { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;
    public List<FishInstance> Inventory { get; init; } = [];
    public List<CodexEntry> Codex { get; init; } = [];
    public long Coins { get; set; }
    public long Experience { get; set; }
    public List<string> UnlockedSites { get; init; } = ["lake"];
    public List<RodState> Rods { get; init; } = [new(ContentSnapshot.Bamboo, 60)];
    public int? AutoDeviceDurability { get; set; }
    public Dictionary<string,int> BaitUses { get; init; } = new(){[ContentSnapshot.Bread] = 30};
    public PityState Pity { get; set; } = new();
    public RoundStage ActiveRound { get; set; }
    public List<TransactionRecord> Transactions { get; init; } = [];
    public StoryState Story { get; set; } = new();
    public OrderState Orders { get; set; } = new();
    public MultiplayerState Multiplayer { get; set; } = new();

    [JsonIgnore] public int Capacity => JournalRules.Capacity(this);
    [JsonIgnore] public int BagCount => Inventory?.Count(f => f != null && f.Location == FishLocation.FishBag && f.Origin != FishOrigin.Legacy) ?? 0;
    [JsonIgnore] public bool Full => BagCount >= Capacity;
    public CodexEntry Entry(string speciesId) => Codex.FirstOrDefault(c => c.SpeciesId == speciesId);
}

internal static class JournalRules
{
    public const int BaseCapacity = 30;

    public static int Capacity(Journal journal)
    {
        int capacity = BaseCapacity;
        var completed = journal?.Story?.CompletedChapters;
        if (completed == null || completed.Count == 0) return capacity;
        foreach (var chapter in StoryCatalog.Chapters)
        {
            int unlock = chapter?.Reward?.BagCapacity ?? 0;
            if (unlock > capacity && completed.Contains(chapter.Id)) capacity = unlock;
        }
        return capacity;
    }

    public static int? Rank(ContentSnapshot data, string speciesId)
    {
        var fish = data?.Fish.FirstOrDefault(f => f.SaveId == speciesId);
        if (fish != null) return fish.Rank;
        if (speciesId is { Length: 2 } &&
            int.TryParse(speciesId, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var index) && index is >= 0 and < 30)
            return Species.All[index].Rank;
        return null;
    }

    public static bool DefaultLocked(int? rank, FishInstance fish, bool first, bool record) =>
        fish.Shiny || rank >= 3 || first || record;

    public static long Need(int level) => 50 + 15L * level + 2L * level * level;
    public static int HighestMapLevel(ContentSnapshot data = null)
    {
        if (data?.SiteDefs == null || data.SiteDefs.Length == 0) return 10;
        int highest = 1;
        foreach (var site in data.SiteDefs)
            if (site != null && site.UnlockLevel > highest) highest = site.UnlockLevel;
        return highest;
    }
    public static int MaxLevel(ContentSnapshot data = null) =>
        HighestMapLevel(data) + EconomyBalanceRules.MaxLevelOffset;
    public static long TotalExperienceForLevel(int level)
    {
        long total = 0;
        for (int lv = 1; lv < level; lv++) total += Need(lv);
        return total;
    }
    public static long MaxExperience(ContentSnapshot data = null) =>
        TotalExperienceForLevel(MaxLevel(data));
    public static int Level(long totalExperience, ContentSnapshot data = null)
    {
        int level = 1, max = MaxLevel(data);
        long left = Math.Max(0, totalExperience);
        while (level < max && left >= Need(level)) { left -= Need(level); level++; }
        return level;
    }
    public static long IntoLevel(long totalExperience, ContentSnapshot data = null)
    {
        int level = 1, max = MaxLevel(data);
        long left = Math.Min(Math.Max(0, totalExperience), MaxExperience(data));
        while (level < max && left >= Need(level)) { left -= Need(level); level++; }
        return left;
    }
    public static int GrantExperience(Journal journal, int requested, ContentSnapshot data = null)
    {
        if (journal == null || requested <= 0) return 0;
        long cap = MaxExperience(data);
        long before = Math.Clamp(journal.Experience, 0, cap);
        long next = Math.Min(cap, before + requested);
        journal.Experience = next;
        return (int)Math.Max(0, next - before);
    }
    public static int SiteLevelRequirement(string siteId, ContentSnapshot data = null) =>
        data?.SiteAt(siteId)?.UnlockLevel ?? (siteId switch { "lake" => 1, "creek" => 5, "coast" => 10, _ => 99 });
    public static bool SiteStoryCompleted(Journal journal, string siteId)
    {
        if (journal == null || string.IsNullOrWhiteSpace(siteId)) return false;
        var chapter = StoryCatalog.ChapterForSite(siteId);
        return chapter != null && StoryEngine.ChapterCompleted(journal, chapter.Id);
    }
    public static bool NeedsCatchUpXp(Journal journal, string siteId, ContentSnapshot data = null)
    {
        if (!SiteStoryCompleted(journal, siteId)) return false;
        string next = siteId switch { "lake" => "creek", "creek" => "coast", _ => null };
        if (next == null) return false;
        int required = data?.SiteAt(next)?.UnlockLevel ?? SiteLevelRequirement(next, data);
        return Level(journal.Experience, data) < required;
    }
    public static decimal EndgameCoinMultiplier(Journal journal, ContentSnapshot data = null)
    {
        int level = Level(journal?.Experience ?? 0, data);
        int highest = HighestMapLevel(data);
        if (level <= highest) return 1m;
        int max = MaxLevel(data);
        double decay = EconomyBalanceRules.EndgameCoinDecayPerLevel * (Math.Min(level, max) - highest);
        return (decimal)Math.Max(0.0, 1.0 - decay);
    }
    public static bool ValidSiteId(string id)
    {
        if (id is "lake" or "creek" or "coast") return true;
        if (string.IsNullOrEmpty(id) || id.Length > 129) return false;
        return Regex.IsMatch(id, @"\A[a-z][a-z0-9_-]{0,30}(\.[a-z][a-z0-9_-]{0,30})+:[a-z][a-z0-9_-]{0,47}\z");
    }
    public static bool SyncUnlocks(Journal journal, bool chapterFixture, ContentSnapshot data = null)
    {
        bool changed = false;
        int level = Level(journal.Experience, data);
        bool ChapterDone(string id) =>
            chapterFixture || (journal.Story?.CompletedChapters?.Contains(id) ?? false);
        if (data != null && data.SiteDefs.Length > 0)
        {
            foreach (var site in data.SiteDefs)
            {
                if (level < site.UnlockLevel) continue;
                if (site.RequiresChapter != null && !ChapterDone(site.RequiresChapter)) continue;
                if (!journal.UnlockedSites.Contains(site.Id)) { journal.UnlockedSites.Add(site.Id); changed = true; }
            }
            return changed;
        }
        if (level >= 1 && !journal.UnlockedSites.Contains("lake")) { journal.UnlockedSites.Add("lake"); changed = true; }
        if (level >= 5 && ChapterDone(StoryCatalog.Ch1Id) && !journal.UnlockedSites.Contains("creek")) { journal.UnlockedSites.Add("creek"); changed = true; }
        if (level >= 10 && ChapterDone(StoryCatalog.Ch2Id) && !journal.UnlockedSites.Contains("coast")) { journal.UnlockedSites.Add("coast"); changed = true; }
        return changed;
    }
    public static bool IsSiteUnlocked(Journal journal, string siteId, bool chapterFixture, ContentSnapshot data = null)
    {
        if (string.IsNullOrEmpty(siteId)) return false;
        var def = data?.SiteAt(siteId);
        if (def != null)
        {
            bool levelOk = Level(journal.Experience, data) >= def.UnlockLevel;
            if (string.IsNullOrEmpty(def.RequiresChapter))
                return levelOk || journal.UnlockedSites.Contains(def.Id);
            bool chapterOk = chapterFixture ||
                (journal.Story?.CompletedChapters?.Contains(def.RequiresChapter) ?? false);
            return levelOk && chapterOk;
        }
        if (data != null) return false; // Active snapshot does not contain this site (missing pack or removed map).
        if (siteId == "lake") return Level(journal.Experience, data) >= 1 || journal.UnlockedSites.Contains(siteId);
        if (siteId is "creek" or "coast")
        {
            string chapter = siteId == "creek" ? StoryCatalog.Ch1Id : StoryCatalog.Ch2Id;
            bool chapterDone = chapterFixture ||
                (journal.Story?.CompletedChapters?.Contains(chapter) ?? false);
            return chapterDone && Level(journal.Experience, data) >= SiteLevelRequirement(siteId, data);
        }
        return journal.UnlockedSites.Contains(siteId);
    }
}

internal static class Economy
{
    public static decimal SizeMultiplier(FishDef def, int grams)
    {
        if (def == null || def.Max <= def.Min) return 1m;
        double q = Math.Clamp((grams - def.Min) / (double)(def.Max - def.Min), 0, 1);
        return q < .15 ? .7m : q < .70 ? 1m : q < .93 ? 1.4m : q < .99 ? 2m : 3m;
    }
    public static long Price(FishDef def, int grams, bool shiny, FishOrigin origin,
        decimal modeMultiplier = 1m, decimal endgameMultiplier = 1m)
    {
        if (origin == FishOrigin.Legacy || def == null) return 0;
        decimal basePrice = def.PriceBase;
        decimal source = origin == FishOrigin.Automatic ? AutoFishingRules.SaleShare : 1m;
        decimal shinyMult = shiny ? 5m : 1m;
        decimal modeMult = origin is FishOrigin.Manual or FishOrigin.Custom ? Math.Max(0m, modeMultiplier) : 1m;
        decimal endgameMult = origin is FishOrigin.Manual or FishOrigin.Automatic ? Math.Max(0m, endgameMultiplier) : 1m;
        return (long)Math.Floor(basePrice * SizeMultiplier(def, grams) * shinyMult * source * modeMult * endgameMult);
    }
}

internal static class JournalMessages
{
    public const string ParseFailed = "存档无法解析，已进入只读模式。";
    public const string Future = "检测到未知或更高版本存档，已进入只读模式。";
    public const string BackupFailed = "旧档迁移前备份失败，已进入只读模式。";
    public const string Conflict = "旧档记录冲突，已进入只读模式。";
    public const string InvalidLegacy = "旧档记录无效，已进入只读模式。";
    public const string BackupConflict = "旧档备份与当前原档不一致，已进入只读模式。";
    public const string ValidationFailed = "存档数据校验失败，已进入只读模式。";
    public const string MigrationFailed = "旧档迁移失败，已进入只读模式。";
    public const string RecoveryFailed = "备份恢复失败，已进入只读模式。";
    public const string CorruptCopyFailed = "无法保存损坏副本，未执行恢复。";
    public const string NoBackup = "未找到可用备份，已进入只读模式。";
    public const string Full = "鱼篓已满，请先整理鱼篓。";
    public const string Overflow = "超出容量，仅限制新增";
    public const string MigrationSummary = "旧档已迁移：{0} 条，图鉴 {1} 种，重复 {2} 条，超容量保留 {3} 条。";
    public const string RevisionBackupFailed = "修订迁移前备份失败，已进入只读模式。";
    public const string RevisionMigrationFailed = "修订迁移失败，已进入只读模式。";
}
