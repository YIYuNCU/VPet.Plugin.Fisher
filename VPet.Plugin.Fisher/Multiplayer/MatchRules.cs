using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Security.Cryptography;

namespace VPet.Plugin.Fisher;

internal sealed record MatchConfig(string SiteId, int DurationMinutes)
{
    public static readonly int[] AllowedDurations = [3, 5, 7, 10];
    public static readonly string[] AllowedSites = ["lake", "creek", "coast"];

    public static MatchConfig Default => new("lake", 3);

    public bool Valid => AllowedSites.Contains(SiteId) && AllowedDurations.Contains(DurationMinutes);

    public MatchConfig Normalized()
    {
        string site = AllowedSites.Contains(SiteId) ? SiteId : "lake";
        int duration = AllowedDurations.Contains(DurationMinutes) ? DurationMinutes : 3;
        return new(site, duration);
    }
}

// Frozen match water snapshot broadcast in MatchStart. All clients use the same water.
internal sealed record MatchWater(int Hour, int Weather, bool HighTide, bool DawnDusk)
{
    public Waters ToWaters(string siteId, ContentSnapshot content)
    {
        var water = new Waters(siteId, MatchRules.MatchBait.Id, Weather, DawnDusk, HighTide) { Hour = Hour };
        var site = content?.SiteAt(siteId);
        return site != null ? water with { SiteDef = site } : water;
    }

    public static MatchWater Capture(string siteId, DateTime local)
    {
        var w = Waters.At(siteId, MatchRules.MatchBait.Id, local);
        return new MatchWater(w.Hour, w.Weather, w.HighTide, w.DawnOrDusk);
    }
}

// Shared local loadout draft so the online hub backpack and the visitor-tab room edit the same selection.
internal sealed class MatchLoadoutDraft
{
    public Dictionary<string, int> Loadout { get; } = new(StringComparer.Ordinal);
    public List<string> PreInfo { get; } = [];
    public int Count => Loadout.Where(p => p.Value > 0).Sum(p => p.Value);

    public string Add(string itemId, int stock)
    {
        if (Count >= MatchItems.MaxLoadout) return "携带栏已满";
        int carried = Loadout.TryGetValue(itemId ?? "", out var n) ? n : 0;
        if (carried >= MatchItems.MaxLoadout) return "最多携带 5 枚道具";
        if (stock <= carried) return "该道具持有不足";
        Loadout[itemId] = carried + 1;
        return "";
    }

    public string Remove(string itemId)
    {
        if (string.IsNullOrEmpty(itemId) || !Loadout.TryGetValue(itemId, out var count) || count <= 0)
            return "该道具持有不足";
        int preCount = PreInfo.Count(x => x == itemId);
        if (count - 1 == 0)
        {
            Loadout.Remove(itemId);
            PreInfo.RemoveAll(x => x == itemId);
        }
        else
        {
            Loadout[itemId] = count - 1;
            if (preCount > count - 1) PreInfo.Remove(itemId);
        }
        return "";
    }

    public void Clear()
    {
        Loadout.Clear();
        PreInfo.Clear();
    }

    public string TogglePreInfo(string itemId)
    {
        if (!MatchItems.IsPreGameInfo(itemId)) return "该道具本局不可用";
        int carried = Loadout.TryGetValue(itemId, out var count) ? count : 0;
        if (PreInfo.Contains(itemId))
        {
            PreInfo.RemoveAll(x => x == itemId);
        }
        else
        {
            if (carried <= PreInfo.Count(x => x == itemId)) return "该道具持有不足";
            if (PreInfo.Count >= MatchItems.MaxUsesPerMatch) return "已达每局使用上限";
            PreInfo.Add(itemId);
        }
        return "";
    }

    // Drop stale/oversized entries after inventory changes (match item consumption, save reload, etc.).
    public void Prune(Func<string, int> stockOf)
    {
        if (stockOf == null) return;
        int remainingSlots = MatchItems.MaxLoadout;
        foreach (string id in Loadout.Keys.ToList())
        {
            int count = Loadout[id];
            if (!MatchItems.IsValidId(id) || count <= 0)
            {
                Loadout.Remove(id);
                continue;
            }
            int allowed = Math.Min(Math.Min(count, Math.Max(0, stockOf(id))), remainingSlots);
            if (allowed <= 0)
            {
                Loadout.Remove(id);
                continue;
            }
            if (allowed != count) Loadout[id] = allowed;
            remainingSlots -= allowed;
        }
        var keptPre = new List<string>();
        var perItem = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (string id in PreInfo)
        {
            int allowed = Loadout.TryGetValue(id, out var carried) ? carried : 0;
            int already = perItem.GetValueOrDefault(id);
            if (!MatchItems.IsPreGameInfo(id) || already >= allowed ||
                keptPre.Count >= MatchItems.MaxUsesPerMatch)
                continue;
            keptPre.Add(id);
            perItem[id] = already + 1;
        }
        PreInfo.Clear();
        PreInfo.AddRange(keptPre);
    }
}

