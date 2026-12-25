using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows.Threading;

namespace VPet.Plugin.Fisher;

internal enum PauseReason { None, User, Busy, Sleeping, Travel, Ill, Tired, Switched, Unavailable, Save, Refused, Empty, Full, Invalid, Locked, NoDevice, DeviceBroken, NoRod, NoBait, ModeDisallowed, AutoLocked, RodRestricted }
internal record PetStatus(object Save, string Prefix, PauseReason Activity = PauseReason.None, double? Energy = null);

// Owned by the plugin's dispatcher, never by a browser. No catch-up queue or offline timestamp.
internal sealed class FishingSession
{
    static readonly int[] Success = [95,90,80,65,45];
    readonly ContentStore store;
    readonly Func<PetStatus> status;
    readonly Func<bool> fixture;
    readonly Func<string> hostSaveKey;
    readonly Func<double> hostMoney;
    readonly Action<double> addHostMoney;
    readonly Func<HostProgress> hostProgress;
    readonly Random rng;
    readonly Func<double> now;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly SettlementService settlement;
    PetStatus owner;
    Match pending;
    int pendingGrams;
    string pendingSiteId;
    bool pendingHighTide;
    double last, wait, fullWait, retry, nextNotice;
    bool tired, notify;
    string bait = ContentSnapshot.Bread;
    string rod = ContentSnapshot.Bamboo;
    string siteId = ContentSnapshot.Sites[0];
    FishingModeConfig configuredMode = FishingModeConfig.Default;
    public FishingRound Manual { get; private set; } = new();
    public FishingModeConfig ModeConfig => configuredMode.Mode == FishingMode.Story || SiteModesUnlocked
        ? configuredMode
        : configuredMode with { Mode = FishingMode.Story };
    public FishingMode Mode => ModeConfig.Mode;
    public bool SiteModesUnlockedAt(string siteId) => fixture() || StoryEngine.SiteModesUnlocked(settlement.Journal, siteId);
    public bool SiteModesUnlocked => SiteModesUnlockedAt(SiteId);
    public bool ModeAllowsAutoFishing => ModeConfig.Profile.AllowsAutoFishing;
    public bool AutoFishingUnlocked => fixture() || StoryEngine.AutoFishingUnlocked(settlement.Journal);
    public bool AllowsAutoFishing => ModeAllowsAutoFishing && AutoFishingUnlocked;
    public Journal Journal => settlement.Journal;
    internal SettlementService Settlement => settlement;
    internal void NotifyChanged() => Changed?.Invoke();
    public bool Unsaved => settlement.Error || manualLost;
    public bool ReadOnly => settlement.ReadOnly;
    public string JournalIssue => settlement.Issue;
    public MigrationReport Migration => settlement.Migration;
    public bool HasRollingBackup => settlement.HasRollingBackup;
    public bool HasV1Backup => settlement.HasV1Backup;
    public bool HasRevisionBackup => settlement.HasRevisionBackup;
    public bool HasRev2Backup => settlement.HasRev2Backup;
    public bool HasRev3Backup => settlement.HasRev3Backup;
    public bool HasRev4Backup => settlement.HasRev4Backup;
    public bool RecoveryAvailable => settlement.RecoveryAvailable;
    public OrderState Orders => Journal.Orders;
    public bool HostLinkBlocked => settlement.HostLinkBlocked;
    public long HostExchangeDailyCapCoins => settlement.HostExchangeDailyCapCoins();
    public long ExchangedCoinsToday => Math.Max(0, Journal.Orders?.ExchangedCoinsToday ?? 0);
    public long HostExchangeRateCentsPerCoin => settlement.HostExchangeRateCentsPerCoin();
    public bool OrdersClockRollback => !string.IsNullOrEmpty(Orders?.Day) &&
        string.CompareOrdinal(OrderEngine.Today(DateTime.Now), Orders.Day) < 0;
    public bool Full => settlement.Full;
    bool manualLost;
    public bool Running { get; private set; }
    public PauseReason Pause { get; private set; }
    public string SiteId
    {
        get => siteId;
        set
        {
            value ??= "";
            if (siteId == value) return;
            siteId = value;
            if (Running && !AllowsAutoFishing)
                Suspend(ModeAllowsAutoFishing ? PauseReason.AutoLocked : PauseReason.ModeDisallowed);
        }
    }
    public int Attempts { get; private set; }
    public int Caught { get; private set; }
    public int Rare { get; private set; }
    public double AttemptDuration => Running && Pause == PauseReason.None ? fullWait : 0;
    public double AttemptElapsed => AttemptDuration > 0 ? fullWait - wait : 0;
    public string LastCatchImage { get; private set; }
    public bool LastRecord { get; private set; }
    public int LastXp { get; private set; }
    public double? Remaining { get; private set; }
    public bool HasReport { get; private set; }
    public LocalName Notice { get; private set; }
    public Guid RoundId { get; private set; } = Guid.NewGuid();
    public event Action Changed;
    public event Action<LocalName> RareCaught;

