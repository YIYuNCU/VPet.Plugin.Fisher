using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using VPet.Plugin.Fisher.PackTool;

internal static class Program
{
    private static int checks;

    private static void Check(bool ok, string message)
    {
        checks++;
        if (!ok) throw new Exception("FAILED: " + message);
    }

    private static Dictionary<string, object> Dict(params object[] pairs)
    {
        var d = new Dictionary<string, object>();
        for (int i = 0; i < pairs.Length; i += 2) d[(string)pairs[i]] = pairs[i + 1];
        return d;
    }

    private static Dictionary<string, object> NameObj(string zh) =>
        new Dictionary<string, object> { ["zh-Hans"] = zh };

    private static PackData BasePack(byte[] png)
    {
        var pack = new PackData { ApiVersion = "1.2", Id = "test.fish", Version = "1.2.3" };
        pack.Name["zh-Hans"] = "测试渔包";
        pack.Name["en"] = "Test Pack";
        pack.Assets["assets/fish/a.png"] = new Asset("assets/fish/a.png", png);
        pack.Fish.Add(Dict(
            "id", "a_fish", "name", NameObj("测试鱼"), "image", "assets/fish/a.png",
            "sites", new List<object> { "lake" }, "rank", "common", "weight", 1.0,
            "grams", new List<object> { 100.0, 1000.0 }, "energy", 100.0, "reactionSeconds", 1.5,
            "bandFactor", 1.0, "pullSpeed", 8.0, "baseWaitSeconds", 10.0,
            "baitRates", new Dictionary<string, object> { ["core:worm"] = 1.0 }));
        return pack;
    }

