using System;
using VPet.Plugin.Fisher;

static class DesktopTests
{
    static void Expect(DesktopClip actual, DesktopClip expected, string step)
    {
        if (actual != expected) throw new Exception($"Desktop {step}: {actual} != {expected}");
    }

    public static void Run()
    {
        var s = new DesktopSequence();
        Expect(s.OnKey("cast"), DesktopClip.WaitA, "cast");
        Expect(s.OnFinished(), DesktopClip.WaitB, "wait A->B");
        Expect(s.OnFinished(), DesktopClip.WaitB, "wait B loop");
        Expect(s.OnKey("nibble"), DesktopClip.None, "nibble ignored");
        Expect(s.OnKey("hook"), DesktopClip.None, "bite hook ignored");
        Expect(s.OnKey("reel"), DesktopClip.WaitC, "reel transition");
        Expect(s.OnFinished(), DesktopClip.ReelA, "reel A");
        Expect(s.OnFinished(), DesktopClip.ReelB, "reel B");
        Expect(s.OnFinished(), DesktopClip.ReelB, "reel B loop");
        Expect(s.OnKey("land"), DesktopClip.ReelC, "land transition");
        Expect(s.OnFinished(), DesktopClip.Land, "land single");
        Expect(s.OnFinished(), DesktopClip.None, "land release");
        if (s.Owned) throw new Exception("Desktop land still owned");

        s = new DesktopSequence();
        Expect(s.OnKey("cast"), DesktopClip.WaitA, "early cast");
        Expect(s.OnFinished(), DesktopClip.WaitB, "early wait B");
        Expect(s.OnKey("miss"), DesktopClip.WaitC, "early miss C");
        Expect(s.OnFinished(), DesktopClip.Miss, "early miss single");
        Expect(s.OnFinished(), DesktopClip.None, "early release");

        s = new DesktopSequence();
        s.OnKey("cast"); s.OnFinished(); s.OnKey("reel"); s.OnFinished(); s.OnFinished();
        Expect(s.Clip, DesktopClip.ReelB, "reel loop");
        Expect(s.OnKey("miss"), DesktopClip.ReelC, "reel miss C");
        Expect(s.OnFinished(), DesktopClip.Miss, "reel miss single");
        Expect(s.OnFinished(), DesktopClip.None, "reel miss release");

        s = new DesktopSequence();
        s.OnKey("cast"); s.OnFinished();
        Expect(s.OnKey("end"), DesktopClip.WaitC, "retrieve C");
        Expect(s.OnFinished(), DesktopClip.None, "retrieve release");

        s = new DesktopSequence();
        s.OnKey("cast"); s.OnFinished();
        Expect(s.OnKey("closed"), DesktopClip.WaitC, "close C");
        Expect(s.OnKey("closed"), DesktopClip.None, "close no duplicate C");
        Expect(s.OnFinished(), DesktopClip.None, "close release");

        s = new DesktopSequence();
        s.OnKey("cast"); s.OnFinished(); s.OnKey("reel"); s.OnFinished(); s.OnFinished(); s.OnKey("land"); s.OnFinished();
        Expect(s.Clip, DesktopClip.Land, "land active");
        Expect(s.OnKey("ready"), DesktopClip.None, "ready keeps single");
        Expect(s.OnFinished(), DesktopClip.None, "land done");
    }
}
