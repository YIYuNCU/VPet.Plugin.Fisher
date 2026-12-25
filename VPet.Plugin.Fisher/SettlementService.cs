using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace VPet.Plugin.Fisher;

internal sealed record TradeResult(bool Ok, long Amount = 0, string Error = "");

internal sealed partial class SettlementService
{
    readonly Func<ContentSnapshot> content;
    readonly Func<bool> fixture;
    readonly Func<string> hostSaveKey;
    readonly Func<double> hostMoney;
    readonly Action<double> addHostMoney;
    readonly Func<HostProgress> hostProgress;
    public Journal Journal { get; private set; } = new();
    public bool Error { get; private set; }
    public bool ReadOnly { get; private set; }
    public string Issue { get; private set; } = "";
    public MigrationReport Migration { get; private set; }
    public bool HasRollingBackup { get; private set; }
    public bool HasV1Backup { get; private set; }
    public bool HasRevisionBackup { get; private set; }
    public bool HasRev2Backup { get; private set; }
    public bool HasRev3Backup { get; private set; }
    public bool HasRev4Backup { get; private set; }
    public bool LastRecord { get; private set; }
    public int LastXp { get; private set; }
    public bool RecoveryAvailable => HasRollingBackup || HasV1Backup || HasRevisionBackup || HasRev2Backup || HasRev3Backup || HasRev4Backup;
    public bool Full => Journal.Full;
    public bool Fixture => fixture?.Invoke() ?? false;
    public bool HostLinkBlocked => Journal?.Orders?.HostLinkBlocked == true ||
        (Journal?.Orders?.ExchangeState is HostPayoutState.Pending or HostPayoutState.Requesting);
    public bool HostAdapterAvailable => hostSaveKey != null && hostMoney != null && addHostMoney != null;
    public HostProgress CurrentHostProgress()
    {
        try { return hostProgress?.Invoke() ?? HostProgress.Default; }
        catch { return HostProgress.Default; }
    }
    public long HostExchangeDailyCapCoins()
    {
        var progress = CurrentHostProgress();
        return OrderEngine.HostExchangeDailyCapCoins(progress.Level, progress.LevelMax);
    }
    public long HostExchangeRateCentsPerCoin()
    {
        var progress = CurrentHostProgress();
        return OrderEngine.HostExchangeHostCentsPerCoin(progress.Level, progress.LevelMax);
    }
    public bool SiteStoryCompleted(string siteId) => JournalRules.SiteStoryCompleted(Journal, siteId);

    public SettlementService(Func<ContentSnapshot> content = null, Func<bool> fixture = null,
        Func<string> hostSaveKey = null, Func<double> hostMoney = null, Action<double> addHostMoney = null,
        Func<HostProgress> hostProgress = null)
    {
        this.content = content;
        this.fixture = fixture;
        this.hostSaveKey = hostSaveKey;
        this.hostMoney = hostMoney;
        this.addHostMoney = addHostMoney;
        this.hostProgress = hostProgress;
        Reload();
    }

    static bool StorageError(Exception e) =>
        e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException;

    void Apply(JournalOpen opened)
    {
        HasRollingBackup = opened.HasRollingBackup;
        HasV1Backup = opened.HasV1Backup;
        HasRevisionBackup = opened.HasRevisionBackup;
        HasRev2Backup = opened.HasRev2Backup;
        HasRev3Backup = opened.HasRev3Backup;
        HasRev4Backup = opened.HasRev4Backup;
        if (opened.ReadOnly)
        {
            ReadOnly = true;
            Error = true;
            Issue = opened.Reason;
            Migration = null;
            return;
        }
        Journal = opened.Journal;
        Migration = opened.Report;
        ReadOnly = false;
        Error = false;
        Issue = "";
    }

    void EnsureFixture()
    {
        if (ReadOnly || !Fixture || Journal.AutoDeviceDurability != null) return;
        try
        {
            var updated = ModStorage.Update(j =>
            {
                j.AutoDeviceDurability ??= ContentSnapshot.AutoDeviceMax;
                JournalRules.SyncUnlocks(j, true, content?.Invoke());
                return true;
            }, content?.Invoke(), Journal.SaveId);
            Journal = updated.Journal;
            Error = false;
        }
        catch (JournalReadOnlyException e)
        {
            ReadOnly = true; Error = true; Issue = e.Message;
        }
        catch (Exception e) when (StorageError(e))
        {
            Error = true;
        }
    }

    public bool Reload()
    {
        try
        {
            Apply(ModStorage.Open(content?.Invoke()));
            if (!ReadOnly) EnsureFixture();
            return !ReadOnly;
        }
        catch (Exception e) when (StorageError(e))
        {
            ReadOnly = true;
            Error = true;
            Issue = JournalMessages.ValidationFailed;
            return false;
        }
    }

    public string NextStoryEvent() => StoryEngine.NextEvent(Journal);

    public bool MarkEventSeen(string eventId, bool skipped)
    {
        if (string.IsNullOrWhiteSpace(eventId) || ReadOnly) return false;
        bool pending = Journal?.Story?.PendingNotices?.Any(n => n != null && n.Id == eventId) == true;
        if (!pending && Journal?.Story?.SeenEvents?.Contains(eventId) == true) return true;
        bool current = NextStoryEvent() == eventId;
        if (!pending && !current) return false;
        return Change(j =>
        {
            if (string.IsNullOrWhiteSpace(eventId)) return false;
            j.Story ??= new();
            j.Story.SeenEvents ??= [];
            j.Story.PendingNotices ??= [];
            j.Story.SeenEvents.Add(eventId);
            j.Story.PendingNotices.RemoveAll(n => n != null && n.Id == eventId);
            StoryEngine.Evaluate(j, content?.Invoke(), DateTimeOffset.Now);
            JournalRules.SyncUnlocks(j, Fixture, content?.Invoke());
            return true;
        }, false);
    }

    T Change<T>(Func<Journal, T> change, T failure, Action<string> rejected = null, long? expectedSequence = null)
    {
        if (ReadOnly) { Error = true; return failure; }
        try
        {
            var updated = ModStorage.Update(change, content?.Invoke(), Journal.SaveId, expectedSequence);
            Journal = updated.Journal;
            Error = false;
            return updated.Result;
        }
        catch (TradeRejectedException e)
        {
            Error = false;
            rejected?.Invoke(e.Message);
            return failure;
        }
        catch (JournalReadOnlyException e)
        {
            ReadOnly = true; Error = true; Issue = e.Message;
            return failure;
        }
        catch (JournalFullException e)
        {
            Error = false;
            rejected?.Invoke(e.Message);
            return failure;
        }
        catch (Exception e) when (StorageError(e))
        {
            Error = true;
            return failure;
        }
    }

