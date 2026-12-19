using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace VPet.Plugin.Fisher;

public enum FishOrigin { Legacy, Manual, Automatic }
public enum FishLocation { FishBag, Aquarium }

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record FishInstance(Guid Id, string SpeciesId, int Grams, DateTimeOffset CaughtAt, bool Shiny,
    FishOrigin Origin = FishOrigin.Manual, FishLocation Location = FishLocation.FishBag, bool Locked = false,
    long PriceAtCatch = 0);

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
internal sealed record CodexEntry(string SpeciesId, int Count, int MaxGrams, DateTimeOffset FirstCaughtAt, int ShinyCount);

// 0.6.0 migration report. Kept in memory and in tests; it is not player progress.
internal sealed record MigrationReport(int Input, int Kept, int DuplicateEntries, int DuplicateIds, int External,
    int Uninstalled, int CodexSpecies, int Overflow);

internal sealed record JournalOpen(Journal Journal, bool ReadOnly, string Reason, MigrationReport Report,
    bool HasRollingBackup, bool HasV1Backup, bool HasRevisionBackup = false)
{
    public static JournalOpen Failed(string reason, bool rolling, bool v1, bool rev = false) =>
        new(new Journal(), true, reason, null, rolling, v1, rev);
}

// v2 is the minimal persistence base: header, live inventory, codex history and uninstalled species IDs.
// Do not add later-version currency, shop, equipment or order placeholders here.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed class Journal
{
    public const int CurrentVersion = 2;
    public const int CurrentRevision = 2;
    public const int Capacity = 60;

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

    [JsonIgnore] public int BagCount => Inventory?.Count(f => f != null && f.Location == FishLocation.FishBag) ?? 0;
    [JsonIgnore] public bool Full => BagCount >= Capacity;
    public CodexEntry Entry(string speciesId) => Codex.FirstOrDefault(c => c.SpeciesId == speciesId);
}

internal static class JournalRules
{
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
    public static int Level(long totalExperience)
    {
        int level = 1;
        long left = Math.Max(0, totalExperience);
        while (left >= Need(level)) { left -= Need(level); level++; }
        return level;
    }
    public static long IntoLevel(long totalExperience)
    {
        int level = 1; long left = Math.Max(0, totalExperience);
        while (left >= Need(level)) { left -= Need(level); level++; }
        return left;
    }
    public static string SiteId(int site) => site is >= 0 and <= 2 ? ContentSnapshot.Sites[site] : "";
    public static string SiteId(int site, ContentSnapshot data) => data != null && site >= 0 && site < data.SiteIds.Length ? data.SiteIds[site] : "";
    public static int SiteLevelRequirement(int site) => site switch { 0 => 1, 1 => 5, 2 => 10, _ => 99 };
    public static int SiteLevelRequirement(int site, ContentSnapshot data) =>
        data != null && site >= 0 && site < data.SiteDefs.Length ? data.SiteDefs[site].UnlockLevel : SiteLevelRequirement(site);
    public static bool ValidSiteId(string id)
    {
        if (id is "lake" or "creek" or "coast") return true;
        if (string.IsNullOrEmpty(id) || id.Length > 129) return false;
        return Regex.IsMatch(id, @"\A[a-z][a-z0-9_-]{0,30}(\.[a-z][a-z0-9_-]{0,30})+:[a-z][a-z0-9_-]{0,47}\z");
    }
    public static bool SyncUnlocks(Journal journal, bool chapterFixture, ContentSnapshot data = null)
    {
        bool changed = false;
        int level = Level(journal.Experience);
        if (data != null && data.SiteDefs.Length > 0)
        {
            foreach (var site in data.SiteDefs)
            {
                if (level < site.UnlockLevel) continue;
                if (site.RequiresChapter != null && !chapterFixture) continue;
                if (!journal.UnlockedSites.Contains(site.Id)) { journal.UnlockedSites.Add(site.Id); changed = true; }
            }
            return changed;
        }
        if (level >= 1 && !journal.UnlockedSites.Contains("lake")) { journal.UnlockedSites.Add("lake"); changed = true; }
        if (level >= 5 && chapterFixture && !journal.UnlockedSites.Contains("creek")) { journal.UnlockedSites.Add("creek"); changed = true; }
        if (level >= 10 && chapterFixture && !journal.UnlockedSites.Contains("coast")) { journal.UnlockedSites.Add("coast"); changed = true; }
        return changed;
    }
    public static bool IsSiteUnlocked(Journal journal, int site, bool chapterFixture, ContentSnapshot data = null)
    {
        if (data != null && site >= 0 && site < data.SiteDefs.Length)
        {
            var def = data.SiteDefs[site];
            if (journal.UnlockedSites.Contains(def.Id)) return true;
            return Level(journal.Experience) >= def.UnlockLevel && (def.RequiresChapter == null || chapterFixture);
        }
        var id = site switch { 0 => "lake", 1 => "creek", 2 => "coast", _ => "" };
        if (string.IsNullOrEmpty(id)) return false;
        if (journal.UnlockedSites.Contains(id)) return true;
        return (site == 0) || (chapterFixture && Level(journal.Experience) >= SiteLevelRequirement(site));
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
    public static long Price(FishDef def, int grams, bool shiny, FishOrigin origin)
    {
        if (origin == FishOrigin.Legacy || def == null) return 0;
        decimal basePrice = def.PriceBase;
        decimal source = origin == FishOrigin.Automatic ? .65m : 1m;
        decimal shinyMult = shiny ? 5m : 1m;
        return (long)Math.Floor(basePrice * SizeMultiplier(def, grams) * shinyMult * source);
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
