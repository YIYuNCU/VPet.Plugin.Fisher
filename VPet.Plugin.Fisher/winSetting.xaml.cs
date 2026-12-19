using System.Windows;
using System;
using System.Linq;
using System.Windows.Controls;
using LinePutScript.Localization.WPF;

namespace VPet.Plugin.Fisher
{
    public partial class winSetting : Window
    {
        private readonly FisherPlugin plugin;
        public winSetting(FisherPlugin p)
        {
            plugin = p;
            InitializeComponent();
            Resources = Application.Current.Resources;   // 继承宿主全局主题
            CbEnabled.IsChecked = plugin.Set.Enabled;
            CbEnabled.Checked += CbEnabled_Changed;
            CbEnabled.Unchecked += CbEnabled_Changed;
            plugin.Store.Changed += Render;
            Closed += (_,_) => plugin.Store.Changed -= Render;
            Activated += (_,_) => Render();
            Render();
        }

        private void Refresh_Click(object sender, RoutedEventArgs e) => plugin.Refresh();

        internal void Render()
        {
            var data = plugin.Store.Current;
            var session = plugin.Session;
            Recovery.Children.Clear();
            if (session.ReadOnly)
            {
                JournalStatus.Text = "存档只读".Translate() + " · " + session.JournalIssue.Translate();
                void Option(string source, string text)
                {
                    var button = new Button { Content = text.Translate(), Padding = new Thickness(10, 4, 10, 4),
                        Margin = new Thickness(0, 0, 8, 0) };
                    button.Click += (_, _) => { plugin.Recover(source); Render(); };
                    Recovery.Children.Add(button);
                }
                if (session.HasRollingBackup) Option("bak", "从滚动备份恢复");
                if (session.HasRevisionBackup) Option("rev", "从 0.6.0 备份恢复");
                if (session.HasV1Backup) Option("v1", "从旧档备份恢复");
                if (!session.RecoveryAvailable)
                    Recovery.Children.Add(new TextBlock { Text = "请手动备份并恢复存档。".Translate(),
                        TextWrapping = TextWrapping.Wrap, Foreground = Foreground });
            }
            else
            {
                var text = "鱼篓".Translate() + $" {session.Journal.BagCount}/{Journal.Capacity}";
                if (session.Migration is { } report)
                    text += " · " + string.Format(JournalMessages.MigrationSummary.Translate(),
                        report.Kept, report.CodexSpecies, report.DuplicateEntries, report.Overflow);
                JournalStatus.Text = text;
            }
            Status.Text = (plugin.Store.Pending ? "空闲后应用刷新。".Translate()+"\n" : "") +
                "当前来源".Translate()+$": {plugin.Set.Rod} · {plugin.Set.Bait}\nModData/Fisher/Packs";
            Sources.Children.Clear();
            void Note(string text) => Sources.Children.Add(new TextBlock {Text=text,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,6)});
            Note("内置内容".Translate()+" · core");
            var pet=plugin.CurrentPet();
            var choices=data.Animations.Where(a=>a.PetId==pet).Select(a=>a.Id).ToList();
            if (choices.Count>0)
            {
                Note("角色动作".Translate()+" · "+pet);
                var selected=ActionProtocol.Select(data.Animations,pet,plugin.Set.PreferredAction(pet));
                if (selected==null) Note("多个动作可用，请选择。".Translate());
                var picker=new ComboBox {ItemsSource=choices.Prepend("自动选择".Translate()).ToArray(),
                    SelectedIndex=choices.IndexOf(selected?.Id)+1,IsEnabled=!plugin.Store.Pending};
                picker.SelectionChanged+=(_,_)=>plugin.Set.PreferAction(pet,picker.SelectedIndex>0 ? choices[picker.SelectedIndex-1] : "");
                Sources.Children.Add(picker);
            }
            foreach (var pack in data.Packs)
            {
                string apiStatus = pack.Outdated ? " · 过时（禁止打开）" : pack.Status == "NeedsUpdate" ? " · 需要更新 Fisher" : "";
                var enabled = new CheckBox { Content = $"{pack.Name.Text(LocalizeCore.CurrentCulture ?? "zh-Hans", s=>s.Translate())} · {pack.Id} {pack.Version} · API {pack.ApiVersion}{apiStatus}",
                    IsChecked = pack.Enabled, IsEnabled = !plugin.Store.Pending && pack.Status == "Ok", Foreground=Foreground, Margin=new Thickness(0,6,0,6) };
                enabled.Click += (_,_) =>
                {
                    var ids = plugin.Set.DisabledPacks.Split(',',StringSplitOptions.RemoveEmptyEntries).ToHashSet();
                    if (enabled.IsChecked == true) ids.Remove(pack.Id); else ids.Add(pack.Id);
                    plugin.Set.DisabledPacks = string.Join(",",ids.Order());
                    plugin.Refresh();
                };
                Sources.Children.Add(enabled);
            }
            foreach (var issue in data.Issues)
                Note($"{(issue.Warning ? "警告" : "错误").Translate()} · {issue.Folder} {issue.Path}\n{issue.Reason.Translate()} {issue.Detail}");
        }

        private void CbEnabled_Changed(object sender, RoutedEventArgs e)
        {
            plugin.Enable(CbEnabled.IsChecked == true);

        }
    }
}

