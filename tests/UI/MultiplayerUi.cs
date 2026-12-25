using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using LinePutScript;
using VPet.Plugin.Fisher;
using VPet_Simulator.Core;
using VPet_Simulator.Windows.Interface;

internal class UiProxy<T> : DispatchProxy where T : class
{
    public Func<MethodInfo, object[], object> Handler { get; set; }

    protected override object Invoke(MethodInfo targetMethod, object[] args)
    {
        var result = Handler?.Invoke(targetMethod, args);
        if (result != null) return result;
        if (targetMethod.ReturnType == typeof(void)) return null;
        return targetMethod.ReturnType.IsValueType
            ? Activator.CreateInstance(targetMethod.ReturnType) : null;
    }
}

internal sealed class UiFriend
{
    readonly UiProxy<IMPFriend> proxy;
    public ulong LobbyID { get; init; }
    public ulong FriendID { get; init; }
    public bool IsMe { get; init; }
    public string Name { get; init; } = "";
    public IMPFriend Interface { get; }

    public UiFriend()
    {
        Interface = DispatchProxy.Create<IMPFriend, UiProxy<IMPFriend>>();
        proxy = (UiProxy<IMPFriend>)(object)Interface;
        proxy.Handler = (method, _) => method.Name switch
        {
            "get_LobbyID" => LobbyID,
            "get_FriendID" => FriendID,
            "get_IsMe" => IsMe,
            "get_IsFriend" => true,
            "get_IsBlocked" => false,
            "get_IsPlayingThisGame" => true,
            "get_IsOnline" => true,
            "get_IsAway" => false,
            "get_IsBusy" => false,
            "get_IsSnoozing" => false,
            "get_Name" => Name,
            "get_NOTouch" => false,
            "InConvenience" => false,
            "DisplayGraph" => false,
            _ => null
        };
    }
}

internal sealed class UiWindow
{
    readonly List<UiFriend> friends = [];
    readonly UiProxy<IMPWindows> proxy;
    Action<ulong> memberJoined, memberLeft;
    Action<ulong, MPMessage> receivedMessage;
    Action closing;
    public IMPWindows Interface { get; }
    public ulong LobbyID { get; init; } = 777;
    public ulong HostID { get; init; }
    public bool IsHost { get; init; }
    public bool IsGameRunning { get; set; }
    public TabControl TabControl { get; } = new();
    public bool Joinable => false;
    public List<string> Logs { get; } = [];
    public List<(ulong To, int Type)> Sent { get; } = [];
    public List<int> SentAll { get; } = [];

    public UiWindow()
    {
        Interface = DispatchProxy.Create<IMPWindows, UiProxy<IMPWindows>>();
        proxy = (UiProxy<IMPWindows>)(object)Interface;
        proxy.Handler = Handle;
    }

    object Handle(MethodInfo method, object[] args)
    {
        switch (method.Name)
        {
            case "get_LobbyID": return LobbyID;
            case "get_Friends": return friends.Select(f => f.Interface).ToArray();
            case "SelftoIMPFriend": return (friends.FirstOrDefault(f => f.IsMe) ?? friends.FirstOrDefault())?.Interface;
            case "get_HostID": return HostID;
            case "get_IsHost": return IsHost;
            case "get_IsGameRunning": return IsGameRunning;
            case "set_IsGameRunning":
                if (args != null && args.Length > 0 && args[0] is bool running) IsGameRunning = running;
                return null;
            case "get_TabControl": return TabControl;
            case "get_Joinable": return false;
            case "SendMessage":
                if (args != null && args.Length >= 2 && args[1] is MPMessage msg) Sent.Add(((ulong)args[0], msg.Type));
                return true;
            case "SendMessageALL":
                if (args != null && args.Length >= 1 && args[0] is MPMessage all) SentAll.Add(all.Type);
                return null;
            case "Log":
                Logs.Add(args != null && args.Length > 0 ? args[0]?.ToString() ?? "" : "");
                return null;
            case "add_OnMemberJoined": memberJoined = args?[0] as Action<ulong>; return null;
            case "remove_OnMemberJoined": memberJoined = null; return null;
            case "add_OnMemberLeave": memberLeft = args?[0] as Action<ulong>; return null;
            case "remove_OnMemberLeave": memberLeft = null; return null;
            case "add_ReceivedMessage": receivedMessage = args?[0] as Action<ulong, MPMessage>; return null;
            case "remove_ReceivedMessage": receivedMessage = null; return null;
            case "add_ClosingMutiPlayer": closing = args?[0] as Action; return null;
            case "remove_ClosingMutiPlayer": closing = null; return null;
            default: return null;
        }
    }

