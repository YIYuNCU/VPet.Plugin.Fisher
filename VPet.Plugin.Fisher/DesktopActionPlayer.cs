using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Windows.Threading;
using VPet_Simulator.Core;
using VPet_Simulator.Windows.Interface;
using static VPet_Simulator.Core.GraphInfo;

namespace VPet.Plugin.Fisher;

// Plays the built-in desktop pet graphs through the host display pipeline.
// All calls are marshalled to the host dispatcher; stale frame callbacks are ignored by token.
internal sealed class DesktopActionPlayer : IDisposable
{
    static readonly HashSet<string> OurNames = new(StringComparer.OrdinalIgnoreCase)
        { "Fisher_Wait", "Fisher_Reel", "Fisher_Land", "Fisher_Miss" };

    readonly IMainWindow mw;
    readonly Func<string> currentPet;
    readonly ContentStore store;
    readonly Setting set;
    readonly DesktopSequence seq = new();
    readonly DispatcherTimer timer;
    string planKey;
    string planWait, planReel, planLand, planMiss;
    DesktopClip pendingClip = DesktopClip.None;
    DesktopClip shownClip = DesktopClip.None;
    int token;
    bool autoActive;
    bool disposed;

    public DesktopActionPlayer(IMainWindow main, Func<string> pet, ContentStore content, Setting settings)
    {
        mw = main;
        currentPet = pet;
        store = content;
        set = settings;
        timer = new DispatcherTimer(DispatcherPriority.Normal, mw.Dispatcher) { Interval = TimeSpan.FromMilliseconds(120) };
        timer.Tick += (_, _) => Tick();
    }

    void Run(Action action)
    {
        if (disposed || mw?.Dispatcher == null) return;
        if (mw.Dispatcher.CheckAccess()) action();
        else mw.Dispatcher.BeginInvoke(action);
    }

    public void OnManualKey(string key) => Run(() =>
    {
        if (disposed) return;
        var next = seq.OnKey(key);
        if (next != DesktopClip.None) Play(next);
        else if (!seq.Owned) { pendingClip = DesktopClip.None; StopTimerIfIdle(); }
    });

    public void OnSession(FishingSession session) => Run(() =>
    {
        if (disposed || session == null) return;
        bool active = session.Running && session.Pause == PauseReason.None;
        if (active == autoActive) return;
        autoActive = active;
        var next = seq.OnKey(active ? "cast" : "end");
        if (next != DesktopClip.None) Play(next);
    });

    public void OnWindowClosed(bool autoRunning) => Run(() =>
    {
        if (disposed || autoRunning) return;
        var next = seq.OnKey("closed");
        if (next != DesktopClip.None) Play(next);
    });

    public void Reset() => Run(() =>
    {
        if (disposed) return;
        autoActive = false;
        seq.Drop();
        pendingClip = DesktopClip.None;
        shownClip = DesktopClip.None;
        token++;
        timer.Stop();
        if (HostStillOurs()) mw.Main?.DisplayToNomal();
    });

    void Play(DesktopClip clip)
    {
        if (disposed) return;
        if (clip == DesktopClip.None)
        {
            pendingClip = DesktopClip.None;
            Release();
            return;
        }
        pendingClip = clip;
        Attempt();
    }

    void Attempt()
    {
        if (disposed) return;
        if (!seq.Owned)
        {
            pendingClip = DesktopClip.None;
            StopTimerIfIdle();
            return;
        }
        if (pendingClip == DesktopClip.None)
        {
            if (shownClip != DesktopClip.None && !HostStillOurs()) DropFromHost();
            return;
        }
        if (!CanOwn())
        {
            seq.Drop();
            pendingClip = DesktopClip.None;
            shownClip = DesktopClip.None;
            StopTimerIfIdle();
            return;
        }
        var clip = pendingClip;
        var graph = FindGraph(clip);
        if (graph == null || graph.IsFail)
        {
            bool wasOurs = HostStillOurs();
            seq.Drop();
            pendingClip = DesktopClip.None;
            shownClip = DesktopClip.None;
            token++;
            StopTimerIfIdle();
            if (wasOurs) mw.Main?.DisplayToNomal();
            return;
        }
        if (!graph.IsReady)
        {
            if (!timer.IsEnabled) timer.Start();
            return;
        }
        pendingClip = DesktopClip.None;
        shownClip = clip;
        var my = ++token;
        if (!timer.IsEnabled) timer.Start();
        mw.Main.Display(graph, () => OnEnded(my));
    }

    void OnEnded(int endedToken)
    {
        if (disposed || endedToken != token) return;
        if (!seq.Owned) { Release(); return; }
        if (!HostStillOurs()) { DropFromHost(); return; }
        var next = seq.OnFinished();
        if (next == DesktopClip.None) Release();
        else Play(next);
    }

    void Tick()
    {
        if (disposed) { timer.Stop(); return; }
        if (!seq.Owned) { pendingClip = DesktopClip.None; timer.Stop(); return; }
        if (pendingClip != DesktopClip.None)
        {
            Attempt();
            if (!seq.Owned) timer.Stop();
            return;
        }
        if (shownClip != DesktopClip.None && !HostStillOurs()) DropFromHost();
    }

