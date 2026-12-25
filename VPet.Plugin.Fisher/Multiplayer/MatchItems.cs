using System;
using System.Collections.Generic;
using System.Linq;

namespace VPet.Plugin.Fisher;

internal enum MatchItemCategory { Defense, Interference, Acceleration, Information, Economy }
internal enum MatchItemTarget { Self, Opponent, All }

internal sealed record MatchItemDef(string Id, MatchItemCategory Category, int Price, MatchItemTarget Target,
    int DurationMs, bool PreGame = false)
{
    public string Family => MatchItems.Family(Id);
    public string NameKey => MatchItemTexts.Name(Id);
    public string DescriptionKey => MatchItemTexts.Description(Id);
}

// 5 categories, 25 consumable items. Numeric values mirror docs/1.1.0/multiplayer-fishing.md §4.2.
internal static class MatchItems
{
    public const int MaxLoadout = 5;
    public const int MaxUsesPerMatch = 3;
    public const int SharedCooldownMs = 15_000;
    public const int MaxInf4Uses = 1;
    public const int Inf4DelayMs = 3_000;
    public const int MaxStockPerItem = 99;

    public static readonly MatchItemDef[] All =
    [
        new("DEF-1", MatchItemCategory.Defense, 12, MatchItemTarget.Self, 0),
        new("DEF-2a", MatchItemCategory.Defense, 8, MatchItemTarget.Self, 10_000),
        new("DEF-2b", MatchItemCategory.Defense, 14, MatchItemTarget.Self, 30_000),
        new("DEF-2c", MatchItemCategory.Defense, 22, MatchItemTarget.Self, 60_000),
        new("DEF-3a", MatchItemCategory.Defense, 25, MatchItemTarget.Self, 10_000),
        new("DEF-3b", MatchItemCategory.Defense, 10, MatchItemTarget.Self, 10_000),
        new("INT-1a", MatchItemCategory.Interference, 5, MatchItemTarget.Opponent, 12_000),
        new("INT-1b", MatchItemCategory.Interference, 7, MatchItemTarget.Opponent, 12_000),
        new("INT-1c", MatchItemCategory.Interference, 9, MatchItemTarget.Opponent, 12_000),
        new("INT-2a", MatchItemCategory.Interference, 6, MatchItemTarget.Opponent, 10_000),
        new("INT-2b", MatchItemCategory.Interference, 9, MatchItemTarget.Opponent, 10_000),
        new("INT-2c", MatchItemCategory.Interference, 12, MatchItemTarget.Opponent, 10_000),
        new("INT-3", MatchItemCategory.Interference, 12, MatchItemTarget.Opponent, 8_000),
        new("ACC-1", MatchItemCategory.Acceleration, 8, MatchItemTarget.Self, 12_000),
        new("ACC-2", MatchItemCategory.Acceleration, 10, MatchItemTarget.Self, 10_000),
        new("ACC-3", MatchItemCategory.Acceleration, 15, MatchItemTarget.Self, 8_000),
        new("INF-1", MatchItemCategory.Information, 6, MatchItemTarget.Opponent, int.MaxValue),
        new("INF-2", MatchItemCategory.Information, 12, MatchItemTarget.All, int.MaxValue, true),
        new("INF-3", MatchItemCategory.Information, 18, MatchItemTarget.All, int.MaxValue, true),
        new("INF-4a", MatchItemCategory.Information, 10, MatchItemTarget.Self, 10_000),
        new("INF-4b", MatchItemCategory.Information, 18, MatchItemTarget.Self, 30_000),
        new("INF-4c", MatchItemCategory.Information, 28, MatchItemTarget.Self, 60_000),
        new("ECO-1", MatchItemCategory.Economy, 6, MatchItemTarget.Self, 0),
        new("ECO-2", MatchItemCategory.Economy, 12, MatchItemTarget.Self, 25_000),
        new("ECO-3", MatchItemCategory.Economy, 18, MatchItemTarget.Self, 15_000)
    ];

