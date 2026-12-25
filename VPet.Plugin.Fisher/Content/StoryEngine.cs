using System;
using System.Collections.Generic;
using System.Linq;

namespace VPet.Plugin.Fisher;

internal static class StoryEngine
{
    public const int PendingNoticeLimit = 256;
    const int CounterLimit = 1_000_000_000;
    public const string FirstSellObjectiveId = "vol1.ch1.first_sell_lake";
    public static readonly StoryRewardDef EpilogueReward =
        new("reward:vol1.epilogue.complete", TitleId: StoryCatalog.TitleMessenger);
    public static readonly StoryRewardDef EndgameReward =
        new("reward:vol1.endgame.complete", TitleId: StoryCatalog.TitleVolumeComplete);

    static int Inc(int value) => value < 0 ? 1 : value >= CounterLimit ? CounterLimit : value + 1;

    static StoryState EnsureStory(Journal journal)
    {
        journal.Story ??= new StoryState();
        var story = journal.Story;
        story.CompletedChapters ??= [];
        story.SeenEvents ??= [];
        story.ClaimedRewards ??= [];
        story.Collectibles ??= [];
        story.SiteProgress ??= new Dictionary<string, SiteProgress>(StringComparer.Ordinal);
        story.PendingNotices ??= [];
        return story;
    }

    static SiteProgress EnsureSiteProgress(Journal journal, string siteId)
    {
        var story = EnsureStory(journal);
        if (!story.SiteProgress.TryGetValue(siteId, out var progress) || progress == null)
        {
            progress = new SiteProgress();
            story.SiteProgress[siteId] = progress;
        }
        progress.CaughtSpecies ??= [];
        return progress;
    }

    static int TideCount(string id, SiteProgress progress)
    {
        if (progress == null || string.IsNullOrEmpty(id)) return 0;
        if (id.Contains("high_tide", StringComparison.OrdinalIgnoreCase)) return progress.HighTideCatches;
        if (id.Contains("low_tide", StringComparison.OrdinalIgnoreCase)) return progress.LowTideCatches;
        if (id.Contains("high", StringComparison.OrdinalIgnoreCase)) return progress.HighTideCatches;
        if (id.Contains("low", StringComparison.OrdinalIgnoreCase)) return progress.LowTideCatches;
        return 0;
    }

    static int NativeCaughtCount(SiteProgress progress, string siteId)
    {
        if (progress?.CaughtSpecies == null || progress.CaughtSpecies.Count == 0) return 0;
        var native = StoryCatalog.NativeSpecies(siteId);
        if (native.Length == 0) return 0;
        int count = 0;
        foreach (var id in native)
            if (progress.CaughtSpecies.Contains(id)) count++;
        return count;
    }

    public static int ObjectiveProgress(Journal journal, StoryObjectiveDef def)
    {
        if (journal == null || def == null) return 0;
        SiteProgress progress = null;
        if (!string.IsNullOrEmpty(def.SiteId) && journal.Story?.SiteProgress != null)
            journal.Story.SiteProgress.TryGetValue(def.SiteId, out progress);
        long raw = def.Kind switch
        {
            StoryObjectiveKind.ManualCatchAtSite => progress?.ManualCatches ?? 0,
            StoryObjectiveKind.SpeciesAtSite => NativeCaughtCount(progress, def.SiteId),
            StoryObjectiveKind.SellFromSite => progress?.SoldFishCount ?? 0,
            StoryObjectiveKind.ManualRareAtSite => progress?.ManualRareCatches ?? 0,
            StoryObjectiveKind.TideCatchAtSite => TideCount(def.Id, progress),
            _ => 0
        };
        if (raw < 0) raw = 0;
        return (int)Math.Min(def.Count, raw);
    }

    public static bool ObjectiveDone(Journal journal, StoryObjectiveDef def) =>
        def != null && ObjectiveProgress(journal, def) >= def.Count;

