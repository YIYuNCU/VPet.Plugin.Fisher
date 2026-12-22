using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using VPet.Plugin.Fisher;
using VPet_Simulator.Windows.Interface;

internal static class OrdersTests
{
    static void R(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    static string Fresh(DirectoryInfo root, string name, out string folder)
    {
        var sub = root.CreateSubdirectory(name);
        ExtensionValue.Current = sub;
        folder = ExtensionValue.GetMODStorage("Fisher");
        return Path.Combine(folder, "journal.json");
    }

    static FishDef Fish(ContentSnapshot content, string id) => content.Fish.First(f => f.SaveId == id);

    static void AddFish(Journal journal, ContentSnapshot content, Guid id, string speciesId, int grams,
        FishOrigin origin, bool locked = false, string site = "lake", DateTimeOffset? caughtAt = null)
    {
        var at = caughtAt ?? DateTimeOffset.Now;
        var def = content.Fish.FirstOrDefault(f => f.SaveId == speciesId);
        long price = origin == FishOrigin.Legacy || def == null ? 0 : Economy.Price(def, grams, false, origin);
        journal.Inventory.Add(new FishInstance(id, speciesId, grams, at, false, origin, FishLocation.FishBag,
            locked, price, site));
        if (origin == FishOrigin.Custom) return;
        int index = journal.Codex.FindIndex(c => c.SpeciesId == speciesId);
        if (index < 0)
        {
            journal.Codex.Add(new CodexEntry(speciesId, 1, grams, at, 0, true, at));
            return;
        }
        var entry = journal.Codex[index];
        journal.Codex[index] = entry with
        {
            Count = entry.Count + 1,
            MaxGrams = Math.Max(entry.MaxGrams, grams),
            FirstCaughtAt = entry.FirstCaughtAt == default || at < entry.FirstCaughtAt ? at : entry.FirstCaughtAt,
            RecordAt = grams > entry.MaxGrams ? at : entry.RecordAt
        };
    }

    static List<Guid> AddMatchingFish(Journal journal, ContentSnapshot content, DailyOrder order, FishOrigin origin,
        Guid? id = null, string siteOverride = null, DateTimeOffset? caughtAt = null, bool locked = false)
    {
        string site = order.SiteId;
        FishDef pick;
        if (order.Kind == OrderKind.Species)
            pick = Fish(content, order.SpeciesId);
        else if (order.Kind == OrderKind.Quality)
            pick = content.Fish.First(f => f.Builtin && f.Sites.Contains(site) && f.Rank >= order.MinRank && f.Rank < 5);
        else
            pick = content.Fish.First(f => f.Builtin && f.Sites.Contains(site) && f.Rank < 5);
        var ids = new List<Guid>();
        for (int i = 0; i < order.Count; i++)
        {
            Guid fishId = id.HasValue && i == 0 ? id.Value : Guid.NewGuid();
            ids.Add(fishId);
            AddFish(journal, content, fishId, pick.SaveId, pick.Min, origin, locked, siteOverride ?? site, caughtAt);
        }
        return ids;
    }

    static void Generation(DirectoryInfo root, ContentSnapshot content)
    {
        Fresh(root, "orders-generation", out var folder);
        var saveId = Guid.NewGuid();
        var journal = new Journal
        {
            SaveId = saveId,
            Inventory = [],
            Codex = []
        };
        ModStorage.Save(journal);
        var service = new SettlementService(() => content, () => false);
        var day1 = new DateTime(2026, 12, 22, 10, 0, 0);
        R(service.RefreshOrders(day1), "First daily board generated");
        var state = service.Journal.Orders;
        R(state.Day == "2026-12-22" && state.LatestDay == "2026-12-22" && state.Orders.Count == 3 &&
            state.NextNumber == 3 && state.CompletedToday == 0 && state.CompletedDay == state.Day,
            $"Daily board has three orders and counters: day={state.Day} latest={state.LatestDay} count={state.Orders.Count} next={state.NextNumber} today={state.CompletedToday} completedDay={state.CompletedDay}");
        R(state.Orders.Select(o => o.Slot).OrderBy(x => x).SequenceEqual([0, 1, 2]) &&
            state.Orders.Select(o => o.Id).Distinct().Count() == 3,
            "Daily boards have three unique slots and IDs");
        var guaranteed = state.Orders.Single(o => o.Slot == 0);
        R(guaranteed.Kind == OrderKind.Species && guaranteed.SiteId == "lake" &&
            BuiltinRules.TryParse(guaranteed.SpeciesId, out int guaranteedIndex) &&
            guaranteedIndex < 10 && BuiltinRules.BreadAllowed(guaranteedIndex) &&
            Species.All[guaranteedIndex].Rank <= 1 && guaranteed.Count is >= 1 and <= 2,
            "Slot 0 is always lake bread-free friendly");
        R(state.Orders.All(o => o.RewardCoins > 0 && o.RewardXp > 0 && o.RewardBaitUses > 0 &&
            !string.IsNullOrEmpty(o.RewardBaitId) && o.SiteId == "lake"),
            "Fresh lake board only targets lake and gives non-coin rewards");
        var bytes = File.ReadAllBytes(Path.Combine(folder, "journal.json"));
        long sequence = service.Journal.Sequence;
        R(!service.RefreshOrders(day1) && service.Journal.Sequence == sequence &&
            File.ReadAllBytes(Path.Combine(folder, "journal.json")).SequenceEqual(bytes),
            "Same day refresh is a no-op");

        var oldIds = state.Orders.Select(o => o.Id).ToArray();
        R(service.RefreshOrders(day1.AddDays(1)), "Next natural day refreshes orders");
        state = service.Journal.Orders;
        R(state.Day == "2026-12-23" && state.LatestDay == "2026-12-23" &&
            state.Orders.Count == 3 && state.Orders.All(o => !oldIds.Contains(o.Id)),
            "New day issues new order IDs");
        var day2Bytes = File.ReadAllBytes(Path.Combine(folder, "journal.json"));
        long day2Sequence = service.Journal.Sequence;
        R(!service.RefreshOrders(day1) && service.Journal.Orders.Day == "2026-12-23" &&
            service.Journal.Orders.Orders.All(o => !oldIds.Contains(o.Id)) &&
            service.Journal.Sequence == day2Sequence &&
            File.ReadAllBytes(Path.Combine(folder, "journal.json")).SequenceEqual(day2Bytes),
            "Clock rollback keeps current board and never reissues old IDs");

        // Progress-aware generation: unlocked sites only, and no order forces kings.
        Fresh(root, "orders-progress", out folder);
        var unlockedSites = new[] { "lake", "creek", "coast" };
        bool sawCreekOrCoast = false;
        for (int i = 0; i < 24; i++)
        {
            var j = new Journal
            {
                SaveId = Guid.NewGuid(),
                Experience = 155_000,
                Story = new StoryState
                {
                    CompletedChapters = [StoryCatalog.Ch1Id, StoryCatalog.Ch2Id]
                }
            };
            R(OrderEngine.Refresh(j, content, false, day1.AddDays(i)), "Progress board generated");
            R(j.Orders.Orders.Count == 3 && j.Orders.Orders.All(o => unlockedSites.Contains(o.SiteId)),
                "Orders only target unlocked sites");
            R(j.Orders.Orders.Where(o => o.Kind == OrderKind.Species)
                    .All(o => (JournalRules.Rank(content, o.SpeciesId) ?? 5) < 5),
                "Orders never require king species");
            R(j.Orders.Orders.Any(o => o.Kind == OrderKind.Species && o.SiteId == "lake" &&
                    Species.All[BuiltinRules.Parse(o.SpeciesId)].Rank <= 1 && BuiltinRules.BreadAllowed(BuiltinRules.Parse(o.SpeciesId))),
                "Guaranteed bread order remains on progressed boards");
            sawCreekOrCoast |= j.Orders.Orders.Any(o => o.SiteId is "creek" or "coast");
        }
        R(sawCreekOrCoast, "Progressed boards include newly unlocked sites");
        // Lake-only journal never receives creek/coast orders regardless of seed.
        for (int i = 0; i < 8; i++)
        {
            var j = new Journal { SaveId = Guid.NewGuid() };
            OrderEngine.Refresh(j, content, false, day1.AddDays(i));
            R(j.Orders.Orders.All(o => o.SiteId == "lake"), "Lake-only boards stay in lake");
        }
        Console.WriteLine("PASS 0.8.0 daily orders generation, bread-free guarantee, progress sites, natural-day refresh and anti-rollback");
    }

    static ContentSnapshot ExternalOrderSnapshot(DirectoryInfo root, out DirectoryInfo packRoot)
    {
        packRoot = root.CreateSubdirectory("orders-api12-pack");
        var dir = packRoot.CreateSubdirectory("commission.test");
        File.WriteAllText(Path.Combine(dir.FullName, "pack.json"), """
            {
              "apiVersion": "1.2",
              "id": "commission.test",
              "version": "1.0.0",
              "name": { "zh-Hans": "委托外部包" },
              "orders": [
                {
                  "id": "lake_site",
                  "requirement": { "zh-Hans": "提交 1 条湖畔渔获", "en": "Submit 1 lake catch" },
                  "kind": "site", "siteId": "lake", "count": 1,
                  "rewardCoins": 77, "rewardXp": 27, "rewardBaitId": "core:worm", "rewardBaitUses": 9,
                  "weight": 100
                },
                {
                  "id": "creek_site",
                  "requirement": { "zh-Hans": "提交 1 条溪谷渔获" },
                  "kind": "site", "siteId": "creek", "count": 1,
                  "rewardCoins": 88, "rewardXp": 28, "rewardBaitId": "core:corn", "rewardBaitUses": 8
                }
              ]
            }
            """);
        var scan = PackLoader.Scan(packRoot.FullName);
        R(scan.Issues.Count == 0, "External order pack scans cleanly: " +
            string.Join(";", scan.Issues.Select(i => i.Path + ":" + i.Reason)));
        return new ContentSnapshot(scan);
    }

    static void ExternalOrderPacks(DirectoryInfo root)
    {
        var external = ExternalOrderSnapshot(root, out _);
        R(external.OrderDefs.Length == 2 && external.OrderDefAt("commission.test:lake_site") != null,
            "API 1.2 orders loaded into snapshot");
        var now = DateTime.Now;
        var today = OrderEngine.Today(now);
        bool generatedExternal = false;
        for (int i = 0; i < 80 && !generatedExternal; i++)
        {
            var j = new Journal { SaveId = Guid.NewGuid() };
            R(OrderEngine.Refresh(j, external, false, now), "External board generated");
            R(j.Orders.Orders.Count == 3, "External board keeps three orders");
            var slot0 = j.Orders.Orders.Single(o => o.Slot == 0);
            R(slot0.DefinitionId == "" && slot0.Kind == OrderKind.Species && slot0.SiteId == "lake" &&
                BuiltinRules.TryParse(slot0.SpeciesId, out int fishIndex) && BuiltinRules.BreadAllowed(fishIndex) &&
                Species.All[fishIndex].Rank <= 1,
                "Slot 0 remains guaranteed builtin bread-free order");
            R(j.Orders.Orders.All(o => o.SiteId != "creek"),
                "Orders never target locked creek or its external definitions");
            generatedExternal |= j.Orders.Orders.Any(o => o.Slot is 1 or 2 && o.DefinitionId == "commission.test:lake_site");
        }
        R(generatedExternal, "External commission definitions can appear in daily slots 1-2");

        // A generated external order can be accepted and submitted with its configured rewards.
        Fresh(root, "orders-external-submit", out var folder);
        var service = new SettlementService(() => external, () => false);
        bool found = false;
        for (int i = 0; i < 200 && !found; i++)
        {
            var id = Guid.NewGuid();
            ModStorage.Save(new Journal { SaveId = id });
            service.Reload();
            if (!service.RefreshOrders(now)) continue;
            var externalOrder = service.Journal.Orders.Orders.FirstOrDefault(o =>
                o.DefinitionId == "commission.test:lake_site");
            if (externalOrder == null) continue;
            found = true;
            var ids = new List<Guid>();
            ModStorage.Update(j =>
            {
                ids.AddRange(AddMatchingFish(j, external, externalOrder, FishOrigin.Manual, caughtAt: now));
                return true;
            });
            service.Reload();
            R(service.AcceptOrder(externalOrder.Id, now).Ok, "External order accepted");
            var coinsBefore = service.Journal.Coins;
            var xpBefore = service.Journal.Experience;
            var result = service.SubmitOrder(externalOrder.Id, ids, now);
            R(result.Ok && result.Coins == 77 && result.Xp == 27 && result.BaitId == ContentSnapshot.Worm &&
                result.BaitUses == 9 && service.Journal.Coins == coinsBefore + 77 &&
                service.Journal.Experience == xpBefore + 27, "External order rewards settle as configured");
        }
        R(found, "External lake order generated for submission test");

        // Progressed journal can also receive creek external commission once creek is unlocked.
        var progressed = new Journal
        {
            SaveId = Guid.NewGuid(),
            Experience = 155_000,
            Story = new StoryState { CompletedChapters = [StoryCatalog.Ch1Id, StoryCatalog.Ch2Id] }
        };
        bool sawCreek = false;
        for (int i = 0; i < 100 && !sawCreek; i++)
        {
            OrderEngine.Refresh(progressed, external, false, now.AddDays(i));
            sawCreek = progressed.Orders.Orders.Any(o => o.DefinitionId == "commission.test:creek_site");
        }
        R(sawCreek, "Unlocked creek external order can be generated");

        // Disabled/removed pack: stored orders remain readable/submittable through their persisted fields.
        var removed = new ContentSnapshot(PackLoader.Scan(root.CreateSubdirectory("empty-packs").FullName));
        var persisted = new DailyOrder
        {
            Id = "order:09999", Day = today, Slot = 1, DefinitionId = "commission.test:lake_site",
            Kind = OrderKind.Site, SiteId = "lake", Count = 1, RewardCoins = 77, RewardXp = 27,
            RewardBaitId = ContentSnapshot.Worm, RewardBaitUses = 9
        };
        var persistedFish = new FishInstance(Guid.NewGuid(), "01", 200, now, false, FishOrigin.Manual,
            FishLocation.FishBag, false, 16, "lake");
        R(OrderEngine.Eligible(persisted, persistedFish, removed), "Stored external order remains eligible after pack removal");
        Console.WriteLine("PASS 0.8.0 external API 1.2 commission packs: generation, rewards, unlock gating and removal fallback");
    }

    static void AcceptanceAndSubmission(DirectoryInfo root, ContentSnapshot content)
    {
        Fresh(root, "orders-submit", out var folder);
        var now = DateTime.Now;
        var today = OrderEngine.Today(now);
        var service = new SettlementService(() => content, () => false);
        R(service.RefreshOrders(now), "Submit board generated");
        var state = service.Journal.Orders;
        var order = state.Orders.Single(o => o.Slot == 0);
        var fishIds = new List<Guid>();
        ModStorage.Update(j =>
        {
            fishIds.AddRange(AddMatchingFish(j, content, order, FishOrigin.Manual, caughtAt: now));
            return true;
        });
        service.Reload();
        int codexBefore = service.Journal.Codex.Single(c => c.SpeciesId == order.SpeciesId).Count;
        int coinsBefore = (int)service.Journal.Coins;
        long xpBefore = service.Journal.Experience;
        int baitBefore = service.Journal.BaitUses.TryGetValue(order.RewardBaitId, out int uses) ? uses : 0;

        var early = service.SubmitOrder(order.Id, fishIds, now);
        R(!early.Ok && early.Error == "请先接取委托", "Submit requires accepted order");
        R(!service.AcceptOrder("missing", now).Ok, "Unknown order cannot be accepted");
        var accept = service.AcceptOrder(order.Id, now);
        R(accept.Ok && service.Journal.Orders.Orders.Single(o => o.Id == order.Id).Accepted,
            "Order can be accepted");
        R(!service.SubmitOrder(order.Id, [], now).Ok, "Submit rejects empty selection");
        var wrongIds = fishIds.Select((id, index) => index == 0 ? Guid.NewGuid() : id).ToList();
        R(service.SubmitOrder(order.Id, wrongIds, now).Error == "所选鱼不符合委托条件",
            "Submit rejects unknown or mismatched fish");
        var submit = service.SubmitOrder(order.Id, fishIds, now);
        R(submit.Ok && submit.Coins == order.RewardCoins && submit.Xp == order.RewardXp &&
            submit.BaitId == order.RewardBaitId && submit.BaitUses == order.RewardBaitUses,
            "Order submission succeeds with rewards");
        R(service.Journal.Inventory.Count == 0 && service.Journal.Codex.Single(c => c.SpeciesId == order.SpeciesId).Count == codexBefore,
            "Submitted fish leave bag but codex history is preserved");
        R(service.Journal.Coins == coinsBefore + order.RewardCoins &&
            service.Journal.Experience == xpBefore + order.RewardXp &&
            service.Journal.BaitUses[order.RewardBaitId] == baitBefore + order.RewardBaitUses,
            "Rewards added atomically");
        var submitted = service.Journal.Orders.Orders.Single(o => o.Id == order.Id);
        R(submitted.Submitted && submitted.SubmittedAt != null &&
            service.Journal.Orders.CompletedTotal == 1 && service.Journal.Orders.CompletedToday == 1 &&
            service.Journal.Orders.CompletedBySite["lake"] == 1 &&
            service.Journal.Orders.Stamps.Contains(OrderCatalog.FirstStamp) &&
            submit.Stamps != null && submit.Stamps.Contains(OrderCatalog.FirstStamp) &&
            service.Journal.Transactions.Any(t => t.Kind == "order_submit" && t.RoundId == order.Id),
            "Submission updates counters, stamp and transaction");
        long seq = service.Journal.Sequence;
        var again = service.SubmitOrder(order.Id, fishIds, now);
        R(!again.Ok && again.Error == "该委托已经完成" && service.Journal.Sequence == seq,
            "Completed order cannot be submitted twice");

        // Legacy and Custom catches are never eligible; automatic catches are eligible.
        var second = service.Journal.Orders.Orders.Single(o => o.Slot == 1);
        R(service.AcceptOrder(second.Id, now).Ok, "Second order accepted");
        var legacyIds = new List<Guid>();
        var customIds = new List<Guid>();
        var autoIds = new List<Guid>();
        ModStorage.Update(j =>
        {
            legacyIds.AddRange(AddMatchingFish(j, content, second, FishOrigin.Legacy, caughtAt: now));
            customIds.AddRange(AddMatchingFish(j, content, second, FishOrigin.Custom, caughtAt: now));
            autoIds.AddRange(AddMatchingFish(j, content, second, FishOrigin.Automatic, caughtAt: now));
            return true;
        });
        service.Reload();
        R(service.SubmitOrder(second.Id, legacyIds, now).Error == "所选鱼不符合委托条件",
            "Legacy fish cannot be submitted");
        R(service.SubmitOrder(second.Id, customIds, now).Error == "所选鱼不符合委托条件",
            "Custom fish cannot be submitted");
        var secondResult = service.SubmitOrder(second.Id, autoIds, now);
        R(secondResult.Ok && service.Journal.Orders.Orders.Single(o => o.Id == second.Id).Submitted,
            "Automatic fish can complete orders");

        // All three orders in one day unlock the daily stamp; locked fish can be submitted when selected.
        var third = service.Journal.Orders.Orders.Single(o => o.Slot == 2);
        R(service.AcceptOrder(third.Id, now).Ok, "Third order accepted");
        var thirdIds = new List<Guid>();
        ModStorage.Update(j =>
        {
            thirdIds.AddRange(AddMatchingFish(j, content, third, FishOrigin.Manual, caughtAt: now, locked: true));
            return true;
        });
        service.Reload();
        var thirdResult = service.SubmitOrder(third.Id, thirdIds, now);
        R(thirdResult.Ok && service.Journal.Orders.Orders.All(o => o.Submitted) &&
            service.Journal.Orders.CompletedToday == 3 &&
            service.Journal.Orders.Stamps.Contains(OrderCatalog.DailyStamp),
            "Completing all three same-day orders grants daily stamp");
        R(service.Sell(thirdIds, out _).Error != "", "Submitted fish are removed from saleable inventory");

        // Day rollover invalidates the old board; old orders cannot be accepted or submitted.
        var tomorrow = now.AddDays(1);
        R(service.RefreshOrders(tomorrow), "Tomorrow board refreshed");
        R(service.Journal.Orders.Day == OrderEngine.Today(tomorrow) &&
            service.Journal.Orders.CompletedToday == 0 &&
            service.Journal.Orders.Orders.All(o => !o.Accepted && !o.Submitted),
            "New day starts fresh with new orders");
        var oldOrder = order;
        R(service.AcceptOrder(oldOrder.Id, tomorrow).Error == "该委托已失效" &&
            service.SubmitOrder(oldOrder.Id, [], tomorrow).Error == "该委托已失效",
            "Expired orders reject accept and submit");

        // Stamp thresholds across sites.
        var stampState = new OrderState
        {
            Day = "2026-12-22",
            CompletedDay = "2026-12-22",
            CompletedTotal = 10,
            CompletedToday = 3,
            CompletedBySite = new Dictionary<string, int> { ["lake"] = 3, ["creek"] = 3, ["coast"] = 3 }
        };
        var stamps = OrderEngine.GrantStamps(stampState, new DailyOrder { Id = "x", Day = stampState.Day, SiteId = "lake" });
        R(stampState.Stamps.Contains(OrderCatalog.FirstStamp) && stampState.Stamps.Contains(OrderCatalog.LakeStamp) &&
            stampState.Stamps.Contains(OrderCatalog.CreekStamp) && stampState.Stamps.Contains(OrderCatalog.CoastStamp) &&
            stampState.Stamps.Contains(OrderCatalog.DailyStamp) && stampState.Stamps.Contains(OrderCatalog.VeteranStamp) &&
            stamps.Length == 6, "All stamp conditions grant six collectible stamps");
        R(OrderEngine.GrantStamps(stampState, new DailyOrder { Id = "y", Day = stampState.Day, SiteId = "lake" }).Length == 0,
            "Stamps are idempotent");
        Console.WriteLine("PASS 0.8.0 order accept/submit, Origin eligibility, locked selection, codex retention, daily expiry and six stamps");
    }

    static void HostMoney(DirectoryInfo root, ContentSnapshot content)
    {
        var now = DateTime.Now;
        // Default off: manual exchange unavailable, no coins deducted.
        Fresh(root, "orders-exchange-off", out var folder);
        ModStorage.Update(j => { j.Coins = 100; return true; });
        var off = new SettlementService(() => content, () => false, () => "slot|pet|host", () => 100, _ => { });
        var disabled = off.ExchangeHostMoney(2, false, now);
        R(!disabled.Ok && disabled.Error == "请先在设置中开启本体金钱联动" && off.Journal.Coins == 100,
            "Manual host exchange is off by default");
        var zero = off.ExchangeHostMoney(0, true, now);
        R(!zero.Ok && zero.Error == "请输入大于 0 的整数渔币数量" && off.Journal.Coins == 100,
            "Exchange rejects non-positive coins");

        // Daily fish-coin cap = floor(50 x level factor x rebirth factor);
        // pet-coin rate = round(10 x level factor x rebirth factor) pet coins per fisher coin.
        R(Math.Abs(OrderEngine.HostLevelFactor(1) - 1.0) < 1e-12 &&
            Math.Abs(OrderEngine.HostLevelFactor(1000) - 2.0) < 1e-12 &&
            Math.Abs(OrderEngine.HostRebirthFactor(0) - 1.0) < 1e-12 &&
            Math.Abs(OrderEngine.HostRebirthFactor(10) - 3.5) < 1e-12 &&
            OrderEngine.HostExchangeDailyCapCoins(1, 0) == 50 &&
            OrderEngine.HostExchangeDailyCapCoins(100, 0) == 54 &&
            OrderEngine.HostExchangeDailyCapCoins(500, 0) == 74 &&
            OrderEngine.HostExchangeDailyCapCoins(1000, 0) == 100 &&
            OrderEngine.HostExchangeDailyCapCoins(1, 1) == 62 &&
            OrderEngine.HostExchangeDailyCapCoins(1000, 10) == 350 &&
            OrderEngine.HostExchangeHostCentsPerCoin(1, 0) == 1000 &&
            OrderEngine.HostExchangeHostCentsPerCoin(100, 0) == 1099 &&
            OrderEngine.HostExchangeHostCentsPerCoin(500, 0) == 1499 &&
            OrderEngine.HostExchangeHostCentsPerCoin(1000, 0) == 2000 &&
            OrderEngine.HostExchangeHostCentsPerCoin(1, 1) == 1250 &&
            OrderEngine.HostExchangeHostCentsPerCoin(1000, 10) == 7000,
            "Exchange rate and daily fish-coin cap scale with host level and rebirth");

        // Basic manual exchange at Lv.1/LevelMax0: rate 1 coin = 10 pet coins, cap 50 coins/day.
        Fresh(root, "orders-exchange", out folder);
        ModStorage.Update(j => { j.Coins = 100; return true; });
        string key = "slot|pet|host";
        double hostMoney = 100, credited = 0;
        int credits = 0;
        HostProgress progress = new(1, 0);
        var ex = new SettlementService(() => content, () => false, () => key, () => hostMoney,
            amount => { credited += amount; credits++; hostMoney += amount; }, () => progress);
        ex.RefreshOrders(now);
        var first = ex.ExchangeHostMoney(2, true, now);
        R(first.Ok && first.CoinsSpent == 2 && first.HostMoneyCents == 2000 &&
            first.DailyUsedCoins == 2 && first.DailyCapCoins == 50 && first.RateCents == 1000 &&
            ex.Journal.Coins == 98 && Math.Abs(credited - 20) < 1e-9 && credits == 1 &&
            ex.Journal.Orders.ExchangeState == HostPayoutState.None &&
            ex.Journal.Transactions.Any(t => t.Kind == "exchange_host_paid"),
            "Manual exchange 1 fisher coin = 10 host money at Lv.1");
        var bulk = ex.ExchangeHostMoney(48, true, now);
        R(bulk.Ok && bulk.DailyUsedCoins == 50 && ex.Journal.Coins == 50 && credits == 2 &&
            Math.Abs(credited - 500) < 1e-9, "Exchange can fill exact 50 coin daily cap");
        var exhausted = ex.ExchangeHostMoney(1, true, now);
        R(!exhausted.Ok && exhausted.Error == "今日兑换额度已达上限" && ex.Journal.Coins == 50 && credits == 2,
            "Daily fish-coin cap blocks further exchange");
        var nextDay = now.AddDays(1);
        var next = ex.ExchangeHostMoney(1, true, nextDay);
        R(next.Ok && next.DailyUsedCoins == 1 && ex.Journal.Coins == 49 && credits == 3,
            "Exchange daily fish-coin quota resets on next natural day");

        // Insufficient fisher coins.
        Fresh(root, "orders-exchange-poor", out folder);
        ModStorage.Update(j => { j.Coins = 1; return true; });
        double poorPaid = 0;
        var poor = new SettlementService(() => content, () => false, () => key, () => 10, amount => poorPaid += amount,
            () => new HostProgress(1, 0));
        poor.RefreshOrders(now);
        var insufficient = poor.ExchangeHostMoney(2, true, now);
        R(!insufficient.Ok && insufficient.Error == "渔币不足" && poor.Journal.Coins == 1 && poorPaid == 0,
            "Exchange requires enough fisher coins");

        // Max level/rebirth: cap 350 fisher coins/day, rate 70 pet coins per coin -> 24500 pet coins/day.
        Fresh(root, "orders-exchange-high", out folder);
        ModStorage.Update(j => { j.Coins = 400; return true; });
        double highPaid = 0;
        var high = new SettlementService(() => content, () => false, () => key, () => 10, amount => highPaid += amount,
            () => new HostProgress(1000, 10));
        high.RefreshOrders(now);
        var highResult = high.ExchangeHostMoney(350, true, now);
        R(highResult.Ok && highResult.HostMoneyCents == 2450000 && highResult.DailyCapCoins == 350 &&
            highResult.RateCents == 7000 && high.Journal.Coins == 50 &&
            Math.Abs(highPaid - 24500) < 1e-6, "Max level/rebirth exchange cap is 350 coins at 70 pet coins/coin");
        R(!high.ExchangeHostMoney(1, true, now).Ok, "Max level daily coin cap still enforced");

        // Save identity mismatch: refund fisher coins and block exchange without host payout.
        Fresh(root, "orders-exchange-mismatch", out folder);
        ModStorage.Update(j => { j.Coins = 10; return true; });
        int keyCalls = 0;
        double mismatchPaid = 0;
        var mismatch = new SettlementService(() => content, () => false,
            () => (++keyCalls <= 1 ? "save-A" : "save-B"), () => 50, amount => mismatchPaid += amount,
            () => new HostProgress(1, 0));
        mismatch.RefreshOrders(now);
        var mismatchResult = mismatch.ExchangeHostMoney(2, true, now);
        R(!mismatchResult.Ok &&
            mismatchResult.Error == "宿主存档无法核对，桌宠币兑换已停用，本次渔币已退还。" &&
            mismatch.Journal.Coins == 10 && mismatchPaid == 0 && mismatch.HostLinkBlocked &&
            mismatch.Journal.Orders.ExchangedCoinsToday == 0 &&
            mismatch.Journal.Orders.ExchangeState == HostPayoutState.None &&
            mismatch.Journal.Transactions.Any(t => t.Kind == "exchange_host_refund"),
            "Save mismatch refunds coins and blocks host exchange");
        R(!mismatch.ExchangeHostMoney(1, true, now).Ok && mismatchPaid == 0 && mismatch.Journal.Coins == 10,
            "Blocked exchange stays disabled");

        // Host credit failure: refund coins and block linkage.
        Fresh(root, "orders-exchange-fail", out folder);
        ModStorage.Update(j => { j.Coins = 10; return true; });
        var fail = new SettlementService(() => content, () => false, () => key, () => 50,
            _ => throw new InvalidOperationException("host error"), () => new HostProgress(1, 0));
        fail.RefreshOrders(now);
        var failed = fail.ExchangeHostMoney(2, true, now);
        R(!failed.Ok && failed.Error == "宿主存档无法核对，桌宠币兑换已停用，本次渔币已退还。" &&
            fail.Journal.Coins == 10 && fail.HostLinkBlocked && fail.Journal.Orders.ExchangedCoinsToday == 0,
            "Host credit failure refunds coins and blocks linkage");

        // Stale Requesting state (crash between request and paid): blocked, never auto-pays/deducts.
        Fresh(root, "orders-exchange-requesting", out folder);
        ModStorage.Update(j => { j.Coins = 10; return true; });
        double requestPaid = 0;
        int requestCalls = 0;
        var requesting = new SettlementService(() => content, () => false, () => key, () => 50,
            amount => { requestPaid += amount; requestCalls++; }, () => new HostProgress(1, 0));
        requesting.RefreshOrders(now);
        R(requesting.Journal.Orders.ExchangeState == HostPayoutState.None, "Exchange state starts empty");
        ModStorage.Update(j =>
        {
            var state = j.Orders;
            state.ExchangeState = HostPayoutState.Requesting;
            state.ExchangeRequestId = Guid.NewGuid();
            state.ExchangeCoins = 2;
            state.ExchangeHostCents = 2000;
            state.ExchangeSaveKey = key;
            state.ExchangedCoinsToday = 2;
            return true;
        });
        var recovered = new SettlementService(() => content, () => false, () => key, () => 50,
            amount => { requestPaid += amount; requestCalls++; }, () => new HostProgress(1, 0));
        R(recovered.HostLinkBlocked && recovered.Journal.Orders.ExchangeState == HostPayoutState.Requesting,
            "Stale Requesting exchange is treated as unverified/blocked");
        var review = recovered.ExchangeHostMoney(1, true, now);
        R(!review.Ok && review.Error == "宿主存档无法核对，桌宠币兑换已停用，本次渔币已退还。" &&
            requestCalls == 0 && recovered.Journal.Coins == 10,
            "Stale exchange never auto-pays or deducts more coins");

        // Session bridge exposes quota/rate and performs manual exchange with host progress callback.
        Fresh(root, "orders-exchange-session", out folder);
        ModStorage.Update(j => { j.Coins = 5; return true; });
        var store = new ContentStore();
        store.Refresh(Path.Combine(folder, "packs"), null, true);
        var pet = new PetStatus(new object(), "slot");
        double sessionPaid = 0;
        int sessionCalls = 0;
        var session = new FishingSession(store, () => pet, new Random(1), () => 0, () => false,
            () => key, () => 20, amount => { sessionPaid += amount; sessionCalls++; },
            () => new HostProgress(1000, 10));
        R(session.HostExchangeDailyCapCoins == 350 && session.ExchangedCoinsToday == 0 &&
            session.HostExchangeRateCentsPerCoin == 7000, "Session exposes exchange quota and rate");
        var sessionExchange = session.ExchangeHostMoney(2, true);
        R(sessionExchange.Ok && sessionExchange.HostMoneyCents == 14000 && session.Journal.Coins == 3 &&
            sessionCalls == 1 && Math.Abs(sessionPaid - 140) < 1e-9 &&
            session.ExchangedCoinsToday == 2, "Session manual exchange callback flow");
        Console.WriteLine("PASS 0.8.0 manual fisher-coin to host-money one-way exchange, level/rebirth rate and daily coin cap, refund/block safety");
    }

    static void Validation(DirectoryInfo root, ContentSnapshot content)
    {
        DailyOrder Sample(string id = "order:00000", int slot = 0) => new()
        {
            Id = id, Day = "2026-12-22", Slot = slot, Kind = OrderKind.Species,
            SpeciesId = "01", SiteId = "lake", Count = 1, RewardCoins = 16, RewardXp = 10,
            RewardBaitId = ContentSnapshot.Worm, RewardBaitUses = 10
        };
        var good = new OrderState
        {
            Day = "2026-12-22",
            LatestDay = "2026-12-22",
            NextNumber = 3,
            CompletedDay = "2026-12-22",
            Orders = [Sample()]
        };
        R(OrderEngine.Validate(good), "Valid order state");
        R(!OrderEngine.Validate(null), "Null order state rejected");
        R(!OrderEngine.Validate(new OrderState { Day = "2026-13-99" }), "Invalid day rejected");
        var duplicate = new OrderState
        {
            Day = "2026-12-22",
            Orders = [Sample(), Sample(slot: 1)]
        };
        R(!OrderEngine.Validate(duplicate), "Duplicate order ID rejected");
        var tooMany = new OrderState
        {
            Day = "2026-12-22",
            Orders = Enumerable.Range(0, 4).Select(i => Sample("order:" + i, i)).ToList()
        };
        R(!OrderEngine.Validate(tooMany), "More than three orders rejected");
        var badOrder = Sample();
        badOrder.Submitted = true;
        badOrder.SubmittedAt = DateTimeOffset.Now;
        var badSubmit = new OrderState { Day = "2026-12-22", Orders = [badOrder] };
        R(!OrderEngine.Validate(badSubmit), "Submitted without accepted rejected");
        R(!OrderEngine.Validate(new OrderState { Day = "2026-12-22", LatestDay = "2026-12-21" }),
            "LatestDay before Day rejected");
        Console.WriteLine("PASS 0.8.0 order state validation");
    }

    public static void Run(ContentSnapshot content)
    {
        var previous = ExtensionValue.Current;
        var root = Directory.CreateTempSubdirectory("fisher-orders-");
        try
        {
            Generation(root, content);
            ExternalOrderPacks(root);
            AcceptanceAndSubmission(root, content);
            HostMoney(root, content);
            Validation(root, content);
        }
        finally
        {
            ExtensionValue.Current = previous;
            root.Delete(true);
        }
    }
}