    static void AddTransaction(Journal journal, string kind, string roundId, long coins, long experience, string speciesId)
    {
        journal.Transactions.Add(new TransactionRecord(Guid.NewGuid(), kind, roundId ?? "", coins, experience,
            speciesId ?? "", DateTimeOffset.Now));
        if (journal.Transactions.Count > 200)
            journal.Transactions.RemoveRange(0, journal.Transactions.Count - 200);
    }

    static int EnsureRod(Journal journal, ContentSnapshot data, string rodId)
    {
        int index = journal.Rods.FindIndex(r => r.Id == rodId);
        if (index >= 0) return index;
        var def = data?.Rods.FirstOrDefault(r => r.Id == rodId);
        if (def != null && !def.Builtin)
        {
            journal.Rods.Add(new RodState(def.Id, def.MaxDurability));
            return journal.Rods.Count - 1;
        }
        return -1;
    }

    static void SetRod(Journal journal, int index, int durability) =>
        journal.Rods[index] = journal.Rods[index] with { Durability = Math.Max(0, durability) };

    static int EnsureBait(Journal journal, ContentSnapshot data, string baitId)
    {
        if (string.IsNullOrEmpty(baitId)) return 0;
        if (journal.BaitUses.TryGetValue(baitId, out var uses)) return uses;
        var def = data?.Baits.FirstOrDefault(b => b.Id == baitId);
        if (def != null && !def.Builtin)
        {
            journal.BaitUses[baitId] = def.UsesPerPortion;
            return def.UsesPerPortion;
        }
        return 0;
    }

    static PityState AdvancePity(PityState pity, FishDef target, bool bossEligible)
    {
        pity ??= new();
        if (target.Rank == 5)
            return new PityState();
        int rare = target.Rank >= 2 ? 0 : Math.Min(1_000_000, pity.Rare + 1);
        int epic = target.Rank >= 3 ? 0 : Math.Min(1_000_000, pity.Epic + 1);
        int legendary = target.Rank >= 4 ? 0 : Math.Min(1_000_000, pity.Legendary + 1);
        int boss = bossEligible ? Math.Min(1_000_000, pity.Boss + 1) : pity.Boss;
        return new PityState(rare, epic, legendary, boss);
    }

    // The round ID is also the persisted catch ID. Only publish after atomic replacement succeeds.
    public FishInstance Commit(Guid round, FishDef target, Random rng, FishOrigin origin, int? grams = null,
        string siteId = null, bool? highTide = null, bool forcedPity = false, FishingMode mode = FishingMode.Story)
    {
        LastRecord = false;
        LastXp = 0;
        var already = Journal?.Inventory?.FirstOrDefault(c => c.Id == round);
        if (already != null) return already;
        FishInstance committed = null;
        bool record = false;
        var profile = FishingModeProfile.For(mode);
        bool sandbox = mode == FishingMode.Custom;
        bool siteStoryComplete = !sandbox && SiteStoryCompleted(siteId);
        bool storyCleared = !sandbox && mode == FishingMode.Story && siteStoryComplete;
        decimal coinModeMultiplier = EconomyBalanceRules.ManualCoinMultiplier(profile, mode, storyCleared);
        double xpModeMultiplier = EconomyBalanceRules.ManualXpMultiplier(profile, mode, storyCleared);
        int xpEarned = 0;
        Change(j =>
        {
            var existing = j.Inventory.FirstOrDefault(c => c.Id == round);
            if (existing != null) { committed = existing; return true; }
            var prior = j.Entry(target.SaveId);
            int caughtGrams = grams.HasValue
                ? Math.Clamp(grams.Value, target.Min, target.Max)
                : FishDifficulty.RollGrams(target, rng, profile.WeightBeta(siteStoryComplete));
            bool shiny = rng.Next(200) == 0;
            bool first = !sandbox && (prior == null || prior.Count == 0);
            record = !sandbox && (first || caughtGrams > prior.MaxGrams);
            var caughtAt = DateTimeOffset.Now;
            var storedOrigin = sandbox ? FishOrigin.Custom : origin;
            var data = content?.Invoke();
            bool catchUp = !sandbox && mode != FishingMode.Custom && JournalRules.NeedsCatchUpXp(j, siteId, data);
            double catchUpMultiplier = catchUp ? EconomyBalanceRules.CatchUpXpMultiplier : 1.0;
            decimal endgameMultiplier = JournalRules.EndgameCoinMultiplier(j, data);
            long price = Economy.Price(target, caughtGrams, shiny, storedOrigin, coinModeMultiplier, endgameMultiplier);
            var fish = new FishInstance(round, target.SaveId, caughtGrams, caughtAt, shiny, storedOrigin,
                FishLocation.FishBag, false, price, siteId ?? "");
            fish = fish with { Locked = JournalRules.DefaultLocked(target.Rank, fish, first, record) };
            if (j.Full) throw new JournalFullException();
            j.Inventory.Add(fish);
            if (!sandbox)
            {
                StoryEngine.RecordCatch(j, target, caughtGrams, shiny, caughtAt, siteId ?? "",
                    origin == FishOrigin.Manual, first, record, highTide);
                if (origin == FishOrigin.Manual && !string.IsNullOrWhiteSpace(siteId) &&
                    target.Rank < 5 && !forcedPity)
                    StoryEngine.TryClaimKeepsake(j, siteId, rng, caughtAt);
                StoryEngine.Evaluate(j, data, caughtAt);
                JournalRules.SyncUnlocks(j, Fixture, data);
                if (mode == FishingMode.Nightmare && j.ActiveRound?.BaitId == ContentSnapshot.BareHook)
                {
                    long bareHookBonus = StoryEngine.GrantBareHookCatch(j, target, caughtAt);
                    if (bareHookBonus > 0) AddTransaction(j, "barehook_reward", round.ToString(), bareHookBonus, 0, target.SaveId);
                }
            }
            int desiredXp = origin == FishOrigin.Manual
                ? (int)Math.Round(target.XpBase * xpModeMultiplier * catchUpMultiplier, MidpointRounding.AwayFromZero)
                : origin == FishOrigin.Automatic
                    ? (int)Math.Round(target.XpBase * AutoFishingRules.XpShare * catchUpMultiplier, MidpointRounding.AwayFromZero)
                    : target.XpBase;
            xpEarned = JournalRules.GrantExperience(j, desiredXp, data);
            if (j.ActiveRound?.RoundId == round) j.ActiveRound = null;
            AddTransaction(j, sandbox ? "catch_custom" : "catch", round.ToString(), 0, xpEarned, target.SaveId);
            committed = fish;
            return true;
        }, false);
        if (committed == null) return null;
        LastRecord = record;
        LastXp = xpEarned;
        return Journal.Inventory.FirstOrDefault(c => c.Id == round) ?? committed;
    }