internal sealed record MatchMember(ulong Id, string Name, bool Ready, int LoadoutCount, bool IsHost,
    bool Spectator = false);

internal sealed record MatchSeat(ulong Id, string Name, int Seat);

internal sealed record MatchCastOutcome(FishDef Fish, int Grams, long Score, bool Valid);

internal sealed record MatchStanding(ulong Id, long Score, int BestGrams, long BestScore, long ReachedAtMs);

internal sealed record MatchRankEntry(ulong Id, int Rank, long Score, int BestGrams, long BestScore);

internal sealed record MatchSettlement(MatchRankEntry[] Rankings, ulong[] WinnerIds, long Pot, long Payout,
    long Recycled, long PayoutEach);

// 1.1.0 multiplayer constants and pure host-authoritative rules.
internal static class MultiplayerRules
{
    public const int ProtocolVersion = 1;
    public const int MinPlayers = 2;
    public const int MaxPlayers = 4;
    public const int EntryFee = 50;
    public const int RulesVersion = 1;
    public const int CountdownMs = 3_000;
    public const int CommitDeadlineMs = 8_000;
    public const int SnapshotIntervalMs = 1_000;
    public const string UnlockChapterId = StoryCatalog.Ch2Id;

    public static bool IsUnlocked(Journal journal, bool fixture = false) =>
        fixture || StoryEngine.ChapterCompleted(journal, UnlockChapterId);

    public static bool IsUnlocked(SettlementService service) =>
        service != null && (service.Fixture || StoryEngine.ChapterCompleted(service.Journal, UnlockChapterId));

    public static long Pot(int players) => (long)EntryFee * Math.Clamp(players, MinPlayers, MaxPlayers);

    public static int WinnerSharePercent(int players) => players switch
    {
        <= 2 => 90,
        <= 3 => 85,
        _ => 80
    };

    public static long WinnerPool(int players) =>
        players <= 0 ? 0 : Pot(players) * WinnerSharePercent(players) / 100;

    public static long Recycled(int players) => players <= 0 ? 0 : Pot(players) - WinnerPool(players);

    public static bool ValidItemId(string id) => MatchItems.IsValidId(id);
}

internal static class MatchRules
{
    public const double WaitMin = 6;
    public const double WaitMax = 14;
    public const double DirectBiteChance = 0.16;
    public const double NibbleLambda = 0.14;
    public const int MaxNibbles = 8;
    public const double UnhookBase = 20;
    public const double RecoverRate = 10;
    public const double ShallowPenalty = 18;
    public const double BarSpeed = 1.08;
    public const double ScoreBonusCap = 0.60;

    public static readonly RodDef MatchRod = new("mp:rod", new("赛事临时的钓竿"), null, 20)
    {
        Builtin = true, MaxDurability = 1_000_000, RepairPrice = 0, Price = 0, Purchasable = false
    };

    public static readonly BaitDef MatchBait = new("mp:bait", new("赛事临时的鱼饵"), null, 1.0,
        ImmutableDictionary<string, double>.Empty)
    {
        Builtin = true, UsesPerPortion = 1, Price = 0, FreeRefill = false, Infinite = true, Purchasable = false
    };

    // Fixed arena profile. Mode stays Custom so no story/hard/nightmare weight or quality modifiers apply;
    // FishingRound receives this profile explicitly.
    public static readonly FishingModeProfile Profile = new(
        FishingMode.Custom,
        WaitMin, WaitMax, UnhookBase, RecoverRate, MaxNibbles, DirectBiteChance, NibbleLambda, ShallowPenalty,
        CoinMultiplier: 1m, XpMultiplier: 0, AllowsAutoFishing: false, BarSpeed, WeatherOdds.Default);

    public static long GenerateSeed()
    {
        Span<byte> bytes = stackalloc byte[8];
        RandomNumberGenerator.Fill(bytes);
        return BitConverter.ToInt64(bytes);
    }

    public static Pool PoolFor(ContentSnapshot content, Waters water)
    {
        if (content == null) return new(Fit.Empty, []);
        var candidates = content.At(water.SiteId)
            .Where(f => f.Builtin && f.Rank is >= 0 and <= 4)
            .ToArray();
        return BaitResolver.Filter(candidates, MatchBait, water);
    }

    public static MatchCastOutcome ResolveCast(ContentSnapshot content, MatchConfig config, MatchWater water,
        long seed, int castIndex, double castPower)
    {
        if (content == null || config == null || !config.Valid || water == null || castIndex < 0)
            return new MatchCastOutcome(null, 0, 0, false);
        var site = content.SiteAt(config.SiteId);
        if (site == null) return new MatchCastOutcome(null, 0, 0, false);
        double power = Math.Clamp(double.IsFinite(castPower) ? castPower : 0.5, 0, 1);
        var waters = water.ToWaters(config.SiteId, content);
        var pool = PoolFor(content, waters);
        var round = new FishingRound();
        var rng = MatchRandom.ForCast(seed, castIndex);
        round.Cast(content, waters, MatchRod, pool, rng, false, Waters.LandingFromPower(power), null, true, power,
            null, false, Profile);
        if (round.Target == null || round.State is not (Phase.Waiting or Phase.Bite or Phase.Fighting or Phase.Caught
                or Phase.Escaped or Phase.Broken or Phase.Retrieved or Phase.NoBite))
            return new MatchCastOutcome(null, 0, 0, false);
        return new MatchCastOutcome(round.Target, round.Grams, BaseScore(round.Target, round.Grams), true);
    }

