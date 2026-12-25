using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using LinePutScript.Localization.WPF;

namespace VPet.Plugin.Fisher;

// Online-mode hub: main page with shop and backpack as separate pages, plus a jump button to the visitor table.
public partial class OnlineWindow : Window
{
    readonly SettlementService settlement;
    readonly Func<ContentSnapshot> content;
    readonly Func<MatchRoom> roomProvider;
    readonly MatchLoadoutDraft draft;
    readonly Action openVisitorTable;
    string page = "home";
    string notice = "";
    double scrollOffset;
    bool closed;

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
    static string ItemName(string id) => Tr(MatchItemTexts.Name(id));
    static string ItemDesc(string id) => Tr(MatchItemTexts.Description(id));
    static Visibility ShowIf(bool show) => show ? Visibility.Visible : Visibility.Collapsed;

    Brush Ink => TryFindResource("PrimaryText") as Brush ?? Brushes.Black;
    Brush Muted => TryFindResource("DARKPrimaryDark") as Brush ?? new SolidColorBrush(Color.FromRgb(2, 144, 213));
    Brush Accent => TryFindResource("DARKPrimary") as Brush ?? new SolidColorBrush(Color.FromRgb(3, 155, 229));
    Brush Soft => TryFindResource("PrimaryLight") as Brush ?? new SolidColorBrush(Color.FromRgb(163, 226, 255));
    Brush Line => TryFindResource("SecondaryLight") as Brush ?? new SolidColorBrush(Color.FromRgb(173, 215, 249));
    static Brush Paper => Brushes.White;
    static Brush Warm => new SolidColorBrush(Color.FromRgb(178, 106, 0));

    internal OnlineWindow(SettlementService settlement, Func<ContentSnapshot> content,
        Func<MatchRoom> roomProvider, MatchLoadoutDraft draft, Action openVisitorTable = null)
    {
        this.settlement = settlement;
        this.content = content ?? (() => new ContentSnapshot(new([], [])));
        this.roomProvider = roomProvider;
        this.draft = draft ?? new MatchLoadoutDraft();
        this.openVisitorTable = openVisitorTable;
        InitializeComponent();
        LocalizeStatic();
        Refresh();
    }

    void LocalizeStatic()
    {
        BackButton.Content = Tr("返回");
        CloseButton.Content = Tr("关闭");
    }

    public void Navigate(string target, bool clearNotice = true)
    {
        page = target is "shop" or "backpack" ? target : "home";
        if (clearNotice) notice = "";
        if (!closed) { scrollOffset = 0; Refresh(); }
    }

    public void RefreshExternal()
    {
        if (!closed) Refresh();
    }

    void OnLoaded(object sender, RoutedEventArgs e) => Refresh();
    void OnActivated(object sender, EventArgs e) { if (!closed) Refresh(); }
    void OnBack(object sender, RoutedEventArgs e)
    {
        if (page == "home") { Close(); return; }
        Navigate("home");
    }
    void OnClose(object sender, RoutedEventArgs e) => Close();

    void OnClosed(object sender, EventArgs e)
    {
        closed = true;
        Body.Children.Clear();
        Content = null;
    }

    void Refresh()
    {
        if (closed) return;
        bool unlocked = settlement?.MultiplayerUnlocked == true;
        if (unlocked) draft.Prune(id => settlement.MatchItemStock(id));
        long coins = settlement?.Journal?.Coins ?? 0;
        string mode = Tr(MatchOnlineTexts.ModeName);
        Title = mode;
        BalanceText.Text = $"{Tr("渔币")}: {coins}";
        BackButton.Visibility = ShowIf(page != "home");
        PageTitle.Text = page switch
        {
            "shop" => Tr("商店"),
            "backpack" => Tr(MatchOnlineTexts.Backpack),
            _ => mode
        };
        PageSubtitle.Text = page == "home" ? Tr(MatchOnlineTexts.OnlineMode) : mode;
        Body.Children.Clear();
        switch (page)
        {
            case "shop": BuildShop(unlocked); break;
            case "backpack": BuildBackpack(unlocked); break;
            default: BuildHome(unlocked); break;
        }
        Scroll.UpdateLayout();
        if (scrollOffset > 0 && page != "home") Scroll.ScrollToVerticalOffset(scrollOffset);
        else Scroll.ScrollToTop();
    }

    TextBlock Label(string text, double size = 14, bool bold = false, Brush brush = null) => new()
    {
        Text = text ?? "",
        FontSize = size,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        Foreground = brush ?? Ink,
        TextWrapping = TextWrapping.Wrap,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(0, 2, 0, 2)
    };

