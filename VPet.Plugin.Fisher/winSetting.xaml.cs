using System.Windows;
using System;
using System.IO;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Media;
using LinePutScript.Localization.WPF;
using Panuon.WPF.UI;

namespace VPet.Plugin.Fisher
{
    public partial class winSetting : Window
    {
        private readonly FisherPlugin plugin;
        private MediaPlayer previewPlayer;
        private bool loadingSettings = true; // XAML 加载期间滑块等控件的早期事件不应保存设置
        public winSetting(FisherPlugin p)
        {
            plugin = p;
            InitializeComponent();
            Resources = Application.Current.Resources;   // 继承宿主全局主题
            InitSettings();
            CbEnabled.IsChecked = plugin.Set.Enabled;
            CbEnabled.Checked += CbEnabled_Changed;
            CbEnabled.Unchecked += CbEnabled_Changed;
            plugin.Store.Changed += Render;
            Closed += (_, _) =>
            {
                StopPreviewSound();
                plugin.Store.Changed -= Render;
                if (!loadingSettings) SaveSettings();
            };
            Activated += (_,_) => Render();
            Render();
        }

        void InitSettings()
        {
            loadingSettings = true;
            CbShowChargePercent.IsChecked = plugin.Set.ShowChargePercent;
            CbChargeColorHint.IsChecked = plugin.Set.ChargeColorHint;
            CbShowOperationHints.IsChecked = plugin.Set.ShowOperationHints;
            CbRareNotice.IsChecked = plugin.Set.RareNotice;
            CbKeepAutoOnClose.IsChecked = plugin.Set.KeepAutoOnWindowClose;
            CbShowPredictionRing.IsChecked = plugin.Set.ShowPredictionRing;
            CbReduceMotion.IsChecked = plugin.Set.ReduceMotion;
            CbHighContrast.IsChecked = plugin.Set.HighContrastHints;
            CbAllowExtensionWrites.IsChecked = plugin.Set.AllowExtensionWrites;
            CbHostMoneyLink.IsChecked = plugin.Set.HostMoneyLinkEnabled;
            CbSoundEnabled.IsChecked = plugin.Set.SoundEnabled;
            SlSoundVolume.Value = plugin.Set.SoundVolume;
            LbSoundVolume.Text = plugin.Set.SoundVolume + "%";
            CbBgmEnabled.IsChecked = plugin.Set.BackgroundMusicEnabled;
            SlBgmVolume.Value = plugin.Set.BackgroundMusicVolume;
            LbBgmVolume.Text = plugin.Set.BackgroundMusicVolume + "%";
            CbFishingMode.Items.Clear();
            foreach (var (mode, label) in new[] {
                (FishingMode.Story, "剧情模式"),
                (FishingMode.Easy, "简单模式"),
                (FishingMode.Hard, "困难模式"),
                (FishingMode.Nightmare, "噩梦模式"),
                (FishingMode.Custom, "自定义模式") })
                CbFishingMode.Items.Add(new ComboBoxItem { Content = label.Translate(), Tag = mode.ToString() });
            CbFishingMode.SelectedItem = CbFishingMode.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == plugin.Set.FishingModeName)
                ?? CbFishingMode.Items[0];
            CbCustomUnhook.Items.Clear();
            foreach (var (val, label) in new[] {
                (0, "0 · 无脱钩（剧情）"),
                (8, "8 · 轻度（简单）"),
                (16, "16 · 中度（困难）"),
                (26, "26 · 极高（噩梦）") })
                CbCustomUnhook.Items.Add(new ComboBoxItem { Content = label.Translate(), Tag = val });
            int currentUnhook = plugin.Set.CustomUnhookBase;
            var selectedUnhook = CbCustomUnhook.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (int)i.Tag == currentUnhook);
            if (selectedUnhook == null)
            {
                selectedUnhook = new ComboBoxItem { Content = currentUnhook.ToString(), Tag = currentUnhook };
                CbCustomUnhook.Items.Add(selectedUnhook);
            }
            CbCustomUnhook.SelectedItem = selectedUnhook;
            SlCustomWaitMin.Value = plugin.Set.CustomWaitMin;
            SlCustomWaitMax.Value = plugin.Set.CustomWaitMax;
            SetWeather(SlWeatherSunny, LbWeatherSunny, plugin.Set.WeatherSunny);
            SetWeather(SlWeatherCloudy, LbWeatherCloudy, plugin.Set.WeatherCloudy);
            SetWeather(SlWeatherLightRain, LbWeatherLightRain, plugin.Set.WeatherLightRain);
            SetWeather(SlWeatherHeavyRain, LbWeatherHeavyRain, plugin.Set.WeatherHeavyRain);
            SetWeather(SlWeatherFog, LbWeatherFog, plugin.Set.WeatherFog);
            SetWeather(SlWeatherSpecial, LbWeatherSpecial, plugin.Set.WeatherSpecial);
            CbDefaultDuration.Items.Clear();
            foreach (string value in new[] { "15", "30", "60", "0" })
                CbDefaultDuration.Items.Add(new ComboBoxItem { Content = value == "0" ? "不限时".Translate() : $"{value} {"分钟".Translate()}", Tag = value });
            CbDefaultDuration.SelectedItem = CbDefaultDuration.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == plugin.Set.Duration)
                ?? CbDefaultDuration.Items[1];
            void Bind(Switch box)
            {
                box.Checked += (_, _) => SaveSettings();
                box.Unchecked += (_, _) => SaveSettings();
            }
            Bind(CbShowChargePercent);
            Bind(CbChargeColorHint);
            Bind(CbShowOperationHints);
            Bind(CbRareNotice);
            Bind(CbKeepAutoOnClose);
            Bind(CbShowPredictionRing);
            Bind(CbReduceMotion);
            Bind(CbHighContrast);
            Bind(CbAllowExtensionWrites);
            Bind(CbHostMoneyLink);
            Bind(CbSoundEnabled);
            Bind(CbBgmEnabled);
            ExtensionWarning.Visibility = plugin.Set.AllowExtensionWrites ? Visibility.Visible : Visibility.Collapsed;
            UpdateModeControls();
            loadingSettings = false;
        }

        void SetWeather(Slider slider, TextBlock label, int value)
        {
            slider.Value = Math.Clamp(value, 0, 100);
            label.Text = slider.Value.ToString("0");
        }
        void UpdateWeatherLabels()
        {
            LbWeatherSunny.Text = SlWeatherSunny.Value.ToString("0");
            LbWeatherCloudy.Text = SlWeatherCloudy.Value.ToString("0");
            LbWeatherLightRain.Text = SlWeatherLightRain.Value.ToString("0");
            LbWeatherHeavyRain.Text = SlWeatherHeavyRain.Value.ToString("0");
            LbWeatherFog.Text = SlWeatherFog.Value.ToString("0");
            LbWeatherSpecial.Text = SlWeatherSpecial.Value.ToString("0");
        }

        void UpdateModeControls()
        {
            var cfg = plugin.Set.ModeConfig();
            bool modeLocked = cfg.Mode != FishingMode.Story && plugin.Session != null && !plugin.Session.SiteModesUnlocked;
            var profile = modeLocked ? FishingModeProfile.For(FishingMode.Story) : cfg.Profile;
            CustomModePanel.Visibility = cfg.Mode == FishingMode.Custom ? Visibility.Visible : Visibility.Collapsed;
            LbCustomWaitMin.Text = cfg.CustomWaitMin + "s";
            LbCustomWaitMax.Text = cfg.CustomWaitMax + "s";
            LbSoundVolume.Text = plugin.Set.SoundVolume + "%";
            SlSoundVolume.IsEnabled = plugin.Set.SoundEnabled;
            BtnTestSound.IsEnabled = plugin.Set.SoundEnabled && plugin.Set.SoundVolume > 0;
            LbBgmVolume.Text = plugin.Set.BackgroundMusicVolume + "%";
            SlBgmVolume.IsEnabled = plugin.Set.BackgroundMusicEnabled;
            BtnTestBgm.IsEnabled = plugin.Set.BackgroundMusicEnabled && plugin.Set.BackgroundMusicVolume > 0;
            string autoText = profile.AllowsAutoFishing
                ? (plugin.Session?.AutoFishingUnlocked == true ? "可自动" : "允许自动钓鱼（完成三章剧情后解锁）").Translate()
                : "禁止自动钓鱼".Translate();
            string bonus = profile.CoinMultiplier > 1m || profile.XpMultiplier > 1.0
                ? $" · {"渔币".Translate()}/{"经验".Translate()} ×{profile.CoinMultiplier:0.##}/×{profile.XpMultiplier:0.##}"
                : "";
            string tag = profile.Mode switch
            {
                FishingMode.Nightmare => " · " + "冲刺/卸力看颜色".Translate(),
                FishingMode.Custom => " · " + "不计图鉴与剧情".Translate() + " · " + "仅可捐赠".Translate(),
                _ => ""
            };
            ModeSummary.Text = $"{"候鱼时间".Translate()} {profile.WaitMin:0}–{profile.WaitMax:0}s · {"脱钩基础值".Translate()} {profile.UnhookBase:0} · {autoText}{bonus}{tag}";
            if (modeLocked)
                ModeSummary.Text += " · " + "完成本场景全部剧情后解锁".Translate();
        }

        void SaveSettings()
        {
            if (loadingSettings || plugin == null) return;
            plugin.Set.ShowChargePercent = CbShowChargePercent.IsChecked == true;
            plugin.Set.ChargeColorHint = CbChargeColorHint.IsChecked == true;
            plugin.Set.ShowOperationHints = CbShowOperationHints.IsChecked == true;
            plugin.Set.RareNotice = CbRareNotice.IsChecked == true;
            plugin.Set.KeepAutoOnWindowClose = CbKeepAutoOnClose.IsChecked == true;
            plugin.Set.ShowPredictionRing = CbShowPredictionRing.IsChecked == true;
            plugin.Set.ReduceMotion = CbReduceMotion.IsChecked == true;
            plugin.Set.HighContrastHints = CbHighContrast.IsChecked == true;
            plugin.Set.AllowExtensionWrites = CbAllowExtensionWrites.IsChecked == true;
            plugin.Set.HostMoneyLinkEnabled = CbHostMoneyLink.IsChecked == true;
            plugin.Set.SoundEnabled = CbSoundEnabled.IsChecked == true;
            plugin.Set.SoundVolume = (int)Math.Round(SlSoundVolume.Value);
            plugin.Set.BackgroundMusicEnabled = CbBgmEnabled.IsChecked == true;
            plugin.Set.BackgroundMusicVolume = (int)Math.Round(SlBgmVolume.Value);
            if (CbFishingMode.SelectedItem is ComboBoxItem modeItem && modeItem.Tag is string modeTag)
                plugin.Set.FishingModeName = modeTag;
            int wmin = (int)Math.Round(SlCustomWaitMin.Value);
            int wmax = (int)Math.Round(SlCustomWaitMax.Value);
            if (wmin > wmax) wmax = wmin;
            plugin.Set.CustomWaitMin = wmin;
            plugin.Set.CustomWaitMax = wmax;
            if (CbCustomUnhook.SelectedItem is ComboBoxItem unhookItem && unhookItem.Tag is int unhookVal)
                plugin.Set.CustomUnhookBase = unhookVal;
            plugin.Set.WeatherSunny = (int)Math.Round(SlWeatherSunny.Value);
            plugin.Set.WeatherCloudy = (int)Math.Round(SlWeatherCloudy.Value);
            plugin.Set.WeatherLightRain = (int)Math.Round(SlWeatherLightRain.Value);
            plugin.Set.WeatherHeavyRain = (int)Math.Round(SlWeatherHeavyRain.Value);
            plugin.Set.WeatherFog = (int)Math.Round(SlWeatherFog.Value);
            plugin.Set.WeatherSpecial = (int)Math.Round(SlWeatherSpecial.Value);
            if (CbDefaultDuration.SelectedItem is ComboBoxItem item && item.Tag is string duration)
                plugin.Set.Duration = duration;
            ExtensionWarning.Visibility = plugin.Set.AllowExtensionWrites ? Visibility.Visible : Visibility.Collapsed;
            UpdateModeControls();
            plugin.NotifySettingsChanged();
        }

        private void DefaultDuration_Changed(object sender, SelectionChangedEventArgs e) => SaveSettings();
        private void FishingMode_Changed(object sender, SelectionChangedEventArgs e) => SaveSettings();
        private void CustomUnhook_Changed(object sender, SelectionChangedEventArgs e) => SaveSettings();
        private void SoundVolume_Changed(object sender, RoutedPropertyChangedEventArgs<double> e) => SaveSettings();
        private void BgmVolume_Changed(object sender, RoutedPropertyChangedEventArgs<double> e) => SaveSettings();
        private void TestSound_Click(object sender, RoutedEventArgs e)
        {
            if (plugin == null || !plugin.Set.SoundEnabled || plugin.Set.SoundVolume <= 0) return;
            try
            {
                string dir = Path.GetDirectoryName(typeof(winSetting).Assembly.Location) ?? "";
                string audioPath = Path.Combine(dir, "Art", "Audio", "fish_caught.mp3");
                if (!File.Exists(audioPath))
                    audioPath = Path.Combine(dir, "Art", "Audio", "fish_surface.mp3");
                if (!File.Exists(audioPath)) return;
                StartPreview(audioPath, plugin.Set.SoundVolume);
            }
            catch { }
        }
        private void TestBgm_Click(object sender, RoutedEventArgs e)
        {
            if (plugin == null || !plugin.Set.BackgroundMusicEnabled || plugin.Set.BackgroundMusicVolume <= 0) return;
            try
            {
                string dir = Path.GetDirectoryName(typeof(winSetting).Assembly.Location) ?? "";
                string siteId = plugin.Session?.SiteId;
                string file = siteId switch
                {
                    "creek" => "fishing_bgm_creek.mp3",
                    "coast" => "fishing_bgm_coast.mp3",
                    _ => "fishing_bgm_lake.mp3"
                };
                string audioPath = Path.Combine(dir, "Art", "Audio", file);
                if (!File.Exists(audioPath)) return;
                StartPreview(audioPath, plugin.Set.BackgroundMusicVolume);
            }
            catch { }
        }
        void StartPreview(string audioPath, int volume)
        {
            StopPreviewSound();
            previewPlayer = new MediaPlayer();
            previewPlayer.Volume = Math.Clamp(volume / 100.0, 0, 1);
            previewPlayer.Open(new Uri(audioPath, UriKind.Absolute));
            previewPlayer.Play();
        }
        void StopPreviewSound()
        {
            if (previewPlayer == null) return;
            try { previewPlayer.Stop(); previewPlayer.Close(); } catch { }
            previewPlayer = null;
        }
        private void CustomParam_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (loadingSettings || SlCustomWaitMin == null || SlCustomWaitMax == null) return;
            loadingSettings = true;
            if (ReferenceEquals(sender, SlCustomWaitMin) && SlCustomWaitMin.Value > SlCustomWaitMax.Value)
                SlCustomWaitMax.Value = SlCustomWaitMin.Value;
            else if (ReferenceEquals(sender, SlCustomWaitMax) && SlCustomWaitMax.Value < SlCustomWaitMin.Value)
                SlCustomWaitMin.Value = SlCustomWaitMax.Value;
            loadingSettings = false;
            SaveSettings();
        }

        private void ClearProgress_Click(object sender, RoutedEventArgs e)
        {
            ClearProgressNotice.Text = "";
            ClearProgress.IsEnabled = false;
            ClearProgressConfirm.Visibility = Visibility.Visible;
            ConfirmClearProgress.Focus();
        }

        private void CancelClearProgress_Click(object sender, RoutedEventArgs e)
        {
            ClearProgressConfirm.Visibility = Visibility.Collapsed;
            ClearProgress.IsEnabled = true;
        }

        private void ConfirmClearProgress_Click(object sender, RoutedEventArgs e)
        {
            if (!plugin.ClearAllData())
            {
                ClearProgressNotice.Text = "清除失败，请检查数据目录权限。".Translate();
                return;
            }
            ClearProgressConfirm.Visibility = Visibility.Collapsed;
            ClearProgress.IsEnabled = true;
            ClearProgressNotice.Text = "存档已清除。".Translate();
            Render();
        }

        private void WeatherOdds_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (loadingSettings) return;
            UpdateWeatherLabels();
            SaveSettings();
        }

        private void ResetSettings_Click(object sender, RoutedEventArgs e)
        {
            loadingSettings = true;
            CbShowChargePercent.IsChecked = true;
            CbChargeColorHint.IsChecked = true;
            CbShowOperationHints.IsChecked = true;
            CbRareNotice.IsChecked = true;
            CbKeepAutoOnClose.IsChecked = true;
            CbShowPredictionRing.IsChecked = false;
            CbReduceMotion.IsChecked = false;
            CbHighContrast.IsChecked = false;
            CbAllowExtensionWrites.IsChecked = false;
            CbHostMoneyLink.IsChecked = false;
            CbSoundEnabled.IsChecked = true;
            SlSoundVolume.Value = 70;
            CbBgmEnabled.IsChecked = true;
            SlBgmVolume.Value = 35;
            CbFishingMode.SelectedItem = CbFishingMode.Items[0];
            SlCustomWaitMin.Value = 8;
            SlCustomWaitMax.Value = 20;
            SetWeather(SlWeatherSunny, LbWeatherSunny, 35);
            SetWeather(SlWeatherCloudy, LbWeatherCloudy, 25);
            SetWeather(SlWeatherLightRain, LbWeatherLightRain, 20);
            SetWeather(SlWeatherHeavyRain, LbWeatherHeavyRain, 10);
            SetWeather(SlWeatherFog, LbWeatherFog, 7);
            SetWeather(SlWeatherSpecial, LbWeatherSpecial, 3);
            CbCustomUnhook.SelectedItem = CbCustomUnhook.Items[1];
            CbDefaultDuration.SelectedItem = CbDefaultDuration.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == "30")
                ?? CbDefaultDuration.Items[1];
            loadingSettings = false;
            SaveSettings();
        }

        private void Refresh_Click(object sender, RoutedEventArgs e) => plugin.Refresh();

        private void ImportPack_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "选择数据包 ZIP 文件".Translate(),
                Filter = "Fisher 数据包 ZIP (*.zip)|*.zip",
                CheckFileExists = true,
                Multiselect = false
            };
            if (dialog.ShowDialog(this) != true) return;
            try
            {
                var (doc, assets) = PackTool.PackIO.ReadZip(dialog.FileName);
                var data = PackTool.PackData.FromDoc(doc, assets);
                var check = data.Validate();
                if (!check.Ok)
                {
                    string detail = string.Join("\n", check.Errors.Take(6).Select(x => x.Path + "：" + x.Message + (string.IsNullOrEmpty(x.Detail) ? "" : "（" + x.Detail + "）")));
                    MessageBox.Show(this, "数据包导入失败：".Translate() + "\n" + detail, "导入数据包".Translate(),
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                string id = PackTool.J.GetStr(doc, "id");
                bool installed = PackTool.PackIO.InstallToPacks(FisherPlugin.PacksRoot, doc, assets, existing =>
                    MessageBox.Show(this, "数据包已存在，是否覆盖？".Translate() + "\n" + existing, "导入数据包".Translate(),
                        MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes);
                if (!installed) return;
                plugin.Refresh();
                MessageBox.Show(this, "数据包导入成功，请在下方确认启用状态。".Translate() + "\n" + id, "导入数据包".Translate(),
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "数据包导入失败：".Translate() + "\n" + ex.Message, "导入数据包".Translate(),
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void OpenPackTool_Click(object sender, RoutedEventArgs e)
        {
            var tool = new PackTool.PackToolWindow(plugin.Refresh, FisherPlugin.PacksRoot);
            tool.Show();
        }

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
                if (session.HasRev4Backup) Option("rev4", "从 1.0.13 备份恢复");
                if (session.HasRev3Backup) Option("rev3", "从 0.7.4 备份恢复");
                if (session.HasRev2Backup) Option("rev2", "从 0.7.0 备份恢复");
                if (session.HasRevisionBackup) Option("rev", "从 0.6.0 备份恢复");
                if (session.HasV1Backup) Option("v1", "从旧档备份恢复");
                if (!session.RecoveryAvailable)
                    Recovery.Children.Add(new TextBlock { Text = "请手动备份并恢复存档。".Translate(),
                        TextWrapping = TextWrapping.Wrap, Foreground = Foreground });
            }
            else
            {
                var text = "鱼篓".Translate() + $" {session.Journal.BagCount}/{session.Journal.Capacity}";
                if (session.Migration is { } report)
                    text += " · " + string.Format(JournalMessages.MigrationSummary.Translate(),
                        report.Kept, report.CodexSpecies, report.DuplicateEntries, report.Overflow);
                JournalStatus.Text = text;
            }
            CbHostMoneyLink.IsEnabled = !session.HostLinkBlocked;
            HostMoneyWarning.Text = (session.HostLinkBlocked
                ? "宿主存档无法核对，桌宠币兑换已停用，本次渔币已退还。"
                : "默认关闭。开启后，可在商店手动将渔币单向兑换为桌宠币（不可反向兑换）；兑换倍率与每日兑换额度均随本体等级与转生次数提高，每日额度为 50 × 等级系数 × 转生系数 渔币。发放前会核对宿主存档，异常时停止发放并退还本次渔币。").Translate();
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
                string apiStatus = pack.Outdated ? " · " + "已过时".Translate()
                    : pack.Status == "NeedsUpdate" ? " · " + "需更新模组".Translate() : "";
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
