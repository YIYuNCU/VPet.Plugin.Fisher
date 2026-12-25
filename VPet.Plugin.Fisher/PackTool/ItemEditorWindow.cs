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

internal sealed class ItemEditorWindow : Window
{
    private readonly string kind;
    private readonly PackData pack;
    private readonly Dictionary<string, object> draftItem;
    private readonly Dictionary<string, Asset> draftAssets;
    private readonly List<Func<Dictionary<string, object>, string>> collectors = new List<Func<Dictionary<string, object>, string>>();
    private readonly Dictionary<string, TextBox> inputs = new Dictionary<string, TextBox>();
    private readonly Dictionary<string, ComboBox> combos = new Dictionary<string, ComboBox>();
    private readonly Dictionary<string, FrameworkElement> wrappers = new Dictionary<string, FrameworkElement>();
    private readonly StackPanel rootStack = new StackPanel();
    private TextBlock errorText;
    private Border errorBox;
    private List<AnimActionEditor> actionEditors = new List<AnimActionEditor>();

    public Dictionary<string, object> ResultItem { get; private set; }
    public Dictionary<string, Asset> ResultAssets { get; private set; }

    private sealed class AnimFrameRow
    {
        public string Action;
        public Border Root;
        public Image Preview;
        public TextBlock PathText;
        public TextBox Ms, FeetX, FeetY, TipX, TipY;
        public string ImagePath = "";
    }

    private sealed class AnimActionEditor
    {
        public string Key;
        public CheckBox Enabled;
        public StackPanel Body;
        public TextBox Graph;
        public StackPanel FramesPanel;
        public List<AnimFrameRow> Rows = new List<AnimFrameRow>();
    }

