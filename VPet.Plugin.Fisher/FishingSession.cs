using System;
using System.Diagnostics;
using System.Windows.Threading;

namespace VPet.Plugin.Fisher;

internal enum PauseReason { None, User, Busy, Sleeping, Travel, Ill, Tired, Switched, Unavailable, Save, Refused, Empty, Invalid }
internal record PetStatus(object Save, string Prefix, PauseReason Activity = PauseReason.None, double? Energy = null);

// Owned by the plugin's dispatcher, never by a browser. No catch-up queue or offline timestamp.
internal sealed class FishingSession
{
    static readonly int[] Success = [95,90,80,65,45];
    readonly ContentStore store;
    readonly Func<PetStatus> status;
    readonly Random rng;
    readonly Func<double> now;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly SettlementService settlement = new();
    PetStatus owner;
    Match pending;
    double last, wait, fullWait, retry, nextNotice;
    bool tired, notify;
    string bait;
    public FishingRound Manual { get; private set; } = new();
    public Journal Journal => settlement.Journal;
    public bool Unsaved => settlement.Error || manualLost;
    bool manualLost;
    public bool Running { get; private set; }
    public PauseReason Pause { get; private set; }
    public int Site { get; set; }
    public int Attempts { get; private set; }
    public int Caught { get; private set; }
    public int Rare { get; private set; }
    public double AttemptDuration => Running && Pause == PauseReason.None ? fullWait : 0;
    public double AttemptElapsed => AttemptDuration > 0 ? fullWait - wait : 0;
    public string LastCatchImage { get; private set; }
    public double? Remaining { get; private set; }
    public bool HasReport { get; private set; }
    public LocalName Notice { get; private set; }
    public Guid RoundId { get; private set; } = Guid.NewGuid();
    public event Action Changed;
    public event Action<LocalName> RareCaught;

    public FishingSession(ContentStore store, Func<PetStatus> status = null, Random rng = null, Func<double> seconds = null)
    {
        this.store = store;
        this.status = status;
        this.rng = rng ?? Random.Shared;
        now = seconds ?? (() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency);
        timer.Tick += (_,_) => Pulse();
    }

    bool SameSave(PetStatus pet) => pet != null && owner != null &&
        ReferenceEquals(pet.Save, owner.Save) && pet.Prefix == owner.Prefix;

    public void Cast(Waters water, RodDef rod, Pool pool, bool confirmed)
    {
        if (Running || Manual.State != Phase.Ready) return;
        owner = status?.Invoke();
        Manual.Cast(store.Current, water, rod, pool, rng, confirmed);
    }

    public FishInstance Land()
    {
        if (Running || Manual.State != Phase.Caught) return null;
        if (owner != null && !SameSave(status())) { manualLost = true; return null; }
        return settlement.Commit(Manual.Id, Manual.Target, rng);
    }

    public void ResetManual()
    {
        if (Running) return;
        Manual = new();
        manualLost = false;
        owner = null;
        store.Publish();
    }

    public bool Available => status?.Invoke()?.Save != null;
    public void Start(string selectedBait, int minutes, bool rareNotice)
    {
        if (Running || Manual.State != Phase.Ready || minutes is not (0 or 15 or 30 or 60)) return;
        owner = status?.Invoke();
        if (owner?.Save == null) return;
        bait = selectedBait;
        notify = rareNotice;
        Remaining = minutes == 0 ? null : minutes*60;
        Attempts = Caught = Rare = 0;
        LastCatchImage = null;
        Notice = null;
        HasReport = Running = true;
        tired = false;
        last = now();
        if (!settlement.Reload()) Suspend(PauseReason.Save);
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
        LastCatchImage = null;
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
        else if (!settlement.Reload()) Suspend(PauseReason.Save);
        else
        {
            if (!SameSave(pet)) { owner = pet; pending = null; tired = false; }
            BeginAttempt();
        }
        Changed?.Invoke();
    }

    PauseReason Check()
    {
        var pet = status?.Invoke();
        if (pet?.Save == null) return PauseReason.Unavailable;
        if (!SameSave(pet)) return PauseReason.Switched;
        if (pet.Activity != PauseReason.None) return pet.Activity;
        if (pet.Energy is double energy && !double.IsFinite(energy)) return PauseReason.Unavailable;
        tired = pet.Energy < (tired ? .40 : .25);
        return tired ? PauseReason.Tired : PauseReason.None;
    }

    void BeginAttempt()
    {
        var reason = Check();
        if (reason != PauseReason.None) { Suspend(reason); return; }
        var pool = BaitResolver.Resolve(store.Current, Waters.At(Site,bait,DateTime.Now), automatic:true);
        if (!pool.CanStart)
        {
            Suspend(pool.Fit switch { Fit.Empty => PauseReason.Empty, Fit.Refused => PauseReason.Refused, _ => PauseReason.Invalid });
            return;
        }
        if (pending == null)
        {
            pending = pool.Choose(rng);
            fullWait = pending.Wait(rng);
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
            if (Pause is PauseReason.User or PauseReason.Save or PauseReason.Switched or PauseReason.Unavailable) return;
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

    void Complete(double current)
    {
        var fish = pending.Fish;
        pending = null;
        Attempts++;
        LastCatchImage = null;
        if (rng.Next(100) < Success[fish.Rank])
        {
            if (settlement.Commit(RoundId,fish,rng) == null) { Suspend(PauseReason.Save); return; }
            Caught++;
            LastCatchImage = fish.Image;
            if (fish.Rank >= 2)
            {
                Rare++;
                if (notify && current >= nextNotice)
                {
                    Notice = fish.Name;
                    nextNotice = current + 600;
                    RareCaught?.Invoke(Notice);
                }
            }
        }
        BeginAttempt();
    }
}