    public static bool ChapterCompleted(Journal journal, string chapterId) =>
        !string.IsNullOrWhiteSpace(chapterId) &&
        journal?.Story?.CompletedChapters?.Contains(chapterId) == true;

    static bool PrerequisitesDone(Journal journal, StoryChapterDef chapter)
    {
        if (chapter?.Prerequisites == null) return true;
        foreach (var prerequisite in chapter.Prerequisites)
            if (string.IsNullOrWhiteSpace(prerequisite) || !ChapterCompleted(journal, prerequisite))
                return false;
        return true;
    }

    static bool ObjectivesDone(Journal journal, StoryChapterDef chapter)
    {
        if (chapter?.Objectives == null || chapter.Objectives.Length == 0) return true;
        foreach (var objective in chapter.Objectives)
            if (!ObjectiveDone(journal, objective)) return false;
        return true;
    }

    public static bool ChapterUnlocked(Journal journal, StoryChapterDef chapter, ContentSnapshot data)
    {
        if (journal == null || chapter == null) return false;
        if (!PrerequisitesDone(journal, chapter)) return false;
        int level = JournalRules.Level(journal.Experience, data);
        return level >= JournalRules.SiteLevelRequirement(chapter.SiteId, data);
    }

    public static bool EpilogueUnlocked(Journal journal, ContentSnapshot data)
    {
        if (journal == null) return false;
        foreach (var chapter in StoryCatalog.Chapters)
            if (!ChapterCompleted(journal, chapter.Id)) return false;
        return SpeciesDiscovered(journal, "09") &&
               SpeciesDiscovered(journal, "19") &&
               SpeciesDiscovered(journal, "29");
    }

    public static bool EpilogueCompleted(Journal journal) =>
        ChapterCompleted(journal, StoryCatalog.EpilogueEvent);

    public static bool AfterwordCompleted(Journal journal) =>
        ChapterCompleted(journal, StoryCatalog.AfterwordEvent);

    public const string BareHookOrdinaryCollectible = "collectible:barehook_ordinary";
    public const string BareHookBossCollectible = "collectible:barehook_boss";

    public static bool SiteModesUnlocked(Journal journal, string siteId, bool chapterFixture = false)
    {
        if (chapterFixture) return true;
        if (string.IsNullOrWhiteSpace(siteId)) return false;
        foreach (var chapter in StoryCatalog.Chapters)
        {
            if (chapter == null || !string.Equals(chapter.SiteId, siteId, StringComparison.Ordinal)) continue;
            if (!ChapterCompleted(journal, chapter.Id)) return false;
        }
        return true;
    }

    public static bool AutoFishingUnlocked(Journal journal) =>
        StoryCatalog.Chapters.Length > 0 &&
        StoryCatalog.Chapters.All(chapter => ChapterCompleted(journal, chapter.Id));

    public static long GrantBareHookCatch(Journal journal, FishDef fish, DateTimeOffset now)
    {
        if (journal?.Story == null || fish == null) return 0;
        var story = EnsureStory(journal);
        bool boss = fish.Rank == 5;
        string id = boss ? BareHookBossCollectible : BareHookOrdinaryCollectible;
        if (!story.Collectibles.Add(id)) return 0;
        long coins = boss ? 3000 : 600;
        int nectarPortions = boss ? 15 : 5;
        int nectarUses = nectarPortions * 10; // Nectar is 10 uses per portion.
        if (journal.Coins > long.MaxValue - coins) journal.Coins = long.MaxValue;
        else journal.Coins += coins;
        if (journal.BaitUses != null)
        {
            long current = journal.BaitUses.TryGetValue(ContentSnapshot.Nectar, out var uses) ? uses : 0;
            journal.BaitUses[ContentSnapshot.Nectar] = (int)Math.Clamp(current + nectarUses, 0, 1_000_000_000L);
        }
        QueuePending(journal, id, "collectible", now == default ? DateTimeOffset.Now : now);
        return coins;
    }

