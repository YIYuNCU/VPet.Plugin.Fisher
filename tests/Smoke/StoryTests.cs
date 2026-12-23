using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using System.Text.Json.Serialization;
using VPet.Plugin.Fisher;
using VPet_Simulator.Windows.Interface;

internal static class StoryTests
{
    sealed class Scripted : Random
    {
        public int ShinyRoll = 1;
        public int KeepsakeRoll = 99;
        public int KeepsakeCalls;
        public override int Next(int maxValue)
        {
            if (maxValue == 200) return ShinyRoll;
            if (maxValue == 100)
            {
                KeepsakeCalls++;
                return KeepsakeRoll;
            }
            return base.Next(maxValue);
        }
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

    static long XpForLevel(int level)
    {
        long xp = 0;
        for (int l = 1; l < level; l++) xp += JournalRules.Need(l);
        return xp;
    }

    static FishDef Fish(ContentSnapshot content, string id) => content.Fish.First(f => f.SaveId == id);

    static SettlementService NewService(DirectoryInfo root, string name, ContentSnapshot content,
        Action<Journal> seed = null, bool fixture = false)
    {
        Fresh(root, name, out _);
        if (seed != null)
        {
            var journal = new Journal();
            seed(journal);
            ModStorage.Save(journal);
        }
        return new SettlementService(() => content, () => fixture);
    }

    static StoryChapterDef FakeChapter(string id, string siteId = "lake", string[] prerequisites = null,
        StoryObjectiveDef[] objectives = null) =>
        new(id, siteId, "测试章节", "测试人", prerequisites ?? [],
            objectives ?? [new(id + ".objective", StoryObjectiveKind.SpeciesAtSite, siteId, 1, false, "测试目标")],
            new("reward:" + id + ".complete"), [], [], "", "", null, null);

    static CodexEntry Discovered(string id, DateTimeOffset at) => new(id, 1, 500, at, 0, true, at);