    public bool BeginManualRound(Guid roundId, string rodId, string baitId, bool bossEligible, FishingMode mode = FishingMode.Story)
    {
        string roundKey = roundId.ToString();
        if (Journal?.ActiveRound?.RoundId == roundId ||
            Journal?.Transactions.Any(t => t.Kind == "cast" && t.RoundId == roundKey) == true)
            return true;
        return Change(j =>
        {
            if (j.ActiveRound?.RoundId == roundId) return true;
            string roundKey = roundId.ToString();
            if (j.Transactions.Any(t => t.Kind == "cast" && t.RoundId == roundKey)) return true;
            if (baitId == ContentSnapshot.BareHook && mode != FishingMode.Nightmare)
                throw new TradeRejectedException("当前模式不可使用空竿直钩");
            var data = content?.Invoke();
            int rod = EnsureRod(j, data, rodId);
            if (rod < 0 || j.Rods[rod].Durability <= 0) throw new TradeRejectedException("钓竿耐久不足");
            bool infiniteBait = baitId == ContentSnapshot.BareHook ||
                data?.Baits.FirstOrDefault(b => b.Id == baitId)?.Infinite == true;
            if (!infiniteBait)
            {
                int uses = EnsureBait(j, data, baitId);
                if (uses <= 0) throw new TradeRejectedException("鱼饵不足");
                j.BaitUses[baitId] = uses - 1;
            }
            SetRod(j, rod, j.Rods[rod].Durability - 1);
            j.ActiveRound = new RoundStage(roundId, rodId, baitId, 1, false, false, bossEligible, DateTimeOffset.Now);
            AddTransaction(j, "cast", roundId.ToString(), 0, 0, "");
            return true;
        }, false);
    }

    public bool OnManualBite(Guid roundId, FishDef target, string siteId = null, FishingMode mode = FishingMode.Story,
        int? grams = null)
    {
        if (Journal?.ActiveRound == null || Journal.ActiveRound.RoundId != roundId || Journal.ActiveRound.PityApplied)
            return true;
        return Change(j =>
        {
            if (j.ActiveRound == null || j.ActiveRound.RoundId != roundId || j.ActiveRound.PityApplied) return true;
            var data = content?.Invoke();
            int rod = EnsureRod(j, data, j.ActiveRound.RodId);
            if (rod >= 0)
            {
                int extra = Math.Max(0, target.Wear - 1);
                var rodDef = data?.Rods.FirstOrDefault(r => r.Id == j.ActiveRound.RodId);
                string site = siteId ?? target.Sites.FirstOrDefault() ?? "";
                int stress = RodStress.ExtraWear(rodDef, target, grams ?? (target.Min + target.Max) / 2,
                    data?.SiteAt(site));
                SetRod(j, rod, j.Rods[rod].Durability - extra - stress);
            }
            j.ActiveRound = j.ActiveRound with
            {
                WearApplied = Math.Max(j.ActiveRound.WearApplied, target.Wear),
                PityApplied = true
            };
            j.Pity = AdvancePity(j.Pity, target, j.ActiveRound.BossEligible);
            if (mode != FishingMode.Custom && !string.IsNullOrWhiteSpace(siteId))
                StoryEngine.RecordEncounter(j, siteId, target, DateTimeOffset.Now);
            return true;
        }, false);
    }

    public bool OnManualBroken(Guid roundId, FishDef target)
    {
        if (Journal?.ActiveRound == null || Journal.ActiveRound.RoundId != roundId || Journal.ActiveRound.BrokenApplied)
            return true;
        return Change(j =>
        {
            if (j.ActiveRound == null || j.ActiveRound.RoundId != roundId || j.ActiveRound.BrokenApplied) return true;
            int rod = EnsureRod(j, content?.Invoke(), j.ActiveRound.RodId);
            if (rod >= 0)
            {
                int total = Math.Min(3, target.Wear + 1);
                int extra = Math.Max(0, total - j.ActiveRound.WearApplied);
                SetRod(j, rod, j.Rods[rod].Durability - extra);
            }
            j.ActiveRound = j.ActiveRound with { BrokenApplied = true };
            return true;
        }, false);
    }

    public void ClearActiveRound()
    {
        if (ReadOnly || Journal.ActiveRound == null) return;
        Change(j => { j.ActiveRound = null; return true; }, false);
    }

    public bool CompleteAuto(Guid round, FishDef target, string rodId, string baitId, Random rng, bool success,
        out FishInstance fish, int? grams = null, string siteId = null, bool highTide = false,
        FishingMode mode = FishingMode.Story)
    {
        FishInstance caught = null;
        bool duplicate = false;
        string roundKey = round.ToString();
        if (Journal?.Transactions.Any(t => (t.Kind is "auto_catch" or "auto_miss") && t.RoundId == roundKey) == true)
        {
            fish = Journal.Inventory.FirstOrDefault(c => c.Id == round);
            return true;
        }
        bool committed = Change(j =>
        {
            if (j.Transactions.Any(t => (t.Kind is "auto_catch" or "auto_miss") && t.RoundId == roundKey))
            {
                duplicate = true;
                caught = j.Inventory.FirstOrDefault(c => c.Id == round);
                return true;
            }
            if (baitId == ContentSnapshot.BareHook && mode != FishingMode.Nightmare)
                throw new TradeRejectedException("当前模式不可使用空竿直钩");
            var data = content?.Invoke();
            int rod = EnsureRod(j, data, rodId);
            if (rod < 0 || j.Rods[rod].Durability <= 0) throw new TradeRejectedException("钓竿耐久不足");
            bool infiniteBait = baitId == ContentSnapshot.BareHook ||
                data?.Baits.FirstOrDefault(b => b.Id == baitId)?.Infinite == true;
            if (!infiniteBait)
            {
                int uses = EnsureBait(j, data, baitId);
                if (uses <= 0) throw new TradeRejectedException("鱼饵不足");
                j.BaitUses[baitId] = uses - 1;
            }
            if (j.AutoDeviceDurability is null) throw new TradeRejectedException("没有自动钓鱼装置");
            if (j.AutoDeviceDurability <= 0) throw new TradeRejectedException("自动钓鱼装置耐久耗尽");
            if (success && j.Full) throw new JournalFullException();
            SetRod(j, rod, j.Rods[rod].Durability - target.Wear);
            j.AutoDeviceDurability = Math.Max(0, j.AutoDeviceDurability.Value - 1);
            if (success)
            {
                bool sandbox = mode == FishingMode.Custom;
                var prior = j.Entry(target.SaveId);
                int caughtGrams = grams.HasValue
                    ? Math.Clamp(grams.Value, target.Min, target.Max)
                    : FishDifficulty.RollGrams(target, rng);
                bool shiny = rng.Next(200) == 0;
                bool first = !sandbox && (prior == null || prior.Count == 0);
                bool record = !sandbox && (first || caughtGrams > prior.MaxGrams);
                var caughtAt = DateTimeOffset.Now;
                var origin = sandbox ? FishOrigin.Custom : FishOrigin.Automatic;
                bool catchUp = !sandbox && mode != FishingMode.Custom && JournalRules.NeedsCatchUpXp(j, siteId, data);
                double catchUpMultiplier = catchUp ? EconomyBalanceRules.CatchUpXpMultiplier : 1.0;
                decimal endgameMultiplier = JournalRules.EndgameCoinMultiplier(j, data);
                long price = Economy.Price(target, caughtGrams, shiny, origin, 1m, endgameMultiplier);
                var item = new FishInstance(round, target.SaveId, caughtGrams, caughtAt, shiny, origin,
                    FishLocation.FishBag, false, price, siteId ?? "");
                item = item with { Locked = JournalRules.DefaultLocked(target.Rank, item, first, record) };
                j.Inventory.Add(item);
                int stress = RodStress.ExtraWear(data?.Rods.FirstOrDefault(r => r.Id == rodId), target, caughtGrams,
                    data?.SiteAt(siteId ?? target.Sites.FirstOrDefault() ?? ""));
                if (stress > 0) SetRod(j, rod, j.Rods[rod].Durability - stress);
                if (!sandbox)
                {
                    StoryEngine.RecordCatch(j, target, caughtGrams, shiny, caughtAt, siteId ?? "",
                        false, first, record, highTide);
                    StoryEngine.Evaluate(j, data, caughtAt);
                    JournalRules.SyncUnlocks(j, Fixture, data);
                }
                int desiredXp = sandbox
                    ? target.XpBase
                    : (int)Math.Round(target.XpBase * AutoFishingRules.XpShare * catchUpMultiplier, MidpointRounding.AwayFromZero);
                int grantedXp = JournalRules.GrantExperience(j, desiredXp, data);
                AddTransaction(j, "auto_catch", roundKey, 0, grantedXp, target.SaveId);
                caught = item;
            }
            else AddTransaction(j, "auto_miss", roundKey, 0, 0, target.SaveId);
            return true;
        }, false);
        fish = caught;
        return committed && (duplicate || !success || caught != null);
    }