    public ItemEditorWindow(Window owner, string kind, Dictionary<string, object> source, PackData pack, bool isNew)
    {
        this.kind = kind;
        this.pack = pack;
        this.draftItem = J.CloneObj(source) ?? new Dictionary<string, object>();
        this.draftAssets = new Dictionary<string, Asset>(pack.Assets, StringComparer.Ordinal);

        Theme.Init(Application.Current);
        Title = (isNew ? "添加" : "编辑") + PackData.KindLabel(kind);
        WindowPlacement.Configure(this, 900, 820, 720, 520);
        Owner = owner;
        Background = Theme.B(Theme.Bg);
        Foreground = Theme.B(Theme.Text);
        FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI");
        ShowInTaskbar = false;

        var dock = new DockPanel { LastChildFill = true };
        var head = new Border
        {
            Background = Theme.B("#0E2A3A"), BorderBrush = Theme.B(Theme.Line), BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(22, 14, 22, 14)
        };
        var headStack = new StackPanel();
        headStack.Children.Add(new TextBlock { Text = Title, FontSize = 17, FontWeight = FontWeights.Bold, Foreground = Theme.B(Theme.Text) });
        headStack.Children.Add(new TextBlock
        {
            Text = $"API {pack.ApiVersion} · 图片会自动复制到数据包 assets/ 并随包导出",
            FontSize = 12, Foreground = Theme.B(Theme.Muted), Margin = new Thickness(0, 3, 0, 0)
        });
        head.Child = headStack;
        DockPanel.SetDock(head, Dock.Top);
        dock.Children.Add(head);

        var foot = new Border
        {
            Background = Theme.B("#0A1F2C"), BorderBrush = Theme.B(Theme.Line), BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(20, 12, 20, 12)
        };
        var footGrid = new Grid();
        footGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var footNote = new TextBlock
        {
            Text = "必填项带 * 标记；不确定的数值可先保留默认。", Foreground = Theme.B(Theme.Faint),
            FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap
        };
        Grid.SetColumn(footNote, 0); footGrid.Children.Add(footNote);
        var cancel = Theme.Button("取消");
        cancel.Margin = new Thickness(0, 0, 8, 0);
        cancel.Click += (s, e) => { DialogResult = false; Close(); };
        Grid.SetColumn(cancel, 1); footGrid.Children.Add(cancel);
        var save = Theme.Button("保存", "PrimaryBtn");
        save.Click += (s, e) => TrySave();
        Grid.SetColumn(save, 2); footGrid.Children.Add(save);
        foot.Child = footGrid;
        DockPanel.SetDock(foot, Dock.Bottom);
        dock.Children.Add(foot);

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        rootStack.Margin = new Thickness(20, 18, 20, 18);
        errorBox = new Border
        {
            Background = Theme.B("#34151D"), BorderBrush = Theme.B("#7A2D3C"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 0, 0, 14),
            Visibility = Visibility.Collapsed
        };
        errorText = new TextBlock { Foreground = Theme.B("#FFD2D8"), FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
        errorBox.Child = errorText;
        rootStack.Children.Add(errorBox);
        scroll.Content = rootStack;
        dock.Children.Add(scroll);
        Content = dock;
    }

    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);
        if (kind == "animations") BuildAnimationEditor();
        else BuildGenericEditor();
    }

    private static object GetNested(Dictionary<string, object> obj, string path)
    {
        if (obj == null) return null;
        object cur = obj;
        foreach (string part in path.Split('.'))
        {
            var dict = cur as Dictionary<string, object>;
            if (dict == null || !dict.TryGetValue(part, out cur)) return null;
        }
        return cur;
    }

    private static void SetPath(Dictionary<string, object> root, string path, object value)
    {
        var parts = path.Split('.');
        var cur = root;
        for (int i = 0; i < parts.Length - 1; i++)
        {
            if (!(cur.TryGetValue(parts[i], out var next) && next is Dictionary<string, object> nd))
            {
                nd = new Dictionary<string, object>();
                cur[parts[i]] = nd;
            }
            cur = nd;
        }
        cur[parts[parts.Length - 1]] = value;
    }

    private static void RemovePath(Dictionary<string, object> root, string path)
    {
        var parts = path.Split('.');
        var cur = root;
        for (int i = 0; i < parts.Length - 1; i++)
        {
            if (!(cur.TryGetValue(parts[i], out var next) && next is Dictionary<string, object> nd)) return;
            cur = nd;
        }
        cur.Remove(parts[parts.Length - 1]);
    }

    private static void Prune(Dictionary<string, object> obj)
    {
        foreach (string key in obj.Keys.ToList())
        {
            if (obj[key] is Dictionary<string, object> d)
            {
                Prune(d);
                if (d.Count == 0 && key != "baitRates" && key != "fishRates")
                    obj.Remove(key);
            }
        }
    }

    private void SetError(IEnumerable<string> lines)
    {
        var list = lines.Where(l => !string.IsNullOrEmpty(l)).ToList();
        if (list.Count == 0) { errorBox.Visibility = Visibility.Collapsed; return; }
        errorText.Text = string.Join("\n", list.Distinct());
        errorBox.Visibility = Visibility.Visible;
    }

    private static bool TryParseNum(string raw, out double value, bool integer)
    {
        value = 0;
        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return false;
        if (double.IsNaN(value) || double.IsInfinity(value)) return false;
        if (integer && Math.Truncate(value) != value) return false;
        return true;
    }

    private FrameworkElement WrapField(FieldSpec spec, FrameworkElement control)
    {
        var wrap = new StackPanel { Margin = new Thickness(0, 0, 12, 13) };
        var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 5) };
        header.Children.Add(new TextBlock { Text = spec.Label, Foreground = Theme.B(Theme.Muted), FontSize = 12, FontWeight = FontWeights.SemiBold });
        if (spec.Required) header.Children.Add(new TextBlock { Text = " *", Foreground = Theme.B(Theme.Danger), FontSize = 12, FontWeight = FontWeights.Bold });
        wrap.Children.Add(header);
        wrap.Children.Add(control);
        if (!string.IsNullOrEmpty(spec.Hint))
            wrap.Children.Add(new TextBlock
            {
                Text = spec.Hint, Foreground = Theme.B(Theme.Faint), FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 0)
            });
        wrappers[spec.Path] = wrap;
        return wrap;
    }

    private FrameworkElement BuildFieldControl(FieldSpec spec)
    {
        object existing = GetNested(draftItem, spec.Path);
        switch (spec.Type)
        {
            case "name":
            {
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.RowDefinitions.Add(new RowDefinition());
                grid.RowDefinitions.Add(new RowDefinition());
                var existingMap = existing as Dictionary<string, object>;
                var boxes = new Dictionary<string, TextBox>();
                string[] keys = { "zh-Hans", "zh-Hant", "en", "ja" };
                string[] labels = { "简体中文（必填）", "繁體中文", "English", "日本語" };
                for (int i = 0; i < keys.Length; i++)
                {
                    var cell = new StackPanel { Margin = new Thickness(0, 0, i % 2 == 0 ? 10 : 0, 8) };
                    cell.Children.Add(new TextBlock { Text = labels[i], Foreground = Theme.B(Theme.Faint), FontSize = 11, Margin = new Thickness(0, 0, 0, 3) });
                    string val = existingMap != null && existingMap.TryGetValue(keys[i], out var v) ? v as string ?? "" : "";
                    var tb = new TextBox { Style = Theme.Get("InputStyle"), Text = val };
                    boxes[keys[i]] = tb;
                    cell.Children.Add(tb);
                    Grid.SetRow(cell, i / 2);
                    Grid.SetColumn(cell, i % 2);
                    grid.Children.Add(cell);
                }
                collectors.Add(item =>
                {
                    var map = new Dictionary<string, object>();
                    foreach (var pair in boxes)
                    {
                        string s = pair.Value.Text.Trim();
                        if (s.Length > 0) map[pair.Key] = s;
                    }
                    SetPath(item, spec.Path, map);
                    return null;
                });
                return grid;
            }
            case "number":
            {
                string val = "";
                if (J.Num(existing) is double d) val = J.FormatNumber(d);
                var tb = new TextBox { Style = Theme.Get("InputStyle"), Text = val };
                inputs[spec.Path] = tb;
                string hint = spec.Min.HasValue || spec.Max.HasValue
                    ? "范围：" + (spec.Min.HasValue ? J.FormatNumber(spec.Min.Value) : "—") + " ～ " + (spec.Max.HasValue ? J.FormatNumber(spec.Max.Value) : "—")
                    : "";
                if (hint.Length > 0) tb.ToolTip = hint;
                collectors.Add(item =>
                {
                    string raw = tb.Text.Trim();
                    if (raw.Length == 0) return null;
                    if (!TryParseNum(raw, out double parsed, spec.Integer))
                        return $"「{spec.Label}」需要有效的" + (spec.Integer ? "整数" : "数字") + "。";
                    SetPath(item, spec.Path, parsed);
                    return null;
                });
                return tb;
            }
            case "select":
            case "bool":
            {
                var cb = new ComboBox { Style = Theme.Get("ComboStyle") };
                if (spec.Type == "bool")
                {
                    cb.Items.Add(new FieldOption { Value = null, Label = "（未设置）" });
                    cb.Items.Add(new FieldOption { Value = "true", Label = "是" });
                    cb.Items.Add(new FieldOption { Value = "false", Label = "否" });
                }
                else
                {
                    if (!spec.Required) cb.Items.Add(new FieldOption { Value = null, Label = "（未设置）" });
                    foreach (var opt in spec.Options ?? new List<FieldOption>()) cb.Items.Add(opt);
                }
                string current = existing is bool b ? (b ? "true" : "false")
                    : existing == null ? null : Convert.ToString(existing, CultureInfo.InvariantCulture);
                int selected = 0;
                for (int i = 0; i < cb.Items.Count; i++)
                {
                    var opt = (FieldOption)cb.Items[i];
                    if ((opt.Value ?? "") == (current ?? "")) { selected = i; break; }
                }
                cb.SelectedIndex = cb.Items.Count > 0 ? selected : -1;
                combos[spec.Path] = cb;
                collectors.Add(item =>
                {
                    var opt = cb.SelectedItem as FieldOption;
                    if (opt == null || opt.Value == null) return null;
                    if (spec.Type == "bool") SetPath(item, spec.Path, opt.Value == "true");
                    else SetPath(item, spec.Path, opt.Value);
                    return null;
                });
                return cb;
            }
            case "sites":
            {
                var stack = new StackPanel();
                var wrap = new WrapPanel();
                var checks = new List<(CheckBox Box, string Value)>();
                var existingSet = new HashSet<string>(StringComparer.Ordinal);
                if (existing is System.Collections.IList el)
                    foreach (var x in el) if (x is string s) existingSet.Add(s);
                var known = new HashSet<string>(StringComparer.Ordinal);
                void AddCheck(string value, string label)
                {
                    known.Add(value);
                    var cb = new CheckBox
                    {
                        Content = label, Style = Theme.Get("CheckStyle"), IsChecked = existingSet.Contains(value),
                        Margin = new Thickness(0, 0, 12, 6), Tag = value
                    };
                    checks.Add((cb, value));
                    wrap.Children.Add(cb);
                }
                foreach (var s in Core.Sites) AddCheck(s.Id, $"{s.Name}（{s.Id}）");
                string pid = (pack.Id ?? "").Trim();
                foreach (var site in pack.Sites)
                {
                    string sid = J.GetStr(site, "id");
                    if (string.IsNullOrEmpty(sid)) continue;
                    AddCheck(pid + ":" + sid, "本包场地 " + pid + ":" + sid);
                }
                stack.Children.Add(wrap);
                var extra = new TextBox
                {
                    Style = Theme.Get("InputStyle"),
                    Text = string.Join(", ", existingSet.Where(v => !known.Contains(v))),
                    Margin = new Thickness(0, 4, 0, 0),
                    ToolTip = "其他场地的完整 ID（可引用其他数据包场地）"
                };
                stack.Children.Add(extra);
                collectors.Add(item =>
                {
                    var set = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var (box, value) in checks) if (box.IsChecked == true) set.Add(value);
                    foreach (string part in extra.Text.Split(new[] { ',', ';', '，', '；' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        string s = part.Trim();
                        if (s.Length > 0) set.Add(s);
                    }
                    SetPath(item, spec.Path, set.OrderBy(v => v, StringComparer.Ordinal).Cast<object>().ToList());
                    return null;
                });
                return stack;
            }
            case "list":
            {
                string initial = "";
                if (existing is System.Collections.IList el)
                    initial = string.Join(", ", el.Cast<object>().Select(x => Convert.ToString(x, CultureInfo.InvariantCulture)));
                var tb = new TextBox { Style = Theme.Get("InputStyle"), Text = initial };
                collectors.Add(item =>
                {
                    var parts = tb.Text.Split(new[] { ',', ';', '，', '；', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                        .Select(s => s.Trim()).Where(s => s.Length > 0).Distinct().Cast<object>().ToList();
                    if (parts.Count > 0) SetPath(item, spec.Path, parts);
                    return null;
                });
                return tb;
            }
            case "pair":
            {
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                string a = "", b = "";
                if (existing is System.Collections.IList el && el.Count >= 2)
                {
                    a = J.Num(el[0]) is double da ? J.FormatNumber(da) : "";
                    b = J.Num(el[1]) is double db ? J.FormatNumber(db) : "";
                }
                var tba = new TextBox { Style = Theme.Get("InputStyle"), Text = a };
                var tbb = new TextBox { Style = Theme.Get("InputStyle"), Text = b };
                var sep = new TextBlock { Text = "～", Margin = new Thickness(8, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = Theme.B(Theme.Faint) };
                Grid.SetColumn(tba, 0); Grid.SetColumn(sep, 1); Grid.SetColumn(tbb, 2);
                grid.Children.Add(tba); grid.Children.Add(sep); grid.Children.Add(tbb);
                collectors.Add(item =>
                {
                    string ra = tba.Text.Trim(), rb = tbb.Text.Trim();
                    if (ra.Length == 0 && rb.Length == 0) return null;
                    if (ra.Length == 0 || rb.Length == 0) return $"「{spec.Label}」需要同时填写两个数值。";
                    if (!TryParseNum(ra, out double va, spec.Integer) || !TryParseNum(rb, out double vb, spec.Integer))
                        return $"「{spec.Label}」需要有效的" + (spec.Integer ? "整数" : "数字") + "。";
                    SetPath(item, spec.Path, new List<object> { va, vb });
                    return null;
                });
                return grid;
            }
            case "rates":
            {
                var dict = existing as Dictionary<string, object>;
                var lines = new List<string>();
                if (dict != null)
                    foreach (var pair in dict)
                        lines.Add(pair.Key + "=" + (J.Num(pair.Value) is double dv ? J.FormatNumber(dv) : Convert.ToString(pair.Value, CultureInfo.InvariantCulture)));
                var tb = new TextBox
                {
                    Style = Theme.Get("InputStyle"), Text = string.Join("\n", lines), AcceptsReturn = true,
                    TextWrapping = TextWrapping.Wrap, MinHeight = 110, VerticalContentAlignment = VerticalAlignment.Top,
                    FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"), FontSize = 12.5, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
                };
                collectors.Add(item =>
                {
                    var outDict = new Dictionary<string, object>();
                    var rawLines = tb.Text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
                    for (int i = 0; i < rawLines.Length; i++)
                    {
                        string raw = rawLines[i].Trim();
                        if (raw.Length == 0 || raw.StartsWith("#")) continue;
                        int eq = raw.IndexOf('=');
                        if (eq <= 0) return $"「{spec.Label}」第 {i + 1} 行缺少 =，请按「对象 ID=倍率」填写。";
                        string key = raw.Substring(0, eq).Trim();
                        string valText = raw.Substring(eq + 1).Trim();
                        if (key.Length == 0 || !TryParseNum(valText, out double val, false))
                            return $"「{spec.Label}」第 {i + 1} 行格式无效：{raw}";
                        outDict[key] = val;
                    }
                    SetPath(item, spec.Path, outDict);
                    return null;
                });
                return tb;
            }
            case "image":
                return BuildImageField(spec, existing as string ?? "");
            default:
            {
                var tb = new TextBox
                {
                    Style = Theme.Get("InputStyle"), Text = existing as string ?? "",
                    TextWrapping = TextWrapping.NoWrap,
                    VerticalContentAlignment = VerticalAlignment.Center
                };
                if (spec.Path == "id" || spec.Path == "petId") inputs[spec.Path] = tb;
                collectors.Add(item =>
                {
                    string s = tb.Text.Trim();
                    if (s.Length > 0) SetPath(item, spec.Path, s);
                    return null;
                });
                return tb;
            }
        }
    }

    private FrameworkElement BuildImageField(FieldSpec spec, string initialPath)
    {
        string currentPath = initialPath;
        var panel = new Grid();
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var previewBorder = new Border
        {
            Width = 96, Height = 96, CornerRadius = new CornerRadius(12), BorderBrush = Theme.B(Theme.Line),
            BorderThickness = new Thickness(1), Background = Theme.B("#0A202D"), Margin = new Thickness(0, 0, 14, 0)
        };
        var preview = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(5) };
        previewBorder.Child = preview;
        Grid.SetColumn(previewBorder, 0); panel.Children.Add(previewBorder);

        var meta = new StackPanel();
        var pathText = new TextBlock
        {
            Text = string.IsNullOrEmpty(currentPath) ? "未选择图片" : currentPath,
            Foreground = string.IsNullOrEmpty(currentPath) ? Theme.B(Theme.Faint) : Theme.B(Theme.Accent),
            FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"), FontSize = 11.5, TextWrapping = TextWrapping.Wrap
        };
        void RefreshPreview()
        {
            if (!string.IsNullOrEmpty(currentPath) && draftAssets.TryGetValue(currentPath, out var asset) && asset.Image != null)
                preview.Source = asset.Image;
            else
                preview.Source = null;
            pathText.Text = string.IsNullOrEmpty(currentPath) ? "未选择图片" : currentPath;
            pathText.Foreground = string.IsNullOrEmpty(currentPath) ? Theme.B(Theme.Faint) : Theme.B(Theme.Accent);
        }
        RefreshPreview();
        meta.Children.Add(pathText);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        var pick = Theme.Button("选择 PNG 图片…", "SmallBtn");
        var clear = Theme.Button("清除", "SmallBtn");
        clear.Margin = new Thickness(7, 0, 0, 0);
        buttons.Children.Add(pick);
        buttons.Children.Add(clear);
        meta.Children.Add(buttons);
        meta.Children.Add(new TextBlock
        {
            Text = "建议使用透明底像素图；单张不超过 2048×2048。",
            Foreground = Theme.B(Theme.Faint), FontSize = 11.5, Margin = new Thickness(0, 7, 0, 0), TextWrapping = TextWrapping.Wrap
        });
        Grid.SetColumn(meta, 1); panel.Children.Add(meta);

        pick.Click += (s, e) =>
        {
            var dlg = new OpenFileDialog { Filter = "PNG 图片 (*.png)|*.png", Title = "选择 PNG 图片", CheckFileExists = true };
            if (dlg.ShowDialog(this) != true) return;
            byte[] bytes;
            try { bytes = File.ReadAllBytes(dlg.FileName); }
            catch (Exception ex)
            {
                MessageBox.Show(this, "无法读取图片：" + ex.Message, "图片无效", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!Core.TryPng(bytes, out _, out _))
            {
                MessageBox.Show(this, "请选择完整的 PNG 图片，且尺寸不超过 2048×2048。", "图片无效", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            string path = currentPath;
            if (string.IsNullOrEmpty(path))
            {
                string idText = inputs.TryGetValue("id", out var idBox) ? idBox.Text.Trim() : "";
                string baseName = Core.SanitizePart(idText);
                if (baseName.Length == 0) baseName = "image";
                string candidate = "assets/" + spec.Folder + "/" + baseName + ".png";
                int n = 2;
                while (draftAssets.ContainsKey(candidate) && candidate != currentPath)
                    candidate = "assets/" + spec.Folder + "/" + baseName + "_" + (n++) + ".png";
                path = candidate;
            }
            draftAssets[path] = new Asset(path, bytes);
            currentPath = path;
            RefreshPreview();
        };
        clear.Click += (s, e) => { currentPath = null; RefreshPreview(); };
        collectors.Add(item =>
        {
            if (!string.IsNullOrEmpty(currentPath)) SetPath(item, spec.Path, currentPath);
            return null;
        });
        return panel;
    }

    private static bool AddFieldToGrid(Grid grid, FrameworkElement child, bool full, ref int row, ref int col)
    {
        if (full)
        {
            if (col != 0) { row++; col = 0; }
            Grid.SetRow(child, row); Grid.SetColumn(child, 0); Grid.SetColumnSpan(child, 2);
            grid.Children.Add(child);
            row++; col = 0;
            return true;
        }
        Grid.SetRow(child, row); Grid.SetColumn(child, col); Grid.SetColumnSpan(child, 1);
        grid.Children.Add(child);
        if (col == 0) col = 1;
        else { col = 0; row++; }
        return false;
    }

    private void AddGroup(string groupName, List<FieldSpec> specs)
    {
        var border = new Border
        {
            Background = Theme.B("#0A1E2B"), BorderBrush = Theme.B(Theme.LineSoft), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14), Padding = new Thickness(15, 12, 15, 8), Margin = new Thickness(0, 0, 0, 14)
        };
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = groupName, Foreground = Theme.B(Theme.Gold), FontWeight = FontWeights.Bold,
            FontSize = 12.5, Margin = new Thickness(0, 0, 0, 12)
        });
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        int row = 0, col = 0;
        foreach (var spec in specs)
        {
            var control = BuildFieldControl(spec);
            var wrap = WrapField(spec, control);
            AddFieldToGrid(grid, wrap, spec.Full, ref row, ref col);
        }
        int rowCount = row + (col > 0 ? 1 : 0);
        for (int r = 0; r < rowCount; r++)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        stack.Children.Add(grid);
        border.Child = stack;
        rootStack.Children.Add(border);
    }

    private void BuildGenericEditor()
    {
        var specs = FieldCatalog.For(kind, pack);
        foreach (var group in specs.GroupBy(s => s.Group))
            AddGroup(group.Key, group.ToList());
        if (kind == "orders")
        {
            Action update = () =>
            {
                var kindCombo = combos.TryGetValue("kind", out var kc) ? kc : null;
                string k = (kindCombo?.SelectedItem as FieldOption)?.Value;
                bool hasSpecies = wrappers.TryGetValue("speciesId", out var speciesWrap);
                bool hasMinRank = wrappers.TryGetValue("minRank", out var minRankWrap);
                if (!hasSpecies || !hasMinRank) return;
                speciesWrap.Visibility = k == "species" ? Visibility.Visible : Visibility.Collapsed;
                minRankWrap.Visibility = k == "quality" ? Visibility.Visible : Visibility.Collapsed;
            };
            if (combos.TryGetValue("kind", out var combo)) combo.SelectionChanged += (s, e) => update();
            update();
        }
    }

    private void BuildAnimationEditor()
    {
        AddGroup("动画基础", new List<FieldSpec>
        {
            new FieldSpec { Path = "id", Label = "动作 ID", Group = "动画基础", Required = true, Hint = "小写字母开头，≤48 字符；例如 river_fishing" },
            new FieldSpec { Path = "petId", Label = "角色 petId", Group = "动画基础", Required = true, Hint = "匹配宿主角色 ID；内置角色为 vup" }
        });

        var border = new Border
        {
            Background = Theme.B("#0A1E2B"), BorderBrush = Theme.B(Theme.LineSoft), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14), Padding = new Thickness(15, 12, 15, 14), Margin = new Thickness(0, 0, 0, 14)
        };
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = "动作片段", Foreground = Theme.B(Theme.Gold), FontWeight = FontWeights.Bold, FontSize = 12.5
        });
        stack.Children.Add(new TextBlock
        {
            Text = "至少需要 wait（等待）。勾选动作后添加帧；每帧需要一张 PNG 图片、帧时长和 normalized feet / tip 锚点。",
            Foreground = Theme.B(Theme.Faint), FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 10)
        });

        var existingActions = GetNested(draftItem, "actions") as Dictionary<string, object> ?? new Dictionary<string, object>();
        for (int ai = 0; ai < Core.ActionKeys.Length; ai++)
        {
            string action = Core.ActionKeys[ai];
            string label = Core.ActionLabels[ai];
            Dictionary<string, object> existingClip = null;
            existingActions.TryGetValue(action, out var rawClip);
            existingClip = rawClip as Dictionary<string, object>;
            bool enabled = action == "wait" || existingClip != null;

            var card = new Border
            {
                Background = Theme.B("#0C2433"), BorderBrush = Theme.B(Theme.LineSoft), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(11), Margin = new Thickness(0, 0, 0, 8)
            };
            var cardStack = new StackPanel();
            var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 8, 10, 8) };
            var check = new CheckBox
            {
                Content = action + " · " + label, Style = Theme.Get("CheckStyle"), IsChecked = enabled,
                IsEnabled = action != "wait", FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center
            };
            head.Children.Add(check);
            if (action == "wait")
                head.Children.Add(new TextBlock { Text = "（必需）", Foreground = Theme.B(Theme.Gold), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) });
            cardStack.Children.Add(head);

            var body = new StackPanel { Margin = new Thickness(12, 0, 12, 12), Visibility = enabled ? Visibility.Visible : Visibility.Collapsed };
            body.Children.Add(new TextBlock { Text = "desktopGraph（可选，宿主桌面动作名）", Foreground = Theme.B(Theme.Muted), FontSize = 11.5, Margin = new Thickness(0, 0, 0, 3) });
            var graph = new TextBox
            {
                Style = Theme.Get("InputStyle"),
                Text = existingClip != null ? J.GetStr(existingClip, "desktopGraph") : ""
            };
            body.Children.Add(graph);
            var framesPanel = new StackPanel { Margin = new Thickness(0, 10, 0, 6) };
            body.Children.Add(framesPanel);
            var addBtn = Theme.Button("＋ 添加帧", "SmallBtn");
            body.Children.Add(addBtn);
            cardStack.Children.Add(body);
            card.Child = cardStack;
            stack.Children.Add(card);

            var editor = new AnimActionEditor
            {
                Key = action, Enabled = check, Body = body, Graph = graph, FramesPanel = framesPanel
            };
            actionEditors.Add(editor);
            if (existingClip != null && existingClip.TryGetValue("frames", out var framesRaw) && framesRaw is System.Collections.IList framesList)
            {
                foreach (var f in framesList)
                    if (f is Dictionary<string, object> fd) AddAnimFrameRow(editor, fd);
            }
            check.Checked += (s, e) =>
            {
                body.Visibility = Visibility.Visible;
                if (editor.Rows.Count == 0) AddAnimFrameRow(editor, null);
            };
            check.Unchecked += (s, e) => body.Visibility = Visibility.Collapsed;
            addBtn.Click += (s, e) => AddAnimFrameRow(editor, null);
            if (action == "wait" && editor.Rows.Count == 0 && enabled) AddAnimFrameRow(editor, null);
        }
        border.Child = stack;
        rootStack.Children.Add(border);

        collectors.Add(item =>
        {
            var actions = new Dictionary<string, object>();
            foreach (var ae in actionEditors)
            {
                if (ae.Enabled.IsChecked != true) continue;
                string label = ae.Key;
                var frames = new List<object>();
                int frameIndex = 0;
                foreach (var row in ae.Rows)
                {
                    frameIndex++;
                    if (string.IsNullOrEmpty(row.ImagePath))
                        return $"动作 {label} 第 {frameIndex} 帧尚未选择图片。";
                    string where = $"动作 {label} 第 {frameIndex} 帧";
                    if (!TryParseNum(row.Ms.Text.Trim(), out double ms, true)) return where + "的帧时长需要有效整数。";
                    if (!TryParseNum(row.FeetX.Text.Trim(), out double fx, false) || !TryParseNum(row.FeetY.Text.Trim(), out double fy, false))
                        return where + "的 feet 坐标需要有效数字。";
                    if (!TryParseNum(row.TipX.Text.Trim(), out double tx, false) || !TryParseNum(row.TipY.Text.Trim(), out double ty, false))
                        return where + "的 tip 坐标需要有效数字。";
                    frames.Add(new Dictionary<string, object>
                    {
                        ["image"] = row.ImagePath, ["ms"] = ms,
                        ["feet"] = new List<object> { fx, fy }, ["tip"] = new List<object> { tx, ty }
                    });
                }
                if (frames.Count == 0) return $"动作 {label} 至少需要一帧。";
                var clip = new Dictionary<string, object> { ["frames"] = frames };
                string g = ae.Graph.Text.Trim();
                if (g.Length > 0) clip["desktopGraph"] = g;
                actions[ae.Key] = clip;
            }
            SetPath(item, "actions", actions);
            return null;
        });
    }

    private AnimFrameRow AddAnimFrameRow(AnimActionEditor editor, Dictionary<string, object> frame)
    {
        string action = editor.Key;
        var row = new AnimFrameRow { Action = action };
        var border = new Border
        {
            Background = Theme.B("#0A202D"), BorderBrush = Theme.B(Theme.LineSoft), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10), Padding = new Thickness(10), Margin = new Thickness(0, 0, 0, 8)
        };
        var outer = new StackPanel();

        var top = new StackPanel { Orientation = Orientation.Horizontal };
        var previewBorder = new Border
        {
            Width = 74, Height = 74, CornerRadius = new CornerRadius(9), BorderBrush = Theme.B(Theme.Line),
            BorderThickness = new Thickness(1), Background = Theme.B("#071822"), Margin = new Thickness(0, 0, 12, 0)
        };
        var preview = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(4) };
        previewBorder.Child = preview;
        top.Children.Add(previewBorder);

        var fields = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        TextBox MakeBox(string label, string value, double width)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 0, 8, 5), Width = width };
            sp.Children.Add(new TextBlock { Text = label, Foreground = Theme.B(Theme.Faint), FontSize = 11, Margin = new Thickness(0, 0, 0, 2) });
            var tb = new TextBox { Style = Theme.Get("InputStyle"), Text = value, MinHeight = 32, Padding = new Thickness(7, 5, 7, 5) };
            sp.Children.Add(tb);
            fields.Children.Add(sp);
            return tb;
        }
        string msVal = frame != null && J.Num(J.Get(frame, "ms")) is double ms0 ? J.FormatNumber(ms0) : "500";
        string fxVal = "0.25", fyVal = "0.88", txVal = "0.92", tyVal = "0.29";
        if (frame != null)
        {
            if (J.Get(frame, "feet") is System.Collections.IList feet && feet.Count >= 2 && J.Num(feet[0]) is double a && J.Num(feet[1]) is double b)
            { fxVal = J.FormatNumber(a); fyVal = J.FormatNumber(b); }
            if (J.Get(frame, "tip") is System.Collections.IList tip && tip.Count >= 2 && J.Num(tip[0]) is double c && J.Num(tip[1]) is double d)
            { txVal = J.FormatNumber(c); tyVal = J.FormatNumber(d); }
        }
        row.Ms = MakeBox("时长 ms", msVal, 86);
        row.FeetX = MakeBox("feet X", fxVal, 72);
        row.FeetY = MakeBox("feet Y", fyVal, 72);
        row.TipX = MakeBox("tip X", txVal, 72);
        row.TipY = MakeBox("tip Y", tyVal, 72);
        top.Children.Add(fields);
        outer.Children.Add(top);

        var bottom = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 7, 0, 0) };
        var pick = Theme.Button("选择图片…", "SmallBtn");
        var pathText = new TextBlock
        {
            Foreground = Theme.B(Theme.Faint), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 8, 0), MaxWidth = 320, TextTrimming = TextTrimming.CharacterEllipsis
        };
        var del = Theme.Button("删除", "SmallBtn");
        del.Margin = new Thickness(8, 0, 0, 0);
        bottom.Children.Add(pick);
        bottom.Children.Add(pathText);
        bottom.Children.Add(del);
        outer.Children.Add(bottom);
        border.Child = outer;

        row.Root = border;
        row.Preview = preview;
        row.PathText = pathText;
        row.ImagePath = frame != null ? J.GetStr(frame, "image") : "";
        void Refresh()
        {
            pathText.Text = string.IsNullOrEmpty(row.ImagePath) ? "尚未选择图片" : row.ImagePath;
            if (!string.IsNullOrEmpty(row.ImagePath) && draftAssets.TryGetValue(row.ImagePath, out var asset) && asset.Image != null)
                preview.Source = asset.Image;
            else
                preview.Source = null;
        }
        Refresh();
        pick.Click += (s, e) =>
        {
            var dlg = new OpenFileDialog { Filter = "PNG 图片 (*.png)|*.png", Title = "选择 PNG 图片", CheckFileExists = true };
            if (dlg.ShowDialog(this) != true) return;
            byte[] bytes;
            try { bytes = File.ReadAllBytes(dlg.FileName); }
            catch (Exception ex)
            {
                MessageBox.Show(this, "无法读取图片：" + ex.Message, "图片无效", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!Core.TryPng(bytes, out _, out _))
            {
                MessageBox.Show(this, "请选择完整的 PNG 图片，且尺寸不超过 2048×2048。", "图片无效", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            string path = row.ImagePath;
            if (string.IsNullOrEmpty(path))
            {
                string idText = inputs.TryGetValue("id", out var idBox) ? idBox.Text.Trim() : "";
                string animPart = Core.SanitizePart(idText);
                if (animPart.Length == 0) animPart = "animation";
                string candidate = "assets/pet/" + animPart + "_" + action + "_" + (draftAssets.Count + 1) + ".png";
                int n = draftAssets.Count + 2;
                while (draftAssets.ContainsKey(candidate))
                    candidate = "assets/pet/" + animPart + "_" + action + "_" + (n++) + ".png";
                path = candidate;
            }
            draftAssets[path] = new Asset(path, bytes);
            row.ImagePath = path;
            Refresh();
        };
        del.Click += (s, e) =>
        {
            editor.Rows.Remove(row);
            editor.FramesPanel.Children.Remove(border);
        };

        editor.Rows.Add(row);
        editor.FramesPanel.Children.Add(border);
        return row;
    }

    private void TrySave()
    {
        var item = new Dictionary<string, object>();
        var errors = new List<string>();
        foreach (var collect in collectors)
        {
            try
            {
                string err = collect(item);
                if (!string.IsNullOrEmpty(err)) errors.Add(err);
            }
            catch (Exception ex)
            {
                errors.Add("读取表单失败：" + ex.Message);
            }
        }
        // 清理空的可选子对象，但保留 rates 对象
        Prune(item);
        if (kind == "orders")
        {
            string orderKind = J.GetStr(item, "kind");
            if (orderKind != "species") RemovePath(item, "speciesId");
            if (orderKind != "quality") RemovePath(item, "minRank");
        }
        if (kind == "fish" && item.TryGetValue("grams", out var gramsRaw) && gramsRaw is System.Collections.IList grams && grams.Count == 2
            && J.Num(grams[0]) is double gmin && J.Num(grams[1]) is double gmax && gmin > gmax)
            errors.Add("克重范围的最小值不能大于最大值。");
        if (errors.Count == 0)
        {
            foreach (var issue in SchemaValidator.ValidateItem(kind, item, pack.ApiVersion))
            {
                string line = issue.Path + "：" + issue.Message + (string.IsNullOrEmpty(issue.Detail) ? "" : "（" + issue.Detail + "）");
                errors.Add(line);
            }
        }
        if (errors.Count > 0)
        {
            SetError(errors);
            MessageBox.Show(this, "请先修正以下问题：\n\n" + string.Join("\n", errors.Take(8)), "无法保存", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        ResultItem = item;
        ResultAssets = draftAssets;
        DialogResult = true;
        Close();
    }
}
