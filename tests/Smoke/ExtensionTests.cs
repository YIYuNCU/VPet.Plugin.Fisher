using System;
using System.IO;
using System.Linq;
using VPet.Plugin.Fisher;
using VPet_Simulator.Windows.Interface;

internal static class ExtensionTests
{
    static void R(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
    static DirectoryInfo Temp(string name) => Directory.CreateTempSubdirectory("fisher-" + name + "-");

    static PackScan ScanWith(string apiVersion, string folderName)
    {
        var root = Temp("version");
        try
        {
            var folder = root.CreateSubdirectory(folderName);
            var assetDir = Directory.CreateDirectory(Path.Combine(folder.FullName, "assets", "fish"));
            File.Copy(Path.Combine(AppContext.BaseDirectory, "sample.png"), Path.Combine(assetDir.FullName, "f.png"));
            string json = """
                {"apiVersion":"__API__","id":"__ID__","version":"1.0.0",
                 "name":{"zh-Hans":"版本测试"},"fish":[
                  {"id":"f","name":{"zh-Hans":"测试鱼"},"image":"assets/fish/f.png","sites":["lake"],
                   "rank":"common","weight":1,"grams":[100,500],"energy":50,"reactionSeconds":2,
                   "bandFactor":1,"pullSpeed":5,"baseWaitSeconds":8,"baitRates":{}}]}
                """.Replace("__API__", apiVersion).Replace("__ID__", folderName);
            File.WriteAllText(Path.Combine(folder.FullName, "pack.json"), json);
            return PackLoader.Scan(root.FullName);
        }
        finally { root.Delete(true); }
    }

    public static void Packs()
    {
        var outdated = ScanWith("0.9", "old.pack");
        R(outdated.Packs.Single().Status == "Outdated", "Outdated version parse");
        R(outdated.Packs.Single() is { Supported: false, Status: "Outdated" } &&
            outdated.Issues.Any(i => i.Path == "$.apiVersion" && i.Reason.Contains("过时")), "Outdated pack blocked");
        var future = ScanWith("1.3", "future.pack");
        R(future.Packs.Single() is { Supported: false, Status: "NeedsUpdate" }, "Future minor blocked");
        var futureMajor = ScanWith("2.0", "future2.pack");
        R(futureMajor.Packs.Single() is { Supported: false, Status: "NeedsUpdate" }, "Future major blocked");
        R(PackLoader.CurrentApiMajor == 1 && PackLoader.CurrentApiMinor == 2 && FisherApi.CodeApiVersion == "1.0",
            "Current API versions");
        var malformed = ScanWith("1", "bad.pack");
        R(malformed.Packs.Count == 0 && malformed.Issues.Any(i => i.Path == "$.apiVersion"), "Malformed version rejected");
        R(ScanWith("1.1", "good.pack").Packs.Single() is { Supported: true, Status: "Ok", ApiVersion: "1.1" }, "1.1 accepted");
        R(ScanWith("1.2", "good12.pack").Packs.Single() is { Supported: true, Status: "Ok", ApiVersion: "1.2" }, "1.2 accepted");

        var root = Temp("api11");
        try
        {
            var packDir = root.CreateSubdirectory("extension.pond");
            foreach (var rel in new[] { "assets/fish/pond.png", "assets/fish/king.png", "assets/fish/other.png", "assets/site/pond.png", "assets/rod/reed.png", "assets/bait/lure.png" })
            {
                string path = Path.Combine(packDir.FullName, rel.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.Copy(Path.Combine(AppContext.BaseDirectory, "sample.png"), path);
            }
            File.WriteAllText(Path.Combine(packDir.FullName, "pack.json"), """
                {
                  "apiVersion": "1.1",
                  "id": "extension.pond",
                  "version": "1.2.0",
                  "name": { "zh-Hans": "扩展池塘" },
                  "sites": [{
                    "id": "pond", "name": { "zh-Hans": "测试池塘" }, "image": "assets/site/pond.png",
                    "leftYellow": 20, "pullFactor": 1.05, "unlockLevel": 2,
                    "allowedGroups": ["pond_a"], "petPlace": [300, 700], "petOffset": -20, "showTide": true,
                    "boss": { "fishId": "extension.pond:pond_king", "time": "dawn_dusk", "weather": "rain", "tide": "high", "bait": "core:bread" }
                  }],
                  "fish": [
                    { "id": "pond_fish", "name": { "zh-Hans": "池鱼" }, "image": "assets/fish/pond.png",
                      "sites": ["extension.pond:pond"], "rank": "common", "group": "pond_a",
                      "weight": 1, "grams": [100, 1000], "energy": 50, "reactionSeconds": 2.5,
                      "bandFactor": 1.0, "pullSpeed": 5, "baseWaitSeconds": 8, "baitRates": { "core:bread": 1.0 },
                      "behavior": "gentle", "period": 4.0, "amplitude": 0.1, "wear": 2, "star": 2,
                      "landingPref": "shallow", "timePref": "dawn", "weatherPref": "rain",
                      "preferredBait": "core:bread", "priceBase": 20, "xpBase": 15,
                      "weightDifficulty": { "min": 0.8, "max": 1.2 }
                    },
                    { "id": "pond_king", "name": { "zh-Hans": "池王" }, "image": "assets/fish/king.png",
                      "sites": ["extension.pond:pond"], "rank": "king", "group": "pond_a",
                      "weight": 1, "grams": [1000, 3000], "energy": 100, "reactionSeconds": 1.0,
                      "bandFactor": 0.8, "pullSpeed": 8, "baseWaitSeconds": 8, "baitRates": { "core:bread": 1.0 },
                      "behavior": "king", "period": 3.0, "amplitude": 0.4, "wear": 3, "star": 5
                    },
                    { "id": "pond_other", "name": { "zh-Hans": "别组鱼" }, "image": "assets/fish/other.png",
                      "sites": ["extension.pond:pond"], "rank": "common", "group": "pond_b",
                      "weight": 1, "grams": [100, 500], "energy": 50, "reactionSeconds": 2,
                      "bandFactor": 1.0, "pullSpeed": 4, "baseWaitSeconds": 8, "baitRates": { "core:bread": 1.0 }
                    }
                  ],
                  "rods": [{ "id": "reed", "name": { "zh-Hans": "扩展竿" }, "icon": "assets/rod/reed.png",
                    "yellowRight": 18, "maxDurability": 150, "repairPrice": 50, "price": 500, "purchasable": true }],
                  "baits": [{ "id": "lure", "name": { "zh-Hans": "扩展饵" }, "icon": "assets/bait/lure.png",
                    "defaultRate": 0, "fishRates": { "extension.pond:pond_fish": 1.5 },
                    "usesPerPortion": 12, "price": 77, "purchasable": true, "freeRefill": false }]
                }
                """);
            var scan = PackLoader.Scan(root.FullName);
            R(scan.Issues.Count == 0, "API 1.1 pack invalid: " + string.Join(";", scan.Issues.Select(i => i.Path + ":" + i.Reason)));
            var content = new ContentSnapshot(scan);
            R(content.SiteDefs.Length == 4 && content.SiteIds[3] == "extension.pond:pond" &&
                content.SiteDefs[3].LeftYellow == 20 && Math.Abs(content.SiteDefs[3].PullFactor - 1.05) < 1e-9 &&
                content.SiteDefs[3].AllowedGroups.SequenceEqual(["pond_a"]) && content.SiteDefs[3].ShowTide,
                "External site");
            R(content.OpenImage(content.SiteDefs[3].Image) != null, "External site image resource");
            var pondFish = content.Fish.Single(f => f.Id == "extension.pond:pond_fish");
            R(pondFish.Group == "pond_a" && pondFish.Behavior == FishBehavior.Gentle && pondFish.Wear == 2 &&
                pondFish.Star == 2 && pondFish.LandingPref == Landing.Shallow && pondFish.TimePref == TimePref.Dawn &&
                pondFish.WeatherPref == WeatherPref.Rain && pondFish.PriceBase == 20 && pondFish.XpBase == 15 &&
                Math.Abs(pondFish.WeightMin - .8) < 1e-9 && Math.Abs(pondFish.WeightMax - 1.2) < 1e-9 &&
                pondFish.ModernAuto, "External fish fields");
            var pondAt = content.At("extension.pond:pond").Select(f => f.SaveId).OrderBy(x => x).ToArray();
            R(pondAt.SequenceEqual(["extension.pond:pond_fish", "extension.pond:pond_king"]),
                "Site group filter: " + string.Join(",", pondAt));
            var bait = content.Baits.Single(b => b.Id == "extension.pond:lure");
            var rod = content.Rods.Single(r => r.Id == "extension.pond:reed");
            R(bait.UsesPerPortion == 12 && bait.Price == 77 && bait.Purchasable &&
                rod.MaxDurability == 150 && rod.RepairPrice == 50 && rod.Price == 500 && rod.Purchasable,
                "External rod/bait economy fields");
            var water = new Waters("extension.pond:pond", ContentSnapshot.Bread, 2, true, true) { Hour = 6, SiteDef = content.SiteAt("extension.pond:pond") };
            R(water.BossAllowed && BaitResolver.Resolve(content, water).Matches.Any(m => m.Fish.Rank == 5) &&
                !BaitResolver.Resolve(content, water, automatic: true).Matches.Any(m => m.Fish.Rank == 5),
                "External site boss condition");
            var journal = new Journal { Experience = 67 };
            R(JournalRules.SyncUnlocks(journal, false, content) && journal.UnlockedSites.Contains("extension.pond:pond") &&
                JournalRules.IsSiteUnlocked(journal, "extension.pond:pond", false, content) && JournalRules.ValidSiteId("extension.pond:pond"),
                "External site unlock and save id");
            R(content.SiteIndex("extension.pond:pond") == 3 && content.SiteAt("extension.pond:pond")?.Id == "extension.pond:pond" &&
                content.SiteAt("extension.pond:missing") == null && !content.At("extension.pond:missing").Any() &&
                pondFish.Sites.SequenceEqual(["extension.pond:pond"]), "Stable external site lookup");
            R(JournalRules.SiteLevelRequirement("extension.pond:pond", content) == 2 &&
                JournalRules.SiteLevelRequirement("lake") == 1 && JournalRules.SiteLevelRequirement("unknown") == 99,
                "Site level requirement by id");
            var rawPondWater = Waters.At("extension.pond:pond", ContentSnapshot.Bread, new DateTime(2026, 12, 12, 17, 12, 0));
            var contentPondWater = Waters.At(content, "extension.pond:pond", ContentSnapshot.Bread, new DateTime(2026, 12, 12, 17, 12, 0));
            R(rawPondWater.Weather == contentPondWater.Weather && contentPondWater.SiteDef?.Id == "extension.pond:pond" &&
                Waters.WeatherSlotSeed("extension.pond:pond", 12345) == Waters.WeatherSlotSeed("extension.pond:pond", 12345),
                "External weather seed by stable id");
        }
        finally { root.Delete(true); }
        Console.WriteLine("PASS API 1.1 sites, fish fields, group filter, rod/bait economy and version gate");
    }

    public static void CommissionPacks()
    {
        var root = Temp("api12");
        try
        {
            var dir = root.CreateSubdirectory("commission.pack");
            File.WriteAllText(Path.Combine(dir.FullName, "pack.json"), """
                {
                  "apiVersion": "1.2",
                  "id": "commission.pack",
                  "version": "1.0.0",
                  "name": { "zh-Hans": "委托测试包", "en": "Commission Pack" },
                  "orders": [
                    {
                      "id": "lake_dace",
                      "requirement": { "zh-Hans": "提交 1 条鲫鱼", "en": "Submit 1 crucian carp" },
                      "kind": "species", "speciesId": "core:01", "siteId": "lake", "count": 1,
                      "rewardCoins": 33, "rewardXp": 17, "rewardBaitId": "core:worm", "rewardBaitUses": 7,
                      "weight": 3.0
                    },
                    {
                      "id": "lake_site",
                      "requirement": { "zh-Hans": "提交 2 条湖畔渔获" },
                      "kind": "site", "siteId": "lake", "count": 2,
                      "rewardCoins": 44, "rewardXp": 11, "rewardBaitId": "core:corn", "rewardBaitUses": 5
                    },
                    {
                      "id": "lake_quality",
                      "requirement": { "zh-Hans": "提交 1 条湖畔优秀及以上渔获" },
                      "kind": "quality", "siteId": "lake", "minRank": 1, "count": 1,
                      "rewardCoins": 55, "rewardXp": 13, "rewardBaitId": "core:bread", "rewardBaitUses": 10
                    },
                    {
                      "id": "creek_locked",
                      "requirement": { "zh-Hans": "提交 1 条溪哥" },
                      "kind": "species", "speciesId": "core:10", "siteId": "creek", "count": 1,
                      "rewardCoins": 66, "rewardXp": 14, "rewardBaitId": "core:worm", "rewardBaitUses": 6
                    }
                  ]
                }
                """);
            var scan = PackLoader.Scan(root.FullName);
            R(scan.Issues.Count == 0, "API 1.2 pack invalid: " + string.Join(";", scan.Issues.Select(i => i.Path + ":" + i.Reason)));
            var content = new ContentSnapshot(scan);
            R(content.OrderDefs.Length == 4 &&
                content.OrderDefs.Single(o => o.Id == "commission.pack:lake_dace") is
                { Kind: OrderKind.Species, SpeciesId: "01", SiteId: "lake", Count: 1, RewardCoins: 33,
                  RewardXp: 17, RewardBaitId: ContentSnapshot.Worm, RewardBaitUses: 7, Weight: 3.0, PackId: "commission.pack" },
                "API 1.2 order definitions");
            var def = content.OrderDefAt("commission.pack:lake_dace");
            R(def != null && def.Requirement.Text("en", null) == "Submit 1 crucian carp" &&
                def.Requirement.Text("ja", null) == "提交 1 条鲫鱼", "Order requirement localization fallback");

            // Optional cross-pack target that is not installed: skipped with warning, and local order-only packs stay valid.
            File.WriteAllText(Path.Combine(dir.FullName, "pack.json"), """
                {
                  "apiVersion": "1.2", "id": "commission.pack", "version": "1.0.0",
                  "name": { "zh-Hans": "委托测试包" },
                  "orders": [{
                    "id": "missing_pack", "requirement": { "zh-Hans": "缺失包委托" },
                    "kind": "species", "speciesId": "missing.pack:fish", "siteId": "lake", "count": 1,
                    "rewardCoins": 10, "rewardXp": 5
                  }]
                }
                """);
            var bad = new ContentSnapshot(PackLoader.Scan(root.FullName));
            R(bad.OrderDefs.Length == 0 && bad.Issues.Any(i => i.Warning && i.Path == "$.orders[0].speciesId") &&
                bad.Packs.Single(p => p.Id == "commission.pack").Enabled,
                "Missing optional pack order target skipped");
            // Pure-coin rewards and missing local references reject the pack in ContentSnapshot validation.
            var dir2 = root.CreateSubdirectory("badorder.pack");
            File.WriteAllText(Path.Combine(dir2.FullName, "pack.json"), """
                {
                  "apiVersion": "1.2", "id": "badorder.pack", "version": "1.0.0",
                  "name": { "zh-Hans": "坏委托包" },
                  "orders": [{
                    "id": "pure_coin", "requirement": { "zh-Hans": "纯渔币委托" },
                    "kind": "site", "siteId": "lake", "count": 1, "rewardCoins": 10, "rewardXp": 0
                  }]
                }
                """);
            var invalid = new ContentSnapshot(PackLoader.Scan(root.FullName));
            R(invalid.OrderDefs.Length == 0 && invalid.Issues.Any(i => i.Folder == "badorder.pack" && i.Path == "$.orders[0].rewardXp"),
                "Order must include xp or bait reward");
            // 1.1 schema still rejects orders[] because API 1.2 fields are opt-in.
            var dir3 = root.CreateSubdirectory("old11.pack");
            File.WriteAllText(Path.Combine(dir3.FullName, "pack.json"), """
                {"apiVersion":"1.1","id":"old11.pack","version":"1.0.0","name":{"zh-Hans":"旧版"},
                 "orders":[{"id":"x","requirement":{"zh-Hans":"x"},"kind":"site","siteId":"lake","count":1,"rewardCoins":1,"rewardXp":1}]}
                """);
            var old11 = PackLoader.Scan(root.FullName);
            R(old11.Issues.Any(i => i.Folder == "old11.pack" && i.Path == "$.orders"), "API 1.1 rejects orders");
        }
        finally { root.Delete(true); }
        Console.WriteLine("PASS API 1.2 commission packs, order validation, optional target isolation and version gate");
    }

    static ContentSnapshot SiteOrderSnapshot(bool reverse)
    {
        var root = Temp("site-order");
        try
        {
            var dir = root.CreateSubdirectory("order.pack");
            foreach (var rel in new[] { "assets/fish/f.png", "assets/site/s.png" })
            {
                string path = Path.Combine(dir.FullName, rel.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.Copy(Path.Combine(AppContext.BaseDirectory, "sample.png"), path);
            }
            string sites = reverse
                ? """
                  {"id":"b","name":{"zh-Hans":"乙"},"image":"assets/site/s.png","leftYellow":20,"pullFactor":1.05,"unlockLevel":3},
                  {"id":"a","name":{"zh-Hans":"甲"},"image":"assets/site/s.png","leftYellow":18,"pullFactor":1.0,"unlockLevel":2}
                  """
                : """
                  {"id":"a","name":{"zh-Hans":"甲"},"image":"assets/site/s.png","leftYellow":18,"pullFactor":1.0,"unlockLevel":2},
                  {"id":"b","name":{"zh-Hans":"乙"},"image":"assets/site/s.png","leftYellow":20,"pullFactor":1.05,"unlockLevel":3}
                  """;
            File.WriteAllText(Path.Combine(dir.FullName, "pack.json"), """
                {"apiVersion":"1.1","id":"order.pack","version":"1.0.0","name":{"zh-Hans":"顺序测试"},
                 "sites":[__SITES__],
                 "fish":[{"id":"f","name":{"zh-Hans":"试验鱼"},"image":"assets/fish/f.png","sites":["order.pack:b"],
                   "rank":"common","weight":1,"grams":[100,500],"energy":50,"reactionSeconds":2,"bandFactor":1,
                   "pullSpeed":5,"baseWaitSeconds":8,"baitRates":{"core:bread":1.0}}]}
                """.Replace("__SITES__", sites));
            var scan = PackLoader.Scan(root.FullName);
            R(scan.Issues.Count == 0, "Site order fixture: " + string.Join(";", scan.Issues.Select(i => i.Path + ":" + i.Reason)));
            return new ContentSnapshot(scan);
        }
        finally { root.Delete(true); }
    }

    public static void StableSiteIds()
    {
        var local = new DateTime(2026, 12, 12, 17, 12, 0);
        int slot = (int)(local.Ticks / TimeSpan.FromHours(Waters.WeatherBlockHours).Ticks);
        int ExpectedWeather(int seed) => new Random(slot * 3 + seed).Next(100) switch
        {
            < 35 => 0, < 60 => 1, < 80 => 2, < 90 => 3, < 97 => 4, _ => 5
        };
        R(Waters.At("lake", ContentSnapshot.Bread, local).Weather == ExpectedWeather(0) &&
            Waters.At("creek", ContentSnapshot.Bread, local).Weather == ExpectedWeather(1) &&
            Waters.At("coast", ContentSnapshot.Bread, local).Weather == ExpectedWeather(2),
            "Built-in weather streams preserved");
        var blockStart = new DateTime(2026, 12, 12, 15, 0, 0);
        var blockEnd = new DateTime(2026, 12, 12, 17, 59, 59);
        var nextBlock = new DateTime(2026, 12, 12, 18, 0, 0);
        R(Waters.At("lake", ContentSnapshot.Bread, blockStart).Weather ==
            Waters.At("lake", ContentSnapshot.Bread, blockEnd).Weather &&
            Waters.At("lake", ContentSnapshot.Bread, blockStart).Slot ==
            Waters.At("lake", ContentSnapshot.Bread, blockEnd).Slot &&
            Waters.At("lake", ContentSnapshot.Bread, nextBlock).Slot !=
            Waters.At("lake", ContentSnapshot.Bread, blockStart).Slot,
            "Weather persists for a 3-hour block");
        R(Waters.At("lake", ContentSnapshot.Bread, local, new WeatherOdds(0, 0, 0, 0, 0, 100)).Weather == 5 &&
            Waters.At("lake", ContentSnapshot.Bread, local, new WeatherOdds(100, 0, 0, 0, 0, 0)).Weather == 0,
            "Custom weather odds select deterministic weather");

        var normal = SiteOrderSnapshot(false);
        var reversed = SiteOrderSnapshot(true);
        R(normal.SiteIndex("order.pack:b") != reversed.SiteIndex("order.pack:b") &&
            reversed.SiteIds.IndexOf("order.pack:b") < reversed.SiteIds.IndexOf("order.pack:a"),
            "Fixture site order differs");
        foreach (var content in new[] { normal, reversed })
        {
            var fish = content.Fish.Single(f => f.Id == "order.pack:f");
            var site = content.SiteAt("order.pack:b");
            R(fish.Sites.SequenceEqual(["order.pack:b"]) && site is { LeftYellow: 20, UnlockLevel: 3 } &&
                Math.Abs(site.PullFactor - 1.05) < 1e-9 &&
                content.At("order.pack:b").Single().Id == "order.pack:f" && !content.At("order.pack:a").Any(),
                "Site order does not change fish or map identity");
            var journal = new Journal { Experience = 500 };
            R(JournalRules.SyncUnlocks(journal, false, content) &&
                JournalRules.IsSiteUnlocked(journal, "order.pack:a", false, content) &&
                JournalRules.IsSiteUnlocked(journal, "order.pack:b", false, content) &&
                !JournalRules.IsSiteUnlocked(journal, "order.pack:missing", false, content),
                "Site unlocks by stable id");
            var water = Waters.At(content, "order.pack:b", ContentSnapshot.Bread, local);
            R(water.SiteId == "order.pack:b" && water.SiteDef == site &&
                water.Weather == Waters.At("order.pack:b", ContentSnapshot.Bread, local).Weather,
                "Weather and water identity ignore list order");
        }
        Console.WriteLine("PASS stable site IDs across reorder, weather seeds, unlocks and built-in compatibility");
    }

    public static void Validation()
    {
        var root = Temp("validation");
        try
        {
            void Pack(string folderName, string json)
            {
                var dir = root.CreateSubdirectory(folderName);
                foreach (var rel in new[] { "assets/fish/f.png", "assets/site/s.png" })
                {
                    string path = Path.Combine(dir.FullName, rel.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    File.Copy(Path.Combine(AppContext.BaseDirectory, "sample.png"), path);
                }
                File.WriteAllText(Path.Combine(dir.FullName, "pack.json"), json);
            }
            Pack("over.pack", """
                {"apiVersion":"1.1","id":"over.pack","version":"1.0.0","name":{"zh-Hans":"超限"},
                 "sites":[{"id":"pond","name":{"zh-Hans":"池"},"image":"assets/site/s.png","leftYellow":20,"pullFactor":1.3}],
                 "fish":[{"id":"f","name":{"zh-Hans":"鱼"},"image":"assets/fish/f.png","sites":["over.pack:pond"],
                   "rank":"common","weight":1,"grams":[100,500],"energy":50,"reactionSeconds":2,"bandFactor":1,
                   "pullSpeed":18,"baseWaitSeconds":8,"baitRates":{},"amplitude":1.0,
                   "weightDifficulty":{"min":1,"max":1.5}}]}
                """);
            Pack("badboss.pack", """
                {"apiVersion":"1.1","id":"badboss.pack","version":"1.0.0","name":{"zh-Hans":"坏王"},
                 "sites":[{"id":"pond","name":{"zh-Hans":"池"},"image":"assets/site/s.png","leftYellow":20,"pullFactor":1.1,
                   "boss":{"fishId":"badboss.pack:f"}}],
                 "fish":[{"id":"f","name":{"zh-Hans":"鱼"},"image":"assets/fish/f.png","sites":["badboss.pack:pond"],
                   "rank":"common","weight":1,"grams":[100,500],"energy":50,"reactionSeconds":2,"bandFactor":1,
                   "pullSpeed":5,"baseWaitSeconds":8,"baitRates":{}}]}
                """);
            Pack("lonely.pack", """
                {"apiVersion":"1.1","id":"lonely.pack","version":"1.0.0","name":{"zh-Hans":"无主王"},
                 "sites":[{"id":"pond","name":{"zh-Hans":"池"},"image":"assets/site/s.png","leftYellow":20,"pullFactor":1.1}],
                 "fish":[{"id":"f","name":{"zh-Hans":"王"},"image":"assets/fish/f.png","sites":["lonely.pack:pond"],
                   "rank":"king","behavior":"king","weight":1,"grams":[1000,5000],"energy":100,"reactionSeconds":1,
                   "bandFactor":0.8,"pullSpeed":8,"baseWaitSeconds":8,"baitRates":{}}]}
                """);
            var scan = PackLoader.Scan(root.FullName);
            R(scan.Issues.Count == 0, "Validation fixtures schema: " + string.Join(";", scan.Issues.Select(i => i.Folder + " " + i.Path + ":" + i.Reason + " " + i.Detail)));
            var content = new ContentSnapshot(scan);
            R(content.Fish.Length == 30 && content.SiteDefs.Length == 3, "Invalid packs must not load content");
            R(!content.Packs.Single(p => p.Id == "over.pack").Enabled && !content.Packs.Single(p => p.Id == "badboss.pack").Enabled &&
                !content.Packs.Single(p => p.Id == "lonely.pack").Enabled, "Invalid packs disabled");
            R(content.Issues.Any(i => i.Folder == "over.pack" && i.Path == "$.fish[0].pullSpeed" && i.Reason.Contains("32")),
                "Weight/pull upper bound rejected");
            R(content.Issues.Any(i => i.Folder == "badboss.pack" && i.Path == "$.sites[0].boss.fishId"),
                "Boss must reference king fish in site");
            R(content.Issues.Any(i => i.Folder == "lonely.pack" && i.Path == "$.fish" && i.Reason.Contains("boss.fishId")),
                "Unreferenced external king rejected");
        }
        finally { root.Delete(true); }
        Console.WriteLine("PASS external fish weight bound, boss reference and king validation");
    }

    public static void CodeApi()
    {
        var root = Temp("codeapi");
        try
        {
            ExtensionValue.Current = root.CreateSubdirectory("store");
            ModStorage.Save(new Journal
            {
                Coins = 1000,
                Rods = [new(ContentSnapshot.Bamboo, 60)],
                AutoDeviceDurability = 120,
                BaitUses = new() { [ContentSnapshot.Bread] = 30, [ContentSnapshot.Worm] = 10 }
            });
            var store = new ContentStore();
            var pet = new PetStatus(new object(), "");
            var session = new FishingSession(store, () => pet, new Random(1), () => 0, () => false);
            bool writes = false;
            var api = new FisherExtensionApi(session, store, () => true, () => writes, action => action());
            FisherApi.Register(api);
            R(FisherApi.TryGet(out var current) && ReferenceEquals(current, api) && api.ApiVersion == "1.0" &&
                api.Info.CanWrite == false, "Code API registration and version");
            R(api.GetContent().Fish.Count == 30 && api.GetContent().Sites.Count == 3, "Code API content read");
            var state = api.GetState();
            R(state.Rods.Any(r => r.Id == ContentSnapshot.Bamboo && r.Owned && r.Durability == 60) &&
                state.Baits.Any(b => b.Id == ContentSnapshot.Bread && b.Uses == 30) && state.Coins == 1000,
                "Code API state read");
            var fishId = Guid.NewGuid();
            var denied = api.AddFish(new ExtensionAddFishRequest(fishId, "01", 500));
            R(!denied.Ok && denied.Error.Contains("配置"), "Write disabled by default");
            writes = true;
            var added = api.AddFish(new ExtensionAddFishRequest(fishId, "01", 500, true, FishOrigin.Manual));
            R(added.Ok && added.FishId == fishId && added.Amount > 0, "Code API add fish");
            var afterAdd = api.GetState();
            R(afterAdd.Inventory.Any(f => f.Id == fishId && f.SpeciesId == "01" && f.Locked) &&
                afterAdd.Codex.Single(c => c.SpeciesId == "01").Count == 1, "Code API add fish/codex");
            R(api.AddFish(new ExtensionAddFishRequest(fishId, "01", 500, true, FishOrigin.Manual)).Ok &&
                api.GetState().Inventory.Count(f => f.Id == fishId) == 1, "Code API add fish idempotent");
            R(!api.AddFish(new ExtensionAddFishRequest(Guid.NewGuid(), "01", 999999)).Ok, "Code API gram validation");
            R(!api.RemoveFish(fishId).Ok && api.RemoveFish(fishId, true).Ok &&
                !api.GetState().Inventory.Any(f => f.Id == fishId) && api.GetState().Codex.Any(c => c.SpeciesId == "01"),
                "Code API remove fish and preserve codex");
            R(api.SetFishLocked(Guid.NewGuid(), true).Ok == false, "Code API missing fish rejected");
            R(api.GrantRod(ContentSnapshot.WoodRod, 50).Ok && !api.GrantRod(ContentSnapshot.WoodRod).Ok &&
                api.SetRodDurability(ContentSnapshot.WoodRod, 25).Ok &&
                api.GetState().Rods.Single(r => r.Id == ContentSnapshot.WoodRod).Durability == 25, "Code API rod grant/durability");
            var repair = api.RepairRod(ContentSnapshot.WoodRod);
            R(repair.Ok && repair.Amount == 75 &&
                api.GetState().Rods.Single(r => r.Id == ContentSnapshot.WoodRod).Durability == 100, "Code API rod repair");
            R(api.RevokeRod(ContentSnapshot.WoodRod).Ok && !api.GetState().Rods.Single(r => r.Id == ContentSnapshot.WoodRod).Owned,
                "Code API rod revoke");
            R(api.SetBaitUses(ContentSnapshot.Worm, 5).Ok && api.AddBaitUses(ContentSnapshot.Worm, -2).Ok &&
                api.GetState().Baits.Single(b => b.Id == ContentSnapshot.Worm).Uses == 3 &&
                !api.SetBaitUses(ContentSnapshot.Worm, -1).Ok, "Code API bait uses");
            R(api.SetDeviceDurability(30).Ok && api.GetState().AutoDeviceDurability == 30 &&
                api.SetDeviceDurability(null).Ok && api.GetState().AutoDeviceDurability == null, "Code API device durability");
            long seq = api.GetState().Sequence;
            var conflict = api.SetBaitUses(ContentSnapshot.Worm, 8, new ExtensionWriteOptions(ExpectedSequence: seq - 1));
            R(!conflict.Ok && conflict.Error.Contains("序号"), "Code API expected sequence conflict");
            var replayGrant = Guid.NewGuid();
            R(api.GrantRod(ContentSnapshot.FiberRod, 50, new ExtensionWriteOptions(replayGrant, seq)).Ok, "Code API expected sequence write");
            long afterGrant = api.GetState().Sequence;
            R(api.GrantRod(ContentSnapshot.FiberRod, 50, new ExtensionWriteOptions(replayGrant)).Ok &&
                api.GetState().Sequence == afterGrant, "Code API request id replay");
            var replayAdd = new ExtensionAddFishRequest(Guid.NewGuid(), "00", 300);
            var replayRequest = Guid.NewGuid();
            R(api.AddFish(replayAdd, new ExtensionWriteOptions(replayRequest)).Ok &&
                api.AddFish(replayAdd, new ExtensionWriteOptions(replayRequest)).Ok &&
                api.GetState().Inventory.Count(f => f.Id == replayAdd.Id) == 1, "Code API add fish request id replay");
            var removeRequest = Guid.NewGuid();
            R(api.RemoveFish(replayAdd.Id!.Value, true, new ExtensionWriteOptions(removeRequest)).Ok &&
                api.RemoveFish(replayAdd.Id.Value, true, new ExtensionWriteOptions(removeRequest)).Ok &&
                !api.GetState().Inventory.Any(f => f.Id == replayAdd.Id), "Code API remove fish request id replay");
            api.Dispose();
            FisherApi.Unregister(api);
            R(!api.IsAvailable && !FisherApi.TryGet(out _), "Code API disposal");
        }
        finally { root.Delete(true); }
        Console.WriteLine("PASS public code extension API read/write, validation, idempotency and write gate");
    }
}