    void DropFromHost()
    {
        seq.Drop();
        pendingClip = DesktopClip.None;
        shownClip = DesktopClip.None;
        token++;
        timer.Stop();
    }

    void Release()
    {
        pendingClip = DesktopClip.None;
        shownClip = DesktopClip.None;
        token++;
        bool ours = HostStillOurs();
        seq.Drop();
        if (ours) mw.Main?.DisplayToNomal();
        StopTimerIfIdle();
    }

    bool CanOwn()
    {
        if (mw?.Main == null || mw.Core?.Graph == null) return false;
        RefreshPlan();
        if (string.IsNullOrEmpty(planWait)) return false;
        if (mw.Main.State != Main.WorkingState.Nomal) return false;
        if (mw.Core.Save?.Mode == IGameSave.ModeType.Ill) return false;
        if (HostStillOurs()) return true;
        var type = mw.Main.DisplayType?.Type;
        return type == GraphInfo.GraphType.Default || type == GraphInfo.GraphType.Idel;
    }

    bool HostStillOurs()
    {
        var info = mw?.Main?.DisplayType;
        if (info == null || info.Type != GraphInfo.GraphType.Common) return false;
        if (OurNames.Contains(info.Name)) return true;
        RefreshPlan();
        return Same(info.Name, planWait) || Same(info.Name, planReel) || Same(info.Name, planLand) || Same(info.Name, planMiss);
    }

    static bool Same(string a, string b) => !string.IsNullOrEmpty(a) && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    void RefreshPlan()
    {
        string pet = currentPet?.Invoke() ?? "";
        var data = store?.Current;
        var selected = data == null ? null : ActionProtocol.Select(data.Animations, pet, set?.PreferredAction(pet) ?? "");
        if (selected?.PetId != pet) selected = null;
        string key = pet + "|" + (data?.Version ?? "") + "|" + (selected?.Id ?? "");
        if (key == planKey) return;
        planKey = key;
        planWait = planReel = planLand = planMiss = null;
        if (selected == null)
        {
            if (pet != "vup") return;
            planWait = "Fisher_Wait";
            planReel = "Fisher_Reel";
            planLand = "Fisher_Land";
            planMiss = "Fisher_Miss";
            return;
        }
        planWait = ExternalGraph(selected, "wait", true);
        planReel = ExternalGraph(selected, "reel", true);
        planLand = ExternalGraph(selected, "land", false);
        planMiss = ExternalGraph(selected, "miss", false);
    }

    string ExternalGraph(AnimationDef def, string key, bool group)
    {
        if (!def.Actions.TryGetProperty(key, out var clip) ||
            !clip.TryGetProperty("desktopGraph", out var graphName)) return null;
        string name = graphName.GetString();
        if (string.IsNullOrWhiteSpace(name)) return null;
        var graph = mw.Core?.Graph;
        if (graph == null) return null;
        if (group)
        {
            var a = graph.FindGraph(name, AnimatType.A_Start, IGameSave.ModeType.Nomal);
            var b = graph.FindGraph(name, AnimatType.B_Loop, IGameSave.ModeType.Nomal);
            var c = graph.FindGraph(name, AnimatType.C_End, IGameSave.ModeType.Nomal);
            if (a == null || b == null || c == null) return null;
            if (!Valid(a, name) || !Valid(b, name) || !Valid(c, name)) return null;
            return name;
        }
        var s = graph.FindGraph(name, AnimatType.Single, IGameSave.ModeType.Nomal);
        return s != null && Valid(s, name) ? name : null;
    }

    static bool Valid(IGraph graph, string name) =>
        graph.GraphInfo.Type == GraphInfo.GraphType.Common &&
        string.Equals(graph.GraphInfo.Name, name, StringComparison.OrdinalIgnoreCase);

    IGraph FindGraph(DesktopClip clip)
    {
        RefreshPlan();
        (string Name, AnimatType Animat) target = clip switch
        {
            DesktopClip.WaitA => (planWait, AnimatType.A_Start),
            DesktopClip.WaitB => (planWait, AnimatType.B_Loop),
            DesktopClip.WaitC => (planWait, AnimatType.C_End),
            DesktopClip.ReelA => (planReel, AnimatType.A_Start),
            DesktopClip.ReelB => (planReel, AnimatType.B_Loop),
            DesktopClip.ReelC => (planReel, AnimatType.C_End),
            DesktopClip.Land => (planLand, AnimatType.Single),
            DesktopClip.Miss => (planMiss, AnimatType.Single),
            _ => (null, AnimatType.Single)
        };
        if (string.IsNullOrEmpty(target.Name)) return null;
        // Happy/Nomal/PoorCondition all use the single Nomal asset set for now.
        return mw.Core?.Graph?.FindGraph(target.Name, target.Animat, IGameSave.ModeType.Nomal);
    }

    void StopTimerIfIdle()
    {
        if (!seq.Owned && pendingClip == DesktopClip.None && timer.IsEnabled) timer.Stop();
    }

    public void Dispose()
    {
        disposed = true;
        timer.Stop();
    }
}
