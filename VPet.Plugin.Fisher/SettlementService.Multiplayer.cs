using System;
using System.Collections.Generic;
using System.Linq;

namespace VPet.Plugin.Fisher;

internal sealed partial class SettlementService
{
    public MultiplayerState Multiplayer => Journal?.Multiplayer ?? new MultiplayerState();
    public bool MultiplayerUnlocked => MultiplayerRules.IsUnlocked(Journal, Fixture);

    public int MatchItemStock(string itemId) =>
        !string.IsNullOrEmpty(itemId) && Journal?.Multiplayer?.Items != null &&
        Journal.Multiplayer.Items.TryGetValue(itemId, out var count) ? count : 0;

    public static int LoadoutCount(IReadOnlyDictionary<string, int> loadout, string itemId) =>
        loadout != null && itemId != null && loadout.TryGetValue(itemId, out var count) ? count : 0;

    public static int LoadoutTotal(IReadOnlyDictionary<string, int> loadout) =>
        loadout?.Where(p => p.Value > 0).Sum(p => p.Value) ?? 0;

    public TradeResult BuyMatchItem(string itemId, Guid? requestId = null)
    {
        string error = "";
        long cost = 0;
        bool ok = Change(j =>
        {
            if (!MultiplayerRules.IsUnlocked(j, Fixture)) throw new TradeRejectedException("未解锁多人对战");
            var def = MatchItems.Get(itemId);
            if (def == null || def.Price <= 0) throw new TradeRejectedException("道具无效");
            if (requestId is Guid rid && j.Transactions.Any(t => t.Kind == "mp_buy" && t.RoundId == rid.ToString()))
            {
                cost = 0;
                return true;
            }
            j.Multiplayer ??= new();
            j.Multiplayer.Items ??= new(StringComparer.Ordinal);
            if (j.Coins < def.Price) throw new TradeRejectedException("鱼币不足");
            int current = j.Multiplayer.Items.TryGetValue(itemId, out var stock) ? stock : 0;
            if (current >= MatchItems.MaxStockPerItem) throw new TradeRejectedException("已满");
            cost = def.Price;
            j.Coins -= cost;
            j.Multiplayer.Items[itemId] = current + 1;
            AddTransaction(j, "mp_buy", requestId?.ToString() ?? Guid.NewGuid().ToString(), -cost, 0, itemId);
            return true;
        }, false, code => error = code);
        return new(ok, ok ? cost : 0, ok ? "" : (error.Length > 0 ? error : "购买失败"));
    }

    static string MatchKey(Guid matchId) => matchId == Guid.Empty ? "" : matchId.ToString("D");

    static bool HasTransaction(Journal journal, string kind, string roundId) =>
        journal.Transactions.Any(t => t.Kind == kind && t.RoundId == roundId);

    static bool IsSettled(Journal journal, string key) =>
        journal.Multiplayer?.SettledMatchIds?.Contains(key) == true;

    static void MarkSettled(Journal journal, string key)
    {
        journal.Multiplayer ??= new();
        journal.Multiplayer.SettledMatchIds ??= [];
        if (!journal.Multiplayer.SettledMatchIds.Contains(key))
            journal.Multiplayer.SettledMatchIds.Add(key);
        if (journal.Multiplayer.SettledMatchIds.Count > 128)
            journal.Multiplayer.SettledMatchIds.RemoveRange(0,
                journal.Multiplayer.SettledMatchIds.Count - 128);
    }

    static void RestoreItems(Journal journal, IEnumerable<string> items)
    {
        if (items == null) return;
        journal.Multiplayer ??= new();
        journal.Multiplayer.Items ??= new(StringComparer.Ordinal);
        foreach (var id in items)
        {
            if (!MatchItems.IsValidId(id)) continue;
            int current = journal.Multiplayer.Items.TryGetValue(id, out var count) ? count : 0;
            journal.Multiplayer.Items[id] = Math.Min(MatchItems.MaxStockPerItem, current + 1);
        }
    }

