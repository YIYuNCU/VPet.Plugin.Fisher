using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LinePutScript.Localization.WPF;

namespace VPet.Plugin.Fisher;

// Compact lobby tab inserted into the host VPet visitor table. Shop, backpack, rules and records live in OnlineWindow.
internal sealed class MatchLobbyTab : TabItem, IDisposable
{
    readonly MatchRoom room;
    readonly Func<ContentSnapshot> content;
    readonly Action<string> openOnline;
    readonly ScrollViewer scroll;
    bool disposed;
    bool suppressConfig;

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

    Brush Ink => TryFindResource("PrimaryText") as Brush ?? Brushes.Black;
    Brush Muted => TryFindResource("DARKPrimaryDark") as Brush ?? new SolidColorBrush(Color.FromRgb(2, 144, 213));
    Brush Accent => TryFindResource("DARKPrimary") as Brush ?? new SolidColorBrush(Color.FromRgb(3, 155, 229));
    Brush Line => TryFindResource("SecondaryLight") as Brush ?? new SolidColorBrush(Color.FromRgb(173, 215, 249));
    static Brush Paper => Brushes.White;

    public MatchLobbyTab(MatchRoom room, Func<ContentSnapshot> content, Action<string> openOnline = null)
    {
        this.room = room;
        this.content = content;
        this.openOnline = openOnline;
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/VPet-Simulator.Windows.Interface;component/ResourceStyle.xaml", UriKind.Relative)
        });
        Header = Tr("钓鱼对局");
        scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(12)
        };
        Content = scroll;
        room.Changed += OnChanged;
        room.Detached += OnDetached;
        Refresh();
    }

    void OnChanged()
    {
        if (disposed) return;
        if (Dispatcher.CheckAccess()) Refresh();
        else Dispatcher.BeginInvoke(new Action(Refresh));
    }

    void OnDetached()
    {
        if (disposed) return;
        Dispose();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        room.Changed -= OnChanged;
        room.Detached -= OnDetached;
        Content = null;
    }

    TextBlock Label(string text, double size = 13, bool bold = false, Brush brush = null) => new()
    {
        Text = text ?? "",
        FontSize = size,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        Foreground = brush ?? Ink,
        TextWrapping = TextWrapping.Wrap,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(0, 2, 0, 2)
    };

    Border Card(UIElement child, int margin = 5) => new()
    {
        Child = child,
        Background = Paper,
        BorderBrush = Line,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(12, 8, 12, 8),
        Margin = new Thickness(0, margin, 0, margin)
    };

    Button Btn(string text, Action click, bool enabled = true, bool primary = false)
    {
        var b = new Button
        {
            Content = text,
            IsEnabled = enabled,
            Padding = new Thickness(12, 5, 12, 5),
            Margin = new Thickness(4),
            MinWidth = 72,
            Cursor = System.Windows.Input.Cursors.Hand
        };
        if (TryFindResource(primary ? "ThemedButtonStyle" : "SecondaryBorderedButtonStyle") is Style style)
            b.Style = style;
        b.Click += (_, _) => click?.Invoke();
        return b;
    }

    void Refresh()
    {
        if (disposed) return;
        double offset = scroll?.VerticalOffset ?? 0;
        var panel = new StackPanel { MaxWidth = 1060 };
        panel.Children.Add(Label(Tr("多人联机钓鱼"), 20, true));
        if (!room.MultiplayerUnlocked)
        {
            panel.Children.Add(Card(new StackPanel
            {
                Children =
                {
                    Label(Tr("未解锁多人对战"), 15, true),
                    Label(Tr(MatchStoryTexts.UnlockHint), 13, false, Muted),
                    Label(Tr("请与可信好友进行对局"), 12, false, Muted)
                }
            }));
            scroll.Content = panel;
            return;
        }
        if (room.Phase != RoomPhase.Lobby)
        {
            string activePhaseText = room.Phase switch
            {
                RoomPhase.Preparing or RoomPhase.Committing => Tr("对局即将开始，请确认"),
                RoomPhase.Running => Tr("对局进行中"),
                RoomPhase.Result => Tr("对局结束"),
                _ => ""
            };
            if (activePhaseText.Length > 0) panel.Children.Add(Card(Label(activePhaseText, 14, true, Accent)));
            if (!string.IsNullOrEmpty(room.Notice))
            {
                var args = string.IsNullOrEmpty(room.NoticeArgs) ? [] : room.NoticeArgs.Split('|');
                panel.Children.Add(Card(Label(Fmt(room.Notice, args), 13, true, Accent)));
            }
            scroll.Content = panel;
            scroll.UpdateLayout();
            scroll.ScrollToVerticalOffset(offset);
            return;
        }

        var self = room.Members.FirstOrDefault(m => m.Id == room.selfId);
        bool localReady = self?.Ready == true;

        // Host / room configuration (the only setup kept in the visitor table).
        if (room.IsHost)
        {
            var cfg = new StackPanel();
            cfg.Children.Add(Label(Tr("房主设置"), 15, true));
            var fields = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            var siteField = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 16, 4) };
            siteField.Children.Add(Label(Tr("钓场"), 13));
            var siteBox = new ComboBox
            {
                Width = 150,
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            siteBox.SetResourceReference(FrameworkElement.StyleProperty, "StandardComboBoxStyle");
            var sites = new[] { "lake", "creek", "coast" };
            var snapshot = content();
            foreach (var site in sites)
            {
                var def = snapshot?.SiteAt(site);
                string name = def != null ? def.Name.Text(LocalizeCore.CurrentCulture ?? "zh-Hans", s => s.Translate()) : site;
                siteBox.Items.Add(new ComboBoxItem { Content = name, Tag = site });
            }
            suppressConfig = true;
            siteBox.SelectedIndex = Math.Max(0, Array.IndexOf(sites, room.Config.SiteId));
            suppressConfig = false;
            siteField.Children.Add(siteBox);
            fields.Children.Add(siteField);

            var durationField = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            durationField.Children.Add(Label(Tr("时长"), 13));
            var durationBox = new ComboBox
            {
                Width = 96,
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            durationBox.SetResourceReference(FrameworkElement.StyleProperty, "StandardComboBoxStyle");
            foreach (var d in MatchConfig.AllowedDurations)
                durationBox.Items.Add(new ComboBoxItem { Content = d + " " + Tr("分钟"), Tag = d });
            suppressConfig = true;
            durationBox.SelectedIndex = Math.Max(0, Array.IndexOf(MatchConfig.AllowedDurations, room.Config.DurationMinutes));
            suppressConfig = false;
            durationField.Children.Add(durationBox);
            fields.Children.Add(durationField);
            cfg.Children.Add(fields);

            bool configEnabled = room.Phase == RoomPhase.Lobby;
            siteBox.IsEnabled = configEnabled;
            durationBox.IsEnabled = configEnabled;
            siteBox.SelectionChanged += (_, _) =>
            {
                if (suppressConfig || siteBox.SelectedItem is not ComboBoxItem { Tag: string site }) return;
                room.SetHostConfig(site, room.Config.DurationMinutes);
            };
            durationBox.SelectionChanged += (_, _) =>
            {
                if (suppressConfig || durationBox.SelectedItem is not ComboBoxItem { Tag: int duration }) return;
                room.SetHostConfig(room.Config.SiteId, duration);
            };
            panel.Children.Add(Card(cfg));
        }
        else
        {
            var siteDef = content()?.SiteAt(room.Config.SiteId);
            string siteName = siteDef != null
                ? siteDef.Name.Text(LocalizeCore.CurrentCulture ?? "zh-Hans", s => s.Translate()) : room.Config.SiteId;
            panel.Children.Add(Card(Label($"{Tr("钓场")}: {siteName} · {Tr("时长")}: {room.Config.DurationMinutes} {Tr("分钟")}", 13)));
        }

        if (!string.IsNullOrEmpty(room.Notice))
        {
            var args = string.IsNullOrEmpty(room.NoticeArgs) ? [] : room.NoticeArgs.Split('|');
            panel.Children.Add(Card(Label(Fmt(room.Notice, args), 13, true, Accent)));
        }

        // Players and ready state.
        var members = room.Members.Where(m => m.Connected).ToList();
        var memberPanel = new StackPanel();
        memberPanel.Children.Add(Label($"{Tr("玩家")} · {members.Count}/{MultiplayerRules.MaxPlayers}", 14, true));
        foreach (var m in members)
        {
            var parts = new List<string> { m.Name };
            if (m.IsHost) parts.Add(Tr("房主"));
            parts.Add(Tr(m.Spectator ? "旁观" : m.Ready ? "已准备" : "未准备"));
            int count = m.Id == room.selfId ? room.LocalLoadoutCount : m.LoadoutCount;
            parts.Add(Fmt("携带 {0}/5", count));
            memberPanel.Children.Add(Label(string.Join(" · ", parts), 13, m.IsHost));
        }
        panel.Children.Add(Card(memberPanel));

        // Ready / start actions and the jump button to the online hub.
        var actionsRow = new WrapPanel();
        actionsRow.Children.Add(Btn(Tr(localReady ? "取消准备" : "准备"), () => room.ToggleLocalReady(), room.Phase == RoomPhase.Lobby));
        if (room.IsHost)
        {
            actionsRow.Children.Add(Btn(Tr("开始对局"), () => room.StartMatch(),
                room.Phase == RoomPhase.Lobby && room.CanStart(out _), true));
            if (room.Phase is RoomPhase.Preparing or RoomPhase.Committing)
                actionsRow.Children.Add(Btn(Tr("取消"), () => room.CancelPreStart("host_cancelled"), true));
        }
        if (openOnline != null)
            actionsRow.Children.Add(Btn(Tr(MatchOnlineTexts.OpenHome), () => openOnline("home")));
        if (room.IsHost)
        {
            if (!room.CanStart(out var why))
                actionsRow.Children.Add(Label(Tr(why), 12, false, Muted));
        }
        else
        {
            actionsRow.Children.Add(Label(room.Phase == RoomPhase.Lobby ? Tr("等待房主开始") : Tr("对局进行中"), 12, false, Muted));
        }
        panel.Children.Add(Card(actionsRow));

        scroll.Content = panel;
        scroll.UpdateLayout();
        scroll.ScrollToVerticalOffset(offset);
    }
}