    public bool SetLocked(Guid id, bool locked)
    {
        if (ReadOnly) return false;
        try
        {
            Journal = ModStorage.SetLocked(id, locked, content?.Invoke(), Journal.SaveId);
            Error = false;
            return true;
        }
        catch (JournalReadOnlyException e)
        {
            ReadOnly = true; Error = true; Issue = e.Message; return false;
        }
        catch (KeyNotFoundException) { return false; }
        catch (Exception e) when (StorageError(e)) { Error = true; return false; }
    }

    public TradeResult Sell(IReadOnlyList<Guid> ids, out long total)
    {
        total = 0;
        if (ids == null || ids.Count == 0) return new(false, 0, "没有可出售的鱼");
        long amount = 0;
        string error = "";
        bool ok = Change(j =>
        {
            if (ids.Distinct().Count() != ids.Count) throw new TradeRejectedException("没有可出售的鱼");
            var selected = new List<FishInstance>();
            foreach (var id in ids)
            {
                var fish = j.Inventory.FirstOrDefault(f => f.Id == id);
                if (fish == null) throw new TradeRejectedException("没有可出售的鱼");
                if (fish.Origin == FishOrigin.Legacy) throw new TradeRejectedException("旧档鱼不能出售");
                if (fish.Origin == FishOrigin.Custom) throw new TradeRejectedException("自定义渔获不能出售，只能捐赠");
                if (fish.Locked) throw new TradeRejectedException("锁定的鱼不能出售");
                selected.Add(fish);
            }
            amount = selected.Sum(f => f.PriceAtCatch);
            if (amount < 0 || j.Coins > long.MaxValue - amount) throw new TradeRejectedException("渔币不足");
            j.Coins += amount;
            var remove = ids.ToHashSet();
            j.Inventory.RemoveAll(f => remove.Contains(f.Id));
            StoryEngine.RecordSale(j, selected);
            var data = content?.Invoke();
            StoryEngine.Evaluate(j, data, DateTimeOffset.Now);
            JournalRules.SyncUnlocks(j, Fixture, data);
            AddTransaction(j, "sell", "", amount, 0, "");
            return true;
        }, false, code => error = code);
        total = ok ? amount : 0;
        return new(ok, total, ok ? "" : (error.Length > 0 ? error : "保存失败"));
    }

    public TradeResult Donate(IReadOnlyList<Guid> ids)
    {
        if (ids == null || ids.Count == 0) return new(false, 0, "没有可捐赠的鱼");
        int donated = 0;
        string error = "";
        bool ok = Change(j =>
        {
            if (ids.Distinct().Count() != ids.Count) throw new TradeRejectedException("没有可捐赠的鱼");
            var selected = new List<FishInstance>();
            foreach (var id in ids)
            {
                var fish = j.Inventory.FirstOrDefault(f => f.Id == id);
                if (fish == null) throw new TradeRejectedException("没有可捐赠的鱼");
                if (fish.Origin != FishOrigin.Custom) throw new TradeRejectedException("只能捐赠自定义渔获");
                if (fish.Location != FishLocation.FishBag) throw new TradeRejectedException("没有可捐赠的鱼");
                if (fish.Locked) throw new TradeRejectedException("锁定的鱼不能捐赠");
                selected.Add(fish);
            }
            var remove = ids.ToHashSet();
            j.Inventory.RemoveAll(f => remove.Contains(f.Id));
            // Custom fish are sandbox catches: donation never grants coins, XP, codex or story progress.
            AddTransaction(j, "donate", "", 0, 0, selected.Count == 1 ? selected[0].SpeciesId : "");
            donated = selected.Count;
            return true;
        }, false, code => error = code);
        return new(ok, ok ? donated : 0, ok ? "" : (error.Length > 0 ? error : "保存失败"));
    }

    public TradeResult ClearLegacyFish()
    {
        string error = "";
        int removed = 0;
        bool ok = Change(j =>
        {
            removed = j.Inventory.RemoveAll(f => f != null &&
                f.Location == FishLocation.FishBag && f.Origin == FishOrigin.Legacy);
            if (removed == 0) throw new TradeRejectedException("没有可清理的旧档鱼");
            AddTransaction(j, "clear_legacy", "", 0, 0, "");
            return true;
        }, false, code => error = code);
        return new(ok, ok ? removed : 0, ok ? "" : (error.Length > 0 ? error : "保存失败"));
    }