    public FishingSession(ContentStore store, Func<PetStatus> status = null, Random rng = null, Func<double> seconds = null,
        Func<bool> fixture = null, Func<string> hostSaveKey = null, Func<double> hostMoney = null,
        Action<double> addHostMoney = null, Func<HostProgress> hostProgress = null)
    {
        this.store = store;
        this.status = status;
        this.fixture = fixture ?? (() => false);
        this.hostSaveKey = hostSaveKey;
        this.hostMoney = hostMoney;
        this.addHostMoney = addHostMoney;
        this.hostProgress = hostProgress;
        this.rng = rng ?? Random.Shared;
        now = seconds ?? (() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency);
        settlement = new SettlementService(() => store.Current, this.fixture, hostSaveKey, hostMoney, addHostMoney,
            hostProgress);
        timer.Tick += (_,_) => Pulse();
    }

    bool SameSave(PetStatus pet) => pet != null && owner != null &&
        ReferenceEquals(pet.Save, owner.Save) && pet.Prefix == owner.Prefix;

    public bool SiteUnlocked(string siteId) => JournalRules.IsSiteUnlocked(settlement.Journal, siteId, fixture(), store.Current);

    public string NextStoryEvent() => settlement.NextStoryEvent();

    public bool MarkStoryEventSeen(string eventId, bool skipped)
    {
        var ok = settlement.MarkEventSeen(eventId, skipped);
        if (ok) Changed?.Invoke();
        return ok;
    }

    public int BaitUses(string baitId)
    {
        var def = store.Current.Baits.FirstOrDefault(b => b.Id == baitId);
        if (def?.Infinite == true) return int.MaxValue;
        if (settlement.Journal.BaitUses.TryGetValue(baitId ?? "", out var uses)) return uses;
        // API 1 external baits start with their compatible portion on first use; once recorded,
        // the remaining count persists across uninstall/reinstall and is never refreshed.
        return def != null && !def.Builtin ? def.UsesPerPortion : 0;
    }

    public int RodDurability(string rodId)
    {
        var state = settlement.Journal.Rods.FirstOrDefault(r => r.Id == rodId);
        if (state != null) return state.Durability;
        var def = store.Current.Rods.FirstOrDefault(r => r.Id == rodId);
        return def != null && !def.Builtin ? def.MaxDurability : 0;
    }

    public bool RodUsable(string rodId)
    {
        var def = store.Current.Rods.FirstOrDefault(r => r.Id == rodId);
        if (def == null) return false;
        if (def.Builtin || def.Purchasable) return settlement.Journal.Rods.Any(r => r.Id == rodId && r.Durability > 0);
        return RodDurability(rodId) > 0;
    }

