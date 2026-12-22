using System;
using System.Linq;

namespace VPet.Plugin.Fisher;

// Implementations must move the individual atomically; duplicate transfers return false.
public interface IAquarium
{
    bool TryDeposit(Guid fishId);
    bool TryWithdraw(Guid fishId);
    System.Collections.Generic.IReadOnlyList<FishInstance> Residents { get; }
}

internal enum Phase { Ready, Waiting, Bite, Fighting, Caught, Escaped, Broken, NoBite, Retrieved }
internal enum FailureReason { None, Early, Nibble, Late, Slack, Overload, Unhooked }

internal sealed class FishingRound
{
    public Guid Id { get; } = Guid.NewGuid();
    public FailureReason Failure { get; private set; }
    public Phase State { get; private set; }
    public double Tension { get; private set; }
    public double Stamina { get; private set; }
    public double UnhookProgress { get; private set; }
    public HookQuality Hook { get; private set; }
    public FishingMode Mode { get; private set; } = FishingMode.Story;
    public FishingModeProfile ModeProfile { get; private set; } = FishingModeProfile.For(FishingMode.Story);
    public int CatchCount { get; private set; }
    public Landing Landing { get; private set; } = Landing.Any;
    public double CastPower { get; private set; } = .5;
    public bool BossEligible { get; private set; }
    public bool ForcedPity { get; private set; }
    public string Warning { get; private set; }
    public double BehaviorWave { get; private set; }
    public bool BareHook { get; private set; }
    public int NibbleCount => nibbles.Length;
    public int ActiveNibbleIndex { get; private set; } = -1;
    private double remaining, waitDuration, waitElapsed, biteDuration, slack, overload, elapsed, behaviorTime, accumulator;
    private int bossPhase;
    private (double Start, double End)[] nibbles = [];

    public FishDef Target { get; private set; }
    public RodDef Rod { get; private set; }
    public int Grams { get; private set; }
    public double MaxStamina => Target == null ? 1 : FishDifficulty.Energy(Target, Grams) * NightmareDifficulty.StaminaScale(ModeProfile, Target);
    public ContentSnapshot Snapshot { get; private set; }
    public Bands Bands { get; private set; }
    public Waters Water { get; private set; }
    public bool Active => State is Phase.Waiting or Phase.Bite or Phase.Fighting or Phase.NoBite;
    public bool TestingBait => State == Phase.Waiting && ActiveNibbleIndex >= 0;