    public bool RefreshOrders(DateTime now)
    {
        if (ReadOnly) return false;
        if (!OrderEngine.NeedsRefresh(Journal?.Orders, now)) return false;
        bool changed = false;
        Change(j => { changed = OrderEngine.Refresh(j, content?.Invoke(), Fixture, now); return changed; }, false);
        return changed;
    }

    public TradeResult AcceptOrder(string orderId, DateTime? now = null)
    {
        string error = "";
        DateTime stamp = now ?? DateTime.Now;
        bool ok = Change(j =>
        {
            var state = j.Orders;
            var order = state?.Orders?.FirstOrDefault(o => o.Id == orderId);
            if (order == null || state.Day != OrderEngine.Today(stamp) || order.Day != state.Day)
                throw new TradeRejectedException("该委托已失效");
            if (order.Submitted) throw new TradeRejectedException("该委托已经完成");
            if (order.Accepted) return true;
            order.Accepted = true;
            order.AcceptedAt = DateTimeOffset.Now;
            AddTransaction(j, "order_accept", order.Id, 0, 0, order.SpeciesId ?? "");
            return true;
        }, false, code => error = code);
        return new(ok, 0, ok ? "" : (error.Length > 0 ? error : "保存失败"));
    }

    public OrderSubmitResult SubmitOrder(string orderId, IReadOnlyList<Guid> fishIds, DateTime? now = null)
    {
        string error = "";
        OrderSubmitResult result = null;
        DateTime stamp = now ?? DateTime.Now;
        DateTimeOffset at = now.HasValue ? new DateTimeOffset(now.Value) : DateTimeOffset.Now;
        bool ok = Change(j =>
        {
            var state = j.Orders;
            var order = state?.Orders?.FirstOrDefault(o => o.Id == orderId);
            if (order == null || state.Day != OrderEngine.Today(stamp) || order.Day != state.Day)
                throw new TradeRejectedException("该委托已失效");
            if (order.Submitted) throw new TradeRejectedException("该委托已经完成");
            if (!order.Accepted) throw new TradeRejectedException("请先接取委托");
            if (fishIds == null || fishIds.Count != order.Count || fishIds.Distinct().Count() != fishIds.Count)
                throw new TradeRejectedException(string.Format("需要提交 {0} 条符合条件的鱼", order.Count));
            var data = content?.Invoke();
            var selected = new List<FishInstance>();
            foreach (var id in fishIds)
            {
                var fish = j.Inventory.FirstOrDefault(f => f.Id == id);
                if (fish == null || !OrderEngine.Eligible(order, fish, data))
                    throw new TradeRejectedException("所选鱼不符合委托条件");
                selected.Add(fish);
            }
            var remove = fishIds.ToHashSet();
            j.Inventory.RemoveAll(f => remove.Contains(f.Id));
            order.Submitted = true;
            order.SubmittedAt = at;
            state.CompletedTotal = Math.Min(1_000_000_000, state.CompletedTotal + 1);
            if (state.CompletedDay != state.Day)
            {
                state.CompletedDay = state.Day;
                state.CompletedToday = 0;
            }
            state.CompletedToday = Math.Min(1_000_000_000, state.CompletedToday + 1);
            string orderSite = order.SiteId ?? "";
            state.CompletedBySite.TryGetValue(orderSite, out int siteCompleted);
            state.CompletedBySite[orderSite] = Math.Min(1_000_000_000, siteCompleted + 1);
            decimal endgameMultiplier = JournalRules.EndgameCoinMultiplier(j, data);
            long grantedCoins = order.RewardCoins > 0
                ? (long)Math.Floor(order.RewardCoins * endgameMultiplier)
                : 0;
            if (grantedCoins > 0)
            {
                if (j.Coins > long.MaxValue - grantedCoins) j.Coins = long.MaxValue;
                else j.Coins += grantedCoins;
            }
            bool catchUp = JournalRules.NeedsCatchUpXp(j, order.SiteId, data);
            int desiredOrderXp = order.RewardXp > 0
                ? (int)Math.Round(order.RewardXp * (catchUp ? EconomyBalanceRules.CatchUpXpMultiplier : 1.0),
                    MidpointRounding.AwayFromZero)
                : 0;
            int grantedXp = JournalRules.GrantExperience(j, desiredOrderXp, data);
            if (order.RewardBaitUses > 0 && !string.IsNullOrWhiteSpace(order.RewardBaitId))
            {
                long uses = EnsureBait(j, data, order.RewardBaitId);
                j.BaitUses[order.RewardBaitId] = (int)Math.Clamp(uses + order.RewardBaitUses, 0, 1_000_000_000L);
            }
            var stamps = OrderEngine.GrantStamps(state, order);
            JournalRules.SyncUnlocks(j, Fixture, data);
            AddTransaction(j, "order_submit", order.Id, grantedCoins, grantedXp, order.SpeciesId ?? "");
            result = new OrderSubmitResult(true, "", grantedCoins, grantedXp, order.RewardBaitId,
                order.RewardBaitUses, stamps);
            return true;
        }, false, code => error = code);
        if (!ok) return new OrderSubmitResult(false, error.Length > 0 ? error : "保存失败");
        return result ?? new OrderSubmitResult(false, "保存失败");
    }

