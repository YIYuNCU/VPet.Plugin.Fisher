using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace VPet.Plugin.Fisher;

internal static class MatchMessageTypes
{
    public const int ChannelMin = -135099;
    public const int ChannelMax = -135001;
    public const int Hello = -135001;
    public const int RoomState = -135002;
    public const int Ready = -135003;
    public const int Prepare = -135004;
    public const int PrepareAck = -135005;
    public const int Commit = -135006;
    public const int CommitAck = -135007;
    public const int MatchStart = -135008;
    public const int CastReport = -135009;
    public const int CatchReport = -135010;
    public const int ItemUse = -135011;
    public const int ItemApplied = -135012;
    public const int InfoReveal = -135013;
    public const int ScoreSnapshot = -135014;
    public const int Forfeit = -135015;
    public const int MatchResult = -135016;
    public const int MatchCancel = -135017;
    public const int Heartbeat = -135018;
    public const int Notice = -135019;
    public const int ResyncRequest = -135020;

    public static bool IsMatchChannel(int type) => type is >= ChannelMin and <= ChannelMax;
}

internal sealed class HelloMsg
{
    public int V { get; set; } = MultiplayerRules.ProtocolVersion;
    public string Mid { get; set; } = "";
    public string Name { get; set; } = "";
    public string ModVersion { get; set; } = "";
}

internal sealed class RoomConfigDto
{
    public string SiteId { get; set; } = "lake";
    public int Duration { get; set; } = 3;
    public MatchConfig ToConfig() => new MatchConfig(SiteId, Duration).Normalized();
    public static RoomConfigDto From(MatchConfig config) =>
        new() { SiteId = config.SiteId, Duration = config.DurationMinutes };
}

internal sealed class RoomMemberDto
{
    public ulong Id { get; set; }
    public string Name { get; set; } = "";
    public bool Ready { get; set; }
    public int LoadoutCount { get; set; }
    public bool Spectator { get; set; }
    public bool Connected { get; set; } = true;
}

internal sealed class RoomStateMsg
{
    public int V { get; set; } = MultiplayerRules.ProtocolVersion;
    public int RoomVer { get; set; }
    public string Phase { get; set; } = "lobby";
    public RoomConfigDto Config { get; set; } = new();
    public RoomMemberDto[] Members { get; set; } = [];
    public bool Busy { get; set; }
    public ulong HostId { get; set; }
    public string ActiveMatchId { get; set; } = "";
}

internal sealed class ReadyMsg
{
    public int V { get; set; } = MultiplayerRules.ProtocolVersion;
    public string Mid { get; set; } = "";
    public bool Ready { get; set; }
    public string[] Loadout { get; set; } = [];
    public string[] PreInfo { get; set; } = [];
}

internal sealed class PlayerSeatDto
{
    public ulong Id { get; set; }
    public string Name { get; set; } = "";
    public int Seat { get; set; }
}

internal sealed class PrepareMsg
{
    public int V { get; set; } = MultiplayerRules.ProtocolVersion;
    public string MatchId { get; set; } = "";
    public RoomConfigDto Config { get; set; } = new();
    public long Seed { get; set; }
    public PlayerSeatDto[] Players { get; set; } = [];
}

internal sealed class PrepareAckMsg
{
    public int V { get; set; } = MultiplayerRules.ProtocolVersion;
    public string MatchId { get; set; } = "";
    public bool Ok { get; set; }
    public string Reason { get; set; } = "";
}

internal sealed class CommitMsg
{
    public int V { get; set; } = MultiplayerRules.ProtocolVersion;
    public string MatchId { get; set; } = "";
    public long StartDeadlineMs { get; set; }
}

internal sealed class CommitAckMsg
{
    public int V { get; set; } = MultiplayerRules.ProtocolVersion;
    public string MatchId { get; set; } = "";
    public bool Ok { get; set; }
    public string Reason { get; set; } = "";
}

internal sealed class WaterDto
{
    public int Hour { get; set; } = 12;
    public int Weather { get; set; }
    public bool HighTide { get; set; }
    public bool DawnDusk { get; set; }
    public MatchWater ToWater() => new(Hour, Weather, HighTide, DawnDusk);
    public static WaterDto From(MatchWater water) => new()
    {
        Hour = water.Hour, Weather = water.Weather, HighTide = water.HighTide, DawnDusk = water.DawnDusk
    };
}

