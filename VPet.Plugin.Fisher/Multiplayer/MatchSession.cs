using System;
using System.Collections.Generic;
using System.Linq;

namespace VPet.Plugin.Fisher;

internal sealed record MatchEventItem(string Kind, string TextKey, params string[] Args);

internal sealed class MatchPlayerView
{
    public ulong Id { get; init; }
    public string Name { get; set; } = "";
    public int Seat { get; set; }
    public long Score { get; set; }
    public int Catches { get; set; }
    public string Status { get; set; } = "waiting";
    public int UsesLeft { get; set; } = MatchItems.MaxUsesPerMatch;
    public int BestGrams { get; set; }
    public long BestScore { get; set; }
    public bool Connected { get; set; } = true;
    public string[] Active { get; set; } = [];
    public bool IsSelf { get; set; }
}

// Local match simulation: deterministic per-cast fishing round, item state mirror, score display and
// outbound reports. Network sending is delegated to MatchRoom through Outbound.
internal sealed class MatchSession
{
    readonly Func<ContentSnapshot> content;
    readonly Func<long> clock;
    readonly MatchStartMsg start;
    readonly MatchConfig config;
    readonly MatchWater waterData;
    readonly Waters waters;
    long anchorRemainingMs;
    long anchorAtMs;
    long startAtLocalMs;
    int nextItemSeq;
    bool castReported;

    public string MatchId => start.MatchId;
    public long Seed => start.Seed;
    public MatchConfig Config => config;
    public MatchWater Water => waterData;
    public Waters Waters => waters;
    public long StartAtLocalMs => startAtLocalMs;
    public long Now => clock();
    public FishingRound Round { get; private set; } = new();
    public int CastIndex { get; private set; } = -1;
    public int ActiveCastIndex { get; private set; } = -1;
    public long Score { get; private set; }
    public int Catches { get; private set; }
    public int BestGrams { get; private set; }
    public long BestScore { get; private set; }
    public long ReachedAtMs { get; private set; }
    public bool Finished { get; private set; }
    public bool Canceled { get; private set; }
    public string CancelReason { get; private set; } = "";
    public MatchResultMsg Result { get; private set; }
    public bool CountdownDone => Now >= startAtLocalMs;
    public long CountdownRemainingMs => Math.Max(0, startAtLocalMs - Now);
    public bool Running => !Finished && !Canceled && CountdownDone;
    public long RemainingMs => Finished || Canceled ? 0 :
        Math.Max(0, anchorRemainingMs - Math.Max(0, Now - Math.Max(anchorAtMs, startAtLocalMs)));
    public MatchItemPlayerState LocalItems { get; }
    public IReadOnlyDictionary<string, int> Loadout => LocalItems.Loadout;
    public IReadOnlyCollection<string> PreInfo => LocalItems.PreInfo;
    public IReadOnlyList<MatchPlayerView> Players => playerList;
    public IReadOnlyList<MatchEventItem> Events => events;
    public IReadOnlyList<InfoRevealMsg> Reveals => reveals;
    public string LastNotice { get; private set; } = "";
    public long LastCatchGain { get; private set; }
    public string LastCatchName { get; private set; } = "";
    public int LastCatchGrams { get; private set; }
    public bool LocalForfeited { get; private set; }
    public int LastAcceptedSeq { get; private set; } = -1;

    readonly List<MatchPlayerView> playerList = [];
    readonly List<MatchEventItem> events = [];
    readonly List<InfoRevealMsg> reveals = [];
    readonly Dictionary<ulong, bool> forfeited = [];

    public event Action<object> Outbound;
    public event Action Changed;