    public static bool SpeciesDiscovered(Journal journal, string speciesId) =>
        journal?.Codex != null &&
        journal.Codex.Any(c => c != null && c.SpeciesId == speciesId && c.Count > 0);

    public static bool EndgameComplete(Journal journal) =>
        journal != null && EpilogueCompleted(journal) &&
        Species.All.All(s => SpeciesDiscovered(journal, s.Id));

    public static int NativeDiscoveredCount(Journal journal) =>
        StoryCatalog.Chapters.SelectMany(c => StoryCatalog.NativeSpecies(c.SiteId))
            .Distinct(StringComparer.Ordinal)
            .Count(id => SpeciesDiscovered(journal, id));

    public static int GuardianRecordedCount(Journal journal) =>
        StoryCatalog.GuardianIds.Count(id => SpeciesDiscovered(journal, id));

    static bool AllNativeDiscovered(Journal journal, string siteId) =>
        StoryCatalog.NativeSpecies(siteId).All(id => SpeciesDiscovered(journal, id));

    static bool IsBuiltinLakeSpecies(string id)
    {
        return BuiltinRules.TryParse(id, out var index) && index < 10;
    }

    public static int SellGuideMode(Journal journal, ContentSnapshot data)
    {
        if (journal == null) return 2;
        if (ChapterCompleted(journal, StoryCatalog.Ch1Id)) return 0;
        var sellObjective = StoryCatalog.Chapters
            .SelectMany(c => c.Objectives ?? [])
            .FirstOrDefault(o => o != null && o.Id == FirstSellObjectiveId);
        if (sellObjective != null && ObjectiveDone(journal, sellObjective)) return 0;
        bool sellable = false;
        if (journal.Inventory != null)
        {
            foreach (var fish in journal.Inventory)
            {
                if (fish == null) continue;
                bool lakeFish = fish.CaughtSiteId == StoryCatalog.LakeSiteId;
                if (!lakeFish && string.IsNullOrEmpty(fish.CaughtSiteId) && fish.Origin != FishOrigin.Legacy)
                    lakeFish = IsBuiltinLakeSpecies(fish.SpeciesId);
                if (!lakeFish) continue;
                if (fish.Location == FishLocation.FishBag && fish.Origin != FishOrigin.Legacy &&
                    fish.Origin != FishOrigin.Custom && !fish.Locked)
                {
                    sellable = true;
                    break;
                }
            }
        }
        return sellable ? 1 : 2;
    }

    public static void RecordEncounter(Journal journal, string siteId, FishDef target, DateTimeOffset now)
    {
        if (journal?.Codex == null || target == null) return;
        int index = journal.Codex.FindIndex(c => c != null && c.SpeciesId == target.SaveId);
        if (index < 0)
        {
            journal.Codex.Add(new CodexEntry(target.SaveId, 0, 0, default, 0, true, null));
            return;
        }
        var entry = journal.Codex[index];
        if (entry.Count == 0 && !entry.Encountered)
            journal.Codex[index] = entry with { Encountered = true };
    }

