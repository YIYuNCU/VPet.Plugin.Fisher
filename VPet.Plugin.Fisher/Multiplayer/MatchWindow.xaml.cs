using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using LinePutScript.Localization.WPF;

namespace VPet.Plugin.Fisher;

public partial class MatchWindow : Window
{
    readonly MatchRoom room;
    readonly MatchSession session;
    readonly Func<ContentSnapshot> content;
    readonly Setting settings;
    readonly ActionProtocol actions = new();
    readonly DispatcherTimer timer = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(25) };
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly List<Button> itemButtons = [];
    double previous, castStart, uiRefreshAt;
    bool held, closed, suppressClose, sceneConfigured;
    string selectedItemId = "";

    static string Tr(string key) => string.IsNullOrEmpty(key) ? "" : key.Translate();
    static string Fmt(string key, params object[] args)
    {
        string s = Tr(key);
        for (int i = 0; i < (args?.Length ?? 0); i++)
        {
            string v = args[i]?.ToString() ?? "";
            s = s.Replace("{" + i + "}", v).Replace("{c" + i + "}", v);
        }
        return s;
    }
    static string TrArg(string value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        if (value.Length <= 2 && value.All(char.IsDigit)) return value;
        string translated = value.Translate();
        return string.IsNullOrEmpty(translated) ? value : translated;
    }
    static string FmtArgs(string key, params string[] args) => Fmt(key, (args ?? []).Select(TrArg).Cast<object>().ToArray());
    static Visibility ShowIf(bool show) => show ? Visibility.Visible : Visibility.Collapsed;
    static Brush Brush(string hex) => (Brush)new BrushConverter().ConvertFromString(hex);

    internal MatchWindow(MatchRoom room, MatchSession session, Func<ContentSnapshot> content, Setting settings)
    {
        this.room = room;
        this.session = session;
        this.content = content;
        this.settings = settings ?? new Setting();
        InitializeComponent();
        LocalizeStaticUi();
        previous = Now;
        timer.Tick += OnTick;
        session.Changed += OnSessionChanged;
        room.CloseRequested += OnCloseRequested;
        Loaded += (_, _) =>
        {
            ConfigureScene();
            timer.Start();
        };
        Closed += OnClosed;
    }

    void LocalizeStaticUi()
    {
        Title = Tr("钓鱼对决");
        HpLabel.Text = Tr("鱼体力");
        TensionLabel.Text = Tr("鱼线张力");
        RiskLabel.Text = Tr("脱钩风险");
        ChargeLabel.Text = Tr("抛竿力度");
        Act.Content = Tr("抛竿");
        RankLabel.Text = Tr("排名");
        RevealLabel.Text = Tr("道具生效中");
        PlayersLabel.Text = Tr("玩家");
        EventsLabel.Text = Tr("最近渔获");
        ResultTitle.Text = Tr("对局结束");
    }

    double Now => clock.Elapsed.TotalSeconds;

    void ConfigureScene()
    {
        if (sceneConfigured) return;
        var data = content();
        var site = data?.SiteAt(session.Config.SiteId);
        if (site == null) return;
        Scene.Configure(data, site, session.Water.Weather, "", settings, actions);
        sceneConfigured = true;
        BuildItemButtons();
    }

    void OnSessionChanged()
    {
        if (closed) return;
        // Session events arrive on the UI thread; a throttled refresh is done in the timer tick.
    }

    void OnCloseRequested()
    {
        if (closed) return;
        Dispatcher.BeginInvoke(new Action(CloseSilently));
    }

    internal void CloseSilently()
    {
        if (closed) return;
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(CloseSilently));
            return;
        }
        suppressClose = true;
        try { Close(); } catch { }
    }

    void OnClosed(object sender, EventArgs e)
    {
        closed = true;
        timer.Stop();
        timer.Tick -= OnTick;
        session.Changed -= OnSessionChanged;
        room.CloseRequested -= OnCloseRequested;
        room.DetachWindow(this);
        try { Scene.Update(session.Round, Now, false, 0); } catch { }
        Content = null;
    }

    void OnRightDown(object sender, MouseButtonEventArgs e)
    {
        if (selectedItemId.Length > 0)
        {
            selectedItemId = "";
            RefreshUi();
            e.Handled = true;
        }
    }

    void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
    {
        if (suppressClose || closed) return;
        if (room.Phase == RoomPhase.Result)
        {
            room.ReturnToLobby();
            return;
        }
        if (room.Phase is not (RoomPhase.Running or RoomPhase.Preparing or RoomPhase.Committing))
            return;
        e.Cancel = true;
        string message = room.IsHost ? Tr("结束对局（作废并退还仍在场玩家入场费）") : Tr("弃权，入场费不退");
        if (MessageBox.Show(this, message, Tr("取消"), MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
            return;
        Dispatcher.BeginInvoke(new Action(() => room.LeaveMatchWindow()));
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
            if (selectedItemId.Length > 0) { selectedItemId = ""; RefreshUi(); }
            e.Handled = true;
        }
        else if (e.Key == Key.Space && Act.IsEnabled)
        {
            if (!e.IsRepeat) Input(true);
            e.Handled = true;
        }
        else if (e.Key is >= Key.D1 and <= Key.D5)
        {
            int index = e.Key - Key.D1;
            if (index >= 0 && index < itemButtons.Count) itemButtons[index].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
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
        if (!held || closed) return;
        held = false;
        Act.ReleaseMouseCapture();
    }

    void Input(bool down)
    {
        if (closed || down == held) return;
        if (!session.Running) return;
        held = down;
        if (session.Round.State == Phase.Ready)
        {
            if (down) castStart = Now;
            else
            {
                double power = Math.Clamp((Now - castStart) * MatchRules.BarSpeed, 0, 1);
                session.BeginCast(power);
            }
        }
        else if (down)
        {
            session.Round.Press();
        }
        RefreshUi();
    }

    void OnTick(object sender, EventArgs e)
    {
        if (closed) return;
        if (!sceneConfigured) ConfigureScene();
        double now = Now;
        double dt = now - previous;
        previous = now;
        if (dt > 2) dt = 2;
        if (dt < 0) dt = 0;
        if (session.Running)
        {
            session.Tick(dt, held);
            if (!session.Round.Active && session.Round.State != Phase.Ready && session.Running)
            {
                // FinishCast has already reported the result; ready the rod for the next cast.
                session.ResetRound();
            }
        }
        DrawScene(now);
        if (now >= uiRefreshAt)
        {
            uiRefreshAt = now + 0.1;
            RefreshUi();
        }
    }

    void DrawScene(double now)
    {
        var round = session.Round;
        double power = held && round.State == Phase.Ready ? Math.Clamp((now - castStart) * MatchRules.BarSpeed, 0, 1) : 0;
        if (held && round.State == Phase.Ready)
        {
            ChargeFill.Width = 180 * power;
            Percent.Text = ((int)Math.Round(power * 100)) + "%";
        }
        if (sceneConfigured)
        {
            try { Scene.Update(round, now, held, power); } catch { }
        }
    }

    void BuildItemButtons()
    {
        ItemsBar.Children.Clear();
        itemButtons.Clear();
        var expanded = new List<string>();
        foreach (var pair in session.Loadout)
            for (int i = 0; i < pair.Value; i++) expanded.Add(pair.Key);
        for (int i = 0; i < MatchItems.MaxLoadout; i++)
        {
            string id = i < expanded.Count ? expanded[i] : "";
            var btn = new Button
            {
                Width = 112, Height = 54, Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(3),
                Background = Brushes.White, Foreground = Brush("#12354A"), BorderBrush = Brush("#9CC9DD"),
                BorderThickness = new Thickness(1), Tag = id, FontSize = 11
            };
            btn.Click += (_, _) => OnItemClick(id);
            itemButtons.Add(btn);
            ItemsBar.Children.Add(btn);
        }
    }

    void OnItemClick(string itemId)
    {
        if (string.IsNullOrEmpty(itemId) || !session.Running) return;
        var def = MatchItems.Get(itemId);
        if (def == null) return;
        if (def.Target == MatchItemTarget.Opponent)
        {
            string reject = session.UseRejection(itemId, 0, session.Now);
            if (reject.Length > 0 && reject != "目标无效") { session.AddNotice(new NoticeMsg { Mid = session.MatchId, Kind = "reject", TextKey = reject }); return; }
            selectedItemId = selectedItemId == itemId ? "" : itemId;
            RefreshUi();
            return;
        }
        string reason = session.TryUseItem(itemId, session.selfId);
        if (reason.Length > 0)
            session.AddNotice(new NoticeMsg { Mid = session.MatchId, Kind = "reject", TextKey = reason });
        RefreshUi();
    }

    void UseItemOn(ulong targetId)
    {
        if (selectedItemId.Length == 0) return;
        string reason = session.TryUseItem(selectedItemId, targetId);
        if (reason.Length > 0)
            session.AddNotice(new NoticeMsg { Mid = session.MatchId, Kind = "reject", TextKey = reason });
        else
            selectedItemId = "";
        RefreshUi();
    }

    void RefreshUi()
    {
        if (closed) return;
        long now = session.Now;
        var round = session.Round;
        // Left top
        TopScore.Text = Tr("总分") + " " + (session.Result != null ? (session.Result.Rankings.FirstOrDefault(r => r.Id == session.selfId)?.Score ?? session.Score) : session.Score);
        TopUses.Text = Fmt("使用次数 {0}/3", session.LocalItems.UsesUsed) + " · " + Tr("渔获") + " " + session.Catches;
        var effects = session.LocalItems.VisibleEffects(now).Where(e => !e.IsPreGame).ToList();
        TopEffects.Text = effects.Count == 0 ? "" : Tr("道具生效中") + ": " + string.Join(" · ", effects.Select(e =>
        {
            string left = e.ExpiresAtMs > now && e.ExpiresAtMs < long.MaxValue - 1
                ? " " + Math.Ceiling((e.ExpiresAtMs - now) / 1000.0) + "s" : "";
            return Tr(MatchItemTexts.Name(e.ItemId)) + left;
        }));
        var pending = session.LocalItems.Pending;
        bool inf4 = pending != null && now < pending.ResolveAtMs;
        Inf4Border.Visibility = ShowIf(inf4 || session.LocalItems.HasActiveInf4(now));
        Inf4Text.Visibility = ShowIf(inf4);
        if (inf4)
            Inf4Text.Text = Tr("待生效干扰") + " · " + Fmt("倒计时 {c0}", Math.Max(0, Math.Ceiling((pending.ResolveAtMs - now) / 1000.0)) + "s");

        // Countdown overlay
        if (!session.CountdownDone && !session.Finished && !session.Canceled)
        {
            CountdownOverlay.Visibility = Visibility.Visible;
            CountdownText.Text = ((int)Math.Ceiling(session.CountdownRemainingMs / 1000.0)).ToString();
        }
        else CountdownOverlay.Visibility = Visibility.Collapsed;

        // Gauge
        bool showGauge = round.Active && round.Target != null;
        GaugePlate.Opacity = showGauge ? 1 : 0.45;
        double hpRatio = showGauge && round.MaxStamina > 0 ? Math.Clamp(round.Stamina / round.MaxStamina, 0, 1) : 0;
        Hp.Width = 160 * hpRatio;
        double tension = showGauge ? Math.Clamp(round.Tension, 0, 100) : 0;
        if (showGauge)
        {
            var bands = round.Bands;
            var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
            var colors = new[] { Color.FromRgb(239, 98, 98), Color.FromRgb(255, 218, 82), Color.FromRgb(53, 189, 128) };
            int[] idx = [0, 1, 2, 1, 0];
            int j = 0;
            foreach (var edge in bands.Edges)
            {
                brush.GradientStops.Add(new GradientStop(colors[idx[j++]], edge / 100));
                brush.GradientStops.Add(new GradientStop(colors[idx[j]], edge / 100));
            }
            Range.Background = brush;
            Needle.X = 160 * tension / 100.0;
        }
        RiskBar.Width = showGauge ? 160 * Math.Clamp(round.UnhookProgress / UnhookMath.Threshold, 0, 1) : 0;
        bool hideHints = round.HintsHidden;
        Warning.Visibility = ShowIf(showGauge && !hideHints && !string.IsNullOrEmpty(round.Warning));
        if (Warning.Visibility == Visibility.Visible)
        {
            WarningText.Text = round.Warning == "sprint" ? Tr("收线") : Tr("放线");
            Warning.Background = Brush("#E87A302D");
        }
        bool charging = held && round.State == Phase.Ready;
        Charge.Visibility = ShowIf(charging);
        Percent.Visibility = ShowIf(settings.ShowChargePercent);
        Act.IsEnabled = session.Running && !session.Finished && !session.Canceled;
        Act.Content = Tr(round.State switch
        {
            Phase.Ready => held ? "抛竿" : "抛竿",
            Phase.Waiting => "等一等",
            Phase.Bite => "提竿！",
            Phase.Fighting => "按住收线",
            _ => "抛竿"
        });
        string hint = "";
        if (!session.Running)
        {
            if (session.Finished) hint = Tr("对局结束");
            else if (session.Canceled) hint = Tr("对局已作废，入场费已退还");
            else if (!session.CountdownDone) hint = Tr("对局即将开始，请确认");
        }
        else if (round.State == Phase.Ready) hint = Tr("抛竿");
        else if (round.State == Phase.Waiting)
            hint = hideHints ? Tr("等待对手上钩") : Tr("候鱼");
        else if (round.State == Phase.Bite)
            hint = hideHints ? Tr("提竿！") : Tr("提竿！");
        else if (round.State == Phase.Fighting)
            hint = hideHints ? Tr("按住收线") : Tr(round.Bands.Hint(round.Tension));
        if (selectedItemId.Length > 0) hint = Tr("选择一个对手");
        if (string.IsNullOrEmpty(hint) && !string.IsNullOrEmpty(session.Events.LastOrDefault()?.TextKey))
        {
            var last = session.Events.Last();
            hint = FmtArgs(last.TextKey, last.Args);
        }
        HintText.Text = hint;

        // Item bar
        for (int i = 0; i < itemButtons.Count; i++)
        {
            var btn = itemButtons[i];
            string id = btn.Tag as string ?? "";
            if (id.Length == 0)
            {
                btn.Content = "—";
                btn.IsEnabled = false;
                btn.BorderBrush = Brush("#9CC9DD");
                continue;
            }
            var def = MatchItems.Get(id);
            int remaining = session.LocalItems.Remaining(id);
            ulong checkTarget = def.Target == MatchItemTarget.Opponent
                ? (session.Players.FirstOrDefault(p => !p.IsSelf && p.Connected)?.Id ?? 0UL)
                : session.selfId;
            string reason = session.UseRejection(id, checkTarget, now);
            bool usable = session.Running && reason.Length == 0;
            btn.IsEnabled = usable;
            long cooldownLeft = session.LocalItems.LastUseAtMs == long.MinValue ? 0 :
                Math.Max(0, MatchItems.SharedCooldownMs - (now - session.LocalItems.LastUseAtMs));
            string cooldownLine = cooldownLeft > 0
                ? "\n" + Fmt("冷却中，还差 {c0} 秒", Math.Ceiling(cooldownLeft / 1000.0).ToString("0")) : "";
            btn.Content = Tr(MatchItemTexts.Name(id)) + "\n×" + remaining + cooldownLine;
            btn.ToolTip = Tr(MatchItemTexts.Description(id)) + (reason.Length > 0 ? "\n" + Tr(reason) : "");
            btn.BorderBrush = selectedItemId == id ? Brush("#E6583E") : Brush("#9CC9DD");
            btn.BorderThickness = new Thickness(selectedItemId == id ? 3 : 1);
            if (MatchItems.IsDefense(id) && inf4)
                btn.Background = Brush("#FFE7E2");
            else
                btn.Background = Brush("#F4FBFF");
        }

        // Right top
        long remainingMs = Math.Max(0, session.RemainingMs);
        TimeText.Text = Fmt("倒计时 {c0}", (remainingMs / 1000 / 60).ToString("00") + ":" + (remainingMs / 1000 % 60).ToString("00"));
        int playerCount = Math.Max(MultiplayerRules.MinPlayers, session.Players.Count);
        long pot = session.Result?.Pot ?? MultiplayerRules.Pot(playerCount);
        long winnerPool = session.Result != null ? session.Result.PayoutEach : MultiplayerRules.WinnerPool(playerCount);
        PotText.Text = $"{Fmt("入场费 {0}", MultiplayerRules.EntryFee)} · {Tr("奖池")} {pot} · {Tr("冠军可得")} {winnerPool}";
        var site = content()?.SiteAt(session.Config.SiteId);
        string siteName = site != null ? site.Name.Text(LocalizeCore.CurrentCulture ?? "zh-Hans", s => s.Translate()) : session.Config.SiteId;
        string[] weather = ["晴天", "多云", "小雨", "大雨", "大雾", "特殊天气"];
        string weatherName = Tr(weather[Math.Clamp(session.Water.Weather, 0, weather.Length - 1)]);
        string tide = session.Water.HighTide ? Tr("涨潮") : Tr("退潮");
        SiteText.Text = $"{siteName} · {weatherName} · {tide} · {session.Water.Hour:00}:00 · {session.Config.DurationMinutes} {Tr("分钟")}";

        BuildRankings();
        BuildOpponents(now, inf4);
        BuildReveals();
        BuildEvents();
        BuildResult();
    }

    void BuildRankings()
    {
        RankPanel.Children.Clear();
        var ordered = session.Players
            .OrderByDescending(p => p.Connected)
            .ThenByDescending(p => p.Score)
            .ThenByDescending(p => p.BestGrams)
            .ThenBy(p => p.Id)
            .ToList();
        int rank = 0;
        foreach (var p in ordered)
        {
            rank++;
            string statusKey = p.Status switch
            {
                "bite" => "咬钩", "fighting" => "收线", "caught" => "最近渔获", "escaped" => "逃脱",
                "offline" => "离线", "finished" => "对局结束", _ => p.Connected ? "候鱼" : "已放弃"
            };
            var text = Label($"{rank}. {p.Name}{(p.IsSelf ? " (★)" : "")} · {Tr("积分")} {p.Score} · {Tr("渔获")} {p.Catches} · {Tr(statusKey)}", 12, p.IsSelf);
            RankPanel.Children.Add(text);
        }
    }

    TextBlock Label(string text, double size, bool bold = false)
    {
        return new TextBlock
        {
            Text = text, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = Brush("#173E52"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 1)
        };
    }

    void BuildOpponents(long now, bool inf4)
    {
        OpponentPanel.Children.Clear();
        foreach (var p in session.Players.Where(p => !p.IsSelf))
        {
            var card = new Border
            {
                Background = selectedItemId.Length > 0 && p.Connected ? Brush("#FFF4E5") : Brushes.White,
                BorderBrush = selectedItemId.Length > 0 && p.Connected ? Brush("#E6583E") : Brush("#CFE4EE"),
                BorderThickness = new Thickness(selectedItemId.Length > 0 && p.Connected ? 2 : 1),
                CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 0, 0, 5)
            };
            var stack = new StackPanel();
            var header = Label($"{p.Name} · {Tr("总分")} {p.Score} · {Tr("最高单尾")} {p.BestGrams} {Tr("克")}", 12, true);
            stack.Children.Add(header);
            string statusKey = p.Status switch
            {
                "bite" => "咬钩", "fighting" => "收线", "caught" => "最近渔获", "escaped" => "逃脱",
                "offline" => "离线", "finished" => "对局结束", _ => p.Connected ? "候鱼" : "已放弃"
            };
            stack.Children.Add(Label(Tr(statusKey) + " · " + Tr("积分") + " " + p.Score, 11));
            if (p.Active.Length > 0)
                stack.Children.Add(Label(Tr("道具生效中") + ": " + string.Join(" · ", p.Active.Select(a => Tr(MatchItemTexts.Name(a)))), 11));
            card.Child = stack;
            if (selectedItemId.Length > 0 && p.Connected)
                card.Cursor = Cursors.Hand;
            card.MouseLeftButtonUp += (_, _) =>
            {
                if (selectedItemId.Length > 0 && p.Connected) UseItemOn(p.Id);
            };
            OpponentPanel.Children.Add(card);
        }
    }

    void BuildReveals()
    {
        RevealPanel.Children.Clear();
        if (session.Reveals.Count == 0)
        {
            RevealPanel.Children.Add(Label(Tr("道具生效中") + " · " + Tr("暂无记录"), 11));
            return;
        }
        // Merge latest reveal data per opponent (preload/omni/scope coexist).
        var merged = new Dictionary<ulong, RevealTargetDto>();
        foreach (var reveal in session.Reveals)
        {
            if (reveal?.Targets == null) continue;
            foreach (var target in reveal.Targets)
                if (target != null) merged[target.Id] = target;
        }
        if (merged.Count == 0)
        {
            RevealPanel.Children.Add(Label(Tr("道具生效中") + " · " + Tr("暂无记录"), 11));
            return;
        }
        foreach (var pair in merged)
        {
            var target = pair.Value;
            var player = session.Players.FirstOrDefault(p => p.Id == target.Id);
            string name = player?.Name ?? target.Id.ToString();
            var items = (target.Items ?? []).Select(i =>
                (i.Used ? "✓ " : "○ ") + Tr(MatchItemTexts.Name(i.ItemId)) + " ×" + i.Remaining).ToArray();
            string text = Tr("已揭示对手道具信息") + " · " + name +
                          (items.Length > 0 ? ": " + string.Join(" · ", items) : "") +
                          " · " + Fmt("使用次数 {0}/3", target.UsesLeft);
            RevealPanel.Children.Add(Label(text, 11));
        }
    }

    void BuildEvents()
    {
        EventLog.Children.Clear();
        foreach (var e in session.Events.AsEnumerable().Reverse().Take(10))
        {
            string text = e.Args.Length > 0 ? FmtArgs(e.TextKey, e.Args) : Tr(e.TextKey);
            if (string.IsNullOrEmpty(text)) continue;
            EventLog.Children.Add(Label(text, 11));
        }
    }

    void BuildResult()
    {
        if (session.Result == null)
        {
            if (session.Canceled)
            {
                ResultOverlay.Visibility = Visibility.Visible;
                ResultTitle.Text = Tr("对局已作废，入场费已退还");
                ResultSummary.Text = "";
                ResultRankPanel.Children.Clear();
                if (ResultButtons.Children.Count == 0)
                    ResultButtons.Children.Add(ActionButton(Tr("离开"), () => room.LeaveMatchWindow(), true));
            }
            else ResultOverlay.Visibility = Visibility.Collapsed;
            return;
        }
        if (ResultButtons.Children.Count > 0)
        {
            ResultOverlay.Visibility = Visibility.Visible;
            return;
        }
        ResultOverlay.Visibility = Visibility.Visible;
        var r = session.Result;
        bool host = room.IsHost;
        ResultTitle.Text = Tr("对局结束");
        var my = r.Rankings.FirstOrDefault(x => x.Id == session.selfId);
        bool winner = r.WinnerIds?.Contains(session.selfId) == true || r.WinnerId == session.selfId;
        ResultSummary.Text =
            $"{Tr("冠军")}: {(r.Rankings.FirstOrDefault(x => x.Rank == 1) is { } w ? (session.Players.FirstOrDefault(p => p.Id == w.Id)?.Name ?? "?") : "?")} · " +
            $"{Fmt("入场费 {0}", MultiplayerRules.EntryFee)} · {Tr("奖池")} {r.Pot} · {Fmt("冠军实得 {0}", r.PayoutEach)} · " +
            $"{Fmt("回收 {0}", r.Recycled)} · {Tr("积分")} {my?.Score ?? 0} · {(winner ? Tr("冠军") : Fmt("第 {c0} 名", my?.Rank ?? 4))}";
        ResultRankPanel.Children.Clear();
        foreach (var rank in r.Rankings)
        {
            var p = session.Players.FirstOrDefault(x => x.Id == rank.Id);
            ResultRankPanel.Children.Add(Label(
                $"{Fmt("第 {c0} 名", rank.Rank)} · {p?.Name ?? rank.Id.ToString()} · {Tr("总分")} {rank.Score} · {Tr("最高单尾")} {rank.BestGrams} {Tr("克")} · {Tr("最高分")} {rank.BestScore}",
                13, p?.IsSelf == true));
        }
        ResultButtons.Children.Add(ActionButton(Tr("再来一局（回等待厅）"), () =>
        {
            room.ReturnToLobby();
            OnCloseRequested();
        }, true));
        ResultButtons.Children.Add(ActionButton(Tr("离开"), () =>
        {
            room.ReturnToLobby();
            OnCloseRequested();
        }));
    }

    Button ActionButton(string text, Action click, bool primary = false)
    {
        var b = new Button
        {
            Content = text, Padding = new Thickness(16, 8, 16, 8), Margin = new Thickness(6),
            Background = primary ? Brush("#0F7EA6") : Brushes.White,
            Foreground = primary ? Brushes.White : Brush("#12354A"), BorderBrush = Brush("#9CC9DD"),
            BorderThickness = new Thickness(1), Cursor = Cursors.Hand
        };
        b.Click += (_, _) => click?.Invoke();
        return b;
    }
}