    public MatchSession(MatchStartMsg startMsg, Func<ContentSnapshot> contentProvider,
        IReadOnlyDictionary<string, int> loadout, IReadOnlyCollection<string> preInfo,
        ulong selfId = 0, Func<long> nowMs = null, string selfName = "")
    {
        start = startMsg ?? throw new ArgumentNullException(nameof(startMsg));
        this.selfId = selfId;
        content = contentProvider ?? (() => new ContentSnapshot(new([], [])));
        clock = nowMs ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        config = new MatchConfig(start.Config?.SiteId, start.Config?.Duration ?? 3).Normalized();
        waterData = start.Water?.ToWater() ?? new MatchWater(12, 0, false, false);
        var snapshot = content();
        waters = waterData.ToWaters(config.SiteId, snapshot);
        startAtLocalMs = start.StartAtLocalMs > 0 ? start.StartAtLocalMs : Now + MultiplayerRules.CountdownMs;
        anchorRemainingMs = config.DurationMinutes * 60_000L;
        anchorAtMs = startAtLocalMs;
        LocalItems = new MatchItemPlayerState
        {
            PlayerId = selfId,
            Loadout = new Dictionary<string, int>(loadout ?? new Dictionary<string, int>(), StringComparer.Ordinal),
            PreInfo = new HashSet<string>(preInfo ?? [], StringComparer.Ordinal)
        };
        LocalItems.Initialize(Now);
        foreach (var seat in start.Players ?? [])
        {
            playerList.Add(new MatchPlayerView
            {
                Id = seat.Id, Name = TruncateName(seat.Name), Seat = seat.Seat, IsSelf = seat.Id == selfId,
                UsesLeft = MatchItems.MaxUsesPerMatch
            });
        }
        if (!playerList.Any(p => p.IsSelf))
        {
            playerList.Add(new MatchPlayerView
            {
                Id = selfId, Name = selfName, Seat = playerList.Count, IsSelf = true,
                UsesLeft = MatchItems.MaxUsesPerMatch
            });
        }
        playerList.Sort((a, b) => a.Seat.CompareTo(b.Seat));
    }

    public ulong selfId { get; set; }