    public HostExchangeResult ExchangeHostMoney(long coins, bool hostLinkEnabled, DateTime? now = null)
    {
        const string blockedText = "宿主存档无法核对，桌宠币兑换已停用，本次渔币已退还。";
        if (ReadOnly) return new HostExchangeResult(false, "保存失败");
        if (!hostLinkEnabled) return new HostExchangeResult(false, "请先在设置中开启本体金钱联动");
        if (coins <= 0 || coins > 1_000_000_000) return new HostExchangeResult(false, "请输入大于 0 的整数渔币数量");
        DateTime stamp = now ?? DateTime.Now;
        RefreshOrders(stamp);
        var currentState = Journal?.Orders ?? new OrderState();
        HostProgress progress = CurrentHostProgress();
        long capCoins = OrderEngine.HostExchangeDailyCapCoins(progress.Level, progress.LevelMax);
        long rateCents = OrderEngine.HostExchangeHostCentsPerCoin(progress.Level, progress.LevelMax);
        if (HostLinkBlocked)
            return new HostExchangeResult(false, blockedText, 0, 0,
                Math.Max(0, currentState.ExchangedCoinsToday), capCoins, rateCents);
        if (!HostAdapterAvailable)
        {
            MarkHostBlocked();
            return new HostExchangeResult(false, blockedText, 0, 0,
                Math.Max(0, Journal?.Orders?.ExchangedCoinsToday ?? 0), capCoins, rateCents);
        }
        if (rateCents <= 0 || coins > long.MaxValue / rateCents)
            return new HostExchangeResult(false, "请输入大于 0 的整数渔币数量");
        long requestedHostCents = coins * rateCents;
        string key = "";
        try { key = hostSaveKey?.Invoke() ?? ""; } catch { key = ""; }
        if (string.IsNullOrWhiteSpace(key))
        {
            MarkHostBlocked();
            return new HostExchangeResult(false, blockedText, 0, 0,
                Math.Max(0, Journal?.Orders?.ExchangedCoinsToday ?? 0), capCoins, rateCents);
        }
        string error = "";
        bool begun = Change(j =>
        {
            var state = j.Orders;
            if (state.HostLinkBlocked || state.ExchangeState != HostPayoutState.None)
                throw new TradeRejectedException(blockedText);
            long used = Math.Max(0, state.ExchangedCoinsToday);
            long remaining = Math.Max(0, capCoins - used);
            if (coins > remaining)
                throw new TradeRejectedException("今日兑换额度已达上限");
            if (j.Coins < coins) throw new TradeRejectedException("渔币不足");
            j.Coins -= coins;
            state.ExchangedCoinsToday = used + coins;
            state.ExchangeState = HostPayoutState.Pending;
            state.ExchangeRequestId = Guid.NewGuid();
            state.ExchangeCoins = coins;
            state.ExchangeHostCents = requestedHostCents;
            state.ExchangeSaveKey = key;
            AddTransaction(j, "exchange_host_begin", state.ExchangeRequestId.ToString(), -coins, 0, "");
            return true;
        }, false, code => error = code);
        if (!begun)
            return new HostExchangeResult(false, error.Length > 0 ? error : "保存失败", 0, 0,
                Math.Max(0, Journal?.Orders?.ExchangedCoinsToday ?? 0), capCoins, rateCents);

        string keyNow = "";
        try { keyNow = hostSaveKey?.Invoke() ?? ""; } catch { keyNow = ""; }
        double before = double.NaN;
        try { before = hostMoney(); } catch { before = double.NaN; }
        if (keyNow != key || !double.IsFinite(before))
        {
            FailHostExchange(coins);
            return new HostExchangeResult(false, blockedText, 0, 0,
                Math.Max(0, Journal?.Orders?.ExchangedCoinsToday ?? 0), capCoins, rateCents);
        }
        string requestError = "";
        bool requesting = Change(j =>
        {
            var state = j.Orders;
            if (state.ExchangeState != HostPayoutState.Pending || state.ExchangeCoins != coins ||
                state.ExchangeHostCents != requestedHostCents) return false;
            state.ExchangeState = HostPayoutState.Requesting;
            AddTransaction(j, "exchange_host_request", state.ExchangeRequestId.ToString(), 0, 0, "");
            return true;
        }, false, code => requestError = code);
        if (!requesting)
        {
            FailHostExchange(coins);
            return new HostExchangeResult(false, blockedText, 0, 0,
                Math.Max(0, Journal?.Orders?.ExchangedCoinsToday ?? 0), capCoins, rateCents);
        }
        bool credited;
        try
        {
            addHostMoney(requestedHostCents / 100.0);
            credited = true;
        }
        catch { credited = false; }
        if (!credited)
        {
            FailHostExchange(coins);
            return new HostExchangeResult(false, blockedText, 0, 0,
                Math.Max(0, Journal?.Orders?.ExchangedCoinsToday ?? 0), capCoins, rateCents);
        }
        bool completed = Change(j =>
        {
            var state = j.Orders;
            state.ExchangeState = HostPayoutState.None;
            state.ExchangeRequestId = Guid.Empty;
            state.ExchangeCoins = 0;
            state.ExchangeHostCents = 0;
            state.ExchangeSaveKey = "";
            AddTransaction(j, "exchange_host_paid", Guid.NewGuid().ToString(), 0, 0, "");
            return true;
        }, false);
        if (!completed)
            return new HostExchangeResult(false, "保存失败", 0, 0,
                Math.Max(0, Journal?.Orders?.ExchangedCoinsToday ?? 0), capCoins, rateCents);
        return new HostExchangeResult(true, "", coins, requestedHostCents,
            Math.Max(0, Journal.Orders.ExchangedCoinsToday), capCoins, rateCents);
    }

    void MarkHostBlocked()
    {
        if (ReadOnly) return;
        Change(j => { j.Orders.HostLinkBlocked = true; return true; }, false);
    }

    void FailHostExchange(long coins)
    {
        if (ReadOnly) return;
        Change(j =>
        {
            var state = j.Orders;
            j.Coins = j.Coins > long.MaxValue - coins ? long.MaxValue : j.Coins + coins;
            state.ExchangedCoinsToday = Math.Max(0, state.ExchangedCoinsToday - coins);
            state.ExchangeState = HostPayoutState.None;
            state.ExchangeRequestId = Guid.Empty;
            state.ExchangeCoins = 0;
            state.ExchangeHostCents = 0;
            state.ExchangeSaveKey = "";
            state.HostLinkBlocked = true;
            AddTransaction(j, "exchange_host_refund", Guid.NewGuid().ToString(), coins, 0, "");
            return true;
        }, false);
    }

    public TradeResult BuyRod(string id)
    {
        string error = "";
        long cost = 0;
        bool ok = Change(j =>
        {
            var data = content?.Invoke();
            var def = data?.Rods.FirstOrDefault(r => r.Id == id);
            if (def == null || !def.Purchasable || def.Price <= 0) throw new TradeRejectedException("钓竿无效");
            if (j.Rods.Any(r => r.Id == id)) throw new TradeRejectedException("已拥有该钓竿");
            if (!RodCost.Unlocked(def, j, Fixture)) throw new TradeRejectedException("尚未解锁该钓竿");
            cost = RodCost.Purchase(def);
            if (j.Coins < cost) throw new TradeRejectedException("渔币不足");
            j.Coins -= cost;
            j.Rods.Add(new RodState(def.Id, def.MaxDurability));
            AddTransaction(j, "buy_rod", "", -cost, 0, "");
            return true;
        }, false, code => error = code);
        return new(ok, cost, ok ? "" : (error.Length > 0 ? error : "保存失败"));
    }

    public TradeResult BuyBait(string id)
    {
        string error = "";
        long cost = 0;
        bool ok = Change(j =>
        {
            var data = content?.Invoke();
            var def = data?.Baits.FirstOrDefault(b => b.Id == id);
            if (def == null || !def.Purchasable || def.Price <= 0) throw new TradeRejectedException("鱼饵无效");
            if (j.Coins < def.Price) throw new TradeRejectedException("渔币不足");
            cost = def.Price;
            j.Coins -= cost;
            int uses = EnsureBait(j, data, id);
            j.BaitUses[id] = uses + def.UsesPerPortion;
            AddTransaction(j, "buy_bait", "", -cost, 0, "");
            return true;
        }, false, code => error = code);
        return new(ok, cost, ok ? "" : (error.Length > 0 ? error : "保存失败"));
    }