    public bool RodAllowedAtSite(string rodId, string siteId) => RodCost.AllowedAtSite(rodId, siteId);

    public bool RodUnlocked(string rodId)
    {
        var def = store.Current.Rods.FirstOrDefault(r => r.Id == rodId);
        return RodCost.Unlocked(def, settlement.Journal, fixture());
    }

    public long RodPrice(RodDef rod) => RodCost.Purchase(rod);

    public long RodRepairQuote(RodDef rod)
    {
        if (rod == null) return 0;
        int missing = rod.MaxDurability - RodDurability(rod.Id);
        return RodCost.Repair(rod, missing);
    }

    public bool RodSelectable(string rodId)
    {
        var def = store.Current.Rods.FirstOrDefault(r => r.Id == rodId);
        if (def == null) return false;
        return def.Builtin || def.Purchasable ? settlement.Journal.Rods.Any(r => r.Id == rodId) : true;
    }

    public (int Min, int Max) AutoRoundsPreview(string rodId, string baitId)
    {
        if (!RodAllowedAtSite(rodId, SiteId)) return (0, 0);
        int device = settlement.Journal.AutoDeviceDurability ?? 0;
        int uses = BaitUses(baitId);
        int durability = RodDurability(rodId);
        if (device <= 0 || uses <= 0 || durability <= 0) return (0, 0);
        int min = Math.Min(device, Math.Min(uses, (durability + 2) / 3));
        int max = Math.Min(device, Math.Min(uses, durability));
        return (min, max);
    }

    public void ConfigureMode(FishingModeConfig config)
    {
        var normalized = config.Normalized();
        if (normalized == configuredMode) return;
        configuredMode = normalized;
        if (Running && !AllowsAutoFishing)
            Suspend(ModeAllowsAutoFishing ? PauseReason.AutoLocked : PauseReason.ModeDisallowed);
        Changed?.Invoke();
    }

    public void Cast(Waters water, RodDef rodDef, Pool pool, bool confirmed, Landing landing = Landing.Any, double castPower = double.NaN)
    {
        if (Running || Manual.State != Phase.Ready || settlement.ReadOnly || settlement.Full) return;
        if (pool.BareHook && Mode != FishingMode.Nightmare) return;
        if (!SiteUnlocked(water.SiteId) || !RodUsable(rodDef.Id) || !RodAllowedAtSite(rodDef.Id, water.SiteId) ||
            BaitUses(water.Bait) <= 0) return;
        owner = status?.Invoke();
        var useLanding = landing == Landing.Any ? Landing.Mid : landing;
        Manual.Cast(store.Current, water, rodDef, pool, rng, confirmed, useLanding, settlement.Journal.Pity, true, castPower, ModeConfig,
            JournalRules.SiteStoryCompleted(settlement.Journal, SiteId));
        if (Manual.State == Phase.Waiting &&
            !settlement.BeginManualRound(Manual.Id, rodDef.Id, water.Bait, Manual.BossEligible, Manual.Mode))
        {
            Manual = new FishingRound();
            owner = null;
        }
    }

    public void OnManualBite()
    {
        if (Running || Manual.State != Phase.Bite || Manual.Target == null) return;
        settlement.OnManualBite(Manual.Id, Manual.Target, SiteId, Manual.Mode, Manual.Grams);
    }

    public void OnManualBroken()
    {
        if (Running || Manual.State != Phase.Broken || Manual.Target == null) return;
        settlement.OnManualBroken(Manual.Id, Manual.Target);
    }

    public FishInstance Land()
    {
        if (Running || Manual.State != Phase.Caught || settlement.ReadOnly) return null;
        if (owner != null && !SameSave(status())) { manualLost = true; return null; }
        if (settlement.Full) return null;
        var fish = settlement.Commit(Manual.Id, Manual.Target, rng, FishOrigin.Manual, Manual.Grams, SiteId,
            Manual.Water.HighTide, Manual.ForcedPity, Manual.Mode);
        LastRecord = fish != null && settlement.LastRecord;
        LastXp = fish != null ? settlement.LastXp : 0;
        return fish;
    }