    static string TruncateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "?";
        name = name.Replace("\r", "").Replace("\n", " ").Trim();
        return name.Length <= 24 ? name : name[..24];
    }

    MatchPlayerView SelfView => playerList.FirstOrDefault(p => p.IsSelf);
    MatchPlayerView ViewOf(ulong id) => playerList.FirstOrDefault(p => p.Id == id);

    public MatchEffects CurrentEffects() => LocalItems.BuildEffects(Now, ActiveCastIndex);

    public string UseRejection(string itemId, ulong targetId, long nowMs)
    {
        if (Finished || Canceled) return "状态不符";
        if (!CountdownDone) return "状态不符";
        var def = MatchItems.Get(itemId);
        if (def == null) return "道具无效";
        if (!LocalItems.Loadout.ContainsKey(itemId)) return "该道具本局不可用";
        if (MatchItems.IsPreGameInfo(itemId)) return "该道具本局已不可用";
        if (LocalItems.Remaining(itemId) <= 0) return "该道具持有不足";
        if (LocalItems.UsesUsed >= MatchItems.MaxUsesPerMatch) return "已达每局使用上限";
        if (MatchItems.IsInf4(itemId) && LocalItems.Inf4Uses >= MatchItems.MaxInf4Uses) return "该道具本局已不可用";
        if (LocalItems.LastUseAtMs != long.MinValue && nowMs - LocalItems.LastUseAtMs < MatchItems.SharedCooldownMs)
            return "共享冷却中";
        if (MatchItems.IsInf4(itemId) && LocalItems.Inf4Uses >= MatchItems.MaxInf4Uses) return "该道具本局已不可用";
        if (def.Target == MatchItemTarget.Opponent)
        {
            if (targetId == selfId) return "该道具不能用于自己";
            var target = ViewOf(targetId);
            if (target == null) return "目标无效";
            if (!target.Connected || forfeited.GetValueOrDefault(targetId)) return "目标已离线";
        }
        return "";
    }

    public bool BeginCast(double castPower)
    {
        if (Finished || Canceled || !CountdownDone) return false;
        if (RemainingMs <= 0) return false;
        if (Round.State != Phase.Ready)
        {
            if (Round.Active) return false;
            ResetRound();
        }
        double power = Math.Clamp(double.IsFinite(castPower) ? castPower : 0.5, 0, 1);
        CastIndex++;
        ActiveCastIndex = CastIndex;
        castReported = false;
        LocalItems.AssignNextCast(ActiveCastIndex);
        var effects = LocalItems.BuildEffects(Now, ActiveCastIndex);
        var snapshot = content();
        var pool = MatchRules.PoolFor(snapshot, waters);
        var rng = MatchRandom.ForCast(Seed, CastIndex);
        Round.Cast(snapshot, waters, MatchRules.MatchRod, pool, rng, false, Waters.LandingFromPower(power), null, true,
            power, null, false, MatchRules.Profile, effects);
        if (Round.Target == null || Round.State == Phase.Ready) return false;
        SetStatus("waiting");
        Outbound?.Invoke(new CastReportMsg
        {
            Mid = MatchId, CastIndex = CastIndex, CastPower = power, Landing = (int)Round.Landing
        });
        Changed?.Invoke();
        return true;
    }

    public void ResetRound()
    {
        Round = new FishingRound();
        ActiveCastIndex = -1;
        castReported = false;
        Changed?.Invoke();
    }

    public void Tick(double seconds, bool held)
    {
        if (Finished || Canceled || !CountdownDone) return;
        long now = Now;
        if (now >= startAtLocalMs + config.DurationMinutes * 60_000L && anchorAtMs <= startAtLocalMs)
            anchorRemainingMs = 0;
        if (RemainingMs <= 0)
        {
            if (Round.Active)
            {
                // A cast still in progress when the timer expires is voided without score.
                Round = new FishingRound();
                ActiveCastIndex = -1;
            }
            return;
        }
        if (!Round.Active) return;
        Round.SetMatchEffects(LocalItems.BuildEffects(now, ActiveCastIndex));
        var before = Round.State;
        Round.Tick(seconds, held, waters.Hour);
        if (before == Phase.Waiting && Round.State == Phase.Bite) SetStatus("bite");
        if (before == Phase.Bite && Round.State == Phase.Fighting) SetStatus("fighting");
        if (Round.State == Phase.Caught && !castReported)
        {
            FinishCast(true);
            return;
        }
        if (!Round.Active && before is Phase.Waiting or Phase.Bite or Phase.Fighting or Phase.NoBite && !castReported)
        {
            FinishCast(false);
            return;
        }
        if (!Round.Active && Round.State == Phase.Retrieved && !castReported)
            FinishCast(false);
        Changed?.Invoke();
    }

    void FinishCast(bool caught)
    {
        castReported = true;
        long now = Now;
        int cast = ActiveCastIndex;
        string speciesId = Round.Target?.SaveId ?? "";
        int grams = Round.Grams;
        long gain = 0;
        if (caught && Round.Target != null && now <= startAtLocalMs + config.DurationMinutes * 60_000L && RemainingMs > 0)
        {
            var effects = LocalItems.BuildEffects(now, cast);
            gain = MatchRules.FinalScore(MatchRules.BaseScore(Round.Target, grams), effects.ScoreBonus, 0);
            if (gain > 0)
            {
                Score += gain;
                Catches++;
                if (grams > BestGrams) BestGrams = grams;
                if (gain > BestScore) BestScore = gain;
                ReachedAtMs = now;
            }
            LastCatchGain = gain;
            LastCatchName = Round.Target.Name?.Core ?? TruncateName(speciesId);
            LastCatchGrams = grams;
            SetStatus("caught");
            events.Add(new MatchEventItem("catch", "{c0} 上鱼了：{c1}，{c2} 克，+{c3} 分",
                SelfView?.Name ?? "", Tr(Round.Target.Name?.Core ?? speciesId), grams.ToString(), gain.ToString()));
        }
        else
        {
            LastCatchGain = 0;
            SetStatus("escaped");
            events.Add(new MatchEventItem("escape", "{c0} 脱钩了", SelfView?.Name ?? ""));
        }
        // One-shot ECO-1 expires when its cast resolves (success or failure).
        LocalItems.Effects.RemoveAll(e => e.NextCast && e.CastIndex == cast);
        Outbound?.Invoke(new CatchReportMsg
        {
            Mid = MatchId, CastIndex = cast, Caught = gain > 0 || (caught && Round.State == Phase.Caught),
            SpeciesId = speciesId, Grams = grams, ElapsedMs = Math.Max(0, now - startAtLocalMs), Score = gain
        });
        Changed?.Invoke();
    }

    void SetStatus(string status)
    {
        var self = SelfView;
        if (self != null) self.Status = status;
    }

    static string Tr(string key) => key ?? "";

    public string TryUseItem(string itemId, ulong targetId, long? atMs = null)
    {
        long now = atMs ?? Now;
        string rejection = UseRejection(itemId, targetId, now);
        if (rejection.Length > 0) return rejection;
        var def = MatchItems.Get(itemId);
        int seq = ++nextItemSeq;
        ulong effectiveTarget = def.Target == MatchItemTarget.Opponent ? targetId : selfId;
        Outbound?.Invoke(new ItemUseMsg
        {
            Mid = MatchId, Seq = seq, ItemId = itemId, TargetId = effectiveTarget,
            CastIndex = ActiveCastIndex, AtMs = now
        });
        return "";
    }

    public void ApplyItemApplied(ItemAppliedMsg msg)
    {
        if (msg == null || !string.Equals(msg.Mid, MatchId, StringComparison.Ordinal)) return;
        long now = Now;
        var def = MatchItems.Get(msg.ItemId);
        if (def == null) return;
        bool selfActor = msg.ActorId == selfId;
        bool selfTarget = msg.TargetId == selfId;
        if (LocalItems.Pending != null && LocalItems.Pending.ActorId == msg.ActorId &&
            LocalItems.Pending.SourceSeq == msg.Seq && msg.PendingMs == 0)
            LocalItems.Pending = null;
        if (selfActor && msg.Consumed && msg.Seq > LastAcceptedSeq)
        {
            LastAcceptedSeq = msg.Seq;
            LocalItems.RecordUse(msg.ItemId, msg.AtMs > 0 ? msg.AtMs : now);
        }
        if (selfActor && !msg.Consumed && !msg.Accepted && !string.IsNullOrEmpty(msg.Reason) &&
            msg.Reason is not ("inf4_cancel" or "inf4_resolve" or "shield"))
        {
            events.Add(new MatchEventItem("rejected", msg.Reason));
        }
        if (selfTarget && selfActor && msg.Accepted)
        {
            // INF-4 pending state: first INT is delayed 3 seconds and resolves with a second ItemApplied.
            if (msg.PendingMs > 0)
            {
                LocalItems.RemoveFamily("INF-4");
                LocalItems.Pending = new PendingInterference
                {
                    Def = def, ActorId = selfActor ? selfId : msg.ActorId, SourceSeq = msg.Seq,
                    ResolveAtMs = msg.ResolveAtMs
                };
                events.Add(new MatchEventItem("inf4Warning", "{c0} 正在预警：3 秒后受到干扰", SelfView?.Name ?? ""));
                Changed?.Invoke();
                return;
            }
            ApplyEffectMirror(msg, def, now);
        }
        else if (selfTarget && !selfActor && msg.Accepted && msg.PendingMs <= 0)
        {
            ApplyEffectMirror(msg, def, now);
        }
        else if (selfTarget && !selfActor && msg.Accepted && msg.PendingMs > 0)
        {
            LocalItems.RemoveFamily("INF-4");
            LocalItems.Pending = new PendingInterference
            {
                Def = def, ActorId = msg.ActorId, SourceSeq = msg.Seq, ResolveAtMs = msg.ResolveAtMs
            };
            events.Add(new MatchEventItem("inf4Warning", "{c0} 正在预警：3 秒后受到干扰", SelfView?.Name ?? ""));
        }
        if (selfTarget && msg.Reason == "shield")
        {
            LocalItems.ConsumeShield(now);
        }
        if (selfTarget && msg.Reason == "inf4_cancel")
        {
            LocalItems.Pending = null;
            events.Add(new MatchEventItem("inf4Cancel", "{c0} 抵消了待生效的干扰", SelfView?.Name ?? ""));
        }
        if (selfTarget && msg.Reason == "inf4_resolve" && LocalItems.Pending != null)
        {
            LocalItems.Pending = null;
        }
        Changed?.Invoke();
    }

    void ApplyEffectMirror(ItemAppliedMsg msg, MatchItemDef def, long now)
    {
        string id = msg.ItemId;
        long baseMs = msg.AtMs > 0 ? msg.AtMs : now;
        long duration = msg.ExpiresAtMs <= 0 ? def.DurationMs
            : (msg.ExpiresAtMs >= long.MaxValue - 1 ? int.MaxValue : Math.Max(0, msg.ExpiresAtMs - baseMs));
        if (id == "DEF-1")
        {
            LocalItems.ClearInterference();
            return;
        }
        if (MatchItems.IsInterference(id))
        {
            LocalItems.RemoveFamily(def.Family);
            if (def.Family == "INT-1") LocalItems.RemoveFamily("INT-1");
            LocalItems.AddEffect(def, id, baseMs, duration, sourceSeq: msg.Seq);
            return;
        }
        if (def.Category == MatchItemCategory.Defense)
        {
            LocalItems.RemoveFamily(def.Family);
            if (id == "DEF-3b") LocalItems.RemoveFamily("DEF-3b-slow");
            LocalItems.AddEffect(def, id, baseMs, duration, sourceSeq: msg.Seq, shield: def.Family == "DEF-2");
            return;
        }
        if (def.Category == MatchItemCategory.Acceleration)
        {
            LocalItems.RemoveCategory(MatchItemCategory.Acceleration);
            LocalItems.AddEffect(def, id, baseMs, duration, sourceSeq: msg.Seq);
            return;
        }
        if (def.Category == MatchItemCategory.Economy)
        {
            LocalItems.RemoveCategory(MatchItemCategory.Economy);
            bool nextCast = id == "ECO-1";
            LocalItems.AddEffect(def, id, baseMs, nextCast ? int.MaxValue : duration, nextCast: nextCast,
                castIndex: nextCast ? msg.CastIndex : -1, sourceSeq: msg.Seq);
            return;
        }
        if (MatchItems.IsInf4(id))
        {
            LocalItems.RemoveFamily("INF-4");
            LocalItems.AddEffect(def, id, baseMs, duration, sourceSeq: msg.Seq);
            return;
        }
        if (MatchItems.IsInformation(id))
        {
            LocalItems.AddEffect(def, id, baseMs, int.MaxValue, sourceSeq: msg.Seq);
        }
    }

    public void ApplyScoreSnapshot(ScoreSnapshotMsg msg)
    {
        if (msg == null || !string.Equals(msg.Mid, MatchId, StringComparison.Ordinal)) return;
        long now = Now;
        anchorRemainingMs = Math.Max(0, msg.RemainingMs);
        anchorAtMs = Math.Max(now, startAtLocalMs);
        foreach (var entry in msg.Scores ?? [])
        {
            var view = ViewOf(entry.Id);
            if (view == null) continue;
            view.Score = entry.Score;
            view.Catches = entry.Catches;
            view.Status = entry.Status ?? view.Status;
            view.Active = entry.Active ?? [];
            view.UsesLeft = entry.UsesLeft;
            view.BestGrams = entry.BestGrams;
            view.BestScore = entry.BestScore;
            view.Connected = entry.Connected;
            if (view.IsSelf)
            {
                Score = Math.Max(Score, entry.Score);
                Catches = Math.Max(Catches, entry.Catches);
                BestGrams = Math.Max(BestGrams, entry.BestGrams);
                BestScore = Math.Max(BestScore, entry.BestScore);
            }
        }
        if (msg.RemainingMs <= 0) SetStatus("finished");
        Changed?.Invoke();
    }

    public void ApplyHeartbeat(long remainingMs)
    {
        long now = Now;
        if (!Finished && !Canceled && CountdownDone && remainingMs >= 0)
        {
            anchorRemainingMs = remainingMs;
            anchorAtMs = now;
        }
        Changed?.Invoke();
    }

    public void ApplyForfeit(ForfeitMsg msg)
    {
        if (msg == null || !string.Equals(msg.Mid, MatchId, StringComparison.Ordinal)) return;
        forfeited[msg.PlayerId] = true;
        var view = ViewOf(msg.PlayerId);
        if (view != null)
        {
            view.Connected = false;
            view.Status = "offline";
        }
        if (msg.PlayerId == selfId) LocalForfeited = true;
        events.Add(new MatchEventItem("forfeit", "{c0} 断线了", view?.Name ?? ""));
        Changed?.Invoke();
    }

    public void ApplyReveal(InfoRevealMsg msg)
    {
        if (msg == null || !string.Equals(msg.Mid, MatchId, StringComparison.Ordinal)) return;
        reveals.Add(msg);
        events.Add(new MatchEventItem("reveal", "已揭示对手道具信息"));
        Changed?.Invoke();
    }

    public void ApplyResult(MatchResultMsg msg)
    {
        if (msg == null || !string.Equals(msg.Mid, MatchId, StringComparison.Ordinal)) return;
        Result = msg;
        Finished = true;
        SetStatus("finished");
        Changed?.Invoke();
    }

    public void ApplyCancel(MatchCancelMsg msg)
    {
        if (msg == null || !string.Equals(msg.Mid, MatchId, StringComparison.Ordinal)) return;
        Canceled = true;
        CancelReason = msg.Reason ?? "";
        SetStatus("offline");
        Changed?.Invoke();
    }

    public void AddNotice(NoticeMsg msg) => ApplyNotice(msg);

    public void ApplyNotice(NoticeMsg msg)
    {
        if (msg == null || !string.Equals(msg.Mid, MatchId, StringComparison.Ordinal)) return;
        LastNotice = msg.TextKey ?? "";
        if (!string.IsNullOrEmpty(msg.Kind))
        {
            if (msg.Kind == "inf4Cancel" && LocalItems.Pending != null)
                LocalItems.Pending = null;
            if (msg.Kind == "inf4Resolve" && LocalItems.Pending != null)
                LocalItems.Pending = null;
            events.Add(new MatchEventItem(msg.Kind, msg.TextKey ?? "", msg.Args ?? []));
        }
        Changed?.Invoke();
    }

    public ForfeitMsg MakeForfeit(string reason) => new()
    {
        Mid = MatchId, PlayerId = selfId, Reason = reason ?? ""
    };

    public string LocalStatus => SelfView?.Status ?? "waiting";
}
