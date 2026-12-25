using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace VPet.Plugin.Fisher.PackTool;

public sealed class PackToolWindow : Window
{
    private PackData pack = new PackData();
    private string currentView = "basic";
    private readonly Action onInstalled;
    private readonly string defaultPacksRoot;

    private readonly StackPanel pageStack = new StackPanel();
    private readonly TextBlock sideName = new TextBlock();
    private readonly TextBlock sideId = new TextBlock();
    private readonly WrapPanel sideMeta = new WrapPanel();
    private readonly StackPanel navPanel = new StackPanel();
    private readonly ScrollViewer pageScroll = new ScrollViewer();
    private readonly Dictionary<string, Button> navButtons = new Dictionary<string, Button>();

    private static readonly (string Key, string Title, string Desc)[] Views =
    {
        ("basic", "基本信息", "设置数据包 ID、版本与多语言名称。"),
        ("fish", "鱼类", "定义新鱼种的外观、难度、行为、偏好与咬钩倍率。"),
        ("rods", "钓竿", "添加钓竿图标、右侧黄区点数与商店属性。"),
        ("baits", "饵料", "设置饵料图标、默认倍率与针对鱼种的咬钩倍率。"),
        ("sites", "场地", "创建新钓场场景、限制分组并配置鱼王条件。"),
        ("orders", "委托", "创建每日委托：指定鱼种、场地或品质目标。"),
        ("animations", "角色动作", "为桌宠角色制作抛竿、等待、收线等帧动画。"),
        ("validation", "校验与导出", "查看完整校验结果、预览 pack.json 并导出或安装。")
    };

    public PackToolWindow(Action onInstalled = null, string defaultPacksRoot = null)
    {
        this.onInstalled = onInstalled;
        this.defaultPacksRoot = defaultPacksRoot;
        Theme.Init(Application.Current);
        Title = "Fisher 数据包制作工具";
        WindowPlacement.Configure(this, 1340, 870, 1040, 640);
        Background = new LinearGradientBrush(
            (Color)ColorConverter.ConvertFromString("#06131C"),
            (Color)ColorConverter.ConvertFromString("#08212E"), 70);
        Foreground = Theme.B(Theme.Text);
        FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI");

        var main = new DockPanel { LastChildFill = true };

        // 顶栏
        var headerBorder = new Border
        {
            Background = Theme.B("#0C2433"), BorderBrush = Theme.B(Theme.Line), BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(18, 12, 18, 12)
        };
        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var brand = new StackPanel { Orientation = Orientation.Horizontal };
        var mark = new Border
        {
            Width = 40, Height = 40, CornerRadius = new CornerRadius(12),
            Background = new LinearGradientBrush(
                (Color)ColorConverter.ConvertFromString("#66F0DD"),
                (Color)ColorConverter.ConvertFromString("#18B3A1"), 135),
            Margin = new Thickness(0, 0, 11, 0),
            Child = new TextBlock
            {
                Text = "F", FontSize = 20, FontWeight = FontWeights.Black, Foreground = Theme.B(Theme.AccentInk),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            }
        };
        brand.Children.Add(mark);
        var brandText = new StackPanel();
        brandText.Children.Add(new TextBlock { Text = "Fisher 数据包制作工具", FontSize = 17, FontWeight = FontWeights.Bold, Foreground = Theme.B(Theme.Text) });
        brandText.Children.Add(new TextBlock { Text = "可视化创建内容包 · 本地离线 · 随模组发布", FontSize = 11.5, Foreground = Theme.B(Theme.Muted), Margin = new Thickness(0, 2, 0, 0) });
        brand.Children.Add(brandText);
        Grid.SetColumn(brand, 0); header.Children.Add(brand);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        Button ActionBtn(string text, string style, string glyph, Action click)
        {
            var b = Theme.Button(text, style, glyph);
            b.Margin = new Thickness(7, 0, 0, 0);
            b.Click += (s, e) => click();
            return b;
        }
        actions.Children.Add(ActionBtn("新建", "BtnBase", "\uE710", NewPack));
        actions.Children.Add(ActionBtn("导入文件夹", "BtnBase", "\uE8B7", ImportFolder));
        actions.Children.Add(ActionBtn("导入 ZIP", "BtnBase", "\uE8E5", ImportZip));
        actions.Children.Add(ActionBtn("校验", "BtnBase", "\uE73E", () => { currentView = "validation"; UpdateNavStyles(); RenderPage(); }));
        actions.Children.Add(ActionBtn("导出数据包", "PrimaryBtn", "\uE896", DoExport));
        Grid.SetColumn(actions, 2); header.Children.Add(actions);
        headerBorder.Child = header;
        DockPanel.SetDock(headerBorder, Dock.Top);
        main.Children.Add(headerBorder);

        // 主体
        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(244) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var sideBorder = new Border
        {
            Background = Theme.B("#0A1E2B"), BorderBrush = Theme.B(Theme.Line), BorderThickness = new Thickness(0, 0, 1, 0)
        };
        var sideScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var sideStack = new StackPanel { Margin = new Thickness(14, 16, 14, 18) };

        var packCard = new Border
        {
            Background = Theme.B(Theme.Panel), BorderBrush = Theme.B(Theme.Line), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14), Padding = new Thickness(13, 12, 13, 12), Margin = new Thickness(0, 0, 0, 14)
        };
        var packStack = new StackPanel();
        packStack.Children.Add(new TextBlock { Text = "当前数据包", Foreground = Theme.B(Theme.Faint), FontSize = 11, Margin = new Thickness(0, 0, 0, 5) });
        sideName.FontSize = 15; sideName.FontWeight = FontWeights.Bold; sideName.Foreground = Theme.B(Theme.Text);
        sideName.TextWrapping = TextWrapping.Wrap;
        packStack.Children.Add(sideName);
        sideId.FontSize = 12; sideId.Foreground = Theme.B(Theme.Accent); sideId.Margin = new Thickness(0, 3, 0, 0);
        sideId.TextWrapping = TextWrapping.Wrap;
        packStack.Children.Add(sideId);
        sideMeta.Margin = new Thickness(0, 9, 0, 0);
        packStack.Children.Add(sideMeta);
        packCard.Child = packStack;
        sideStack.Children.Add(packCard);