    public static void RecordCatch(Journal journal, FishDef target, int grams, bool shiny, DateTimeOffset caughtAt,
        string siteId, bool manual, bool first, bool record, bool? highTide = null)
    {
        if (journal == null || target == null) return;
        if (journal.Codex != null)
        {
            int index = journal.Codex.FindIndex(c => c != null && c.SpeciesId == target.SaveId);
            if (index < 0)
            {
                journal.Codex.Add(new CodexEntry(target.SaveId, 1, grams, caughtAt,
                    shiny ? 1 : 0, true, caughtAt));
            }
            else
            {
                var entry = journal.Codex[index];
                int priorCount = entry.Count;
                bool effectiveFirst = first || priorCount == 0;
                journal.Codex[index] = entry with
                {
                    Count = priorCount + 1,
                    MaxGrams = Math.Max(entry.MaxGrams, grams),
                    FirstCaughtAt = priorCount == 0 || entry.FirstCaughtAt == default ||
                        caughtAt < entry.FirstCaughtAt
                        ? caughtAt : entry.FirstCaughtAt,
                    ShinyCount = entry.ShinyCount + (shiny ? 1 : 0),
                    Encountered = true,
                    RecordAt = effectiveFirst || record ? caughtAt : entry.RecordAt
                };
            }
        }
        if (string.IsNullOrEmpty(siteId)) return;
        var progress = EnsureSiteProgress(journal, siteId);
        progress.CaughtSpecies.Add(target.SaveId);
        if (manual)
        {
            progress.ManualCatches = Inc(progress.ManualCatches);
            if (target.Rank >= 2 && StoryCatalog.NativeSpecies(siteId).Contains(target.SaveId, StringComparer.Ordinal))
                progress.ManualRareCatches = Inc(progress.ManualRareCatches);
        }
        if (highTide == true)
            progress.HighTideCatches = Inc(progress.HighTideCatches);
        else if (highTide == false)
            progress.LowTideCatches = Inc(progress.LowTideCatches);
    }

    public static void RecordSale(Journal journal, IEnumerable<FishInstance> sold)
    {
        if (journal == null || sold == null) return;
        foreach (var fish in sold)
        {
            if (fish == null || fish.Origin == FishOrigin.Custom) continue;
            string siteId = fish.CaughtSiteId;
            if (string.IsNullOrEmpty(siteId) && fish.Origin != FishOrigin.Legacy &&
                BuiltinRules.TryParse(fish.SpeciesId, out var index))
                siteId = Species.All[index].SiteId;
            if (string.IsNullOrEmpty(siteId)) continue;
            var progress = EnsureSiteProgress(journal, siteId);
            progress.SoldFishCount = Inc(progress.SoldFishCount);
        }
    }

    static bool QueuePending(Journal journal, string id, string kind, DateTimeOffset now, bool front = false)
    {
        if (journal == null || string.IsNullOrWhiteSpace(id)) return false;
        var story = EnsureStory(journal);
        if (story.SeenEvents.Contains(id)) return false;
        if (story.PendingNotices.Any(n => n != null && n.Id == id)) return false;
        if (now == default) now = DateTimeOffset.Now;
        while (story.PendingNotices.Count >= PendingNoticeLimit)
            story.PendingNotices.RemoveAt(0);
        var notice = new StoryNotice(id, string.IsNullOrWhiteSpace(kind) ? "notice" : kind, now);
        if (front) story.PendingNotices.Insert(0, notice);
        else story.PendingNotices.Add(notice);
        return true;
    }

    static bool GrantReward(Journal journal, StoryRewardDef reward, ContentSnapshot data, DateTimeOffset now)
    {
        if (journal == null || reward == null || string.IsNullOrWhiteSpace(reward.Id)) return false;
        var story = EnsureStory(journal);
        if (story.ClaimedRewards.Contains(reward.Id)) return false;
        story.ClaimedRewards.Add(reward.Id);

        if (reward.AutoDevice && journal.AutoDeviceDurability == null)
            journal.AutoDeviceDurability = ContentSnapshot.AutoDeviceMax;
        if (reward.Coins > 0)
        {
            if (journal.Coins > long.MaxValue - reward.Coins) journal.Coins = long.MaxValue;
            else journal.Coins += reward.Coins;
        }
        if (!string.IsNullOrWhiteSpace(reward.BaitId) && reward.BaitUses > 0 && journal.BaitUses != null)
        {
            long current = journal.BaitUses.TryGetValue(reward.BaitId, out var uses) ? uses : 0;
            long next = Math.Clamp(current + reward.BaitUses, 0, 1_000_000_000L);
            journal.BaitUses[reward.BaitId] = (int)next;
        }
        if (!string.IsNullOrWhiteSpace(reward.CollectibleId))
        {
            if (story.Collectibles.Add(reward.CollectibleId))
            {
                var def = StoryCatalog.Collectible(reward.CollectibleId);
                if (def != null) QueuePending(journal, reward.CollectibleId, def.Kind, now);
            }
        }
        if (!string.IsNullOrWhiteSpace(reward.TitleId))
        {
            if (story.Collectibles.Add(reward.TitleId))
                QueuePending(journal, reward.TitleId, "title", now);
        }
        return true;
    }