    static readonly Dictionary<string, MatchItemDef> ById = All.ToDictionary(i => i.Id, StringComparer.Ordinal);

    public static MatchItemDef Get(string id) =>
        id != null && ById.TryGetValue(id, out var def) ? def : null;

    public static bool IsValidId(string id) => Get(id) != null;

    public static string Family(string id) => id switch
    {
        null => "",
        "DEF-1" => "DEF-1",
        "DEF-2a" or "DEF-2b" or "DEF-2c" => "DEF-2",
        "DEF-3a" or "DEF-3b" => "DEF-3",
        "INT-1a" or "INT-1b" or "INT-1c" => "INT-1",
        "INT-2a" or "INT-2b" or "INT-2c" => "INT-2",
        "INT-3" => "INT-3",
        "ACC-1" or "ACC-2" or "ACC-3" => "ACC",
        "INF-1" => "INF-1",
        "INF-2" => "INF-2",
        "INF-3" => "INF-3",
        "INF-4a" or "INF-4b" or "INF-4c" => "INF-4",
        "ECO-1" or "ECO-2" or "ECO-3" => "ECO",
        _ => id
    };

    public static bool IsDefense(string id) => Get(id)?.Category == MatchItemCategory.Defense;
    public static bool IsInterference(string id) => Get(id)?.Category == MatchItemCategory.Interference;
    public static bool IsAcceleration(string id) => Get(id)?.Category == MatchItemCategory.Acceleration;
    public static bool IsEconomy(string id) => Get(id)?.Category == MatchItemCategory.Economy;
    public static bool IsInformation(string id) => Get(id)?.Category == MatchItemCategory.Information;
    public static bool IsInf4(string id) => id is "INF-4a" or "INF-4b" or "INF-4c";
    public static bool IsPreGameInfo(string id) => id is "INF-2" or "INF-3";

    public static double WaitSpeedDelta(string id) => id switch
    {
        "INT-1a" => -0.10, "INT-1b" => -0.15, "INT-1c" => -0.20,
        "DEF-3b" => -0.15,
        "ACC-1" => 0.35,
        "ECO-2" => -0.15,
        _ => 0
    };

    public static double TensionDelta(string id) => id switch
    {
        "DEF-3a" or "DEF-3b" => -0.15,
        "INT-2a" => 0.10, "INT-2b" => 0.15, "INT-2c" => 0.20,
        "ACC-2" => 0.20, "ACC-3" => 0.35,
        "ECO-3" => 0.25,
        _ => 0
    };

    public static double UnhookDelta(string id) => id switch
    {
        "DEF-3a" or "DEF-3b" => -0.35,
        "INT-2a" => 0.10, "INT-2b" => 0.15, "INT-2c" => 0.20,
        "ACC-2" => 0.15, "ACC-3" => 0.30,
        "ECO-1" => 0.15, "ECO-2" => 0.15, "ECO-3" => 0.25,
        _ => 0
    };

    public static double StaminaDrainBonus(string id) => id switch
    {
        "ACC-2" => 0.30,
        "ACC-3" => 0.50,
        _ => 0
    };

    public static double MaxStaminaPenalty(string id) => id switch
    {
        "ECO-1" or "ECO-2" => 0.15,
        _ => 0
    };

    public static double ScoreBonus(string id) => id switch
    {
        "ACC-3" => 0.10,
        "ECO-1" => 0.20, "ECO-2" => 0.30, "ECO-3" => 0.50,
        _ => 0
    };

    public static double ReactionMultiplier(string id) => id switch
    {
        "ACC-1" => 0.80,
        "ACC-3" => 0.90,
        "ECO-3" => 0.85,
        _ => 1.0
    };

    public static double IntDurationMultiplier(string id) => id == "ACC-1" ? 1.25 : 1.0;

