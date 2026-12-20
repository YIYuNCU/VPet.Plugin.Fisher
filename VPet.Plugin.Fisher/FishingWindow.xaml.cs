using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using LinePutScript.Localization.WPF;
using Microsoft.Web.WebView2.Core;
using VPet_Simulator.Windows.Interface;

namespace VPet.Plugin.Fisher;

public partial class FishingWindow : Window
{
    const string Url = "https://fisher.example/index.html";
    readonly DispatcherTimer watchdog = new() { Interval = TimeSpan.FromSeconds(25) };
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly CancellationTokenSource startCancel = new();
    readonly FishingSession session;
    CoreWebView2 attachedView;
    Guid viewId;
    long revision;
    string pageActionsKey;
    int shownCount = -1;
    bool shownUnsaved;
    Guid RoundId => session.Running ? session.RoundId : round.Id;
    static bool loaderSet;
    static Task<CoreWebView2Environment> sharedEnvironment;
    static long lastDisposed;
    const int ReopenSettleMs = 1000;
    FishingRound round => session.Manual;
    bool closed, failed, ready, held, paused, disposed;
    double previous, unlock, castStart, power;
    Landing castLanding = Landing.Mid;
    string uiNotice = "";
    string SiteId => Data.SiteAt(session.SiteId) != null ? session.SiteId : Data.SiteIds[0];
    int SiteIndex => Math.Max(0, Data.SiteIndex(SiteId));
    long minute = -1;
    readonly ContentStore store;
    readonly Setting settings;
    readonly Func<string> currentPet;
    internal ActionProtocol Actions { get; } = new();
    internal event Action<string> ActionEmitted;
    void Emit(string key)
    {
        string pet=currentPet?.Invoke() ?? "";
        bool changed=Actions.Current?.Action!=key || Actions.Current?.PetId!=pet;
        Actions.Emit(Data,pet,settings.PreferredAction(pet),key);
        if(changed) ActionEmitted?.Invoke(key);
    }
    string ActionKey => round.State switch
    {
        Phase.Ready => held ? "charge" : "ready",
        Phase.Waiting => round.TestingBait ? "nibble" : "wait",
        Phase.NoBite => "wait", Phase.Bite => "hook", Phase.Fighting => "reel",
        Phase.Caught => "land", Phase.Retrieved => "end", _ => "miss"
    };
    ContentSnapshot Data => store.Current;
    RodDef Rod => Data.Rods.FirstOrDefault(r=>r.Id == settings.Rod) ?? Data.Rods[0];
    Waters? confirmation;
    internal bool Idle => !session.Running && !held && confirmation == null && round.State == Phase.Ready;
    static string Text(LocalName name) => name.Text(LocalizeCore.CurrentCulture ?? "zh-Hans", s=>s.Translate());
    static object SiteLayout(SiteDef site)
    {
        var (petals, color) = site.Id switch
        {
            "coast" => (0, ""),
            "creek" => (16, "#eb6a26dd"),
            _ => (16, "#ffccdbd9")
        };
        return new
        {
            id = site.Id, petPlace = new[] { site.PetPlaceX, site.PetPlaceY }, petOffset = site.PetOffset,
            showTide = site.ShowTide, petalCount = petals, petalColor = color
        };
    }
    object result;
    string reason = "";
    double Now => clock.Elapsed.TotalSeconds;
    CoreWebView2 View => Browser.CoreWebView2;
    static readonly string[] Ranks = { "普通", "优秀", "稀有", "史诗", "传说", "鱼王" };
    static readonly string[] Weather = { "晴天", "多云", "小雨", "大雨", "大雾", "特殊天气" };
    static readonly string[] PageActionKeys = ["ready","charge","cast","wait","nibble","hook","reel","land","miss","end"];
    void SendActions()
    {
        if (!ready || closed) return;
        string pet=currentPet == null ? "vup" : currentPet();
        var selected=ActionProtocol.Select(Data.Animations,pet,settings.PreferredAction(pet));
        if (selected?.PetId!=pet) selected=null;
        string key=pet+"|"+Data.Version+"|"+(selected?.Id ?? "");
        if (key==pageActionsKey) return;
        pageActionsKey=key;
        if (selected==null)
        {
            Post(new { type="actions", pet, mode=pet=="vup" ? "builtin" : "none" });
            return;
        }
        var actions=new System.Collections.Generic.Dictionary<string,object>();
        foreach (var action in PageActionKeys)
        {
            if (!selected.Actions.TryGetProperty(action,out _)) continue;
            var clip=Actions.Resolve(selected,pet,action);
            if (clip==null) continue;
            actions[action]=new { frames=clip.Frames.Select(f=>new {
                src=f.Resource, ms=f.Ms, feet=new[]{f.FeetX,f.FeetY}, tip=new[]{f.TipX,f.TipY}
            }) };
        }
        Post(new { type="actions", pet, mode="external", builtinFallback=pet=="vup", actions });
    }
    static readonly string[] ExtraLabels = ["钓竿","收竿","更换鱼饵","仍然抛竿","当前场地和时段，使用【{0}】咬钩率为 0%。","已收竿","请选择鱼饵","基础容错","未安装的鱼种",
        "鱼篓","锁定","解锁","旧档","手动","自动","按时间","按重量","按鱼种","超出容量，仅限制新增","鱼篓已满，请先整理鱼篓。",
        "日记","远游渔记","跳过对话","当前章节","章节目标","章节进度","区域探索","旅途收集","传闻","回顾","信物","明信片","称号","航线图",
        "已获得","未获得","已完成","未完成","已遭遇","已首获","未遭遇","钓法提示","生态线索","重量纪录","首次捕获","获得奖励","暂无记录","暂无传闻","首卷原生","本地名册",
        "钓鱼模式","剧情模式","简单模式","困难模式","噩梦模式","自定义模式","剧情","简单","困难","噩梦","自定义",
        "候鱼时间","最短候鱼时间（秒）","最长候鱼时间（秒）","脱钩基础值","自定义脱钩基础值","试探上限","不限","允许自动钓鱼","禁止自动钓鱼","当前钓鱼模式不支持自动钓鱼",
        "脱钩风险","精准刺鱼","浅钩","应用自定义设置","0 · 无脱钩（剧情）","8 · 轻度（简单）","16 · 中度（困难）","26 · 极高（噩梦）"];
    static readonly string[] Labels = { "收起", "关闭", "钓鱼成功", "鱼儿跑了", "抛竿力度", "新纪录", "收线中", "鱼儿在试探", "钓场", "鱼饵", "闪光", "青竹竿", "未发现", "抛竿", "等一等", "提竿！", "按住收线", "鱼体力", "鱼线张力", "按住蓄力，松开抛竿。", "浮漂下沉再提竿。", "咬钩了，快提竿！", "绿色最佳，黄色有效，红色危险。", "图鉴", "已收集", "渔获", "渔获未保存" };