    public static bool Evaluate(Journal journal, ContentSnapshot data, DateTimeOffset now)
    {
        if (journal == null) return false;
        if (now == default) now = DateTimeOffset.Now;
        bool changed = false;
        if (journal.Story == null)
        {
            journal.Story = new StoryState();
            changed = true;
        }
        var story = journal.Story;
        if (story.CompletedChapters == null) { story.CompletedChapters = []; changed = true; }
        if (story.SeenEvents == null) { story.SeenEvents = []; changed = true; }
        if (story.ClaimedRewards == null) { story.ClaimedRewards = []; changed = true; }
        if (story.Collectibles == null) { story.Collectibles = []; changed = true; }
        if (story.SiteProgress == null)
        {
            story.SiteProgress = new Dictionary<string, SiteProgress>(StringComparer.Ordinal);
            changed = true;
        }
        if (story.PendingNotices == null)
        {
            story.PendingNotices = [];
            changed = true;
        }
        var noticeIds = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < story.PendingNotices.Count;)
        {
            var notice = story.PendingNotices[i];
            if (notice == null || string.IsNullOrWhiteSpace(notice.Id) || !noticeIds.Add(notice.Id))
            {
                story.PendingNotices.RemoveAt(i);
                changed = true;
            }
            else i++;
        }
        if (story.PendingNotices.Count > PendingNoticeLimit)
        {
            story.PendingNotices.RemoveRange(0, story.PendingNotices.Count - PendingNoticeLimit);
            changed = true;
        }

        // Prologue is always surfaced first for a fresh journal, without blocking chapter intros.
        if (!story.SeenEvents.Contains(StoryCatalog.PrologueEvent) &&
            !story.PendingNotices.Any(n => n != null && n.Id == StoryCatalog.PrologueEvent))
        {
            if (QueuePending(journal, StoryCatalog.PrologueEvent, "prologue", now, front: true))
                changed = true;
        }

        int maxPasses = StoryCatalog.Chapters.Length + 1;
        for (int pass = 0; pass < maxPasses; pass++)
        {
            bool completedAny = false;
            foreach (var chapter in StoryCatalog.Chapters)
            {
                if (chapter == null) continue;
                if (ChapterUnlocked(journal, chapter, data) &&
                    !story.SeenEvents.Contains(chapter.IntroEventId) &&
                    !story.PendingNotices.Any(n => n != null && n.Id == chapter.IntroEventId))
                {
                    if (QueuePending(journal, chapter.IntroEventId, "chapter", now))
                        changed = true;
                }
                if (ChapterCompleted(journal, chapter.Id)) continue;
                if (!ChapterUnlocked(journal, chapter, data) || !ObjectivesDone(journal, chapter)) continue;
                if (!story.CompletedChapters.Add(chapter.Id)) continue;
                changed = true;
                completedAny = true;
                if (GrantReward(journal, chapter.Reward, data, now)) changed = true;
                if (QueuePending(journal, chapter.CompleteEventId, "chapter", now)) changed = true;
            }
            if (!completedAny) break;
        }

        // 1.1.0: after the Chapter 2 epilogue has been read, surface the online-mode introduction automatically.
        if (ChapterCompleted(journal, StoryCatalog.Ch2Id) &&
            story.SeenEvents.Contains(StoryCatalog.Ch2CompleteEvent) &&
            !story.SeenEvents.Contains(StoryCatalog.MultiplayerIntroEvent) &&
            !story.PendingNotices.Any(n => n != null && n.Id == StoryCatalog.MultiplayerIntroEvent))
        {
            // Front of the queue so the invitation follows the epilogue directly.
            if (QueuePending(journal, StoryCatalog.MultiplayerIntroEvent, "multiplayer", now, front: true))
                changed = true;
        }