    // Atomic local commit: deducts the 50-coin entry fee and consumes pre-game info items (INF-2/INF-3).
    // Carried in-match items are only consumed when their ItemApplied is accepted.
    public TradeResult CommitMatch(Guid matchId, IReadOnlyDictionary<string, int> loadout,
        IReadOnlyCollection<string> preInfo)
    {
        string key = MatchKey(matchId);
        if (key.Length == 0) return new(false, 0, "对局数据异常");
        string error = "";
        long fee = 0;
        bool ok = Change(j =>
        {
            if (!MultiplayerRules.IsUnlocked(j, Fixture)) throw new TradeRejectedException("未解锁多人对战");
            j.Multiplayer ??= new();
            j.Multiplayer.Items ??= new(StringComparer.Ordinal);
            if (IsSettled(j, key)) throw new TradeRejectedException("对局数据异常");
            if (HasTransaction(j, "mp_entry", key))
            {
                fee = 0;
                return true;
            }
            var normalized = new Dictionary<string, int>(StringComparer.Ordinal);
            int total = 0;
            foreach (var pair in loadout ?? new Dictionary<string, int>())
            {
                if (pair.Value <= 0) continue;
                if (!MatchItems.IsValidId(pair.Key) || pair.Value > MatchItems.MaxLoadout)
                    throw new TradeRejectedException("道具无效");
                total += pair.Value;
                normalized[pair.Key] = pair.Value;
            }
            if (total > MatchItems.MaxLoadout) throw new TradeRejectedException("最多携带 5 枚道具");
            foreach (var pair in normalized)
            {
                int stock = j.Multiplayer.Items.TryGetValue(pair.Key, out var owned) ? owned : 0;
                if (stock < pair.Value) throw new TradeRejectedException("该道具持有不足");
            }
            var pre = (preInfo ?? []).Where(s => !string.IsNullOrEmpty(s)).ToList();
            if (pre.Distinct(StringComparer.Ordinal).Count() != pre.Count)
                throw new TradeRejectedException("道具无效");
            foreach (var id in pre)
            {
                if (!MatchItems.IsPreGameInfo(id)) throw new TradeRejectedException("该道具本局不可用");
                if (!normalized.TryGetValue(id, out var carried) || carried <= 0)
                    throw new TradeRejectedException("携带道具不足，无法开赛");
            }
            if (pre.Count > MatchItems.MaxUsesPerMatch) throw new TradeRejectedException("已达每局使用上限");
            if (j.Coins < MultiplayerRules.EntryFee) throw new TradeRejectedException("鱼币不足");
            // Pre-game info items are consumed at Commit, one carried copy per listed preInfo id.
            foreach (var id in pre)
            {
                int stock = j.Multiplayer.Items.TryGetValue(id, out var owned) ? owned : 0;
                if (stock <= 0) throw new TradeRejectedException("该道具持有不足");
                if (stock - 1 == 0) j.Multiplayer.Items.Remove(id);
                else j.Multiplayer.Items[id] = stock - 1;
            }
            fee = MultiplayerRules.EntryFee;
            j.Coins -= fee;
            AddTransaction(j, "mp_entry", key, -fee, 0, "");
            int seq = 0;
            foreach (var id in pre)
                AddTransaction(j, "mp_use", $"{key}:pre:{seq++}", 0, 0, id);
            return true;
        }, false, code => error = code);
        return new(ok, ok ? fee : 0, ok ? "" : (error.Length > 0 ? error : "存档未就绪"));
    }

    // Pre-start cancellation / Commit timeout: refund entry fee and restore consumed pre-game info items.
    public TradeResult CancelMatchCommit(Guid matchId, IReadOnlyCollection<string> preInfo)
    {
        string key = MatchKey(matchId);
        if (key.Length == 0) return new(false, 0, "对局数据异常");
        string error = "";
        long refunded = 0;
        bool ok = Change(j =>
        {
            if (IsSettled(j, key) || HasTransaction(j, "mp_prize", key) || HasTransaction(j, "mp_refund", key))
            {
                refunded = 0;
                return true;
            }
            if (!HasTransaction(j, "mp_entry", key)) throw new TradeRejectedException("对局数据异常");
            j.Coins = j.Coins > long.MaxValue - MultiplayerRules.EntryFee
                ? long.MaxValue : j.Coins + MultiplayerRules.EntryFee;
            RestoreItems(j, preInfo);
            refunded = MultiplayerRules.EntryFee;
            AddTransaction(j, "mp_refund", key, MultiplayerRules.EntryFee, 0, "");
            MarkSettled(j, key);
            return true;
        }, false, code => error = code);
        return new(ok, refunded, ok ? "" : (error.Length > 0 ? error : "存档未就绪"));
    }