    public static double PayoutRankWaitDelta(IEnumerable<string> activeIds)
    {
        double int1 = 0, other = 0;
        foreach (var id in activeIds ?? [])
        {
            if (id is "INT-1a" or "INT-1b" or "INT-1c") int1 += WaitSpeedDelta(id);
            else other += WaitSpeedDelta(id);
        }
        return Math.Max(-0.20, int1) + other;
    }
}

internal sealed class ActiveMatchEffect
{
    public MatchItemDef Def { get; init; }
    public string ItemId { get; init; }
    public string Family { get; init; }
    public long AppliedAtMs { get; init; }
    public long ExpiresAtMs { get; init; } = long.MaxValue;
    public bool NextCast { get; init; }
    public int CastIndex { get; init; } = -1;
    public bool Shield { get; init; }
    public bool SlowOnly { get; init; }
    public bool IsPreGame { get; init; }
    public int SourceSeq { get; init; }
}

internal sealed class PendingInterference
{
    public MatchItemDef Def { get; init; }
    public ulong ActorId { get; init; }
    public int SourceSeq { get; init; }
    public long ResolveAtMs { get; init; }
    public long DurationMs { get; init; }
    public bool Canceled { get; set; }
}

internal readonly record struct MatchEffects(
    double WaitSpeedDelta,
    double TensionDelta,
    double UnhookDelta,
    double StaminaDrainMult,
    double MaxStaminaMult,
    double ScoreBonus,
    double ReactionMult,
    double IntDurationMult,
    bool HideHints,
    double SlackGraceSeconds)
{
    public static MatchEffects Neutral => new(0, 0, 0, 1, 1, 0, 1, 1, false, 0.5);
    public double WaitSpeedMultiplier => Math.Max(0.10, 1.0 + WaitSpeedDelta);
    public double TensionMultiplier => Math.Max(0.10, 1.0 + TensionDelta);
    public double UnhookMultiplier => Math.Max(0.05, 1.0 + UnhookDelta);
}