    public void AddFriends(params UiFriend[] list)
    {
        friends.Clear();
        friends.AddRange(list);
    }

    public void TriggerJoined(ulong id) => memberJoined?.Invoke(id);
    public void TriggerLeft(ulong id) => memberLeft?.Invoke(id);
    public void TriggerClose() => closing?.Invoke();
}

internal static class MultiplayerUiCheck
{
    static void Assert(bool condition, string message)
    {
        if (!condition) throw new Exception("Multiplayer UI: " + message);
    }

    static IEnumerable<T> Children<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T hit) yield return hit;
            foreach (var nested in Children<T>(child)) yield return nested;
        }
    }

    static string[] Texts(DependencyObject root) =>
        Children<TextBlock>(root).Select(t => t.Text ?? "").ToArray();

    static Button FindButton(DependencyObject root, string text) =>
        Children<Button>(root).FirstOrDefault(b => (b.Content as string) == text);

    static Button FindFeatureButton(DependencyObject root, string title) =>
        Children<Button>(root).FirstOrDefault(b => b.Content is DependencyObject d &&
            Texts(d).Any(t => t == title));

    static Button FindRowButton(DependencyObject row, string text) =>
        Children<Button>(row).FirstOrDefault(b => (b.Content as string) == text);

    static Grid ShopRow(DependencyObject root, string itemId)
    {
        foreach (var grid in Children<Grid>(root))
        {
            var texts = Children<TextBlock>(grid).Select(t => t.Text ?? "").ToArray();
            if (texts.Any(t => t.Contains($"({itemId})", StringComparison.Ordinal))) return grid;
        }
        return null;
    }

    static void Click(Button button)
    {
        Assert(button != null, "button missing");
        Assert(button.IsEnabled, "button disabled: " + button.Content);
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    static SettlementService MakeService(ContentSnapshot content, bool unlocked, long coins)
    {
        ModStorage.Update(j =>
        {
            j.Coins = coins;
            j.Story ??= new StoryState();
            if (unlocked) j.Story.CompletedChapters.Add(StoryCatalog.Ch2Id);
            else j.Story.CompletedChapters.Remove(StoryCatalog.Ch2Id);
            return true;
        }, content);
        var service = new SettlementService(() => content, () => false);
        service.Reload();
        return service;
    }

    public static async Task Run(ContentStore store, Setting setting)
    {
        var content = store.Current;
        string previousBase = ExtensionValue.BaseDirectory;
        var opened = new List<Window>();
        try
        {
            var hostSettlement = MakeService(content, true, 1000);
            Assert(hostSettlement.MultiplayerUnlocked, "chapter 2 unlock");

            // Host lobby: 4 players, compact visitor tab; shop/backpack live in the online hub window.
            var hostWin = new UiWindow { HostID = 1, IsHost = true };
            hostWin.AddFriends(
                new UiFriend { LobbyID = 777, FriendID = 1, Name = "房主", IsMe = true },
                new UiFriend { LobbyID = 777, FriendID = 2, Name = "好友甲" },
                new UiFriend { LobbyID = 777, FriendID = 3, Name = "好友乙" },
                new UiFriend { LobbyID = 777, FriendID = 4, Name = "好友丙" });
            long fixedClock = 1_000_000;
            var hostDraft = new MatchLoadoutDraft();
            var hostRoom = new MatchRoom(hostWin.Interface, hostSettlement, () => content,
                action => action(), () => fixedClock, () => 12345L, false, hostDraft);
            var hostTab = new MatchLobbyTab(hostRoom, () => content, _ => { });
            Assert((hostTab.Header as string) == "钓鱼对局", "tab header");
            hostWin.TabControl.Items.Add(hostTab);
            hostWin.TabControl.SelectedItem = hostTab;
            var hostShell = new Window
            {
                Width = 1060, Height = 760, Content = hostWin.TabControl,
                ShowActivated = false, ShowInTaskbar = false
            };
            opened.Add(hostShell);
            hostShell.Show();
            hostRoom.Attach();
            hostShell.UpdateLayout();
            await Task.Delay(80);
            hostShell.UpdateLayout();
            Assert(hostRoom.Members.Count == 4, "host members 4");
            var hostTexts = Texts(hostShell);
            foreach (var expected in new[]
            {
                "多人联机钓鱼", "房主设置", "玩家", "准备", "开始对局", "前往溪畔同钓主页"
            })
                Assert(hostTexts.Any(t => t.Contains(expected, StringComparison.Ordinal)), "host lobby label " + expected);
            Assert(!hostTexts.Any(t => t.Contains("联机战绩", StringComparison.Ordinal)), "lobby hides records");
            Assert(!hostTexts.Any(t => t.Contains("剧情预告", StringComparison.Ordinal)), "lobby hides story preview");
            Assert(!hostTexts.Any(t => t.Contains("商店与背包已移至", StringComparison.Ordinal)), "lobby hides visitor hint text");
            Assert(!hostTexts.Any(t => t.Contains("入场费 50", StringComparison.Ordinal)), "lobby hides fee/pot summary");
            Assert(!hostTexts.Any(t => t.Contains("携带栏 · 携带", StringComparison.Ordinal)), "lobby hides loadout summary line");
            Assert(Children<Button>(hostShell).Count(b => (b.Content as string) == "购买") == 0, "lobby has no shop buy buttons");
            Assert(Children<Button>(hostShell).Count(b => (b.Content as string) == "+") == 0, "lobby has no loadout steppers");
            Assert(hostTexts.Count(t => t.Contains("未准备", StringComparison.Ordinal)) >= 3, "unready members shown");
            Assert(hostTexts.Any(t => t.Contains("携带 0/5", StringComparison.Ordinal)), "empty loadout shown");
            var combos = Children<ComboBox>(hostShell).ToList();
            Assert(combos.Count == 2, "host config has two combo boxes");
            var comboStyle = hostTab.TryFindResource("StandardComboBoxStyle") as Style;
            Assert(comboStyle != null && combos.All(c => ReferenceEquals(c.Style, comboStyle)),
                "host combo boxes use VPet StandardComboBoxStyle");

            // Online hub window: main page, separate shop page, separate backpack page sharing the room draft.
            int visitorJumped = 0;
            var online = new OnlineWindow(hostSettlement, () => content, () => hostRoom, hostDraft,
                () => visitorJumped++)
            {
                Width = 800, Height = 620, ShowActivated = false, ShowInTaskbar = false
            };
            opened.Add(online);
            online.Show();
            online.UpdateLayout();
            await Task.Delay(60);
            online.UpdateLayout();
            Assert(online.Title == "溪畔同钓", "online window title");
            var homeTexts = Texts(online);
            foreach (var expected in new[]
            {
                "溪畔同钓", "在线模式", "2–4 人同岸限时垂钓", "商店", "背包", "前往访客表"
            })
                Assert(homeTexts.Any(t => t.Contains(expected, StringComparison.Ordinal)), "online home label " + expected);
            Assert(!homeTexts.Any(t => t.Contains("如何前往访客表开赛", StringComparison.Ordinal)), "online home hides guide title text");
            Assert(!homeTexts.Any(t => t.Contains("请仅与可信好友对局", StringComparison.Ordinal)), "online home hides guide note text");
            Assert(!homeTexts.Any(t => t.Contains("先在商店置办道具", StringComparison.Ordinal)), "online home hides main hint text");
            Assert(FindButton(online, "购买") == null, "home is not the shop");
            Assert(FindFeatureButton(online, "商店") != null && FindFeatureButton(online, "背包") != null, "home feature entries");
            var jumpButton = FindButton(online, "前往访客表");
            Assert(jumpButton != null, "online home has visitor table jump button");
            Click(jumpButton);
            Assert(visitorJumped == 1, "visitor table jump button invokes host action");
            var onlineScroll = (ScrollViewer)online.FindName("Scroll");
            Assert(onlineScroll.ExtentWidth <= onlineScroll.ViewportWidth + 1, "online home has no horizontal overflow");

            // Shop page: 25 items with buy buttons, purchase works without opening the visitor table first.
            Click(FindFeatureButton(online, "商店"));
            online.UpdateLayout();
            Assert(Texts(online).Any(t => t.Contains("以渔币选购", StringComparison.Ordinal)), "shop intro shown");
            Assert(Children<Button>(online).Count(b => (b.Content as string) == "购买") == 25, "25 shop buy buttons");
            Assert(FindButton(online, "返回") != null, "shop back button");
            var shopDef1 = ShopRow(online, "DEF-1");
            Assert(shopDef1 != null, "DEF-1 shop row");
            Click(FindRowButton(shopDef1, "购买"));
            online.UpdateLayout();
            Assert(hostSettlement.Journal.Coins == 988 && hostRoom.LocalItemStock("DEF-1") == 1,
                "buy DEF-1 from online shop");
            onlineScroll = (ScrollViewer)online.FindName("Scroll");
            Assert(onlineScroll.ExtentWidth <= onlineScroll.ViewportWidth + 1, "online shop has no horizontal overflow");

            // Back to home, then backpack page: shared loadout draft updates the visitor tab room.
            Click(FindButton(online, "返回"));
            online.UpdateLayout();
            Assert(FindFeatureButton(online, "背包") != null, "back to online home");
            Click(FindFeatureButton(online, "背包"));
            online.UpdateLayout();
            Assert(Texts(online).Any(t => t.Contains("整理本局携带栏", StringComparison.Ordinal)), "backpack intro shown");
            var bagDef1 = ShopRow(online, "DEF-1");
            Assert(bagDef1 != null, "DEF-1 backpack row");
            Assert(Texts(bagDef1).Any(t => t.Contains("已持有 1", StringComparison.Ordinal)), "owned count shown");
            Click(FindRowButton(bagDef1, "+"));
            online.UpdateLayout();
            Assert(hostDraft.Count == 1 && hostRoom.LocalLoadoutCount == 1 &&
                   hostRoom.LocalLoadout.GetValueOrDefault("DEF-1") == 1,
                "add DEF-1 from online backpack");
            Assert(Texts(online).Any(t => t.Contains("携带 1/5", StringComparison.Ordinal)), "backpack count updates");
            Assert(Texts(online).Any(t => t.Contains("携带 ×1", StringComparison.Ordinal)), "per-item carry count updates");
            onlineScroll = (ScrollViewer)online.FindName("Scroll");
            Assert(onlineScroll.ExtentWidth <= onlineScroll.ViewportWidth + 1, "online backpack has no horizontal overflow");

            // The compact lobby (same room/draft) follows the backpack change immediately.
            hostShell.UpdateLayout();
            await Task.Delay(40);
            hostShell.UpdateLayout();
            Assert(Texts(hostShell).Any(t => t.Contains("携带 1/5", StringComparison.Ordinal)),
                "lobby loadout count updated from online backpack");

            online.Close();
            await Task.Delay(60);
            Assert(!online.IsVisible && online.Content == null, "online window released on close");
            Assert(!Application.Current.Windows.Cast<Window>().Contains(online), "online window removed after close");

            Click(FindButton(hostShell, "准备"));
            hostShell.UpdateLayout();
            Assert(hostRoom.Members.First(m => m.Id == hostRoom.selfId).Ready, "ready toggled from lobby");
            Assert(FindButton(hostShell, "取消准备") != null, "cancel ready button shown");
            Assert(Texts(hostShell).Any(t => t.Contains("已准备", StringComparison.Ordinal)), "ready state shown");
            var startButton = FindButton(hostShell, "开始对局");
            Assert(startButton != null && !startButton.IsEnabled, "start disabled while others unready");
            Assert(Texts(hostShell).Any(t => t.Contains("未准备不能开始", StringComparison.Ordinal)), "unready reason shown");
            var scroller = hostTab.Content as ScrollViewer;
            Assert(scroller != null && scroller.ActualWidth > 0 &&
                   scroller.ExtentWidth <= scroller.ViewportWidth + 1, "lobby has no horizontal overflow");
            hostShell.Width = 420;
            hostShell.UpdateLayout();
            await Task.Delay(40);
            hostShell.UpdateLayout();
            Assert(scroller.ViewportWidth > 0 && scroller.ExtentWidth <= scroller.ViewportWidth + 1,
                "lobby has no horizontal overflow in a narrow host panel");
            hostRoom.Detach();
            Assert(hostTab.Content == null, "lobby tab disposed on detach");
            hostWin.TriggerJoined(9);
            hostWin.TriggerLeft(9);
            hostWin.TriggerClose();
            hostShell.Close();
            opened.Remove(hostShell);

            // Guest lobby view.
            var guestWin = new UiWindow { HostID = 1, IsHost = false };
            guestWin.AddFriends(
                new UiFriend { LobbyID = 777, FriendID = 1, Name = "房主" },
                new UiFriend { LobbyID = 777, FriendID = 2, Name = "我", IsMe = true });
            var guestRoom = new MatchRoom(guestWin.Interface, hostSettlement, () => content,
                action => action(), () => fixedClock, () => 12345L, false);
            var guestTab = new MatchLobbyTab(guestRoom, () => content);
            guestWin.TabControl.Items.Add(guestTab);
            guestWin.TabControl.SelectedItem = guestTab;
            var guestShell = new Window
            {
                Width = 900, Height = 700, Content = guestWin.TabControl,
                ShowActivated = false, ShowInTaskbar = false
            };
            opened.Add(guestShell);
            guestShell.Show();
            guestRoom.Attach();
            guestShell.UpdateLayout();
            await Task.Delay(50);
            guestShell.UpdateLayout();
            var guestTexts = Texts(guestShell);
            Assert(guestTexts.Any(t => t.Contains("等待房主开始", StringComparison.Ordinal)), "guest waiting label");
            Assert(FindButton(guestShell, "开始对局") == null, "guest has no start button");
            Assert(guestWin.Sent.Any(s => s.Type == MatchMessageTypes.Hello), "guest sent hello");
            guestRoom.Detach();
            guestShell.Close();
            opened.Remove(guestShell);

            // Locked lobby (new isolated save without chapter 2).
            ExtensionValue.BaseDirectory = Directory.CreateTempSubdirectory("fisher-ui-locked-").FullName;
            var lockedSettlement = MakeService(content, false, 500);
            Assert(!lockedSettlement.MultiplayerUnlocked, "locked settlement");
            var lockedWin = new UiWindow { HostID = 1, IsHost = true };
            lockedWin.AddFriends(new UiFriend { LobbyID = 777, FriendID = 1, Name = "房主", IsMe = true });
            var lockedRoom = new MatchRoom(lockedWin.Interface, lockedSettlement, () => content,
                action => action(), () => fixedClock, () => 12345L, false);
            var lockedTab = new MatchLobbyTab(lockedRoom, () => content);
            lockedWin.TabControl.Items.Add(lockedTab);
            lockedWin.TabControl.SelectedItem = lockedTab;
            var lockedShell = new Window
            {
                Width = 800, Height = 600, Content = lockedWin.TabControl,
                ShowActivated = false, ShowInTaskbar = false
            };
            opened.Add(lockedShell);
            lockedShell.Show();
            lockedRoom.Attach();
            lockedShell.UpdateLayout();
            await Task.Delay(50);
            lockedShell.UpdateLayout();
            var lockedTexts = Texts(lockedShell);
            Assert(lockedTexts.Any(t => t.Contains("未解锁多人对战", StringComparison.Ordinal)), "locked lobby title");
            Assert(lockedTexts.Any(t => t.Contains("请与可信好友进行对局", StringComparison.Ordinal)), "locked lobby hint");
            Assert(!lockedTexts.Any(t => t.Contains("道具商店", StringComparison.Ordinal)), "locked lobby hides shop");
            lockedRoom.Detach();
            lockedShell.Close();
            opened.Remove(lockedShell);

            // Locked online hub: home, shop and backpack all explain the chapter 2 epilogue unlock.
            var lockedOnline = new OnlineWindow(lockedSettlement, () => content, () => null, new MatchLoadoutDraft())
            {
                ShowActivated = false, ShowInTaskbar = false
            };
            opened.Add(lockedOnline);
            lockedOnline.Show();
            lockedOnline.UpdateLayout();
            var lockedOnlineTexts = Texts(lockedOnline);
            Assert(lockedOnlineTexts.Any(t => t.Contains("未解锁多人对战", StringComparison.Ordinal)), "locked online home title");
            Assert(lockedOnlineTexts.Any(t => t.Contains("完成第二章「逆流寻枫」结语后开启", StringComparison.Ordinal)), "locked online unlock hint");
            Assert(FindFeatureButton(lockedOnline, "商店") == null && FindFeatureButton(lockedOnline, "背包") == null,
                "locked online home hides shop/backpack entries");
            lockedOnline.Navigate("shop");
            lockedOnline.UpdateLayout();
            Assert(Texts(lockedOnline).Any(t => t.Contains("未解锁多人对战", StringComparison.Ordinal)), "locked online shop notice");
            Assert(Children<Button>(lockedOnline).Count(b => (b.Content as string) == "购买") == 0, "locked online shop hides buy buttons");
            lockedOnline.Navigate("backpack");
            lockedOnline.UpdateLayout();
            Assert(Texts(lockedOnline).Any(t => t.Contains("未解锁多人对战", StringComparison.Ordinal)), "locked online backpack notice");
            lockedOnline.Close();
            await Task.Delay(60);
            Assert(!lockedOnline.IsVisible && lockedOnline.Content == null, "locked online window released on close");
            Assert(!Application.Current.Windows.Cast<Window>().Contains(lockedOnline), "locked online window removed");

            // Standalone online hub: visitor table not opened (room provider is null); shop and backpack still work.
            var standaloneDraft = new MatchLoadoutDraft();
            var standaloneSettlement = MakeService(content, true, 500);
            var standaloneOnline = new OnlineWindow(standaloneSettlement, () => content, () => null, standaloneDraft)
            {
                ShowActivated = false, ShowInTaskbar = false
            };
            opened.Add(standaloneOnline);
            standaloneOnline.Show();
            standaloneOnline.UpdateLayout();
            await Task.Delay(40);
            standaloneOnline.UpdateLayout();
            Click(FindButton(standaloneOnline, "前往访客表"));
            standaloneOnline.UpdateLayout();
            Assert(Texts(standaloneOnline).Any(t => t.Contains("请从主界面互动菜单打开访客表", StringComparison.Ordinal)),
                "standalone jump button shows fallback hint");
            Click(FindFeatureButton(standaloneOnline, "商店"));
            standaloneOnline.UpdateLayout();
            var standaloneShopDef1 = ShopRow(standaloneOnline, "DEF-1");
            Assert(standaloneShopDef1 != null, "standalone shop DEF-1 row");
            Click(FindRowButton(standaloneShopDef1, "购买"));
            standaloneOnline.UpdateLayout();
            Assert(standaloneSettlement.Journal.Coins == 488 && standaloneSettlement.MatchItemStock("DEF-1") == 1,
                "standalone online shop purchase");
            Click(FindButton(standaloneOnline, "返回"));
            standaloneOnline.UpdateLayout();
            Click(FindFeatureButton(standaloneOnline, "背包"));
            standaloneOnline.UpdateLayout();
            var standaloneBagDef1 = ShopRow(standaloneOnline, "DEF-1");
            Assert(standaloneBagDef1 != null, "standalone backpack DEF-1 row");
            Click(FindRowButton(standaloneBagDef1, "+"));
            standaloneOnline.UpdateLayout();
            Assert(standaloneDraft.Count == 1 && standaloneDraft.Loadout.GetValueOrDefault("DEF-1") == 1,
                "standalone backpack edit");
            Assert(Texts(standaloneOnline).Any(t => t.Contains("携带 1/5", StringComparison.Ordinal)),
                "standalone backpack summary updates");
            standaloneOnline.Close();
            await Task.Delay(60);
            Assert(!standaloneOnline.IsVisible && standaloneOnline.Content == null, "standalone online window released on close");
            Assert(!Application.Current.Windows.Cast<Window>().Contains(standaloneOnline), "standalone online window removed");
            ExtensionValue.BaseDirectory = previousBase;

            // Match window: 4 players, 5 loadout slots, item target selection, min size, close cleanup.
            var matchWin = new UiWindow { HostID = 1, IsHost = true };
            matchWin.AddFriends(
                new UiFriend { LobbyID = 777, FriendID = 1, Name = "房主", IsMe = true },
                new UiFriend { LobbyID = 777, FriendID = 2, Name = "好友甲" },
                new UiFriend { LobbyID = 777, FriendID = 3, Name = "好友乙" },
                new UiFriend { LobbyID = 777, FriendID = 4, Name = "好友丙" });
            var matchRoom = new MatchRoom(matchWin.Interface, hostSettlement, () => content,
                action => action(), () => fixedClock, () => 12345L, false);
            matchRoom.Attach();
            var startMsg = new MatchStartMsg
            {
                MatchId = "ui-match",
                Seed = 123456,
                Config = new RoomConfigDto { SiteId = "coast", Duration = 3 },
                Water = new WaterDto { Hour = 12, Weather = 0, HighTide = false, DawnDusk = false },
                StartAtLocalMs = fixedClock - 500,
                Players =
                [
                    new PlayerSeatDto { Id = 1, Name = "房主", Seat = 0 },
                    new PlayerSeatDto { Id = 2, Name = "好友甲", Seat = 1 },
                    new PlayerSeatDto { Id = 3, Name = "好友乙", Seat = 2 },
                    new PlayerSeatDto { Id = 4, Name = "好友丙", Seat = 3 }
                ]
            };
            var loadout = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["DEF-1"] = 1, ["DEF-2c"] = 1, ["INT-1a"] = 1, ["INF-4a"] = 1, ["ECO-1"] = 1
            };
            var session = new MatchSession(startMsg, () => content, loadout, [], selfId: 1,
                nowMs: () => fixedClock, selfName: "房主");
            var outbound = new List<ItemUseMsg>();
            session.Outbound += msg => { if (msg is ItemUseMsg use) outbound.Add(use); };
            var matchWindow = new MatchWindow(matchRoom, session, () => content, setting)
            {
                ShowActivated = false, ShowInTaskbar = false
            };
            matchWindow.Show();
            await Task.Delay(120);
            matchWindow.UpdateLayout();
            var timer = typeof(MatchWindow).GetField("timer", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.GetValue(matchWindow) as DispatcherTimer;
            Assert(timer != null && timer.IsEnabled, "match window timer running");
            Assert((matchWindow.Title) == "钓鱼对决", "match window title");
            foreach (var named in new[] { "HpLabel", "TensionLabel", "RiskLabel", "ChargeLabel", "RankLabel", "RevealLabel", "PlayersLabel", "EventsLabel", "ResultTitle", "Act" })
                Assert(matchWindow.FindName(named) is TextBlock or Button, "match window control " + named);
            Assert(((TextBlock)matchWindow.FindName("HpLabel")).Text == "鱼体力", "hp label localized");
            Assert(((TextBlock)matchWindow.FindName("TensionLabel")).Text == "鱼线张力", "tension label localized");
            Assert(((TextBlock)matchWindow.FindName("RiskLabel")).Text == "脱钩风险", "risk label localized");
            Assert(((TextBlock)matchWindow.FindName("ChargeLabel")).Text == "抛竿力度", "charge label localized");
            Assert(((TextBlock)matchWindow.FindName("RankLabel")).Text == "排名", "rank label localized");
            Assert(((TextBlock)matchWindow.FindName("RevealLabel")).Text == "道具生效中", "reveal label localized");
            Assert(((TextBlock)matchWindow.FindName("PlayersLabel")).Text == "玩家", "players label localized");
            Assert(((TextBlock)matchWindow.FindName("EventsLabel")).Text == "最近渔获", "events label localized");
            Assert(((TextBlock)matchWindow.FindName("ResultTitle")).Text == "对局结束", "result title localized");
            Assert(((Button)matchWindow.FindName("Act")).Content as string == "抛竿", "cast button localized");
            Assert(((StackPanel)matchWindow.FindName("RankPanel")).Children.Count == 4, "4 player rankings");
            Assert(((StackPanel)matchWindow.FindName("OpponentPanel")).Children.Count == 3, "3 opponent cards");
            var itemButtons = ((StackPanel)matchWindow.FindName("ItemsBar")).Children.OfType<Button>().ToList();
            Assert(itemButtons.Count == 5, "5 item buttons");
            Assert(itemButtons.All(b => !string.IsNullOrEmpty(b.Content as string)), "item button labels");
            var topScore = ((TextBlock)matchWindow.FindName("TopScore")).Text;
            Assert(topScore.StartsWith("总分", StringComparison.Ordinal), "top score label");
            var potText = ((TextBlock)matchWindow.FindName("PotText")).Text;
            Assert(potText.Contains("奖池 200", StringComparison.Ordinal) &&
                   potText.Contains("冠军可得 160", StringComparison.Ordinal), "4 player pot preview: " + potText);
            var resultOverlay = (Grid)matchWindow.FindName("ResultOverlay");
            Assert(resultOverlay.Visibility == Visibility.Collapsed, "result overlay hidden during match");

            // Self-target item click reports an ItemUse to the host.
            Click(itemButtons[0]);
            await Task.Delay(30);
            Assert(outbound.Count == 1 && outbound[0].ItemId == "DEF-1" && outbound[0].TargetId == 1,
                "self item click dispatched");

            // Cooldown advances, opponent item selects target then clicking opponent card dispatches.
            fixedClock += 15_001;
            matchWindow.UpdateLayout();
            itemButtons = ((StackPanel)matchWindow.FindName("ItemsBar")).Children.OfType<Button>().ToList();
            Click(itemButtons[2]);
            matchWindow.UpdateLayout();
            var cards = ((StackPanel)matchWindow.FindName("OpponentPanel")).Children.OfType<Border>().ToList();
            Assert(cards.Count == 3 && cards.All(c => c.BorderThickness.Left == 2), "opponent target highlight");
            var click = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
            {
                RoutedEvent = UIElement.MouseLeftButtonUpEvent
            };
            cards[0].RaiseEvent(click);
            matchWindow.UpdateLayout();
            Assert(outbound.Count == 2 && outbound[1].ItemId == "INT-1a" && outbound[1].TargetId == 2,
                "opponent target click dispatched");

            matchWindow.Width = 960;
            matchWindow.Height = 620;
            await Task.Delay(40);
            matchWindow.UpdateLayout();
            var rootGrid = (Grid)matchWindow.FindName("RootGrid");
            Assert(rootGrid.ColumnDefinitions[0].ActualWidth >= 559 &&
                   rootGrid.ColumnDefinitions[1].ActualWidth >= 319, "min-size two-column layout");
            Assert(((FrameworkElement)matchWindow.FindName("PlayArea")).ActualWidth >= 559, "left play area min width");

            matchWindow.CloseSilently();
            await Task.Delay(60);
            Assert(!matchWindow.IsVisible, "match window hidden after close");
            Assert(!Application.Current.Windows.Cast<Window>().Contains(matchWindow), "match window removed");
            Assert(timer != null && !timer.IsEnabled, "timer stopped after close");
            Assert(matchWindow.Content == null, "window content released after close");
            matchRoom.RequestCloseWindow();
            matchRoom.Detach();
            matchWin.TriggerClose();
            Assert(!Application.Current.Windows.Cast<Window>().Contains(hostShell), "no leftover shell window");
            Assert(!Application.Current.Windows.Cast<Window>().Contains(guestShell), "no leftover guest shell");
            Assert(!Application.Current.Windows.Cast<Window>().Contains(lockedShell), "no leftover locked shell");

            Console.WriteLine("PASS multiplayer lobby tab (compact, ready/start, guest/locked, dispose), online hub (home/shop/backpack, shared draft, standalone/locked, close cleanup) and match window (4-player layout, item target, min-size, timer/close cleanup)");
        }
        finally
        {
            ExtensionValue.BaseDirectory = previousBase;
            foreach (var window in opened)
            {
                try { window.Close(); } catch { }
            }
        }
    }
}