internal sealed class MatchStartMsg
{
    public int V { get; set; } = MultiplayerRules.ProtocolVersion;
    public string MatchId { get; set; } = "";
    public long Seed { get; set; }
    public RoomConfigDto Config { get; set; } = new();
    public WaterDto Water { get; set; } = new();
    public long StartAtLocalMs { get; set; }
    public int RulesVersion { get; set; } = MultiplayerRules.RulesVersion;
    public PlayerSeatDto[] Players { get; set; } = [];
}

internal sealed class CastReportMsg
{
    public int V { get; set; } = MultiplayerRules.ProtocolVersion;
    public string Mid { get; set; } = "";
    public int CastIndex { get; set; }
    public double CastPower { get; set; } = 0.5;
    public int Landing { get; set; } = (int)VPet.Plugin.Fisher.Landing.Mid;
}

internal sealed class CatchReportMsg
{
    public int V { get; set; } = MultiplayerRules.ProtocolVersion;
    public string Mid { get; set; } = "";
    public int CastIndex { get; set; }
    public bool Caught { get; set; }
    public string SpeciesId { get; set; } = "";
    public int Grams { get; set; }
    public long ElapsedMs { get; set; }
    public long Score { get; set; }
}

internal sealed class ItemUseMsg
{
    public int V { get; set; } = MultiplayerRules.ProtocolVersion;
    public string Mid { get; set; } = "";
    public int Seq { get; set; }
    public string ItemId { get; set; } = "";
    public ulong TargetId { get; set; }
    public int CastIndex { get; set; } = -1;
    public long AtMs { get; set; }
}

internal sealed class ItemAppliedMsg
{
    public int V { get; set; } = MultiplayerRules.ProtocolVersion;
    public string Mid { get; set; } = "";
    public int Seq { get; set; }
    public ulong ActorId { get; set; }
    public string ItemId { get; set; } = "";
    public ulong TargetId { get; set; }
    public long AtMs { get; set; }
    public long ExpiresAtMs { get; set; }
    public bool Accepted { get; set; }
    public string Reason { get; set; } = "";
    public int PendingMs { get; set; }
    public long ResolveAtMs { get; set; }
    public bool Consumed { get; set; }
    public int CastIndex { get; set; } = -1;
}

internal sealed class RevealItemDto
{
    public string ItemId { get; set; } = "";
    public bool Used { get; set; }
    public int Remaining { get; set; }
}

internal sealed class RevealTargetDto
{
    public ulong Id { get; set; }
    public RevealItemDto[] Items { get; set; } = [];
    public string[] UsedNeutral { get; set; } = [];
    public string[] ActiveAccel { get; set; } = [];
    public int UsesLeft { get; set; }
}

internal sealed class InfoRevealMsg
{
    public int V { get; set; } = MultiplayerRules.ProtocolVersion;
    public string Mid { get; set; } = "";
    public string RevealKind { get; set; } = "scope";
    public RevealTargetDto[] Targets { get; set; } = [];
}

internal sealed class ScoreEntryDto
{
    public ulong Id { get; set; }
    public long Score { get; set; }
    public int Catches { get; set; }
    public string Status { get; set; } = "waiting";
    public string[] Active { get; set; } = [];
    public int UsesLeft { get; set; }
    public int BestGrams { get; set; }
    public long BestScore { get; set; }
    public bool Connected { get; set; } = true;
}

internal sealed class ScoreSnapshotMsg
{
    public int V { get; set; } = MultiplayerRules.ProtocolVersion;
    public string Mid { get; set; } = "";
    public long RemainingMs { get; set; }
    public ScoreEntryDto[] Scores { get; set; } = [];
    public string Phase { get; set; } = "running";
}

internal sealed class ForfeitMsg
{
    public int V { get; set; } = MultiplayerRules.ProtocolVersion;
    public string Mid { get; set; } = "";
    public ulong PlayerId { get; set; }
    public string Reason { get; set; } = "";
}