    Border Card(UIElement child, double margin = 5, Brush background = null) => new()
    {
        Child = child,
        Background = background ?? Paper,
        BorderBrush = Line,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(10),
        Padding = new Thickness(14, 10, 14, 10),
        Margin = new Thickness(0, margin, 0, margin)
    };

    Button Btn(string text, Action click, bool enabled = true, bool primary = false)
    {
        var b = new Button
        {
            Content = text,
            IsEnabled = enabled,
            Padding = new Thickness(14, 6, 14, 6),
            Margin = new Thickness(4),
            MinWidth = 72,
            Cursor = Cursors.Hand
        };
        if (TryFindResource(primary ? "PrimaryButton" : "Tile") is Style style) b.Style = style;
        if (!primary)
        {
            b.Background = Brushes.White;
            b.Foreground = Ink;
            b.BorderBrush = Line;
            b.BorderThickness = new Thickness(1.5);
        }
        b.Click += (_, _) => click?.Invoke();
        return b;
    }

    void AddNotice(StackPanel panel)
    {
        if (string.IsNullOrEmpty(notice)) return;
        var card = Card(Label(Tr(notice), 13, true, Accent));
        card.Background = Soft;
        card.BorderBrush = Accent;
        panel.Children.Add(card);
    }

    void BuildHome(bool unlocked)
    {
        if (!unlocked)
        {
            var locked = new StackPanel();
            locked.Children.Add(Label(Tr("未解锁多人对战"), 18, true));
            locked.Children.Add(Label(Tr(MatchStoryTexts.UnlockHint), 14));
            locked.Children.Add(Label(Tr("请与可信好友进行对局"), 12, false, Muted));
            Body.Children.Add(Card(locked, 8));
            return;
        }

        AddNotice(Body);
        int totalStock = MatchItems.All.Sum(i => settlement?.MatchItemStock(i.Id) ?? 0);
        var intro = new StackPanel();
        intro.Children.Add(Label(Tr(MatchOnlineTexts.Tagline), 14));
        var chips = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        chips.Children.Add(Chip(Fmt("已持有 {0}", totalStock)));
        intro.Children.Add(chips);
        Body.Children.Add(Card(intro, 6));

        var grid = new UniformGrid { Columns = 2, Margin = new Thickness(-5, 2, -5, 2) };
        grid.Children.Add(FeatureButton(
            Tr("商店"), Tr(MatchOnlineTexts.ShopIntro), () => Navigate("shop")));
        grid.Children.Add(FeatureButton(
            Tr(MatchOnlineTexts.Backpack), Tr(MatchOnlineTexts.BackpackIntro), () => Navigate("backpack")));
        Body.Children.Add(grid);

        var jump = Btn(Tr(MatchOnlineTexts.OpenVisitor), OpenVisitorTable, true, true);
        jump.MinWidth = 200;
        jump.Padding = new Thickness(18, 10, 18, 10);
        jump.FontSize = 15;
        jump.HorizontalAlignment = HorizontalAlignment.Left;
        jump.Margin = new Thickness(5, 8, 5, 4);
        Body.Children.Add(jump);
    }

    void OpenVisitorTable()
    {
        if (openVisitorTable != null)
        {
            openVisitorTable();
            return;
        }
        notice = MatchOnlineTexts.VisitorUnavailable;
        Refresh();
    }

    Border Chip(string text) => new()
    {
        Background = Soft,
        CornerRadius = new CornerRadius(10),
        Padding = new Thickness(10, 4, 10, 4),
        Margin = new Thickness(0, 0, 8, 0),
        Child = new TextBlock { Text = text, Foreground = Ink, FontSize = 12, FontWeight = FontWeights.SemiBold }
    };

    Button FeatureButton(string title, string detail, Action click)
    {
        var stack = new StackPanel();
        stack.Children.Add(Label(title, 20, true, Accent));
        stack.Children.Add(Label(detail, 12, false, Muted));
        var arrow = Label("→", 16, true, Accent);
        arrow.HorizontalAlignment = HorizontalAlignment.Right;
        arrow.Margin = new Thickness(0, 4, 2, 0);
        stack.Children.Add(arrow);
        var button = new Button
        {
            Content = stack,
            Padding = new Thickness(16, 12, 16, 10),
            Margin = new Thickness(5),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Cursor = Cursors.Hand
        };
        if (TryFindResource("Tile") is Style style) button.Style = style;
        button.Background = Brushes.White;
        button.Foreground = Ink;
        button.BorderBrush = Line;
        button.BorderThickness = new Thickness(1.5);
        button.Click += (_, _) => click?.Invoke();
        return button;
    }