    public void ResetManual()
    {
        if (Running) return;
        Manual = new();
        manualLost = false;
        LastRecord = false;
        LastXp = 0;
        owner = null;
        settlement.ClearActiveRound();
        store.Publish();
    }

    public bool SetLocked(Guid fishId, bool locked)
    {
        if (Running && Pause == PauseReason.None) return false;
        var ok = settlement.SetLocked(fishId, locked);
        Changed?.Invoke();
        return ok;
    }

    public TradeResult Sell(IReadOnlyList<Guid> ids)
    {
        if (Running && Pause == PauseReason.None) return new TradeResult(false, 0, "正在自动钓鱼");
        var result = settlement.Sell(ids, out _);
        Changed?.Invoke();
        return result;
    }

    public TradeResult ClearLegacyFish()
    {
        if (Running && Pause == PauseReason.None) return new TradeResult(false, 0, "正在自动钓鱼");
        var result = settlement.ClearLegacyFish();
        Changed?.Invoke();
        return result;
    }

    public TradeResult Donate(IReadOnlyList<Guid> ids)
    {
        if (Running && Pause == PauseReason.None) return new TradeResult(false, 0, "正在自动钓鱼");
        var result = settlement.Donate(ids);
        Changed?.Invoke();
        return result;
    }

    public bool RefreshOrders()
    {
        if (!settlement.RefreshOrders(DateTime.Now)) return false;
        Changed?.Invoke();
        return true;
    }

    public TradeResult AcceptOrder(string orderId)
    {
        if ((Running && Pause == PauseReason.None) || Manual.Active)
            return new TradeResult(false, 0, "正在自动钓鱼");
        var result = settlement.AcceptOrder(orderId, DateTime.Now);
        Changed?.Invoke();
        return result;
    }

    public OrderSubmitResult SubmitOrder(string orderId, IReadOnlyList<Guid> fishIds)
    {
        if ((Running && Pause == PauseReason.None) || Manual.Active)
            return new OrderSubmitResult(false, "正在自动钓鱼");
        var result = settlement.SubmitOrder(orderId, fishIds, DateTime.Now);
        Changed?.Invoke();
        return result;
    }

    public HostExchangeResult ExchangeHostMoney(long coins, bool hostLinkEnabled)
    {
        if ((Running && Pause == PauseReason.None) || Manual.Active)
            return new HostExchangeResult(false, "正在自动钓鱼");
        var result = settlement.ExchangeHostMoney(coins, hostLinkEnabled, DateTime.Now);
        Changed?.Invoke();
        return result;
    }

    public TradeResult BuyRod(string id)
    {
        var result = settlement.BuyRod(id);
        Changed?.Invoke();
        return result;
    }

    public TradeResult BuyBait(string id)
    {
        var result = settlement.BuyBait(id);
        Changed?.Invoke();
        return result;
    }

    public TradeResult ClaimBread() => ClaimFreeBait(ContentSnapshot.Bread);

    public TradeResult ClaimFreeBait(string baitId)
    {
        if ((Running && Pause == PauseReason.None) || Manual.Active) return new TradeResult(false, 0, "正在钓鱼");
        var result = settlement.ClaimFreeBait(baitId);
        Changed?.Invoke();
        return result;
    }

    public TradeResult RepairRod(string id)
    {
        var result = settlement.RepairRod(id);
        Changed?.Invoke();
        return result;
    }

    public TradeResult RepairDevice()
    {
        var result = settlement.RepairDevice();
        Changed?.Invoke();
        return result;
    }

    public bool ClearAllData()
    {
        if (Running) Stop();
        owner = null;
        pending = null;
        pendingGrams = 0;
        pendingSiteId = null;
        pendingHighTide = false;
        Manual = new();
        manualLost = false;
        LastRecord = false;
        LastXp = 0;
        var ok = settlement.ClearAllData();
        store.Publish();
        Changed?.Invoke();
        return ok;
    }