internal sealed class RankingDto
{
    public ulong Id { get; set; }
    public int Rank { get; set; }
    public long Score { get; set; }
    public int BestGrams { get; set; }
    public long BestScore { get; set; }
}

internal sealed class MatchResultMsg
{
    public int V { get; set; } = MultiplayerRules.ProtocolVersion;
    public string Mid { get; set; } = "";
    public RankingDto[] Rankings { get; set; } = [];
    public ulong WinnerId { get; set; }
    public ulong[] WinnerIds { get; set; } = [];
    public long Pot { get; set; }
    public long Payout { get; set; }
    public long PayoutEach { get; set; }
    public long Recycled { get; set; }
    public string Reason { get; set; } = "";
}

internal sealed class MatchCancelMsg
{
    public int V { get; set; } = MultiplayerRules.ProtocolVersion;
    public string Mid { get; set; } = "";
    public string Reason { get; set; } = "";
}

internal sealed class HeartbeatMsg
{
    public int V { get; set; } = MultiplayerRules.ProtocolVersion;
    public string Mid { get; set; } = "";
    public long T { get; set; }
    public long RemainingMs { get; set; }
    public string Status { get; set; } = "";
    public string Phase { get; set; } = "";
}

internal sealed class NoticeMsg
{
    public int V { get; set; } = MultiplayerRules.ProtocolVersion;
    public string Mid { get; set; } = "";
    public string Kind { get; set; } = "";
    public ulong ActorId { get; set; }
    public string TextKey { get; set; } = "";
    public string[] Args { get; set; } = [];
}

internal sealed class ResyncRequestMsg
{
    public int V { get; set; } = MultiplayerRules.ProtocolVersion;
    public string Mid { get; set; } = "";
}

internal sealed class MatchPacket
{
    public int Type { get; set; }
    public string Content { get; set; } = "";
    public ulong To { get; set; }
}

internal static class MatchProtocol
{
    public const int MaxContentBytes = 1024;

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        WriteIndented = false,
        // Keep CJK player names compact so the worst-case 4-player room/snapshot packets stay under 1 KB.
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static string Serialize<T>(T message) => JsonSerializer.Serialize(message, Json);

    public static bool TryDeserialize<T>(string content, out T message, out string error) where T : class
    {
        message = null;
        error = "";
        try
        {
            if (string.IsNullOrWhiteSpace(content)) { error = "empty"; return false; }
            if (System.Text.Encoding.UTF8.GetByteCount(content) > MaxContentBytes * 4)
            {
                error = "too_large";
                return false;
            }
            using (var doc = JsonDocument.Parse(content))
            {
                if (doc.RootElement.ValueKind != JsonValueKind.Object) { error = "not_object"; return false; }
                if (doc.RootElement.TryGetProperty("v", out var v) &&
                    (!v.TryGetInt32(out var version) || version != MultiplayerRules.ProtocolVersion))
                {
                    error = "protocol_version";
                    return false;
                }
            }
            message = JsonSerializer.Deserialize<T>(content, Json);
            return message != null;
        }
        catch (JsonException)
        {
            error = "json";
            return false;
        }
    }