    public TradeResult ClaimBread() => ClaimFreeBait(ContentSnapshot.Bread);

    public TradeResult ClaimFreeBait(string id)
    {
        string error = "";
        long amount = 0;
        bool ok = Change(j =>
        {
            var def = content?.Invoke()?.Baits.FirstOrDefault(b => b.Id == id);
            int uses = j.BaitUses.TryGetValue(id, out var u) ? u : 0;
            if (!(def?.FreeRefill ?? false)) throw new TradeRejectedException("鱼饵无效");
            int threshold = ContentSnapshot.FreeRefillThreshold(id);
            if (uses >= threshold) throw new TradeRejectedException(id == ContentSnapshot.Bread ? "面包屑还有剩余" : "鱼饵还有剩余");
            if (j.ActiveRound != null) throw new TradeRejectedException("正在钓鱼");
            amount = def.UsesPerPortion;
            j.BaitUses[id] = def.UsesPerPortion;
            AddTransaction(j, id == ContentSnapshot.Bread ? "claim_bread" : "claim_bait", "", 0, 0, "");
            return true;
        }, false, code => error = code);
        return new(ok, ok ? amount : 0, ok ? "" : (error.Length > 0 ? error : "保存失败"));
    }

    public TradeResult RepairRod(string id, Guid? requestId = null, long? expectedSequence = null)
    {
        string error = "";
        long cost = 0;
        bool ok = Change(j =>
        {
            var data = content?.Invoke();
            var def = data?.Rods.FirstOrDefault(r => r.Id == id);
            int index = j.Rods.FindIndex(r => r.Id == id);
            if (def == null || index < 0) throw new TradeRejectedException("钓竿无效");
            int missing = def.MaxDurability - j.Rods[index].Durability;
            if (missing <= 0) throw new TradeRejectedException("装备已满耐久");
            cost = RodCost.Repair(def, missing);
            if (j.Coins < cost) throw new TradeRejectedException("渔币不足");
            j.Coins -= cost;
            SetRod(j, index, def.MaxDurability);
            AddTransaction(j, "repair_rod", requestId?.ToString() ?? "", -cost, 0, "");
            return true;
        }, false, code => error = code, expectedSequence);
        return new(ok, cost, ok ? "" : (error.Length > 0 ? error : "保存失败"));
    }

    public TradeResult RepairDevice()
    {
        string error = "";
        long cost = 0;
        bool ok = Change(j =>
        {
            if (j.AutoDeviceDurability is null) throw new TradeRejectedException("没有自动钓鱼装置");
            int missing = ContentSnapshot.AutoDeviceMax - j.AutoDeviceDurability.Value;
            if (missing <= 0) throw new TradeRejectedException("装备已满耐久");
            cost = (long)Math.Ceiling(ContentSnapshot.AutoDeviceRepair * (decimal)missing / ContentSnapshot.AutoDeviceMax);
            if (j.Coins < cost) throw new TradeRejectedException("渔币不足");
            j.Coins -= cost;
            j.AutoDeviceDurability = ContentSnapshot.AutoDeviceMax;
            AddTransaction(j, "repair_device", "", -cost, 0, "");
            return true;
        }, false, code => error = code);
        return new(ok, cost, ok ? "" : (error.Length > 0 ? error : "保存失败"));
    }

    public TradeResult AddFish(Guid id, FishDef def, int grams, bool shiny, FishOrigin origin, bool? locked,
        Guid? requestId = null, long? expectedSequence = null)
    {
        if (id == Guid.Empty || def == null) return new(false, 0, "参数无效");
        if (grams < def.Min || grams > def.Max) return new(false, 0, "克重超出范围");
        string error = "";
        long price = 0;
        bool ok = Change(j =>
        {
            if (requestId is Guid rid && j.Transactions.Any(t => t.Kind == "ext_add_fish" && t.RoundId == rid.ToString()))
            {
                var applied = j.Inventory.FirstOrDefault(f => f.Id == id);
                price = applied?.PriceAtCatch ?? 0;
                return true;
            }
            var existing = j.Inventory.FirstOrDefault(f => f.Id == id);
            if (existing != null)
            {
                if (existing.SpeciesId != def.SaveId || existing.Grams != grams)
                    throw new TradeRejectedException("鱼篓记录 ID 冲突");
                price = existing.PriceAtCatch;
                return true;
            }
            if (j.Full) throw new JournalFullException();
            var prior = j.Entry(def.SaveId);
            bool first = prior == null || prior.Count == 0;
            bool record = first || grams > prior.MaxGrams;
            var caughtAt = DateTimeOffset.Now;
            price = Economy.Price(def, grams, shiny, origin);
            var fish = new FishInstance(id, def.SaveId, grams, caughtAt, shiny, origin, FishLocation.FishBag, false, price);
            fish = fish with { Locked = locked ?? JournalRules.DefaultLocked(def.Rank, fish, first, record) };
            j.Inventory.Add(fish);
            var index = j.Codex.FindIndex(c => c.SpeciesId == fish.SpeciesId);
            if (index < 0)
                j.Codex.Add(new CodexEntry(fish.SpeciesId, 1, fish.Grams, fish.CaughtAt,
                    fish.Shiny ? 1 : 0, true, (first || record) ? fish.CaughtAt : (DateTimeOffset?)null));
            else
            {
                var entry = j.Codex[index];
                int priorCount = entry.Count;
                j.Codex[index] = entry with
                {
                    Count = priorCount + 1,
                    MaxGrams = Math.Max(entry.MaxGrams, fish.Grams),
                    FirstCaughtAt = priorCount == 0 || entry.FirstCaughtAt == default ||
                        fish.CaughtAt < entry.FirstCaughtAt
                        ? fish.CaughtAt : entry.FirstCaughtAt,
                    ShinyCount = entry.ShinyCount + (fish.Shiny ? 1 : 0),
                    Encountered = true,
                    RecordAt = (first || record) ? fish.CaughtAt : entry.RecordAt
                };
            }
            AddTransaction(j, "ext_add_fish", requestId?.ToString() ?? id.ToString(), 0, 0, fish.SpeciesId);
            return true;
        }, false, code => error = code, expectedSequence);
        return new(ok, ok ? price : 0, ok ? "" : (error.Length > 0 ? error : "保存失败"));
    }