        if (!EpilogueCompleted(journal) && EpilogueUnlocked(journal, data))
        {
            if (story.CompletedChapters.Add(StoryCatalog.EpilogueEvent)) changed = true;
            if (GrantReward(journal, EpilogueReward, data, now)) changed = true;
            if (QueuePending(journal, StoryCatalog.EpilogueEvent, "epilogue", now)) changed = true;
        }
        else if (EpilogueCompleted(journal) && !story.Collectibles.Contains(StoryCatalog.TitleMessenger))
        {
            if (GrantReward(journal, EpilogueReward, data, now)) changed = true;
            else if (story.Collectibles.Add(StoryCatalog.TitleMessenger))
            {
                changed = true;
                if (QueuePending(journal, StoryCatalog.TitleMessenger, "title", now)) changed = true;
            }
        }

        if (EpilogueCompleted(journal) && !ChapterCompleted(journal, StoryCatalog.AfterwordEvent))
        {
            if (story.CompletedChapters.Add(StoryCatalog.AfterwordEvent)) changed = true;
            if (QueuePending(journal, StoryCatalog.AfterwordEvent, "afterword", now)) changed = true;
        }

        if (!story.Collectibles.Contains(StoryCatalog.TitleAlongTheWay) &&
            Species.All.All(s => SpeciesDiscovered(journal, s.Id)))
        {
            if (story.Collectibles.Add(StoryCatalog.TitleAlongTheWay))
            {
                changed = true;
                if (QueuePending(journal, StoryCatalog.TitleAlongTheWay, "title", now)) changed = true;
            }
        }

        if (EndgameComplete(journal) && !story.Collectibles.Contains(StoryCatalog.TitleVolumeComplete))
        {
            if (GrantReward(journal, EndgameReward, data, now)) changed = true;
            else if (story.Collectibles.Add(StoryCatalog.TitleVolumeComplete))
            {
                changed = true;
                if (QueuePending(journal, StoryCatalog.TitleVolumeComplete, "title", now)) changed = true;
            }
        }

        foreach (var siteId in new[]
                 {
                     StoryCatalog.LakeSiteId, StoryCatalog.CreekSiteId, StoryCatalog.CoastSiteId
                 })
        {
            string postcardId = StoryCatalog.PostcardForSite(siteId);
            if (postcardId == null || story.Collectibles.Contains(postcardId)) continue;
            if (!AllNativeDiscovered(journal, siteId)) continue;
            if (story.Collectibles.Add(postcardId))
            {
                changed = true;
                if (QueuePending(journal, postcardId, "postcard", now)) changed = true;
            }
        }
        return changed;
    }

    public static string TryClaimKeepsake(Journal journal, string siteId, Random rng, DateTimeOffset now)
    {
        if (journal == null || rng == null) return null;
        string id = StoryCatalog.KeepsakeForSite(siteId ?? "");
        if (id == null) return null;
        if (journal.Story?.Collectibles?.Contains(id) == true) return null;
        if (rng.Next(100) >= 2) return null;
        var story = EnsureStory(journal);
        if (!story.Collectibles.Add(id)) return null;
        QueuePending(journal, id, "keepsake", now);
        return id;
    }

    public static string NextEvent(Journal journal)
    {
        var story = journal?.Story;
        if (story != null && story.PendingNotices != null)
        {
            foreach (var notice in story.PendingNotices)
            {
                if (notice == null || string.IsNullOrWhiteSpace(notice.Id)) continue;
                if (story.SeenEvents?.Contains(notice.Id) == true) continue;
                return notice.Id;
            }
        }
        if (story?.SeenEvents?.Contains(StoryCatalog.PrologueEvent) != true)
            return StoryCatalog.PrologueEvent;
        return null;
    }
}