internal sealed class MatchItemPlayerState
{
    public ulong PlayerId { get; init; }
    public Dictionary<string, int> Loadout { get; init; } = new(StringComparer.Ordinal);
    public HashSet<string> PreInfo { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, int> UsedByItem { get; } = new(StringComparer.Ordinal);
    public List<ActiveMatchEffect> Effects { get; } = [];
    public PendingInterference Pending { get; set; }
    public int UsesUsed { get; set; }
    public int Inf4Uses { get; set; }
    public long LastUseAtMs { get; set; } = long.MinValue;
    public bool Active { get; set; } = true;

    public int TotalCarried => Loadout.Values.Sum();
    public int UsesLeft => Math.Max(0, MatchItems.MaxUsesPerMatch - UsesUsed);
    public int Remaining(string itemId)
    {
        if (string.IsNullOrEmpty(itemId)) return 0;
        Loadout.TryGetValue(itemId, out var carried);
        UsedByItem.TryGetValue(itemId, out var used);
        return Math.Max(0, carried - used);
    }

    public void Initialize(long nowMs)
    {
        Effects.Clear();
        UsedByItem.Clear();
        UsesUsed = 0;
        Inf4Uses = 0;
        LastUseAtMs = long.MinValue;
        Pending = null;
        Active = true;
        foreach (var pair in Loadout)
        {
            if (pair.Value <= 0) continue;
            UsedByItem[pair.Key] = 0;
        }
        // Pre-game information items (INF-2/INF-3) occupy one loadout slot and one use, and are
        // consumed at Commit, before the first cast.
        foreach (var id in PreInfo)
        {
            var def = MatchItems.Get(id);
            if (def == null || !MatchItems.IsPreGameInfo(id) || Remaining(id) <= 0) continue;
            UsedByItem[id] = UsedByItem.TryGetValue(id, out var used) ? used + 1 : 1;
            UsesUsed = Math.Min(MatchItems.MaxUsesPerMatch, UsesUsed + 1);
            Effects.Add(new ActiveMatchEffect
            {
                Def = def, ItemId = id, Family = def.Family, AppliedAtMs = nowMs, ExpiresAtMs = long.MaxValue,
                IsPreGame = true
            });
        }
    }

    public void Purge(long nowMs, int currentCastIndex = -1)
    {
        Effects.RemoveAll(e =>
        {
            if (e.Shield && e.ExpiresAtMs <= nowMs) return true;
            if (!e.NextCast && e.ExpiresAtMs <= nowMs) return true;
            // A one-shot ECO-1 belongs to the current or next cast only; once that cast ends it is removed
            // explicitly by RemoveNextCastEffect. An unassigned one-shot stays until the cast starts.
            return false;
        });
        if (Pending != null && Pending.Canceled) Pending = null;
    }

    public string UseRejection(string itemId, long nowMs)
    {
        var def = MatchItems.Get(itemId);
        if (def == null) return "道具无效";
        if (!Loadout.ContainsKey(itemId)) return "该道具本局不可用";
        if (MatchItems.IsPreGameInfo(itemId)) return "该道具本局已不可用";
        if (Remaining(itemId) <= 0) return "该道具持有不足";
        if (UsesUsed >= MatchItems.MaxUsesPerMatch) return "已达每局使用上限";
        if (MatchItems.IsInf4(itemId) && Inf4Uses >= MatchItems.MaxInf4Uses) return "该道具本局已不可用";
        if (LastUseAtMs != long.MinValue && nowMs - LastUseAtMs < MatchItems.SharedCooldownMs)
            return "共享冷却中";
        return "";
    }

    public void RecordUse(string itemId, long nowMs)
    {
        UsedByItem[itemId] = (UsedByItem.TryGetValue(itemId, out var used) ? used : 0) + 1;
        UsesUsed++;
        if (MatchItems.IsInf4(itemId)) Inf4Uses++;
        LastUseAtMs = nowMs;
    }

    public void RemoveFamily(string family)
    {
        Effects.RemoveAll(e => e.Family == family && !e.IsPreGame);
    }

    public void RemoveCategory(MatchItemCategory category)
    {
        Effects.RemoveAll(e => e.Def?.Category == category && !e.IsPreGame);
    }

    public void RemoveNextCastEffect()
    {
        Effects.RemoveAll(e => e.NextCast);
    }

    public bool AssignNextCast(int castIndex)
    {
        bool changed = false;
        foreach (var effect in Effects)
        {
            if (!effect.NextCast || effect.CastIndex >= 0) continue;
            // ECO-1 is created per cast via clone below; the template is kept only until assigned.
            changed = true;
        }
        if (changed)
        {
            var next = Effects.Where(e => e.NextCast && e.CastIndex < 0).ToList();
            Effects.RemoveAll(e => e.NextCast && e.CastIndex < 0);
            foreach (var effect in next)
            {
                Effects.Add(new ActiveMatchEffect
                {
                    Def = effect.Def, ItemId = effect.ItemId, Family = effect.Family, AppliedAtMs = effect.AppliedAtMs,
                    ExpiresAtMs = long.MaxValue, NextCast = true, CastIndex = castIndex, SourceSeq = effect.SourceSeq
                });
            }
        }
        return changed;
    }

    public ActiveMatchEffect ActiveShield(long nowMs)
    {
        Purge(nowMs);
        return Effects.FirstOrDefault(e => e.Shield);
    }

    public bool ConsumeShield(long nowMs)
    {
        var shield = ActiveShield(nowMs);
        if (shield == null) return false;
        Effects.Remove(shield);
        return true;
    }

    public bool TriggerInf4(long nowMs)
    {
        Purge(nowMs);
        var effect = Effects.LastOrDefault(e => e.Family == "INF-4");
        if (effect == null || effect.ExpiresAtMs <= nowMs) return false;
        Effects.Remove(effect);
        return true;
    }

    public bool HasActiveInf4(long nowMs)
    {
        Purge(nowMs);
        return Effects.Any(e => e.Family == "INF-4" && e.ExpiresAtMs > nowMs);
    }

    public void ClearInterference()
    {
        Effects.RemoveAll(e => e.Def?.Category == MatchItemCategory.Interference);
        if (Pending != null) Pending.Canceled = true;
    }

    public void AddEffect(MatchItemDef def, string itemId, long nowMs, long durationMs, bool nextCast = false,
        int castIndex = -1, int sourceSeq = 0, bool isPreGame = false, bool shield = false)
    {
        long expires = durationMs >= int.MaxValue - 1 || durationMs < 0
            ? long.MaxValue
            : nowMs + durationMs;
        if (itemId == "DEF-3b")
        {
            // The positive DEF-3 share (slack/tension/unhook) and the DEF-3b wait slowdown refresh
            // independently: using DEF-3a refreshes the positive part without clearing the slowdown.
            Effects.Add(new ActiveMatchEffect
            {
                Def = def, ItemId = itemId, Family = "DEF-3", AppliedAtMs = nowMs, ExpiresAtMs = expires,
                SourceSeq = sourceSeq, IsPreGame = isPreGame
            });
            Effects.Add(new ActiveMatchEffect
            {
                Def = def, ItemId = itemId, Family = "DEF-3b-slow", AppliedAtMs = nowMs, ExpiresAtMs = expires,
                SourceSeq = sourceSeq, SlowOnly = true
            });
            return;
        }
        Effects.Add(new ActiveMatchEffect
        {
            Def = def, ItemId = itemId, Family = MatchItems.Family(itemId), AppliedAtMs = nowMs,
            ExpiresAtMs = expires, NextCast = nextCast, CastIndex = castIndex, SourceSeq = sourceSeq,
            IsPreGame = isPreGame, Shield = shield
        });
    }

    public MatchEffects BuildEffects(long nowMs, int castIndex = -1)
    {
        Purge(nowMs);
        double wait = 0, tension = 0, unhook = 0, drain = 0, maxStamina = 0, score = 0;
        double reaction = 1, intDuration = 1;
        bool hide = false;
        double slack = 0.5;
        double int1 = 0;
        foreach (var effect in Effects)
        {
            if (effect.IsPreGame) continue;
            if (effect.NextCast && effect.CastIndex >= 0 && castIndex >= 0 && effect.CastIndex != castIndex) continue;
            if (effect.NextCast && effect.CastIndex < 0) continue;
            var id = effect.ItemId;
            if (effect.SlowOnly)
            {
                wait += MatchItems.WaitSpeedDelta(id);
                continue;
            }
            if (id is "INT-1a" or "INT-1b" or "INT-1c") int1 += MatchItems.WaitSpeedDelta(id);
            else if (id != "DEF-3b") wait += MatchItems.WaitSpeedDelta(id);
            tension += MatchItems.TensionDelta(id);
            unhook += MatchItems.UnhookDelta(id);
            drain += MatchItems.StaminaDrainBonus(id);
            maxStamina += MatchItems.MaxStaminaPenalty(id);
            score += MatchItems.ScoreBonus(id);
            reaction *= MatchItems.ReactionMultiplier(id);
            intDuration = Math.Max(intDuration, MatchItems.IntDurationMultiplier(id));
            if (id == "INT-3") hide = true;
            if (id is "DEF-3a" or "DEF-3b") slack = 0.8;
        }
        wait += Math.Max(-0.20, int1);
        return new MatchEffects(wait, tension, unhook, 1 + drain, 1 + maxStamina, score,
            Math.Max(0.20, reaction), intDuration, hide, slack);
    }

    public IReadOnlyList<ActiveMatchEffect> VisibleEffects(long nowMs)
    {
        Purge(nowMs);
        return Effects.Where(e => !e.IsPreGame).ToList();
    }
}