    public static bool TryDecode(int type, string content, out object decoded, out string error)
    {
        decoded = null;
        error = "";
        if (!MatchMessageTypes.IsMatchChannel(type)) { error = "channel"; return false; }
        try
        {
            switch (type)
            {
                case MatchMessageTypes.Hello:
                    if (!TryDeserialize<HelloMsg>(content, out var hello, out error)) return false;
                    decoded = hello; return true;
                case MatchMessageTypes.RoomState:
                    if (!TryDeserialize<RoomStateMsg>(content, out var room, out error)) return false;
                    decoded = room; return true;
                case MatchMessageTypes.Ready:
                    if (!TryDeserialize<ReadyMsg>(content, out var ready, out error)) return false;
                    decoded = ready; return true;
                case MatchMessageTypes.Prepare:
                    if (!TryDeserialize<PrepareMsg>(content, out var prepare, out error)) return false;
                    decoded = prepare; return true;
                case MatchMessageTypes.PrepareAck:
                    if (!TryDeserialize<PrepareAckMsg>(content, out var prepareAck, out error)) return false;
                    decoded = prepareAck; return true;
                case MatchMessageTypes.Commit:
                    if (!TryDeserialize<CommitMsg>(content, out var commit, out error)) return false;
                    decoded = commit; return true;
                case MatchMessageTypes.CommitAck:
                    if (!TryDeserialize<CommitAckMsg>(content, out var commitAck, out error)) return false;
                    decoded = commitAck; return true;
                case MatchMessageTypes.MatchStart:
                    if (!TryDeserialize<MatchStartMsg>(content, out var start, out error)) return false;
                    decoded = start; return true;
                case MatchMessageTypes.CastReport:
                    if (!TryDeserialize<CastReportMsg>(content, out var cast, out error)) return false;
                    decoded = cast; return true;
                case MatchMessageTypes.CatchReport:
                    if (!TryDeserialize<CatchReportMsg>(content, out var catchReport, out error)) return false;
                    decoded = catchReport; return true;
                case MatchMessageTypes.ItemUse:
                    if (!TryDeserialize<ItemUseMsg>(content, out var use, out error)) return false;
                    decoded = use; return true;
                case MatchMessageTypes.ItemApplied:
                    if (!TryDeserialize<ItemAppliedMsg>(content, out var applied, out error)) return false;
                    decoded = applied; return true;
                case MatchMessageTypes.InfoReveal:
                    if (!TryDeserialize<InfoRevealMsg>(content, out var reveal, out error)) return false;
                    decoded = reveal; return true;
                case MatchMessageTypes.ScoreSnapshot:
                    if (!TryDeserialize<ScoreSnapshotMsg>(content, out var snapshot, out error)) return false;
                    decoded = snapshot; return true;
                case MatchMessageTypes.Forfeit:
                    if (!TryDeserialize<ForfeitMsg>(content, out var forfeit, out error)) return false;
                    decoded = forfeit; return true;
                case MatchMessageTypes.MatchResult:
                    if (!TryDeserialize<MatchResultMsg>(content, out var result, out error)) return false;
                    decoded = result; return true;
                case MatchMessageTypes.MatchCancel:
                    if (!TryDeserialize<MatchCancelMsg>(content, out var cancel, out error)) return false;
                    decoded = cancel; return true;
                case MatchMessageTypes.Heartbeat:
                    if (!TryDeserialize<HeartbeatMsg>(content, out var heartbeat, out error)) return false;
                    decoded = heartbeat; return true;
                case MatchMessageTypes.Notice:
                    if (!TryDeserialize<NoticeMsg>(content, out var notice, out error)) return false;
                    decoded = notice; return true;
                case MatchMessageTypes.ResyncRequest:
                    if (!TryDeserialize<ResyncRequestMsg>(content, out var resync, out error)) return false;
                    decoded = resync; return true;
                default:
                    error = "unknown";
                    return false;
            }
        }
        catch (JsonException)
        {
            error = "json";
            return false;
        }
    }
}

// Simple per-sender token bucket: at most 10 messages per second and max packet length.
internal sealed class MatchRateLimiter
{
    readonly int maxPerSecond;
    readonly Dictionary<ulong, Queue<long>> windows = new();
    public MatchRateLimiter(int maxPerSecond = 10) { this.maxPerSecond = maxPerSecond; }

    public bool Allow(ulong sender, long nowMs)
    {
        lock (windows)
        {
            if (!windows.TryGetValue(sender, out var queue))
                windows[sender] = queue = new Queue<long>();
            while (queue.Count > 0 && nowMs - queue.Peek() >= 1000) queue.Dequeue();
            if (queue.Count >= maxPerSecond) return false;
            queue.Enqueue(nowMs);
            if (windows.Count > 64)
            {
                var stale = windows.Where(p => p.Value.Count == 0 || nowMs - p.Value.Last() >= 5000)
                    .Select(p => p.Key).ToList();
                foreach (var key in stale) windows.Remove(key);
            }
            return true;
        }
    }

    public static bool ValidPacket(int type, string content, ulong to = 0)
    {
        if (!MatchMessageTypes.IsMatchChannel(type)) return false;
        if (content == null) return false;
        if (System.Text.Encoding.UTF8.GetByteCount(content) > MatchProtocol.MaxContentBytes) return false;
        return true;
    }
}
