using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace VPet.Plugin.Fisher;

public enum FishOrigin { Legacy, Manual, Automatic }
public enum FishLocation { FishBag, Aquarium }

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record FishInstance(Guid Id, string SpeciesId, int Grams, DateTimeOffset CaughtAt, bool Shiny,
    FishOrigin Origin = FishOrigin.Manual, FishLocation Location = FishLocation.FishBag, bool Locked = false);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record CodexEntry(string SpeciesId, int Count, int MaxGrams, DateTimeOffset FirstCaughtAt, int ShinyCount);

// 0.6.0 migration report. Kept in memory and in tests; it is not player progress.
internal sealed record MigrationReport(int Input, int Kept, int DuplicateEntries, int DuplicateIds, int External,
    int Uninstalled, int CodexSpecies, int Overflow);

internal sealed record JournalOpen(Journal Journal, bool ReadOnly, string Reason, MigrationReport Report,
    bool HasRollingBackup, bool HasV1Backup)
{
    public static JournalOpen Failed(string reason, bool rolling, bool v1) =>
        new(new Journal(), true, reason, null, rolling, v1);
}

// v2 is the minimal persistence base: header, live inventory, codex history and uninstalled species IDs.
// Do not add later-version currency, shop, equipment or order placeholders here.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed class Journal
{
    public const int CurrentVersion = 2;
    public const int CurrentRevision = 1;
    public const int Capacity = 60;

    public int Version { get; init; } = CurrentVersion;
    public int Revision { get; init; } = CurrentRevision;
    public Guid SaveId { get; init; } = Guid.NewGuid();
    public long Sequence { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;
    public List<FishInstance> Inventory { get; init; } = [];
    public List<CodexEntry> Codex { get; init; } = [];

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
}