    public FishingWindow() : this(new ContentStore(), new Setting())
    {
        store.Refresh(FisherPlugin.PacksRoot, null, true);
    }

    internal FishingWindow(ContentStore content, Setting set, Func<string> pet = null, FishingSession shared = null)
    {
        currentPet = pet;
        store = content;
        settings = set;
        InitializeComponent();
        store.Changed += OnContent;
        session = shared ?? new FishingSession(store, null, null, null, () => settings.TestFixture);
        session.ConfigureMode(settings.ModeConfig());
        session.Changed += OnSession;
        watchdog.Tick += OnTimeout;
        ContentRendered += Start;
        timer.Tick += OnTick;
        Deactivated += (_, _) => CancelInput();
        StateChanged += (_, _) => UpdateVisibility();
        IsVisibleChanged += (_, _) => UpdateVisibility();
        Activated += (_, _) => { if (ready && !closed) SendTheme(); };
        Closed += (_, _) =>
        {
            closed = true;
            Actions.Cancel();
            ActionEmitted = null;
            store.Changed -= OnContent;
            session.Changed -= OnSession;
            ClearWindowFocus();
            StopBrowser();
            ReleaseWindowTree();
            session.ResetManual();
        };
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel) return;
        closed = true;
        ClearWindowFocus();
        StopBrowser();
    }

    void ClearWindowFocus()
    {
        FocusManager.SetFocusedElement(this, null);
        if (IsKeyboardFocusWithin || ReferenceEquals(Keyboard.FocusedElement, this) ||
            (Keyboard.FocusedElement is DependencyObject focused && Window.GetWindow(focused) == this))
            Keyboard.ClearFocus();
    }

    void ReleaseWindowTree()
    {
        BindingOperations.ClearAllBindings(this);
        BindingOperations.ClearAllBindings(Notice);
        ClearValue(BackgroundProperty);
        Notice.ClearValue(TextBlock.ForegroundProperty);
        if (Content is Panel root)
        {
            Content = null;
            if (UIElementAutomationPeer.FromElement(Notice)?.GetParent() != null)
                new FrameworkElementAutomationPeer(root).GetChildren();
        }
        UIElementAutomationPeer.FromElement(this)?.ResetChildrenCache();
    }

    static void BlockNewWindow(object sender, CoreWebView2NewWindowRequestedEventArgs e) => e.Handled = true;
    static void DenyPermission(object sender, CoreWebView2PermissionRequestedEventArgs e) => e.State = CoreWebView2PermissionState.Deny;
    static void CancelDownload(object sender, CoreWebView2DownloadStartingEventArgs e) => e.Cancel = true;

    void OnSession()
    {
        if (!ready || closed || paused) return;
        if (shownCount != session.Journal.Inventory.Count || !session.Running || shownUnsaved != session.Unsaved) SendInfo();
        SendAuto();
    }

    void OnContent()
    {
        if (!ready || closed) return;
        SendInfo(); Send();
    }

    void OnTick(object sender, EventArgs args) => Step();
    void OnTimeout(object sender, EventArgs args) => Fail();

    void StopBrowser()
    {
        if (disposed) return;
        disposed = true;
        ready = held = false;
        try { startCancel.Cancel(); } catch (ObjectDisposedException) { }
        startCancel.Dispose();
        watchdog.Stop();
        timer.Stop();
        watchdog.Tick -= OnTimeout;
        timer.Tick -= OnTick;
        ContentRendered -= Start;
        var view = attachedView;
        attachedView = null;
        try { view ??= Browser.CoreWebView2; } catch (ObjectDisposedException) { }
        if (view != null)
        {
            view.NavigationStarting -= Navigating;
            view.NavigationCompleted -= Navigated;
            view.NewWindowRequested -= BlockNewWindow;
            view.PermissionRequested -= DenyPermission;
            view.DownloadStarting -= CancelDownload;
            view.ProcessFailed -= ProcessFailed;
            view.WebMessageReceived -= Receive;
            view.WebResourceRequested -= Resource;
        }
        if (BrowserHost.Parent is Panel panel) panel.Children.Remove(BrowserHost);
        // UI Automation can keep the HWND peer alive after Dispose. Rebuild its parent
        // on the detached host so it no longer points back to the window peer.
        if (UIElementAutomationPeer.FromElement(Browser)?.GetParent() != null)
            new FrameworkElementAutomationPeer(BrowserHost).GetChildren();
        Browser.Dispose();
        // WebView2 tears down its browser process with the last controller. Creating the
        // next controller before that handoff finishes can stall rapid close/reopen cycles.
        Interlocked.Exchange(ref lastDisposed, Environment.TickCount64);
    }

    void Navigating(object sender, CoreWebView2NavigationStartingEventArgs e)
    {
        e.Cancel = e.Uri != Url;
        if (e.Cancel || !ready) return;
        CancelInput();
        ready = false;
        timer.Stop();
        watchdog.Start();
    }

    void Navigated(object sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (!e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled) Fail();
    }

    void ProcessFailed(object sender, CoreWebView2ProcessFailedEventArgs e)
    {
        if (e.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited) Fail();
    }

    void UpdateVisibility()
    {
        if (!ready || closed) return;
        paused = !IsVisible || WindowState == WindowState.Minimized;
        previous = Now;
        if (paused)
        {
            timer.Stop();
            CancelInput();
        }
        else { timer.Start(); SendInfo(); SendAuto(); }
        Post(new { type="visibility", paused });
    }

    async void Start(object sender, EventArgs args)
    {
        ContentRendered -= Start;
        if (closed || failed || disposed) return;
        var cancel = startCancel.Token;
        watchdog.Start();
        try
        {
            string plugin = Path.GetDirectoryName(typeof(FishingWindow).Assembly.Location);
            if (!loaderSet)
            {
                var arch = Environment.Is64BitProcess ? "win-x64" : "win-x86";
                try { CoreWebView2Environment.SetLoaderDllFolderPath(Path.Combine(plugin,"runtimes",arch,"native")); }
                catch (InvalidOperationException) { /* Another plugin already initialized the loader. */ }
                loaderSet = true;
            }
            // One environment per plugin, with separate disposable controls for each window.
            if (sharedEnvironment == null || sharedEnvironment.IsFaulted || sharedEnvironment.IsCanceled)
                sharedEnvironment = CoreWebView2Environment.CreateAsync(null, Path.Combine(ExtensionValue.GetMODStorage("Fisher"),"WebView2"));
            var env = await sharedEnvironment;
            if (closed || failed) return;
            var settle = ReopenSettleMs - (Environment.TickCount64 - Interlocked.Read(ref lastDisposed));
            if (settle > 0) await Task.Delay((int)settle, cancel);
            if (closed || failed) return;
            await Browser.EnsureCoreWebView2Async(env);
            if (closed || failed)
            {
                Interlocked.Exchange(ref lastDisposed, Environment.TickCount64);
                return;
            }
            var view = View;
            attachedView = view;
            view.Settings.AreHostObjectsAllowed = false;
            view.Settings.AreDevToolsEnabled = false;
            view.Settings.AreDefaultContextMenusEnabled = false;
            view.Settings.IsZoomControlEnabled = false;
            view.Settings.AreBrowserAcceleratorKeysEnabled = false;
            view.NavigationStarting += Navigating;
            view.NavigationCompleted += Navigated;
            view.NewWindowRequested += BlockNewWindow;
            view.PermissionRequested += DenyPermission;
            view.DownloadStarting += CancelDownload;
            view.ProcessFailed += ProcessFailed;
            view.WebMessageReceived += Receive;
            view.AddWebResourceRequestedFilter("https://assets.fisher.example/*", CoreWebView2WebResourceContext.All);
            view.WebResourceRequested += Resource;
            view.SetVirtualHostNameToFolderMapping("fisher.example", Path.Combine(plugin,"Web"), CoreWebView2HostResourceAccessKind.DenyCors);
            view.Navigate(Url);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Debug.WriteLine(e.GetType().Name); if (!closed) Fail(); }
    }

    void Resource(object sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        var key = new Uri(e.Request.Uri).AbsolutePath.TrimStart('/');
        var image = Data.OpenImage(key);
        e.Response = View.Environment.CreateWebResourceResponse(image, image == null ? 404 : 200,
            image == null ? "Not Found" : "OK", "Content-Type: image/png\r\nCache-Control: no-store");
    }

    void Fail()
    {
        if (closed || failed) return;
        Actions.Cancel();
        ActionEmitted?.Invoke("closed");
        failed = true;
        StopBrowser();
        Notice.Text = "无法打开钓场，请检查 WebView2 运行时及模组文件。".Translate();
    }

    void Receive(object sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (closed || failed || e.Source != Url) return;
        var message = e.WebMessageAsJson;
        if (message.Length > 8192 || !message.StartsWith('"')) return;
        if (message == "\"ready\"")
        {
            if (ready) return;
            watchdog.Stop();
            viewId = Guid.NewGuid();
            ready = true;
            SendTheme();
            Post(new { type="init", sites=Data.SiteDefs.Select(s=>Text(s.Name)).ToArray(),
                siteIds=Data.SiteIds.ToArray(), siteNames=Data.SiteDefs.Select(s=>Text(s.Name)).ToArray(),
                siteImages=Data.SiteDefs.Select(s=>s.Image).ToArray(),
                siteLayouts=Data.SiteDefs.Select(SiteLayout).ToArray(),
                siteId=SiteId,
                labels=Labels.Concat(ExtraLabels).Concat(AutoLabels).Concat(ShopLabels).ToDictionary(s=>s,s=>s.Translate()),
                duration=settings.Duration, rareNotice=settings.RareNotice,
                showChargePercent=settings.ShowChargePercent, chargeColorHint=settings.ChargeColorHint,
                showOperationHints=settings.ShowOperationHints, showPredictionRing=settings.ShowPredictionRing,
                reduceMotion=settings.ReduceMotion, highContrastHints=settings.HighContrastHints,
                soundEnabled=settings.SoundEnabled, soundVolume=settings.SoundVolume,
                fishingMode=settings.FishingModeName, customWaitMin=settings.CustomWaitMin,
                customWaitMax=settings.CustomWaitMax, customUnhookBase=settings.CustomUnhookBase });
            SendActions();
            Send(); UpdateVisibility();
            return;
        }
        if (!ready) return;
        var parts = JsonSerializer.Deserialize<string>(message).Split(' ',3);
        if (parts.Length != 3 || parts[0] != viewId.ToString() || parts[1] != RoundId.ToString()) return;
        var cmd = parts[2];
        if (cmd == "error") { Fail(); return; }
        if (paused) return;
        if (cmd.StartsWith("storyseen ", StringComparison.Ordinal))
        {
            var fields = cmd.Split(' ');
            if (fields.Length == 3 && fields[1].Length > 0 && fields[2] is "0" or "1")
            {
                session.MarkStoryEventSeen(fields[1], fields[2] == "1");
                SendInfo();
            }
            return;
        }
        bool pausedAuto = session.Running && session.Pause != PauseReason.None;
        if (session.Running)
        {
            if (cmd == "stop") session.Stop();
            if (cmd == "pause") session.PauseByUser();
            if (cmd == "resume") session.Resume();
            bool replenish = cmd.StartsWith("sell ", StringComparison.Ordinal) ||
                cmd.StartsWith("buyrod ", StringComparison.Ordinal) ||
                cmd.StartsWith("buybait ", StringComparison.Ordinal) ||
                cmd.StartsWith("repairrod ", StringComparison.Ordinal) ||
                cmd == "repairdevice" || cmd == "claimbread" || cmd.StartsWith("claimbait ", StringComparison.Ordinal) || cmd.StartsWith("lock ", StringComparison.Ordinal);
            if (cmd == "stop" || cmd == "pause" || cmd == "resume" || !pausedAuto || !replenish) return;
        }
        switch (cmd)
        {
            case "down": Input(true); return;
            case "up": Input(false); return;
            case "cancel": CancelInput(); return;
            case "force":
                if (confirmation != null && Step() && confirmation != null) { TryCast(true); Send(); }
                return;
            case "close":
                if (!round.Active && round.State!=Phase.Ready)
                {
                    Emit("end");
                    Actions.Cancel();
                    held=false; unlock=Now+.35; reason=""; result=null;
                    session.ResetManual();
                    SendInfo(); Send();
                }
                return;
        }
        if (!Idle && !pausedAuto) return;
        if (cmd.Length > 4096) return;
        void Trade(TradeResult result,string done,bool income=false)
        {
            uiNotice = result.Ok ? done.Translate() + (result.Amount > 0 ? (income ? " +" : " -") + result.Amount : "") : result.Error.Translate();
            SendInfo();
        }
        if (cmd.StartsWith("sell ",StringComparison.Ordinal))
        {
            var ids = new System.Collections.Generic.List<Guid>();
            foreach (var part in cmd[5..].Split(',',StringSplitOptions.RemoveEmptyEntries))
                if (Guid.TryParse(part, out var fishId)) ids.Add(fishId); else return;
            Trade(session.Sell(ids), "出售成功", true);
            return;
        }
        if (cmd.StartsWith("buyrod ",StringComparison.Ordinal))
        {
            Trade(session.BuyRod(cmd[7..]), "购买成功");
            return;
        }
        if (cmd.StartsWith("buybait ",StringComparison.Ordinal))
        {
            Trade(session.BuyBait(cmd[8..]), "购买成功");
            return;
        }
        if (cmd.StartsWith("repairrod ",StringComparison.Ordinal))
        {
            Trade(session.RepairRod(cmd[10..]), "修理完成");
            return;
        }
        if (cmd == "repairdevice")
        {
            Trade(session.RepairDevice(), "修理完成");
            return;
        }
        if (cmd == "claimbread")
        {
            Trade(session.ClaimBread(), "领取成功", true);
            return;
        }
        if (cmd.StartsWith("claimbait ", StringComparison.Ordinal))
        {
            Trade(session.ClaimFreeBait(cmd[10..]), "领取成功", true);
            return;
        }
        if (cmd.StartsWith("auto ",StringComparison.Ordinal))
        {
            var fields = cmd.Split(' ');
            if (fields.Length != 3 || fields[1] is not ("0" or "15" or "30" or "60") || fields[2] is not ("0" or "1")) return;
            settings.Duration = fields[1];
            settings.RareNotice = fields[2] == "1";
            session.Start(settings.Bait,int.Parse(fields[1]),settings.RareNotice,Rod.Id);
            if (!session.Running) SendAuto();
            return;
        }
        string[] choice = cmd.Split(' ',2);
        if (choice.Length != 2) return;
        string id = choice[1];
        if (choice[0] == "lock")
        {
            var fields = cmd.Split(' ');
            if (fields.Length == 3 && Guid.TryParse(fields[1], out var fishId) && fields[2] is "0" or "1")
            {
                session.SetLocked(fishId, fields[2] == "1");
                SendInfo();
            }
            return;
        }
        if (session.Running) return;
        if (choice[0]=="site" && Data.SiteIds.Contains(id))
        {
            if (!session.SiteUnlocked(id)) { uiNotice = "钓场尚未解锁".Translate(); SendInfo(); return; }
            session.SiteId = id; uiNotice = "";
        }
        else if (choice[0]=="bait" && Data.Baits.Any(b=>b.Id==id)) { settings.Bait=id; uiNotice = ""; }
        else if (choice[0]=="rod" && Data.Rods.Any(r=>r.Id==id))
        {
            if (!session.RodSelectable(id)) { uiNotice = "尚未拥有该钓竿".Translate(); SendInfo(); return; }
            settings.Rod=id; uiNotice = "";
        }
        else if (choice[0]=="mode")
        {
            var mode = FishingModeConfig.ParseMode(id);
            settings.FishingMode = mode;
            session.ConfigureMode(settings.ModeConfig());
            uiNotice = "";
            NotifySettingsChanged();
            return;
        }
        else if (choice[0]=="custom")
        {
            var partsCustom = id.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (partsCustom.Length != 3 ||
                !int.TryParse(partsCustom[0], out int cMin) ||
                !int.TryParse(partsCustom[1], out int cMax) ||
                !int.TryParse(partsCustom[2], out int cUnhook)) return;
            var cfg = new FishingModeConfig(FishingMode.Custom, cMin, cMax, cUnhook).Normalized();
            settings.FishingMode = FishingMode.Custom;
            settings.CustomWaitMin = cfg.CustomWaitMin;
            settings.CustomWaitMax = cfg.CustomWaitMax;
            settings.CustomUnhookBase = cfg.CustomUnhookBase;
            session.ConfigureMode(cfg);
            uiNotice = "";
            NotifySettingsChanged();
            return;
        }
        else return;
        SendInfo();
    }

    void CancelInput()
    {
        if ((!held && confirmation==null) || !ready || closed) return;
        uiNotice = "";
        held=false; confirmation=null;
        Actions.Cancel();
        if (Idle) store.Publish();
        Send();
    }

    void Input(bool down)
    {
        if (Now<unlock || down==held || confirmation!=null) return;
        uiNotice = "";
        if (!Step()) return;
        if (round.State!=Phase.Ready && !round.Active) return;
        held=down;
        if (round.State==Phase.Ready)
        {
            if (down) castStart=Now;
            else
            {
                power=Math.Clamp(Now-castStart,0,1);
                castLanding=Waters.LandingFromPower(power);
                TryCast(false);
            }
        }
        else if (down)
        {
            round.Press();
            if (!round.Active) Finish();
        }
        Send();
    }

    void TryCast(bool force)
    {
        if (session.ReadOnly || session.Full) return;
        var water=Waters.At(Data,SiteId,settings.Bait,DateTime.Now);
        var pool=BaitResolver.Resolve(Data,water);
        var previousWater=confirmation;
        confirmation=null;
        if (force && previousWater!=water) { store.Publish(); SendInfo(); return; }
        if (pool.Fit==Fit.Refused && !force) confirmation=water;
        else
        {
            session.Cast(water,Rod,pool,force,castLanding,power);
            if (round.Active) Emit("cast");
        }
        if (Idle) store.Publish();
        SendInfo();
    }

    bool Step()
    {
        if (!ready || paused || closed) return false;
        double t=Now, dt=t-previous;
        previous=t;
        // Ignore time spent in system suspend or a stalled dispatcher.
        if (dt > 2) { CancelInput(); return false; }
        if (Actions.Current?.PetId != (currentPet?.Invoke() ?? "")) Emit(ActionKey);
        if (DateTime.Now.Ticks/TimeSpan.TicksPerMinute!=minute)
        {
            if (confirmation!=null && confirmation!=Waters.At(Data,SiteId,settings.Bait,DateTime.Now)) CancelInput();
            SendInfo();
        }
        if (!round.Active) return true;
        var before=round.State;
        bool nibble=round.TestingBait;
        int nibbleIdx=round.ActiveNibbleIndex;
        round.Tick(dt,held);
        if (before==Phase.Waiting && round.State==Phase.Bite) { session.OnManualBite(); SendInfo(); }
        if (before==Phase.Fighting && round.State==Phase.Broken) session.OnManualBroken();
        if (!round.Active) Finish();
        if (before!=round.State || round.State==Phase.Fighting || nibble!=round.TestingBait || nibbleIdx!=round.ActiveNibbleIndex) Send();
        return true;
    }

    void Finish()
    {
        held=false;
        reason = round.Failure switch
        {
            FailureReason.Early => "提竿太早了，鱼儿还没咬钩。".Translate(),
            FailureReason.Nibble => "鱼儿还在试探，等浮漂完全下沉。".Translate(),
            FailureReason.Late => "错过了提竿时机，浮漂下沉时要快一点。".Translate(),
            FailureReason.Slack => "鱼线太松，鱼儿脱钩了。".Translate(),
            FailureReason.Overload => "鱼线断了，下次早点松手。".Translate(),
            FailureReason.Unhooked => "鱼儿挣脱脱钩了，注意控线。".Translate(),
            _ => ""
        };
        if (round.State==Phase.Retrieved) reason="此处没有鱼会吃这种鱼饵。".Translate();
        if (round.State!=Phase.Caught)
        {
            if (round.State!=Phase.Retrieved) SendInfo();
            return;
        }
        var f=round.Target;
        var fish=session.Land();
        if (fish==null) { reason="渔获未保存".Translate(); SendInfo(); return; }
        bool record=session.LastRecord;
        int xpEarned = session.LastXp > 0 ? session.LastXp : f.XpBase;
        result=new { id=f.Id, image=f.Image, name=Text(f.Name), rank=Ranks[f.Rank].Translate(), grams=fish.Grams, shiny=fish.Shiny, record,
            price=fish.PriceAtCatch, xp=xpEarned, mode=round.Mode.ToString(),
            coinMult=round.ModeProfile.CoinMultiplier, xpMult=round.ModeProfile.XpMultiplier };
        SendInfo();
    }

    void Post(object value)
    {
        if (!ready || closed) return;
        try { View.PostWebMessageAsJson(JsonSerializer.Serialize(new { viewId, roundId=RoundId, revision=++revision, payload=value })); }
        catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException) { Fail(); }
    }
    void SendTheme()
    {
        string ColorOf(string key,string fallback) => TryFindResource(key) is SolidColorBrush b ? $"#{b.Color.R:X2}{b.Color.G:X2}{b.Color.B:X2}" : fallback;
        Post(new {type="theme", accent=ColorOf("DARKPrimary","#039be5"), light=ColorOf("PrimaryLighter","#c1ebff"), primary=ColorOf("Primary","#81d4fa"), text=ColorOf("DARKPrimaryText","#ffffff"), ink=ColorOf("PrimaryText","#000000")});
    }
    internal void NotifySettingsChanged()
    {
        session.ConfigureMode(settings.ModeConfig());
        if (!ready || closed) return;
        Post(new
        {
            type="settings", duration=settings.Duration, rareNotice=settings.RareNotice,
            showChargePercent=settings.ShowChargePercent, chargeColorHint=settings.ChargeColorHint,
            showOperationHints=settings.ShowOperationHints, showPredictionRing=settings.ShowPredictionRing,
            reduceMotion=settings.ReduceMotion, highContrastHints=settings.HighContrastHints,
            soundEnabled=settings.SoundEnabled, soundVolume=settings.SoundVolume,
            fishingMode=settings.FishingModeName, customWaitMin=settings.CustomWaitMin,
            customWaitMax=settings.CustomWaitMax, customUnhookBase=settings.CustomUnhookBase
        });
        SendInfo();
    }

    static string Tr(string text) => string.IsNullOrEmpty(text) ? "" : text.Translate();

    string SiteNameOf(string siteId)
    {
        var site = Data.SiteAt(siteId);
        return site != null ? Text(site.Name) : "";
    }

    string[] RewardLines(StoryRewardDef reward)
    {
        var list = new List<string>();
        if (reward == null) return [];
        if (reward.AutoDevice) list.Add(Tr("自动钓鱼装置"));
        if (reward.Coins > 0) list.Add(reward.Coins + " " + Tr("渔币"));
        if (!string.IsNullOrEmpty(reward.BaitId) && reward.BaitUses > 0)
        {
            var bait = Data.Baits.FirstOrDefault(b => b.Id == reward.BaitId);
            list.Add((bait != null ? Text(bait.Name) : reward.BaitId) + " ×" + reward.BaitUses);
        }
        if (!string.IsNullOrEmpty(reward.CollectibleId))
        {
            var item = StoryCatalog.Collectible(reward.CollectibleId);
            if (item != null) list.Add(Tr(item.Name));
        }
        if (!string.IsNullOrEmpty(reward.TitleId) && reward.TitleId != reward.CollectibleId)
        {
            var item = StoryCatalog.Collectible(reward.TitleId);
            if (item != null) list.Add(Tr(item.Name));
        }
        return list.ToArray();
    }

    object BuildStory()
    {
        var journal = session.Journal;
        var story = journal.Story ?? new StoryState();
        var chapters = StoryCatalog.Chapters.Select(ch =>
        {
            bool unlocked = StoryEngine.ChapterUnlocked(journal, ch, Data);
            bool completed = StoryEngine.ChapterCompleted(journal, ch.Id);
            var objectives = ch.Objectives.Where(_ => unlocked).Select(o => new
            {
                id = o.Id, text = Tr(o.Text), progress = StoryEngine.ObjectiveProgress(journal, o),
                target = o.Count, done = StoryEngine.ObjectiveDone(journal, o), manualOnly = o.ManualOnly
            }).ToArray();
            return new
            {
                id = unlocked ? ch.Id : "", title = unlocked ? Tr(ch.Title) : "", siteId = unlocked ? ch.SiteId : "",
                siteName = unlocked ? SiteNameOf(ch.SiteId) : "", npc = unlocked ? Tr(ch.Npc) : "",
                unlocked, completed, active = unlocked && !completed,
                introSeen = story.SeenEvents.Contains(ch.IntroEventId),
                completeSeen = story.SeenEvents.Contains(ch.CompleteEventId),
                objectives, rewards = unlocked ? RewardLines(ch.Reward) : Array.Empty<string>(),
                clue = unlocked ? Tr(ch.Clue) : "", review = completed ? Tr(ch.Review) : ""
            };
        }).ToArray();
        var collectibles = StoryCatalog.Collectibles.Select(c =>
        {
            bool owned = story.Collectibles.Contains(c.Id);
            return new
            {
                id = owned ? c.Id : "", kind = owned ? c.Kind : "", name = owned ? Tr(c.Name) : "",
                description = owned ? Tr(c.Description) : "", owned
            };
        }).ToArray();
        var done = chapters.Count(c => c.completed);
        var epilogueCompleted = StoryEngine.EpilogueCompleted(journal);
        var epilogueUnlocked = StoryEngine.EpilogueUnlocked(journal, Data);
        var epilogueVisible = epilogueUnlocked || epilogueCompleted;
        var epilogue = new
        {
            title = epilogueVisible ? Tr(StoryCatalog.EpilogueTitle) : "",
            unlocked = epilogueVisible,
            completed = epilogueCompleted,
            seen = story.SeenEvents.Contains(StoryCatalog.EpilogueEvent),
            clue = "",
            review = "",
            lines = epilogueVisible
                ? StoryCatalog.EpilogueLines.Select(Tr).ToArray() : Array.Empty<string>()
        };
        return new
        {
            volumeTitle = Tr(StoryCatalog.VolumeTitle), chapters, epilogue, collectibles,
            chaptersDone = done, chaptersTotal = chapters.Length
        };
    }

    static string[] StoryFrames(string id) => id switch
    {
        StoryCatalog.PrologueEvent => ["Story/prologue/prologue_0.png", "Story/prologue/prologue_1.png"],
        StoryCatalog.Ch1Id + ".intro" => ["Story/ch1/ch1_intro.png"],
        StoryCatalog.Ch1Id + ".complete" => ["Story/ch1/ch1_complete.png"],
        StoryCatalog.Ch2Id + ".intro" => ["Story/ch2/ch2_intro.png"],
        StoryCatalog.Ch2Id + ".complete" => ["Story/ch2/ch2_complete.png"],
        StoryCatalog.Ch3Id + ".intro" => ["Story/ch3/ch3_intro.png"],
        StoryCatalog.Ch3Id + ".complete" => ["Story/ch3/ch3_complete.png"],
        StoryCatalog.EpilogueEvent => ["Story/epilogue/epilogue_0.png", "Story/epilogue/epilogue_1.png"],
        "keepsake:lake_bottle" => ["Story/keepsake/keepsake_lake.png"],
        "keepsake:creek_diary" => ["Story/keepsake/keepsake_creek.png"],
        "keepsake:coast_key" => ["Story/keepsake/keepsake_coast.png"],
        _ => []
    };

    object BuildStoryEvent()
    {
        var id = session.NextStoryEvent();
        if (string.IsNullOrEmpty(id)) return null;
        string title = "", npc = "", kind = "story";
        string anim = "card";
        var lines = new List<string>();
        var rewards = new List<string>();
        if (id == StoryCatalog.PrologueEvent)
        {
            title = Tr(StoryCatalog.PrologueTitle);
            anim = "prologue";
            kind = "prologue";
            lines.AddRange(StoryCatalog.PrologueLines.Select(Tr));
        }
        else if (id == StoryCatalog.EpilogueEvent)
        {
            title = Tr(StoryCatalog.EpilogueTitle);
            anim = "epilogue";
            kind = "epilogue";
            lines.AddRange(StoryCatalog.EpilogueLines.Select(Tr));
            var titleItem = StoryCatalog.Collectible(StoryCatalog.TitleMessenger);
            if (titleItem != null) rewards.Add(Tr(titleItem.Name));
        }
        else if (id.EndsWith(".intro", StringComparison.Ordinal) || id.EndsWith(".complete", StringComparison.Ordinal))
        {
            bool complete = id.EndsWith(".complete", StringComparison.Ordinal);
            var chapterId = id[..id.LastIndexOf('.')];
            var chapter = StoryCatalog.Chapter(chapterId);
            if (chapter != null)
            {
                title = Tr(chapter.Title);
                npc = Tr(chapter.Npc);
                anim = chapter.Id switch
                {
                    StoryCatalog.Ch1Id => "ch1",
                    StoryCatalog.Ch2Id => "ch2",
                    StoryCatalog.Ch3Id => "ch3",
                    _ => "chapter"
                };
                kind = "chapter";
                lines.AddRange((complete ? chapter.CompleteLines : chapter.IntroLines).Select(Tr));
                if (complete) rewards.AddRange(RewardLines(chapter.Reward));
            }
        }
        else
        {
            var item = StoryCatalog.Collectible(id);
            if (item != null)
            {
                title = Tr(item.Name);
                anim = item.Kind;
                kind = item.Kind;
                lines.Add(Tr(item.Description));
                if (item.Kind == "keepsake")
                {
                    var diary = StoryCatalog.KeepsakeDiary(id);
                    if (!string.IsNullOrEmpty(diary)) lines.Add(Tr(diary));
                }
                rewards.Add(Tr(item.Name));
            }
        }
        if (title.Length == 0 && lines.Count == 0) title = Tr("旅途收集");
        return new
        {
            id, title, npc, anim, kind, lines = lines.ToArray(), rewards = rewards.ToArray(),
            frames = StoryFrames(id)
        };
    }

    string[] BuildSiteLockReasons(Journal journal)
    {
        var completed = journal.Story?.CompletedChapters ?? [];
        int level = JournalRules.Level(journal.Experience);
        return Data.SiteDefs.Select(s =>
        {
            if (session.SiteUnlocked(s.Id)) return "";
            var parts = new List<string>();
            if (level < s.UnlockLevel) parts.Add(string.Format(Tr("需要 Lv.{0}"), s.UnlockLevel));
            if (!string.IsNullOrEmpty(s.RequiresChapter) && !completed.Contains(s.RequiresChapter))
            {
                var chapter = StoryCatalog.Chapter(s.RequiresChapter);
                parts.Add(Tr("还需完成前置章节") + (chapter != null ? " · " + Tr(chapter.Title) : ""));
            }
            if (parts.Count == 0) parts.Add(Tr("还需完成前置章节"));
            return string.Join(" · ", parts);
        }).ToArray();
    }

    string BuildSellGuide(Journal journal) => StoryEngine.SellGuideMode(journal, Data) switch
    {
        1 => Tr("首次出售优先选中未保护的重复湖鱼；出售不会减少图鉴记录。"),
        2 => Tr("图鉴记录不会因出售减少。当前湖鱼都处于保护状态，你可以再钓一条重复鱼，或主动解除一条保护后再出售。"),
        _ => ""
    };

    string BuildBookHeader(Journal journal)
    {
        var codex = journal.Codex.ToDictionary(c => c.SpeciesId);
        var native = StoryCatalog.NativeSpecies(SiteId);
        if (native.Length == 0) return "";
        int found = native.Count(id => codex.TryGetValue(id, out var entry) && entry.Count > 0);
        int done = journal.Story?.CompletedChapters?.Count(id => StoryCatalog.Chapters.Any(ch => ch.Id == id)) ?? 0;
        return $"{Tr("首卷原生")} {found}/{native.Length} · {Tr("章节进度")} {done}/{StoryCatalog.Chapters.Length}";
    }

    void SendInfo()
    {
        if (Data.SiteDefs.Length == 0) return;
        if (Data.SiteAt(session.SiteId) == null) session.SiteId = Data.SiteIds[0];
        int site = SiteIndex;
        var journal=session.Journal;
        shownCount=journal.Inventory.Count;
        shownUnsaved=session.Unsaved;
        var now=DateTime.Now;
        minute=now.Ticks/TimeSpan.TicksPerMinute;
        var w=round.Active ? round.Water : Waters.At(Data,SiteId,settings.Bait,now);
        var fit=BaitResolver.Resolve(Data,w).Fit;
        string resourceNotice = "";
        if(!session.SiteUnlocked(SiteId)) resourceNotice="钓场尚未解锁".Translate();
        else if(!session.RodUsable(Rod.Id)) resourceNotice="钓竿耐久不足".Translate();
        else if(session.BaitUses(settings.Bait)<=0) resourceNotice="鱼饵不足".Translate();
        var notice=session.ReadOnly ? session.JournalIssue.Translate() : uiNotice.Length>0 ? uiNotice : resourceNotice.Length>0 ? resourceNotice : fit switch {
            Fit.Partial=>"仅部分鱼种适用".Translate(), Fit.Refused=>"此处没有鱼会吃这种鱼饵。".Translate(),
            Fit.Empty=>"当前时段没有可钓鱼种".Translate(), Fit.Invalid=>"内容包无效，请重新选择鱼饵。".Translate(),
            _=>journal.Full ? JournalMessages.Full.Translate() : "" };
        var codex=journal.Codex.ToDictionary(c=>c.SpeciesId);
        var installed=Data.Fish.Select(f=>f.SaveId).ToHashSet();
        var missing=journal.Codex.Where(c=>!installed.Contains(c.SpeciesId) && c.Count>0).Select(c=>new {
            id=c.SpeciesId, name="未安装的鱼种".Translate(), count=c.Count, best=c.MaxGrams });
        var nativeHere=StoryCatalog.NativeSpecies(SiteId).ToHashSet();
        var cards=Data.At(SiteId).Select(f=>{
            codex.TryGetValue(f.SaveId,out var entry);
            bool caught=entry!=null && entry.Count>0;
            bool encountered=caught || (entry!=null && entry.Encountered);
            int stage=caught?2:encountered?1:0;
            bool revealed=stage>=2;
            var guide=StoryCatalog.FishGuide(f.SaveId);
            return new {
                id=f.Id, image=f.Image,
                name=revealed?Text(f.Name):"", rank=revealed?Ranks[f.Rank].Translate():"",
                count=entry?.Count??0, best=revealed?(entry?.MaxGrams??0):0,
                star=stage>=1?f.Star:0,
                behavior=revealed?f.Behavior.ToString():"", landingPref=revealed?f.LandingPref.ToString():"",
                timePref=revealed?f.TimePref.ToString():"", tidePref=revealed?f.TidePref.ToString():"",
                weatherPref=revealed?f.WeatherPref.ToString():"",
                preferredBait=revealed?f.PreferredBait:"", priceBase=revealed?f.PriceBase:0,
                stage, encountered, native=nativeHere.Contains(f.SaveId),
                clue=Tr(guide.Clue), hint=stage>=1?Tr(guide.Hint):"", note=stage==2?Tr(guide.Note):"",
                recordAt=stage==2 && entry!=null ? (entry.RecordAt ?? entry.FirstCaughtAt).ToString("yyyy-MM-dd") : ""
            };
        });
        var inventory=journal.Inventory.Select(f=>{
            var def=Data.Fish.FirstOrDefault(x=>x.SaveId==f.SpeciesId);
            bool record=def!=null && codex.TryGetValue(f.SpeciesId,out var ce) && ce.MaxGrams==f.Grams;
            return new {
                id=f.Id, speciesId=f.SpeciesId, image=def?.Image,
                name=def!=null ? Text(def.Name) : "未安装的鱼种".Translate(),
                rank=def!=null ? Ranks[def.Rank].Translate() : "",
                rankIndex=def?.Rank ?? -1,
                grams=f.Grams, shiny=f.Shiny, locked=f.Locked, record,
                origin=f.Origin.ToString(), price=f.PriceAtCatch,
                sellable=f.Location==FishLocation.FishBag && f.Origin!=FishOrigin.Legacy,
                originName=(f.Origin switch {
                    FishOrigin.Legacy=>"旧档", FishOrigin.Automatic=>"自动", _=>"手动"
                }).Translate(),
                caughtAt=f.CaughtAt.ToUnixTimeMilliseconds()
            };
        });
        var device=journal.AutoDeviceDurability;
        long deviceQuote=device is int dv && dv<ContentSnapshot.AutoDeviceMax
            ? (long)Math.Ceiling(ContentSnapshot.AutoDeviceRepair*(decimal)(ContentSnapshot.AutoDeviceMax-dv)/ContentSnapshot.AutoDeviceMax) : 0;
        var rodRows=Data.Rods.Select(r=>{
            bool owned=session.RodSelectable(r.Id);
            int durability=session.RodDurability(r.Id);
            long repairCost=owned && durability<r.MaxDurability && r.MaxDurability>0
                ? (long)Math.Ceiling(r.RepairPrice*(decimal)(r.MaxDurability-durability)/r.MaxDurability) : 0;
            return new { id=r.Id, name=Text(r.Name), icon=r.Icon, preview=BandResolver.Resolve(Scene.From(Data.SiteAt(SiteId)),r).Edges,
                owned, durability, maxDurability=r.MaxDurability, price=r.Price, repairPrice=r.RepairPrice,
                repairCost, builtin=r.Builtin, low=owned && r.MaxDurability>0 && durability*5<=r.MaxDurability };
        }).ToArray();
        var baitRows=Data.Baits.Select(b=>{
            int uses=session.BaitUses(b.Id);
            return new { id=b.Id, name=Text(b.Name), icon=b.Icon, uses, maxUses=b.UsesPerPortion,
                price=b.Price, builtin=b.Builtin, freeRefill=b.FreeRefill,
                claimable=b.FreeRefill && uses<=0 };
        }).ToArray();
        long deviceRepairCost=device is int dcur && dcur<ContentSnapshot.AutoDeviceMax
            ? (long)Math.Ceiling(ContentSnapshot.AutoDeviceRepair*(decimal)(ContentSnapshot.AutoDeviceMax-dcur)/ContentSnapshot.AutoDeviceMax) : 0;
        Post(new {type="info",version=Data.Version,siteId=SiteId,site,sites=Data.SiteIds,
            siteNames=Data.SiteDefs.Select(s=>Text(s.Name)).ToArray(),
            siteImages=Data.SiteDefs.Select(s=>s.Image).ToArray(),
            siteLayouts=Data.SiteDefs.Select(SiteLayout).ToArray(),
            siteUnlocked=Data.SiteDefs.Select(s=>session.SiteUnlocked(s.Id)).ToArray(),
            siteRequirement=Data.SiteDefs.Select(s=>s.UnlockLevel).ToArray(),
            siteLockReasons=BuildSiteLockReasons(journal),
            bait=settings.Bait,rod=Rod.Id,
            coins=journal.Coins,experience=journal.Experience,level=JournalRules.Level(journal.Experience),
            intoLevel=JournalRules.IntoLevel(journal.Experience),nextLevelExp=JournalRules.Need(JournalRules.Level(journal.Experience)),
            device=new { owned=device!=null, durability=device??0, max=ContentSnapshot.AutoDeviceMax,
                repair=ContentSnapshot.AutoDeviceRepair, repairCost=deviceRepairCost,
                low=device is int dl && dl*5<=ContentSnapshot.AutoDeviceMax },
            baits=baitRows,rods=rodRows,
            fit=fit.ToString(),notice,weather=w.Weather,weatherName=Weather[w.Weather].Translate(),
            tide=Data.SiteAt(SiteId).ShowTide ? (w.HighTide?"涨潮":"退潮").Translate() : "", count=journal.Inventory.Count,
            total=Data.Fish.Length,unique=Data.Fish.Count(f=>codex.TryGetValue(f.SaveId,out var ce)&&ce.Count>0),cards,missing,unsaved=session.Unsaved,
            inventory,bag=journal.BagCount,capacity=Journal.Capacity,full=journal.Full,
            story=BuildStory(),storyEvent=BuildStoryEvent(),bookHeader=BuildBookHeader(journal),sellGuide=BuildSellGuide(journal),
            mode=BuildModeInfo(),
            readOnly=session.ReadOnly,readOnlyReason=session.ReadOnly ? session.JournalIssue.Translate() : ""});
        SendActions();
        SendAuto();
    }
    object BuildModeInfo()
    {
        var cfg = settings.ModeConfig();
        var p = cfg.Profile;
        static string ShortName(FishingMode m) => m switch
        {
            FishingMode.Easy => "简单", FishingMode.Hard => "困难", FishingMode.Nightmare => "噩梦", FishingMode.Custom => "自定义", _ => "剧情"
        };
        static string FullName(FishingMode m) => m switch
        {
            FishingMode.Easy => "简单模式", FishingMode.Hard => "困难模式", FishingMode.Nightmare => "噩梦模式", FishingMode.Custom => "自定义模式", _ => "剧情模式"
        };
        return new
        {
            id = cfg.Mode.ToString(), shortName = ShortName(cfg.Mode).Translate(), name = FullName(cfg.Mode).Translate(),
            waitMin = p.WaitMin, waitMax = p.WaitMax, unhookBase = p.UnhookBase,
            maxNibbles = p.MaxNibbles == int.MaxValue ? -1 : p.MaxNibbles,
            allowsAuto = p.AllowsAutoFishing, coinMult = p.CoinMultiplier, xpMult = p.XpMultiplier,
            customWaitMin = cfg.CustomWaitMin, customWaitMax = cfg.CustomWaitMax, customUnhookBase = cfg.CustomUnhookBase
        };
    }
    static readonly string[] ShopLabels = ["商店","渔币","等级","经验","浅","中","深","落点","将冲刺","将卸力","耐久","耐久预警","未拥有","修理","免费领取","余量未用尽","余量","购买","出售","出售所选","默认选择普通重复鱼","售价","受保护","不可出售","旧档不可出售","取消","确认","确认出售","确认购买","确认修理","确认领取","未解锁","需要 Lv.{0}","还需完成前置章节","按实际鱼种磨损结算","自动钓鱼装置","未获得：完成湖畔第一章后发放。","耐久已满","装备耐久预警","每份 {0} 次","新增 {0} 次","购买后余量 {0} 次","将出售 {0} 条，总价 {1} 渔币；受保护 {2} 条。","当前余额 {0} 渔币","耐久 {0}/{1}","价格 {0}","余量 {0}","预计 {0}–{1} 轮 · 按实际鱼种磨损结算","出售成功","购买成功","修理完成","领取成功","没有可出售的鱼","旧档鱼不能出售","锁定的鱼不能出售","钓竿无效","已拥有该钓竿","渔币不足","鱼饵无效","面包屑还有剩余","正在钓鱼","装备已满耐久","保存失败","钓竿耐久不足","鱼饵不足","没有自动钓鱼装置","自动钓鱼装置耐久耗尽","钓场尚未解锁","尚未拥有该钓竿","从 0.6.0 备份恢复","普通重复","出售确认","价格与余量","钓竿耐久预警","装置耐久预警"];
    static readonly string[] AutoLabels = ["自动钓鱼","时长（分钟）","不限时","稀有渔获提醒","开始钓鱼","暂停","继续","停止自动钓鱼","已暂停","自动钓鱼结束","尝试","稀有及以上","剩余","关闭钓场后继续","无法读取桌宠状态"];

    void SendAuto()
    {
        var message = session.Pause switch
        {
            PauseReason.User => "已暂停",
            PauseReason.Sleeping => "桌宠正在睡觉",
            PauseReason.Travel => "桌宠正在旅行",
            PauseReason.Busy => "桌宠正在忙碌",
            PauseReason.Ill => "桌宠生病了",
            PauseReason.Tired => "体力不足，恢复到 40% 后继续",
            PauseReason.Unavailable => "无法读取桌宠状态",
            PauseReason.Switched => "存档已切换，请确认继续",
            PauseReason.Save => "保存失败，请检查存档后继续",
            PauseReason.Empty => "当前时段没有可钓鱼种",
            PauseReason.Full => JournalMessages.Full,
            PauseReason.Invalid => "内容包无效，请重新选择鱼饵。",
            PauseReason.Refused => "此处没有鱼会吃这种鱼饵。",
            PauseReason.Locked => "钓场尚未解锁",
            PauseReason.NoDevice => "没有自动钓鱼装置",
            PauseReason.DeviceBroken => "自动钓鱼装置耐久耗尽",
            PauseReason.NoRod => "钓竿耐久不足",
            PauseReason.NoBait => "鱼饵不足",
            PauseReason.ModeDisallowed => "当前钓鱼模式不支持自动钓鱼",
            _ => null
        };
        var preview=session.AutoRoundsPreview(Rod.Id,settings.Bait);
        Post(new { type="auto", running=session.Running, available=session.Running || (session.Available && !session.Full),
            allowsAuto=session.AllowsAutoFishing,
            duration=session.AttemptDuration, elapsed=session.AttemptElapsed, landed=session.LastCatchImage,
            remaining=session.Remaining, reason=message?.Translate(), attempts=session.Attempts, caught=session.Caught,
            rare=session.Rare, report=session.HasReport, notice=session.Notice==null ? null : Text(session.Notice),
            roundsMin=preview.Min, roundsMax=preview.Max, baitUses=session.BaitUses(settings.Bait),
            rodDurability=session.RodDurability(Rod.Id), deviceDurability=session.Journal.AutoDeviceDurability??0 });
    }
    void Send()
    {
        Emit(ActionKey);
        double statePower = round.State == Phase.Ready ? (held ? Math.Clamp(Now-castStart, 0, 1) : 0) : round.CastPower;
        Post(new {type="state",state=round.State.ToString(),held,power,castPower=statePower,reason,result,tension=round.Tension,
        confirm=confirmation!=null,edges=round.State is Phase.Bite or Phase.Fighting ? round.Bands.Edges : null,
        guide=round.State==Phase.Fighting ? round.Bands.Hint(round.Tension).Translate() : "",
        hp=round.Target==null?1:round.Stamina/round.MaxStamina,test=round.TestingBait,nibbleIndex=round.ActiveNibbleIndex,
        unhook=round.UnhookProgress,unhookEnabled=round.ModeProfile.UnhookBase>0,hookQuality=round.Hook.ToString(),
        warning=round.Warning, landing=(round.State==Phase.Ready?Waters.LandingFromPower(held?Math.Clamp(Now-castStart,0,1):0):round.Landing).ToString()});
    }
}
