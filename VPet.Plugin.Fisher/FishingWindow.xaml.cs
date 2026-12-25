using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using LinePutScript.Localization.WPF;

namespace VPet.Plugin.Fisher;

public partial class FishingWindow : Window
{
    readonly DispatcherTimer timer = new(DispatcherPriority.Input);
    readonly DispatcherTimer bgmFadeTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(33) };
    readonly Stopwatch clock = new();
    readonly FishingSession session;
    FishingRound round => session.Manual;
    Journal Journal => session.Journal;
    bool closed, held, paused = true, canCast;
    double previous, unlock, castStart;
    string uiNotice = "";
    string SiteId => session.SiteId;
    SiteDef Site => Data.SiteAt(SiteId);
    BaitDef Bait => Data.Baits.FirstOrDefault(b => b.Id == settings.Bait);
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

    double Now => clock.Elapsed.TotalSeconds;
    static readonly string[] Ranks = { "普通", "优秀", "稀有", "史诗", "传说", "鱼王" };
    static readonly string[] Weather = { "晴天", "多云", "小雨", "大雨", "大雾", "特殊天气" };
    static readonly Brush SprintWarning = FrozenBrush(196, 72, 32);
    static readonly Brush ReleaseWarning = FrozenBrush(25, 104, 142);
    static Brush FrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(238, r, g, b));
        brush.Freeze();
        return brush;
    }

    static string Tr(string text) => string.IsNullOrEmpty(text) ? "" : text.Translate();
    static string Format(string key, params object[] values) => string.Format(Tr(key), values);
    static string Join(params string[] parts) => string.Join(" · ", parts.Where(s => !string.IsNullOrEmpty(s)));
    static Visibility ShowIf(bool show) => show ? Visibility.Visible : Visibility.Collapsed;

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
        NormalizeBaitForMode();
        session.Changed += OnSession;
        if (!session.ReadOnly) session.RefreshOrders();
        PrepareSoundPlayers();

        timer.Tick += OnTick;
        bgmFadeTimer.Tick += BackgroundMusicFadeTick;
        Loaded += (_, _) => UpdateVisibility();
        // Fixture UI tests run on a shared desktop and must not fail when another window takes focus.
        Deactivated += (_, _) => { if (!settings.TestFixture) CancelInput(); };
        StateChanged += (_, _) => UpdateVisibility();
        IsVisibleChanged += (_, _) => UpdateVisibility();
        Activated += (_, _) => ApplyTheme();
        SizeChanged += (_, _) => LayoutPanels();
        Closed += (_, _) =>
        {
            closed = true;
            timer.Stop();
            CloseSoundPlayer(ref splash);
            CloseSoundPlayer(ref caught);
            StopBackgroundMusic();
            Actions.Cancel();
            ActionEmitted = null;
            store.Changed -= OnContent;
            session.Changed -= OnSession;
            ClearWindowFocus();
            session.ResetManual();
            // Retained UI Automation peers can keep the detached controls alive.
            foreach (var button in new[] {SiteButton,ModeButton,AutoButton,BagButton,BookButton,DiaryButton,OrderButton,ShopButton,RodButton,BaitButton})
                button.Click -= OpenPanel;
            Pause.Click -= TogglePause;
            Stop.Click -= StopAuto;
            ClosePanel.Click -= Dismiss;
            Act.PreviewMouseLeftButtonDown -= Press;
            Act.PreviewMouseLeftButtonUp -= Release;
            Act.LostMouseCapture -= CaptureLost;
            Playfield.Children.Remove(Lake);
            Playfield.LayoutUpdated -= UpdateFrost;
            Hint.SizeChanged -= HintResized;
            Frost.Fill = null;
            Body.Children.Clear();
            BindingOperations.ClearAllBindings(this);
            Content = null;
            new FrameworkElementAutomationPeer(Root).GetChildren();
            UIElementAutomationPeer.FromElement(this)?.ResetChildrenCache();
        };
    }

    void ClearWindowFocus()
    {
        FocusManager.SetFocusedElement(this, null);
        if (IsKeyboardFocusWithin || ReferenceEquals(Keyboard.FocusedElement, this) ||
            (Keyboard.FocusedElement is DependencyObject focused && Window.GetWindow(focused) == this))
            Keyboard.ClearFocus();
    }


    void LayoutPanels()
    {
        Gear.Visibility = ShowIf(!session.Running || ActualWidth > 820);
        Dialog.MaxWidth = Math.Max(300,ActualWidth - 60);
        Dialog.MaxHeight = Math.Max(200,ActualHeight - 100);
        Playfield.LayoutUpdated -= UpdateFrost;
        Playfield.LayoutUpdated += UpdateFrost;
    }

    void HintResized(object sender, SizeChangedEventArgs e) => LayoutPanels();

    void UpdateFrost(object sender, EventArgs e)
    {
        Playfield.LayoutUpdated -= UpdateFrost;
        if (closed || !Lake.LoadedScene || Lake.ActualWidth == 0 || Lake.ActualHeight == 0) return;
        var transform = Lake.SceneTransform;
        transform.Invert();
        var view = Rect.Transform(new Rect(Lake.RenderSize), transform);
        Frost.Fill = new ImageBrush(Lake.Frosted)
        {
            Viewbox = new Rect(view.X/1536,view.Y/1024,view.Width/1536,view.Height/1024)
        };
        var clip = new GeometryGroup { FillRule = FillRule.Nonzero };
        foreach (var plate in new FrameworkElement[] { SiteButton, ModeButton, AutoButton, BagButton, BookButton,
            DiaryButton, OrderButton, ShopButton, RodButton, BaitButton, Pause, GaugePlate, Charge, Hint })
        {
            if (!plate.IsVisible || plate.ActualWidth == 0) continue;
            var rect = plate.TransformToAncestor(Playfield).TransformBounds(new Rect(plate.RenderSize));
            clip.Children.Add(new RectangleGeometry(rect,10,10));
        }
        clip.Freeze();
        Frost.Clip = clip;
    }

    void ApplyTheme()
    {
        if (TryFindResource("PrimaryLighter") is SolidColorBrush light)
        {
            var c = light.Color;
            var paper = Color.FromRgb((byte)(204+c.R/5),(byte)(204+c.G/5),(byte)(204+c.B/5));
            Resources["Paper"] = new SolidColorBrush(paper);
            paper.A = 240;
            Resources["Glass"] = new SolidColorBrush(paper);
        }
        foreach (var element in new[] {Hint, Notice, Warning, Charge})
        {
            if (settings.HighContrastHints)
            {
                element.Background = Brushes.Black;
                element.BorderThickness = new Thickness(2);
                TextElement.SetForeground(element,Brushes.White);
            }
            else
            {
                element.ClearValue(Border.BorderThicknessProperty);
                element.ClearValue(Border.BackgroundProperty);
                element.ClearValue(TextElement.ForegroundProperty);
            }
        }
        if (!settings.HighContrastHints)
        {
            Notice.Background = new SolidColorBrush(Color.FromArgb(230,86,53,30));
            Warning.Background = new SolidColorBrush(Color.FromArgb(232,122,48,45));
        }
        Percent.Visibility = ShowIf(settings.ShowChargePercent);
    }

    internal void NotifySettingsChanged()
    {
        session.ConfigureMode(settings.ModeConfig());
        NormalizeBaitForMode();
        ApplyTheme();
        PrepareSoundPlayers();
        SyncBackgroundMusic();
        OnContent();
    }

    void UpdateVisibility()
    {
        if (!IsLoaded || closed) return;
        paused = !IsVisible || WindowState == WindowState.Minimized;
        SyncBackgroundMusic();
        if (paused)
        {
            timer.Stop();
            clock.Stop();
            CancelInput();
            return;
        }
        clock.Start();
        previous = Now;
        ApplyTheme();
        RefreshInfo(true);
        timer.Start();
    }

    void OnContent()
    {
        if (closed || paused) return;
        RefreshInfo();
    }

    int lastAttempts = -1;
    PauseReason lastPause;
    void OnSession()
    {
        if (closed || paused) return;
        if (session.Running && AutoControls.Visibility == Visibility.Visible && lastAttempts == session.Attempts &&
            lastPause == PauseReason.None && session.Pause == PauseReason.None)
        {
            RefreshAuto(false);
            return;
        }
        RefreshInfo();
        if (panel is "Shop" or "Bag" or "Diary" or "Auto" or "Order" or "OrderSubmit") ShowPanel(panel, true);
    }

    void Press(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (Act.CaptureMouse()) Input(true);
        if (!held) Act.ReleaseMouseCapture();
    }

    void Release(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        var p = e.GetPosition(Act);
        if (new Rect(Act.RenderSize).Contains(p)) Input(false);
        else CancelInput();
        Act.ReleaseMouseCapture();
    }

    void CaptureLost(object sender, MouseEventArgs e)
    {
        if (held) CancelInput();
    }

    void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (!e.IsRepeat) Dismiss(sender,e);
            e.Handled = true;
        }
        else if (e.Key == Key.Space && panel == null && Act.IsEnabled)
        {
            if (!e.IsRepeat) Input(true);
            e.Handled = true;
        }
    }

    void OnKeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && held && !Act.IsMouseCaptured)
        {
            Input(false);
            e.Handled = true;
        }
    }

    void CancelInput()
    {
        if ((!held && confirmation==null) || closed) return;
        held = false;
        Act.ReleaseMouseCapture();
        confirmation = null;
        if (panel == "Refusal") HidePanel();
        Actions.Cancel();
        if (Idle) store.Publish();
        RefreshState();
    }

    internal void Input(bool down)
    {
        if (session.Running || panel != null || closed || paused || Now < unlock || down == held || !Act.IsEnabled) return;
        if (!Step() || panel != null || !Act.IsEnabled) return;
        uiNotice = "";
        held = down;
        if (round.State == Phase.Ready)
        {
            if (down) castStart = Now;
            else { TryCast(false); return; }
        }
        else if (down)
        {
            round.Press();
            if (!round.Active) Finish();
        }
        RefreshState();
    }

    double castPower;
    void TryCast(bool force)
    {
        NormalizeBaitForMode();
        if (!force && settings.Bait == ContentSnapshot.BareHook && !settings.BareHookNoticeSeen)
        {
            ShowBareHookNotice(false);
            return;
        }
        if (!force) castPower = Math.Clamp((Now-castStart) * session.ModeConfig.Profile.BarSpeed,0,1);
        var water = Waters.At(Data,SiteId,settings.Bait,DateTime.Now,session.ModeConfig.Profile.Weather);
        var pool = BaitResolver.Resolve(Data,water);
        var original = confirmation;
        confirmation = null;
        if (pool.Fit == Fit.Refused && !force)
        {
            confirmation = water;
            ShowPanel("Refusal");
        }
        else if (!force || original == water)
        {
            session.Cast(water,Rod,pool,force,Waters.LandingFromPower(castPower),castPower);
            if (round.Active) Emit("cast");
        }
        if (Idle) store.Publish();
        RefreshInfo();
    }

    void OnTick(object sender, EventArgs args)
    {
        if (!Step()) return;
        if (round.State == Phase.Fighting) UpdateGauge();
        DrawScene();
    }

    void DrawScene()
    {
        var now = Now;
        double power = held && round.State == Phase.Ready ? Math.Clamp((now-castStart)*session.ModeConfig.Profile.BarSpeed,0,1) : 0;
        if (held && round.State == Phase.Ready)
        {
            ChargeFill.Width = 210*power;
            var pct = (int)Math.Round(power*100);
            Percent.Text = pct+"%";
            // Original HSL ramp: 188° to 230° at 82% saturation and 68% to 44% lightness.
            double light = .68-.24*power, halfChroma = .82*Math.Min(light,1-light);
            var color = settings.ChargeColorHint
                ? Color.FromRgb((byte)(255*(light-halfChroma)),(byte)(255*(light+halfChroma*(1-(8+42*power)/30))),(byte)(255*(light+halfChroma)))
                : Color.FromRgb(127,223,232);
            if (ChargeFill.Background is not SolidColorBrush fill || fill.Color != color)
                ChargeFill.Background = new SolidColorBrush(color);
        }
        Lake.Update(round, now, held, power);
        int ms = held || round.Active ? 25 : panel != null && now-Lake.StateAt>.6 ? 125 :
            settings.ReduceMotion && !session.Running ? 125 : 50;
        if (timer.Interval.TotalMilliseconds != ms) timer.Interval = TimeSpan.FromMilliseconds(ms);
    }

    bool Step()
    {
        if (paused || closed) return false;
        double t=Now, dt=t-previous;
        previous=t;
        if (dt > 2) { CancelInput(); return false; }
        if (DateTime.Now.Ticks/TimeSpan.TicksPerMinute!=minute || Actions.Current?.PetId != (currentPet?.Invoke() ?? ""))
        {
            if (confirmation!=null && confirmation!=Waters.At(Data,SiteId,settings.Bait,DateTime.Now,session.ModeConfig.Profile.Weather)) CancelInput();
            if (!session.ReadOnly) session.RefreshOrders();
            RefreshInfo();
        }
        if (!round.Active) return true;
        var before=round.State;
        int nibbleIdx=round.ActiveNibbleIndex;
        round.Tick(dt,held,DateTime.Now.Hour);
        if (before==Phase.Waiting && round.State==Phase.Bite)
        {
            Play(ref splash,"fish_surface.mp3");
            session.OnManualBite();
            RefreshInfo();
            return true;
        }
        if (before==Phase.Fighting && round.State==Phase.Broken) session.OnManualBroken();
        if (!round.Active) { Finish(); return true; }
        if (before!=round.State || nibbleIdx!=round.ActiveNibbleIndex) RefreshState();
        return true;
    }

    FishInstance result;
    string reason;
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
        if (round.State==Phase.Retrieved) reason=(round.BareHook
            ? (round.RetrievedEarly ? "已提前收竿，空钩未引来任何鱼。" : "空钩没有引来任何鱼。")
            : "此处没有鱼会吃这种鱼饵。").Translate();

        if (round.State == Phase.Caught)
        {
            result = session.Land();
            if (result == null) reason = Tr("渔获未保存");
            else Play(ref caught,"fish_caught.mp3");
        }
        RefreshInfo();
        ShowPanel("Result");
    }

    MediaPlayer splash, caught, bgm, bgmOutgoing;
    bool bgmActive;
    string bgmFile = "";
    double bgmFadeElapsed, bgmOutgoingStart;
    const double BgmFadeSeconds = 0.65;

    void Play(ref MediaPlayer player, string file)
    {
        if (!settings.SoundEnabled || settings.SoundVolume == 0) return;
        EnsureSoundPlayer(ref player, file);
        if (player == null) return;
        player.Position = TimeSpan.Zero;
        player.Volume = settings.SoundVolume / 100d;
        player.Play();
    }

    // MediaPlayer.Open is asynchronous and cold playback takes ~0.5 s; open the short
    // bite/catch clips when the window opens so the first cue is not delayed.
    void PrepareSoundPlayers()
    {
        if (!settings.SoundEnabled || settings.SoundVolume == 0) return;
        EnsureSoundPlayer(ref splash, "fish_surface.mp3");
        EnsureSoundPlayer(ref caught, "fish_caught.mp3");
    }

    static string SoundPath(string file) => Path.Combine(
        Path.GetDirectoryName(typeof(FishingWindow).Assembly.Location), "Art", "Audio", file);

    void EnsureSoundPlayer(ref MediaPlayer player, string file)
    {
        if (player != null) return;
        var path = SoundPath(file);
        if (!File.Exists(path)) return;
        var created = new MediaPlayer();
        try { created.Open(new Uri(path)); }
        catch
        {
            try { created.Close(); } catch { }
            return;
        }
        player = created;
    }

    static void CloseSoundPlayer(ref MediaPlayer player)
    {
        var target = player;
        player = null;
        if (target == null) return;
        try { target.Stop(); target.Close(); } catch { }
    }

    internal static string BackgroundMusicFile(string siteId, bool bossVariant = false)
    {
        string normal = siteId switch
        {
            "creek" => "fishing_bgm_creek.mp3",
            "coast" => "fishing_bgm_coast.mp3",
            _ => "fishing_bgm_lake.mp3"
        };
        return bossVariant ? normal.Replace(".mp3", "_boss.mp3") : normal;
    }

    static string BackgroundMusicPath(string fileName) => Path.Combine(
        Path.GetDirectoryName(typeof(FishingWindow).Assembly.Location), "Art", "Audio", fileName);

    Waters CurrentAudioWaters() => round.Active
        ? round.Water
        : Waters.At(Data, SiteId, settings.Bait, DateTime.Now, session.ModeConfig.Profile.Weather);

    bool BossMusicWindow()
    {
        try { return CurrentAudioWaters().BossAllowed; }
        catch { return false; }
    }

    string ResolveBackgroundMusicFile()
    {
        string normal = BackgroundMusicFile(SiteId);
        if (!BossMusicWindow()) return normal;
        string bossFile = BackgroundMusicFile(SiteId, true);
        return File.Exists(BackgroundMusicPath(bossFile)) ? bossFile : normal;
    }

    bool BackgroundMusicWanted(string file) => !closed && IsLoaded && IsVisible && WindowState != WindowState.Minimized &&
        settings.BackgroundMusicEnabled && settings.BackgroundMusicVolume > 0 && File.Exists(BackgroundMusicPath(file));

    void SyncBackgroundMusic()
    {
        double target = settings.BackgroundMusicVolume / 100d;
        string file = ResolveBackgroundMusicFile();
        if (!BackgroundMusicWanted(file))
        {
            StopBackgroundMusicFade();
            if (bgmActive && bgm != null)
            {
                try { bgm.Pause(); } catch { }
                bgmActive = false;
            }
            return;
        }
        if (bgm != null && bgmFile != file)
        {
            if (bgmActive)
            {
                DiscardOutgoingBackgroundMusic();
                bgmOutgoing = bgm;
                bgmOutgoingStart = Math.Max(0.0001, bgm.Volume);
                bgm = null;
                bgmActive = false;
                bgmFadeElapsed = 0;
            }
            else
            {
                CloseBackgroundPlayer(ref bgm);
                bgmFile = "";
            }
        }
        if (bgm == null)
        {
            var player = new MediaPlayer();
            bool attached = false;
            try
            {
                player.MediaEnded += BackgroundMusicEnded;
                player.MediaFailed += BackgroundMusicFailed;
                attached = true;
                player.Open(new Uri(BackgroundMusicPath(file)));
            }
            catch
            {
                if (attached)
                {
                    try { player.MediaEnded -= BackgroundMusicEnded; player.MediaFailed -= BackgroundMusicFailed; } catch { }
                }
                try { player.Close(); } catch { }
                DiscardOutgoingBackgroundMusic();
                bgmFile = "";
                return;
            }
            bgm = player;
            bgmFile = file;
            try { bgm.Volume = bgmOutgoing != null ? 0 : target; } catch { }
            if (bgmOutgoing != null && !bgmFadeTimer.IsEnabled) bgmFadeTimer.Start();
        }
        if (!bgmActive)
        {
            try { bgm.Play(); } catch { }
            bgmActive = true;
        }
        if (bgmOutgoing == null)
        {
            try { bgm.Volume = target; } catch { }
        }
    }

    void BackgroundMusicEnded(object sender, EventArgs e)
    {
        if (closed || !ReferenceEquals(sender, bgm)) return;
        bgmActive = false;
        if (!BackgroundMusicWanted(ResolveBackgroundMusicFile()) || bgmFile != ResolveBackgroundMusicFile()) return;
        try
        {
            bgm.Position = TimeSpan.Zero;
            bgm.Volume = settings.BackgroundMusicVolume / 100d;
            bgm.Play();
            bgmActive = true;
        }
        catch { }
    }

    void BackgroundMusicFailed(object sender, ExceptionEventArgs e)
    {
        if (!ReferenceEquals(sender, bgm)) return;
        bgmActive = false;
        CloseBackgroundPlayer(ref bgm);
        bgmFile = "";
        StopBackgroundMusicFade();
    }

    void BackgroundMusicFadeTick(object sender, EventArgs e)
    {
        bgmFadeElapsed += bgmFadeTimer.Interval.TotalSeconds;
        double progress = Math.Clamp(bgmFadeElapsed / BgmFadeSeconds, 0, 1);
        double target = settings.BackgroundMusicVolume / 100d;
        if (bgm != null && bgmActive)
        {
            try { bgm.Volume = target * progress; } catch { }
        }
        if (bgmOutgoing != null)
        {
            try { bgmOutgoing.Volume = bgmOutgoingStart * (1 - progress); } catch { }
            if (progress >= 1) DiscardOutgoingBackgroundMusic();
        }
        if (progress >= 1)
        {
            bgmFadeTimer.Stop();
            if (bgm != null && bgmActive)
            {
                try { bgm.Volume = target; } catch { }
            }
        }
    }

    void StopBackgroundMusicFade()
    {
        bgmFadeTimer.Stop();
        DiscardOutgoingBackgroundMusic();
        bgmFadeElapsed = 0;
    }

    void DiscardOutgoingBackgroundMusic()
    {
        CloseBackgroundPlayer(ref bgmOutgoing);
        bgmOutgoingStart = 0;
    }

    void CloseBackgroundPlayer(ref MediaPlayer player)
    {
        var target = player;
        player = null;
        if (target == null) return;
        try
        {
            target.MediaEnded -= BackgroundMusicEnded;
            target.MediaFailed -= BackgroundMusicFailed;
            target.Stop();
            target.Close();
        }
        catch { }
    }

    void StopBackgroundMusic()
    {
        bgmActive = false;
        bgmFadeTimer.Stop();
        DiscardOutgoingBackgroundMusic();
        CloseBackgroundPlayer(ref bgm);
        bgmFile = "";
    }

    void NormalizeBaitForMode()
    {
        if (session.Mode != FishingMode.Nightmare && settings.Bait == ContentSnapshot.BareHook)
            settings.Bait = ContentSnapshot.Bread;
    }

    static Brush Band(Bands bands)
    {
        var brush = new LinearGradientBrush { StartPoint = new(0,0), EndPoint = new(1,0) };
        var colors = new[] { Color.FromRgb(239,98,98), Color.FromRgb(255,218,82), Color.FromRgb(53,189,128) };
        int[] indices = [0,1,2,1,0];
        int index = 0;
        foreach (var edge in bands.Edges)
        {
            brush.GradientStops.Add(new(colors[indices[index++]], edge/100));
            brush.GradientStops.Add(new(colors[indices[index]], edge/100));
        }
        brush.Freeze();
        return brush;
    }

    static readonly string[] ModeNames = ["剧情","简单","困难","噩梦","自定义"];
    void RefreshInfo(bool reattach = false)
    {
        NormalizeBaitForMode();
        if (Site == null) session.SiteId = Data.SiteIds[0];
        SyncBackgroundMusic();
        var now = DateTime.Now;
        minute = now.Ticks/TimeSpan.TicksPerMinute;
        var w = round.Active ? round.Water : Waters.At(Data,SiteId,settings.Bait,now,session.ModeConfig.Profile.Weather);
        var fit = BaitResolver.Resolve(Data,w).Fit;
        Lake.Configure(Data,Site,w.Weather,currentPet?.Invoke() ?? "vup",settings,Actions);
        SiteName.Text = Text(Site.Name);
        SiteMeta.Text = Join(now.ToString("HH:mm"),Tr(Weather[w.Weather]),Site.ShowTide ? Tr(w.HighTide ? "涨潮" : "退潮") : "");
        var mode = session.ModeConfig.Profile;
        ModeName.Text = Tr(ModeNames[(int)mode.Mode]);
        bool bareHookSelected = round.Active ? round.BareHook : settings.Bait == ContentSnapshot.BareHook;
        ModeMeta.Text = bareHookSelected ? Tr("不限") : $"{mode.WaitMin}–{mode.WaitMax}s";
        ModeButton.ToolTip = Join(Tr("钓鱼模式")+" · "+Tr(ModeNames[(int)mode.Mode]+"模式"),
            session.SiteModesUnlocked ? "" : Tr("完成本场景全部剧情后解锁"));
        BagCount.Text = $"{Journal.BagCount}/{Journal.Capacity}";
        var discovered = Journal.Codex.Where(c=>c.Count>0).Select(c=>c.SpeciesId).ToHashSet();
        BookCount.Text = $"{Data.Fish.Count(f => discovered.Contains(f.SaveId))}/{Data.Fish.Length}";
        DiaryCount.Text = $"{StoryCatalog.Chapters.Count(c=>StoryEngine.ChapterCompleted(Journal,c.Id))}/{StoryCatalog.Chapters.Length}";
        var ordersToday = Journal.Orders?.Day == OrderEngine.Today(now) ? Journal.Orders.Orders : null;
        OrderCount.Text = $"{ordersToday?.Count(o => o.Submitted) ?? 0}/{OrderEngine.DailyCount}";
        ShopCount.Text = Journal.Coins.ToString();
        LevelCount.Text = JournalRules.Level(Journal.Experience, Data).ToString();
        var rod = Rod;
        var bait = Bait;
        bool infiniteBait = bait?.Infinite == true;
        int uses = infiniteBait ? 0 : session.BaitUses(settings.Bait), durability = session.RodDurability(rod.Id);
        RodName.Text = Text(rod.Name);
        BaitName.Text = bait == null ? Tr("请选择鱼饵") : Text(bait.Name);
        Stock.Text = infiniteBait ? Tr("不限") : Tr("鱼饵")+" "+Format("余量 {0}",uses);
        RodButton.ToolTip = Join(RodName.Text, Format("耐久 {0}/{1}",durability,rod.MaxDurability));
        BaitButton.ToolTip = Join(BaitName.Text,Stock.Text);
        PreviewBand.Background = Band(BandResolver.Resolve(Scene.From(Site),rod));
        RodImage.Source = FishingScene.Image(Data,rod.Icon,56);
        BaitImage.Source = FishingScene.Image(Data,bait?.Icon,56);
        RodImage.Visibility = ShowIf(RodImage.Source != null);
        BaitImage.Visibility = ShowIf(BaitImage.Source != null);
        var journal = Journal;
        string resourceNotice = "";
        if(!session.SiteUnlocked(SiteId)) resourceNotice="钓场尚未解锁".Translate();
        else if(!RodCost.AllowedAtSite(Rod.Id, SiteId)) resourceNotice="青竹竿仅能在萝莉湖畔使用".Translate();
        else if(!session.RodUsable(Rod.Id)) resourceNotice="钓竿耐久不足".Translate();
        else if(!infiniteBait && session.BaitUses(settings.Bait)<=0) resourceNotice="鱼饵不足".Translate();
        var notice=session.ReadOnly ? session.JournalIssue.Translate() : uiNotice.Length>0 ? uiNotice : resourceNotice.Length>0 ? resourceNotice : fit switch {
            Fit.Partial=>"仅部分鱼种适用".Translate(), Fit.Refused=>"此处没有鱼会吃这种鱼饵。".Translate(),
            Fit.Empty=>"当前时段没有可钓鱼种".Translate(), Fit.Invalid=>"内容包无效，请重新选择鱼饵。".Translate(),
            _=>journal.Full ? JournalMessages.Full.Translate() : "" };

        if (!Lake.LoadedScene) notice = Tr("无法打开钓场，请检查模组文件。");
        if (notice.Length == 0 && durability*5<=rod.MaxDurability)
            notice = Join(Tr("装备耐久预警"),RodButton.ToolTip.ToString());
        if (notice.Length == 0 && journal.AutoDeviceDurability is int device && device*5<=ContentSnapshot.AutoDeviceMax)
            notice = Join(Tr("装置耐久预警"),Format("耐久 {0}/{1}",device,ContentSnapshot.AutoDeviceMax));
        NoticeText.Text = notice;
        AlertText.Text = session.ReadOnly ? Join(Tr("存档只读"), Tr(session.JournalIssue)) : Tr("渔获未保存");
        Alert.Visibility = ShowIf(session.ReadOnly || session.Unsaved);
        canCast = Lake.LoadedScene && resourceNotice.Length == 0 && !session.ReadOnly && !journal.Full && fit is not (Fit.Empty or Fit.Invalid);
        RefreshAuto(reattach);
        RefreshState();
        TryStory();
    }

    string Tally => $"{Tr("尝试")} {session.Attempts} · {Tr("渔获")} {session.Caught} · {Tr("稀有及以上")} {session.Rare}";
    string PauseMessage()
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
            PauseReason.AutoLocked => "完成三章剧情后解锁自动钓鱼",
            PauseReason.RodRestricted => "青竹竿仅能在萝莉湖畔使用",
            _ => null
        };

        return Tr(message);
    }

    void RefreshAuto(bool reattach)
    {
        lastAttempts = session.Attempts;
        lastPause = session.Pause;
        Lake.SyncAuto(session,Now,reattach);
        if (!session.Running)
        {
            AutoCount.Text = "";
            return;
        }
        int left = (int)Math.Ceiling(session.Remaining ?? 0);
        AutoCount.Text = session.Remaining == null ? Tr("不限时") : $"{left/60}:{left%60:00}";
        Pause.Content = Tr(session.Pause == PauseReason.None ? "暂停" : "继续");
        string message = PauseMessage();
        if (message.Length == 0 && session.Notice != null) message = Text(session.Notice);
        HintText.Text = (message.Length > 0 ? message+"\n" : "") + Tally;
    }

    void TogglePause(object sender, RoutedEventArgs e)
    {
        if (session.Pause == PauseReason.None) session.PauseByUser();
        else session.Resume();
    }

    void StopAuto(object sender, RoutedEventArgs e) => session.Stop();

    void RefreshState()
    {
        if (closed) return;
        Emit(ActionKey);
        bool auto = session.Running;
        SiteButton.IsEnabled = ModeButton.IsEnabled = RodButton.IsEnabled = BaitButton.IsEnabled = BookButton.IsEnabled = Idle;
        ShopButton.IsEnabled = CanTrade;
        OrderButton.IsEnabled = CanTrade;
        AutoButton.IsEnabled = Idle && !session.Full && !session.ReadOnly && session.ModeAllowsAutoFishing;
        AutoButton.ToolTip = Tr(session.AllowsAutoFishing ? "自动钓鱼" :
            !session.ModeAllowsAutoFishing ? "当前钓鱼模式不支持自动钓鱼" : "完成三章剧情后解锁自动钓鱼");
        Act.Visibility = ShowIf(!auto);
        Act.IsEnabled = !auto && confirmation==null && (round.Active || (round.State==Phase.Ready && canCast));
        AutoControls.Visibility = ShowIf(auto);
        Notice.Visibility = ShowIf(!auto && NoticeText.Text.Length>0);
        LayoutPanels();
        Act.Content = Tr(round.State switch
        {
            Phase.Waiting when round.BareHook => "收竿",
            Phase.Waiting => "等一等", Phase.NoBite => "收竿", Phase.Bite => "提竿！", Phase.Fighting => "按住收线", _ => "抛竿"
        });
        Gauge.Visibility = ShowIf(round.State == Phase.Fighting);
        Charge.Visibility = ShowIf(round.State == Phase.Ready && held);
        DrawScene();
        if (round.State == Phase.Fighting)
        {
            Range.Background = Band(round.Bands);
            Risk.Visibility = RiskLabel.Visibility = ShowIf(round.ModeProfile.UnhookBase > 0);
            UpdateGauge();
        }
        else if (!auto)
        {
            HintText.Text = round.State == Phase.Ready && session.HasReport && !held
                ? Join(Tr("自动钓鱼结束"),Tally) : Tr(round.State switch
                {
                    Phase.Ready => "按住蓄力，松开抛竿。",
                    Phase.Waiting => round.BareHook ? "空钩静候，全凭运气。" : round.TestingBait ? "鱼儿在试探" : "浮漂下沉再提竿。",
                    Phase.Bite => "咬钩了，快提竿！", Phase.NoBite => round.BareHook ? "空钩没有引来任何鱼。" : "已收竿", _ => ""
                });
        }
        Hint.Visibility = ShowIf(auto || (settings.ShowOperationHints && HintText.Text.Length>0));
    }

        string WarningLabel(FishingMode mode, string warning)
        {
            if (string.IsNullOrEmpty(warning) || mode == FishingMode.Nightmare) return "";
            bool sprint = warning == "sprint";
            return mode == FishingMode.Story
                ? Tr(sprint ? "冲刺！松线" : "卸力！补线")
                : Tr(sprint ? "冲刺" : "卸力");
        }

        void UpdateGauge()
        {
            Hp.Width = 164*Math.Clamp(round.Stamina/round.MaxStamina,0,1);
            Needle.X = 1.64*round.Tension-2;
            RiskBar.Width = 1.64*Math.Clamp(round.UnhookProgress,0,100);
            RiskBar.Background = round.UnhookProgress >= 70 ? Brushes.IndianRed : Brushes.Orange;
            bool hasWarning = !string.IsNullOrEmpty(round.Warning);
            Warning.Visibility = ShowIf(hasWarning);
            string warningLabel = WarningLabel(round.ModeProfile.Mode, round.Warning);
            WarningText.Text = warningLabel;
            WarningText.Visibility = ShowIf(warningLabel.Length > 0);
            if (hasWarning)
                Warning.Background = round.Warning == "sprint" ? SprintWarning : ReleaseWarning;
            string hook = Now-Lake.StateAt < 1.6 ? Tr(round.Hook switch
            {
                HookQuality.Perfect => "精准刺鱼",
                HookQuality.Shallow => "浅钩", _ => ""
            }) : "";
            HintText.Text = Join(warningLabel, hook, Tr(round.Bands.Hint(round.Tension)));
        }
}
