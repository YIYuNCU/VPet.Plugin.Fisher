using System;
using System.Collections.Generic;
using System.Linq;
using VPet_Simulator.Windows.Interface;

namespace VPet.Plugin.Fisher;

internal enum RoomPhase { Lobby, Preparing, Committing, Running, Result }

internal sealed class MatchLobbyMember
{
    public ulong Id { get; init; }
    public string Name { get; set; } = "";
    public bool IsHost { get; set; }
    public bool IsSelf { get; set; }
    public bool Spectator { get; set; }
    public bool Ready { get; set; }
    public bool Connected { get; set; } = true;
    public Dictionary<string, int> Loadout { get; set; } = new(StringComparer.Ordinal);
    public List<string> PreInfo { get; set; } = [];
    public int LoadoutCount => Loadout?.Where(p => p.Value > 0).Sum(p => p.Value) ?? 0;
    public bool Prepared { get; set; }
    public bool PrepareOk { get; set; }
    public bool Committed { get; set; }
    public bool CommitOk { get; set; }
    public bool Forfeited { get; set; }
}

internal sealed class HostPlayerRuntime
{
    public ulong Id { get; init; }
    public string Name { get; init; } = "";
    public int Seat { get; init; }
    public MatchItemPlayerState Items { get; init; }
    public long Score { get; set; }
    public int Catches { get; set; }
    public long BestScore { get; set; }
    public int BestGrams { get; set; }
    public long ReachedAtMs { get; set; }
    public string Status { get; set; } = "waiting";
    public bool Connected { get; set; } = true;
    public bool Forfeited { get; set; }
    public int NextCastIndex { get; set; }
    public int LastCastIndex { get; set; } = -1;
    public MatchCastOutcome LastCast { get; set; }
    public bool LastCastResolved { get; set; } = true;
    public Dictionary<int, ItemAppliedMsg> ItemCache { get; } = [];
    public int LastItemSeq { get; set; }
    public long LastMessageAt { get; set; }
    public bool Active => Connected && !Forfeited;
}

internal sealed class HostMatchRuntime
{
    public string MatchId { get; init; } = "";
    public MatchConfig Config { get; init; } = MatchConfig.Default;
    public long Seed { get; init; }
    public MatchWater Water { get; init; } = new(12, 0, false, false);
    public long StartAtMs { get; init; }
    public long DeadlineMs { get; init; }
    public long LastSnapshotAtMs { get; set; }
    public List<HostPlayerRuntime> Players { get; init; } = [];
    public bool Ended { get; set; }
    public int ParticipantCount => Players.Count;
    public HostPlayerRuntime Find(ulong id) => Players.FirstOrDefault(p => p.Id == id);
}

// Room/message state machine. Host is authoritative for configuration, item effects, casts, scores and results.
// Works with the host VPet IMPWindows lobby interface; all P2P callbacks are marshalled through dispatch.
internal sealed class MatchRoom
{
    readonly IMPWindows window;
    readonly SettlementService settlement;
    readonly Func<ContentSnapshot> content;
    readonly Action<Action> dispatch;
    readonly Func<long> nowMs;
    readonly Func<long> seedFactory;
    readonly bool startTimer;
    readonly MatchLoadoutDraft loadoutDraft;
    readonly MatchRateLimiter rateLimiter = new(10);
    readonly List<MatchLobbyMember> members = [];
    readonly List<ulong> joinOrder = [];
    readonly HashSet<int> consumedLocalSeqs = [];
    readonly Dictionary<int, ItemAppliedMsg> localAppliedCache = [];
    System.Threading.Timer timer;
    bool attached;
    bool detaching;
    int roomVer;
    long lastHostMessageAt;
    long lastHelloAt;
    long commitDeadlineMs;
    long lastResyncAt;
    string pendingPrepareId = "";
    HostMatchRuntime hostMatch;
    MatchResultMsg lastMatchResult;
    MatchLobbyMember SelfMember => members.FirstOrDefault(m => m.Id == selfId);
    Dictionary<string, int> localLoadoutInternal => loadoutDraft.Loadout;
    List<string> localPreInfoInternal => loadoutDraft.PreInfo;

    public ulong selfId { get; private set; }
    public string SelfName { get; private set; } = "";
    public bool IsHost => window.IsHost;
    public RoomPhase Phase { get; private set; } = RoomPhase.Lobby;
    public MatchConfig Config { get; private set; } = MatchConfig.Default;
    public RoomStateMsg RoomSnapshot { get; private set; }
    public IReadOnlyList<MatchLobbyMember> Members => members;
    public IReadOnlyList<ulong> JoinOrder => joinOrder;
    public IReadOnlyDictionary<string, int> LocalLoadout => localLoadoutInternal;
    public IReadOnlyList<string> LocalPreInfo => localPreInfoInternal;
    public int LocalLoadoutCount => localLoadoutInternal.Where(p => p.Value > 0).Sum(p => p.Value);
    public Journal LocalJournal => settlement.Journal;
    public int LocalItemStock(string itemId) => settlement.MatchItemStock(itemId);
    public void SetNoticeText(string text) => SetNotice(text ?? "");
    public MatchSession Session { get; private set; }
    public MatchResultMsg LastResult => Session?.Result;
    public string ActiveMatchId { get; private set; } = "";
    public string Notice { get; private set; } = "";
    public string NoticeArgs { get; private set; } = "";
    public bool Busy => Phase is RoomPhase.Preparing or RoomPhase.Committing or RoomPhase.Running;
    public bool InMatch => Phase is RoomPhase.Preparing or RoomPhase.Committing or RoomPhase.Running;
    long prepareDeadlineMs;
    public bool MultiplayerUnlocked => settlement != null && settlement.MultiplayerUnlocked;
    public bool IsHostOnly => IsHost;

    // Local flow flags for rollback.
    bool localCommitted;
    readonly List<string> localCommittedPreInfo = [];
    string localCommittedMatchId = "";

    public event Action Changed;
    public event Action<MatchSession> MatchStarted;
    public event Action<MatchSession, MatchResultMsg> MatchEnded;
    public event Action<MatchSession, MatchCancelMsg> MatchCanceled;
    public event Action CloseRequested;
    public event Action Detached;
    public event Action<string> Log;

    public MatchRoom(IMPWindows window, SettlementService settlement, Func<ContentSnapshot> content,
        Action<Action> dispatch = null, Func<long> nowMs = null, Func<long> seedFactory = null,
        bool startTimer = true, MatchLoadoutDraft loadoutDraft = null)
    {
        this.window = window ?? throw new ArgumentNullException(nameof(window));
        this.settlement = settlement ?? throw new ArgumentNullException(nameof(settlement));
        this.content = content ?? (() => new ContentSnapshot(new([], [])));
        this.dispatch = dispatch;
        this.nowMs = nowMs ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        this.seedFactory = seedFactory ?? MatchRules.GenerateSeed;
        this.startTimer = startTimer;
        this.loadoutDraft = loadoutDraft ?? new MatchLoadoutDraft();
        if (settlement.MultiplayerUnlocked)
            this.loadoutDraft.Prune(id => settlement.MatchItemStock(id));
    }

    long Now => nowMs();
    void Post(Action action)
    {
        if (action == null) return;
        if (dispatch != null) dispatch(action);
        else action();
    }

    void RaiseChanged() => Post(() => Changed?.Invoke());
    void AddLog(string text) => Post(() => Log?.Invoke(text ?? ""));

    public void Attach()
    {
        if (attached) return;
        attached = true;
        detaching = false;
        selfId = ResolveSelfId();
        SelfName = TruncateName(ResolveSelfName());
        EnsureMembersFromFriends();
        window.OnMemberJoined += HandleMemberJoined;
        window.OnMemberLeave += HandleMemberLeave;
        window.ReceivedMessage += HandleReceivedMessage;
        window.ClosingMutiPlayer += HandleClosing;
        if (startTimer)
            timer = new System.Threading.Timer(_ => Post(OnTimer), null, 100, 100);
        if (IsHost)
        {
            Phase = RoomPhase.Lobby;
            BroadcastRoomState();
        }
        else
        {
            Phase = RoomPhase.Lobby;
            SendHello();
        }
        RaiseChanged();
    }

    public void Detach()
    {
        if (!attached) return;
        detaching = true;
        try
        {
            if (InMatch || Phase == RoomPhase.Result)
            {
                if (IsHost) HostAbortMatch("host_closed");
                else if (Phase == RoomPhase.Running) ForfeitLocal("closed");
                else CancelLocalPreStart("host_closed");
            }
        }
        catch { }
        try { timer?.Dispose(); } catch { }
        timer = null;
        window.OnMemberJoined -= HandleMemberJoined;
        window.OnMemberLeave -= HandleMemberLeave;
        window.ReceivedMessage -= HandleReceivedMessage;
        window.ClosingMutiPlayer -= HandleClosing;
        try { window.IsGameRunning = false; } catch { }
        attached = false;
        CloseRequested?.Invoke();
        Detached?.Invoke();
    }

    ulong ResolveSelfId()
    {
        try
        {
            var me = window.Friends?.FirstOrDefault(f => f != null && f.IsMe);
            if (me != null && me.FriendID != 0) return me.FriendID;
            if (window.IsHost && window.HostID != 0) return window.HostID;
            if (window.HostID != 0 && window.Friends != null)
            {
                var host = window.Friends.FirstOrDefault(f => f != null && f.FriendID == window.HostID);
                if (host == null) return window.HostID;
            }
        }
        catch { }
        return 1;
    }

    string ResolveSelfName()
    {
        try
        {
            var me = window.Friends?.FirstOrDefault(f => f != null && f.IsMe);
            if (me != null && !string.IsNullOrWhiteSpace(me.Name)) return me.Name;
        }
        catch { }
        return "我";
    }