    void BuildShop(bool unlocked)
    {
        Body.Children.Add(Label(Tr(MatchOnlineTexts.ShopIntro), 13, false, Muted));
        if (unlocked) AddNotice(Body);

        if (!unlocked)
        {
            var locked = new StackPanel();
            locked.Children.Add(Label(Tr("未解锁多人对战"), 18, true));
            locked.Children.Add(Label(Tr(MatchStoryTexts.UnlockHint), 14));
            Body.Children.Add(Card(locked, 8));
            return;
        }

        var room = roomProvider?.Invoke();
        bool roomLocked = room != null && (room.Phase != RoomPhase.Lobby || room.IsLocalReady);
        if (roomLocked)
        {
            string reason = room.Phase != RoomPhase.Lobby ? "对局进行中" : "准备阶段已结束";
            Body.Children.Add(Card(Label(Tr(reason), 12, true, Accent), 4));
        }

        long coins = settlement?.Journal?.Coins ?? 0;
        bool readOnly = settlement?.ReadOnly == true;
        foreach (var def in MatchItems.All)
        {
            int stock = settlement?.MatchItemStock(def.Id) ?? 0;
            bool canBuy = !readOnly && !roomLocked && stock < MatchItems.MaxStockPerItem && coins >= def.Price;
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var info = new StackPanel();
            info.Children.Add(Label($"{ItemName(def.Id)} ({def.Id})", 15, true));
            info.Children.Add(Label(ItemDesc(def.Id), 12, false, Muted));
            row.Children.Add(info);

            var meta = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 8, 0) };
            var price = Label($"{def.Price} {Tr("渔币")}", 14, true, Warm);
            price.HorizontalAlignment = HorizontalAlignment.Right;
            meta.Children.Add(price);
            var owned = Label(Fmt(MatchOnlineTexts.OwnedCount, stock), 12, false, Muted);
            owned.HorizontalAlignment = HorizontalAlignment.Right;
            meta.Children.Add(owned);
            Grid.SetColumn(meta, 1);
            row.Children.Add(meta);

            var buy = Btn(Tr("购买"), () => Buy(def.Id), canBuy, true);
            buy.MinWidth = 76;
            buy.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(buy, 2);
            row.Children.Add(buy);