    static void CatalogAndSetting(ContentSnapshot content)
    {
        StoryCatalog.Validate();
        StoryCatalog.Validate(null, new[] { "lake", "creek", "coast" });
        StoryCatalog.Validate(null, content.SiteIds);
        void Throws(Action action, string message)
        {
            try { action(); }
            catch (InvalidDataException) { return; }
            throw new Exception(message);
        }
        Throws(() => StoryCatalog.Validate(new[] { FakeChapter("a"), FakeChapter("a") }, new[] { "lake" }),
            "Duplicate chapter rejected");
        Throws(() => StoryCatalog.Validate(new[] { FakeChapter("a", prerequisites: new[] { "missing" }) },
            new[] { "lake" }), "Missing prerequisite rejected");
        Throws(() => StoryCatalog.Validate(new[]
        {
            FakeChapter("a", prerequisites: new[] { "b" }),
            FakeChapter("b", prerequisites: new[] { "a" })
        }, new[] { "lake" }), "Cyclic prerequisite rejected");

        // Setting.cs lives in the plugin assembly, which Smoke intentionally does not
        // reference as a project. Load the built plugin assembly to verify the real Setting type.
        string repo = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        string config = new DirectoryInfo(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory)).Parent?.Name ?? "Release";
        string pluginPath = Path.Combine(repo, "VPet.Plugin.Fisher", "bin", config, "net8.0-windows",
            "VPet.Plugin.Fisher.dll");
        R(File.Exists(pluginPath), "Plugin assembly missing for Setting check: " + pluginPath);
        var probe = new List<string> { Path.GetDirectoryName(pluginPath) };
        void AddDir(string path)
        {
            if (!string.IsNullOrEmpty(path) && Directory.Exists(path) && !probe.Contains(path)) probe.Add(path);
        }
        AddDir(Path.Combine(repo, "tests", "UI", "bin", "Release", "net10.0-windows"));
        AddDir(Path.Combine(repo, "tests", "UI", "bin", "Release", "net8.0-windows"));
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var tfm in new[] { "net8.0", "net6.0", "netstandard2.0" })
            AddDir(Path.Combine(home, ".nuget", "packages", "lineputscript", "1.11.9", "lib", tfm));
        AddDir(Path.Combine(home, ".nuget", "packages", "vpet-simulator.windows.interface", "1.1.0.58",
            "lib", "net8.0"));
        AssemblyLoadContext.Default.Resolving += (ctx, name) =>
        {
            foreach (var dir in probe)
            {
                string candidate = Path.Combine(dir, name.Name + ".dll");
                if (File.Exists(candidate)) return ctx.LoadFromAssemblyPath(candidate);
            }
            return null;
        };
        var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(pluginPath);
        var type = assembly.GetType("VPet.Plugin.Fisher.Setting", throwOnError: true);
        var setting = Activator.CreateInstance(type);
        var fixture = type.GetProperty("TestFixture");
        R(fixture != null && fixture.GetValue(setting) is false, "TestFixture default false");
        fixture.SetValue(setting, true);
        R(fixture.GetValue(setting) is true, "TestFixture set true");
        var getString = type.GetMethod("GetString", new[] { typeof(string), typeof(string) });
        R(getString != null &&
            (string)getString.Invoke(setting, new object[] { "TestFixture", "" }) == "1",
            "TestFixture persists string 1");
        var defaults = Activator.CreateInstance(type);
        R(fixture.GetValue(defaults) is false, "Fresh Setting default false");
        var bgmEnabled = type.GetProperty("BackgroundMusicEnabled");
        var bgmVolume = type.GetProperty("BackgroundMusicVolume");
        R(bgmEnabled != null && (bool)bgmEnabled.GetValue(defaults) && (int)bgmVolume.GetValue(defaults) == 35,
            "Background music defaults enabled at 35%");
        bgmEnabled.SetValue(setting, false);
        bgmVolume.SetValue(setting, -10);
        R((bool)bgmEnabled.GetValue(setting) is false && (int)bgmVolume.GetValue(setting) == 0,
            "Background music disable and lower volume clamp");
        bgmVolume.SetValue(setting, 150);
        R((int)bgmVolume.GetValue(setting) == 100, "Background music upper volume clamp");
        bgmVolume.SetValue(setting, 42);
        R((int)bgmVolume.GetValue(setting) == 42, "Background music volume persists");
        Console.WriteLine("PASS story catalog validation failures, Setting.TestFixture and background music settings");
    }

    static void UnlockGates(ContentSnapshot content)
    {
        long lv5 = XpForLevel(5), lv10 = XpForLevel(10);
        R(JournalRules.Level(lv5) == 5 && JournalRules.Level(lv10) == 10, "Level test XP");
        var creekGate = new Journal { Experience = lv5, Coins = 77 };
        R(!JournalRules.SyncUnlocks(creekGate, false, content) && !creekGate.UnlockedSites.Contains("creek") &&
            !JournalRules.IsSiteUnlocked(creekGate, "creek", false, content),
            "Lv5 without chapter 1 stays locked");
        creekGate.Story.CompletedChapters.Add(StoryCatalog.Ch1Id);
        R(!StoryEngine.ChapterUnlocked(new Journal { Experience = lv5 }, StoryCatalog.Chapter(StoryCatalog.Ch2Id), content),
            "Chapter 2 still level-gated");
        R(JournalRules.SyncUnlocks(creekGate, false, content) && creekGate.UnlockedSites.Contains("creek") &&
            JournalRules.IsSiteUnlocked(creekGate, "creek", false, content),
            "Lv5 plus chapter 1 unlocks creek");
        R(creekGate.Coins == 77 && creekGate.Transactions.Count == 0, "Unlock has no map fee");
        R(!creekGate.UnlockedSites.Contains("coast") && !JournalRules.IsSiteUnlocked(creekGate, "coast", false, content),
            "Coast still locked");

        var coastGate = new Journal { Experience = lv10, Coins = 55 };
        coastGate.Story.CompletedChapters.Add(StoryCatalog.Ch1Id);
        R(JournalRules.SyncUnlocks(coastGate, false, content) && !coastGate.UnlockedSites.Contains("coast") &&
            !JournalRules.IsSiteUnlocked(coastGate, "coast", false, content),
            "Lv10 plus chapter 1 only does not unlock coast");
        coastGate.Story.CompletedChapters.Add(StoryCatalog.Ch2Id);
        R(JournalRules.SyncUnlocks(coastGate, false, content) && coastGate.UnlockedSites.Contains("coast") &&
            JournalRules.IsSiteUnlocked(coastGate, "coast", false, content),
            "Lv10 plus chapter 2 unlocks coast");
        R(!JournalRules.SyncUnlocks(coastGate, false, content) && coastGate.Coins == 55 &&
            coastGate.Transactions.Count == 0, "Coast unlock has no fee and is idempotent");

        var chapterGate = new Journal();
        R(!StoryEngine.ChapterUnlocked(chapterGate, StoryCatalog.Chapter(StoryCatalog.Ch2Id), content),
            "Chapter 2 requires chapter 1");
        var lowLevel = new Journal();
        lowLevel.Story.CompletedChapters.Add(StoryCatalog.Ch1Id);
        lowLevel.Story.SiteProgress["creek"] = new SiteProgress
        {
            ManualRareCatches = 1,
            CaughtSpecies = new HashSet<string> { "10", "11", "12", "13", "15" }
        };
        StoryEngine.Evaluate(lowLevel, content, DateTimeOffset.Now);
        R(!StoryEngine.ChapterCompleted(lowLevel, StoryCatalog.Ch2Id),
            "Level 1 cannot complete level-gated chapter 2");
        chapterGate.Experience = lv5;
        chapterGate.Story.CompletedChapters.Add(StoryCatalog.Ch1Id);
        R(StoryEngine.ChapterUnlocked(chapterGate, StoryCatalog.Chapter(StoryCatalog.Ch2Id), content) &&
            !StoryEngine.ChapterUnlocked(chapterGate, StoryCatalog.Chapter(StoryCatalog.Ch3Id), content),
            "Chapter unlock uses prerequisites and level");
        chapterGate.Experience = lv10;
        R(!StoryEngine.ChapterUnlocked(chapterGate, StoryCatalog.Chapter(StoryCatalog.Ch3Id), content),
            "Chapter 3 requires chapter 2");
        chapterGate.Story.CompletedChapters.Add(StoryCatalog.Ch2Id);
        R(StoryEngine.ChapterUnlocked(chapterGate, StoryCatalog.Chapter(StoryCatalog.Ch3Id), content),
            "Chapter 3 unlocks with chapter 2 and Lv10");
        Console.WriteLine("PASS dual level/chapter gates, no map fee and SyncUnlocks/IsSiteUnlocked consistency");
    }

    static void ChapterOne(DirectoryInfo root, ContentSnapshot content)
    {
        var rng = new Scripted();
        var s = NewService(root, "ch1", content);
        R(s.Journal.AutoDeviceDurability == null, "New save has no auto device");
        R(s.Journal.Story is { CompletedChapters.Count: 0, ClaimedRewards.Count: 0, Collectibles.Count: 0 },
            "New save story empty");
        R(s.NextStoryEvent() == StoryCatalog.PrologueEvent, "Fresh NextStoryEvent falls back to prologue");

        var target01 = Fish(content, "01");
        var r1 = Guid.NewGuid();
        R(s.BeginManualRound(r1, ContentSnapshot.Bamboo, ContentSnapshot.Bread, false), "Begin manual round");
        R(s.OnManualBite(r1, target01, "lake"), "Manual bite records encounter");
        var encounter = s.Journal.Entry("01");
        R(encounter is { Count: 0, MaxGrams: 0, ShinyCount: 0, Encountered: true, RecordAt: null } &&
            encounter.FirstCaughtAt == default && !s.Journal.Story.SiteProgress.ContainsKey("lake"),
            "Encounter stage 1 without site progress");
        long sequence = s.Journal.Sequence;
        var pity = s.Journal.Pity;
        int rodDurability = s.Journal.Rods[0].Durability;
        R(s.OnManualBite(r1, target01, "lake") && s.Journal.Sequence == sequence &&
            s.Journal.Pity == pity && s.Journal.Rods[0].Durability == rodDurability &&
            s.Journal.Codex.Count == 1 && s.Journal.Codex[0].Count == 0,
            "Duplicate manual bite is idempotent");

        var first = s.Commit(r1, target01, rng, FishOrigin.Manual, 300, "lake", null, false);
        R(first != null && first.CaughtSiteId == "lake" && first.Locked && s.LastRecord,
            "First manual catch after encounter is first and protected");
        var codex01 = s.Journal.Entry("01");
        R(codex01 is { Count: 1, MaxGrams: 300, ShinyCount: 0, Encountered: true } &&
            codex01.FirstCaughtAt == first.CaughtAt && codex01.RecordAt == first.CaughtAt,
            "First catch still updates encounter count/date");
        var lakeProgress = s.Journal.Story.SiteProgress["lake"];
        R(lakeProgress.CaughtSpecies.SetEquals(["01"]) && lakeProgress.ManualCatches == 1 &&
            lakeProgress.ManualRareCatches == 0 && lakeProgress.HighTideCatches == 0 &&
            lakeProgress.LowTideCatches == 0 && lakeProgress.SoldFishCount == 0,
            "First lake progress");
        R(s.Journal.Experience == target01.XpBase && s.Journal.AutoDeviceDurability == null,
            "First catch XP and no device");
        R(s.Journal.Story.PendingNotices.Select(n => n.Id)
                .SequenceEqual([StoryCatalog.PrologueEvent, "vol1.ch1.intro"]),
            "Prologue queued before chapter intro");

        var f00 = s.Commit(Guid.NewGuid(), Fish(content, "00"), rng, FishOrigin.Manual,
            Fish(content, "00").Min, "lake", null, false);
        var f02 = s.Commit(Guid.NewGuid(), Fish(content, "02"), rng, FishOrigin.Manual,
            Fish(content, "02").Min, "lake", null, false);
        R(f00 != null && f02 != null && s.Journal.Story.SiteProgress["lake"].CaughtSpecies.Count == 3 &&
            s.Journal.Story.SiteProgress["lake"].ManualCatches == 3, "Three manual lake species");
        var ch1 = StoryCatalog.Chapter(StoryCatalog.Ch1Id);
        R(StoryEngine.ObjectiveProgress(s.Journal, ch1.Objectives[0]) == 1 &&
            StoryEngine.ObjectiveProgress(s.Journal, ch1.Objectives[1]) == 3 &&
            StoryEngine.ObjectiveProgress(s.Journal, ch1.Objectives[2]) == 0 &&
            !StoryEngine.ChapterCompleted(s.Journal, StoryCatalog.Ch1Id) &&
            s.Journal.AutoDeviceDurability == null && s.Journal.Story.ClaimedRewards.Count == 0,
            "Objectives before sale, chapter incomplete");
        R(s.Journal.Inventory.All(f => f.Locked), "First catches default protected");
        R(StoryEngine.SellGuideMode(s.Journal, content) == 2, "All protected lake fish guide mode 2");

        var lockedFish = s.Journal.Inventory.First(f => f.SpeciesId == "00");
        sequence = s.Journal.Sequence;
        var rejected = s.Sell([lockedFish.Id], out _);
        R(!rejected.Ok && s.Journal.Sequence == sequence && s.Journal.Inventory.Count == 3 &&
            s.Journal.Inventory.First(f => f.Id == lockedFish.Id).Locked &&
            s.Journal.Story.SiteProgress["lake"].SoldFishCount == 0 &&
            !StoryEngine.ChapterCompleted(s.Journal, StoryCatalog.Ch1Id) &&
            s.Journal.AutoDeviceDurability == null,
            "Protected first sale rejected without auto unlock");
        R(s.SetLocked(lockedFish.Id, false), "Explicit unlock");
        R(StoryEngine.SellGuideMode(s.Journal, content) == 1, "Sellable lake fish guide mode 1");

        var sale = s.Sell([lockedFish.Id], out long total);
        R(sale.Ok && total == lockedFish.PriceAtCatch && total > 0, "Unlocked first sale succeeds");
        var j = s.Journal;
        R(j.Coins == total && j.Inventory.Count == 2 &&
            StoryEngine.ChapterCompleted(j, StoryCatalog.Ch1Id), "Chapter 1 completes on first sale");
        R(j.AutoDeviceDurability == ContentSnapshot.AutoDeviceMax &&
            j.BaitUses.TryGetValue(ContentSnapshot.Worm, out int worm) && worm == 20 &&
            j.Story.ClaimedRewards.Contains("reward:vol1.ch1.complete"),
            "Chapter 1 reward device and worm granted once");
        R(j.Story.SiteProgress["lake"].SoldFishCount == 1, "Lake sold count recorded");
        var pending = j.Story.PendingNotices;
        R(pending.Any(n => n.Id == StoryCatalog.PrologueEvent && n.Kind == "prologue") &&
            pending.Any(n => n.Id == "vol1.ch1.intro" && n.Kind == "chapter") &&
            pending.Any(n => n.Id == "vol1.ch1.complete" && n.Kind == "chapter") &&
            pending.Select(n => n.Id).Distinct().Count() == pending.Count,
            "Chapter 1 pending events queued once");
        R(StoryEngine.SellGuideMode(j, content) == 0, "Guide mode 0 after chapter 1");

        long coins = j.Coins;
        int device = j.AutoDeviceDurability.Value;
        int claimed = j.Story.ClaimedRewards.Count;
        int pendingCount = j.Story.PendingNotices.Count;
        int collectibles = j.Story.Collectibles.Count;
        R(!s.Sell([lockedFish.Id], out _).Ok, "Duplicate sale rejected");
        R(s.Journal.Coins == coins && s.Journal.AutoDeviceDurability == device &&
            s.Journal.BaitUses[ContentSnapshot.Worm] == 20 &&
            s.Journal.Story.ClaimedRewards.Count == claimed, "Duplicate sale does not regrant");
        R(!StoryEngine.Evaluate(s.Journal, content, DateTimeOffset.Now), "Repeat Evaluate is stable");
        R(s.Journal.Story.PendingNotices.Count == pendingCount &&
            s.Journal.Story.Collectibles.Count == collectibles, "Repeat Evaluate does not duplicate notices");
        s.Reload();
        R(!s.ReadOnly && s.Journal.Coins == coins && s.Journal.AutoDeviceDurability == device &&
            s.Journal.BaitUses[ContentSnapshot.Worm] == 20 &&
            s.Journal.Story.ClaimedRewards.Count == claimed &&
            s.Journal.Story.CompletedChapters.Count == 1, "Reload does not regrant chapter 1");
        var reopened = ModStorage.Open(content);
        R(!reopened.ReadOnly && reopened.Journal.AutoDeviceDurability == device &&
            reopened.Journal.BaitUses[ContentSnapshot.Worm] == 20 &&
            reopened.Journal.Story.ClaimedRewards.Count == claimed, "Reopen does not regrant chapter 1");

        R(s.NextStoryEvent() == StoryCatalog.PrologueEvent, "Next event is prologue");
        sequence = s.Journal.Sequence;
        R(s.MarkEventSeen(StoryCatalog.PrologueEvent, true), "Skip prologue");
        R(s.Journal.Story.SeenEvents.Contains(StoryCatalog.PrologueEvent) &&
            !s.Journal.Story.PendingNotices.Any(n => n.Id == StoryCatalog.PrologueEvent) &&
            s.Journal.Sequence == sequence + 1, "Skipped prologue marked seen");
        R(s.Journal.Coins == coins && s.Journal.AutoDeviceDurability == device &&
            s.Journal.BaitUses[ContentSnapshot.Worm] == 20 &&
            s.Journal.Story.ClaimedRewards.Count == claimed, "Skipping keeps rewards");
        R(s.NextStoryEvent() == "vol1.ch1.intro", "Intro is next after prologue");
        sequence = s.Journal.Sequence;
        R(s.MarkEventSeen(StoryCatalog.PrologueEvent, true) && s.Journal.Sequence == sequence,
            "Already seen event is idempotent without rewrite");
        R(s.MarkEventSeen("vol1.ch1.intro", false), "Read intro");
        R(s.NextStoryEvent() == "vol1.ch1.complete", "Complete event follows intro");
        R(s.MarkEventSeen("vol1.ch1.complete", true), "Skip complete event");
        R(s.NextStoryEvent() == null, "No unseen events remain");
        R(s.Journal.Story.SeenEvents.Contains("vol1.ch1.intro") &&
            s.Journal.Story.SeenEvents.Contains("vol1.ch1.complete") &&
            s.Journal.Coins == coins && s.Journal.AutoDeviceDurability == device &&
            s.Journal.BaitUses[ContentSnapshot.Worm] == 20 && s.Journal.Story.ClaimedRewards.Count == claimed &&
            !StoryEngine.Evaluate(s.Journal, content, DateTimeOffset.Now),
            "Seen/skip/replay does not regrant or requeue");

        // Automatic catches contribute to species discovery while manual-only objectives still exclude them.
        var autoService = NewService(root, "ch1-auto", content, seed =>
        {
            seed.AutoDeviceDurability = ContentSnapshot.AutoDeviceMax;
            seed.BaitUses[ContentSnapshot.Bread] = 30;
        });
        var autoRng = new Scripted();
        autoService.Commit(Guid.NewGuid(), target01, autoRng, FishOrigin.Manual, target01.Min, "lake", null, false);
        foreach (var id in new[] { "00", "02" })
        {
            var target = Fish(content, id);
            R(autoService.CompleteAuto(Guid.NewGuid(), target, ContentSnapshot.Bamboo, ContentSnapshot.Bread,
                autoRng, true, out var autoFish, target.Min, "lake", false) && autoFish != null &&
                autoFish.Origin == FishOrigin.Automatic && autoFish.CaughtSiteId == "lake",
                "Automatic catch at lake");
        }
        var aj = autoService.Journal;
        R(aj.Story.SiteProgress["lake"].CaughtSpecies.Count == 3 &&
            aj.Story.SiteProgress["lake"].ManualCatches == 1 &&
            aj.Story.SiteProgress["lake"].ManualRareCatches == 0 &&
            StoryEngine.ObjectiveProgress(aj, ch1.Objectives[1]) == 3 &&
            StoryEngine.ObjectiveProgress(aj, ch1.Objectives[0]) == 1 &&
            !StoryEngine.ChapterCompleted(aj, StoryCatalog.Ch1Id) &&
            aj.AutoDeviceDurability == ContentSnapshot.AutoDeviceMax - 2 &&
            aj.Coins == 0 && aj.Story.ClaimedRewards.Count == 0,
            "Automatic species count toward discovery, not manual objective or chapter reward");
        Console.WriteLine("PASS chapter 1 encounter/first catch, auto+manual species, protected sale, idempotent rewards and events");
    }

    static void ChapterTwo(DirectoryInfo root, ContentSnapshot content)
    {
        var s = NewService(root, "ch2", content, seed =>
        {
            seed.Experience = XpForLevel(5);
            seed.Coins = 50;
            seed.AutoDeviceDurability = ContentSnapshot.AutoDeviceMax;
            seed.BaitUses[ContentSnapshot.Bread] = 30;
            seed.BaitUses[ContentSnapshot.Shrimp] = 5;
            seed.Story.CompletedChapters.Add(StoryCatalog.Ch1Id);
            seed.Story.ClaimedRewards.Add("reward:vol1.ch1.complete");
        });
        var rng = new Scripted { KeepsakeRoll = 99 };
        R(StoryEngine.ChapterUnlocked(s.Journal, StoryCatalog.Chapter(StoryCatalog.Ch2Id), content) &&
            !StoryEngine.ChapterUnlocked(s.Journal, StoryCatalog.Chapter(StoryCatalog.Ch3Id), content),
            "Chapter 2 unlocked, chapter 3 still locked");
        foreach (var id in new[] { "10", "15" })
        {
            var target = Fish(content, id);
            var fish = s.Commit(Guid.NewGuid(), target, rng, FishOrigin.Manual, target.Min, "creek", null, false);
            R(fish != null && fish.CaughtSiteId == "creek", "Manual creek catch " + id);
        }
        foreach (var id in new[] { "11", "12", "13" })
        {
            var target = Fish(content, id);
            R(s.CompleteAuto(Guid.NewGuid(), target, ContentSnapshot.Bamboo, ContentSnapshot.Bread,
                rng, true, out var fish, target.Min, "creek", false) && fish != null,
                "Auto creek catch " + id);
        }
        var j = s.Journal;
        var creek = j.Story.SiteProgress["creek"];
        R(creek.CaughtSpecies.SetEquals(["10", "11", "12", "13", "15"]) && creek.ManualCatches == 2 &&
            creek.ManualRareCatches == 1, "Creek species and manual rare counted");
        R(StoryEngine.ChapterCompleted(j, StoryCatalog.Ch2Id) &&
            j.Story.ClaimedRewards.Contains("reward:vol1.ch2.complete"), "Chapter 2 completes");
        R(j.Coins == 150 && j.BaitUses[ContentSnapshot.Shrimp] == 25, "Chapter 2 coins and shrimp additive");
        R(j.Story.Collectibles.Contains("collectible:creek_gauge_rubbing") &&
            j.Story.Collectibles.All(c => !c.StartsWith("keepsake:")), "Chapter 2 collectible, no keepsake");
        R(j.Inventory.All(f => !f.Shiny) &&
            j.Inventory.All(f => Fish(content, f.SpeciesId).Rank < 5) &&
            j.Codex.All(c => c.SpeciesId is not ("09" or "19" or "29")),
            "Chapter 2 completes without king/shiny/keepsake");
        R(j.Story.PendingNotices.Any(n => n.Id == "vol1.ch2.intro" && n.Kind == "chapter") &&
            j.Story.PendingNotices.Any(n => n.Id == "vol1.ch2.complete" && n.Kind == "chapter") &&
            j.Story.PendingNotices.Any(n => n.Id == "collectible:creek_gauge_rubbing" && n.Kind == "collectible"),
            "Chapter 2 pending notices");

        long coins = j.Coins;
        int shrimp = j.BaitUses[ContentSnapshot.Shrimp];
        int claimed = j.Story.ClaimedRewards.Count;
        int collectibles = j.Story.Collectibles.Count;
        int pending = j.Story.PendingNotices.Count;
        R(!StoryEngine.Evaluate(j, content, DateTimeOffset.Now), "Chapter 2 repeat Evaluate stable");
        s.Reload();
        R(s.Journal.Coins == coins && s.Journal.BaitUses[ContentSnapshot.Shrimp] == shrimp &&
            s.Journal.Story.ClaimedRewards.Count == claimed &&
            s.Journal.Story.Collectibles.Count == collectibles &&
            s.Journal.Story.PendingNotices.Count == pending, "Chapter 2 reload does not regrant");

        var prereq = new Journal { Experience = XpForLevel(5) };
        var progress = new SiteProgress();
        progress.CaughtSpecies.UnionWith(["10", "11", "12", "13", "14"]);
        progress.ManualRareCatches = 1;
        prereq.Story.SiteProgress["creek"] = progress;
        StoryEngine.Evaluate(prereq, content, DateTimeOffset.Now);
        R(!StoryEngine.ChapterCompleted(prereq, StoryCatalog.Ch2Id), "Chapter 2 blocked without chapter 1 prerequisite");
        prereq.Story.CompletedChapters.Add(StoryCatalog.Ch1Id);
        StoryEngine.Evaluate(prereq, content, DateTimeOffset.Now);
        R(StoryEngine.ChapterCompleted(prereq, StoryCatalog.Ch2Id), "Chapter 2 completes when prerequisite met");
        Console.WriteLine("PASS chapter 2 mix manual/auto 5 species, manual rare, additive rewards and idempotency");
    }

    static void ChapterThree(DirectoryInfo root, ContentSnapshot content)
    {
        var s = NewService(root, "ch3", content, seed =>
        {
            seed.Experience = XpForLevel(10);
            seed.Coins = 10;
            seed.AutoDeviceDurability = ContentSnapshot.AutoDeviceMax;
            seed.BaitUses[ContentSnapshot.Bread] = 30;
            seed.Story.CompletedChapters.Add(StoryCatalog.Ch1Id);
            seed.Story.CompletedChapters.Add(StoryCatalog.Ch2Id);
            seed.Story.ClaimedRewards.Add("reward:vol1.ch1.complete");
            seed.Story.ClaimedRewards.Add("reward:vol1.ch2.complete");
        });
        var rng = new Scripted();
        var ids = new[] { "20", "21", "22", "23", "24", "25" };
        for (int i = 0; i < ids.Length; i++)
        {
            var target = Fish(content, ids[i]);
            bool highTide = i % 2 == 0;
            var fish = s.Commit(Guid.NewGuid(), target, rng, FishOrigin.Manual, target.Min, "coast", highTide, false);
            R(fish != null && fish.CaughtSiteId == "coast", "Manual coast catch " + ids[i]);
        }
        var t26 = Fish(content, "26");
        R(s.CompleteAuto(Guid.NewGuid(), t26, ContentSnapshot.Bamboo, ContentSnapshot.Bread,
            rng, true, out var autoFish, t26.Min, "coast", true) && autoFish != null &&
            autoFish.CaughtSiteId == "coast", "Auto high-tide coast catch");
        var j = s.Journal;
        var coast = j.Story.SiteProgress["coast"];
        R(coast.CaughtSpecies.Count == 7 && coast.HighTideCatches == 4 && coast.LowTideCatches == 3,
            "Coast species and tide counts");
        R(StoryEngine.ChapterCompleted(j, StoryCatalog.Ch3Id) &&
            j.Story.ClaimedRewards.Contains("reward:vol1.ch3.complete"), "Chapter 3 completes");
        R(j.Coins == 210, "Chapter 3 coins");
        R(j.Story.Collectibles.Contains("collectible:route_map") &&
            j.Story.Collectibles.Contains("title:lighthouse_recorder"), "Chapter 3 route map and title");
        R(!StoryEngine.EpilogueCompleted(j) && !j.Story.Collectibles.Contains(StoryCatalog.TitleMessenger),
            "No epilogue without kings");
        R(j.Inventory.All(f => !f.Shiny) && j.Inventory.All(f => Fish(content, f.SpeciesId).Rank < 5),
            "Chapter 3 without king or shiny");
        R(j.Story.PendingNotices.Any(n => n.Id == StoryCatalog.Ch3Id + ".complete" && n.Kind == "chapter") &&
            j.Story.PendingNotices.Any(n => n.Id == "collectible:route_map" && n.Kind == "collectible") &&
            j.Story.PendingNotices.Any(n => n.Id == "title:lighthouse_recorder" && n.Kind == "title"),
            "Chapter 3 pending notices");

        int claimed = j.Story.ClaimedRewards.Count;
        int collectibles = j.Story.Collectibles.Count;
        int pending = j.Story.PendingNotices.Count;
        long coins = j.Coins;
        R(!StoryEngine.Evaluate(j, content, DateTimeOffset.Now), "Chapter 3 repeat Evaluate stable");
        s.Reload();
        R(s.Journal.Coins == coins && s.Journal.Story.ClaimedRewards.Count == claimed &&
            s.Journal.Story.Collectibles.Count == collectibles &&
            s.Journal.Story.PendingNotices.Count == pending, "Chapter 3 reload does not regrant");
        Console.WriteLine("PASS chapter 3 7 species, high/low tide, route map/title and no-king completion");
    }

    static void Epilogue(ContentSnapshot content)
    {
        var stamp = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.FromHours(8));
        var missing = new Journal();
        missing.Story.CompletedChapters.Add(StoryCatalog.Ch1Id);
        missing.Story.CompletedChapters.Add(StoryCatalog.Ch2Id);
        missing.Story.CompletedChapters.Add(StoryCatalog.Ch3Id);
        missing.Codex.Add(Discovered("09", stamp));
        missing.Codex.Add(Discovered("19", stamp));
        StoryEngine.Evaluate(missing, content, stamp);
        R(!StoryEngine.EpilogueUnlocked(missing, content) && !StoryEngine.EpilogueCompleted(missing) &&
            !missing.Story.Collectibles.Contains(StoryCatalog.TitleMessenger) &&
            !missing.Story.ClaimedRewards.Contains("reward:vol1.epilogue.complete"),
            "Missing one king keeps epilogue locked");
        missing.Codex.Add(Discovered("29", stamp));
        R(missing.Inventory.Count == 0 && StoryEngine.EpilogueUnlocked(missing, content),
            "Historical codex kings unlock epilogue without live fish");
        R(StoryEngine.Evaluate(missing, content, stamp) && StoryEngine.EpilogueCompleted(missing) &&
            missing.Story.CompletedChapters.Contains(StoryCatalog.EpilogueEvent),
            "Epilogue completes");
        R(missing.Story.ClaimedRewards.Contains("reward:vol1.epilogue.complete") &&
            missing.Story.Collectibles.Contains(StoryCatalog.TitleMessenger) &&
            missing.Coins == 0, "Epilogue title granted once with no coins");
        R(missing.Story.PendingNotices.Any(n => n.Id == StoryCatalog.EpilogueEvent && n.Kind == "epilogue") &&
            missing.Story.PendingNotices.Any(n => n.Id == StoryCatalog.TitleMessenger && n.Kind == "title"),
            "Epilogue notices");
        int claimed = missing.Story.ClaimedRewards.Count;
        int pending = missing.Story.PendingNotices.Count;
        int titleCount = missing.Story.Collectibles.Count(c => c == StoryCatalog.TitleMessenger);
        R(!StoryEngine.Evaluate(missing, content, stamp) &&
            missing.Story.ClaimedRewards.Count == claimed &&
            missing.Story.PendingNotices.Count == pending &&
            missing.Story.Collectibles.Count(c => c == StoryCatalog.TitleMessenger) == titleCount,
            "Epilogue repeat Evaluate stable");

        var early = new Journal { Experience = XpForLevel(10) };
        early.Story.CompletedChapters.Add(StoryCatalog.Ch1Id);
        early.Story.CompletedChapters.Add(StoryCatalog.Ch2Id);
        early.Codex.Add(Discovered("09", stamp));
        early.Codex.Add(Discovered("19", stamp));
        early.Codex.Add(Discovered("29", stamp));
        var coast = new SiteProgress();
        coast.CaughtSpecies.UnionWith(["20", "21", "22", "23", "24", "25", "26"]);
        coast.HighTideCatches = 1;
        coast.LowTideCatches = 1;
        early.Story.SiteProgress["coast"] = coast;
        R(StoryEngine.Evaluate(early, content, stamp), "Early kings plus chapter 3 complete evaluates");
        R(early.Story.CompletedChapters.Contains(StoryCatalog.Ch3Id) &&
            early.Story.CompletedChapters.Contains(StoryCatalog.EpilogueEvent) &&
            early.Story.ClaimedRewards.Contains("reward:vol1.ch3.complete") &&
            early.Story.ClaimedRewards.Contains("reward:vol1.epilogue.complete") &&
            early.Story.Collectibles.Count(c => c == StoryCatalog.TitleMessenger) == 1 && early.Coins == 200,
            "Early kings trigger chapter 3 and epilogue without duplicates");
        pending = early.Story.PendingNotices.Count;
        R(!StoryEngine.Evaluate(early, content, stamp) &&
            early.Story.PendingNotices.Count == pending, "Early kings no duplicate epilogue");

        var noMap = new Journal { Experience = XpForLevel(10) };
        noMap.Story.CompletedChapters.Add(StoryCatalog.EpilogueEvent);
        R(!JournalRules.SyncUnlocks(noMap, false, content) && !noMap.UnlockedSites.Contains("creek") &&
            !noMap.UnlockedSites.Contains("coast") &&
            StoryCatalog.Chapters.All(c => !(c.Prerequisites ?? []).Contains(StoryCatalog.EpilogueEvent)) &&
            content.SiteDefs.All(s => s.RequiresChapter != StoryCatalog.EpilogueEvent),
            "Epilogue is not a map prerequisite");

        var defense = new Journal();
        defense.Story.CompletedChapters.Add(StoryCatalog.EpilogueEvent);
        StoryEngine.Evaluate(defense, content, stamp);
        R(defense.Story.Collectibles.Contains(StoryCatalog.TitleMessenger) &&
            defense.Story.ClaimedRewards.Contains("reward:vol1.epilogue.complete"),
            "Defensive title grant for completed epilogue");
        R(defense.Story.CompletedChapters.Contains(StoryCatalog.AfterwordEvent) &&
            StoryEngine.AfterwordCompleted(defense) &&
            defense.Story.PendingNotices.Any(n => n.Id == StoryCatalog.AfterwordEvent && n.Kind == "afterword"),
            "Completed epilogue queues afterword once");
        int afterPending = defense.Story.PendingNotices.Count;
        R(!StoryEngine.Evaluate(defense, content, stamp) &&
            defense.Story.PendingNotices.Count == afterPending,
            "Afterword repeat Evaluate stable");

        var preFinale = new Journal();
        preFinale.Story.CompletedChapters.Add(StoryCatalog.Ch1Id);
        preFinale.Story.CompletedChapters.Add(StoryCatalog.Ch2Id);
        preFinale.Story.CompletedChapters.Add(StoryCatalog.Ch3Id);
        StoryEngine.Evaluate(preFinale, content, stamp);
        R(!preFinale.Story.CompletedChapters.Contains(StoryCatalog.AfterwordEvent) &&
            !StoryEngine.AfterwordCompleted(preFinale) &&
            !preFinale.Story.PendingNotices.Any(n => n.Id == StoryCatalog.AfterwordEvent),
            "Afterword locked before volume 1 finale");
        Console.WriteLine("PASS epilogue historical kings, missing king lock, early collection, afterword gating and no map prerequisite");
    }

    static void DiscoveriesAndPostcards(ContentSnapshot content)
    {
        var stamp = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.FromHours(8));
        var all = new Journal();
        foreach (var species in Species.All)
            all.Codex.Add(new CodexEntry(species.Id, 1, 500, stamp, 0, true, stamp));
        R(StoryEngine.Evaluate(all, content, stamp), "All 30 discovered evaluate");
        var story = all.Story;
        R(story.Collectibles.Contains(StoryCatalog.TitleAlongTheWay) &&
            story.Collectibles.Contains("postcard:lake") &&
            story.Collectibles.Contains("postcard:creek") &&
            story.Collectibles.Contains("postcard:coast"), "Along-the-way title and three postcards");
        R(story.PendingNotices[0].Id == StoryCatalog.PrologueEvent && story.PendingNotices[0].Kind == "prologue",
            "Prologue first");
        R(story.PendingNotices.Count(n => n.Id == StoryCatalog.TitleAlongTheWay && n.Kind == "title") == 1 &&
            story.PendingNotices.Count(n => n.Id == "postcard:lake" && n.Kind == "postcard") == 1 &&
            story.PendingNotices.Count(n => n.Id == "postcard:creek" && n.Kind == "postcard") == 1 &&
            story.PendingNotices.Count(n => n.Id == "postcard:coast" && n.Kind == "postcard") == 1,
            "Discovery notices queued once with kinds");
        int pending = story.PendingNotices.Count;
        int collectibles = story.Collectibles.Count;
        R(!StoryEngine.Evaluate(all, content, stamp) &&
            story.PendingNotices.Count == pending && story.Collectibles.Count == collectibles,
            "Repeat discovery Evaluate does not duplicate");

        var partial = new Journal();
        foreach (var id in Enumerable.Range(0, 10).Select(i => i.ToString("D2")))
            partial.Codex.Add(new CodexEntry(id, 1, 500, stamp, 0, true, stamp));
        foreach (var id in Enumerable.Range(20, 10).Select(i => i.ToString("D2")))
            partial.Codex.Add(new CodexEntry(id, 1, 500, stamp, 0, true, stamp));
        foreach (var id in Enumerable.Range(10, 9).Select(i => i.ToString("D2")))
            partial.Codex.Add(new CodexEntry(id, 1, 500, stamp, 0, true, stamp));
        partial.Codex.Add(new CodexEntry("test.fixture:marsh_loach", 1, 500, stamp, 0, true, stamp));
        R(StoryEngine.Evaluate(partial, content, stamp), "Partial discovery evaluate");
        R(partial.Story.Collectibles.Contains("postcard:lake") &&
            partial.Story.Collectibles.Contains("postcard:coast") &&
            !partial.Story.Collectibles.Contains("postcard:creek") &&
            !partial.Story.Collectibles.Contains(StoryCatalog.TitleAlongTheWay),
            "External fish does not widen native rosters");
        partial.Codex.Add(new CodexEntry("19", 0, 0, default, 0, true, null));
        R(!StoryEngine.Evaluate(partial, content, stamp) &&
            !partial.Story.Collectibles.Contains("postcard:creek") &&
            !partial.Story.Collectibles.Contains(StoryCatalog.TitleAlongTheWay),
            "Encounter stage 0 Count=0 not discovered");
        var index = partial.Codex.FindIndex(c => c.SpeciesId == "19");
        partial.Codex[index] = partial.Codex[index] with { Count = 1, MaxGrams = 500, FirstCaughtAt = stamp, RecordAt = stamp };
        R(StoryEngine.Evaluate(partial, content, stamp) &&
            partial.Story.Collectibles.Contains("postcard:creek") &&
            partial.Story.Collectibles.Contains(StoryCatalog.TitleAlongTheWay),
            "Tenth creek species grants postcard and full title");
        R(partial.Story.PendingNotices.Count(n => n.Id == "postcard:lake") == 1 &&
            partial.Story.PendingNotices.Count(n => n.Id == "postcard:coast") == 1 &&
            partial.Story.PendingNotices.Count(n => n.Id == "postcard:creek") == 1 &&
            partial.Story.PendingNotices.Count(n => n.Id == StoryCatalog.TitleAlongTheWay) == 1,
            "Postcard/title pending notices not duplicated");
        Console.WriteLine("PASS 30-species title, native 10-species postcards, external isolation and repeat stability");
    }

    static void Endgame(ContentSnapshot content)
    {
        var stamp = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.FromHours(8));
        var all = new Journal();
        foreach (var species in Species.All)
            all.Codex.Add(Discovered(species.Id, stamp));
        R(StoryEngine.NativeDiscoveredCount(all) == 30 && StoryEngine.GuardianRecordedCount(all) == 3 &&
            !StoryEngine.EndgameComplete(all), "All species without epilogue is not endgame complete");
        StoryEngine.Evaluate(all, content, stamp);
        R(!all.Story.Collectibles.Contains(StoryCatalog.TitleVolumeComplete) &&
            !all.Story.ClaimedRewards.Contains("reward:vol1.endgame.complete"),
            "Endgame reward waits for hidden epilogue");
        all.Story.CompletedChapters.Add(StoryCatalog.Ch1Id);
        all.Story.CompletedChapters.Add(StoryCatalog.Ch2Id);
        all.Story.CompletedChapters.Add(StoryCatalog.Ch3Id);
        R(StoryEngine.Evaluate(all, content, stamp) && StoryEngine.EpilogueCompleted(all) &&
            StoryEngine.EndgameComplete(all) && all.Story.Collectibles.Contains(StoryCatalog.TitleVolumeComplete) &&
            all.Story.ClaimedRewards.Contains("reward:vol1.endgame.complete"),
            "All 30 species plus epilogue grants endgame title");
        R(all.Story.PendingNotices.Count(n => n.Id == StoryCatalog.TitleVolumeComplete && n.Kind == "title") == 1 &&
            all.Coins == 0, "Endgame title notice queued once with no coins");
        int pending = all.Story.PendingNotices.Count;
        int collectibles = all.Story.Collectibles.Count;
        R(!StoryEngine.Evaluate(all, content, stamp) &&
            all.Story.PendingNotices.Count == pending && all.Story.Collectibles.Count == collectibles,
            "Endgame repeat Evaluate stable");

        var partial = new Journal();
        foreach (var species in Species.All.Where(s => s.Id != "28"))
            partial.Codex.Add(Discovered(species.Id, stamp));
        partial.Story.CompletedChapters.Add(StoryCatalog.EpilogueEvent);
        StoryEngine.Evaluate(partial, content, stamp);
        R(!StoryEngine.EndgameComplete(partial) &&
            !partial.Story.Collectibles.Contains(StoryCatalog.TitleVolumeComplete),
            "Missing one native species keeps endgame reward locked");

        var defense = new Journal();
        foreach (var species in Species.All)
            defense.Codex.Add(Discovered(species.Id, stamp));
        defense.Story.CompletedChapters.Add(StoryCatalog.EpilogueEvent);
        R(StoryEngine.Evaluate(defense, content, stamp) && StoryEngine.EndgameComplete(defense) &&
            defense.Story.Collectibles.Contains(StoryCatalog.TitleVolumeComplete),
            "Defensive endgame grant for completed epilogue and full codex");
        Console.WriteLine("PASS endgame collection title: 30 species + epilogue gating, one-time notice and repeat stability");
    }

    static void Keepsakes(DirectoryInfo root, ContentSnapshot content)
    {
        var seedPity = new PityState(3, 4, 5, 6);
        var s = NewService(root, "keepsake", content, seed =>
        {
            seed.AutoDeviceDurability = ContentSnapshot.AutoDeviceMax;
            seed.BaitUses[ContentSnapshot.Bread] = 30;
            seed.Pity = seedPity;
        });
        var rng = new Scripted { ShinyRoll = 1, KeepsakeRoll = 0 };
        var lakeTarget = Fish(content, "01");
        var first = s.Commit(Guid.NewGuid(), lakeTarget, rng, FishOrigin.Manual, lakeTarget.Min, "lake", null, false);
        R(first != null && s.Journal.Story.Collectibles.Contains("keepsake:lake_bottle") &&
            rng.KeepsakeCalls == 1, "Roll 0 triggers lake keepsake");
        R(s.Journal.Story.PendingNotices.Any(n => n.Id == "keepsake:lake_bottle" && n.Kind == "keepsake"),
            "Keepsake pending kind");
        R(s.Journal.Inventory.Count == 1 && s.Journal.Codex.Count == 1 &&
            s.Journal.Codex.Single().SpeciesId == "01" && s.Journal.Pity == seedPity,
            "Keepsake does not add fish/codex or alter pity");
        int calls = rng.KeepsakeCalls;
        var second = s.Commit(Guid.NewGuid(), lakeTarget, rng, FishOrigin.Manual, lakeTarget.Min + 50, "lake", null, false);
        R(second != null && rng.KeepsakeCalls == calls && s.Journal.Inventory.Count == 2 &&
            s.Journal.Story.PendingNotices.Count(n => n.Id == "keepsake:lake_bottle") == 1,
            "Owned keepsake is not rerolled");
        rng.KeepsakeRoll = 1;
        calls = rng.KeepsakeCalls;
        var creekTarget = Fish(content, "10");
        s.Commit(Guid.NewGuid(), creekTarget, rng, FishOrigin.Manual, creekTarget.Min, "creek", null, false);
        R(s.Journal.Story.Collectibles.Contains("keepsake:creek_diary") && rng.KeepsakeCalls == calls + 1,
            "Roll 1 triggers creek keepsake");
        rng.KeepsakeRoll = 99;
        calls = rng.KeepsakeCalls;
        var coastTarget = Fish(content, "20");
        s.Commit(Guid.NewGuid(), coastTarget, rng, FishOrigin.Manual, coastTarget.Min, "coast", null, false);
        R(!s.Journal.Story.Collectibles.Contains("keepsake:coast_key") && rng.KeepsakeCalls == calls + 1,
            "Roll 99 does not trigger keepsake");
        rng.KeepsakeRoll = 0;
        calls = rng.KeepsakeCalls;
        s.Commit(Guid.NewGuid(), coastTarget, rng, FishOrigin.Manual, coastTarget.Min, "coast", null, true);
        R(!s.Journal.Story.Collectibles.Contains("keepsake:coast_key") && rng.KeepsakeCalls == calls,
            "Forced pity skips keepsake roll");
        calls = rng.KeepsakeCalls;
        var king = Fish(content, "29");
        s.Commit(Guid.NewGuid(), king, rng, FishOrigin.Manual, king.Min, "coast", null, false);
        R(!s.Journal.Story.Collectibles.Contains("keepsake:coast_key") && rng.KeepsakeCalls == calls,
            "King skips keepsake roll");
        calls = rng.KeepsakeCalls;
        R(s.CompleteAuto(Guid.NewGuid(), coastTarget, ContentSnapshot.Bamboo, ContentSnapshot.Bread,
            rng, true, out var autoFish, coastTarget.Min, "coast", false) && autoFish != null &&
            !s.Journal.Story.Collectibles.Contains("keepsake:coast_key") && rng.KeepsakeCalls == calls,
            "Automatic success skips keepsake roll");
        int inventoryBefore = s.Journal.Inventory.Count;
        calls = rng.KeepsakeCalls;
        R(s.CompleteAuto(Guid.NewGuid(), coastTarget, ContentSnapshot.Bamboo, ContentSnapshot.Bread,
            rng, false, out var missed, coastTarget.Min, "coast", false) && missed == null &&
            s.Journal.Inventory.Count == inventoryBefore &&
            !s.Journal.Story.Collectibles.Contains("keepsake:coast_key") && rng.KeepsakeCalls == calls,
            "Automatic failure skips keepsake roll");
        calls = rng.KeepsakeCalls;
        s.Commit(Guid.NewGuid(), lakeTarget, rng, FishOrigin.Manual, lakeTarget.Min, "test.fixture:reed_marsh", null, false);
        R(rng.KeepsakeCalls == calls && s.Journal.Pity == seedPity &&
            !s.Journal.Story.Collectibles.Contains("keepsake:coast_key"),
            "Unmapped site has no keepsake and pity stays unchanged");
        R(s.Journal.Story.SiteProgress.ContainsKey("test.fixture:reed_marsh"),
            "Unmapped site progress still recorded");
        Console.WriteLine("PASS keepsake 2% manual/non-king/non-forced-pity, first-only and no side effects");
    }

    static void SellGuide(DirectoryInfo root, ContentSnapshot content)
    {
        var stamp = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.FromHours(8));
        Guid Id() => Guid.NewGuid();
        FishInstance Bag(string species, FishOrigin origin, bool locked, string site, long price = 8) =>
            new(Id(), species, 300, stamp, false, origin, FishLocation.FishBag, locked, price, site);

        R(StoryEngine.SellGuideMode(new Journal(), content) == 2, "No lake fish -> 2");
        var onlyCreek = new Journal { Inventory = [Bag("01", FishOrigin.Manual, false, "creek")] };
        R(StoryEngine.SellGuideMode(onlyCreek, content) == 2, "Creek-caught fish -> 2");
        var lockedLake = new Journal { Inventory = [Bag("01", FishOrigin.Manual, true, "lake")] };
        R(StoryEngine.SellGuideMode(lockedLake, content) == 2, "Locked lake fish -> 2");
        var legacyLake = new Journal { Inventory = [Bag("01", FishOrigin.Legacy, false, "", 0)] };
        R(StoryEngine.SellGuideMode(legacyLake, content) == 2, "Legacy lake fish -> 2");
        var sellableLake = new Journal { Inventory = [Bag("01", FishOrigin.Manual, false, "lake")] };
        R(StoryEngine.SellGuideMode(sellableLake, content) == 1, "Sellable lake fish -> 1");
        var fallbackLake = new Journal { Inventory = [Bag("05", FishOrigin.Manual, false, "")] };
        R(StoryEngine.SellGuideMode(fallbackLake, content) == 1, "Empty site builtin lake species fallback -> 1");
        var externalShared = new Journal
        {
            Inventory = [Bag("01", FishOrigin.Manual, false, "test.fixture:reed_marsh")]
        };
        R(StoryEngine.SellGuideMode(externalShared, content) == 2,
            "Shared species caught at reed marsh does not count as lake");
        var emptyCreek = new Journal { Inventory = [Bag("10", FishOrigin.Manual, false, "")] };
        R(StoryEngine.SellGuideMode(emptyCreek, content) == 2, "Empty site creek species is not lake fallback");
        var doneObjective = new Journal();
        doneObjective.Story.SiteProgress["lake"] = new SiteProgress { SoldFishCount = 1 };
        R(StoryEngine.SellGuideMode(doneObjective, content) == 0, "First-sell objective done -> 0");
        var doneChapter = new Journal();
        doneChapter.Story.CompletedChapters.Add(StoryCatalog.Ch1Id);
        R(StoryEngine.SellGuideMode(doneChapter, content) == 0, "Chapter 1 completed -> 0");

        var saleJournal = new Journal();
        StoryEngine.RecordSale(saleJournal, new[]
        {
            Bag("05", FishOrigin.Manual, false, ""),
            Bag("01", FishOrigin.Legacy, false, ""),
            Bag("06", FishOrigin.Manual, false, "test.fixture:reed_marsh")
        });
        R(saleJournal.Story.SiteProgress.TryGetValue("lake", out var lakeSale) && lakeSale.SoldFishCount == 1 &&
            saleJournal.Story.SiteProgress.TryGetValue("test.fixture:reed_marsh", out var reedSale) &&
            reedSale.SoldFishCount == 1, "Sale attribution uses caught site and builtin fallback only");

        var s = NewService(root, "sell-guide", content);
        var target = Fish(content, "01");
        var rng = new Scripted();
        var caught = s.Commit(Guid.NewGuid(), target, rng, FishOrigin.Manual, target.Min, "lake", null, false);
        R(caught != null && caught.Locked && StoryEngine.SellGuideMode(s.Journal, content) == 2,
            "Single protected lake fish shows guide mode 2");
        long sequence = s.Journal.Sequence;
        R(!s.Sell([caught.Id], out _).Ok && s.Journal.Sequence == sequence &&
            s.Journal.Inventory.Single().Locked &&
            s.Journal.Story.SiteProgress["lake"].SoldFishCount == 0,
            "First-sale guide does not auto unlock protected fish");
        R(s.SetLocked(caught.Id, false) && StoryEngine.SellGuideMode(s.Journal, content) == 1,
            "Player unlock enables guide mode 1");
        R(s.Sell([caught.Id], out _).Ok && StoryEngine.SellGuideMode(s.Journal, content) == 0 &&
            s.Journal.Story.SiteProgress["lake"].SoldFishCount == 1 &&
            !StoryEngine.ChapterCompleted(s.Journal, StoryCatalog.Ch1Id),
            "Sale completes first-sell objective (guide mode 0) without other objectives");
        Console.WriteLine("PASS SellGuideMode matrix 2/1/0 and manual unlock before first sale");
    }

    static ContentSnapshot BuildReedMarsh(DirectoryInfo root, out PackScan scan)
    {
        var packRoot = root.CreateSubdirectory("fixture-pack");
        var dir = packRoot.CreateSubdirectory("test.fixture");
        foreach (var rel in new[] { "assets/site.png", "assets/fish.png" })
        {
            string path = Path.Combine(dir.FullName, rel.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.Copy(Path.Combine(AppContext.BaseDirectory, "sample.png"), path);
        }
        File.WriteAllText(Path.Combine(dir.FullName, "pack.json"), """
            {
              "apiVersion": "1.1", "id": "test.fixture", "version": "1.0.0",
              "name": { "zh-Hans": "湿地夹具" },
              "sites": [{
                "id": "reed_marsh", "name": { "zh-Hans": "芦苇湿地" }, "image": "assets/site.png",
                "leftYellow": 18, "pullFactor": 1.0, "unlockLevel": 1,
                "requiresChapter": "vol1.ch1", "showTide": false
              }],
              "fish": [{
                "id": "marsh_loach", "name": { "zh-Hans": "湿地泥鳅" }, "image": "assets/fish.png",
                "sites": ["test.fixture:reed_marsh"], "rank": "common", "group": "marsh",
                "weight": 1, "grams": [100, 800], "energy": 50, "reactionSeconds": 2,
                "bandFactor": 1, "pullSpeed": 5, "baseWaitSeconds": 8,
                "baitRates": { "core:bread": 1.0 },
                "behavior": "legacy", "period": 2, "amplitude": 0.25, "wear": 1, "star": 2,
                "priceBase": 12, "xpBase": 6
              }]
            }
            """);
        scan = PackLoader.Scan(packRoot.FullName);
        R(scan.Issues.Count == 0, "Reed marsh fixture pack valid: " +
            string.Join(";", scan.Issues.Select(i => i.Path + ":" + i.Reason)));
        return new ContentSnapshot(scan);
    }

    static void ExternalFixture(DirectoryInfo root, ContentSnapshot content)
    {
        const string siteId = "test.fixture:reed_marsh";
        const string externalId = "test.fixture:marsh_loach";
        var custom = BuildReedMarsh(root, out var scan);
        R(custom.SiteAt(siteId) is { UnlockLevel: 1, RequiresChapter: StoryCatalog.Ch1Id } &&
            custom.At(siteId).Select(f => f.SaveId).SequenceEqual([externalId]),
            "Reed marsh site registered with chapter requirement");
        StoryCatalog.Validate(null, custom.SiteIds);
        var customChapter = FakeChapter("vol_fixture.ch1", siteId, [StoryCatalog.Ch1Id],
            [new("vol_fixture.species_2", StoryObjectiveKind.SpeciesAtSite, siteId, 2, false, "湿地 2 种")]);
        StoryCatalog.Validate([.. StoryCatalog.Chapters, customChapter], custom.SiteIds);
        void Throws(Action action, string message)
        {
            try { action(); }
            catch (InvalidDataException) { return; }
            throw new Exception(message);
        }
        Throws(() => StoryCatalog.Validate(new[]
        {
            FakeChapter("vol_fixture.a", siteId, ["vol_fixture.b"]),
            FakeChapter("vol_fixture.b", siteId, ["vol_fixture.a"])
        }, custom.SiteIds), "Custom chapter cycle rejected");

        var fresh = new Journal();
        R(!StoryEngine.ChapterUnlocked(fresh, customChapter, custom), "Custom chapter prereq honored");
        fresh.Story.CompletedChapters.Add(StoryCatalog.Ch1Id);
        R(StoryEngine.ChapterUnlocked(fresh, customChapter, custom), "Custom chapter unlocked after chapter 1");

        var unlock = new Journal { Coins = 33 };
        R(!JournalRules.SyncUnlocks(unlock, false, custom) && !unlock.UnlockedSites.Contains(siteId) &&
            !JournalRules.IsSiteUnlocked(unlock, siteId, false, custom), "Reed marsh locked before chapter 1");
        unlock.Story.CompletedChapters.Add(StoryCatalog.Ch1Id);
        R(JournalRules.SyncUnlocks(unlock, false, custom) && unlock.UnlockedSites.Contains(siteId) &&
            JournalRules.IsSiteUnlocked(unlock, siteId, false, custom),
            "Lv1 plus chapter 1 unlocks reed marsh simply");
        R(!unlock.UnlockedSites.Contains("creek") && !unlock.UnlockedSites.Contains("coast") &&
            unlock.Coins == 33 && unlock.Transactions.Count == 0,
            "Reed marsh unlock does not unlock coast or charge fee");

        var stamp = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.FromHours(8));
        var progressJournal = new Journal();
        var lake = new SiteProgress
        {
            ManualCatches = 1,
            ManualRareCatches = 2,
            HighTideCatches = 3,
            LowTideCatches = 4,
            SoldFishCount = 5
        };
        lake.CaughtSpecies.Add("00");
        progressJournal.Story.SiteProgress["lake"] = lake;
        var sharedTarget = Fish(content, "01");
        StoryEngine.RecordCatch(progressJournal, sharedTarget, 300, false, stamp, siteId, true, true, true, null);
        var externalTarget = custom.Fish.First(f => f.SaveId == externalId);
        StoryEngine.RecordCatch(progressJournal, externalTarget, 400, false, stamp, siteId, false, true, true, null);
        R(progressJournal.Story.SiteProgress.TryGetValue(siteId, out var reed) &&
            reed.CaughtSpecies.SetEquals(["01", externalId]) && reed.ManualCatches == 1 &&
            reed.ManualRareCatches == 0 && reed.HighTideCatches == 0 &&
            reed.LowTideCatches == 0 && reed.SoldFishCount == 0,
            "Reed marsh catches stored under stable external site id with shared fish");
        R(lake.CaughtSpecies.SequenceEqual(["00"]) && lake.ManualCatches == 1 &&
            lake.ManualRareCatches == 2 && lake.HighTideCatches == 3 &&
            lake.LowTideCatches == 4 && lake.SoldFishCount == 5,
            "Lake progress unchanged by reed marsh catches");
        StoryEngine.Evaluate(progressJournal, custom, stamp);
        R(progressJournal.Story.CompletedChapters.Count == 0 &&
            progressJournal.Story.Collectibles.Count == 0 &&
            StoryEngine.ObjectiveProgress(progressJournal, StoryCatalog.Chapter(StoryCatalog.Ch1Id).Objectives[1]) == 1,
            "Reed marsh catches add no lake chapter progress or vol1 collectible");
        StoryEngine.RecordSale(progressJournal, new[]
        {
            new FishInstance(Guid.NewGuid(), externalId, 400, stamp, false, FishOrigin.Manual,
                FishLocation.FishBag, false, 12, siteId)
        });
        R(reed.SoldFishCount == 1, "Reed marsh sale recorded at its own site");

        // Story progress, claimed titles and external site progress survive content reload/reorder/removal.
        var keep = new Journal();
        keep.Story.CompletedChapters.Add(StoryCatalog.Ch1Id);
        keep.Story.CompletedChapters.Add(StoryCatalog.Ch2Id);
        keep.Story.CompletedChapters.Add(StoryCatalog.Ch3Id);
        keep.Story.CompletedChapters.Add(StoryCatalog.EpilogueEvent);
        keep.Story.ClaimedRewards.Add("reward:vol1.ch3.complete");
        keep.Story.ClaimedRewards.Add("reward:vol1.epilogue.complete");
        keep.Story.Collectibles.Add("title:lighthouse_recorder");
        keep.Story.Collectibles.Add(StoryCatalog.TitleMessenger);
        var keepReed = new SiteProgress();
        keepReed.CaughtSpecies.Add("01");
        keepReed.CaughtSpecies.Add(externalId);
        keepReed.ManualCatches = 2;
        keep.Story.SiteProgress[siteId] = keepReed;
        StoryEngine.Evaluate(keep, custom, stamp);
        StoryEngine.Evaluate(keep, content, stamp);
        var reordered = new ContentSnapshot(scan);
        StoryEngine.Evaluate(keep, reordered, stamp);
        JournalRules.SyncUnlocks(keep, false, content);
        R(keep.Story.CompletedChapters.Contains(StoryCatalog.Ch3Id) &&
            keep.Story.CompletedChapters.Contains(StoryCatalog.EpilogueEvent) &&
            keep.Story.ClaimedRewards.Contains("reward:vol1.ch3.complete") &&
            keep.Story.ClaimedRewards.Contains("reward:vol1.epilogue.complete") &&
            keep.Story.Collectibles.Contains("title:lighthouse_recorder") &&
            keep.Story.Collectibles.Contains(StoryCatalog.TitleMessenger) &&
            keep.Story.SiteProgress[siteId].CaughtSpecies.Contains(externalId) &&
            keep.Story.SiteProgress[siteId].ManualCatches == 2,
            "Story progress, claimed titles and external progress survive different content snapshots");

        Fresh(root, "fixture-reload", out _);
        ModStorage.Save(keep);
        var reopened = ModStorage.Open(content);
        R(!reopened.ReadOnly && reopened.Journal.Story.CompletedChapters.Contains(StoryCatalog.EpilogueEvent) &&
            reopened.Journal.Story.ClaimedRewards.Contains("reward:vol1.epilogue.complete") &&
            reopened.Journal.Story.Collectibles.Contains(StoryCatalog.TitleMessenger) &&
            reopened.Journal.Story.SiteProgress[siteId].CaughtSpecies.Contains("01"),
            "Story progress and titles persist after save/reload");
        Console.WriteLine("PASS external reed_marsh fixture validation, unlock, isolated progress and reload stability");
    }

    static byte[] Rev2Bytes(Guid saveId, int? device, DateTimeOffset stamp)
    {
        var old = new
        {
            Version = 2,
            Revision = 2,
            SaveId = saveId,
            Sequence = 4,
            UpdatedAt = stamp,
            Inventory = Array.Empty<object>(),
            Codex = Array.Empty<object>(),
            Coins = 0L,
            Experience = 0L,
            UnlockedSites = new[] { "lake" },
            Rods = new[] { new RodState(ContentSnapshot.Bamboo, 60) },
            AutoDeviceDurability = device,
            BaitUses = new Dictionary<string, int> { [ContentSnapshot.Bread] = 30 },
            Pity = new PityState(),
            ActiveRound = (RoundStage)null,
            Transactions = Array.Empty<TransactionRecord>()
        };
        return JsonSerializer.SerializeToUtf8Bytes(old,
            new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } });
    }

    static void Migration(DirectoryInfo root, ContentSnapshot content)
    {
        var stamp = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.FromHours(8));
        var file = Fresh(root, "story-migrate-null", out var folder);
        var saveId = Guid.NewGuid();
        var original = Rev2Bytes(saveId, null, stamp);
        File.WriteAllBytes(file, original);
        var opened = ModStorage.Open(content);
        R(!opened.ReadOnly && opened.Journal.Revision == Journal.CurrentRevision &&
            opened.Journal.Story is { CompletedChapters.Count: 0, SeenEvents.Count: 0, ClaimedRewards.Count: 0,
                Collectibles.Count: 0, SiteProgress.Count: 0, PendingNotices.Count: 0 } &&
            opened.Journal.AutoDeviceDurability == null && opened.HasRev2Backup &&
            File.ReadAllBytes(ModStorage.Rev2BackupPath(folder)).SequenceEqual(original),
            "Rev2 migration initializes empty story without device");
        var s = new SettlementService(() => content, () => false);
        R(s.Journal.AutoDeviceDurability == null && s.Journal.Story.CompletedChapters.Count == 0 &&
            s.Journal.Story.ClaimedRewards.Count == 0 && s.NextStoryEvent() == StoryCatalog.PrologueEvent,
            "Service after migration does not guess progress or grant device");
        var target = Fish(content, "01");
        var fish = s.Commit(Guid.NewGuid(), target, new Scripted(), FishOrigin.Manual, target.Min, "lake", null, false);
        R(fish != null && s.Journal.Story.SiteProgress["lake"].CaughtSpecies.Contains("01") &&
            s.Journal.Story.PendingNotices.Select(n => n.Id)
                .SequenceEqual([StoryCatalog.PrologueEvent, "vol1.ch1.intro"]) &&
            s.Journal.AutoDeviceDurability == null && s.Journal.Story.ClaimedRewards.Count == 0,
            "First Evaluate after migration advances story normally");

        file = Fresh(root, "story-migrate-device", out folder);
        original = Rev2Bytes(Guid.NewGuid(), 120, stamp);
        File.WriteAllBytes(file, original);
        opened = ModStorage.Open(content);
        R(!opened.ReadOnly && opened.Journal.Revision == Journal.CurrentRevision &&
            opened.Journal.AutoDeviceDurability == 120 && opened.Journal.Story.CompletedChapters.Count == 0 &&
            opened.Journal.Story.ClaimedRewards.Count == 0 && opened.Journal.Story.Collectibles.Count == 0,
            "Rev2 device retained without inferred story");
        StoryEngine.Evaluate(opened.Journal, content, stamp);
        R(opened.Journal.AutoDeviceDurability == 120 && opened.Journal.Story.CompletedChapters.Count == 0 &&
            opened.Journal.Story.ClaimedRewards.Count == 0 && opened.Journal.Story.Collectibles.Count == 0,
            "Migration Evaluate does not grant extra device or chapters");
        Console.WriteLine("PASS Rev2->Rev3 empty story, device preservation and normal first Evaluate");
    }

    static void ForcedPityAndSession(DirectoryInfo root, ContentSnapshot content)
    {
        var nectar = new Waters("lake", ContentSnapshot.Nectar, 2, true, false) { Hour = 6 };
        var nectarPool = BaitResolver.Resolve(content, nectar);
        R(nectarPool.Matches.Any(m => m.Fish.Rank == 5), "Nectar lake pool has boss");
        var round = new FishingRound();
        R(!round.ForcedPity, "ForcedPity defaults false");
        round.Cast(content, nectar, content.Rods[0], nectarPool, new Random(123), false, Landing.Any,
            new PityState(Boss: 300), true);
        R(round.ForcedPity && round.Target.Rank == 5, "Boss pity flags forced pity");
        var legendary = new FishingRound();
        legendary.Cast(content, nectar, content.Rods[0], nectarPool, new Random(123), false, Landing.Any,
            new PityState(Legendary: 100), true);
        R(legendary.ForcedPity, "Legendary pity flags forced pity");
        var epic = new FishingRound();
        epic.Cast(content, nectar, content.Rods[0], nectarPool, new Random(123), false, Landing.Any,
            new PityState(Epic: 30), true);
        R(epic.ForcedPity, "Epic pity flags forced pity");
        var auto = new FishingRound();
        auto.Cast(content, nectar, content.Rods[0], nectarPool, new Random(123), false, Landing.Any,
            new PityState(Boss: 300), false);
        R(!auto.ForcedPity, "Automatic cast never flags ForcedPity");
        var normal = new FishingRound();
        normal.Cast(content, nectar, content.Rods[0], nectarPool, new Random(123), false, Landing.Any,
            null, true);
        R(!normal.ForcedPity, "Null pity does not flag ForcedPity");
        var corn = new Waters("lake", ContentSnapshot.Corn, 2, true, false) { Hour = 6 };
        var cornPool = BaitResolver.Resolve(content, corn);
        var noBoss = new FishingRound();
        noBoss.Cast(content, corn, content.Rods[0], cornPool, new Random(123), false, Landing.Any,
            new PityState(Boss: 300), true);
        R(!noBoss.ForcedPity && cornPool.Matches.All(m => m.Fish.Rank < 5), "Missing boss candidate is not forced pity");

        Fresh(root, "session-story", out var folder);
        File.WriteAllText(Path.Combine(folder, "journal.v2r2.backup.json"), "{}");
        var store = new ContentStore();
        var pet = new PetStatus(new object(), "");
        var session = new FishingSession(store, () => pet, new Scripted(), () => 0, () => false);
        R(session.HasRev2Backup && session.RecoveryAvailable, "Session exposes Rev2 backup flag");
        R(session.NextStoryEvent() == StoryCatalog.PrologueEvent, "Session NextStoryEvent fallback");
        int changes = 0;
        session.Changed += () => changes++;
        R(!session.MarkStoryEventSeen("totally.unknown.event", false) &&
            !session.Journal.Story.SeenEvents.Contains("totally.unknown.event") && changes == 0,
            "Unknown story event id rejected");
        R(session.MarkStoryEventSeen(StoryCatalog.PrologueEvent, true), "Session marks event seen");
        R(changes == 1 && session.Journal.Story.SeenEvents.Contains(StoryCatalog.PrologueEvent) &&
            session.NextStoryEvent() == "vol1.ch1.intro", "Session MarkStoryEventSeen updates story and notifies");
        Console.WriteLine("PASS forced pity flag and session story bridge / Rev2 backup exposure");
    }

    public static void Run(ContentSnapshot content)
    {
        var previous = ExtensionValue.Current;
        var root = Directory.CreateTempSubdirectory("fisher-story-");
        try
        {
            CatalogAndSetting(content);
            UnlockGates(content);
            ChapterOne(root, content);
            ChapterTwo(root, content);
            ChapterThree(root, content);
            Epilogue(content);
            DiscoveriesAndPostcards(content);
            Endgame(content);
            Keepsakes(root, content);
            SellGuide(root, content);
            ExternalFixture(root, content);
            Migration(root, content);
            ForcedPityAndSession(root, content);
        }
        finally
        {
            ExtensionValue.Current = previous;
            root.Delete(true);
        }
    }
}
