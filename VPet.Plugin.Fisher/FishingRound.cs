using System;

namespace VPet.Plugin.Fisher;

public record FishInstance(Guid Id, string SpeciesId, int Grams, DateTimeOffset CaughtAt, bool Shiny);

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
    private double remaining, slack, overload, elapsed, accumulator;

    public FishDef Target { get; private set; }
    public ContentSnapshot Snapshot { get; private set; }
    public Bands Bands { get; private set; }
    public Waters Water { get; private set; }
    public bool Active => State is Phase.Waiting or Phase.Bite or Phase.Fighting or Phase.NoBite;
    public bool TestingBait => State == Phase.Waiting && remaining is > .5 and < 1.1;

    public void Cast(ContentSnapshot snapshot, Waters water, RodDef rod, Pool pool, Random rng, bool confirmed = false)
    {
        if (State != Phase.Ready || !(pool.CanStart || (confirmed && pool.Fit == Fit.Refused))) return;
        Snapshot = snapshot;
        Water = water;
        if (!pool.CanStart)
        {
            State = Phase.NoBite;
            remaining = 30;
            return;
        }
        var pick = pool.Choose(rng);
        Target = pick.Fish;
        Bands = BandResolver.Resolve(Scene.At(water.Site), rod, Target);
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
                Stamina = Target.Energy;
                slack = overload = elapsed = 0;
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
        // Fixed small steps keep threshold crossings stable on slow UI frames.
        accumulator += seconds;
        const double dt = .01;
        while (State == Phase.Fighting && accumulator >= dt-1e-10)
        {
            accumulator -= dt;
            elapsed += dt;
            double pull = Target.PullSpeed * Scene.At(Water.Site).Pull * (1+.25*Math.Sin(Math.PI*elapsed));
            Tension = Math.Clamp(Tension + dt * ((held ? 26 : -32) + pull), 0, 100);
            slack = Tension < 10 ? slack + dt : 0;
            overload = Tension >= 100 ? overload + dt : 0;
            if (slack >= 1.5) State = Phase.Escaped;
            if (overload >= 0.5) State = Phase.Broken;
            if (!Active)
            {
                Failure = State == Phase.Broken ? FailureReason.Overload : FailureReason.Slack;
                return;
            }
            Stamina -= dt * (Water.Site == 1 ? .9 : 1) * Bands.Drain(Tension);
            if (Stamina <= 0)
            {
                State = Phase.Caught;
                CatchCount++;
            }
        }
    }
}