    // Local accepted in-match item use: consumes one carried copy from inventory, idempotent by matchId+seq.
    public TradeResult ConsumeMatchItem(Guid matchId, int seq, string itemId)
    {
        string key = MatchKey(matchId);
        if (key.Length == 0 || seq < 0 || !MatchItems.IsValidId(itemId))
            return new(false, 0, "道具无效");
        string roundId = $"{key}:{seq}";
        string error = "";
        bool ok = Change(j =>
        {
            if (HasTransaction(j, "mp_use", roundId)) return true;
            j.Multiplayer ??= new();
            j.Multiplayer.Items ??= new(StringComparer.Ordinal);
            int stock = j.Multiplayer.Items.TryGetValue(itemId, out var owned) ? owned : 0;
            if (stock <= 0) throw new TradeRejectedException("该道具持有不足");
            if (stock - 1 == 0) j.Multiplayer.Items.Remove(itemId);
            else j.Multiplayer.Items[itemId] = stock - 1;
            AddTransaction(j, "mp_use", roundId, 0, 0, itemId);
            return true;
        }, false, code => error = code);
        return new(ok, 0, ok ? "" : (error.Length > 0 ? error : "存档未就绪"));
    }

    // Final payout + local history/stats. Idempotent per matchId. prize is computed by host MatchResult.
    public TradeResult SettleMatch(Guid matchId, string siteId, int durationMinutes, int opponentCount, int rank,
        long score, int bestCatchGrams, long prize)
    {
        string key = MatchKey(matchId);
        if (key.Length == 0) return new(false, 0, "对局数据异常");
        prize = Math.Max(0, prize);
        string error = "";
        long paid = 0;
        bool ok = Change(j =>
        {
            if (IsSettled(j, key) || HasTransaction(j, "mp_prize", key) ||
                j.Multiplayer?.History?.Any(h => h.MatchId == key) == true)
            {
                paid = 0;
                return true;
            }
            if (!HasTransaction(j, "mp_entry", key)) throw new TradeRejectedException("对局数据异常");
            j.Multiplayer ??= new();
            j.Multiplayer.Stats ??= new();
            j.Multiplayer.History ??= [];
            var config = new MatchConfig(siteId, durationMinutes).Normalized();
            if (prize > 0)
            {
                j.Coins = j.Coins > long.MaxValue - prize ? long.MaxValue : j.Coins + prize;
                AddTransaction(j, "mp_prize", key, prize, 0, "");
            }
            paid = prize;
            var stats = j.Multiplayer.Stats;
            stats.Matches = Math.Min(1_000_000_000, stats.Matches + 1);
            if (rank == 1) stats.Wins = Math.Min(stats.Matches, stats.Wins + 1);
            stats.TotalScore = Math.Clamp(stats.TotalScore + Math.Max(0, score), 0, 1_000_000_000_000_000L);
            stats.BestScore = Math.Max(stats.BestScore, Math.Max(0, score));
            stats.BestCatchGrams = Math.Max(stats.BestCatchGrams, Math.Max(0, bestCatchGrams));
            j.Multiplayer.History.Add(new MatchHistoryEntry(key, DateTimeOffset.Now, config.SiteId,
                config.DurationMinutes, Math.Clamp(opponentCount, 1, 3), Math.Clamp(rank, 1, 4), Math.Max(0, score),
                MultiplayerRules.EntryFee, prize));
            if (j.Multiplayer.History.Count > 50)
                j.Multiplayer.History.RemoveRange(0, j.Multiplayer.History.Count - 50);
            MarkSettled(j, key);
            return true;
        }, false, code => error = code);
        return new(ok, paid, ok ? "" : (error.Length > 0 ? error : "存档未就绪"));
    }

    // Voided/aborted match: refund the entry fee for a player still present. Forfeited players never call this.
    public TradeResult RefundMatch(Guid matchId)
    {
        string key = MatchKey(matchId);
        if (key.Length == 0) return new(false, 0, "对局数据异常");
        string error = "";
        long refunded = 0;
        bool ok = Change(j =>
        {
            if (HasTransaction(j, "mp_prize", key) || IsSettled(j, key) ||
                HasTransaction(j, "mp_refund", key))
            {
                refunded = 0;
                return true;
            }
            if (!HasTransaction(j, "mp_entry", key)) throw new TradeRejectedException("对局数据异常");
            j.Coins = j.Coins > long.MaxValue - MultiplayerRules.EntryFee
                ? long.MaxValue : j.Coins + MultiplayerRules.EntryFee;
            refunded = MultiplayerRules.EntryFee;
            AddTransaction(j, "mp_refund", key, MultiplayerRules.EntryFee, 0, "");
            MarkSettled(j, key);
            return true;
        }, false, code => error = code);
        return new(ok, refunded, ok ? "" : (error.Length > 0 ? error : "存档未就绪"));
    }
}