    public static long BaseScore(FishDef fish, int grams) =>
        fish == null ? 0 : Economy.Price(fish, grams, shiny: false, origin: FishOrigin.Manual,
            modeMultiplier: 1m, endgameMultiplier: 1m);

    public static long FinalScore(long baseScore, double economicBonus, double acc3Bonus)
    {
        if (baseScore <= 0) return 0;
        double bonus = Math.Clamp(economicBonus + acc3Bonus, 0, ScoreBonusCap);
        return (long)Math.Floor(baseScore * (decimal)(1.0 + bonus));
    }

    public static long FinalScore(long baseScore, double totalBonus) => FinalScore(baseScore, totalBonus, 0);

    public static long MaybeLowerBaseFromReport(FishDef fish, int grams, string speciesId)
    {
        if (fish == null || grams < fish.Min || grams > fish.Max) return -1;
        if (!string.Equals(fish.SaveId, speciesId, StringComparison.Ordinal)) return -1;
        return BaseScore(fish, grams);
    }

    public static MatchSettlement Settle(IEnumerable<MatchStanding> standings, int participantCount)
    {
        var active = (standings ?? []).Where(s => s != null).ToList();
        int players = Math.Clamp(participantCount <= 0 ? active.Count : participantCount,
            MultiplayerRules.MinPlayers, MultiplayerRules.MaxPlayers);
        var ordered = active
            .OrderByDescending(s => s.Score)
            .ThenByDescending(s => s.BestGrams)
            .ThenByDescending(s => s.BestScore)
            .ThenBy(s => s.ReachedAtMs)
            .ThenBy(s => s.Id)
            .ToList();
        var rankings = new List<MatchRankEntry>();
        static bool Same(MatchStanding a, MatchStanding b) =>
            a.Score == b.Score && a.BestGrams == b.BestGrams && a.BestScore == b.BestScore &&
            a.ReachedAtMs == b.ReachedAtMs;
        for (int i = 0; i < ordered.Count; i++)
        {
            int rank = i + 1;
            if (i > 0 && Same(ordered[i], ordered[i - 1]))
                rank = rankings[i - 1].Rank;
            rankings.Add(new MatchRankEntry(ordered[i].Id, rank, ordered[i].Score, ordered[i].BestGrams,
                ordered[i].BestScore));
        }
        var winners = rankings.Where(r => r.Rank == 1).Select(r => r.Id).ToArray();
        long pot = MultiplayerRules.Pot(players);
        long winnerPool = MultiplayerRules.WinnerPool(players);
        long each = winners.Length == 0 ? 0 : winnerPool / winners.Length;
        long payout = each * winners.Length;
        return new MatchSettlement([.. rankings], winners, pot, payout, pot - payout, each);
    }
}

// Deterministic SplitMix64 random source for a single cast. Never shares state with System.Random.
internal sealed class MatchRandom : Random
{
    const ulong Gamma = 0x9E3779B97F4A7C15UL;
    readonly ulong initialState;
    ulong state;

    public MatchRandom(long matchSeed, int castIndex)
    {
        initialState = unchecked((ulong)matchSeed + (ulong)(uint)castIndex * Gamma);
        state = initialState;
    }

    public static MatchRandom ForCast(long matchSeed, int castIndex) => new(matchSeed, castIndex);

    public ulong NextUInt64()
    {
        unchecked
        {
            state += Gamma;
            ulong z = state;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }
    }

    public override int Next() => (int)(NextUInt64() & 0x7FFFFFFF);
    public override int Next(int maxValue) =>
        maxValue <= 0 ? 0 : (int)(NextUInt64() % (ulong)maxValue);
    public override int Next(int minValue, int maxValue)
    {
        if (maxValue <= minValue) return minValue;
        return minValue + (int)(NextUInt64() % (ulong)(maxValue - minValue));
    }
    public override double NextDouble() => (NextUInt64() >> 11) * (1.0 / (1UL << 53));
    public override void NextBytes(byte[] buffer)
    {
        if (buffer == null) return;
        for (int i = 0; i < buffer.Length; i++) buffer[i] = (byte)(NextUInt64() >> 56);
    }
    public override void NextBytes(Span<byte> buffer)
    {
        for (int i = 0; i < buffer.Length; i++) buffer[i] = (byte)(NextUInt64() >> 56);
    }
    public override float NextSingle() => (float)((NextUInt64() >> 40) * (1.0 / (1UL << 24)));
}