    public void Cast(ContentSnapshot snapshot, Waters water, RodDef rod, Pool pool, Random rng, bool confirmed = false,
        Landing landing = Landing.Any, PityState pity = null, bool manual = false, double castPower = double.NaN,
        FishingModeConfig? modeConfig = null)
    {
        ForcedPity = false;
        if (State != Phase.Ready || !(pool.CanStart || (confirmed && pool.Fit == Fit.Refused))) return;
        Snapshot = snapshot;
        Water = water;
        Rod = rod;
        ModeProfile = FishingModeProfile.For(modeConfig ?? FishingModeConfig.Default);
        Mode = ModeProfile.Mode;
        BareHook = pool.BareHook;
        UnhookProgress = 0;
        Hook = HookQuality.None;
        BehaviorWave = 0;
        nibbles = [];
        ActiveNibbleIndex = -1;
        waitElapsed = 0;
        waitDuration = 0;
        biteDuration = 0;
        CastPower = double.IsNaN(castPower)
            ? (landing == Landing.Shallow ? 1.0 / 6 : landing == Landing.Deep ? 5.0 / 6 : .5)
            : Math.Clamp(castPower, 0, 1);
        Landing = double.IsNaN(castPower) ? landing : Waters.LandingFromPower(CastPower);
        Warning = null;
        if (!pool.CanStart)
        {
            State = Phase.NoBite;
            remaining = 30;
            return;
        }
        // The cast landing and frozen water snapshot drive weighting even when the caller
        // built the pool only from the current site/bait.
        var weighted = pool with { Water = water, Landing = Landing };
        Match pick;
        if (pool.BareHook)
        {
            var fish = BareHookMath.Pick(pool, water, rng);
            if (fish == null)
            {
                Target = null;
                State = Phase.NoBite;
                remaining = 1.5;
                return;
            }
            pick = new Match(fish, 1.0);
        }
        else
        {
            ForcedPity = pity != null && manual && weighted.Matches != null &&
                ((pity.Boss >= 300 && weighted.Matches.Any(m => m.Fish.Rank == 5)) ||
                 (pity.Legendary >= 100 && weighted.Matches.Any(m => m.Fish.Rank >= 4)) ||
                 (pity.Epic >= 30 && weighted.Matches.Any(m => m.Fish.Rank >= 3)));
            pick = weighted.Choose(rng, pity, manual);
        }
        Target = pick.Fish;
        Grams = FishDifficulty.RollGrams(Target, rng);
        BossEligible = water.BossAllowed;
        Bands = BandResolver.Resolve(Scene.From(water.SiteDef ?? snapshot.SiteAt(water.SiteId)), rod, Target, Grams, ModeProfile);
        bool prefMatch = (Landing != Landing.Any && Target.LandingPref == Landing) || Target.ActiveWeight(water) > 1.0;
        if (pool.BareHook)
        {
            // Bare hook waits with no upper limit; only luck decides when a fish hooks.
            waitDuration = BareHookMath.RollWaitSeconds(rng);
            nibbles = [];
        }
        else
        {
            waitDuration = NibblePlanner.RollWait(ModeProfile, pick, prefMatch, rng);
            nibbles = NibblePlanner.Build(ModeProfile, pick, waitDuration, prefMatch, rng);
        }
        State = Phase.Waiting;
        remaining = waitDuration;
        UpdateActiveNibble();
    }

    void UpdateActiveNibble()
    {
        if (State != Phase.Waiting || nibbles.Length == 0)
        {
            ActiveNibbleIndex = -1;
            return;
        }
        for (int i = 0; i < nibbles.Length; i++)
        {
            if (waitElapsed >= nibbles[i].Start && waitElapsed <= nibbles[i].End)
            {
                ActiveNibbleIndex = i;
                return;
            }
        }
        ActiveNibbleIndex = -1;
    }

    public void Press()
    {
        switch (State)
        {
            case Phase.NoBite: State = Phase.Retrieved; break;
            case Phase.Waiting:
                if (BareHook)
                {
                    // The player may stop waiting and retrieve the bare hook at any time.
                    ActiveNibbleIndex = -1;
                    Failure = FailureReason.None;
                    State = Phase.Retrieved;
                    break;
                }
                Failure = TestingBait ? FailureReason.Nibble : FailureReason.Early;
                ActiveNibbleIndex = -1;
                State = Phase.Escaped;
                break;
            case Phase.Bite:
                double usedFraction = biteDuration > 1e-6 ? Math.Clamp(1.0 - remaining / biteDuration, 0, 1) : 0.5;
                Hook = usedFraction <= UnhookMath.PerfectHookWindow ? HookQuality.Perfect
                    : usedFraction >= UnhookMath.ShallowHookWindow ? HookQuality.Shallow
                    : HookQuality.Normal;
                UnhookProgress = ModeProfile.UnhookBase > 0 && Hook == HookQuality.Shallow
                    ? ModeProfile.ShallowPenalty
                    : 0;
                State = Phase.Fighting;
                Tension = 45;
                Stamina = MaxStamina;
                slack = overload = elapsed = behaviorTime = accumulator = 0;
                bossPhase = 0;
                BehaviorWave = 0;
                Warning = null;
                break;
        }
    }