    public TradeResult RemoveFish(Guid id, bool allowLocked = false, Guid? requestId = null, long? expectedSequence = null)
    {
        string error = "";
        bool ok = Change(j =>
        {
            if (requestId is Guid rid && j.Transactions.Any(t => t.Kind == "ext_remove_fish" && t.RoundId == rid.ToString()))
                return true;
            int index = j.Inventory.FindIndex(f => f.Id == id);
            if (index < 0) throw new TradeRejectedException("鱼没有找到");
            var fish = j.Inventory[index];
            if (fish.Locked && !allowLocked) throw new TradeRejectedException("锁定的鱼不能移除");
            j.Inventory.RemoveAt(index);
            AddTransaction(j, "ext_remove_fish", requestId?.ToString() ?? id.ToString(), 0, 0, fish.SpeciesId);
            return true;
        }, false, code => error = code, expectedSequence);
        return new(ok, 0, ok ? "" : (error.Length > 0 ? error : "保存失败"));
    }

    public TradeResult GrantRod(string rodId, int? durability = null, Guid? requestId = null, long? expectedSequence = null)
    {
        string error = "";
        bool ok = Change(j =>
        {
            if (requestId is Guid rid && j.Transactions.Any(t => t.Kind == "ext_grant_rod" && t.RoundId == rid.ToString() && j.Rods.Any(r => r.Id == rodId)))
                return true;
            var def = content?.Invoke()?.Rods.FirstOrDefault(r => r.Id == rodId);
            if (def == null) throw new TradeRejectedException("钓竿无效");
            if (j.Rods.Any(r => r.Id == rodId)) throw new TradeRejectedException("已拥有该钓竿");
            int value = durability ?? def.MaxDurability;
            if (value < 0 || value > def.MaxDurability) throw new TradeRejectedException("耐久超出范围");
            j.Rods.Add(new RodState(rodId, value));
            AddTransaction(j, "ext_grant_rod", requestId?.ToString() ?? "", 0, 0, "");
            return true;
        }, false, code => error = code, expectedSequence);
        return new(ok, 0, ok ? "" : (error.Length > 0 ? error : "保存失败"));
    }

    public TradeResult RevokeRod(string rodId, Guid? requestId = null, long? expectedSequence = null)
    {
        string error = "";
        bool ok = Change(j =>
        {
            if (requestId is Guid rid && j.Transactions.Any(t => t.Kind == "ext_revoke_rod" && t.RoundId == rid.ToString()) &&
                !j.Rods.Any(r => r.Id == rodId))
                return true;
            int index = j.Rods.FindIndex(r => r.Id == rodId);
            if (index < 0) throw new TradeRejectedException("未拥有该钓竿");
            j.Rods.RemoveAt(index);
            AddTransaction(j, "ext_revoke_rod", requestId?.ToString() ?? "", 0, 0, "");
            return true;
        }, false, code => error = code, expectedSequence);
        return new(ok, 0, ok ? "" : (error.Length > 0 ? error : "保存失败"));
    }

    public TradeResult SetRodDurability(string rodId, int durability, Guid? requestId = null, long? expectedSequence = null)
    {
        string error = "";
        bool ok = Change(j =>
        {
            int index = j.Rods.FindIndex(r => r.Id == rodId);
            if (index < 0) throw new TradeRejectedException("未拥有该钓竿");
            var def = content?.Invoke()?.Rods.FirstOrDefault(r => r.Id == rodId);
            if (durability < 0 || durability > (def?.MaxDurability ?? 1_000_000))
                throw new TradeRejectedException("耐久超出范围");
            j.Rods[index] = new RodState(rodId, durability);
            AddTransaction(j, "ext_set_rod_durability", requestId?.ToString() ?? "", 0, 0, "");
            return true;
        }, false, code => error = code, expectedSequence);
        return new(ok, 0, ok ? "" : (error.Length > 0 ? error : "保存失败"));
    }

    public TradeResult SetBaitUses(string baitId, int uses, Guid? requestId = null, long? expectedSequence = null)
    {
        if (uses < 0 || uses > 1_000_000_000) return new(false, 0, "余量超出范围");
        string error = "";
        bool ok = Change(j =>
        {
            var def = content?.Invoke()?.Baits.FirstOrDefault(b => b.Id == baitId);
            if (def == null) throw new TradeRejectedException("鱼饵无效");
            if (uses == 0) j.BaitUses.Remove(baitId); else j.BaitUses[baitId] = uses;
            AddTransaction(j, "ext_set_bait_uses", requestId?.ToString() ?? "", 0, 0, "");
            return true;
        }, false, code => error = code, expectedSequence);
        return new(ok, 0, ok ? "" : (error.Length > 0 ? error : "保存失败"));
    }

    public TradeResult AddBaitUses(string baitId, int delta, Guid? requestId = null, long? expectedSequence = null)
    {
        if (delta == 0)
        {
            var current = Journal?.BaitUses.TryGetValue(baitId, out var cur) == true ? cur : 0;
            return SetBaitUses(baitId, current, requestId, expectedSequence);
        }
        string error = "";
        bool ok = Change(j =>
        {
            if (requestId is Guid rid && j.Transactions.Any(t => t.Kind == "ext_add_bait_uses" && t.RoundId == rid.ToString()))
                return true;
            var def = content?.Invoke()?.Baits.FirstOrDefault(b => b.Id == baitId);
            if (def == null) throw new TradeRejectedException("鱼饵无效");
            long current = j.BaitUses.TryGetValue(baitId, out var uses) ? uses : 0;
            long next = current + delta;
            if (next < 0 || next > 1_000_000_000) throw new TradeRejectedException("余量超出范围");
            if (next == 0) j.BaitUses.Remove(baitId); else j.BaitUses[baitId] = (int)next;
            AddTransaction(j, "ext_add_bait_uses", requestId?.ToString() ?? "", 0, 0, "");
            return true;
        }, false, code => error = code, expectedSequence);
        return new(ok, 0, ok ? "" : (error.Length > 0 ? error : "保存失败"));
    }

    public TradeResult SetDeviceDurability(int? durability, Guid? requestId = null, long? expectedSequence = null)
    {
        if (durability is < 0 or > 1_000_000) return new(false, 0, "耐久超出范围");
        string error = "";
        bool ok = Change(j =>
        {
            j.AutoDeviceDurability = durability;
            AddTransaction(j, "ext_set_device_durability", requestId?.ToString() ?? "", 0, 0, "");
            return true;
        }, false, code => error = code, expectedSequence);
        return new(ok, 0, ok ? "" : (error.Length > 0 ? error : "保存失败"));
    }

    public bool ClearAllData()
    {
        try
        {
            ModStorage.DeleteJournalFiles();
            var opened = ModStorage.Open(content?.Invoke());
            Apply(opened);
            if (!ReadOnly) EnsureFixture();
            return !ReadOnly;
        }
        catch (Exception e) when (StorageError(e))
        {
            ReadOnly = true; Error = true; Issue = JournalMessages.ValidationFailed;
            return false;
        }
    }

    public bool Recover(string source)
    {
        var opened = ModStorage.Recover(source, content?.Invoke());
        Apply(opened);
        if (!ReadOnly) EnsureFixture();
        return !ReadOnly;
    }
}
