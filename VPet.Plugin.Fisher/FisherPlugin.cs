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
    private FishingEntry entry;
    private MenuItem stop;
    private FishingSession session;
    private DesktopActionPlayer desktop;
    private FisherExtensionApi extensionApi;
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
        Store.Refresh(PacksRoot, Set.DisabledPacks.Split(',',StringSplitOptions.RemoveEmptyEntries).ToHashSet(), !session.Running && (fishing?.Idle ?? true));
        settings?.Render();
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
        entry.Click += (_, _) =>
        {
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
        };
        items.Add(entry);
        stop = new MenuItem();
        stop.Click += (_,_) => session.Stop();
        items.Add(stop);
        UpdateMenu();
    }

    internal bool ClearAllData()
    {
        if (session == null) return false;
        var ok = session.ClearAllData();
        if (ok) settings?.Render();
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
        if (!enabled) { session.Stop(); fishing?.Close(); desktop?.Reset(); }
    }

    public override void EndGame() => MW.Dispatcher.Invoke(() =>
    {
        ended = true;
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
        settings?.Close();
    });
}
