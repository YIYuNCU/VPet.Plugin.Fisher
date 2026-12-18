using System;

namespace VPet.Plugin.Fisher;

internal enum DesktopClip { None, WaitA, WaitB, WaitC, ReelA, ReelB, ReelC, Land, Miss }
internal enum DesktopIntent { None, Reel, Land, Miss, Release }

// Pure desktop choreography. The host adapter only renders Clip and reports completion.
internal sealed class DesktopSequence
{
    public DesktopClip Clip { get; private set; }
    DesktopIntent intent;

    public bool Owned => Clip != DesktopClip.None;
    bool Wait => Clip is DesktopClip.WaitA or DesktopClip.WaitB or DesktopClip.WaitC;
    bool Reel => Clip is DesktopClip.ReelA or DesktopClip.ReelB or DesktopClip.ReelC;
    bool Result => Clip is DesktopClip.Land or DesktopClip.Miss;

    DesktopClip Change(DesktopClip next, DesktopIntent after = DesktopIntent.None)
    {
        if (next == DesktopClip.None)
        {
            Drop();
            return DesktopClip.None;
        }
        intent = after;
        if (Clip == next) return DesktopClip.None;
        Clip = next;
        return next;
    }

    public DesktopClip OnKey(string key)
    {
        switch (key)
        {
            case "cast":
                if (Clip == DesktopClip.None) return Change(DesktopClip.WaitA);
                return DesktopClip.None;
            case "reel":
                if (Wait) return Change(DesktopClip.WaitC, DesktopIntent.Reel);
                if (Clip == DesktopClip.None) return Change(DesktopClip.ReelA);
                return DesktopClip.None;
            case "land":
                if (Result) return DesktopClip.None;
                if (Reel) return Change(DesktopClip.ReelC, DesktopIntent.Land);
                if (Wait) return Change(DesktopClip.WaitC, DesktopIntent.Land);
                return DesktopClip.None;
            case "miss":
                if (Result) return DesktopClip.None;
                if (Reel) return Change(DesktopClip.ReelC, DesktopIntent.Miss);
                if (Wait) return Change(DesktopClip.WaitC, DesktopIntent.Miss);
                return DesktopClip.None;
            case "end":
            case "ready":
            case "closed":
                if (Reel) return Change(DesktopClip.ReelC, DesktopIntent.Release);
                if (Wait) return Change(DesktopClip.WaitC, DesktopIntent.Release);
                return DesktopClip.None;
            default:
                return DesktopClip.None;
        }
    }

    public DesktopClip OnFinished()
    {
        switch (Clip)
        {
            case DesktopClip.WaitA:
                Clip = DesktopClip.WaitB;
                return Clip;
            case DesktopClip.WaitB:
                return Clip;
            case DesktopClip.WaitC:
            case DesktopClip.ReelC:
            {
                var next = intent switch
                {
                    DesktopIntent.Reel => DesktopClip.ReelA,
                    DesktopIntent.Land => DesktopClip.Land,
                    DesktopIntent.Miss => DesktopClip.Miss,
                    _ => DesktopClip.None
                };
                var result = Change(next);
                if (next != DesktopClip.None && result == DesktopClip.None) return next;
                return result;
            }
            case DesktopClip.ReelA:
                Clip = DesktopClip.ReelB;
                return Clip;
            case DesktopClip.ReelB:
                return Clip;
            case DesktopClip.Land:
            case DesktopClip.Miss:
                Drop();
                return DesktopClip.None;
            default:
                return DesktopClip.None;
        }
    }

    public void Drop()
    {
        Clip = DesktopClip.None;
        intent = DesktopIntent.None;
    }
}
