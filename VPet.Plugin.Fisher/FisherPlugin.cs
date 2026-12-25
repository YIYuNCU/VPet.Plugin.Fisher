using VPet_Simulator.Windows.Interface;
using System.IO;
using System.Linq;
using System;
using System.Windows;
using System.Windows.Controls;
using LinePutScript.Localization.WPF;
using VPet_Simulator.Core;

namespace VPet.Plugin.Fisher;

public class FisherPlugin : MainPlugin
{
    public Setting Set { get; private set; } = new();
    private winSetting settings;
    private FishingWindow fishing;
    private OnlineWindow online;
    private readonly MatchLoadoutDraft matchLoadout = new();
    private FishingEntry entry;
    private MenuItem stop;
    private FishingSession session;
    private DesktopActionPlayer desktop;
    private FisherExtensionApi extensionApi;
    private MatchRoom matchRoom;
    private MatchWindow matchWindow;
    private MatchLobbyTab matchTab;
    private IMPWindows matchWindowHost;
    private bool ended;

    // The referenced interface predates PetActivity. Main.State is also the host's source for it.
    PetStatus ReadPet()
    {
        try { return ReadActivity(); }
        catch (Exception e) when (e is MissingMemberException or TypeLoadException or InvalidOperationException) { return null; }
    }

    PetStatus ReadActivity()
    {
        var save = MW.Core?.Save;
        if (save == null || MW.Main == null || !ReferenceEquals(save,MW.GameSavesData?.GameSave)) return null;
        var activity = MW.Main.State switch
        {
            Main.WorkingState.Nomal => PauseReason.None,
            Main.WorkingState.Sleep => PauseReason.Sleeping,
            Main.WorkingState.Travel => PauseReason.Travel,
            _ => PauseReason.Busy
        };
        if (save.Mode == IGameSave.ModeType.Ill) activity = PauseReason.Ill;
        return new(save, MW.PrefixSave, activity, MW.Set.EnableFunction ? save.Strength/save.StrengthMax : null);
    }

    void NotifyRare(LocalName fish)
    {
        var name = fish.Text(LocalizeCore.CurrentCulture ?? "zh-Hans", s => s.Translate());
        MW.Main?.LabelDisplayShow("自动钓鱼".Translate()+" · "+name, 3000);
    }

    string HostSaveKey()
    {
        var pet = ReadPet();
        if (pet?.Save is not VPet_Simulator.Core.IGameSave save) return "";
        return $"{pet.Prefix}|{save.Name}|{save.HostName}";
    }

    HostProgress CurrentHostProgress()
    {
        var pet = ReadPet();
        if (pet?.Save is VPet_Simulator.Windows.Interface.GameSave_VPet gameSave)
            return new HostProgress(gameSave.Level, gameSave.LevelMax);
        if (pet?.Save is VPet_Simulator.Core.IGameSave save)
            return new HostProgress(save.Level, 0);
        return HostProgress.Default;
    }

    double HostMoney()
    {
        var pet = ReadPet();
        return pet?.Save is VPet_Simulator.Core.IGameSave save && double.IsFinite(save.Money) ? save.Money : double.NaN;
    }

    void CreditHostMoney(double amount)
    {
        if (!double.IsFinite(amount) || amount <= 0) throw new InvalidOperationException();
        MW.Dispatcher.Invoke(() =>
        {
            var pet = ReadPet();
            if (pet?.Save is not VPet_Simulator.Core.IGameSave save || !double.IsFinite(save.Money))
                throw new InvalidOperationException();
            save.Money += amount;
        });
    }

    void UpdateMenu()
    {
        if (stop == null) return;
        stop.Visibility = session.Running ? Visibility.Visible : Visibility.Collapsed;
        var notice = session.Notice?.Text(LocalizeCore.CurrentCulture ?? "zh-Hans", s => s.Translate());
        stop.Header = "停止自动钓鱼".Translate() + $" · {session.Caught}" +
            (session.Pause == PauseReason.None ? "" : " · " + "已暂停".Translate()) +
            (notice == null ? "" : " · " + notice);
    }
    internal ContentStore Store { get; } = new();
    internal FishingSession Session => session;
    internal bool Recover(string source) => session.Recover(source);
    internal string CurrentPet()
    {
        var id=MW.Set.PetGraph;
        return MW.Pets.FirstOrDefault(p=>p.Name==id)?.Name ?? MW.Pets.FirstOrDefault()?.Name ?? "";
    }
    internal static string PacksRoot => Path.Combine(ExtensionValue.GetMODStorage("Fisher"),"Packs");
    internal void Refresh()
    {
        Store.Refresh(PacksRoot, Set.DisabledPacks.Split(',',StringSplitOptions.RemoveEmptyEntries).ToHashSet(),
            !session.Running && (fishing?.Idle ?? true) && !(matchRoom?.InMatch ?? false));
        settings?.Render();
    }

    bool MultiplayerBusy => matchRoom?.InMatch == true;