        var navBorder = new Border
        {
            Background = Theme.B(Theme.Panel), BorderBrush = Theme.B(Theme.Line), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14), Padding = new Thickness(7), Margin = new Thickness(0, 0, 0, 14)
        };
        navBorder.Child = navPanel;
        sideStack.Children.Add(navBorder);

        var helpBorder = new Border
        {
            Background = Theme.B("#081A25"), BorderBrush = Theme.B(Theme.LineSoft), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 11, 12, 11)
        };
        var help = new StackPanel();
        help.Children.Add(new TextBlock { Text = "快速上手", Foreground = Theme.B(Theme.Text), FontWeight = FontWeights.SemiBold, FontSize = 12.5, Margin = new Thickness(0, 0, 0, 6) });
        foreach (string line in new[]
        {
            "1. 在「基本信息」填写包 ID 与名称。",
            "2. 到各内容页添加鱼、竿、饵等并选择 PNG。",
            "3. 在「校验与导出」检查后导出 ZIP。",
            "4. 解压到 ModData/Fisher/Packs/，或直接安装到 Packs 目录。",
            "所有数据只保存在当前窗口中，记得及时导出。"
        })
        {
            help.Children.Add(new TextBlock
            {
                Text = line, Foreground = Theme.B(Theme.Muted), FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 5), LineHeight = 18
            });
        }
        helpBorder.Child = help;
        sideStack.Children.Add(helpBorder);

        sideScroll.Content = sideStack;
        sideBorder.Child = sideScroll;
        Grid.SetColumn(sideBorder, 0); body.Children.Add(sideBorder);

        pageScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        pageScroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        pageScroll.Content = pageStack;
        pageStack.Margin = new Thickness(20, 16, 20, 24);
        Grid.SetColumn(pageScroll, 1); body.Children.Add(pageScroll);

        main.Children.Add(body);
        Content = main;

        RenderAll();
    }

    // ---------- 状态 / 导航 ----------
    private bool HasEditedContent() =>
        pack.Fish.Count + pack.Rods.Count + pack.Baits.Count + pack.Sites.Count + pack.Orders.Count + pack.Animations.Count > 0 ||
        !string.IsNullOrWhiteSpace(pack.Id) || !string.IsNullOrWhiteSpace(pack.Name["zh-Hans"]);

    private void NewPack()
    {
        if (HasEditedContent() && MessageBox.Show(this, "新建将清空当前正在编辑的数据包，确定继续吗？", "新建数据包",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        pack = new PackData();
        currentView = "basic";
        RenderAll();
    }

    private void ApplyImported(Dictionary<string, object> doc, Dictionary<string, Asset> assets)
    {
        pack = PackData.FromDoc(doc, assets);
        if (pack.ApiVersion != "1.1" && pack.ApiVersion != "1.2")
        {
            pack.ApiVersion = "1.2";
            MessageBox.Show(this, "旧版 API 数据包已按 API 1.2 载入，导出时会写入 apiVersion 1.2。", "导入数据包",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
        if (string.IsNullOrEmpty(pack.Version)) pack.Version = "1.0.0";
        currentView = "basic";
        RenderAll();
    }

    private void ImportFolder()
    {
        var dlg = new OpenFolderDialog { Title = "选择数据包文件夹（包含 pack.json 与 assets）", Multiselect = false };
        if (dlg.ShowDialog(this) != true) return;
        string pj = Path.Combine(dlg.FolderName, "pack.json");
        if (!File.Exists(pj))
        {
            MessageBox.Show(this, "所选文件夹中没有 pack.json。请选择数据包所在文件夹。", "导入文件夹", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        try
        {
            var (doc, assets) = PackIO.ReadFolder(pj);
            ApplyImported(doc, assets);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "导入文件夹失败：" + ex.Message, "导入文件夹", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ImportZip()
    {
        var dlg = new OpenFileDialog { Title = "选择数据包 ZIP", Filter = "数据包 ZIP (*.zip)|*.zip", CheckFileExists = true };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            var (doc, assets) = PackIO.ReadZip(dlg.FileName);
            ApplyImported(doc, assets);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "导入 ZIP 失败：" + ex.Message, "导入 ZIP", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void RenderAll()
    {
        UpdateSidebar();
        RenderNav();
        RenderPage();
    }

    private void UpdateSidebar()
    {
        string display = "";
        if (!string.IsNullOrWhiteSpace(pack.Name["zh-Hans"])) display = pack.Name["zh-Hans"];
        else if (!string.IsNullOrWhiteSpace(pack.Name["en"])) display = pack.Name["en"];
        sideName.Text = string.IsNullOrWhiteSpace(display) ? "未命名数据包" : display;
        sideId.Text = string.IsNullOrWhiteSpace(pack.Id) ? "尚未填写包 ID" : pack.Id;
        sideMeta.Children.Clear();
        sideMeta.Children.Add(Theme.Pill("API " + pack.ApiVersion, Theme.Accent, "#10303C"));
        sideMeta.Children.Add(Theme.Pill("v" + (string.IsNullOrWhiteSpace(pack.Version) ? "0.0.0" : pack.Version), Theme.Gold, "#33291A"));
        sideMeta.Children.Add(Theme.Pill("内容 " + TotalItems(), "#9DD7E5", "#12303D"));
    }

    private int TotalItems() =>
        pack.Fish.Count + pack.Rods.Count + pack.Baits.Count + pack.Sites.Count + pack.Orders.Count + pack.Animations.Count;

    private int CountFor(string key)
    {
        switch (key)
        {
            case "fish": return pack.Fish.Count;
            case "rods": return pack.Rods.Count;
            case "baits": return pack.Baits.Count;
            case "sites": return pack.Sites.Count;
            case "orders": return pack.Orders.Count;
            case "animations": return pack.Animations.Count;
            default: return -1;
        }
    }

    private void RenderNav()
    {
        navPanel.Children.Clear();
        navButtons.Clear();
        foreach (var (key, title, _) in Views)
        {
            int count = CountFor(key);
            var button = new Button
            {
                HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 0, 0, 3), Cursor = Cursors.Hand, BorderThickness = new Thickness(1),
                Background = Brushes.Transparent, BorderBrush = Brushes.Transparent
            };
            var dock = new DockPanel();
            var label = new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.SemiBold };
            dock.Children.Add(label);
            if (count >= 0)
            {
                var badge = new TextBlock
                {
                    Text = count.ToString(CultureInfo.InvariantCulture), FontSize = 11, Foreground = Theme.B(Theme.Muted),
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
                    MinWidth = 22, TextAlignment = TextAlignment.Center, Padding = new Thickness(5, 1, 5, 1),
                    Background = Theme.B("#102C3C"), Tag = "badge"
                };
                DockPanel.SetDock(badge, Dock.Right);
                dock.Children.Add(badge);
            }
            button.Content = dock;
            string viewKey = key;
            button.Click += (s, e) => { currentView = viewKey; UpdateNavStyles(); RenderPage(); pageScroll.ScrollToTop(); };
            navButtons[key] = button;
            navPanel.Children.Add(button);
        }
        UpdateNavStyles();
    }

    private void UpdateNavStyles()
    {
        foreach (var pair in navButtons)
        {
            bool active = pair.Key == currentView;
            var button = pair.Value;
            button.Background = active ? Theme.B("#143B4C") : Brushes.Transparent;
            button.BorderBrush = active ? Theme.B("#2F8C93") : Brushes.Transparent;
            if (button.Content is DockPanel dock && dock.Children.Count > 0 && dock.Children[0] is TextBlock label)
                label.Foreground = active ? Theme.B(Theme.Text) : Theme.B(Theme.Muted);
            else if (button.Content is TextBlock tb)
                tb.Foreground = active ? Theme.B(Theme.Text) : Theme.B(Theme.Muted);
        }
    }

    private void RenderPage()
    {
        pageStack.Children.Clear();
        switch (currentView)
        {
            case "basic": BuildBasicPage(); break;
            case "validation": BuildValidationPage(); break;
            case "fish":
            case "rods":
            case "baits":
            case "sites":
            case "orders":
            case "animations":
                BuildListPage(currentView); break;
            default: BuildBasicPage(); break;
        }
    }

    // ---------- 通用小部件 ----------
    private static StackPanel FieldBlock(string label, string hint, UIElement control, bool required = false, double marginBottom = 12)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 0, 0, marginBottom) };
        var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 5) };
        header.Children.Add(new TextBlock { Text = label, Foreground = Theme.B(Theme.Muted), FontSize = 12, FontWeight = FontWeights.SemiBold });
        if (required) header.Children.Add(new TextBlock { Text = " *", Foreground = Theme.B(Theme.Danger), FontSize = 12, FontWeight = FontWeights.Bold });
        sp.Children.Add(header);
        sp.Children.Add(control);
        if (!string.IsNullOrEmpty(hint))
            sp.Children.Add(new TextBlock { Text = hint, Foreground = Theme.B(Theme.Faint), FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 0) });
        return sp;
    }

    private Border PageHeader(string title, string desc, params UIElement[] rightButtons)
    {
        var grid = new Grid { Margin = new Thickness(2, 0, 2, 14) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = title, FontSize = 22, FontWeight = FontWeights.Bold, Foreground = Theme.B(Theme.Text) });
        stack.Children.Add(new TextBlock { Text = desc, FontSize = 12.5, Foreground = Theme.B(Theme.Muted), Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap });
        Grid.SetColumn(stack, 0); grid.Children.Add(stack);
        if (rightButtons != null && rightButtons.Length > 0)
        {
            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom };
            foreach (var b in rightButtons)
            {
                if (b is FrameworkElement fe) fe.Margin = new Thickness(8, 0, 0, 0);
                actions.Children.Add(b);
            }
            Grid.SetColumn(actions, 1); grid.Children.Add(actions);
        }
        return new Border { Child = grid, Margin = new Thickness(0, 0, 0, 2) };
    }

    // ---------- 基本信息页 ----------
    private void BuildBasicPage()
    {
        var hero = new Border
        {
            CornerRadius = new CornerRadius(16), Padding = new Thickness(20, 18, 20, 18), Margin = new Thickness(0, 0, 0, 14),
            BorderBrush = Theme.B(Theme.Line), BorderThickness = new Thickness(1),
            Background = new LinearGradientBrush(
                (Color)ColorConverter.ConvertFromString("#123C4D"),
                (Color)ColorConverter.ConvertFromString("#0B202D"), 25)
        };
        var heroStack = new StackPanel();
        heroStack.Children.Add(new TextBlock { Text = "构建属于你的钓鱼数据包", FontSize = 22, FontWeight = FontWeights.Bold, Foreground = Theme.B(Theme.Text) });
        heroStack.Children.Add(new TextBlock
        {
            Text = "面向 Fisher API 1.2（兼容 1.1）。添加鱼、钓竿、饵料、场地、委托与角色动作，图片会自动收集到 assets/ 目录，一键导出可安装的 ZIP。",
            Foreground = Theme.B(Theme.Muted), FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 0)
        });
        var stats = new WrapPanel { Margin = new Thickness(0, 15, 0, 0) };
        void Stat(string title, int count)
        {
            var b = new Border
            {
                Background = Theme.B("#071E2A"), BorderBrush = Theme.B(Theme.Line), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12), Padding = new Thickness(13, 8, 15, 8), Margin = new Thickness(0, 0, 10, 8), MinWidth = 104
            };
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = count.ToString(CultureInfo.InvariantCulture), FontSize = 20, FontWeight = FontWeights.Bold, Foreground = Theme.B(Theme.Accent) });
            sp.Children.Add(new TextBlock { Text = title, FontSize = 11.5, Foreground = Theme.B(Theme.Muted) });
            b.Child = sp;
            stats.Children.Add(b);
        }
        Stat("鱼类", pack.Fish.Count); Stat("钓竿", pack.Rods.Count); Stat("饵料", pack.Baits.Count);
        Stat("场地", pack.Sites.Count); Stat("委托", pack.Orders.Count); Stat("角色动作", pack.Animations.Count);
        heroStack.Children.Add(stats);
        hero.Child = heroStack;
        pageStack.Children.Add(hero);

        // 数据包信息
        var infoStack = new StackPanel();
        infoStack.Children.Add(new TextBlock { Text = "数据包信息", FontSize = 15, FontWeight = FontWeights.Bold, Foreground = Theme.B(Theme.Text), Margin = new Thickness(0, 0, 0, 14) });
        var topGrid = new Grid();
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var apiCombo = new ComboBox { Style = Theme.Get("ComboStyle") };
        apiCombo.Items.Add(new FieldOption { Value = "1.2", Label = "1.2 · 当前最新（推荐）" });
        apiCombo.Items.Add(new FieldOption { Value = "1.1", Label = "1.1 · 不含委托" });
        apiCombo.SelectedIndex = pack.ApiVersion == "1.1" ? 1 : 0;
        apiCombo.SelectionChanged += (s, e) =>
        {
            if (apiCombo.SelectedItem is FieldOption opt) { pack.ApiVersion = opt.Value; UpdateSidebar(); }
        };
        var apiBlock = FieldBlock("API 版本", "1.2 支持委托 orders[]；1.1 及更早版本包无法读取委托。", apiCombo);
        apiBlock.Margin = new Thickness(0, 0, 14, 12);
        Grid.SetColumn(apiBlock, 0); topGrid.Children.Add(apiBlock);

        var idBox = new TextBox { Style = Theme.Get("InputStyle"), Text = pack.Id ?? "" };
        idBox.TextChanged += (s, e) => { pack.Id = idBox.Text.Trim(); UpdateSidebar(); };
        var idBlock = FieldBlock("数据包 ID", "小写字母开头，格式 包名.命名空间，例如 my.fishing；目录名必须与 ID 一致，core 为保留前缀。", idBox, true);
        idBlock.Margin = new Thickness(0, 0, 14, 12);
        Grid.SetColumn(idBlock, 1); topGrid.Children.Add(idBlock);

        var verBox = new TextBox { Style = Theme.Get("InputStyle"), Text = pack.Version ?? "" };
        verBox.TextChanged += (s, e) => { pack.Version = verBox.Text.Trim(); UpdateSidebar(); };
        var verBlock = FieldBlock("数据包版本", "三段式版本号，例如 1.0.0。", verBox, true);
        verBlock.Margin = new Thickness(0, 0, 0, 12);
        Grid.SetColumn(verBlock, 2); topGrid.Children.Add(verBlock);
        infoStack.Children.Add(topGrid);

        var nameGrid = new Grid { Margin = new Thickness(0, 2, 0, 0) };
        nameGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        nameGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        nameGrid.RowDefinitions.Add(new RowDefinition());
        nameGrid.RowDefinitions.Add(new RowDefinition());
        string[] langs = { "zh-Hans", "zh-Hant", "en", "ja" };
        string[] langLabels = { "名称 · 简体中文（必填）", "名称 · 繁體中文", "名称 · English", "名称 · 日本語" };
        for (int i = 0; i < langs.Length; i++)
        {
            string lang = langs[i];
            var tb = new TextBox { Style = Theme.Get("InputStyle"), Text = pack.Name.TryGetValue(lang, out var val) ? val : "" };
            tb.TextChanged += (s, e) => { pack.Name[lang] = tb.Text; UpdateSidebar(); };
            var block = FieldBlock(langLabels[i], "", tb, lang == "zh-Hans", 10);
            block.Margin = new Thickness(0, 0, i % 2 == 0 ? 12 : 0, 10);
            Grid.SetRow(block, i / 2);
            Grid.SetColumn(block, i % 2);
            nameGrid.Children.Add(block);
        }
        infoStack.Children.Add(nameGrid);
        pageStack.Children.Add(Theme.Card(infoStack, new Thickness(18, 16, 18, 10)));

        // 快速提示
        var tipsGrid = new Grid();
        for (int i = 0; i < 4; i++) tipsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        string[,] tips =
        {
            { "优先校验", "分页内保存单项，到「校验与导出」检查全部引用、范围与跨对象规则。" },
            { "图片规范", "PNG 且单边 ≤2048；工具会把所选图片复制到 assets/，导出时只打包被引用的图片。" },
            { "引用格式", "同包引用：包ID:对象ID；内置鱼 core:00–29，内置饵 core:bread/worm/nectar/corn/shrimp。" },
            { "安装方式", "导出 ZIP 后解压到 ModData/Fisher/Packs/，或在「校验与导出」中直接安装。" }
        };
        for (int i = 0; i < 4; i++)
        {
            var tip = new Border
            {
                Background = Theme.B("#0A202D"), BorderBrush = Theme.B(Theme.LineSoft), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(i == 0 ? 0 : 10, 0, 0, 0)
            };
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = tips[i, 0], Foreground = Theme.B(Theme.Gold), FontSize = 12, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 4) });
            sp.Children.Add(new TextBlock { Text = tips[i, 1], Foreground = Theme.B(Theme.Muted), FontSize = 11.5, TextWrapping = TextWrapping.Wrap, LineHeight = 18 });
            tip.Child = sp;
            Grid.SetColumn(tip, i); tipsGrid.Children.Add(tip);
        }
        pageStack.Children.Add(tipsGrid);
    }

    // ---------- 内容列表页 ----------
    private static string RankLabel(string rank)
    {
        int idx = Array.IndexOf(Core.Ranks, rank);
        return idx >= 0 ? Core.Ranks[idx] + " · " + Core.RankLabels[idx] : rank ?? "";
    }

    private string GetThumbPath(string kind, Dictionary<string, object> item)
    {
        switch (kind)
        {
            case "fish": return J.GetStr(item, "image");
            case "rods": return J.GetStr(item, "icon");
            case "baits": return J.GetStr(item, "icon");
            case "sites": return J.GetStr(item, "image");
            case "animations":
                var actions = J.Get(item, "actions") as Dictionary<string, object>;
                if (actions != null)
                {
                    if (actions.TryGetValue("wait", out var waitClip) && waitClip is Dictionary<string, object> wc) return FirstFrameImage(wc);
                    foreach (var pair in actions)
                        if (pair.Value is Dictionary<string, object> clip)
                        {
                            string img = FirstFrameImage(clip);
                            if (!string.IsNullOrEmpty(img)) return img;
                        }
                }
                return "";
            default: return "";
        }
    }

    private static string FirstFrameImage(Dictionary<string, object> clip)
    {
        var frames = J.List(J.Get(clip, "frames"));
        if (frames == null || frames.Count == 0) return "";
        return frames[0] is Dictionary<string, object> f ? J.GetStr(f, "image") : "";
    }

    private string ItemMeta(string kind, Dictionary<string, object> item)
    {
        switch (kind)
        {
            case "fish":
                var sites = J.List(J.Get(item, "sites"));
                int siteCount = sites?.Count ?? 0;
                string baitRatesText = "";
                if (J.Get(item, "baitRates") is Dictionary<string, object> br) baitRatesText = " · " + br.Count + " 种饵";
                return $"{RankLabel(J.GetStr(item, "rank"))} · {siteCount} 个场地{baitRatesText} · 等待 {J.FormatNumber(J.GetNum(item, "baseWaitSeconds") ?? 10)}s";
            case "rods":
                return $"右侧黄区 {J.FormatNumber(J.GetNum(item, "yellowRight") ?? 20)} · 价格 {J.FormatNumber(J.GetNum(item, "price") ?? 0)}";
            case "baits":
                var fishRates = J.Get(item, "fishRates") as Dictionary<string, object>;
                return $"默认倍率 {J.FormatNumber(J.GetNum(item, "defaultRate") ?? 1)} · 指定鱼种 {(fishRates?.Count ?? 0)} 条";
            case "sites":
                return $"左侧黄区 {J.FormatNumber(J.GetNum(item, "leftYellow") ?? 14)} · 拉力 ×{J.FormatNumber(J.GetNum(item, "pullFactor") ?? 1)} · 解锁等级 {J.FormatNumber(J.GetNum(item, "unlockLevel") ?? 1)}";
            case "orders":
                return $"{FieldCatalog.Display(J.GetStr(item, "kind"))} · 场地 {J.GetStr(item, "siteId")} · 数量 {J.FormatNumber(J.GetNum(item, "count") ?? 1)} · 奖励 {J.FormatNumber(J.GetNum(item, "rewardCoins") ?? 0)} 渔币 / {J.FormatNumber(J.GetNum(item, "rewardXp") ?? 0)} 经验";
            case "animations":
                var actions = J.Get(item, "actions") as Dictionary<string, object>;
                int frameCount = 0;
                if (actions != null)
                    foreach (var pair in actions)
                        if (pair.Value is Dictionary<string, object> clip)
                        {
                            var fr = J.List(J.Get(clip, "frames"));
                            if (fr != null) frameCount += fr.Count;
                        }
                return $"角色 {J.GetStr(item, "petId")} · {(actions?.Count ?? 0)} 个动作 · {frameCount} 帧";
            default: return "";
        }
    }

    private Button SmallActionButton(string text, string style, Action click)
    {
        var b = Theme.Button(text, style);
        b.Style = Theme.Get("SmallBtn");
        b.Padding = new Thickness(9, 4, 9, 4);
        if (style == "DangerBtn")
        {
            b.Background = Theme.B("#3B1820"); b.BorderBrush = Theme.B("#6E3040"); b.Foreground = Theme.B("#FF8E9B");
        }
        b.Click += (s, e) => click();
        return b;
    }

    private void BuildListPage(string kind)
    {
        var headerMeta = Views.First(v => v.Key == kind);
        var addBtn = Theme.Button("添加" + PackData.KindLabel(kind), "PrimaryBtn", "\uE710");
        addBtn.Click += (s, e) => AddItem(kind);
        pageStack.Children.Add(PageHeader(headerMeta.Title, headerMeta.Desc, addBtn));
        var list = pack.ListFor(kind);
        if (list.Count == 0)
        {
            var empty = new Border
            {
                Background = Theme.B("#0A1E2B"), BorderBrush = Theme.B(Theme.Line), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(16), Padding = new Thickness(34), Margin = new Thickness(0, 4, 0, 0)
            };
            var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            sp.Children.Add(new TextBlock { Text = "还没有" + PackData.KindLabel(kind), FontSize = 17, FontWeight = FontWeights.Bold, Foreground = Theme.B(Theme.Text), HorizontalAlignment = HorizontalAlignment.Center });
            sp.Children.Add(new TextBlock
            {
                Text = "点击「添加" + PackData.KindLabel(kind) + "」开始编辑；每个条目保存后会在右侧显示摘要。",
                Foreground = Theme.B(Theme.Muted), FontSize = 12.5, Margin = new Thickness(0, 7, 0, 16), HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap
            });
            var cta = Theme.Button("添加" + PackData.KindLabel(kind), "PrimaryBtn", "\uE710");
            cta.HorizontalAlignment = HorizontalAlignment.Center;
            cta.Click += (s, e) => AddItem(kind);
            sp.Children.Add(cta);
            empty.Child = sp;
            pageStack.Children.Add(empty);
            return;
        }

        var wrap = new WrapPanel();
        for (int i = 0; i < list.Count; i++)
        {
            int index = i;
            var item = list[i];
            var card = new Border
            {
                Width = 380, Background = Theme.B("#0D2635"), BorderBrush = Theme.B(Theme.LineSoft), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14), Padding = new Thickness(13), Margin = new Thickness(0, 0, 12, 12)
            };
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var thumbBorder = new Border
            {
                Width = 62, Height = 62, CornerRadius = new CornerRadius(12), BorderBrush = Theme.B(Theme.Line),
                BorderThickness = new Thickness(1), Background = Theme.B("#0A202D"), Margin = new Thickness(0, 0, 12, 0),
                VerticalAlignment = VerticalAlignment.Top
            };
            string thumbPath = GetThumbPath(kind, item);
            Asset asset = null;
            if (!string.IsNullOrEmpty(thumbPath)) pack.Assets.TryGetValue(thumbPath, out asset);
            if (asset != null && asset.Image != null)
            {
                thumbBorder.Child = new Image { Source = asset.Image, Stretch = Stretch.Uniform, Margin = new Thickness(4) };
            }
            else
            {
                thumbBorder.Child = new TextBlock
                {
                    Text = PackData.KindLabel(kind).Substring(0, 1),
                    Foreground = Theme.B(Theme.Faint), FontSize = 18, FontWeight = FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                };
            }
            Grid.SetColumn(thumbBorder, 0); grid.Children.Add(thumbBorder);

            var body = new StackPanel();
            var titleRow = new WrapPanel();
            titleRow.Children.Add(new TextBlock { Text = pack.DisplayName(item), Foreground = Theme.B(Theme.Text), FontSize = 14, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center });
            string id = J.GetStr(item, "id");
            if (!string.IsNullOrEmpty(id))
            {
                titleRow.Children.Add(new Border
                {
                    Background = Theme.B("#12303D"), BorderBrush = Theme.B("#2C6C74"), BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8), Padding = new Thickness(6, 1, 6, 1),
                    Child = new TextBlock { Text = id, Foreground = Theme.B(Theme.Accent), FontSize = 11 }
                });
            }
            body.Children.Add(titleRow);
            body.Children.Add(new TextBlock
            {
                Text = ItemMeta(kind, item), Foreground = Theme.B(Theme.Muted), FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 0), LineHeight = 17
            });
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            actions.Children.Add(SmallActionButton("编辑", "BtnBase", () => EditItem(kind, index)));
            var copy = SmallActionButton("复制", "BtnBase", () => DuplicateItem(kind, index));
            copy.Margin = new Thickness(6, 0, 0, 0);
            actions.Children.Add(copy);
            var del = SmallActionButton("删除", "DangerBtn", () => DeleteItem(kind, index));
            del.Margin = new Thickness(6, 0, 0, 0);
            actions.Children.Add(del);
            body.Children.Add(actions);
            Grid.SetColumn(body, 1); grid.Children.Add(body);
            card.Child = grid;
            wrap.Children.Add(card);
        }
        pageStack.Children.Add(wrap);
    }

    private void AddItem(string kind)
    {
        var template = PackData.NewTemplate(kind);
        template["id"] = pack.UniqueId(kind, J.GetStr(template, "id"));
        var editor = new ItemEditorWindow(this, kind, template, pack, true);
        if (editor.ShowDialog() == true && editor.ResultItem != null)
        {
            pack.ListFor(kind).Add(editor.ResultItem);
            if (editor.ResultAssets != null) pack.Assets = editor.ResultAssets;
            RenderAll();
        }
    }

    private void EditItem(string kind, int index)
    {
        var list = pack.ListFor(kind);
        if (index < 0 || index >= list.Count) return;
        var editor = new ItemEditorWindow(this, kind, list[index], pack, false);
        if (editor.ShowDialog() == true && editor.ResultItem != null)
        {
            list[index] = editor.ResultItem;
            if (editor.ResultAssets != null) pack.Assets = editor.ResultAssets;
            RenderAll();
        }
    }

    private void DuplicateItem(string kind, int index)
    {
        var list = pack.ListFor(kind);
        if (index < 0 || index >= list.Count) return;
        var copy = J.CloneObj(list[index]);
        string oldId = J.GetStr(copy, "id");
        copy["id"] = pack.UniqueId(kind, string.IsNullOrEmpty(oldId) ? "copy" : oldId + "_copy");
        list.Insert(index + 1, copy);
        RenderAll();
    }

    private void DeleteItem(string kind, int index)
    {
        var list = pack.ListFor(kind);
        if (index < 0 || index >= list.Count) return;
        string name = pack.DisplayName(list[index]);
        if (MessageBox.Show(this, $"确定删除「{name}」吗？", "删除" + PackData.KindLabel(kind),
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        list.RemoveAt(index);
        RenderAll();
    }

    // ---------- 校验与导出页 ----------
    private void BuildValidationPage()
    {
        var result = pack.Validate();
        var exportBtn = Theme.Button("导出数据包 ZIP", "PrimaryBtn", "\uE896");
        exportBtn.Click += (s, e) => DoExport();
        var installBtn = Theme.Button("安装到 Packs 目录", "GoldBtn", "\uE8B7");
        installBtn.Click += (s, e) => DoInstall();
        pageStack.Children.Add(PageHeader("校验与导出", "校验规则与游戏内 PackLoader / ContentSnapshot 保持一致：格式、范围、图片、引用与鱼王条件。", installBtn, exportBtn));

        // 状态横幅
        bool ok = result.Ok;
        var banner = new Border
        {
            CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 12, 14, 12), Margin = new Thickness(0, 0, 0, 14),
            Background = Theme.B(ok ? "#0E2E24" : "#33151D"),
            BorderBrush = Theme.B(ok ? "#2F7D5C" : "#7A2D3C"), BorderThickness = new Thickness(1)
        };
        var bannerGrid = new Grid();
        bannerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bannerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var ico = new Border
        {
            Width = 38, Height = 38, CornerRadius = new CornerRadius(11), Margin = new Thickness(0, 0, 12, 0),
            Background = Theme.B(ok ? "#164A37" : "#4A1E28"),
            Child = new TextBlock
            {
                Text = ok ? "\uE73E" : "\uE783", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 16,
                Foreground = Theme.B(ok ? Theme.Ok : Theme.Danger), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            }
        };
        Grid.SetColumn(ico, 0); bannerGrid.Children.Add(ico);
        var bannerText = new StackPanel();
        bannerText.Children.Add(new TextBlock
        {
            Text = ok ? "校验通过，可以导出或安装" : $"发现 {result.Errors.Count} 个错误，请修正后再导出",
            FontSize = 14, FontWeight = FontWeights.Bold, Foreground = Theme.B(ok ? Theme.Ok : "#FF9EAA")
        });
        bannerText.Children.Add(new TextBlock
        {
            Text = $"错误 {result.Errors.Count} 项 · 警告 {result.Warnings.Count} 项 · 内容 {TotalItems()} 项 · API {pack.ApiVersion}",
            Foreground = Theme.B(Theme.Muted), FontSize = 12, Margin = new Thickness(0, 3, 0, 0)
        });
        Grid.SetColumn(bannerText, 1); bannerGrid.Children.Add(bannerText);
        banner.Child = bannerGrid;
        pageStack.Children.Add(banner);

        // 错误/警告列表
        if (result.Errors.Count > 0 || result.Warnings.Count > 0)
        {
            var issueStack = new StackPanel();
            issueStack.Children.Add(new TextBlock { Text = "校验结果", FontSize = 14, FontWeight = FontWeights.Bold, Foreground = Theme.B(Theme.Text), Margin = new Thickness(0, 0, 0, 10) });
            foreach (var issue in result.Errors.Concat(result.Warnings))
            {
                bool warning = issue.Warning || !result.Errors.Contains(issue);
                var row = new Border
                {
                    Background = Theme.B("#0A1F2B"), BorderBrush = Theme.B(warning ? "#4B4023" : "#4A2029"),
                    BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(11, 8, 11, 8),
                    Margin = new Thickness(0, 0, 0, 7)
                };
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var mark = new TextBlock
                {
                    Text = warning ? "\uE7BA" : "\uE783", FontFamily = new FontFamily("Segoe MDL2 Assets"),
                    Foreground = Theme.B(warning ? Theme.Warn : Theme.Danger), FontSize = 12, Margin = new Thickness(0, 3, 0, 0)
                };
                Grid.SetColumn(mark, 0); grid.Children.Add(mark);
                var stack = new StackPanel();
                stack.Children.Add(new TextBlock { Text = issue.Path, Foreground = Theme.B(Theme.Accent), FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"), FontSize = 11.5, TextWrapping = TextWrapping.Wrap });
                var msgLine = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Foreground = Theme.B(Theme.Text), Margin = new Thickness(0, 2, 0, 0) };
                msgLine.Inlines.Add(new System.Windows.Documents.Run(warning ? "警告 · " : "错误 · ") { Foreground = Theme.B(warning ? Theme.Warn : "#FF9EAA") });
                msgLine.Inlines.Add(new System.Windows.Documents.Run(issue.Message));
                if (!string.IsNullOrEmpty(issue.Detail)) msgLine.Inlines.Add(new System.Windows.Documents.Run(" " + issue.Detail) { Foreground = Theme.B(Theme.Muted) });
                stack.Children.Add(msgLine);
                Grid.SetColumn(stack, 1); grid.Children.Add(stack);
                row.Child = grid;
                issueStack.Children.Add(row);
            }
            pageStack.Children.Add(Theme.Card(issueStack, new Thickness(16, 13, 16, 8)));
        }

        // JSON 预览
        string json = J.Stringify(result.Doc, true);
        var previewHead = new DockPanel { Margin = new Thickness(0, 0, 0, 9) };
        var copyBtn = Theme.Button("复制 JSON", "SmallBtn");
        copyBtn.Click += (s, e) =>
        {
            try { Clipboard.SetText(json); MessageBox.Show(this, "已复制 pack.json 到剪贴板。", "复制 JSON", MessageBoxButton.OK, MessageBoxImage.Information); }
            catch (Exception ex) { MessageBox.Show(this, "复制失败：" + ex.Message, "复制 JSON", MessageBoxButton.OK, MessageBoxImage.Warning); }
        };
        DockPanel.SetDock(copyBtn, Dock.Right);
        previewHead.Children.Add(copyBtn);
        previewHead.Children.Add(new TextBlock { Text = "pack.json 预览", FontSize = 14, FontWeight = FontWeights.Bold, Foreground = Theme.B(Theme.Text), VerticalAlignment = VerticalAlignment.Center });
        var previewStack = new StackPanel();
        previewStack.Children.Add(previewHead);
        previewStack.Children.Add(new TextBox
        {
            Text = json, IsReadOnly = true, AcceptsReturn = true, AcceptsTab = true,
            Background = Theme.B("#06151F"), Foreground = Theme.B("#CFE7EE"), BorderBrush = Theme.B(Theme.Line),
            BorderThickness = new Thickness(1), Padding = new Thickness(10), FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"),
            FontSize = 12, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, TextWrapping = TextWrapping.NoWrap,
            Height = 340, VerticalContentAlignment = VerticalAlignment.Top
        });
        pageStack.Children.Add(Theme.Card(previewStack, new Thickness(16, 13, 16, 14)));
    }

    private void DoExport()
    {
        var result = pack.Validate();
        if (!result.Ok)
        {
            ShowValidationErrorsAndGo(result);
            return;
        }
        string id = J.GetStr(result.Doc, "id");
        string version = J.GetStr(result.Doc, "version");
        var dlg = new SaveFileDialog
        {
            Title = "导出数据包 ZIP", Filter = "Fisher 数据包 (*.zip)|*.zip", DefaultExt = ".zip",
            FileName = id + "-" + version + ".zip", AddExtension = true
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            PackIO.WriteZip(dlg.FileName, result.Doc, pack.Assets);
            if (MessageBox.Show(this, "已导出数据包 ZIP：\n" + dlg.FileName + "\n\n解压后把文件夹放入 ModData/Fisher/Packs/ 即可。\n\n是否打开所在文件夹？",
                    "导出成功", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
            {
                try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + dlg.FileName + "\""); } catch { }
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "导出失败：" + ex.Message, "导出数据包", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ShowValidationErrorsAndGo(ValidationResult result)
    {
        currentView = "validation";
        UpdateNavStyles();
        RenderPage();
        pageScroll.ScrollToTop();
        MessageBox.Show(this, $"当前数据包存在 {result.Errors.Count} 个错误，无法导出或安装，请先修正。\n已切换到「校验与导出」页面查看详情。",
            "校验未通过", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void DoInstall()
    {
        var result = pack.Validate();
        if (!result.Ok)
        {
            ShowValidationErrorsAndGo(result);
            return;
        }
        var dlg = new OpenFolderDialog { Title = "选择 ModData/Fisher/Packs 目录（将自动创建 <包ID> 子目录）", Multiselect = false };
        if (!string.IsNullOrEmpty(defaultPacksRoot) && Directory.Exists(defaultPacksRoot))
            dlg.InitialDirectory = defaultPacksRoot;
        else if (!string.IsNullOrEmpty(defaultPacksRoot))
        {
            try { Directory.CreateDirectory(defaultPacksRoot); dlg.InitialDirectory = defaultPacksRoot; } catch { }
        }
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            string id = J.GetStr(result.Doc, "id");
            bool ok = PackIO.InstallToPacks(dlg.FolderName, result.Doc, pack.Assets, existing =>
                MessageBox.Show(this, $"数据包 {existing} 已存在，是否覆盖？", "安装数据包", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes);
            if (!ok) return;
            onInstalled?.Invoke();
            MessageBox.Show(this, $"数据包 {id} 已安装到：\n{Path.Combine(dlg.FolderName, id)}\n\n回到钓鱼日记设置页即可看到该数据包并启用（如已打开设置页，已自动刷新）。",
                "安装成功", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "安装失败：" + ex.Message, "安装数据包", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