    static string TruncateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "?";
        name = name.Replace("\r", "").Replace("\n", " ").Trim();
        return name.Length <= 24 ? name : name[..24];
    }

    static string TruncateHelloName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "?";
        name = name.Replace("\r", "").Replace("\n", " ").Trim();
        return name.Length <= 24 ? name : name[..24];
    }

    public string SelfDisplayName => TruncateName(SelfName);

    void EnsureMembersFromFriends()
    {
        members.Clear();
        joinOrder.Clear();
        var hostId = window.HostID != 0 ? window.HostID : (IsHost ? selfId : 0);
        if (IsHost)
        {
            AddMember(selfId, SelfName, true);
        }
        else if (hostId != 0)
        {
            AddMember(hostId, "房主", true);
        }
        try
        {
            if (window.Friends != null)
            {
                foreach (var friend in window.Friends)
                {
                    if (friend == null || friend.FriendID == 0) continue;
                    if (!friend.IsMe && friend.LobbyID != window.LobbyID && window.LobbyID != 0) continue;
                    if (members.Any(m => m.Id == friend.FriendID)) continue;
                    AddMember(friend.FriendID, TruncateName(friend.Name), friend.FriendID == hostId || friend.IsMe && IsHost);
                }
            }
        }
        catch { }
        if (!IsHost && !members.Any(m => m.IsSelf))
            AddMember(selfId, SelfName, false);
        if (!members.Any(m => m.Id == selfId))
            AddMember(selfId, SelfName, IsHost);
        var selfMember = members.FirstOrDefault(m => m.Id == selfId);
        if (selfMember != null) selfMember.IsSelf = true;
        foreach (var member in members)
            member.IsHost = member.Id == hostId || (hostId == 0 && member.IsHost);
        // Host first, then join order.
        members.Sort((a, b) => (b.IsHost ? 1 : 0).CompareTo(a.IsHost ? 1 : 0));
    }

    void AddMember(ulong id, string name, bool isHost)
    {
        if (id == 0) return;
        if (members.Any(m => m.Id == id)) return;
        members.Add(new MatchLobbyMember
        {
            Id = id, Name = TruncateName(name), IsHost = isHost, IsSelf = id == selfId,
            Connected = true
        });
        if (!joinOrder.Contains(id)) joinOrder.Add(id);
    }

    public MatchLobbyMember Member(ulong id) => members.FirstOrDefault(m => m.Id == id);

    MatchLobbyMember EnsureRemoteMember(ulong id, string name = null)
    {
        var member = Member(id);
        if (member == null)
        {
            AddMember(id, name ?? "?", id == window.HostID);
            member = Member(id);
            RaiseChanged();
        }
        if (!string.IsNullOrWhiteSpace(name) && member.Name == "?") member.Name = TruncateName(name);
        return member;
    }

    // ---------- Lobby local operations ----------

    public void Refresh()
    {
        if (attached && !IsHost && Phase == RoomPhase.Lobby && Now - lastHelloAt > 3000)
            SendHello();
        RaiseChanged();
    }

    public void SetNotice(string key, params string[] args)
    {
        Notice = key ?? "";
        NoticeArgs = string.Join("|", args ?? []);
        RaiseChanged();
    }

    public void ClearNotice()
    {
        Notice = "";
        NoticeArgs = "";
        RaiseChanged();
    }

    public string SetHostConfig(string siteId, int durationMinutes)
    {
        if (!IsHost) return "状态不符";
        if (Phase != RoomPhase.Lobby) return "对局进行中";
        var next = new MatchConfig(siteId, durationMinutes);
        if (!next.Valid) return "对局数据异常";
        Config = next;
        BroadcastRoomState();
        return "";
    }

    public string AddToLoadout(string itemId)
    {
        if (Phase != RoomPhase.Lobby || IsLocalReady) return "准备阶段已结束";
        if (!settlement.MultiplayerUnlocked) return "未解锁多人对战";
        if (settlement.ReadOnly) return "存档只读，无法参与对局";
        var def = MatchItems.Get(itemId);
        if (def == null) return "道具无效";
        string added = loadoutDraft.Add(itemId, settlement.MatchItemStock(itemId));
        if (added.Length > 0) return added;
        SetNotice("道具已放入携带栏");
        return "";
    }

    public string RemoveFromLoadout(string itemId)
    {
        if (Phase != RoomPhase.Lobby || IsLocalReady) return "准备阶段已结束";
        string removed = loadoutDraft.Remove(itemId);
        if (removed.Length > 0) return removed;
        SetNotice("已从携带栏移除");
        return "";
    }

    public string ClearLoadout()
    {
        if (Phase != RoomPhase.Lobby || IsLocalReady) return "准备阶段已结束";
        loadoutDraft.Clear();
        SetNotice("已从携带栏移除");
        return "";
    }

    public string TogglePreInfo(string itemId)
    {
        if (Phase != RoomPhase.Lobby || IsLocalReady) return "准备阶段已结束";
        string toggled = loadoutDraft.TogglePreInfo(itemId);
        if (toggled.Length > 0) return toggled;
        RaiseChanged();
        return "";
    }

    public TradeResult BuyItem(string itemId, Guid? requestId = null)
    {
        if (Phase != RoomPhase.Lobby || IsLocalReady) return new(false, 0, "准备阶段已结束");
        if (!settlement.MultiplayerUnlocked) return new(false, 0, "未解锁多人对战");
        var result = settlement.BuyMatchItem(itemId, requestId);
        if (result.Ok)
        {
            SetNotice("已购买 {c0}", MatchItemTexts.Name(itemId));
        }
        else
        {
            SetNotice(result.Error);
        }
        RaiseChanged();
        return result;
    }

    public bool IsLocalReady => SelfMember?.Ready == true;

    public string ToggleLocalReady()
    {
        if (Phase != RoomPhase.Lobby) return "对局进行中";
        if (!settlement.MultiplayerUnlocked) return "未解锁多人对战";
        if (settlement.ReadOnly) return "存档只读，无法参与对局";
        bool next = !IsLocalReady;
        if (next)
        {
            var validation = ValidateLocalLoadout();
            if (validation.Length > 0) return validation;
        }
        var self = SelfMember;
        if (self == null) return "状态不符";
        if (IsHost)
        {
            self.Ready = next;
            self.Loadout = new Dictionary<string, int>(localLoadoutInternal, StringComparer.Ordinal);
            self.PreInfo = localPreInfoInternal.ToList();
            BroadcastRoomState();
            SetNotice(next ? "准备成功" : "已取消准备");
            return "";
        }
        var msg = new ReadyMsg
        {
            Mid = "",
            Ready = next,
            Loadout = ExpandLoadout(localLoadoutInternal),
            PreInfo = localPreInfoInternal.ToArray()
        };
        self.Ready = next;
        self.Loadout = new Dictionary<string, int>(localLoadoutInternal, StringComparer.Ordinal);
        self.PreInfo = localPreInfoInternal.ToList();
        SendToHost(MatchMessageTypes.Ready, msg);
        SetNotice(next ? "准备成功" : "已取消准备");
        return "";
    }

    string ValidateLocalLoadout()
    {
        int total = LocalLoadoutCount;
        if (total > MatchItems.MaxLoadout) return "最多携带 5 枚道具";
        foreach (var pair in localLoadoutInternal)
        {
            if (!MatchItems.IsValidId(pair.Key) || pair.Value < 0 || pair.Value > MatchItems.MaxLoadout)
                return "道具无效";
            if (settlement.MatchItemStock(pair.Key) < pair.Value) return "该道具持有不足";
        }
        foreach (var id in localPreInfoInternal.Distinct())
        {
            if (!MatchItems.IsPreGameInfo(id)) return "该道具本局不可用";
            int preCount = localPreInfoInternal.Count(x => x == id);
            int carried = localLoadoutInternal.TryGetValue(id, out var count) ? count : 0;
            if (carried <= 0 || preCount > carried) return "携带道具不足，无法开赛";
        }
        if (localPreInfoInternal.Count > MatchItems.MaxUsesPerMatch) return "已达每局使用上限";
        return "";
    }

    static string[] ExpandLoadout(IReadOnlyDictionary<string, int> loadout)
    {
        var list = new List<string>();
        if (loadout != null)
        {
            foreach (var pair in loadout)
                for (int i = 0; i < Math.Max(0, pair.Value) && list.Count < MatchItems.MaxLoadout; i++)
                    list.Add(pair.Key);
        }
        while (list.Count < MatchItems.MaxLoadout) list.Add("");
        return [.. list.Take(MatchItems.MaxLoadout)];
    }

    static Dictionary<string, int> CollapseLoadout(IEnumerable<string> loadout)
    {
        var dict = new Dictionary<string, int>(StringComparer.Ordinal);
        if (loadout == null) return dict;
        int total = 0;
        foreach (var id in loadout)
        {
            if (string.IsNullOrEmpty(id)) continue;
            if (!MatchItems.IsValidId(id) || total >= MatchItems.MaxLoadout) return null;
            total++;
            dict[id] = (dict.TryGetValue(id, out var count) ? count : 0) + 1;
        }
        return dict;
    }

    // ---------- Host start / prepare / commit ----------

    public List<MatchLobbyMember> Participants()
    {
        var ordered = members
            .Where(m => m.Connected && !m.Spectator)
            .OrderBy(m => m.IsHost ? 0 : 1)
            .ThenBy(m => { int i = joinOrder.IndexOf(m.Id); return i < 0 ? int.MaxValue : i; })
            .ThenBy(m => m.Id)
            .Take(MultiplayerRules.MaxPlayers)
            .ToList();
        // ensure self host is first
        if (IsHost)
        {
            var hostMember = ordered.FirstOrDefault(m => m.Id == selfId);
            if (hostMember == null)
            {
                hostMember = Member(selfId);
                if (hostMember != null) ordered.Insert(0, hostMember);
            }
            else
            {
                ordered.Remove(hostMember);
                ordered.Insert(0, hostMember);
            }
            if (ordered.Count > MultiplayerRules.MaxPlayers) ordered = ordered.Take(MultiplayerRules.MaxPlayers).ToList();
        }
        return ordered;
    }

    public bool CanStart(out string reason)
    {
        reason = "";
        if (!IsHost) { reason = "状态不符"; return false; }
        if (Phase != RoomPhase.Lobby) { reason = "对局进行中"; return false; }
        if (!settlement.MultiplayerUnlocked) { reason = "未解锁多人对战"; return false; }
        if (settlement.ReadOnly) { reason = "存档只读，无法参与对局"; return false; }
        if (window.IsGameRunning) { reason = "对局进行中"; return false; }
        if (!Config.Valid) { reason = "对局数据异常"; return false; }
        NormalizeLobbySpectators();
        var players = Participants();
        if (players.Count < MultiplayerRules.MinPlayers) { reason = "人数不足，至少需要 2 人"; return false; }
        if (players.Count > MultiplayerRules.MaxPlayers) { reason = "房间人数已满"; return false; }
        for (int i = 0; i < players.Count; i++)
        {
            var p = players[i];
            p.Spectator = false;
            if (p.Id != selfId && i >= MultiplayerRules.MaxPlayers) continue;
        }
        if (players.Any(p => !p.Ready)) { reason = "未准备不能开始"; return false; }
        string own = ValidateLocalLoadout();
        if (own.Length > 0) { reason = own; return false; }
        return true;
    }

    public string StartMatch()
    {
        if (!CanStart(out var reason)) { SetNotice(reason); return reason; }
        NormalizeLobbySpectators();
        var players = Participants();
        var matchId = Guid.NewGuid();
        pendingPrepareId = matchId.ToString("D");
        ActiveMatchId = pendingPrepareId;
        Phase = RoomPhase.Preparing;
        var seats = players.Select((p, i) => new PlayerSeatDto
        {
            Id = p.Id, Name = p.Name, Seat = i
        }).ToArray();
        foreach (var p in players)
        {
            p.Prepared = false;
            p.PrepareOk = false;
            p.Committed = false;
            p.CommitOk = false;
            p.Forfeited = false;
            p.Connected = true;
        }
        pendingSeed = seedFactory();
        prepareDeadlineMs = Now + MultiplayerRules.CommitDeadlineMs;
        lastHostMessageAt = Now;
        var prepare = new PrepareMsg
        {
            MatchId = pendingPrepareId, Config = RoomConfigDto.From(Config), Seed = pendingSeed, Players = seats
        };
        // Host local prepare
        if (!ApplyLocalPrepare(prepare)) return CancelPreStart("prepare_failed");
        foreach (var p in players)
            if (p.Id != selfId)
                SendTo(p.Id, MatchMessageTypes.Prepare, prepare);
        RaiseChanged();
        return "";
    }

    bool ApplyLocalPrepare(PrepareMsg prepare)
    {
        if (!settlement.MultiplayerUnlocked || settlement.ReadOnly) return false;
        var self = SelfMember;
        if (self == null) return false;
        self.Prepared = true;
        self.PrepareOk = true;
        SendPrepareAckToHost(prepare.MatchId, true, "");
        CheckHostPrepareComplete();
        return true;
    }

    void SendPrepareAckToHost(string matchId, bool ok, string reason)
    {
        var ack = new PrepareAckMsg { MatchId = matchId, Ok = ok, Reason = reason ?? "" };
        if (IsHost) HostHandlePrepareAck(selfId, ack);
        else SendToHost(MatchMessageTypes.PrepareAck, ack);
    }

    void CheckHostPrepareComplete()
    {
        if (!IsHost || Phase != RoomPhase.Preparing) return;
        var players = Participants();
        if (players.Count == 0 || !players.All(p => p.Prepared && p.PrepareOk)) return;
        BeginCommit();
    }

    void BeginCommit()
    {
        if (!IsHost || Phase != RoomPhase.Preparing) return;
        commitDeadlineMs = Now + MultiplayerRules.CommitDeadlineMs;
        Phase = RoomPhase.Committing;
        try { window.IsGameRunning = true; } catch { }
        var commit = new CommitMsg { MatchId = ActiveMatchId, StartDeadlineMs = commitDeadlineMs };
        var players = Participants();
        foreach (var p in players)
        {
            p.Committed = false;
            p.CommitOk = false;
        }
        // Host local commit first
        HostHandleCommit(selfId, commit);
        foreach (var p in players)
            if (p.Id != selfId)
                SendTo(p.Id, MatchMessageTypes.Commit, commit);
        RaiseChanged();
        BroadcastRoomState();
    }

    void HostHandleCommit(ulong sender, CommitMsg commit)
    {
        if (commit == null || !string.Equals(commit.MatchId, ActiveMatchId, StringComparison.Ordinal)) return;
        var member = Member(sender);
        if (member == null) return;
        member.Committed = true;
        var loadout = sender == selfId ? new Dictionary<string, int>(localLoadoutInternal, StringComparer.Ordinal)
            : new Dictionary<string, int>(member.Loadout, StringComparer.Ordinal);
        var preInfo = sender == selfId ? localPreInfoInternal.ToList() : member.PreInfo.ToList();
        var result = Guid.TryParse(ActiveMatchId, out var matchGuid)
            ? settlement.CommitMatch(matchGuid, loadout, preInfo)
            : new TradeResult(false, 0, "对局数据异常");
        member.CommitOk = result.Ok;
        if (result.Ok)
        {
            member.PreInfo = preInfo;
            if (sender == selfId)
            {
                localCommitted = true;
                localCommittedPreInfo.Clear();
                localCommittedPreInfo.AddRange(preInfo);
                localCommittedMatchId = ActiveMatchId;
            }
        }
        var ack = new CommitAckMsg { MatchId = ActiveMatchId, Ok = result.Ok, Reason = result.Ok ? "" : result.Error };
        if (sender == selfId)
        {
            // local ack already accounted
        }
        else
        {
            SendTo(sender, MatchMessageTypes.CommitAck, ack);
            HostHandleCommitAck(sender, ack);
        }
        CheckHostCommitComplete();
    }

    void HostHandlePrepareAck(ulong sender, PrepareAckMsg ack)
    {
        if (Phase != RoomPhase.Preparing || !string.Equals(ack.MatchId, ActiveMatchId, StringComparison.Ordinal)) return;
        var member = Member(sender);
        if (member == null) return;
        member.Prepared = true;
        member.PrepareOk = ack.Ok;
        if (!ack.Ok)
        {
            CancelPreStart(string.IsNullOrEmpty(ack.Reason) ? "prepare_failed" : ack.Reason);
            return;
        }
        CheckHostPrepareComplete();
    }

    void HostHandleCommitAck(ulong sender, CommitAckMsg ack)
    {
        if (Phase != RoomPhase.Committing || !string.Equals(ack.MatchId, ActiveMatchId, StringComparison.Ordinal)) return;
        var member = Member(sender);
        if (member == null) return;
        member.Committed = true;
        member.CommitOk = ack.Ok;
        if (!ack.Ok)
        {
            CancelPreStart(string.IsNullOrEmpty(ack.Reason) ? "commit_failed" : ack.Reason);
            return;
        }
        CheckHostCommitComplete();
    }

    void CheckHostCommitComplete()
    {
        if (!IsHost || Phase != RoomPhase.Committing) return;
        var players = Participants();
        if (players.Any(p => !p.Committed)) return;
        if (players.Any(p => !p.CommitOk)) { CancelPreStart("commit_failed"); return; }
        StartHostMatchRuntime(players);
    }

    public string CancelPreStart(string reason)
    {
        if (IsHost && Phase is RoomPhase.Preparing or RoomPhase.Committing)
        {
            var msg = new MatchCancelMsg { Mid = ActiveMatchId, Reason = reason ?? "cancelled" };
            foreach (var p in Participants())
            {
                if (p.Id == selfId) HandleLocalCancel(msg);
                else SendTo(p.Id, MatchMessageTypes.MatchCancel, msg);
            }
            ResetToLobby();
        }
        SetNotice(reason ?? "房主取消了开局");
        return "";
    }

    void StartHostMatchRuntime(List<MatchLobbyMember> players)
    {
        long now = Now;
        long startAt = now + MultiplayerRules.CountdownMs;
        var water = MatchWater.Capture(Config.SiteId, DateTime.Now);
        var startMsg = new MatchStartMsg
        {
            MatchId = ActiveMatchId,
            Seed = pendingSeed,
            Config = RoomConfigDto.From(Config),
            Water = WaterDto.From(water),
            StartAtLocalMs = startAt,
            RulesVersion = MultiplayerRules.RulesVersion,
            Players = players.Select((p, i) => new PlayerSeatDto { Id = p.Id, Name = p.Name, Seat = i }).ToArray()
        };
        var runtimes = new List<HostPlayerRuntime>();
        for (int i = 0; i < players.Count; i++)
        {
            var p = players[i];
            var loadout = p.Id == selfId ? new Dictionary<string, int>(localLoadoutInternal, StringComparer.Ordinal)
                : new Dictionary<string, int>(p.Loadout, StringComparer.Ordinal);
            var preInfo = p.Id == selfId ? localPreInfoInternal.ToList() : p.PreInfo.ToList();
            var items = new MatchItemPlayerState
            {
                PlayerId = p.Id, Loadout = loadout, PreInfo = new HashSet<string>(preInfo, StringComparer.Ordinal)
            };
            items.Initialize(startAt);
            runtimes.Add(new HostPlayerRuntime
            {
                Id = p.Id, Name = p.Name, Seat = i, Items = items, Connected = true, LastMessageAt = now
            });
        }
        hostMatch = new HostMatchRuntime
        {
            MatchId = ActiveMatchId, Config = Config, Seed = startMsg.Seed, Water = water, StartAtMs = startAt,
            DeadlineMs = startAt + Config.DurationMinutes * 60_000L, Players = runtimes
        };
        Phase = RoomPhase.Running;
        try { window.IsGameRunning = true; } catch { }
        lastHostMessageAt = now;
        hostMatch.LastSnapshotAtMs = 0;
        // Deliver MatchStart to everyone.
        foreach (var p in players)
        {
            if (p.Id == selfId)
                DeliverLocal(startMsg);
            else
                SendTo(p.Id, MatchMessageTypes.MatchStart, startMsg);
        }
        // Pre-game info reveals (INF-2 / INF-3) at start.
        foreach (var p in runtimes)
        {
            var pre = p.Items.PreInfo;
            if (pre.Contains("INF-2")) SendInfoRevealFor(p, "preload", allOpponents: true, staticSnapshot: true);
            if (pre.Contains("INF-3"))
            {
                SendInfoRevealFor(p, "omni", allOpponents: true, staticSnapshot: false);
                Broadcast(MatchMessageTypes.Notice, new NoticeMsg
                {
                    Mid = ActiveMatchId, Kind = "omniAnnounce", ActorId = p.Id,
                    TextKey = "{c0} 开启了全图信息", Args = [p.Name]
                }, playersOnly: true);
            }
        }
        // Initial snapshot
        SendSnapshot(now);
        RaiseChanged();
    }

    long pendingSeed;

    // ---------- Message transport ----------

    static MPMessage MakeMessage(int type, object dto)
    {
        var message = new MPMessage { Type = type };
        message.SetContent(MatchProtocol.Serialize(dto));
        return message;
    }

    void SendTo(ulong id, int type, object dto)
    {
        if (id == selfId)
        {
            DeliverLocal(dto);
            return;
        }
        try
        {
            var mp = MakeMessage(type, dto);
            if (!window.SendMessage(id, mp))
            {
                // Best-effort retry is unnecessary for snapshots; commands are retried by callers.
            }
        }
        catch { }
    }

    void SendToHost(int type, object dto)
    {
        if (IsHost)
        {
            DeliverLocal(dto);
            return;
        }
        try
        {
            var mp = MakeMessage(type, dto);
            window.SendMessage(window.HostID != 0 ? window.HostID : (members.FirstOrDefault(m => m.IsHost)?.Id ?? 0), mp);
        }
        catch { }
    }

    void Broadcast(int type, object dto, bool playersOnly = false)
    {
        var targets = playersOnly && hostMatch != null
            ? hostMatch.Players.Select(p => p.Id).ToList()
            : members.Where(m => m.Connected).Select(m => m.Id).ToList();
        if (!targets.Contains(selfId)) targets.Add(selfId);
        foreach (var id in targets.Distinct())
        {
            if (id == selfId) DeliverLocal(dto);
            else SendTo(id, type, dto);
        }
    }

    void DeliverLocal(object dto)
    {
        Post(() =>
        {
            switch (dto)
            {
                case MatchStartMsg start:
                    ApplyLocalMatchStart(start);
                    break;
                case ItemAppliedMsg applied:
                    ApplyLocalItemApplied(applied);
                    break;
                case InfoRevealMsg reveal:
                    Session?.ApplyReveal(reveal);
                    break;
                case ScoreSnapshotMsg snapshot:
                    Session?.ApplyScoreSnapshot(snapshot);
                    break;
                case ForfeitMsg forfeit:
                    Session?.ApplyForfeit(forfeit);
                    break;
                case MatchResultMsg result:
                    HandleLocalResult(result);
                    break;
                case MatchCancelMsg cancel:
                    HandleLocalCancel(cancel);
                    break;
                case NoticeMsg notice:
                    Session?.ApplyNotice(notice);
                    break;
                case HeartbeatMsg heartbeat:
                    Session?.ApplyHeartbeat(heartbeat.RemainingMs);
                    if (IsHost) HostReceiveHeartbeat(selfId, heartbeat);
                    break;
                case RoomStateMsg room:
                    ApplyRoomState(room);
                    break;
                case PrepareMsg prepare:
                    HandleClientPrepare(prepare);
                    break;
                case CommitMsg commit:
                    HandleClientCommit(commit);
                    break;
                case PrepareAckMsg prepareAck:
                    HostHandlePrepareAck(selfId, prepareAck);
                    break;
                case CommitAckMsg commitAck:
                    HostHandleCommitAck(selfId, commitAck);
                    break;
                case CastReportMsg cast:
                    HostReceiveCastReport(selfId, cast);
                    break;
                case CatchReportMsg catchReport:
                    HostReceiveCatchReport(selfId, catchReport);
                    break;
                case ItemUseMsg use:
                    HostReceiveItemUse(selfId, use);
                    break;
                case ReadyMsg ready:
                    HostReceiveReady(selfId, ready);
                    break;
                case HelloMsg hello:
                    HostReceiveHello(selfId, hello);
                    break;
                case ResyncRequestMsg resync:
                    HostReceiveResync(selfId, resync);
                    break;
            }
            RaiseChanged();
        });
    }

    void SendHello()
    {
        lastHelloAt = Now;
        var hello = new HelloMsg
        {
            Mid = "", Name = SelfName, ModVersion = "1.1.0"
        };
        SendToHost(MatchMessageTypes.Hello, hello);
    }

    // ---------- Window / friend events ----------

    void HandleMemberJoined(ulong id)
    {
        Post(() =>
        {
            if (detaching) return;
            EnsureRemoteMember(id);
            if (IsHost)
            {
                if (Phase == RoomPhase.Running || Phase == RoomPhase.Preparing || Phase == RoomPhase.Committing)
                {
                    // Late joiners only spectate; host protocol state marks busy.
                    var member = Member(id);
                    if (member != null) member.Spectator = true;
                }
                BroadcastRoomState();
            }
            else
            {
                SendHello();
            }
        });
    }

    void HandleMemberLeave(ulong id)
    {
        Post(() =>
        {
            if (detaching) return;
            var member = Member(id);
            if (member != null)
            {
                member.Connected = false;
                member.Ready = false;
            }
            if (IsHost)
            {
                if (Phase is RoomPhase.Preparing or RoomPhase.Committing)
                {
                    CancelPreStart("player_left");
                }
                else if (Phase == RoomPhase.Running && hostMatch != null)
                {
                    HostMarkForfeit(id, "left");
                }
                if (Phase == RoomPhase.Lobby)
                {
                    members.RemoveAll(m => m.Id == id);
                    joinOrder.Remove(id);
                    BroadcastRoomState();
                }
            }
            else if (id == window.HostID || Member(id)?.IsHost == true)
            {
                if (InMatch) CancelLocalPreStartOrVoid("host_left");
            }
            RaiseChanged();
        });
    }

    void HandleClosing()
    {
        Post(() => Detach());
    }

    void HandleReceivedMessage(ulong from, MPMessage message)
    {
        int type = message.Type;
        string content = message.GetContent() ?? "";
        long now = Now;
        if (!MatchRateLimiter.ValidPacket(type, content))
        {
            AddLog("invalid_packet");
            return;
        }
        // Clients only trust the host, and the authoritative start/snapshot bursts may legitimately exceed
        // 10 packets in one second; rate-limit untrusted/guest senders while still validating every packet.
        bool fromHost = false;
        if (!IsHost)
        {
            ulong hostId = window.HostID != 0 ? window.HostID : (members.FirstOrDefault(m => m.IsHost)?.Id ?? 0);
            fromHost = hostId != 0 && from == hostId;
        }
        if (!fromHost && !rateLimiter.Allow(from, now))
        {
            AddLog("rate_limited");
            return;
        }
        if (!MatchProtocol.TryDecode(type, content, out var decoded, out var error))
        {
            AddLog("decode:" + error);
            return;
        }
        Post(() =>
        {
            if (detaching) return;
            try { RouteRemote(from, type, decoded); }
            catch (Exception)
            {
                AddLog("handler_error");
            }
        });
    }

    void RouteRemote(ulong from, int type, object dto)
    {
        if (IsHost)
        {
            var member = Member(from);
            if (member == null)
            {
                // Unknown sender greeting with Hello can join as spectator/member.
                if (dto is HelloMsg hello && type == MatchMessageTypes.Hello)
                    HostReceiveHello(from, hello);
                return;
            }
            member.Connected = true;
            switch (dto)
            {
                case HelloMsg hello: HostReceiveHello(from, hello); break;
                case ReadyMsg ready: HostReceiveReady(from, ready); break;
                case PrepareAckMsg ack: HostHandlePrepareAck(from, ack); break;
                case CommitAckMsg ack: HostHandleCommitAck(from, ack); break;
                case CastReportMsg cast: HostReceiveCastReport(from, cast); break;
                case CatchReportMsg catchReport: HostReceiveCatchReport(from, catchReport); break;
                case ItemUseMsg use: HostReceiveItemUse(from, use); break;
                case ForfeitMsg forfeit: HostMarkForfeit(forfeit.PlayerId == from ? from : from, forfeit.Reason); break;
                case HeartbeatMsg heartbeat: HostReceiveHeartbeat(from, heartbeat); break;
                case ResyncRequestMsg resync: HostReceiveResync(from, resync); break;
            }
            RaiseChanged();
            return;
        }
        // Client only trusts messages from host.
        ulong hostId = window.HostID != 0 ? window.HostID : (members.FirstOrDefault(m => m.IsHost)?.Id ?? 0);
        if (hostId != 0 && from != hostId) return;
        lastHostMessageAt = Now;
        switch (dto)
        {
            case RoomStateMsg room: ApplyRoomState(room); break;
            case PrepareMsg prepare: HandleClientPrepare(prepare); break;
            case CommitMsg commit: HandleClientCommit(commit); break;
            case MatchStartMsg start: ApplyLocalMatchStart(start); break;
            case ItemAppliedMsg applied: ApplyLocalItemApplied(applied); break;
            case InfoRevealMsg reveal: Session?.ApplyReveal(reveal); break;
            case ScoreSnapshotMsg snapshot: Session?.ApplyScoreSnapshot(snapshot); break;
            case ForfeitMsg forfeit: Session?.ApplyForfeit(forfeit); break;
            case MatchResultMsg result: HandleLocalResult(result); break;
            case MatchCancelMsg cancel: HandleLocalCancel(cancel); break;
            case HeartbeatMsg heartbeat: Session?.ApplyHeartbeat(heartbeat.RemainingMs); break;
            case NoticeMsg notice: Session?.ApplyNotice(notice); break;
        }
        RaiseChanged();
    }

    // ---------- Host handlers ----------

    void HostReceiveHello(ulong from, HelloMsg hello)
    {
        var member = EnsureRemoteMember(from, hello?.Name);
        if (member != null)
        {
            member.Name = TruncateHelloName(hello?.Name ?? member.Name);
            member.Connected = true;
        }
        if (IsHost)
        {
            if (Phase == RoomPhase.Result)
            {
                ResetToLobby();
                return;
            }
            if (Phase is RoomPhase.Running or RoomPhase.Preparing or RoomPhase.Committing)
            {
                if (member != null) member.Spectator = true;
            }
            else NormalizeLobbySpectators();
            BroadcastRoomState();
        }
    }

    void HostReceiveReady(ulong from, ReadyMsg ready)
    {
        if (Phase != RoomPhase.Lobby) return;
        NormalizeLobbySpectators();
        var member = Member(from);
        if (member == null) { member = EnsureRemoteMember(from); if (member == null) return; }
        if (member.Spectator) return;
        bool readyNow = ready.Ready;
        var loadout = CollapseLoadout(ready.Loadout);
        if (readyNow && loadout == null) return;
        var pre = (ready.PreInfo ?? []).Where(s => !string.IsNullOrEmpty(s)).ToList();
        if (pre.Count > MatchItems.MaxUsesPerMatch || pre.Distinct().Count() != pre.Count) return;
        if (readyNow)
        {
            int total = loadout.Values.Sum();
            if (total > MatchItems.MaxLoadout || loadout.Any(p => p.Value <= 0 || p.Value > MatchItems.MaxLoadout))
                return;
            foreach (var id in pre)
            {
                if (!MatchItems.IsPreGameInfo(id)) return;
                if (!loadout.TryGetValue(id, out var carried) || carried <= 0) return;
            }
        }
        member.Ready = readyNow;
        member.Loadout = loadout ?? new Dictionary<string, int>(StringComparer.Ordinal);
        member.PreInfo = pre;
        BroadcastRoomState();
    }

    void HostReceiveHeartbeat(ulong from, HeartbeatMsg heartbeat)
    {
        if (heartbeat == null) return;
        var player = hostMatch?.Find(from);
        if (player != null)
        {
            player.LastMessageAt = Now;
            if (!string.IsNullOrEmpty(heartbeat.Status) && !player.Forfeited)
                player.Status = heartbeat.Status;
        }
        if (from != selfId)
        {
            long now = Now;
            SendTo(from, MatchMessageTypes.Heartbeat, new HeartbeatMsg
            {
                Mid = ActiveMatchId, T = now,
                RemainingMs = hostMatch != null
                    ? Math.Max(0, hostMatch.DeadlineMs - Math.Max(now, hostMatch.StartAtMs)) : 0,
                Phase = Phase.ToString().ToLowerInvariant()
            });
        }
    }

    void HostReceiveResync(ulong from, ResyncRequestMsg resync)
    {
        if (!IsHost) return;
        if (from == selfId) { BroadcastRoomState(); return; }
        SendTo(from, MatchMessageTypes.RoomState, BuildRoomState());
        if (hostMatch != null && hostMatch.Ended && lastMatchResult != null)
        {
            SendTo(from, MatchMessageTypes.MatchResult, lastMatchResult);
            return;
        }
        if (hostMatch != null) SendSnapshot(Now, from);
    }

    void NormalizeLobbySpectators()
    {
        if (Phase != RoomPhase.Lobby) return;
        var ordered = members
            .Where(m => m.Connected)
            .OrderBy(m => m.IsHost ? 0 : 1)
            .ThenBy(m => { int i = joinOrder.IndexOf(m.Id); return i < 0 ? int.MaxValue : i; })
            .ThenBy(m => m.Id)
            .ToList();
        int seats = 0;
        foreach (var m in ordered)
        {
            if (seats < MultiplayerRules.MaxPlayers)
            {
                m.Spectator = false;
                seats++;
            }
            else m.Spectator = true;
        }
    }

    void HostHandleRoomStateRequest(ulong from)
    {
        SendTo(from, MatchMessageTypes.RoomState, BuildRoomState());
    }

    RoomStateMsg BuildRoomState()
    {
        if (Phase == RoomPhase.Lobby) NormalizeLobbySpectators();
        roomVer++;
        var msg = new RoomStateMsg
        {
            RoomVer = roomVer,
            Phase = Phase.ToString().ToLowerInvariant(),
            Config = RoomConfigDto.From(Config),
            Busy = Busy,
            HostId = selfId,
            ActiveMatchId = ActiveMatchId,
            Members = members.Where(m => m.Id == selfId || m.Connected).Select(m => new RoomMemberDto
            {
                Id = m.Id,
                Name = m.Name,
                Ready = m.Ready,
                LoadoutCount = m.Id == selfId ? LocalLoadoutCount : m.LoadoutCount,
                Spectator = m.Spectator,
                Connected = m.Connected
            }).ToArray()
        };
        return msg;
    }

    void BroadcastRoomState()
    {
        if (!IsHost) return;
        var msg = BuildRoomState();
        RoomSnapshot = msg;
        foreach (var m in members)
        {
            if (m.Id == selfId) continue;
            if (!m.Connected) continue;
            SendTo(m.Id, MatchMessageTypes.RoomState, msg);
        }
        RaiseChanged();
    }

    void ApplyRoomState(RoomStateMsg room)
    {
        if (room == null) return;
        RoomSnapshot = room;
        Config = room.Config?.ToConfig() ?? Config;
        var existing = members.ToDictionary(m => m.Id);
        var incoming = room.Members ?? [];
        members.Clear();
        foreach (var dto in incoming)
        {
            existing.TryGetValue(dto.Id, out var old);
            var member = new MatchLobbyMember
            {
                Id = dto.Id,
                Name = TruncateName(dto.Name),
                IsSelf = dto.Id == selfId,
                IsHost = dto.Id == (room.HostId != 0 ? room.HostId : selfId),
                Ready = dto.Ready,
                Spectator = dto.Spectator,
                Connected = dto.Connected,
                Loadout = dto.Id == selfId && old != null
                    ? new Dictionary<string, int>(localLoadoutInternal, StringComparer.Ordinal)
                    : new Dictionary<string, int>(StringComparer.Ordinal),
                PreInfo = dto.Id == selfId && old != null ? localPreInfoInternal.ToList() : []
            };
            if (dto.Id == selfId && old != null)
            {
                member.Loadout = new Dictionary<string, int>(localLoadoutInternal, StringComparer.Ordinal);
                member.PreInfo = localPreInfoInternal.ToList();
            }
            members.Add(member);
        }
        // Preserve local join order for non-host too
        foreach (var m in members)
            if (!joinOrder.Contains(m.Id)) joinOrder.Add(m.Id);
        // If host ended the match and returned to lobby, reset local match presentation.
        var phase = (room.Phase ?? "lobby").ToLowerInvariant();
        if (phase == "lobby" && Phase != RoomPhase.Lobby)
        {
            if (Phase == RoomPhase.Running)
            {
                HostAbortLocalWithoutHost();
                return;
            }
            if (Phase == RoomPhase.Result && localCommitted)
            {
                if (Guid.TryParse(localCommittedMatchId, out var oldGuid))
                    settlement.CancelMatchCommit(oldGuid, localCommittedPreInfo);
            }
            Phase = RoomPhase.Lobby;
            Session = null;
            hostMatch = null;
            ClearMatchTransient();
            try { window.IsGameRunning = false; } catch { }
        }
        else if (phase == "running") { /* snapshot/result drive local session */ }
        RaiseChanged();
    }

    void HostReceiveCastReport(ulong from, CastReportMsg report)
    {
        if (!IsHost || hostMatch == null || hostMatch.Ended || Phase != RoomPhase.Running) return;
        if (report == null || !string.Equals(report.Mid, ActiveMatchId, StringComparison.Ordinal)) return;
        var player = hostMatch.Find(from);
        if (player == null || !player.Active) return;
        long now = Now;
        if (now < hostMatch.StartAtMs || now > hostMatch.DeadlineMs) return;
        if (report.CastIndex != player.NextCastIndex) return;
        if (!double.IsFinite(report.CastPower) || report.CastPower < 0 || report.CastPower > 1) return;
        int landing = (int)Waters.LandingFromPower(report.CastPower);
        if (report.Landing != landing) return;
        var outcome = MatchRules.ResolveCast(content(), hostMatch.Config, hostMatch.Water, hostMatch.Seed,
            report.CastIndex, report.CastPower);
        if (!outcome.Valid) return;
        player.Items.AssignNextCast(report.CastIndex);
        player.LastCastIndex = report.CastIndex;
        player.LastCast = outcome;
        player.LastCastResolved = false;
        player.NextCastIndex++;
        player.Status = "waiting";
        player.LastMessageAt = now;
        RaiseChanged();
    }

    void HostReceiveCatchReport(ulong from, CatchReportMsg report)
    {
        if (!IsHost || hostMatch == null || hostMatch.Ended || Phase != RoomPhase.Running) return;
        if (report == null || !string.Equals(report.Mid, ActiveMatchId, StringComparison.Ordinal)) return;
        var player = hostMatch.Find(from);
        if (player == null || !player.Active) return;
        if (player.LastCastIndex < 0 || report.CastIndex != player.LastCastIndex || player.LastCastResolved) return;
        long now = Now;
        if (now > hostMatch.DeadlineMs + 1500) return;
        var expected = player.LastCast;
        player.LastCastResolved = true;
        player.LastMessageAt = now;
        if (!report.Caught)
        {
            player.Items.RemoveNextCastEffectForCast(report.CastIndex);
            player.Status = "escaped";
            Broadcast(MatchMessageTypes.Notice, new NoticeMsg
            {
                Mid = ActiveMatchId, Kind = "escape", ActorId = player.Id, TextKey = "{c0} 脱钩了",
                Args = [player.Name]
            }, playersOnly: true);
            RaiseChanged();
            return;
        }
        if (expected?.Fish == null || report.Grams != expected.Grams ||
            !string.Equals(report.SpeciesId, expected.Fish.SaveId, StringComparison.Ordinal))
            return;
        if (report.Grams < expected.Fish.Min || report.Grams > expected.Fish.Max) return;
        var effects = player.Items.BuildEffects(now, report.CastIndex);
        long expectedScore = MatchRules.FinalScore(expected.Score, effects.ScoreBonus, 0);
        if (report.Score != expectedScore) return;
        if (report.ElapsedMs < 0 || report.ElapsedMs > hostMatch.Config.DurationMinutes * 60_000L + 2000) return;
        player.Score += expectedScore;
        player.Catches++;
        if (report.Grams > player.BestGrams) player.BestGrams = report.Grams;
        if (expectedScore > player.BestScore) player.BestScore = expectedScore;
        if (expectedScore > 0) player.ReachedAtMs = now;
        player.Status = "caught";
        player.Items.RemoveNextCastEffectForCast(report.CastIndex);
        Broadcast(MatchMessageTypes.Notice, new NoticeMsg
        {
            Mid = ActiveMatchId, Kind = "catch", ActorId = player.Id,
            TextKey = "{c0} 上鱼了：{c1}，{c2} 克，+{c3} 分",
            Args = [player.Name, expected.Fish.Name?.Core ?? expected.Fish.SaveId, report.Grams.ToString(), expectedScore.ToString()]
        }, playersOnly: true);
        RaiseChanged();
    }

    void HostReceiveItemUse(ulong from, ItemUseMsg msg)
    {
        if (!IsHost || hostMatch == null || hostMatch.Ended || Phase != RoomPhase.Running) return;
        if (msg == null || !string.Equals(msg.Mid, ActiveMatchId, StringComparison.Ordinal)) return;
        var actor = hostMatch.Find(from);
        if (actor == null || !actor.Active) return;
        if (msg.Seq <= 0) return;
        // Idempotent retry: resend cached authority reply.
        if (actor.ItemCache.TryGetValue(msg.Seq, out var cached))
        {
            SendTo(from, MatchMessageTypes.ItemApplied, cached);
            return;
        }
        long now = Now;
        if (now < hostMatch.StartAtMs || now > hostMatch.DeadlineMs) return;
        var def = MatchItems.Get(msg.ItemId);
        if (def == null) return;
        var reject = actor.Items.UseRejection(msg.ItemId, now);
        HostPlayerRuntime target = actor;
        if (reject.Length == 0 && def.Target == MatchItemTarget.Opponent)
        {
            target = hostMatch.Find(msg.TargetId);
            if (target == null || target.Id == actor.Id) reject = "目标无效";
            else if (!target.Active) reject = "目标已离线";
        }
        if (reject.Length > 0)
        {
            var rejected = new ItemAppliedMsg
            {
                Mid = ActiveMatchId, Seq = msg.Seq, ActorId = actor.Id, ItemId = msg.ItemId,
                TargetId = target?.Id ?? msg.TargetId, AtMs = now, Accepted = false, Reason = reject,
                Consumed = false
            };
            actor.ItemCache[msg.Seq] = rejected;
            actor.LastItemSeq = Math.Max(actor.LastItemSeq, msg.Seq);
            SendTo(from, MatchMessageTypes.ItemApplied, rejected);
            return;
        }
        // Record consumption first: shield blocks, INF-4 delays and defensive counters never refund the item.
        var targetFxBefore = target.Items.BuildEffects(now);
        bool hadPending = target.Items.Pending != null;
        PendingInterference pendingResolved = null;
        bool isDef = MatchItems.IsDefense(msg.ItemId);
        if (isDef && hadPending)
        {
            pendingResolved = target.Items.Pending;
            target.Items.Pending = null;
            pendingResolved.Canceled = true;
        }
        actor.Items.RecordUse(msg.ItemId, now);
        actor.LastMessageAt = now;
        ItemAppliedMsg applied;
        if (def.Category == MatchItemCategory.Interference)
        {
            // INF-4: first incoming INT during INF-4 is delayed 3s and ends INF-4 immediately.
            if (target.Items.HasActiveInf4(now) && target.Items.Pending == null && !hadPending)
            {
                target.Items.TriggerInf4(now);
                long resolveAt = now + MatchItems.Inf4DelayMs;
                long delayedDurationMs = (long)Math.Round(def.DurationMs * targetFxBefore.IntDurationMult);
                target.Items.Pending = new PendingInterference
                {
                    Def = def, ActorId = actor.Id, SourceSeq = msg.Seq, ResolveAtMs = resolveAt,
                    DurationMs = delayedDurationMs
                };
                applied = new ItemAppliedMsg
                {
                    Mid = ActiveMatchId, Seq = msg.Seq, ActorId = actor.Id, ItemId = msg.ItemId,
                    TargetId = target.Id, AtMs = now, ExpiresAtMs = 0, Accepted = true, Reason = "",
                    PendingMs = MatchItems.Inf4DelayMs, ResolveAtMs = resolveAt, Consumed = true
                };
                Broadcast(MatchMessageTypes.ItemApplied, applied, playersOnly: true);
                Broadcast(MatchMessageTypes.Notice, new NoticeMsg
                {
                    Mid = ActiveMatchId, Kind = "inf4Warning", ActorId = target.Id,
                    TextKey = "{c0} 正在预警：3 秒后受到干扰", Args = [target.Name]
                }, playersOnly: true);
                Broadcast(MatchMessageTypes.Notice, new NoticeMsg
                {
                    Mid = ActiveMatchId, Kind = "itemUse", ActorId = actor.Id,
                    TextKey = "{c0} 使用了 {c1}", Args = [actor.Name, def.NameKey]
                }, playersOnly: true);
                actor.ItemCache[msg.Seq] = applied;
                actor.LastItemSeq = Math.Max(actor.LastItemSeq, msg.Seq);
                RefreshOmniReveals(now);
                RaiseChanged();
                return;
            }
            // Immediate interference: DEF-2 shield absorbs it.
            long durationMs = (long)Math.Round(def.DurationMs * targetFxBefore.IntDurationMult);
            bool blocked = target.Items.ConsumeShield(now);
            if (blocked)
            {
                applied = new ItemAppliedMsg
                {
                    Mid = ActiveMatchId, Seq = msg.Seq, ActorId = actor.Id, ItemId = msg.ItemId,
                    TargetId = target.Id, AtMs = now, ExpiresAtMs = 0, Accepted = false,
                    Reason = "shield", Consumed = true
                };
                Broadcast(MatchMessageTypes.ItemApplied, applied, playersOnly: true);
                Broadcast(MatchMessageTypes.Notice, new NoticeMsg
                {
                    Mid = ActiveMatchId, Kind = "shield", ActorId = target.Id,
                    TextKey = "已阻止下一次干扰", Args = [target.Name]
                }, playersOnly: true);
            }
            else
            {
                target.Items.RemoveFamily(def.Family);
                target.Items.AddEffect(def, msg.ItemId, now, durationMs, sourceSeq: msg.Seq);
                applied = new ItemAppliedMsg
                {
                    Mid = ActiveMatchId, Seq = msg.Seq, ActorId = actor.Id, ItemId = msg.ItemId,
                    TargetId = target.Id, AtMs = now, ExpiresAtMs = now + durationMs, Accepted = true,
                    Reason = "", Consumed = true
                };
                Broadcast(MatchMessageTypes.ItemApplied, applied, playersOnly: true);
            }
        }
        else
        {
            // Self, info and economy items.
            switch (msg.ItemId)
            {
                case "DEF-1":
                    target.Items.ClearInterference();
                    target.Items.Pending = null;
                    applied = AcceptedMsg(actor, target, msg, now, 0, 0, "");
                    break;
                case "DEF-2a" or "DEF-2b" or "DEF-2c":
                    actor.Items.RemoveFamily("DEF-2");
                    actor.Items.AddEffect(def, msg.ItemId, now, def.DurationMs, sourceSeq: msg.Seq, shield: true);
                    applied = AcceptedMsg(actor, target, msg, now, now + def.DurationMs, 0, "");
                    break;
                case "DEF-3a" or "DEF-3b":
                    actor.Items.RemoveFamily("DEF-3");
                    if (msg.ItemId == "DEF-3b") actor.Items.RemoveFamily("DEF-3b-slow");
                    actor.Items.AddEffect(def, msg.ItemId, now, def.DurationMs, sourceSeq: msg.Seq);
                    applied = AcceptedMsg(actor, target, msg, now, now + def.DurationMs, 0, "");
                    break;
                case "ACC-1" or "ACC-2" or "ACC-3":
                    actor.Items.RemoveCategory(MatchItemCategory.Acceleration);
                    actor.Items.AddEffect(def, msg.ItemId, now, def.DurationMs, sourceSeq: msg.Seq);
                    applied = AcceptedMsg(actor, target, msg, now, now + def.DurationMs, 0, "");
                    break;
                case "ECO-1":
                {
                    actor.Items.RemoveCategory(MatchItemCategory.Economy);
                    bool currentCast = actor.LastCastIndex >= 0 && !actor.LastCastResolved && msg.CastIndex == actor.LastCastIndex;
                    actor.Items.AddEffect(def, msg.ItemId, now, int.MaxValue, nextCast: !currentCast,
                        castIndex: currentCast ? actor.LastCastIndex : -1, sourceSeq: msg.Seq);
                    applied = AcceptedMsg(actor, target, msg, now, 0, 0, "");
                    applied.ExpiresAtMs = now + hostMatch.DeadlineMs;
                    applied.CastIndex = currentCast ? actor.LastCastIndex : -1;
                    break;
                }
                case "ECO-2" or "ECO-3":
                    actor.Items.RemoveCategory(MatchItemCategory.Economy);
                    actor.Items.AddEffect(def, msg.ItemId, now, def.DurationMs, sourceSeq: msg.Seq);
                    applied = AcceptedMsg(actor, target, msg, now, now + def.DurationMs, 0, "");
                    break;
                case "INF-4a" or "INF-4b" or "INF-4c":
                    actor.Items.RemoveFamily("INF-4");
                    actor.Items.AddEffect(def, msg.ItemId, now, def.DurationMs, sourceSeq: msg.Seq);
                    applied = AcceptedMsg(actor, target, msg, now, now + def.DurationMs, 0, "");
                    break;
                case "INF-1":
                    actor.Items.AddEffect(def, msg.ItemId, now, int.MaxValue, sourceSeq: msg.Seq);
                    applied = AcceptedMsg(actor, actor, msg, now, 0, 0, "");
                    applied.ExpiresAtMs = now + hostMatch.DeadlineMs;
                    break;
                default:
                    applied = AcceptedMsg(actor, target, msg, now, 0, 0, "");
                    break;
            }
            Broadcast(MatchMessageTypes.ItemApplied, applied, playersOnly: true);
        }
        // Pending INT canceled by any DEF during INF-4 warning.
        if (pendingResolved != null)
        {
            Broadcast(MatchMessageTypes.ItemApplied, PendingResolution(target, pendingResolved, now, false, "inf4_cancel"),
                playersOnly: true);
            Broadcast(MatchMessageTypes.Notice, new NoticeMsg
            {
                Mid = ActiveMatchId, Kind = "inf4Cancel", ActorId = target.Id,
                TextKey = "{c0} 抵消了待生效的干扰", Args = [target.Name]
            }, playersOnly: true);
        }
        // Item-use event stream entry.
        Broadcast(MatchMessageTypes.Notice, new NoticeMsg
        {
            Mid = ActiveMatchId, Kind = "itemUse", ActorId = actor.Id,
            TextKey = "{c0} 使用了 {c1}", Args = [actor.Name, def.NameKey]
        }, playersOnly: true);
        if (msg.ItemId == "INF-1")
            SendInfoRevealFor(actor, "scope", allOpponents: false, staticSnapshot: false, onlyTarget: target);
        RefreshOmniReveals(now);
        actor.ItemCache[msg.Seq] = applied;
        actor.LastItemSeq = Math.Max(actor.LastItemSeq, msg.Seq);
        RaiseChanged();
    }

    void RefreshOmniReveals(long now)
    {
        if (!IsHost || hostMatch == null) return;
        foreach (var viewer in hostMatch.Players)
        {
            if (!viewer.Active || !viewer.Items.PreInfo.Contains("INF-3")) continue;
            SendInfoRevealFor(viewer, "omni", allOpponents: true, staticSnapshot: false);
        }
    }

    ItemAppliedMsg AcceptedMsg(HostPlayerRuntime actor, HostPlayerRuntime target, ItemUseMsg msg, long now,
        long expiresAtMs, int pendingMs, string reason) => new()
    {
        Mid = ActiveMatchId,
        Seq = msg.Seq, ActorId = actor.Id, ItemId = msg.ItemId, TargetId = target?.Id ?? actor.Id,
        AtMs = now, ExpiresAtMs = expiresAtMs, Accepted = true, Reason = reason ?? "",
        PendingMs = pendingMs, ResolveAtMs = pendingMs > 0 ? now + pendingMs : 0, Consumed = true
    };

    ItemAppliedMsg PendingResolution(HostPlayerRuntime target, PendingInterference pending, long now, bool accepted,
        string reason)
    {
        return new ItemAppliedMsg
        {
            Mid = ActiveMatchId, Seq = pending.SourceSeq, ActorId = pending.ActorId, ItemId = pending.Def.Id,
            TargetId = target.Id, AtMs = now, Accepted = accepted, Reason = reason ?? "", PendingMs = 0,
            ResolveAtMs = 0, Consumed = false,
            ExpiresAtMs = accepted ? now + Math.Max(0, pending.DurationMs > 0 ? pending.DurationMs : pending.Def.DurationMs) : 0
        };
    }

    void SendInfoRevealFor(HostPlayerRuntime viewer, string kind, bool allOpponents, bool staticSnapshot,
        HostPlayerRuntime onlyTarget = null)
    {
        if (hostMatch == null) return;
        var targets = new List<RevealTargetDto>();
        foreach (var target in hostMatch.Players)
        {
            if (target.Id == viewer.Id) continue;
            if (onlyTarget != null && target.Id != onlyTarget.Id) continue;
            var dto = new RevealTargetDto { Id = target.Id, UsesLeft = target.Items.UsesLeft };
            if (kind == "scope")
            {
                var items = new List<RevealItemDto>();
                foreach (var pair in target.Items.Loadout)
                {
                    var def = MatchItems.Get(pair.Key);
                    if (def == null) continue;
                    if (def.Category is MatchItemCategory.Information or MatchItemCategory.Economy or MatchItemCategory.Acceleration)
                    {
                        int used = target.Items.UsedByItem.TryGetValue(pair.Key, out var u) ? u : 0;
                        bool activeEffect = target.Items.Effects.Any(e => e.ItemId == pair.Key && e.ExpiresAtMs > Now);
                        if (used > 0 || activeEffect)
                            items.Add(new RevealItemDto { ItemId = pair.Key, Used = used > 0, Remaining = target.Items.Remaining(pair.Key) });
                    }
                }
                dto.Items = [.. items];
                dto.ActiveAccel = target.Items.VisibleEffects(Now).Where(e => e.Def?.Category == MatchItemCategory.Acceleration)
                    .Select(e => e.ItemId).ToArray();
                dto.UsedNeutral = [];
            }
            else
            {
                foreach (var pair in target.Items.Loadout)
                {
                    if (pair.Value <= 0) continue;
                    int used = target.Items.UsedByItem.TryGetValue(pair.Key, out var u) ? u : 0;
                    dto.Items = [.. dto.Items, new RevealItemDto
                    {
                        ItemId = pair.Key,
                        Used = !staticSnapshot && used > 0,
                        Remaining = staticSnapshot ? pair.Value : target.Items.Remaining(pair.Key)
                    }];
                }
                dto.ActiveAccel = target.Items.VisibleEffects(Now).Where(e => e.Def?.Category == MatchItemCategory.Acceleration)
                    .Select(e => e.ItemId).ToArray();
                dto.UsedNeutral = target.Items.VisibleEffects(Now)
                    .Where(e => e.Def?.Category is MatchItemCategory.Defense or MatchItemCategory.Interference)
                    .Select(e => e.ItemId).ToArray();
            }
            targets.Add(dto);
        }
        var reveal = new InfoRevealMsg
        {
            Mid = ActiveMatchId, RevealKind = kind, Targets = [.. targets]
        };
        if (viewer.Id == selfId) DeliverLocal(reveal);
        else SendTo(viewer.Id, MatchMessageTypes.InfoReveal, reveal);
    }

    void ResolvePendingInterference(HostPlayerRuntime target, long now)
    {
        var pending = target.Items.Pending;
        if (pending == null || now < pending.ResolveAtMs) return;
        target.Items.Pending = null;
        if (pending.Canceled) return;
        var actor = hostMatch.Find(pending.ActorId);
        if (actor == null || pending.Def == null) return;
        long durationMs = pending.DurationMs > 0 ? pending.DurationMs : pending.Def.DurationMs;
        bool blocked = target.Items.ConsumeShield(now);
        ItemAppliedMsg resolution;
        if (blocked)
        {
            resolution = PendingResolution(target, pending, now, false, "shield");
            Broadcast(MatchMessageTypes.Notice, new NoticeMsg
            {
                Mid = ActiveMatchId, Kind = "shield", ActorId = target.Id,
                TextKey = "已阻止下一次干扰", Args = [target.Name]
            }, playersOnly: true);
        }
        else
        {
            target.Items.RemoveFamily(pending.Def.Family);
            target.Items.AddEffect(pending.Def, pending.Def.Id, now, durationMs, sourceSeq: pending.SourceSeq);
            resolution = PendingResolution(target, pending, now, true, "inf4_resolve");
            resolution.ExpiresAtMs = now + durationMs;
            Broadcast(MatchMessageTypes.Notice, new NoticeMsg
            {
                Mid = ActiveMatchId, Kind = "inf4Resolve", ActorId = target.Id,
                TextKey = "干扰已生效", Args = [target.Name]
            }, playersOnly: true);
        }
        Broadcast(MatchMessageTypes.ItemApplied, resolution, playersOnly: true);
    }

    void HostMarkForfeit(ulong id, string reason)
    {
        if (!IsHost || hostMatch == null || hostMatch.Ended) return;
        var player = hostMatch.Find(id);
        if (player == null || player.Forfeited) return;
        player.Forfeited = true;
        player.Connected = false;
        player.Status = "offline";
        Broadcast(MatchMessageTypes.Forfeit, new ForfeitMsg { Mid = ActiveMatchId, PlayerId = id, Reason = reason ?? "" },
            playersOnly: true);
        CheckHostEnd(Now);
    }

    void HostReceiveForfeit(ulong from, ForfeitMsg msg)
    {
        HostMarkForfeit(from, msg?.Reason ?? "");
    }

    public void ForfeitLocal(string reason = "left")
    {
        if (Phase is RoomPhase.Preparing or RoomPhase.Committing)
        {
            LeaveBeforeStart();
            return;
        }
        if (Phase != RoomPhase.Running) return;
        if (IsHost)
        {
            HostAbortMatch("host_left");
            return;
        }
        if (Session == null) return;
        var forfeit = Session.MakeForfeit(reason);
        SendToHost(MatchMessageTypes.Forfeit, forfeit);
        Session.ApplyForfeit(forfeit);
        try { window.IsGameRunning = false; } catch { }
        var oldSession = Session;
        Session = null;
        Phase = RoomPhase.Lobby;
        ActiveMatchId = "";
        if (SelfMember != null) SelfMember.Ready = false;
        ClearMatchTransient();
        CloseRequested?.Invoke();
        SetNotice("已弃权，入场费不退");
        RaiseChanged();
    }

    void LeaveBeforeStart()
    {
        if (IsHost) { CancelPreStart("host_cancelled"); return; }
        if (Phase == RoomPhase.Preparing)
        {
            SendToHost(MatchMessageTypes.PrepareAck, new PrepareAckMsg
            {
                MatchId = ActiveMatchId, Ok = false, Reason = "player_left"
            });
            HandleLocalCancel(new MatchCancelMsg { Mid = ActiveMatchId, Reason = "player_left" });
        }
        else if (Phase == RoomPhase.Committing)
        {
            SendToHost(MatchMessageTypes.CommitAck, new CommitAckMsg
            {
                MatchId = ActiveMatchId, Ok = false, Reason = "player_left"
            });
            HandleLocalCancel(new MatchCancelMsg { Mid = ActiveMatchId, Reason = "player_left" });
        }
        CloseRequested?.Invoke();
    }

    public void HostAbortMatch(string reason = "host_closed")
    {
        if (!IsHost || hostMatch == null) { CancelPreStart(reason); return; }
        if (!hostMatch.Ended)
        {
            hostMatch.Ended = true;
            var cancel = new MatchCancelMsg { Mid = ActiveMatchId, Reason = reason ?? "host_closed" };
            foreach (var p in hostMatch.Players)
            {
                if (p.Id == selfId) HandleLocalCancel(cancel);
                else if (p.Active) SendTo(p.Id, MatchMessageTypes.MatchCancel, cancel);
            }
        }
        ResetToLobby();
        CloseRequested?.Invoke();
        SetNotice("对局已作废，入场费已退还");
    }

    public void DetachWindow(object window)
    {
        if (window == null) return;
        RaiseChanged();
    }

    public void ReturnToLobby()
    {
        if (Phase == RoomPhase.Result)
        {
            ResetToLobby();
            if (IsHost) BroadcastRoomState();
            else SendHello();
        }
    }

    public void LeaveMatchWindow()
    {
        if (Phase == RoomPhase.Running)
        {
            if (IsHost) HostAbortMatch("host_closed");
            else ForfeitLocal("left");
        }
        else if (Phase is RoomPhase.Preparing or RoomPhase.Committing)
        {
            LeaveBeforeStart();
        }
        else if (Phase == RoomPhase.Result)
        {
            ReturnToLobby();
            CloseRequested?.Invoke();
        }
        else
        {
            CloseRequested?.Invoke();
        }
    }

    public void RequestCloseWindow()
    {
        // Window uses this to distinguish dialog confirmation externally.
        CloseRequested?.Invoke();
    }

    void ClearMatchTransient()
    {
        localCommitted = false;
        localCommittedPreInfo.Clear();
        localCommittedMatchId = "";
        consumedLocalSeqs.Clear();
        localAppliedCache.Clear();
        lastResyncAt = 0;
        lastMatchResult = null;
    }

    void ResetToLobby()
    {
        if (settlement.MultiplayerUnlocked)
            loadoutDraft.Prune(id => settlement.MatchItemStock(id));
        Phase = RoomPhase.Lobby;
        ActiveMatchId = "";
        pendingPrepareId = "";
        pendingSeed = 0;
        Session = null;
        hostMatch = null;
        ClearMatchTransient();
        foreach (var member in members)
        {
            member.Prepared = false;
            member.PrepareOk = false;
            member.Committed = false;
            member.CommitOk = false;
            member.Forfeited = false;
            if (member.Id != selfId) member.Ready = false;
        }
        var self = SelfMember;
        if (self != null)
        {
            self.Ready = false;
        }
        try { window.IsGameRunning = false; } catch { }
        if (IsHost)
        {
            NormalizeLobbySpectators();
            BroadcastRoomState();
        }
        RaiseChanged();
    }

    // ---------- Local (client/self) message handling ----------

    void ApplyLocalMatchStart(MatchStartMsg start)
    {
        if (start == null || !string.Equals(start.MatchId, ActiveMatchId, StringComparison.Ordinal)) return;
        if (Session != null) return;
        var loadout = new Dictionary<string, int>(localLoadoutInternal, StringComparer.Ordinal);
        var preInfo = localPreInfoInternal.ToList();
        if (IsHost && hostMatch != null)
        {
            var me = hostMatch.Find(selfId);
            if (me != null)
            {
                loadout = new Dictionary<string, int>(me.Items.Loadout, StringComparer.Ordinal);
                preInfo = me.Items.PreInfo.ToList();
            }
        }
        if (!IsHost)
        {
            // Client clocks are not synchronized; count down 3 seconds from local receipt.
            start.StartAtLocalMs = Now + MultiplayerRules.CountdownMs;
        }
        Session = new MatchSession(start, content, loadout, preInfo, selfId, () => nowMs(), SelfName);
        Session.Outbound += OnSessionOutbound;
        lastHostMessageAt = Now;
        Phase = RoomPhase.Running;
        try { window.IsGameRunning = true; } catch { }
        MatchStarted?.Invoke(Session);
        RaiseChanged();
    }

    void OnSessionOutbound(object dto)
    {
        if (dto == null) return;
        var type = dto switch
        {
            CastReportMsg => MatchMessageTypes.CastReport,
            CatchReportMsg => MatchMessageTypes.CatchReport,
            ItemUseMsg => MatchMessageTypes.ItemUse,
            HeartbeatMsg => MatchMessageTypes.Heartbeat,
            _ => 0
        };
        if (type == 0) return;
        if (IsHost)
        {
            switch (dto)
            {
                case CastReportMsg cast: HostReceiveCastReport(selfId, cast); break;
                case CatchReportMsg catchReport: HostReceiveCatchReport(selfId, catchReport); break;
                case ItemUseMsg use: HostReceiveItemUse(selfId, use); break;
                case HeartbeatMsg heartbeat: HostReceiveHeartbeat(selfId, heartbeat); break;
            }
        }
        else
        {
            SendToHost(type, dto);
        }
    }

    void ApplyLocalItemApplied(ItemAppliedMsg msg)
    {
        if (msg == null || Session == null) return;
        if (!string.Equals(msg.Mid, ActiveMatchId, StringComparison.Ordinal)) return;
        Session.ApplyItemApplied(msg);
        if (msg.ActorId == selfId && msg.Consumed)
        {
            if (consumedLocalSeqs.Add(msg.Seq))
            {
                if (Guid.TryParse(ActiveMatchId, out var matchGuid))
                {
                    var result = settlement.ConsumeMatchItem(matchGuid, msg.Seq, msg.ItemId);
                    if (!result.Ok) AddLog("consume_failed:" + result.Error);
                }
            }
        }
    }

    void HandleClientPrepare(PrepareMsg prepare)
    {
        if (prepare == null || string.IsNullOrWhiteSpace(prepare.MatchId)) return;
        var config = prepare.Config?.ToConfig() ?? MatchConfig.Default;
        bool validId = Guid.TryParse(prepare.MatchId, out _);
        bool ok = validId && config.Valid && prepare.Players != null && prepare.Players.Any(p => p.Id == selfId) &&
                  settlement.MultiplayerUnlocked && !settlement.ReadOnly;
        string reason = "";
        if (!settlement.MultiplayerUnlocked) reason = "未解锁多人对战";
        else if (settlement.ReadOnly) reason = "存档只读，无法参与对局";
        else if (!validId || !config.Valid) reason = "对局数据异常";
        else if (prepare.Players == null || !prepare.Players.Any(p => p.Id == selfId)) ok = false;
        ActiveMatchId = prepare.MatchId;
        Config = config;
        pendingPrepareId = prepare.MatchId;
        Phase = RoomPhase.Preparing;
        var ack = new PrepareAckMsg { MatchId = prepare.MatchId, Ok = ok, Reason = reason };
        SendToHost(MatchMessageTypes.PrepareAck, ack);
        RaiseChanged();
    }

    void HandleClientCommit(CommitMsg commit)
    {
        if (commit == null || !string.Equals(commit.MatchId, ActiveMatchId, StringComparison.Ordinal)) return;
        Phase = RoomPhase.Committing;
        try { window.IsGameRunning = true; } catch { }
        TradeResult result;
        if (Guid.TryParse(ActiveMatchId, out var matchGuid))
            result = settlement.CommitMatch(matchGuid, localLoadoutInternal, localPreInfoInternal);
        else result = new(false, 0, "对局数据异常");
        if (result.Ok)
        {
            localCommitted = true;
            localCommittedPreInfo.Clear();
            localCommittedPreInfo.AddRange(localPreInfoInternal);
            localCommittedMatchId = ActiveMatchId;
        }
        var ack = new CommitAckMsg { MatchId = ActiveMatchId, Ok = result.Ok, Reason = result.Ok ? "" : result.Error };
        SendToHost(MatchMessageTypes.CommitAck, ack);
        RaiseChanged();
    }

    bool ValidResult(MatchResultMsg msg)
    {
        if (msg.Rankings == null || msg.Rankings.Length == 0) return false;
        if (msg.WinnerIds == null || msg.WinnerIds.Length == 0) return false;
        int participants = Math.Clamp(Session?.Players.Count ?? MultiplayerRules.MinPlayers,
            MultiplayerRules.MinPlayers, MultiplayerRules.MaxPlayers);
        if (msg.Pot != MultiplayerRules.Pot(participants)) return false;
        var rank1 = msg.Rankings.Where(r => r.Rank == 1).Select(r => r.Id).OrderBy(x => x).ToArray();
        var winners = msg.WinnerIds.Distinct().OrderBy(x => x).ToArray();
        if (!rank1.SequenceEqual(winners)) return false;
        if (msg.Rankings.Any(r => r.Rank < 1 || r.Rank > MultiplayerRules.MaxPlayers)) return false;
        for (int i = 1; i < msg.Rankings.Length; i++)
            if (msg.Rankings[i].Rank < msg.Rankings[i - 1].Rank) return false;
        foreach (var r in msg.Rankings)
        {
            if (r.Score < 0 || r.BestGrams < 0 || r.BestScore < 0) return false;
            if (r.Id == 0) return false;
        }
        if (msg.Rankings.Select(r => r.Id).Distinct().Count() != msg.Rankings.Length) return false;
        if (msg.WinnerId != 0 && !msg.WinnerIds.Contains(msg.WinnerId)) return false;
        long winnerPool = MultiplayerRules.WinnerPool(participants);
        long each = winnerPool / msg.WinnerIds.Length;
        if (msg.PayoutEach != each) return false;
        if (msg.Payout != each * msg.WinnerIds.Length) return false;
        if (msg.Recycled != msg.Pot - msg.Payout) return false;
        return true;
    }

    void HandleLocalResult(MatchResultMsg msg)
    {
        if (msg == null || !string.Equals(msg.Mid, ActiveMatchId, StringComparison.Ordinal)) return;
        if (Session == null) return;
        if (!ValidResult(msg))
        {
            AddLog("invalid_result");
            return;
        }
        Session.ApplyResult(msg);
        if (Phase == RoomPhase.Running)
        {
            var myEntry = msg.Rankings?.FirstOrDefault(r => r.Id == selfId);
            var myScore = myEntry?.Score ?? Session.Score;
            var myBestGrams = myEntry?.BestGrams ?? Session.BestGrams;
            int rank = myEntry?.Rank ?? 4;
            bool winner = msg.WinnerIds?.Contains(selfId) == true || msg.WinnerId == selfId;
            long prize = winner ? msg.PayoutEach : 0;
            if (Guid.TryParse(ActiveMatchId, out var matchGuid))
            {
                if (!Session.LocalForfeited)
                {
                    var result = settlement.SettleMatch(matchGuid, Config.SiteId, Config.DurationMinutes,
                        Math.Max(1, (msg.Rankings?.Length ?? 2) - 1), rank, myScore, myBestGrams, prize);
                    if (!result.Ok) AddLog("settle_failed:" + result.Error);
                }
            }
            Phase = RoomPhase.Result;
            localCommitted = false;
            localCommittedPreInfo.Clear();
            localCommittedMatchId = "";
            try { window.IsGameRunning = false; } catch { }
            MatchEnded?.Invoke(Session, msg);
        }
        RaiseChanged();
    }

    void HandleLocalCancel(MatchCancelMsg msg)
    {
        if (msg == null) return;
        if (!string.IsNullOrEmpty(ActiveMatchId) &&
            !string.Equals(msg.Mid, ActiveMatchId, StringComparison.Ordinal)) return;
        if (Phase is RoomPhase.Preparing or RoomPhase.Committing)
        {
            if (localCommitted && Guid.TryParse(localCommittedMatchId, out var matchGuid))
            {
                var result = settlement.CancelMatchCommit(matchGuid, localCommittedPreInfo);
                if (!result.Ok) AddLog("cancel_commit_failed:" + result.Error);
            }
            localCommitted = false;
            localCommittedPreInfo.Clear();
            localCommittedMatchId = "";
            Session?.ApplyCancel(msg);
            var oldSession = Session;
            var oldPhase = Phase;
            ResetToLobby();
            if (oldPhase == RoomPhase.Committing)
                SetNotice("有人未确认入场，已取消开局并退款");
            else
                SetNotice(msg.Reason == "host_closed" ? "房主取消了开局" : "房主取消了开局");
            if (oldSession != null) MatchCanceled?.Invoke(oldSession, msg);
            return;
        }
        if (Phase == RoomPhase.Running)
        {
            bool forfeitedLocal = Session?.LocalForfeited == true;
            Session?.ApplyCancel(msg);
            if (!forfeitedLocal && Guid.TryParse(msg.Mid, out var matchGuid))
            {
                var result = settlement.RefundMatch(matchGuid);
                if (!result.Ok) AddLog("refund_failed:" + result.Error);
            }
            var oldSession = Session;
            ResetToLobby();
            SetNotice("对局已作废，入场费已退还");
            if (oldSession != null) MatchCanceled?.Invoke(oldSession, msg);
            CloseRequested?.Invoke();
            return;
        }
    }

    void HostAbortLocalWithoutHost()
    {
        HandleLocalCancel(new MatchCancelMsg { Mid = ActiveMatchId, Reason = "host_closed" });
    }

    void CancelLocalPreStart(string reason)
    {
        if (IsHost) { CancelPreStart(reason); return; }
        var msg = new MatchCancelMsg { Mid = ActiveMatchId, Reason = reason ?? "host_left" };
        HandleLocalCancel(msg);
    }

    void CancelLocalPreStartOrVoid(string reason)
    {
        if (Phase is RoomPhase.Preparing or RoomPhase.Committing)
            CancelLocalPreStart(reason);
        else if (Phase == RoomPhase.Running)
            HandleLocalCancel(new MatchCancelMsg { Mid = ActiveMatchId, Reason = reason ?? "host_left" });
    }

    // ---------- Timers / snapshots / end ----------

    void OnTimer()
    {
        if (detaching || !attached) return;
        long now = Now;
        if (IsHost)
        {
            if (Phase == RoomPhase.Preparing && prepareDeadlineMs > 0 && now > prepareDeadlineMs)
            {
                if (!Participants().All(p => p.Prepared && p.PrepareOk))
                {
                    CancelPreStart("prepare_timeout");
                    return;
                }
            }
            if (Phase == RoomPhase.Committing && commitDeadlineMs > 0 && now > commitDeadlineMs)
            {
                if (!Participants().All(p => p.Committed && p.CommitOk))
                {
                    CancelPreStart("commit_timeout");
                    return;
                }
            }
            if (Phase == RoomPhase.Running && hostMatch != null && !hostMatch.Ended)
            {
                foreach (var p in hostMatch.Players)
                    if (p.Items.Pending != null && now >= p.Items.Pending.ResolveAtMs)
                        ResolvePendingInterference(p, now);
                CheckHostEnd(now);
                if (hostMatch == null || hostMatch.Ended) return;
                if (now - hostMatch.LastSnapshotAtMs >= MultiplayerRules.SnapshotIntervalMs)
                {
                    hostMatch.LastSnapshotAtMs = now;
                    SendSnapshot(now);
                    RefreshOmniReveals(now);
                }
            }
            return;
        }
        // Client: ask host to resend the result once the clock runs out.
        if (Phase == RoomPhase.Running && Session != null && !Session.Finished && !Session.Canceled &&
            Session.RemainingMs <= 0 && now - lastResyncAt > 1500)
        {
            lastResyncAt = now;
            SendToHost(MatchMessageTypes.ResyncRequest, new ResyncRequestMsg { Mid = ActiveMatchId });
        }
        // Client liveness watchdog.
        if (Phase is RoomPhase.Preparing or RoomPhase.Committing or RoomPhase.Running)
        {
            if (lastHostMessageAt == 0) lastHostMessageAt = now;
            if (now - lastHostMessageAt > 6000)
                CancelLocalPreStartOrVoid("host_timeout");
        }
    }

    void CheckHostEnd(long now)
    {
        if (!IsHost || hostMatch == null || hostMatch.Ended) return;
        var active = hostMatch.Players.Where(p => p.Active).ToList();
        if (active.Count < MultiplayerRules.MinPlayers)
        {
            hostMatch.Ended = true;
            var cancel = new MatchCancelMsg { Mid = ActiveMatchId, Reason = "not_enough_players" };
            foreach (var p in hostMatch.Players)
            {
                if (p.Id == selfId) HandleLocalCancel(cancel);
                else if (p.Active) SendTo(p.Id, MatchMessageTypes.MatchCancel, cancel);
            }
            ResetToLobby();
            CloseRequested?.Invoke();
            return;
        }
        if (now < hostMatch.DeadlineMs) return;
        hostMatch.Ended = true;
        var settlementResult = MatchRules.Settle(active.Select(p => new MatchStanding(
            p.Id, p.Score, p.BestGrams, p.BestScore, p.ReachedAtMs)), hostMatch.ParticipantCount);
        var result = new MatchResultMsg
        {
            Mid = ActiveMatchId,
            Rankings = settlementResult.Rankings.Select(r => new RankingDto
            {
                Id = r.Id, Rank = r.Rank, Score = r.Score, BestGrams = r.BestGrams, BestScore = r.BestScore
            }).ToArray(),
            WinnerId = settlementResult.WinnerIds.FirstOrDefault(),
            WinnerIds = settlementResult.WinnerIds,
            Pot = settlementResult.Pot,
            Payout = settlementResult.Payout,
            PayoutEach = settlementResult.PayoutEach,
            Recycled = settlementResult.Recycled,
            Reason = "time"
        };
        lastMatchResult = result;
        foreach (var p in hostMatch.Players)
        {
            if (p.Id == selfId) DeliverLocal(result);
            else if (p.Active) SendTo(p.Id, MatchMessageTypes.MatchResult, result);
            else if (p.Connected) SendTo(p.Id, MatchMessageTypes.MatchResult, result);
        }
    }

    void SendSnapshot(long now, ulong only = 0)
    {
        if (!IsHost || hostMatch == null) return;
        var msg = new ScoreSnapshotMsg
        {
            Mid = ActiveMatchId,
            RemainingMs = Math.Max(0, hostMatch.DeadlineMs - Math.Max(now, hostMatch.StartAtMs)),
            Phase = "running",
            Scores = hostMatch.Players.Select(p => new ScoreEntryDto
            {
                Id = p.Id,
                Score = p.Score,
                Catches = p.Catches,
                Status = p.Forfeited ? "offline" : p.Status,
                Active = p.Items.VisibleEffects(now).Select(e => e.ItemId).Distinct().ToArray(),
                UsesLeft = p.Items.UsesLeft,
                BestGrams = p.BestGrams,
                BestScore = p.BestScore,
                Connected = p.Connected
            }).ToArray()
        };
        if (only != 0)
        {
            if (only == selfId) DeliverLocal(msg);
            else SendTo(only, MatchMessageTypes.ScoreSnapshot, msg);
            return;
        }
        Broadcast(MatchMessageTypes.ScoreSnapshot, msg, playersOnly: true);
    }

    public void TickNow() => Post(OnTimer);
}

// Small helpers kept outside MatchItemPlayerState to keep mirror logic readable.
internal static class MatchItemStateExtensions
{
    public static void RemoveNextCastEffectForCast(this MatchItemPlayerState state, int castIndex)
    {
        state.Effects.RemoveAll(e => e.NextCast && e.CastIndex == castIndex);
    }
}