    void OnMultiplayerHandle(IMPWindows win)
    {
        if (win == null || ended || !Set.Enabled) return;
        void Attach()
        {
            if (ended || !Set.Enabled) return;
            CleanupMultiplayer();
            matchWindowHost = win;
            var room = new MatchRoom(win, session.Settlement, () => Store.Current,
                action => MW.Dispatcher.BeginInvoke(action), loadoutDraft: matchLoadout);
            matchRoom = room;
            room.Changed += () => online?.RefreshExternal();
            room.MatchStarted += s => OnMatchStarted(room, win, s);
            room.Detached += () => OnMatchDetached(room);
            room.Log += text => { try { win.Log("[Fisher] " + text); } catch { } };
            var tab = new MatchLobbyTab(room, () => Store.Current, page => OpenOnlineWindow(page));
            matchTab = tab;
            try { win.TabControl?.Items.Add(tab); } catch { }
            room.Attach();
        }
        if (MW.Dispatcher.CheckAccess()) Attach();
        else MW.Dispatcher.Invoke(Attach);
    }

    void OnMatchStarted(MatchRoom room, IMPWindows win, MatchSession match)
    {
        try { if (session.Running) session.Stop(); } catch { }
        try { fishing?.Close(); } catch { }
        desktop?.Reset();
        if (matchWindow != null)
        {
            var old = matchWindow;
            matchWindow = null;
            try { old.CloseSilently(); } catch { }
        }
        var window = new MatchWindow(room, match, () => Store.Current, Set);
        matchWindow = window;
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(matchWindow, window)) matchWindow = null;
        };
        window.Show();
        window.Activate();
    }

    void OnMatchDetached(MatchRoom room)
    {
        if (!ReferenceEquals(matchRoom, room)) return;
        CleanupMultiplayerUi();
    }

    void CleanupMultiplayerUi()
    {
        if (matchWindow != null)
        {
            var window = matchWindow;
            matchWindow = null;
            try { window.CloseSilently(); } catch { }
        }
        if (matchTab != null)
        {
            var tab = matchTab;
            matchTab = null;
            try { matchWindowHost?.TabControl?.Items.Remove(tab); } catch { }
            try { tab.Dispose(); } catch { }
        }
        matchWindowHost = null;
    }

    void CleanupMultiplayer()
    {
        var room = matchRoom;
        matchRoom = null;
        if (room != null)
        {
            try { room.Detach(); } catch { }
        }
        CleanupMultiplayerUi();
    }

    public FisherPlugin(IMainWindow mainwin) : base(mainwin) { }
    public override string PluginName => "Fisher";

    public override void LoadPlugin()
    {
        if (MW.Set[PluginName] is { } saved) Set = new Setting(saved);
        if (!Set.Contains("Enabled")) Set.Enabled = true;
        MW.Set[PluginName] = Set;
        desktop = new DesktopActionPlayer(MW, CurrentPet, Store, Set);
        session = new FishingSession(Store, ReadPet, null, null, () => Set.TestFixture,
            HostSaveKey, HostMoney, CreditHostMoney, CurrentHostProgress);
        session.ConfigureMode(Set.ModeConfig());
        session.Changed += UpdateMenu;
        session.Changed += () => desktop?.OnSession(session);
        session.RareCaught += NotifyRare;
        ended = false;
        extensionApi?.Dispose();
        extensionApi = new FisherExtensionApi(session, Store, () => !ended && Set.Enabled,
            () => Set.AllowExtensionWrites, action => MW.Dispatcher.Invoke(action));
        FisherApi.Register(extensionApi);
        MW.MutiPlayerHandle -= OnMultiplayerHandle;
        MW.MutiPlayerHandle += OnMultiplayerHandle;
        MenuItem modset = MW.Main.ToolBar.MenuMODConfig;
        modset.Visibility = Visibility.Visible;
        var menuset = new MenuItem()
        {
            Header = "钓鱼日记".Translate(),
            HorizontalContentAlignment = HorizontalAlignment.Center,
        };
        menuset.Click += (s, e) => { Setting(); };
        modset.Items.Add(menuset);
        Refresh();
    }

    public override void Setting()
    {
        if (settings == null)
        {
            settings = new winSetting(this);
            settings.Closed += (_, _) => settings = null;
            settings.Show();
        }
        settings.Activate();
    }

    public override void LoadDIY()
    {
        var items = MW.Main.ToolBar.MenuDIY.Items;
        if (entry != null) items.Remove(entry);
        if (stop != null) items.Remove(stop);
        entry = new FishingEntry { IsEnabled = Set.Enabled };
        var localItem = new MenuItem
        {
            Header = MatchOnlineTexts.LocalMode.Translate(),
            HorizontalContentAlignment = HorizontalAlignment.Center
        };
        localItem.Click += (_, _) => OpenLocalFishing();
        var onlineItem = new MenuItem
        {
            Header = MatchOnlineTexts.ModeName.Translate(),
            ToolTip = MatchOnlineTexts.OnlineMode.Translate(),
            HorizontalContentAlignment = HorizontalAlignment.Center
        };
        onlineItem.Click += (_, _) => OpenOnlineWindow();
        entry.Items.Add(localItem);
        entry.Items.Add(onlineItem);
        items.Add(entry);
        stop = new MenuItem();
        stop.Click += (_,_) => session.Stop();
        items.Add(stop);
        UpdateMenu();
    }

    void OpenLocalFishing()
    {
        if (MultiplayerBusy)
        {
            try { MW.Main?.LabelDisplayShow("联机对局进行中，单人钓鱼暂不可用".Translate(), 3000); } catch { }
            return;
        }
        if (fishing == null)
        {
            var window = new FishingWindow(Store, Set, CurrentPet, session);
            window.ActionEmitted += key => desktop?.OnManualKey(key);
            window.Closed += (_, _) =>
            {
                if (!Set.KeepAutoOnWindowClose && session.Running) session.Stop();
                desktop?.OnWindowClosed(session.Running);
                if (ReferenceEquals(fishing, window)) fishing = null;
            };
            fishing = window;
            fishing.Show();
        }
        if (fishing.WindowState == System.Windows.WindowState.Minimized)
            fishing.WindowState = System.Windows.WindowState.Normal;
        fishing.Activate();
    }

    internal void OpenOnlineWindow(string page = "home")
    {
        if (ended || !Set.Enabled) return;
        if (online == null)
        {
            var window = new OnlineWindow(session.Settlement, () => Store.Current, () => matchRoom, matchLoadout, OpenVisitorTable);
            window.Closed += (_, _) =>
            {
                if (ReferenceEquals(online, window)) online = null;
            };
            online = window;
            window.Navigate(page);
            window.Show();
        }
        else
        {
            online.Navigate(page);
            if (online.WindowState == System.Windows.WindowState.Minimized)
                online.WindowState = System.Windows.WindowState.Normal;
            online.Activate();
        }
    }

    internal void OpenVisitorTable()
    {
        if (ended || !Set.Enabled) return;
        if (matchWindowHost is Window existing)
        {
            if (existing.WindowState == WindowState.Minimized)
                existing.WindowState = WindowState.Normal;
            existing.Activate();
            return;
        }
        var interact = MW.Main?.ToolBar?.MenuInteract;
        var visitor = interact?.Items.OfType<MenuItem>().FirstOrDefault(m =>
            string.Equals(m.Header?.ToString(), "访客表".Translate(), StringComparison.Ordinal) ||
            m.Items.OfType<MenuItem>().Any(c => string.Equals(c.Header?.ToString(), "创建".Translate(), StringComparison.Ordinal)));
        var create = visitor?.Items.OfType<MenuItem>().FirstOrDefault(c =>
            string.Equals(c.Header?.ToString(), "创建".Translate(), StringComparison.Ordinal));
        if (create != null)
        {
            create.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, create));
            return;
        }
        try { MW.Main?.LabelDisplayShow(MatchOnlineTexts.VisitorUnavailable.Translate(), 3000); } catch { }
    }

    internal bool ClearAllData()
    {
        if (session == null) return false;
        if (MultiplayerBusy) return false;
        CleanupMultiplayer();
        var ok = session.ClearAllData();
        if (ok)
        {
            settings?.Render();
            online?.RefreshExternal();
        }
        return ok;
    }

    internal void NotifySettingsChanged()
    {
        MW.Dispatcher.Invoke(() =>
        {
            MW.Set[PluginName] = Set;
            session?.ConfigureMode(Set.ModeConfig());
            fishing?.NotifySettingsChanged();
        });
    }

    internal void Enable(bool enabled)
    {
        Set.Enabled = enabled;
        MW.Set[PluginName] = Set;
        if (entry != null) entry.IsEnabled = enabled;
        if (!enabled)
        {
            CleanupMultiplayer();
            session.Stop();
            fishing?.Close();
            online?.Close();
            online = null;
            desktop?.Reset();
        }
    }

    public override void EndGame() => MW.Dispatcher.Invoke(() =>
    {
        ended = true;
        try { MW.MutiPlayerHandle -= OnMultiplayerHandle; } catch { }
        CleanupMultiplayer();
        if (extensionApi != null)
        {
            FisherApi.Unregister(extensionApi);
            extensionApi.Dispose();
            extensionApi = null;
        }
        session?.Stop();
        if (session != null)
        {
            session.Changed -= UpdateMenu;
            session.RareCaught -= NotifyRare;
        }
        if (entry != null)
        {
            MW.Main.ToolBar.MenuDIY.Items.Remove(entry);
            MW.Main.ToolBar.MenuDIY.Items.Remove(stop);
            stop = null;
            entry = null;
        }
        desktop?.Reset();
        desktop?.Dispose();
        desktop = null;
        fishing?.Close();
        online?.Close();
        online = null;
        settings?.Close();
    });
}