    public bool Recover(string source)
    {
        if (Running) Stop();
        var ok = settlement.Recover(source);
        owner = null;
        pending = null;
        pendingGrams = 0;
        pendingSiteId = null;
        pendingHighTide = false;
        Manual = new();
        manualLost = false;
        LastRecord = false;
        store.Publish();
        Changed?.Invoke();
        return ok;
    }

    public bool Available => !settlement.ReadOnly && AllowsAutoFishing && status?.Invoke()?.Save != null &&
        settlement.Journal.AutoDeviceDurability != null;

    public void Start(string selectedBait, int minutes, bool rareNotice, string rodId = null)
    {
        if (Running || !AllowsAutoFishing || Manual.State != Phase.Ready || minutes is not (0 or 15 or 30 or 60) ||
            settlement.ReadOnly) return;
        if (rodId != null) rod = rodId;
        owner = status?.Invoke();
        if (owner?.Save == null) return;
        bait = selectedBait;
        notify = rareNotice;
        if (!settlement.Reload())
        {
            if (settlement.ReadOnly) { owner = null; Changed?.Invoke(); return; }
        }
        if (settlement.Journal.AutoDeviceDurability == null) { owner = null; Changed?.Invoke(); return; }
        if (settlement.Full) { owner = null; Changed?.Invoke(); return; }
        Remaining = minutes == 0 ? null : minutes*60;
        Attempts = Caught = Rare = 0;
        LastCatchImage = null;
        LastRecord = false;
        Notice = null;
        pending = null;
        HasReport = Running = true;
        tired = false;
        last = now();
        if (settlement.Error) Suspend(PauseReason.Save);
        else BeginAttempt();
        timer.Start();
        Changed?.Invoke();
    }

    public void Stop()
    {
        if (!Running) return;
        timer.Stop();
        Running = false;
        Pause = PauseReason.None;
        owner = null;
        pending = null;
        pendingSiteId = null;
        pendingHighTide = false;
        LastCatchImage = null;
        LastRecord = false;
        Notice = null;
        ResetManual();
        Changed?.Invoke();
    }

    void Suspend(PauseReason reason)
    {
        Pause = reason;
        retry = 30;
        RoundId = Guid.NewGuid();
    }

    public void PauseByUser()
    {
        if (!Running || Pause != PauseReason.None) return;
        Suspend(PauseReason.User);
        Changed?.Invoke();
    }

    public void Resume()
    {
        if (!Running || Pause == PauseReason.None) return;
        last = now();
        var pet = status?.Invoke();
        if (pet?.Save == null) Suspend(PauseReason.Unavailable);
        else if (!SameSave(pet) && Pause != PauseReason.Switched) Suspend(PauseReason.Switched);
        else if (!settlement.Reload() && !settlement.ReadOnly) Suspend(PauseReason.Save);
        else if (settlement.ReadOnly) Suspend(PauseReason.Save);
        else
        {
            if (!SameSave(pet)) { owner = pet; pending = null; tired = false; }
            BeginAttempt();
        }
        Changed?.Invoke();
    }