    public void Tick(double seconds, bool held)
    {
        if (!Active) return;
        if (State == Phase.NoBite)
        {
            if ((remaining -= seconds) <= 1e-9) State = Phase.Retrieved;
            return;
        }
        if (State is Phase.Waiting or Phase.Bite)
        {
            if (State == Phase.Waiting) waitElapsed += seconds;
            remaining -= seconds;
            if (remaining > 0)
            {
                if (State == Phase.Waiting) UpdateActiveNibble();
                return;
            }
            if (State == Phase.Waiting)
            {
                ActiveNibbleIndex = -1;
                State = Phase.Bite;
                biteDuration = Target.Reaction;
                remaining += Target.Reaction;
                if (remaining <= 0) State = Phase.Escaped;
            }
            else State = Phase.Escaped;
            if (State == Phase.Escaped) Failure = FailureReason.Late;
            return;
        }
        accumulator += seconds;
        const double dt = .01;
        while (State == Phase.Fighting && accumulator >= dt-1e-10)
        {
            accumulator -= dt;
            elapsed += dt;
            behaviorTime += dt;
            double scenePull = Scene.From(Water.SiteDef ?? Snapshot.SiteAt(Water.SiteId)).Pull;
            double basePull = FishDifficulty.Pull(Target, Grams) * scenePull;
            double wave;
            if (Target.Behavior == FishBehavior.Legacy)
            {
                wave = Math.Sin(Math.PI * elapsed);
            }
            else
            {
                double period = Target.Period * NightmareDifficulty.BehaviorPeriodScale(ModeProfile, Target);
                double u = Cycle(behaviorTime, period);
                var behavior = Target.Behavior == FishBehavior.King ? FishBehaviorMath.KingPhase(bossPhase) : Target.Behavior;
                wave = FishBehaviorMath.Wave(behavior, u);
            }
            BehaviorWave = wave;
            double pull = NightmareDifficulty.BehaviorPull(ModeProfile, Target, basePull, Target.Amplitude, wave);
            Tension = Math.Clamp(Tension + dt * ModeProfile.BarSpeed * ((held ? 26 : -32) + pull), 0, 100);
            slack = Tension < 10 ? slack + dt : 0;
            overload = Tension >= 100 ? overload + dt : 0;
            if (slack >= 1.5) State = Phase.Escaped;
            if (overload >= 0.5) State = Phase.Broken;
            if (!Active)
            {
                Failure = State == Phase.Broken ? FailureReason.Overload : FailureReason.Slack;
                Warning = null;
                return;
            }
            if (ModeProfile.UnhookBase > 0)
            {
                double slipRate = UnhookMath.RatePerSecond(ModeProfile, Tension, Bands, Target, Grams, Rod, Hook, elapsed);
                if (slipRate <= 0)
                    UnhookProgress = Math.Max(0, UnhookProgress - ModeProfile.RecoverRate * dt);
                else
                    UnhookProgress = Math.Min(UnhookMath.Threshold, UnhookProgress + slipRate * dt);
                if (UnhookProgress >= UnhookMath.Threshold - 1e-9)
                {
                    State = Phase.Escaped;
                    Failure = FailureReason.Unhooked;
                    Warning = null;
                    return;
                }
            }
            int drain = Bands.Drain(Tension);
            Stamina -= dt * drain;
            if (Target.Behavior == FishBehavior.King)
            {
                double ratio = Stamina / MaxStamina;
                int phase = ratio > 2.0 / 3 ? 0 : ratio > 1.0 / 3 ? 1 : 2;
                if (phase != bossPhase)
                {
                    bossPhase = phase;
                    behaviorTime = 0;
                }
            }
            if (Stamina <= 0)
            {
                State = Phase.Caught;
                CatchCount++;
                Warning = null;
            }
        }
        if (State == Phase.Fighting)
            Warning = FishBehaviorMath.Warning(Target, behaviorTime, Stamina, MaxStamina, Bands.Drain(Tension), bossPhase,
                NightmareDifficulty.BehaviorPeriodScale(ModeProfile, Target));
    }

    static double Cycle(double t, double period)
    {
        if (period <= 0) return 0;
        double u = t / period % 1;
        return u < 0 ? u + 1 : u;
    }
}