            Body.Children.Add(Card(row, 3));
        }
    }

    void Buy(string id)
    {
        var def = MatchItems.Get(id);
        if (def == null) { notice = "道具无效"; Refresh(); return; }
        var room = roomProvider?.Invoke();
        TradeResult result;
        if (room != null)
        {
            result = room.BuyItem(id);
        }
        else if (settlement != null)
        {
            if (!settlement.MultiplayerUnlocked) result = new(false, 0, "未解锁多人对战");
            else if (settlement.ReadOnly) result = new(false, 0, "存档只读，无法参与对局");
            else result = settlement.BuyMatchItem(id);
        }
        else result = new(false, 0, "购买失败");
        notice = result.Ok ? Fmt("已购买 {c0}", ItemName(id)) : Tr(result.Error);
        Refresh();
    }

    void BuildBackpack(bool unlocked)
    {
        Body.Children.Add(Label(Tr(MatchOnlineTexts.BackpackIntro), 13, false, Muted));
        if (unlocked) AddNotice(Body);

        if (!unlocked)
        {
            var locked = new StackPanel();
            locked.Children.Add(Label(Tr("未解锁多人对战"), 18, true));
            locked.Children.Add(Label(Tr(MatchStoryTexts.UnlockHint), 14));
            Body.Children.Add(Card(locked, 8));
            return;
        }

        var room = roomProvider?.Invoke();
        bool readOnly = settlement?.ReadOnly == true;
        bool lockedByRoom = room != null && (room.Phase != RoomPhase.Lobby || room.IsLocalReady);
        bool editable = !readOnly && !lockedByRoom;

        var summary = new StackPanel();
        summary.Children.Add(Label($"{Tr("携带栏")} · {Fmt("携带 {0}/5", draft.Count)}", 16, true));
        var carried = draft.Loadout.Where(p => p.Value > 0)
            .Select(p => $"{ItemName(p.Key)} ×{p.Value}").ToArray();
        summary.Children.Add(Label(carried.Length == 0 ? Tr("暂无记录") : string.Join(" · ", carried),
            13, false, carried.Length == 0 ? Muted : Ink));
        if (readOnly) summary.Children.Add(Label(Tr("存档只读，无法参与对局"), 12, false, Muted));
        else if (lockedByRoom)
            summary.Children.Add(Label(Tr(room.Phase != RoomPhase.Lobby ? "对局进行中" : "准备阶段已结束"), 12, false, Muted));
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-4, 4, 0, 0) };
        actions.Children.Add(Btn(Tr("清空"), ClearLoadout, editable && draft.Count > 0));
        actions.Children.Add(Btn(Tr("商店"), () => Navigate("shop")));
        summary.Children.Add(actions);
        Body.Children.Add(Card(summary, 8));

        var owned = MatchItems.All.Where(i => (settlement?.MatchItemStock(i.Id) ?? 0) > 0).ToList();
        if (owned.Count == 0)
        {
            var empty = new StackPanel();
            empty.Children.Add(Label(Tr("暂无记录"), 13, false, Muted));
            empty.Children.Add(Btn(Tr("商店"), () => Navigate("shop"), true, true));
            Body.Children.Add(Card(empty, 6));
            return;
        }

        foreach (var def in owned)
        {
            string id = def.Id;
            int stock = settlement?.MatchItemStock(id) ?? 0;
            int count = draft.Loadout.GetValueOrDefault(id);
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var info = new StackPanel();
            info.Children.Add(Label($"{ItemName(id)} ({id})", 15, true));
            info.Children.Add(Label(ItemDesc(id), 12, false, Muted));
            if (MatchItems.IsPreGameInfo(id))
            {
                var check = new CheckBox
                {
                    Content = Tr("局外信息"),
                    IsChecked = draft.PreInfo.Contains(id),
                    IsEnabled = editable && count > 0,
                    Margin = new Thickness(0, 4, 0, 0),
                    ToolTip = Tr("准备阶段开启，占 1 个携带位与 1 次使用")
                };
                check.SetResourceReference(FrameworkElement.StyleProperty, "ThemedCheckBoxStyle");
                check.Click += (_, _) => TogglePreInfo(id);
                info.Children.Add(check);
            }
            row.Children.Add(info);

            var controls = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            var carryLabel = Label(Fmt(MatchOnlineTexts.CarryCountItem, count), 13, true, count > 0 ? Accent : Muted);
            carryLabel.HorizontalAlignment = HorizontalAlignment.Right;
            controls.Children.Add(carryLabel);
            var ownedLabel = Label(Fmt(MatchOnlineTexts.OwnedCount, stock), 12, false, Muted);
            ownedLabel.HorizontalAlignment = HorizontalAlignment.Right;
            controls.Children.Add(ownedLabel);
            var steppers = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 4, 0, 0) };
            var minus = Btn("−", () => RemoveItem(id), editable && count > 0);
            minus.MinWidth = 0; minus.Width = 34; minus.Padding = new Thickness(0); minus.Margin = new Thickness(2);
            var plus = Btn("+", () => AddItem(id), editable && count < stock && draft.Count < MatchItems.MaxLoadout);
            plus.MinWidth = 0; plus.Width = 34; plus.Padding = new Thickness(0); plus.Margin = new Thickness(2);
            steppers.Children.Add(minus);
            steppers.Children.Add(plus);
            controls.Children.Add(steppers);
            Grid.SetColumn(controls, 1);
            row.Children.Add(controls);

            Body.Children.Add(Card(row, 3));
        }
    }

    bool CanEditStandalone(out string error)
    {
        error = "";
        if (settlement?.MultiplayerUnlocked != true) { error = "未解锁多人对战"; return false; }
        if (settlement.ReadOnly) { error = "存档只读，无法参与对局"; return false; }
        return true;
    }

    void AddItem(string id)
    {
        var room = roomProvider?.Invoke();
        if (room != null)
        {
            string error = room.AddToLoadout(id);
            notice = error.Length > 0 ? error : "";
        }
        else if (!CanEditStandalone(out string error))
        {
            notice = error;
        }
        else
        {
            string added = draft.Add(id, settlement.MatchItemStock(id));
            notice = added;
        }
        Refresh();
    }

    void RemoveItem(string id)
    {
        var room = roomProvider?.Invoke();
        if (room != null)
        {
            string error = room.RemoveFromLoadout(id);
            notice = error.Length > 0 ? error : "";
        }
        else if (!CanEditStandalone(out string error))
        {
            notice = error;
        }
        else
        {
            string removed = draft.Remove(id);
            notice = removed;
        }
        Refresh();
    }

    void ClearLoadout()
    {
        var room = roomProvider?.Invoke();
        if (room != null)
        {
            string error = room.ClearLoadout();
            notice = error.Length > 0 ? error : "";
        }
        else if (!CanEditStandalone(out string error))
        {
            notice = error;
        }
        else
        {
            draft.Clear();
            notice = "";
        }
        Refresh();
    }

    void TogglePreInfo(string id)
    {
        var room = roomProvider?.Invoke();
        if (room != null)
        {
            string error = room.TogglePreInfo(id);
            notice = error.Length > 0 ? error : "";
        }
        else if (!CanEditStandalone(out string error))
        {
            notice = error;
        }
        else
        {
            string toggled = draft.TogglePreInfo(id);
            notice = toggled;
        }
        Refresh();
    }
}
