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

internal enum Phase { Ready, Waiting, Bite, Fighting, Caught, Escaped, Broken }

internal sealed class FishingRound
{
    public Phase State { get; private set; }
    public double Tension { get; private set; }
    public double Stamina { get; private set; }
    public int CatchCount { get; private set; }
    private double remaining, slack, overload, elapsed;

    public Species Target { get; private set; }
    public Waters Water { get; private set; }
    public bool Active => State is Phase.Waiting or Phase.Bite or Phase.Fighting;
    public bool TestingBait => State == Phase.Waiting && remaining is > .5 and < 1.1;

    public void Cast(Waters water, Species target, double power)
    {
        if (Active) return;
        Target = target;
        Water = water;
        State = Phase.Waiting;
        remaining = Random.Shared.Next(5, 13) * (water.Weather == 1 ? .9 : 1) * (power < .35 ? .8 : 1);
    }

    public void Press()
    {
        switch (State)
        {
            case Phase.Waiting: State = Phase.Escaped; break;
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
        if (State is Phase.Waiting or Phase.Bite)
        {
            remaining -= seconds;
            if (remaining > 0) return;
            if (State == Phase.Waiting)
            {
                State = Phase.Bite;
                remaining = Target.Reaction * (Water.Site == 0 ? 1.3 : 1);
            }
            else State = Phase.Escaped;
            return;
        }
        // Fixed small steps keep threshold crossings stable on slow UI frames.
        while (State == Phase.Fighting && seconds > 0)
        {
            double dt = Math.Min(seconds, 0.01);
            seconds -= dt;
            elapsed += dt;
            double ratio = Stamina / Target.Energy;
            int stage = Target.Rank < 5 ? 0 : ratio switch { >.7 => 0, >.4 => 1, >.15 => 2, _ => 3 };
            double cycle = Math.Sin((3 + Target.Rank*.5 + Water.Site + stage)*elapsed);
            double pull = 6 + Target.Rank + stage + (5 + Target.Rank*2) * cycle;
            Tension = Math.Clamp(Tension + dt * ((held ? 26 : -32) + pull), 0, 100);
            slack = Tension < 10 ? slack + dt : 0;
            overload = Tension >= 100 ? overload + dt : 0;
            if (slack >= 1.5) State = Phase.Escaped;
            if (overload >= 0.5) State = Phase.Broken;
            if (Tension is >= 25 and <= 75)
                Stamina -= dt * (Water.Site == 1 ? .9 : 1) * (Tension is >= 40 and <= 60 ? 18 : 12);
            if (Stamina <= 0)
            {
                State = Phase.Caught;
                CatchCount++;
            }
        }
    }
}