    PauseReason Check()
    {
        if (settlement.ReadOnly) return PauseReason.Save;
        if (!AllowsAutoFishing) return ModeAllowsAutoFishing ? PauseReason.AutoLocked : PauseReason.ModeDisallowed;
        var pet = status?.Invoke();
        if (pet?.Save == null) return PauseReason.Unavailable;
        if (!SameSave(pet)) return PauseReason.Switched;
        if (pet.Activity != PauseReason.None) return pet.Activity;
        if (pet.Energy is double energy && !double.IsFinite(energy)) return PauseReason.Unavailable;
        tired = pet.Energy < (tired ? .40 : .25);
        if (tired) return PauseReason.Tired;
        if (settlement.Journal.AutoDeviceDurability is null) return PauseReason.NoDevice;
        if (settlement.Journal.AutoDeviceDurability <= 0) return PauseReason.DeviceBroken;
        if (!SiteUnlocked(SiteId)) return PauseReason.Locked;
        if (!RodAllowedAtSite(rod, SiteId)) return PauseReason.RodRestricted;
        if (!RodUsable(rod)) return PauseReason.NoRod;
        if (BaitUses(bait) <= 0) return PauseReason.NoBait;
        if (settlement.Full) return PauseReason.Full;
        return PauseReason.None;
    }

    void BeginAttempt()
    {
        var reason = Check();
        if (reason != PauseReason.None) { Suspend(reason); return; }
        var water = Waters.At(store.Current, SiteId, bait, DateTime.Now, ModeConfig.Profile.Weather);
        var pool = BaitResolver.Resolve(store.Current, water, automatic:true);
        if (!pool.CanStart)
        {
            Suspend(pool.Fit switch { Fit.Empty => PauseReason.Empty, Fit.Refused => PauseReason.Refused, _ => PauseReason.Invalid });
            return;
        }
        if (pending == null)
        {
            pending = pool.Choose(rng, null, false);
            pendingGrams = FishDifficulty.RollGrams(pending.Fish, rng);
            pendingSiteId = SiteId;
            pendingHighTide = water.HighTide;
            fullWait = pending.Wait(rng) * AutoFishingRules.WaitMultiplier;
        }
        wait = fullWait;
        Pause = PauseReason.None;
        RoundId = Guid.NewGuid();
    }

    internal void Pulse()
    {
        if (!Running) return;
        double current = now(), dt = current - last;
        last = current;
        if (dt == 0) return;
        if (dt < 0 || dt > 3) { wait = fullWait; Changed?.Invoke(); return; }
        if (Pause != PauseReason.None)
        {
            if (Pause is PauseReason.User or PauseReason.Save or PauseReason.Switched or PauseReason.Unavailable or PauseReason.ModeDisallowed) return;
            if ((retry -= dt) > 0) return;
            BeginAttempt();
        }
        else
        {
            var reason = Check();
            if (reason != PauseReason.None) Suspend(reason);
            else if ((Remaining -= dt) <= 0) { Remaining = 0; Stop(); return; }
            else if ((wait -= dt) <= 0) Complete(current);
        }
        Changed?.Invoke();
    }

    double AutoSuccess(FishDef target, int grams)
    {
        if (!target.Builtin && !target.ModernAuto) return Success[target.Rank];
        return Math.Clamp(Success[target.Rank] - FishDifficulty.AutoPenalty(target, Scene.From(store.Current.SiteAt(SiteId)), grams), 5, 95);
    }

    void Complete(double current)
    {
        var target = pending.Fish;
        int grams = pendingGrams;
        string siteId = pendingSiteId ?? SiteId;
        bool highTide = pendingHighTide;
        pending = null;
        pendingGrams = 0;
        pendingSiteId = null;
        pendingHighTide = false;
        Attempts++;
        LastCatchImage = null;
        bool success = rng.NextDouble() * 100 < AutoSuccess(target, grams);
        if (!settlement.CompleteAuto(RoundId, target, rod, bait, rng, success, out var fish, grams, siteId, highTide, Mode))
        {
            Suspend(settlement.Full ? PauseReason.Full : PauseReason.Save);
            return;
        }
        if (success && fish != null)
        {
            Caught++;
            LastCatchImage = target.Image;
            if (target.Rank >= 2)
            {
                Rare++;
                if (notify && current >= nextNotice)
                {
                    Notice = target.Name;
                    nextNotice = current + 600;
                    RareCaught?.Invoke(Notice);
                }
            }
        }
        BeginAttempt();
    }
}