    [STAThread]
    private static int Main()
    {
        string pngPath = Path.Combine(AppContext.BaseDirectory, "sample.png");
        byte[] png = File.ReadAllBytes(pngPath);
        Check(Core.TryPng(png, out int w, out int h) && w > 0 && h > 0, "sample PNG should be valid");
        Check(!Core.TryPng(new byte[] { 1, 2, 3 }, out _, out _), "truncated PNG should be invalid");

        var pack = BasePack(png);
        var valid = pack.Validate();
        Check(valid.Ok, "base pack valid: " + string.Join("; ", valid.Errors.Select(e => e.Path + " " + e.Message + " " + e.Detail)));

        // Schema range / enum
        var badRank = BasePack(png);
        badRank.Fish[0]["rank"] = "mythic";
        var badRankResult = badRank.Validate();
        Check(badRankResult.Errors.Any(e => e.Path == "$.fish[0].rank"), "invalid rank should fail schema");

        var badId = BasePack(png);
        badId.Id = "Core.Bad";
        Check(badId.Validate().Errors.Any(e => e.Path == "$.id"), "invalid pack id should fail");

        // Image missing / invalid
        var missingImg = BasePack(png);
        missingImg.Assets.Clear();
        Check(missingImg.Validate().Errors.Any(e => e.Path == "$.fish[0].image" && e.Message.Contains("图片不存在")), "missing image should fail semantics");

        // Pull upper-bound check
        var fast = BasePack(png);
        fast.Fish[0]["sites"] = new List<object> { "coast" };
        fast.Fish[0]["pullSpeed"] = 18.0;
        fast.Fish[0]["amplitude"] = 1.0;
        fast.Fish[0]["weightDifficulty"] = new Dictionary<string, object> { ["min"] = 1.0, ["max"] = 1.2 };
        Check(fast.Validate().Errors.Any(e => e.Path == "$.fish[0].pullSpeed" && e.Message.Contains("32")), "pull >= 32 should fail");

        // Unknown bait reference
        var badRef = BasePack(png);
        ((Dictionary<string, object>)badRef.Fish[0]["baitRates"])["test.fish:missing"] = 1.0;
        Check(badRef.Validate().Errors.Any(e => e.Path.StartsWith("$.fish[0].baitRates.test.fish:missing")), "unknown local bait ref should fail");

        // Duplicate id
        var dup = BasePack(png);
        dup.Rods.Add(Dict("id", "a_fish", "name", NameObj("竿"), "icon", "assets/fish/a.png", "yellowRight", 15.0));
        Check(dup.Validate().Errors.Any(e => e.Message.Contains("ID 重复")), "duplicate id should fail");

        // King / boss / order rules
        var kingPack = BasePack(png);
        kingPack.Fish.Add(Dict(
            "id", "king_fish", "name", NameObj("鱼王"), "image", "assets/fish/a.png",
            "sites", new List<object> { "test.fish:pond" }, "rank", "king", "behavior", "king",
            "weight", 1.0, "grams", new List<object> { 1000.0, 5000.0 }, "energy", 300.0,
            "reactionSeconds", 1.0, "bandFactor", 1.0, "pullSpeed", 10.0, "baseWaitSeconds", 15.0,
            "baitRates", new Dictionary<string, object> { ["core:worm"] = 1.0 }));
        kingPack.Sites.Add(Dict(
            "id", "pond", "name", NameObj("池塘"), "image", "assets/fish/a.png",
            "leftYellow", 14.0, "pullFactor", 1.0,
            "boss", Dict("fishId", "test.fish:king_fish", "time", "dawn_dusk")));
        var kingResult = kingPack.Validate();
        Check(kingResult.Ok, "king pack valid: " + string.Join("; ", kingResult.Errors.Select(e => e.Path + " " + e.Message + " " + e.Detail)));

        var badBoss = BasePack(png);
        badBoss.Sites.Add(Dict("id", "pond", "name", NameObj("池塘"), "image", "assets/fish/a.png",
            "leftYellow", 14.0, "pullFactor", 1.0, "boss", Dict("fishId", "test.fish:a_fish")));
        Check(badBoss.Validate().Errors.Any(e => e.Path == "$.sites[0].boss.fishId"), "boss must reference king fish on same site");

        var orders = new List<Dictionary<string, object>>
        {
            Dict("id", "o1", "requirement", NameObj("提交 1 条鲫鱼"), "kind", "species", "speciesId", "core:01",
                "siteId", "lake", "count", 1.0, "rewardCoins", 30.0, "rewardXp", 10.0),
            Dict("id", "o2", "requirement", NameObj("湖畔任意渔获"), "kind", "site", "siteId", "lake",
                "count", 2.0, "rewardCoins", 20.0, "rewardXp", 5.0, "weight", 1.0),
            Dict("id", "o3", "requirement", NameObj("稀有以上"), "kind", "quality", "minRank", 3.0, "siteId", "lake",
                "count", 1.0, "rewardCoins", 40.0, "rewardXp", 15.0)
        };
        var orderPack = BasePack(png);
        orderPack.Orders.AddRange(orders);
        Check(orderPack.Validate().Ok, "order pack valid: " + string.Join("; ", orderPack.Validate().Errors.Select(e => e.Path + " " + e.Message)));

        var badOrder = BasePack(png);
        badOrder.Orders.Add(Dict("id", "o_bad", "requirement", NameObj("纯渔币"), "kind", "site", "siteId", "lake",
            "count", 1.0, "rewardCoins", 10.0, "rewardXp", 0.0));
        Check(badOrder.Validate().Errors.Any(e => e.Path == "$.orders[0].rewardXp"), "order needs xp or bait uses");

        var badOrder2 = BasePack(png);
        badOrder2.Orders.Add(Dict("id", "o_bad2", "requirement", NameObj("鱼王委托"), "kind", "species", "speciesId", "core:09",
            "siteId", "lake", "count", 1.0, "rewardCoins", 10.0, "rewardXp", 5.0));
        Check(badOrder2.Validate().Errors.Any(e => e.Path == "$.orders[0].speciesId"), "order cannot target king fish");

        // API 1.1 rejects orders
        var legacyOrder = BasePack(png);
        legacyOrder.ApiVersion = "1.1";
        legacyOrder.Orders.Add(orders[1]);
        Check(legacyOrder.Validate().Errors.Any(e => e.Path == "$.orders"), "API 1.1 schema must reject orders");

        // Animation template + validation
        var animPack = BasePack(png);
        animPack.Assets["assets/pet/a_fish_wait_1.png"] = new Asset("assets/pet/a_fish_wait_1.png", png);
        animPack.Animations.Add(Dict("id", "anim1", "petId", "vup", "actions", Dict(
            "wait", Dict("desktopGraph", "ExampleRiver_Wait", "frames", new List<object>
            {
                Dict("image", "assets/pet/a_fish_wait_1.png", "ms", 500.0,
                    "feet", new List<object> { 0.25, 0.88 }, "tip", new List<object> { 0.92, 0.29 })
            }))));
        var animResult = animPack.Validate();
        Check(animResult.Ok && animResult.Warnings.Any(w => w.Path.Contains("desktopGraph")), "animation pack valid with desktopGraph warning");

        // Rates parsing
        var parsedRates = ParseRatesForTest("core:worm=1\n# comment\n\ncore:bread=0");
        Check((double)parsedRates["core:worm"] == 1.0 && (double)parsedRates["core:bread"] == 0.0, "rates parse");

        // ZIP roundtrip
        string tmp = Path.Combine(Path.GetTempPath(), "fisher-packtool-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            string zip = Path.Combine(tmp, "out.zip");
            PackIO.WriteZip(zip, valid.Doc, pack.Assets);
            using (var archive = ZipFile.OpenRead(zip))
                Check(archive.Entries.Any(e => e.FullName == "test.fish/pack.json") &&
                      archive.Entries.Any(e => e.FullName == "test.fish/assets/fish/a.png"), "zip layout");
            var (doc, assets) = PackIO.ReadZip(zip);
            Check(J.GetStr(doc, "id") == "test.fish" && assets.ContainsKey("assets/fish/a.png"), "zip roundtrip");
            Check(PackData.FromDoc(doc, assets).Validate().Ok, "roundtrip validates");

            // Install
            string packsRoot = Path.Combine(tmp, "Packs");
            Check(PackIO.InstallToPacks(packsRoot, valid.Doc, pack.Assets, _ => true), "install pack");
            Check(File.Exists(Path.Combine(packsRoot, "test.fish", "pack.json")), "installed pack.json");
            Check(File.Exists(Path.Combine(packsRoot, "test.fish", "assets", "fish", "a.png")), "installed asset");
            Check(!Directory.GetDirectories(tmp, ".fisher-pack-*").Any(), "staging cleaned");

            // Import folder
            var (fDoc, fAssets) = PackIO.ReadFolder(Path.Combine(packsRoot, "test.fish", "pack.json"));
            Check(J.GetStr(fDoc, "id") == "test.fish" && fAssets.Count == 1, "folder import");

            // Zip path traversal entry should be rejected
            string evil = Path.Combine(tmp, "evil.zip");
            using (var fs = File.Create(evil))
            using (var archive = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                var e = archive.CreateEntry("test.fish/pack.json");
                using (var sw = new StreamWriter(e.Open())) sw.Write("{}");
                var e2 = archive.CreateEntry("test.fish/assets/../../evil.png");
                using (var sw = new StreamWriter(e2.Open())) sw.Write("x");
            }
            bool rejected = false;
            try { PackIO.ReadZip(evil); } catch (InvalidDataException) { rejected = true; }
            Check(rejected, "zip traversal rejected");
        }
        finally
        {
            try { Directory.Delete(tmp, true); } catch { }
        }

        // UI smoke test on STA thread (already STA)
        try
        {
            var app = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Theme.Init(app);
            var work = SystemParameters.WorkArea;
            var window = new PackToolWindow(null, null) { ShowInTaskbar = false };
            Check(window.Left >= work.Left - 0.5 && window.Top >= work.Top - 0.5 &&
                  window.Left + window.Width <= work.Right + 0.5 && window.Top + window.Height <= work.Bottom + 0.5,
                $"main window fits work area: {window.Left},{window.Top} {window.Width}x{window.Height} / {work}");
            window.WindowStartupLocation = WindowStartupLocation.Manual; window.Left = -20000; window.Top = 0;
            window.Show();
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
            var firstCombo = Descendants<ComboBox>(window).FirstOrDefault();
            Check(firstCombo != null, "basic page has API combo");
            var comboTexts = Descendants<TextBlock>(firstCombo).Select(t => t.Text).Where(t => !string.IsNullOrEmpty(t)).ToList();
            Check(comboTexts.Any(t => t.Contains("1.2")), "API combo displays selected text, got: " + string.Join("|", comboTexts));
            firstCombo.IsDropDownOpen = true;
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
            var item0 = firstCombo.ItemContainerGenerator.ContainerFromIndex(0) as ComboBoxItem;
            Check(item0 != null, "API combo popup item generated");
            item0.ApplyTemplate();
            item0.UpdateLayout();
            var itemTexts = Descendants<TextBlock>(item0).Select(t => t.Text).Where(t => !string.IsNullOrEmpty(t)).ToList();
            Check(itemTexts.Any(t => t.Contains("1.2")), "combo item text rendered, got: " + string.Join("|", itemTexts));
            firstCombo.IsDropDownOpen = false;
            window.UpdateLayout();
            // 通过反射切换到每个页面与校验页，覆盖列表页与导出页的构建
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            window.GetType().GetField("pack", flags).SetValue(window, pack);
            var viewField = window.GetType().GetField("currentView", flags);
            var renderAll = window.GetType().GetMethod("RenderAll", flags);
            foreach (string view in new[] { "basic", "fish", "rods", "baits", "sites", "orders", "animations", "validation" })
            {
                viewField.SetValue(window, view);
                renderAll.Invoke(window, null);
                window.UpdateLayout();
            }
            Console.WriteLine("PASS UI pages smoke");
            foreach (string kind in new[] { "fish", "rods", "baits", "sites", "orders", "animations" })
            {
                var template = PackData.NewTemplate(kind);
                var editor = new ItemEditorWindow(window, kind, template, pack, true) { ShowInTaskbar = false };
                Check(editor.Left >= work.Left - 0.5 && editor.Top >= work.Top - 0.5 &&
                      editor.Left + editor.Width <= work.Right + 0.5 && editor.Top + editor.Height <= work.Bottom + 0.5,
                    $"editor fits work area: {kind} {editor.Left},{editor.Top} {editor.Width}x{editor.Height} / {work}");
                editor.WindowStartupLocation = WindowStartupLocation.Manual; editor.Left = -20000; editor.Top = 0;
                editor.Show();
                editor.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                editor.UpdateLayout();
                var boxes = Descendants<TextBox>(editor).Where(t => t.IsVisible && t.ActualWidth > 5 && t.ActualHeight > 5).ToList();
                for (int i = 0; i < boxes.Count; i++)
                for (int j = i + 1; j < boxes.Count; j++)
                {
                    Rect r1 = boxes[i].TransformToAncestor(editor).TransformBounds(new Rect(0, 0, boxes[i].ActualWidth, boxes[i].ActualHeight));
                    Rect r2 = boxes[j].TransformToAncestor(editor).TransformBounds(new Rect(0, 0, boxes[j].ActualWidth, boxes[j].ActualHeight));
                    Rect overlap = Rect.Intersect(r1, r2);
                    Check(overlap.IsEmpty || overlap.Width * overlap.Height < 4,
                        $"editor {kind} text fields overlap: {r1} vs {r2}");
                }
                editor.Close();
            }
            window.Close();
            Console.WriteLine("PASS UI smoke (window + generic editors)");
        }
        catch (Exception ex)
        {
            Console.WriteLine("UI smoke skipped/failed: " + ex);
            throw;
        }

        Console.WriteLine($"PASS {checks} pack tool checks");
        return 0;
    }

    private static System.Collections.Generic.IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        if (root == null) yield break;
        int count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    private static Dictionary<string, object> ParseRatesForTest(string text)
    {
        // 与 ItemEditorWindow 的 rates 解析规则一致的辅助验证
        var dict = new Dictionary<string, object>();
        foreach (string rawLine in text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None))
        {
            string raw = rawLine.Trim();
            if (raw.Length == 0 || raw.StartsWith("#")) continue;
            int eq = raw.IndexOf('=');
            string key = raw.Substring(0, eq).Trim();
            string val = raw.Substring(eq + 1).Trim();
            dict[key] = double.Parse(val, System.Globalization.CultureInfo.InvariantCulture);
        }
        return dict;
    }
}
