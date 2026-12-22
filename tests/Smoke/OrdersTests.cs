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
            var result = service.SubmitOrder(externalOrder.Id, ids, false, now);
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

        var early = service.SubmitOrder(order.Id, fishIds, false, now);
        R(!early.Ok && early.Error == "请先接取委托", "Submit requires accepted order");
        R(!service.AcceptOrder("missing", now).Ok, "Unknown order cannot be accepted");
        var accept = service.AcceptOrder(order.Id, now);
        R(accept.Ok && service.Journal.Orders.Orders.Single(o => o.Id == order.Id).Accepted,
            "Order can be accepted");
        R(!service.SubmitOrder(order.Id, [], false, now).Ok, "Submit rejects empty selection");
        var wrongIds = fishIds.Select((id, index) => index == 0 ? Guid.NewGuid() : id).ToList();
        R(service.SubmitOrder(order.Id, wrongIds, false, now).Error == "所选鱼不符合委托条件",
            "Submit rejects unknown or mismatched fish");
        var submit = service.SubmitOrder(order.Id, fishIds, false, now);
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
        var again = service.SubmitOrder(order.Id, fishIds, false, now);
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
        R(service.SubmitOrder(second.Id, legacyIds, false, now).Error == "所选鱼不符合委托条件",
            "Legacy fish cannot be submitted");
        R(service.SubmitOrder(second.Id, customIds, false, now).Error == "所选鱼不符合委托条件",
            "Custom fish cannot be submitted");
        var secondResult = service.SubmitOrder(second.Id, autoIds, false, now);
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
        var thirdResult = service.SubmitOrder(third.Id, thirdIds, false, now);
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
            service.SubmitOrder(oldOrder.Id, [], false, tomorrow).Error == "该委托已失效",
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
        Fresh(root, "orders-host", out var folder);
        var now = DateTime.Now;
        var service = new SettlementService(() => content, () => false);
        service.RefreshOrders(now);
        var order = service.Journal.Orders.Orders.Single(o => o.Slot == 0);
        var offIds = new List<Guid>();
        ModStorage.Update(j =>
        {
            offIds.AddRange(AddMatchingFish(j, content, order, FishOrigin.Manual, caughtAt: now));
            return true;
        });
        service.Reload();
        service.AcceptOrder(order.Id, now);
        var off = service.SubmitOrder(order.Id, offIds, false, now);
        R(off.Ok && off.HostPayout == HostPayoutState.None && off.HostMoneyCents == 0 &&
            service.Journal.Orders.Orders.Single(o => o.Id == order.Id).HostPayout == HostPayoutState.None,
            "Host money link is off by default");

        // Enabled: only same-day manual catches earn a small pending host reward.
        Fresh(root, "orders-host-on", out folder);
        string key = "slot|pet|host";
        double hostMoney = 100;
        double credited = 0;
        int credits = 0;
        var linked = new SettlementService(() => content, () => false, () => key, () => hostMoney,
            amount => { credited += amount; credits++; hostMoney += amount; });
        linked.RefreshOrders(now);
        var hostOrder = linked.Journal.Orders.Orders.Single(o => o.Slot == 0);
        var hostIds = new List<Guid>();
        ModStorage.Update(j =>
        {
            hostIds.AddRange(AddMatchingFish(j, content, hostOrder, FishOrigin.Manual, caughtAt: now));
            return true;
        });
        linked.Reload();
        linked.AcceptOrder(hostOrder.Id, now);
        var pending = linked.SubmitOrder(hostOrder.Id, hostIds, true, now);
        R(pending.Ok && pending.HostPayout == HostPayoutState.Pending && pending.HostMoneyCents > 0 &&
            linked.Journal.Orders.Orders.Single(o => o.Id == hostOrder.Id).HostPayout == HostPayoutState.Pending &&
            credits == 0, "Host payout is persisted as pending before host credit");
        var settle = linked.SettlePendingHostMoney(hostOrder.Id);
        R(settle.Ok && settle.Amount > 0 && credited == settle.Amount && credits == 1 &&
            linked.Journal.Orders.Orders.Single(o => o.Id == hostOrder.Id).HostPayout == HostPayoutState.Paid &&
            linked.Journal.Transactions.Any(t => t.Kind == "order_host_money" && t.RoundId == hostOrder.Id),
            "Pending host reward is verified and paid once");
        var settleAgain = linked.SettlePendingHostMoney(hostOrder.Id);
        R(settleAgain.Ok && credits == 1, "Host reward is never paid twice");

        // Automatic and non-same-day catches grant no host money.
        var second = linked.Journal.Orders.Orders.Single(o => o.Slot == 1);
        linked.AcceptOrder(second.Id, now);
        var autoIds = new List<Guid>();
        ModStorage.Update(j =>
        {
            autoIds.AddRange(AddMatchingFish(j, content, second, FishOrigin.Automatic, caughtAt: now));
            return true;
        });
        linked.Reload();
        var autoSubmit = linked.SubmitOrder(second.Id, autoIds, true, now);
        R(autoSubmit.Ok && autoSubmit.HostPayout == HostPayoutState.None && autoSubmit.HostMoneyCents == 0 && credits == 1,
            "Automatic catches never grant host money");
        var third = linked.Journal.Orders.Orders.Single(o => o.Slot == 2);
        linked.AcceptOrder(third.Id, now);
        var oldIds = new List<Guid>();
        ModStorage.Update(j =>
        {
            oldIds.AddRange(AddMatchingFish(j, content, third, FishOrigin.Manual, caughtAt: now.AddDays(-1)));
            return true;
        });
        linked.Reload();
        var oldSubmit = linked.SubmitOrder(third.Id, oldIds, true, now);
        R(oldSubmit.Ok && oldSubmit.HostPayout == HostPayoutState.None && oldSubmit.HostMoneyCents == 0 && credits == 1,
            "Manual catches from earlier days do not earn host money");

        // Save identity mismatch blocks the whole host money linkage without paying.
        Fresh(root, "orders-host-mismatch", out folder);
        string mismatchKey = "save-A";
        double paid = 0;
        int payoutCalls = 0;
        var mismatch = new SettlementService(() => content, () => false, () => mismatchKey, () => 50,
            amount => { paid += amount; payoutCalls++; });
        mismatch.RefreshOrders(now);
        var mismatchOrder = mismatch.Journal.Orders.Orders.Single(o => o.Slot == 0);
        var mismatchIds = new List<Guid>();
        ModStorage.Update(j =>
        {
            mismatchIds.AddRange(AddMatchingFish(j, content, mismatchOrder, FishOrigin.Manual, caughtAt: now));
            return true;
        });
        mismatch.Reload();
        mismatch.AcceptOrder(mismatchOrder.Id, now);
        var mismatchSubmit = mismatch.SubmitOrder(mismatchOrder.Id, mismatchIds, true, now);
        R(mismatchSubmit.Ok && mismatchSubmit.HostPayout == HostPayoutState.Pending && payoutCalls == 0,
            "Mismatch scenario creates pending host payout");
        mismatchKey = "save-B";
        var blocked = mismatch.SettlePendingHostMoney(mismatchOrder.Id);
        R(!blocked.Ok && blocked.State == HostPayoutState.Blocked && mismatch.HostLinkBlocked &&
            mismatch.Journal.Orders.HostLinkBlocked &&
            mismatch.Journal.Orders.Orders.Single(o => o.Id == mismatchOrder.Id).HostPayout == HostPayoutState.Blocked &&
            payoutCalls == 0, "Host save mismatch blocks linkage without payout");
        var nextDay = mismatch.Journal.Orders.Day;
        var blockedNextOrder = mismatch.Journal.Orders.Orders.Single(o => o.Slot == 1);
        mismatch.AcceptOrder(blockedNextOrder.Id, now);
        var blockedFishIds = new List<Guid>();
        ModStorage.Update(j =>
        {
            blockedFishIds.AddRange(AddMatchingFish(j, content, blockedNextOrder, FishOrigin.Manual, caughtAt: now));
            return true;
        });
        mismatch.Reload();
        var afterBlock = mismatch.SubmitOrder(blockedNextOrder.Id, blockedFishIds, true, now);
        R(afterBlock.Ok && afterBlock.HostPayout == HostPayoutState.None && afterBlock.HostMoneyCents == 0 && payoutCalls == 0,
            "Blocked host linkage stops granting host money");

        // Crash between Requesting and Paid leaves a review state; no automatic second payment.
        Fresh(root, "orders-host-requesting", out folder);
        int calls = 0;
        var crash = new SettlementService(() => content, () => false, () => "k", () => 10, _ => calls++);
        crash.RefreshOrders(now);
        var crashOrder = crash.Journal.Orders.Orders.Single(o => o.Slot == 0);
        var crashIds = new List<Guid>();
        ModStorage.Update(j =>
        {
            crashIds.AddRange(AddMatchingFish(j, content, crashOrder, FishOrigin.Manual, caughtAt: now));
            return true;
        });
        crash.Reload();
        crash.AcceptOrder(crashOrder.Id, now);
        R(crash.SubmitOrder(crashOrder.Id, crashIds, true, now).HostPayout == HostPayoutState.Pending, "Pending baseline");
        ModStorage.Update(j =>
        {
            var record = j.Orders.Orders.Single(o => o.Id == crashOrder.Id);
            record.HostPayout = HostPayoutState.Requesting;
            return true;
        });
        var recovered = new SettlementService(() => content, () => false, () => "k", () => 10, _ => calls++);
        R(recovered.HostLinkBlocked && recovered.Journal.Orders.Orders.Single(o => o.Id == crashOrder.Id).HostPayout == HostPayoutState.Requesting,
            "Requesting state persists and is treated as blocked/unverified");
        var review = recovered.SettlePendingHostMoney(crashOrder.Id);
        R(!review.Ok && calls == 0 && review.State == HostPayoutState.Blocked,
            "Unverified Requesting state never auto-pays again");

        // Level/rebirth scaling: base 0.20, linear up to 1.40/fish; 1.00/order and 2.00/day caps.
        string hostDay = OrderEngine.Today(now);
        R(OrderEngine.HostMoneyCentsPerFish(1, 0) == 20 &&
            OrderEngine.HostMoneyCentsPerFish(0, -3) == 20 &&
            OrderEngine.HostMoneyCentsPerFish(100, 0) == 22 &&
            OrderEngine.HostMoneyCentsPerFish(500, 0) == 30 &&
            OrderEngine.HostMoneyCentsPerFish(1000, 0) == 40 &&
            OrderEngine.HostMoneyCentsPerFish(1, 1) == 25 &&
            OrderEngine.HostMoneyCentsPerFish(1000, 10) == 140 &&
            OrderEngine.HostMoneyCentsPerFish(2000, 99) == 140,
            "Host money per-fish scaling by level and rebirth");
        var capFish = Enumerable.Range(0, 12).Select(i => new FishInstance(Guid.NewGuid(), "01", 100 + i, now, false,
            i < 8 ? FishOrigin.Manual : FishOrigin.Automatic, FishLocation.FishBag, false, 8, "lake")).ToArray();
        var baseProgress = new HostProgress(1, 0);
        R(OrderEngine.HostMoneyCents(capFish, hostDay, baseProgress) == 100, "Host money per-order cap is 1.00");
        R(OrderEngine.HostMoneyCents(capFish.Where(f => f.Origin == FishOrigin.Automatic), hostDay, baseProgress) == 0,
            "Automatic fish never contribute host money");
        R(OrderEngine.HostMoneyCents(capFish.Take(4), hostDay, baseProgress) == 80,
            "Host money is 0.20 per eligible manual fish at Lv.1");
        R(OrderEngine.HostMoneyCents(capFish.Take(1), hostDay, new HostProgress(1000, 10)) == 100,
            "High level/rebirth single fish reaches per-order cap");
        R(OrderEngine.HostMoneyCents(capFish.Take(4), hostDay, baseProgress, 150) == 50 &&
            OrderEngine.HostMoneyCents(capFish.Take(4), hostDay, baseProgress, 200) == 0 &&
            OrderEngine.HostMoneyCents(capFish.Take(4), hostDay, baseProgress, 250) == 0,
            "Host money daily cap is 2.00");

        // Integration: high level/rebirth orders stop at 2.00 host money per day.
        Fresh(root, "orders-host-dailycap", out folder);
        double cappedPaid = 0;
        int cappedCredits = 0;
        var capped = new SettlementService(() => content, () => false, () => "cap-key", () => 10,
            amount => { cappedPaid += amount; cappedCredits++; }, () => new HostProgress(1000, 10));
        capped.RefreshOrders(now);
        var cappedOrders = capped.Journal.Orders.Orders.OrderBy(o => o.Slot).ToArray();
        for (int i = 0; i < cappedOrders.Length; i++)
        {
            var item = cappedOrders[i];
            R(capped.AcceptOrder(item.Id, now).Ok, "Daily cap order accepted");
            var ids = new List<Guid>();
            ModStorage.Update(j =>
            {
                ids.AddRange(AddMatchingFish(j, content, item, FishOrigin.Manual, caughtAt: now));
                return true;
            });
            capped.Reload();
            var result = capped.SubmitOrder(item.Id, ids, true, now);
            R(result.Ok, "Daily cap order submitted");
            if (i < 2)
            {
                R(result.HostPayout == HostPayoutState.Pending && result.HostMoneyCents == 100,
                    "High progress order queues up to 1.00 each");
                R(capped.SettlePendingHostMoney(item.Id).Ok, "High progress order host payout settles");
            }
            else
                R(result.HostPayout == HostPayoutState.None && result.HostMoneyCents == 0,
                    "Third same-day order exceeds the 2.00 daily cap");
        }
        R(cappedCredits == 2 && Math.Abs(cappedPaid - 2.0) < 1e-9 &&
            capped.Journal.Orders.Orders.Sum(o => o.HostMoneyCents) == 200,
            "Host money daily cap caps total at 2.00 even at max level and rebirth");

        // Credit failure blocks linkage instead of leaving a retry loop.
        Fresh(root, "orders-host-fail", out folder);
        var fail = new SettlementService(() => content, () => false, () => "k", () => 10,
            _ => throw new InvalidOperationException("host error"));
        fail.RefreshOrders(now);
        var failOrder = fail.Journal.Orders.Orders.Single(o => o.Slot == 0);
        var failIds = new List<Guid>();
        ModStorage.Update(j =>
        {
            failIds.AddRange(AddMatchingFish(j, content, failOrder, FishOrigin.Manual, caughtAt: now));
            return true;
        });
        fail.Reload();
        fail.AcceptOrder(failOrder.Id, now);
        R(fail.SubmitOrder(failOrder.Id, failIds, true, now).HostPayout == HostPayoutState.Pending, "Failure pending baseline");
        var failed = fail.SettlePendingHostMoney(failOrder.Id);
        R(!failed.Ok && failed.State == HostPayoutState.Blocked && fail.HostLinkBlocked &&
            fail.Journal.Orders.Orders.Single(o => o.Id == failOrder.Id).HostPayout == HostPayoutState.Blocked,
            "Host credit failure blocks linkage and does not retry");

        // Session bridge auto-settles host reward once when adapters are present.
        Fresh(root, "orders-host-session", out folder);
        var store = new ContentStore();
        store.Refresh(Path.Combine(folder, "packs"), null, true);
        var pet = new PetStatus(new object(), "slot");
        double sessionPaid = 0;
        int sessionCalls = 0;
        var session = new FishingSession(store, () => pet, new Random(1), () => 0, () => false,
            () => "slot|pet|host", () => 20, amount => { sessionPaid += amount; sessionCalls++; },
            () => new HostProgress(1000, 10));
        R(session.RefreshOrders(), "Session refreshes orders");
        var sessionOrder = session.Orders.Orders.Single(o => o.Slot == 0);
        var sessionFishIds = new List<Guid>();
        ModStorage.Update(j =>
        {
            sessionFishIds.AddRange(AddMatchingFish(j, content, sessionOrder, FishOrigin.Manual, caughtAt: now));
            return true;
        });
        session.Settlement.Reload();
        R(session.AcceptOrder(sessionOrder.Id).Ok, "Session accepts order");
        var sessionResult = session.SubmitOrder(sessionOrder.Id, sessionFishIds, true);
        R(sessionResult.Ok && sessionResult.HostPayout == HostPayoutState.Paid &&
            sessionResult.HostMoneyCents == 100 && sessionCalls == 1 &&
            Math.Abs(sessionPaid - 1.0) < 1e-9,
            "Session auto-settles scaled pending host reward with host progress callback");
        Console.WriteLine("PASS 0.8.0 optional host-money linkage: off default, manual same-day only, pending/verify/paid, no double pay, crash review and mismatch block");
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
