using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Serialization;

namespace VPet.Plugin.Fisher;

internal enum OrderKind { Species, Site, Quality }
internal enum HostPayoutState { None, Pending, Requesting, Paid, Blocked }

internal readonly record struct HostProgress(int Level, int LevelMax)
{
    public static HostProgress Default => new(1, 0);
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed class DailyOrder
{
    public string Id { get; set; } = "";
    public string Day { get; set; } = "";
    public int Slot { get; set; }
    public string DefinitionId { get; set; } = "";
    public OrderKind Kind { get; set; }
    public string SpeciesId { get; set; } = "";
    public string SiteId { get; set; } = "";
    public int Count { get; set; }
    public int MinRank { get; set; }
    public long RewardCoins { get; set; }
    public int RewardXp { get; set; }
    public string RewardBaitId { get; set; } = "";
    public int RewardBaitUses { get; set; }
    public bool Accepted { get; set; }
    public bool Submitted { get; set; }
    public DateTimeOffset? AcceptedAt { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    // Legacy 0.8.0 per-fish host payout fields kept only so earlier Rev4 saves still validate/load.
    public HostPayoutState HostPayout { get; set; }
    public long HostMoneyCents { get; set; }
    public string HostSaveKey { get; set; } = "";
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed class OrderState
{
    public string Day { get; set; } = "";
    public string LatestDay { get; set; } = "";
    public int NextNumber { get; set; }
    public List<DailyOrder> Orders { get; set; } = [];
    public HashSet<string> Stamps { get; set; } = [];
    public Dictionary<string, int> CompletedBySite { get; set; } = new(StringComparer.Ordinal);
    public int CompletedTotal { get; set; }
    public string CompletedDay { get; set; } = "";
    public int CompletedToday { get; set; }
    public bool HostLinkBlocked { get; set; }
    // Legacy field from the short-lived pet-coin quota build; retained for Rev4 save compatibility.
    public long ExchangedHostCentsToday { get; set; }
    public long ExchangedCoinsToday { get; set; }
    public HostPayoutState ExchangeState { get; set; }
    public Guid ExchangeRequestId { get; set; } = Guid.Empty;
    public long ExchangeCoins { get; set; }
    public long ExchangeHostCents { get; set; }
    public string ExchangeSaveKey { get; set; } = "";
}

internal sealed record OrderStampDef(string Id, string Name, string Description);

internal sealed record OrderSubmitResult(bool Ok, string Error = "", long Coins = 0, int Xp = 0,
    string BaitId = "", int BaitUses = 0, string[] Stamps = null);

internal sealed record HostExchangeResult(bool Ok, string Error = "", long CoinsSpent = 0,
    long HostMoneyCents = 0, long DailyUsedCoins = 0, long DailyCapCoins = 0, long RateCents = 0);

internal static class OrderCatalog
{
    public const string FirstStamp = "order:first";
    public const string LakeStamp = "order:lake";
    public const string CreekStamp = "order:creek";
    public const string CoastStamp = "order:coast";
    public const string DailyStamp = "order:daily";
    public const string VeteranStamp = "order:veteran";

    public static readonly OrderStampDef[] Stamps =
    [
        new(FirstStamp, "初章委托", "完成第一笔委托"),
        new(LakeStamp, "湖畔熟客", "完成 3 笔湖畔委托"),
        new(CreekStamp, "溪谷熟客", "完成 3 笔溪谷委托"),
        new(CoastStamp, "海岸熟客", "完成 3 笔海岸委托"),
        new(DailyStamp, "一日三单", "在同一天完成全部三笔委托"),
        new(VeteranStamp, "委托达人", "累计完成 10 笔委托")
    ];

    public static OrderStampDef Stamp(string id) => Stamps.FirstOrDefault(s => s.Id == id);
}

internal static class OrderEngine
{
    public const int DailyCount = 3;
    public const int HostLevelCap = 1000;
    public const int HostRebirthCap = 10;
    public const long HostExchangeBaseHostCentsPerCoin = 1000; // 10 pet coins per fisher coin at Lv.1, LevelMax 0.
    public const long HostExchangeBaseDailyCoinCap = 50; // 50 fisher coins per day at Lv.1, LevelMax 0.

    public static double HostLevelFactor(int level)
    {
        int lv = Math.Clamp(level, 1, HostLevelCap);
        return 1.0 + (lv - 1) / (double)(HostLevelCap - 1); // 1.0 at Lv.1 -> 2.0 at Lv.1000.
    }

    public static double HostRebirthFactor(int levelMax)
    {
        int rebirth = Math.Clamp(levelMax, 0, HostRebirthCap);
        return 1.0 + rebirth * 0.25; // 1.0 at 0 -> 3.5 at 10.
    }

    // Pet-coin rate per 1 fisher coin = 10 x level factor x rebirth factor (stored in cents).
    public static long HostExchangeHostCentsPerCoin(int level, int levelMax) =>
        (long)Math.Round(HostExchangeBaseHostCentsPerCoin * HostLevelFactor(level) *
            HostRebirthFactor(levelMax), MidpointRounding.AwayFromZero);

    // Daily exchange limit in fisher coins = floor(50 x level factor x rebirth factor).
    public static long HostExchangeDailyCapCoins(int level, int levelMax) =>
        (long)Math.Floor(HostExchangeBaseDailyCoinCap * HostLevelFactor(level) *
            HostRebirthFactor(levelMax));

    public static string Today(DateTime now) => now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    static bool ValidSpeciesId(string id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 129) return false;
        if (id.Length == 2) return id[0] is >= '0' and <= '2' && id[1] is >= '0' and <= '9';
        return id.StartsWith("core:", StringComparison.Ordinal) ||
            (id.IndexOf(':') is > 0 and <= 80 && !id.StartsWith("core.", StringComparison.Ordinal));
    }

    public static bool ValidDay(string value) =>
        !string.IsNullOrEmpty(value) && DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out _);

    public static bool NeedsRefresh(OrderState orders, DateTime now)
    {
        string today = Today(now);
        if (orders == null) return true;
        if (string.IsNullOrEmpty(orders.Day))
            return string.IsNullOrEmpty(orders.LatestDay) || string.CompareOrdinal(today, orders.LatestDay) >= 0;
        if (string.CompareOrdinal(today, orders.Day) > 0) return true;
        if (string.CompareOrdinal(today, orders.Day) < 0) return false; // Clock rolled back: keep current board.
        return orders.Orders == null || orders.Orders.Count != DailyCount;
    }

    public static bool Refresh(Journal journal, ContentSnapshot data, bool fixture, DateTime now)
    {
        if (journal == null) return false;
        journal.Orders ??= new OrderState();
        var state = journal.Orders;
        foreach (var pair in state.CompletedBySite.Where(p => p.Key == null || p.Value < 0).ToArray())
            state.CompletedBySite.Remove(pair.Key);
        if (!NeedsRefresh(state, now)) return false;
        string today = Today(now);
        if (!string.IsNullOrEmpty(state.Day) && string.CompareOrdinal(today, state.Day) < 0) return false;
        if (string.IsNullOrEmpty(state.Day) && !string.IsNullOrEmpty(state.LatestDay) &&
            string.CompareOrdinal(today, state.LatestDay) < 0) return false;
        var snapshot = data ?? new ContentSnapshot(new([], []));
        bool dayChanged = state.Day != today;
        state.Orders = Generate(journal, snapshot, fixture, state, today);
        if (state.Orders.Count != DailyCount) return false;
        state.Day = today;
        if (string.IsNullOrEmpty(state.LatestDay) || string.CompareOrdinal(today, state.LatestDay) > 0)
            state.LatestDay = today;
        if (dayChanged)
        {
            state.CompletedDay = today;
            state.CompletedToday = 0;
            if (state.ExchangeState == HostPayoutState.None)
            {
                state.ExchangedHostCentsToday = 0;
                state.ExchangedCoinsToday = 0;
            }
        }
        return true;
    }

    static int StableHash(string text)
    {
        uint hash = 2166136261;
        foreach (char c in text ?? "")
        {
            hash ^= c;
            hash *= 16777619;
        }
        return unchecked((int)(hash & 0x7fffffff));
    }

    static DailyOrder MakeOrder(OrderState state, string day, int slot, OrderKind kind, string speciesId,
        string siteId, int count, int minRank, ContentSnapshot data)
    {
        string id = $"order:{state.NextNumber:D5}";
        state.NextNumber++;
        long coins;
        int xp;
        string baitId = siteId switch
        {
            "lake" => ContentSnapshot.Worm,
            "creek" => ContentSnapshot.Corn,
            "coast" => ContentSnapshot.Shrimp,
            _ => ContentSnapshot.Worm
        };
        var fish = data.Fish.FirstOrDefault(f => f.SaveId == speciesId);
        if (kind == OrderKind.Species && fish != null)
        {
            coins = Math.Max(16, fish.PriceBase * count * 2L + 10);
            xp = Math.Max(10, fish.XpBase * count / 2 + 10);
        }
        else if (kind == OrderKind.Quality)
        {
            int rank = Math.Clamp(minRank, 0, BuiltinRules.PriceBase.Length - 1);
            coins = Math.Max(20, BuiltinRules.PriceBase[rank] * count * 2L + 10);
            xp = Math.Max(15, BuiltinRules.XpBase[rank] * count / 2 + 10);
        }
        else
        {
            var pool = SiteFish(data, siteId);
            long avgPrice = pool.Length == 0 ? 8 : (long)Math.Round(pool.Average(f => f.PriceBase));
            double avgXp = pool.Length == 0 ? 5 : pool.Average(f => f.XpBase);
            coins = Math.Max(16, avgPrice * count * 2L + 10);
            xp = Math.Max(10, (int)Math.Round(avgXp * count / 2 + 10));
        }
        return new DailyOrder
        {
            Id = id,
            Day = day,
            Slot = slot,
            Kind = kind,
            SpeciesId = speciesId ?? "",
            SiteId = siteId ?? "",
            Count = count,
            MinRank = minRank,
            RewardCoins = coins,
            RewardXp = xp,
            RewardBaitId = baitId,
            RewardBaitUses = 10
        };
    }

    static FishDef[] SiteFish(ContentSnapshot data, string siteId) =>
        data.Fish.Where(f => f.Builtin && f.Rank < 5 && f.Sites.Contains(siteId)).ToArray();

    static DailyOrder MakeExternalOrder(OrderState state, string day, int slot, OrderDef def)
    {
        string id = $"order:{state.NextNumber:D5}";
        state.NextNumber++;
        return new DailyOrder
        {
            Id = id,
            Day = day,
            Slot = slot,
            DefinitionId = def.Id,
            Kind = def.Kind,
            SpeciesId = def.SpeciesId ?? "",
            SiteId = def.SiteId ?? "",
            Count = def.Count,
            MinRank = def.MinRank,
            RewardCoins = def.RewardCoins,
            RewardXp = def.RewardXp,
            RewardBaitId = def.RewardBaitId ?? "",
            RewardBaitUses = def.RewardBaitUses
        };
    }

    static bool OrderDefAvailable(OrderDef def, ContentSnapshot data)
    {
        if (def == null || data == null || data.SiteAt(def.SiteId) == null) return false;
        if (!string.IsNullOrEmpty(def.RewardBaitId) && !data.Baits.Any(b => b.Id == def.RewardBaitId)) return false;
        var candidates = data.At(def.SiteId).Where(f => f.Rank < 5).ToArray();
        if (def.Kind == OrderKind.Species)
            candidates = candidates.Where(f => f.SaveId == def.SpeciesId).ToArray();
        else if (def.Kind == OrderKind.Quality)
            candidates = candidates.Where(f => f.Rank >= def.MinRank).ToArray();
        return candidates.Length > 0 && candidates.Any(f =>
            data.Baits.Any(b => !b.Infinite && BaitResolver.Rate(f, b) > 0));
    }

    static List<DailyOrder> Generate(Journal journal, ContentSnapshot data, bool fixture, OrderState state, string day)
    {
        var unlocked = data.SiteDefs
            .Where(s => s.Builtin && JournalRules.IsSiteUnlocked(journal, s.Id, fixture, data))
            .ToArray();
        if (unlocked.Length == 0 || unlocked.All(s => s.Id != "lake"))
        {
            var lakeDef = data.SiteDefs.FirstOrDefault(s => s.Id == "lake");
            if (lakeDef != null) unlocked = unlocked.Append(lakeDef).ToArray();
        }
        if (unlocked.Length == 0)
            unlocked = [new SiteDef("lake", new("萝莉湖畔"), null, 18, 1.0, 1, null, [], 260, 650, 0, false, null)];
        int seed = StableHash(journal.SaveId.ToString("N") + "|" + day);
        var rng = new Random(seed);
        var result = new List<DailyOrder>(DailyCount);

        // Slot 0 always completes at the lake with free bread: a bread-allowed ordinary lake species.
        var lakeFish = data.Fish.Where(f => f.Builtin && f.Sites.Contains("lake") && f.Rank <= 1 &&
            BuiltinRules.TryParse(f.SaveId, out int index) && BuiltinRules.BreadAllowed(index)).ToArray();
        if (lakeFish.Length == 0)
            lakeFish = data.Fish.Where(f => f.Builtin && f.Sites.Contains("lake") && f.Rank < 5).ToArray();
        if (lakeFish.Length > 0)
        {
            var pick = lakeFish[rng.Next(lakeFish.Length)];
            int count = pick.Rank == 0 && rng.Next(2) == 0 ? 2 : 1;
            result.Add(MakeOrder(state, day, 0, OrderKind.Species, pick.SaveId, "lake", count, 0, data));
        }
        var unlockedAll = data.SiteDefs
            .Where(s => JournalRules.IsSiteUnlocked(journal, s.Id, fixture, data))
            .Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        var external = data.OrderDefs
            .Where(o => unlockedAll.Contains(o.SiteId) && OrderDefAvailable(o, data))
            .ToArray();
        var usedExternal = new HashSet<string>(StringComparer.Ordinal);
        for (int slot = 1; slot < DailyCount; slot++)
        {
            if (external.Length > 0 && rng.Next(100) < 50)
            {
                var candidates = external.Where(o => !usedExternal.Contains(o.Id)).ToArray();
                if (candidates.Length > 0)
                {
                    double total = candidates.Sum(o => Math.Max(0.1, o.Weight));
                    double externalRoll = rng.NextDouble() * total;
                    OrderDef chosen = candidates[^1];
                    foreach (var candidate in candidates)
                    {
                        externalRoll -= Math.Max(0.1, candidate.Weight);
                        if (externalRoll < 0) { chosen = candidate; break; }
                    }
                    usedExternal.Add(chosen.Id);
                    result.Add(MakeExternalOrder(state, day, slot, chosen));
                    continue;
                }
            }
            var site = unlocked[rng.Next(unlocked.Length)];
            var pool = SiteFish(data, site.Id);
            if (pool.Length == 0)
            {
                site = unlocked.FirstOrDefault(s => s.Id == "lake") ?? unlocked[0];
                pool = SiteFish(data, site.Id);
            }
            if (pool.Length == 0) continue;
            int roll = rng.Next(100);
            DailyOrder order;
            if (roll < 45)
            {
                var pick = pool[rng.Next(pool.Length)];
                int count = pick.Rank == 0 && rng.Next(2) == 0 ? 2 : 1;
                order = MakeOrder(state, day, slot, OrderKind.Species, pick.SaveId, site.Id, count, 0, data);
            }
            else if (roll < 75)
            {
                int count = rng.Next(2) + 1;
                order = MakeOrder(state, day, slot, OrderKind.Site, "", site.Id, count, 0, data);
            }
            else
            {
                int maxRank = Math.Max(1, Math.Min(3, pool.Max(f => f.Rank)));
                int minRank = rng.Next(1, maxRank + 1);
                order = MakeOrder(state, day, slot, OrderKind.Quality, "", site.Id, 1, minRank, data);
            }
            // Avoid an exact duplicate request when the rng picks the same shape twice.
            if (result.Any(o => o.Kind == order.Kind && o.SpeciesId == order.SpeciesId &&
                    o.SiteId == order.SiteId && o.MinRank == order.MinRank && o.Count == order.Count))
            {
                int count = rng.Next(2) + 1;
                state.NextNumber--;
                order = MakeOrder(state, day, slot, OrderKind.Site, "", site.Id, count, 0, data);
            }
            result.Add(order);
        }
        if (result.Count == 0)
            result.Add(MakeOrder(state, day, 0, OrderKind.Site, "", "lake", 1, 0, data));
        return result;
    }

    public static string SiteOf(FishInstance fish, ContentSnapshot data)
    {
        if (fish == null) return "";
        if (!string.IsNullOrWhiteSpace(fish.CaughtSiteId)) return fish.CaughtSiteId;
        if (BuiltinRules.TryParse(fish.SpeciesId, out int index)) return Species.All[index].SiteId;
        return data?.Fish.FirstOrDefault(f => f.SaveId == fish.SpeciesId)?.Sites.FirstOrDefault() ?? "";
    }

    public static bool Eligible(DailyOrder order, FishInstance fish, ContentSnapshot data)
    {
        if (order == null || fish == null) return false;
        if (fish.Location != FishLocation.FishBag) return false;
        if (fish.Origin != FishOrigin.Manual && fish.Origin != FishOrigin.Automatic) return false;
        string site = SiteOf(fish, data);
        if (!string.IsNullOrEmpty(order.SiteId) && site != order.SiteId) return false;
        return order.Kind switch
        {
            OrderKind.Species => fish.SpeciesId == order.SpeciesId,
            OrderKind.Site => true,
            OrderKind.Quality => order.MinRank >= 0 &&
                (JournalRules.Rank(data, fish.SpeciesId) ?? -1) >= order.MinRank,
            _ => false
        };
    }

    public static List<FishInstance> EligibleFish(Journal journal, DailyOrder order, ContentSnapshot data) =>
        (journal?.Inventory ?? []).Where(f => Eligible(order, f, data))
            .OrderBy(f => f.CaughtAt).ThenBy(f => f.Grams).ToList();

    public static string[] GrantStamps(OrderState state, DailyOrder order)
    {
        var earned = new List<string>();
        void Grant(string id)
        {
            if (state.Stamps.Add(id)) earned.Add(id);
        }
        if (state.CompletedTotal >= 1) Grant(OrderCatalog.FirstStamp);
        if (state.CompletedBySite.TryGetValue("lake", out int lake) && lake >= 3) Grant(OrderCatalog.LakeStamp);
        if (state.CompletedBySite.TryGetValue("creek", out int creek) && creek >= 3) Grant(OrderCatalog.CreekStamp);
        if (state.CompletedBySite.TryGetValue("coast", out int coast) && coast >= 3) Grant(OrderCatalog.CoastStamp);
        if (state.CompletedDay == state.Day && state.CompletedToday >= DailyCount) Grant(OrderCatalog.DailyStamp);
        if (state.CompletedTotal >= 10) Grant(OrderCatalog.VeteranStamp);
        return earned.ToArray();
    }

    public static bool Validate(OrderState state)
    {
        try
        {
            if (state == null || state.Orders == null || state.Stamps == null || state.CompletedBySite == null)
                return false;
            if (state.Day == null || state.LatestDay == null || state.CompletedDay == null) return false;
            if (state.Day.Length > 0 && !ValidDay(state.Day)) return false;
            if (state.LatestDay.Length > 0 && !ValidDay(state.LatestDay)) return false;
            if (state.CompletedDay.Length > 0 && !ValidDay(state.CompletedDay)) return false;
            if (state.Day.Length > 0 && state.LatestDay.Length > 0 &&
                string.CompareOrdinal(state.Day, state.LatestDay) > 0) return false;
            if (state.NextNumber < 0 || state.NextNumber > 1_000_000_000) return false;
            if (state.CompletedTotal < 0 || state.CompletedTotal > 1_000_000_000) return false;
            if (state.CompletedToday < 0 || state.CompletedToday > 1_000_000_000) return false;
            if (state.ExchangedHostCentsToday < 0 || state.ExchangedHostCentsToday > 1_000_000_000_000) return false;
            if (state.ExchangedCoinsToday < 0 || state.ExchangedCoinsToday > 1_000_000_000) return false;
            if (!Enum.IsDefined(state.ExchangeState)) return false;
            if (state.ExchangeState == HostPayoutState.None)
            {
                if (state.ExchangeRequestId != Guid.Empty || state.ExchangeCoins != 0 ||
                    state.ExchangeHostCents != 0 || !string.IsNullOrEmpty(state.ExchangeSaveKey)) return false;
            }
            else
            {
                if (state.ExchangeState is not (HostPayoutState.Pending or HostPayoutState.Requesting)) return false;
                if (state.ExchangeRequestId == Guid.Empty || state.ExchangeCoins <= 0 ||
                    state.ExchangeHostCents <= 0 || state.ExchangeCoins > 1_000_000_000 ||
                    state.ExchangeHostCents > 1_000_000_000_000 ||
                    string.IsNullOrWhiteSpace(state.ExchangeSaveKey) || state.ExchangeSaveKey.Length > 256)
                    return false;
            }
            if (state.Stamps.Count > 10_000 || state.CompletedBySite.Count > 10_000) return false;
            foreach (string stamp in state.Stamps)
                if (string.IsNullOrWhiteSpace(stamp) || stamp.Length > 129) return false;
            foreach (var pair in state.CompletedBySite)
                if (string.IsNullOrWhiteSpace(pair.Key) || pair.Key.Length > 129 ||
                    pair.Value < 0 || pair.Value > 1_000_000_000) return false;
            if (state.Orders.Count > DailyCount) return false;
            if (state.Orders.Count > 0 && state.Day.Length == 0) return false;
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var slots = new HashSet<int>();
            foreach (var order in state.Orders)
            {
                if (order == null || string.IsNullOrWhiteSpace(order.Id) || order.Id.Length > 129 ||
                    !ids.Add(order.Id)) return false;
                if (order.Day != state.Day) return false;
                if (order.Slot < 0 || order.Slot >= DailyCount || !slots.Add(order.Slot)) return false;
                if (order.DefinitionId == null || order.DefinitionId.Length > 129 ||
                    (order.DefinitionId.Length > 0 && order.DefinitionId.IndexOf(':') < 1)) return false;
                if (!Enum.IsDefined(order.Kind)) return false;
                if (order.Count < 1 || order.Count > 99) return false;
                if (order.MinRank < 0 || order.MinRank > 5) return false;
                if (order.SpeciesId == null || order.SpeciesId.Length > 129 ||
                    order.SiteId == null || order.SiteId.Length > 129) return false;
                if (order.SpeciesId.Length > 0 && !ValidSpeciesId(order.SpeciesId)) return false;
                if (order.SiteId.Length > 0 && !JournalRules.ValidSiteId(order.SiteId)) return false;
                if (order.Kind == OrderKind.Species && order.SpeciesId.Length == 0) return false;
                if ((order.Kind is OrderKind.Site or OrderKind.Quality) && order.SiteId.Length == 0) return false;
                if (order.RewardCoins < 0 || order.RewardXp < 0) return false;
                if (order.RewardBaitId == null || order.RewardBaitId.Length > 129) return false;
                if (order.RewardBaitUses < 0 || order.RewardBaitUses > 1_000_000_000) return false;
                if (order.RewardBaitUses > 0 && order.RewardBaitId.Length == 0) return false;
                if (order.Submitted && !order.Accepted) return false;
                if (order.AcceptedAt is { } acceptedAt && acceptedAt == default) return false;
                if (order.SubmittedAt is { } submittedAt && submittedAt == default) return false;
                if (order.Submitted && order.SubmittedAt == null) return false;
                if (!Enum.IsDefined(order.HostPayout)) return false;
                if (order.HostPayout != HostPayoutState.None && !order.Submitted) return false;
                if (order.HostMoneyCents < 0 || order.HostMoneyCents > 1_000_000_000) return false;
                if (order.HostPayout == HostPayoutState.Paid && order.HostMoneyCents <= 0) return false;
                if (order.HostSaveKey == null || order.HostSaveKey.Length > 256) return false;
            }
            return true;
        }
        catch
        {
            return false;
        }
    }
}
