using VPet_Simulator.Windows.Interface;
using System.IO;
using System.Linq;
using System;

namespace VPet.Plugin.Fisher;

public class FisherPlugin : MainPlugin
{
    public Setting Set { get; private set; } = new();
    private winSetting settings;
    private FishingWindow fishing;
    private FishingEntry entry;
    internal ContentStore Store { get; } = new();
    internal string CurrentPet()
    {
        var id=MW.Set.PetGraph;
        return MW.Pets.FirstOrDefault(p=>p.Name==id)?.Name ?? MW.Pets.FirstOrDefault()?.Name ?? "";
    }
    internal static string PacksRoot => Path.Combine(ExtensionValue.GetMODStorage("Fisher"),"Packs");
    internal void Refresh()
    {
        Store.Refresh(PacksRoot, Set.DisabledPacks.Split(',',StringSplitOptions.RemoveEmptyEntries).ToHashSet(), fishing?.Idle ?? true);
        settings?.Render();
    }
    public FisherPlugin(IMainWindow mainwin) : base(mainwin) { }
    public override string PluginName => "Fisher";

    public override void LoadPlugin()
    {
        if (MW.Set[PluginName] is { } saved) Set = new Setting(saved);
        if (!Set.Contains("Enabled")) Set.Enabled = true;
        MW.Set[PluginName] = Set;
        Refresh();
    }

    public override void Setting() => MW.Dispatcher.Invoke(() =>
    {
        if (settings == null)
        {
            settings = new winSetting(this);
            settings.Closed += (_, _) => settings = null;
            settings.Show();
        }
        settings.Activate();
    });

    public override void LoadDIY() => MW.Dispatcher.Invoke(() =>
    {
        var items = MW.Main.ToolBar.MenuDIY.Items;
        if (entry != null) items.Remove(entry);
        entry = new FishingEntry { IsEnabled = Set.Enabled };
        entry.Click += (_, _) =>
        {
            if (fishing == null)
            {
                fishing = new FishingWindow(Store, Set, CurrentPet);
                fishing.Closed += (_, _) => fishing = null;
                fishing.Show();
            }
            if (fishing.WindowState == System.Windows.WindowState.Minimized)
                fishing.WindowState = System.Windows.WindowState.Normal;
            fishing.Activate();
        };
        items.Add(entry);
    });

    internal void Enable(bool enabled)
    {
        Set.Enabled = enabled;
        MW.Set[PluginName] = Set;
        if (entry != null) entry.IsEnabled = enabled;
        if (!enabled) fishing?.Close();
    }

    public override void EndGame() => MW.Dispatcher.Invoke(() =>
    {
        if (entry != null)
        {
            MW.Main.ToolBar.MenuDIY.Items.Remove(entry);
            entry = null;
        }
        fishing?.Close();
        settings?.Close();
    });
}
