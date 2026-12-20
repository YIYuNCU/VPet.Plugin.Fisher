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
internal enum FailureReason { None, Early, Nibble, Late, Slack, Overload }

internal sealed class FishingRound
{
    public Guid Id { get; } = Guid.NewGuid();
    public FailureReason Failure { get; private set; }
    public Phase State { get; private set; }
    public double Tension { get; private set; }
    public double Stamina { get; private set; }
    public int CatchCount { get; private set; }
    public Landing Landing { get; private set; } = Landing.Any;
    public double CastPower { get; private set; } = .5;
    public bool BossEligible { get; private set; }
    public bool ForcedPity { get; private set; }
    public string Warning { get; private set; }
    private double remaining, slack, overload, elapsed, behaviorTime, accumulator;
    private int bossPhase;

    public FishDef Target { get; private set; }
    public int Grams { get; private set; }
    public double MaxStamina => Target == null ? 1 : FishDifficulty.Energy(Target, Grams);
    public ContentSnapshot Snapshot { get; private set; }
    public Bands Bands { get; private set; }
    public Waters Water { get; private set; }
    public bool Active => State is Phase.Waiting or Phase.Bite or Phase.Fighting or Phase.NoBite;
    public bool TestingBait => State == Phase.Waiting && remaining is > .5 and < 1.1;

    public void Cast(ContentSnapshot snapshot, Waters water, RodDef rod, Pool pool, Random rng, bool confirmed = false,
        Landing landing = Landing.Any, PityState pity = null, bool manual = false, double castPower = double.NaN)
    {
        ForcedPity = false;
        if (State != Phase.Ready || !(pool.CanStart || (confirmed && pool.Fit == Fit.Refused))) return;
        Snapshot = snapshot;
        Water = water;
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
        ForcedPity = pity != null && manual && weighted.Matches != null &&
            ((pity.Boss >= 300 && weighted.Matches.Any(m => m.Fish.Rank == 5)) ||
             (pity.Legendary >= 100 && weighted.Matches.Any(m => m.Fish.Rank >= 4)) ||
             (pity.Epic >= 30 && weighted.Matches.Any(m => m.Fish.Rank >= 3)));
        var pick = weighted.Choose(rng, pity, manual);
        Target = pick.Fish;
        Grams = FishDifficulty.RollGrams(Target, rng);
        BossEligible = water.BossAllowed;
        Bands = BandResolver.Resolve(Scene.From(water.SiteDef ?? snapshot.SiteAt(water.SiteId)), rod, Target, Grams);
        State = Phase.Waiting;
        remaining = pick.Wait(rng);
    }

    public void Press()
    {
        switch (State)
        {
            case Phase.NoBite: State = Phase.Retrieved; break;
            case Phase.Waiting:
                Failure = TestingBait ? FailureReason.Nibble : FailureReason.Early;
                State = Phase.Escaped;
                break;
            case Phase.Bite:
                State = Phase.Fighting;
                Tension = 45;
                Stamina = MaxStamina;
                slack = overload = elapsed = behaviorTime = accumulator = 0;
                bossPhase = 0;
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
            remaining -= seconds;
            if (remaining > 0) return;
            if (State == Phase.Waiting)
            {
                State = Phase.Bite;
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
            double pull;
            if (Target.Behavior == FishBehavior.Legacy)
                pull = basePull * (1 + Target.Amplitude * Math.Sin(Math.PI * elapsed));
            else
            {
                double u = Cycle(behaviorTime, Target.Period);
                var behavior = Target.Behavior == FishBehavior.King ? FishBehaviorMath.KingPhase(bossPhase) : Target.Behavior;
                pull = basePull * (1 + Target.Amplitude * FishBehaviorMath.Wave(behavior, u));
            }
            Tension = Math.Clamp(Tension + dt * ((held ? 26 : -32) + pull), 0, 100);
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
            Warning = FishBehaviorMath.Warning(Target, behaviorTime, Stamina, MaxStamina, Bands.Drain(Tension), bossPhase);
    }

    static double Cycle(double t, double period)
    {
        if (period <= 0) return 0;
        double u = t / period % 1;
        return u < 0 ? u + 1 : u;
    }
}
