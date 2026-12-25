using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json;
using VPet.Plugin.Fisher;
using VPet_Simulator.Windows.Interface;

internal sealed class FakeFriend : IMPFriend
{
    public ulong FriendID { get; init; }
    public string Name { get; init; } = "";
    public ulong LobbyID { get; init; }
    public bool IsMe { get; init; }
}

internal sealed class FakeWindow : IMPWindows
{
    readonly FakeNet net;
    readonly List<IMPFriend> friends = [];
    public ulong ID { get; }
    public string DisplayName { get; }
    public ulong LobbyID { get; }
    public IEnumerable<IMPFriend> Friends => friends;
    public ulong HostID { get; }
    public bool IsHost { get; }
    public bool IsGameRunning { get; set; }
    public System.Windows.Controls.TabControl TabControl => null;
    public bool Joinable { get; set; }
    public List<string> Logs { get; } = [];
    public event Action<ulong> OnMemberLeave;
    public event Action<ulong> OnMemberJoined;
    public event Action<ulong, MPMessage> ReceivedMessage;
    public event Action ClosingMutiPlayer;

    public FakeWindow(FakeNet net, ulong id, string name, bool isHost, ulong hostId, ulong lobbyId)
    {
        this.net = net;
        ID = id;
        DisplayName = name;
        IsHost = isHost;
        HostID = hostId;
        LobbyID = lobbyId;
        net.Register(this);
    }

    public void SetFriends(params FakeFriend[] list)
    {
        friends.Clear();
        friends.AddRange(list);
    }

    public bool SendMessage(ulong to, MPMessage message)
    {
        net.Enqueue(this, to, message);
        return true;
    }

    public bool SendMessageALL(MPMessage message)
    {
        net.Broadcast(this, message);
        return true;
    }

    public void Log(string message) => Logs.Add(message ?? "");

    public void Receive(ulong from, MPMessage message)
    {
        if (message.To == 0) message.To = ID;
        ReceivedMessage?.Invoke(from, message);
    }

    public void TriggerJoined(ulong id) => OnMemberJoined?.Invoke(id);
    public void TriggerLeft(ulong id) => OnMemberLeave?.Invoke(id);
    public void TriggerClose() => ClosingMutiPlayer?.Invoke();

    public void SendRaw(ulong to, int type, string content)
    {
        var msg = new MPMessage { Type = type, To = to };
        msg.SetContent(content);
        net.Enqueue(this, to, msg);
    }
}

internal sealed class FakeNet
{
    readonly List<FakeWindow> windows = [];
    readonly List<(ulong From, ulong To, MPMessage Msg)> queue = [];
    public long Now { get; set; } = 1_000_000;
    public Func<FakeWindow, int, bool> Drop;
    public int Delivered { get; private set; }

    public void Register(FakeWindow window) => windows.Add(window);

    public void Enqueue(FakeWindow from, ulong to, MPMessage message)
    {
        message.To = to;
        queue.Add((from.ID, to, message));
    }

    public void Broadcast(FakeWindow from, MPMessage message)
    {
        foreach (var target in windows)
        {
            if (target.ID == from.ID) continue;
            Enqueue(from, target.ID, message);
        }
    }

    public int Pump()
    {
        int count = 0;
        while (queue.Count > 0)
        {
            if (++count > 20000) throw new Exception("Multiplayer network loop");
            var head = queue[0];
            queue.RemoveAt(0);
            var target = windows.FirstOrDefault(w => w.ID == head.To);
            if (target == null) continue;
            if (Drop != null && Drop(target, head.Msg.Type)) continue;
            Delivered++;
            target.Receive(head.From, head.Msg);
        }
        return count;
    }
}

internal sealed class RoomWorld : IDisposable
{
    readonly ContentSnapshot content;
    readonly DirectoryInfo previous;
    readonly string hostFolder;
    readonly string guestFolder;
    readonly string thirdFolder;
    public FakeNet Net { get; } = new();
    public FakeWindow HostWin { get; }
    public FakeWindow GuestWin { get; }
    public FakeWindow ThirdWin { get; }
    public SettlementService HostSvc { get; }
    public SettlementService GuestSvc { get; }
    public SettlementService ThirdSvc { get; }
    public MatchRoom HostRoom { get; }
    public MatchRoom GuestRoom { get; }
    public MatchRoom ThirdRoom { get; }

    public RoomWorld(DirectoryInfo root, ContentSnapshot content, string name, long seed,
        long hostCoins = 500, long guestCoins = 500, bool hostUnlocked = true, bool guestUnlocked = true,
        bool includeThird = false)
    {
        this.content = content;
        previous = ExtensionValue.Current;
        hostFolder = MultiplayerTests.Node(root, name + "-host");
        guestFolder = MultiplayerTests.Node(root, name + "-guest");
        HostSvc = MultiplayerTests.With(hostFolder,
            () => new SettlementService(() => content, () => hostUnlocked));
        GuestSvc = MultiplayerTests.With(guestFolder,
            () => new SettlementService(() => content, () => guestUnlocked));
        MultiplayerTests.With(hostFolder, () =>
        {
            ModStorage.Update(j => { j.Coins = hostCoins; return true; }, content);
            HostSvc.Reload();
        });
        MultiplayerTests.With(guestFolder, () =>
        {
            ModStorage.Update(j => { j.Coins = guestCoins; return true; }, content);
            GuestSvc.Reload();
        });
        HostWin = new FakeWindow(Net, 10, "Host", true, 10, 777);
        GuestWin = new FakeWindow(Net, 11, "Guest", false, 10, 777);
        var hostList = new List<FakeFriend>
        {
            new() { FriendID = 10, Name = "Host", LobbyID = 777, IsMe = true },
            new() { FriendID = 11, Name = "Guest", LobbyID = 777, IsMe = false }
        };
        var guestList = new List<FakeFriend>
        {
            new() { FriendID = 10, Name = "Host", LobbyID = 777, IsMe = false },
            new() { FriendID = 11, Name = "Guest", LobbyID = 777, IsMe = true }
        };
        if (includeThird)
        {
            thirdFolder = MultiplayerTests.Node(root, name + "-third");
            ThirdSvc = MultiplayerTests.With(thirdFolder,
                () => new SettlementService(() => content, () => guestUnlocked));
            MultiplayerTests.With(thirdFolder, () =>
            {
                ModStorage.Update(j => { j.Coins = guestCoins; return true; }, content);
                ThirdSvc.Reload();
            });
            ThirdWin = new FakeWindow(Net, 12, "Third", false, 10, 777);
            hostList.Add(new FakeFriend { FriendID = 12, Name = "Third", LobbyID = 777, IsMe = false });
            guestList.Add(new FakeFriend { FriendID = 12, Name = "Third", LobbyID = 777, IsMe = false });
            ThirdWin.SetFriends(
                new FakeFriend { FriendID = 10, Name = "Host", LobbyID = 777, IsMe = false },
                new FakeFriend { FriendID = 11, Name = "Guest", LobbyID = 777, IsMe = false },
                new FakeFriend { FriendID = 12, Name = "Third", LobbyID = 777, IsMe = true });
            ThirdRoom = new MatchRoom(ThirdWin, ThirdSvc, () => content, Dispatch(thirdFolder), () => Net.Now, () => seed, false);
        }
        HostWin.SetFriends(hostList.ToArray());
        GuestWin.SetFriends(guestList.ToArray());
        HostRoom = new MatchRoom(HostWin, HostSvc, () => content, Dispatch(hostFolder), () => Net.Now, () => seed, false);
        GuestRoom = new MatchRoom(GuestWin, GuestSvc, () => content, Dispatch(guestFolder), () => Net.Now, () => seed, false);
        HostRoom.Attach();
        GuestRoom.Attach();
        ThirdRoom?.Attach();
        Net.Pump();
    }

    Action<Action> Dispatch(string folder) => action =>
    {
        var prev = ExtensionValue.Current;
        ExtensionValue.Current = new DirectoryInfo(folder);
        try { action(); }
        finally { ExtensionValue.Current = prev; }
    };

    public void WithHost(Action action) => MultiplayerTests.With(hostFolder, action);
    public T WithHost<T>(Func<T> func) => MultiplayerTests.With(hostFolder, func);
    public void WithGuest(Action action) => MultiplayerTests.With(guestFolder, action);
    public T WithGuest<T>(Func<T> func) => MultiplayerTests.With(guestFolder, func);
    public void WithThird(Action action) => MultiplayerTests.With(thirdFolder, action);
    public T WithThird<T>(Func<T> func) => MultiplayerTests.With(thirdFolder, func);
    public void Pump() => Net.Pump();
    public void TickHost() { HostRoom.TickNow(); Net.Pump(); }
    public void TickGuest() { GuestRoom.TickNow(); Net.Pump(); }
    public void TickThird() { ThirdRoom?.TickNow(); Net.Pump(); }
    public void Buy(bool host, string itemId, int count = 1)
    {
        if (host) WithHost(() => { for (int i = 0; i < count; i++) MultiplayerTests.R(HostSvc.BuyMatchItem(itemId).Ok, "buy " + itemId); });
        else WithGuest(() => { for (int i = 0; i < count; i++) MultiplayerTests.R(GuestSvc.BuyMatchItem(itemId).Ok, "buy " + itemId); });
    }
    public void BuyThird(string itemId, int count = 1) =>
        WithThird(() => { for (int i = 0; i < count; i++) MultiplayerTests.R(ThirdSvc.BuyMatchItem(itemId).Ok, "third buy " + itemId); });
    public Journal JournalOf(bool host) =>
        host ? WithHost(() => ModStorage.Open(content).Journal) : WithGuest(() => ModStorage.Open(content).Journal);
    public Journal ThirdJournal() => WithThird(() => ModStorage.Open(content).Journal);
    public long Coins(bool host) => JournalOf(host).Coins;
    public void Dispose()
    {
        try { if (ThirdRoom != null) WithThird(() => ThirdRoom.Detach()); } catch { }
        try { WithGuest(() => GuestRoom.Detach()); } catch { }
        try { WithHost(() => HostRoom.Detach()); } catch { }
        ExtensionValue.Current = previous;
    }
}

internal static class MultiplayerTests
{
    internal static void R(bool condition, string message)
    {
        if (!condition) throw new Exception("Multiplayer: " + message);
    }

    internal static string Node(DirectoryInfo root, string name)
    {
        var sub = root.CreateSubdirectory(name);
        ExtensionValue.Current = sub;
        return sub.FullName;
    }

    internal static string StorageFolder(DirectoryInfo root, string name) =>
        With(Node(root, name), () => ExtensionValue.GetMODStorage("Fisher"));

    internal static void With(string folder, Action action)
    {
        var prev = ExtensionValue.Current;
        ExtensionValue.Current = new DirectoryInfo(folder);
        try { action(); }
        finally { ExtensionValue.Current = prev; }
    }

    internal static T With<T>(string folder, Func<T> func)
    {
        var prev = ExtensionValue.Current;
        ExtensionValue.Current = new DirectoryInfo(folder);
        try { return func(); }
        finally { ExtensionValue.Current = prev; }
    }

    static bool Near(double a, double b) => Math.Abs(a - b) < 1e-9;

    public static void Run(ContentSnapshot content)
    {
        var prev = ExtensionValue.Current;
        var root = Directory.CreateTempSubdirectory("fisher-multiplayer-");
        try
        {
            CatalogAndItems();
            RulesAndScoring(content);
            ProtocolAndLimits();
            SettlementTransactions(root, content);
            StoryUnlockAndIntro(content);
            UnlockGate(content, root);
            ItemFlowAndFullMatch(root, content);
            Inf4ResolveShieldAndInfo(root, content);
            Inf4DelayedShield(root, content);
            Inf4SecondIntImmediate(root, content);
            CommitTimeoutRollback(root, content);
            ForfeitAndHostAbort(root, content);
            MalformedPacketsAndLeaveJoin(root, content);
            Console.WriteLine("PASS multiplayer catalog, items, INF-4, scoring/tiebreak/pool, deterministic casts, protocol/limits, Rev5 transactions, unlock/story, host-authoritative room flow, rollback/forfeit/abort and malformed packets");
        }
        finally
        {
            ExtensionValue.Current = prev;
            try { root.Delete(true); } catch { }
        }
    }

    static void CatalogAndItems()
    {
        R(MatchItems.All.Length == 25 && MatchItems.All.Select(i => i.Id).Distinct().Count() == 25, "25 unique items");
        R(MatchItems.All.Count(i => i.Category == MatchItemCategory.Defense) == 6 &&
          MatchItems.All.Count(i => i.Category == MatchItemCategory.Interference) == 7 &&
          MatchItems.All.Count(i => i.Category == MatchItemCategory.Acceleration) == 3 &&
          MatchItems.All.Count(i => i.Category == MatchItemCategory.Information) == 6 &&
          MatchItems.All.Count(i => i.Category == MatchItemCategory.Economy) == 3, "category counts");
        var expectedPrice = new Dictionary<string, int>
        {
            ["DEF-1"] = 12, ["DEF-2a"] = 8, ["DEF-2b"] = 14, ["DEF-2c"] = 22, ["DEF-3a"] = 25, ["DEF-3b"] = 10,
            ["INT-1a"] = 5, ["INT-1b"] = 7, ["INT-1c"] = 9, ["INT-2a"] = 6, ["INT-2b"] = 9, ["INT-2c"] = 12,
            ["INT-3"] = 12, ["ACC-1"] = 8, ["ACC-2"] = 10, ["ACC-3"] = 15, ["INF-1"] = 6, ["INF-2"] = 12,
            ["INF-3"] = 18, ["INF-4a"] = 10, ["INF-4b"] = 18, ["INF-4c"] = 28, ["ECO-1"] = 6, ["ECO-2"] = 12,
            ["ECO-3"] = 18
        };
        foreach (var item in MatchItems.All)
        {
            R(expectedPrice[item.Id] == item.Price, "price " + item.Id);
            R(!string.IsNullOrWhiteSpace(MatchItemTexts.Name(item.Id)) &&
              !string.IsNullOrWhiteSpace(MatchItemTexts.Description(item.Id)), "text " + item.Id);
            R(MatchItems.IsValidId(item.Id) && MatchItems.Get(item.Id) == item, "lookup " + item.Id);
        }
        R(MatchItems.IsPreGameInfo("INF-2") && MatchItems.IsPreGameInfo("INF-3") &&
          !MatchItems.IsPreGameInfo("INF-4a") && !MatchItems.IsPreGameInfo("INF-1"), "pre-game info ids");
        R(MatchItems.MaxLoadout == 5 && MatchItems.MaxUsesPerMatch == 3 && MatchItems.SharedCooldownMs == 15_000 &&
          MatchItems.MaxInf4Uses == 1 && MatchItems.Inf4DelayMs == 3_000 && MatchItems.MaxStockPerItem == 99,
            "item limits");
        R(MatchItems.WaitSpeedDelta("INT-1a") == -0.10 && MatchItems.WaitSpeedDelta("INT-1b") == -0.15 &&
          MatchItems.WaitSpeedDelta("INT-1c") == -0.20 && MatchItems.WaitSpeedDelta("ACC-1") == 0.35 &&
          MatchItems.WaitSpeedDelta("DEF-3b") == -0.15 && MatchItems.WaitSpeedDelta("ECO-2") == -0.15,
            "wait speed deltas");
        R(MatchItems.TensionDelta("INT-2a") == 0.10 && MatchItems.TensionDelta("INT-2b") == 0.15 &&
          MatchItems.TensionDelta("INT-2c") == 0.20 && MatchItems.TensionDelta("DEF-3a") == -0.15 &&
          MatchItems.TensionDelta("ACC-2") == 0.20 && MatchItems.TensionDelta("ACC-3") == 0.35 &&
          MatchItems.TensionDelta("ECO-3") == 0.25, "tension deltas");
        R(MatchItems.UnhookDelta("DEF-3a") == -0.35 && MatchItems.UnhookDelta("INT-2c") == 0.20 &&
          MatchItems.UnhookDelta("ACC-2") == 0.15 && MatchItems.UnhookDelta("ACC-3") == 0.30 &&
          MatchItems.UnhookDelta("ECO-1") == 0.15 && MatchItems.UnhookDelta("ECO-2") == 0.15 &&
          MatchItems.UnhookDelta("ECO-3") == 0.25, "unhook deltas");
        R(MatchItems.StaminaDrainBonus("ACC-2") == 0.30 && MatchItems.StaminaDrainBonus("ACC-3") == 0.50 &&
          MatchItems.MaxStaminaPenalty("ECO-1") == 0.15 && MatchItems.MaxStaminaPenalty("ECO-2") == 0.15 &&
          MatchItems.ScoreBonus("ACC-3") == 0.10 && MatchItems.ScoreBonus("ECO-1") == 0.20 &&
          MatchItems.ScoreBonus("ECO-2") == 0.30 && MatchItems.ScoreBonus("ECO-3") == 0.50 &&
          MatchItems.ReactionMultiplier("ACC-1") == 0.80 && MatchItems.ReactionMultiplier("ACC-3") == 0.90 &&
          MatchItems.ReactionMultiplier("ECO-3") == 0.85 && MatchItems.IntDurationMultiplier("ACC-1") == 1.25,
            "cost multipliers");

        // Pre-game info consumes one carried copy and one use at initialize.
        var state = new MatchItemPlayerState
        {
            PlayerId = 1,
            Loadout = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["INF-2"] = 1, ["INF-3"] = 1, ["DEF-1"] = 2, ["INT-3"] = 1
            },
            PreInfo = new HashSet<string>(StringComparer.Ordinal) { "INF-2", "INF-3" }
        };
        state.Initialize(1000);
        R(state.UsesUsed == 2 && state.UsesLeft == 1 && state.Remaining("INF-2") == 0 &&
          state.Remaining("INF-3") == 0 && state.Remaining("DEF-1") == 2, "pre-game info consumption");
        R(state.UseRejection("INF-2", 2000) == "该道具本局已不可用", "pre-game cannot be used in-match");
        R(state.UseRejection("DEF-1", 2000) == "", "first in-match use has no cooldown");
        state.RecordUse("DEF-1", 2000);
        R(state.UsesUsed == 3 && state.Remaining("DEF-1") == 1 && state.UseRejection("DEF-1", 16_999) == "已达每局使用上限",
            "use count limit");
        R(state.UseRejection("DEF-1", 16_999) == "已达每局使用上限", "max uses beats cooldown");
        R(state.UseRejection("ACC-1", 2000) == "该道具本局不可用", "uncarried item rejected");

        // Cooldown, max uses, INF-4 once, shield and clean.
        var s = new MatchItemPlayerState
        {
            PlayerId = 2,
            Loadout = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["INF-4a"] = 2, ["DEF-2a"] = 1, ["INT-1a"] = 1, ["DEF-1"] = 1, ["ACC-1"] = 1, ["ECO-3"] = 1
            }
        };
        s.Initialize(1000);
        R(s.UseRejection("INT-1a", 1000) == "", "initial use allowed");
        s.RecordUse("INT-1a", 1000);
        R(s.UseRejection("DEF-2a", 15_999) == "共享冷却中", "shared cooldown");
        R(s.UseRejection("DEF-2a", 16_000) == "", "cooldown expires at 15s");
        R(s.UseRejection("INF-4a", 16_000) == "", "inf4 first use");
        s.RecordUse("INF-4a", 16_000);
        R(s.UseRejection("INF-4a", 31_001) == "该道具本局已不可用", "inf4 once per match");
        R(s.UseRejection("INF-4a", 16_001) == "该道具本局已不可用", "inf4 limit precedes cooldown");
        s.AddEffect(MatchItems.Get("INF-4a"), "INF-4a", 16_000, 10_000);
        R(s.HasActiveInf4(20_000), "inf4 active");
        R(s.TriggerInf4(20_000) && !s.HasActiveInf4(20_000), "inf4 triggers once and ends");
        R(!s.TriggerInf4(20_000), "inf4 cannot trigger twice");
        s.AddEffect(MatchItems.Get("DEF-2a"), "DEF-2a", 20_000, 10_000, shield: true);
        R(s.ActiveShield(25_000) != null && s.ConsumeShield(25_000) && !s.ConsumeShield(25_000),
            "DEF-2 absorbs one interference");
        s.AddEffect(MatchItems.Get("DEF-2a"), "DEF-2a", 30_000, 10_000, shield: true);
        R(s.ActiveShield(40_001) == null, "expired shield disappears");

        var conflict = new MatchItemPlayerState
        {
            PlayerId = 3,
            Loadout = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["INT-1c"] = 1, ["INT-2c"] = 1, ["INT-3"] = 1, ["DEF-3a"] = 1, ["ACC-3"] = 1, ["ECO-3"] = 1
            }
        };
        conflict.Initialize(1000);
        conflict.AddEffect(MatchItems.Get("INT-1a"), "INT-1a", 1000, 12_000);
        conflict.AddEffect(MatchItems.Get("INT-2c"), "INT-2c", 1000, 10_000);
        conflict.AddEffect(MatchItems.Get("INT-3"), "INT-3", 1000, 8_000);
        var fx = conflict.BuildEffects(5000);
        R(Near(fx.WaitSpeedDelta, -0.10) && Near(fx.TensionDelta, 0.20) && Near(fx.UnhookDelta, 0.20) &&
          fx.HideHints, "interference families coexist and add");
        // Same-family variant replaces rather than stacks.
        conflict.RemoveFamily("INT-1");
        conflict.AddEffect(MatchItems.Get("INT-1c"), "INT-1c", 5000, 12_000);
        R(Near(conflict.BuildEffects(6000).WaitSpeedDelta, -0.20), "INT-1 variant replaces and caps at -20%");
        // DEF-3 + INT-2c = +5% tension, -15% unhook.
        var combo = new MatchItemPlayerState { PlayerId = 4 };
        combo.Initialize(0);
        combo.AddEffect(MatchItems.Get("DEF-3a"), "DEF-3a", 0, 10_000);
        combo.AddEffect(MatchItems.Get("INT-2c"), "INT-2c", 0, 10_000);
        var cfx = combo.BuildEffects(1000);
        R(Near(cfx.TensionDelta, 0.05) && Near(cfx.UnhookDelta, -0.15) &&
          Near(cfx.WaitSpeedMultiplier, 1) && cfx.SlackGraceSeconds == 0.8, "DEF-3 + INT-2c net values");
        // ACC-2 + INT-2c = +40% tension, +35% unhook.
        var combo2 = new MatchItemPlayerState { PlayerId = 5 };
        combo2.Initialize(0);
        combo2.AddEffect(MatchItems.Get("ACC-2"), "ACC-2", 0, 10_000);
        combo2.AddEffect(MatchItems.Get("INT-2c"), "INT-2c", 0, 10_000);
        var c2 = combo2.BuildEffects(1000);
        R(Near(c2.TensionDelta, 0.40) && Near(c2.UnhookDelta, 0.35) && Near(c2.StaminaDrainMult, 1.30) &&
          c2.SlackGraceSeconds == 0.5, "ACC-2 + INT-2c net values");
        // DEF-3b wait slowdown refreshes independently from the shared DEF-3 positive effect.
        var slow = new MatchItemPlayerState { PlayerId = 10 };
        slow.Initialize(0);
        slow.AddEffect(MatchItems.Get("DEF-3b"), "DEF-3b", 0, 10_000);
        var slowFx = slow.BuildEffects(1000);
        R(Near(slowFx.WaitSpeedDelta, -0.15) && Near(slowFx.TensionDelta, -0.15) &&
          Near(slowFx.UnhookDelta, -0.35) && slowFx.SlackGraceSeconds == 0.8, "DEF-3b combined effect once");
        slow.RemoveFamily("DEF-3");
        slow.AddEffect(MatchItems.Get("DEF-3a"), "DEF-3a", 5000, 10_000);
        var slowPlusA = slow.BuildEffects(6000);
        R(Near(slowPlusA.WaitSpeedDelta, -0.15) && Near(slowPlusA.TensionDelta, -0.15) &&
          Near(slowPlusA.UnhookDelta, -0.35), "DEF-3a refreshes positive and keeps DEF-3b slowdown");
        var afterSlowExpiry = slow.BuildEffects(11_000);
        R(Near(afterSlowExpiry.WaitSpeedDelta, 0) && Near(afterSlowExpiry.TensionDelta, -0.15) &&
          Near(afterSlowExpiry.UnhookDelta, -0.35), "DEF-3b slowdown expires independently");
        slow.RemoveFamily("DEF-3b-slow");
        slow.AddEffect(MatchItems.Get("DEF-3b"), "DEF-3b", 12_000, 10_000);
        R(Near(slow.BuildEffects(13_000).WaitSpeedDelta, -0.15), "DEF-3b reapplies slowdown");

        // ACC / ECO mutual exclusion and score cap (ACC-3 + ECO-3 = 0.60).
        var acc = new MatchItemPlayerState { PlayerId = 6 };
        acc.Initialize(0);
        acc.RemoveCategory(MatchItemCategory.Acceleration);
        acc.AddEffect(MatchItems.Get("ACC-1"), "ACC-1", 0, 12_000);
        acc.RemoveCategory(MatchItemCategory.Acceleration);
        acc.AddEffect(MatchItems.Get("ACC-3"), "ACC-3", 0, 8_000);
        var afx = acc.BuildEffects(1000);
        R(Near(afx.WaitSpeedDelta, 0) && Near(afx.ScoreBonus, 0.10) && Near(afx.ReactionMult, 0.90) &&
          Near(afx.StaminaDrainMult, 1.50), "acceleration mutual exclusion");
        var eco = new MatchItemPlayerState { PlayerId = 7 };
        eco.Initialize(0);
        eco.RemoveCategory(MatchItemCategory.Economy);
        eco.AddEffect(MatchItems.Get("ECO-1"), "ECO-1", 0, int.MaxValue, nextCast: false);
        eco.RemoveCategory(MatchItemCategory.Economy);
        eco.AddEffect(MatchItems.Get("ECO-3"), "ECO-3", 0, 15_000);
        eco.RemoveCategory(MatchItemCategory.Economy);
        eco.AddEffect(MatchItems.Get("ECO-3"), "ECO-3", 0, 15_000);
        var efx = eco.BuildEffects(1000);
        R(Near(efx.ScoreBonus, 0.50) && Near(efx.TensionDelta, 0.25) && Near(efx.UnhookDelta, 0.25),
            "economy mutual exclusion");
        // ECO-1 one-shot applies only to the assigned cast.
        var one = new MatchItemPlayerState { PlayerId = 8 };
        one.Initialize(0);
        one.AddEffect(MatchItems.Get("ECO-1"), "ECO-1", 0, int.MaxValue, nextCast: true, castIndex: -1);
        R(Near(one.BuildEffects(1000, 0).ScoreBonus, 0), "ECO-1 waits for its assigned cast");
        one.AssignNextCast(0);
        R(Near(one.BuildEffects(1000, 0).ScoreBonus, 0.20), "ECO-1 applies to assigned cast");
        R(Near(one.BuildEffects(1000, 0).ScoreBonus, 0.20) && Near(one.BuildEffects(1000, 1).ScoreBonus, 0),
            "ECO-1 one-shot only current cast");
        one.RemoveNextCastEffectForCast(0);
        R(Near(one.BuildEffects(1000, 1).ScoreBonus, 0), "ECO-1 removed after cast");
        // DEF-1 clears interference only, not acceleration/economy costs.
        var purge = new MatchItemPlayerState { PlayerId = 9 };
        purge.Initialize(0);
        purge.AddEffect(MatchItems.Get("INT-1c"), "INT-1c", 0, 12_000);
        purge.AddEffect(MatchItems.Get("ACC-1"), "ACC-1", 0, 12_000);
        purge.AddEffect(MatchItems.Get("ECO-3"), "ECO-3", 0, 15_000);
        purge.ClearInterference();
        var pfx = purge.BuildEffects(1000);
        R(Near(pfx.WaitSpeedMultiplier, 1.35) && Near(pfx.ScoreBonus, 0.50) && Near(pfx.UnhookDelta, 0.25),
            "DEF-1 only clears interference");
        R(MatchRules.Profile.Mode == FishingMode.Custom && Near(MatchRules.Profile.WaitMin, 6) &&
          Near(MatchRules.Profile.WaitMax, 14) && Near(MatchRules.Profile.DirectBiteChance, 0.16) &&
          Near(MatchRules.Profile.NibbleLambda, 0.14) && MatchRules.Profile.MaxNibbles == 8 &&
          Near(MatchRules.Profile.UnhookBase, 20) && Near(MatchRules.Profile.RecoverRate, 10) &&
          Near(MatchRules.Profile.ShallowPenalty, 18) && Near(MatchRules.Profile.BarSpeed, 1.08) &&
          !MatchRules.Profile.AllowsAutoFishing, "fixed arena profile");
    }

    static void RulesAndScoring(ContentSnapshot content)
    {
        R(MultiplayerRules.EntryFee == 50 && MultiplayerRules.MinPlayers == 2 && MultiplayerRules.MaxPlayers == 4 &&
          MultiplayerRules.CountdownMs == 3000 && MultiplayerRules.CommitDeadlineMs == 8000 &&
          MultiplayerRules.SnapshotIntervalMs == 1000 && MultiplayerRules.ProtocolVersion == 1, "rules constants");
        R(MultiplayerRules.Pot(2) == 100 && MultiplayerRules.WinnerPool(2) == 90 && MultiplayerRules.Recycled(2) == 10 &&
          MultiplayerRules.Pot(3) == 150 && MultiplayerRules.WinnerPool(3) == 127 && MultiplayerRules.Recycled(3) == 23 &&
          MultiplayerRules.Pot(4) == 200 && MultiplayerRules.WinnerPool(4) == 160 && MultiplayerRules.Recycled(4) == 40,
            "pot and winner pool table");
        R(matchConfigValid(), "config validation");
        R(MatchConfig.Default == new MatchConfig("lake", 3) &&
          MatchConfig.AllowedDurations.SequenceEqual(new[] { 3, 5, 7, 10 }) &&
          MatchConfig.AllowedSites.SequenceEqual(new[] { "lake", "creek", "coast" }), "config defaults");

        // Ties and tie-break order.
        var a = new MatchStanding(1, 100, 500, 80, 1000);
        var b = new MatchStanding(2, 100, 400, 90, 500);
        var c = new MatchStanding(3, 100, 500, 80, 900);
        var d = new MatchStanding(4, 100, 500, 80, 800);
        var settle = MatchRules.Settle([a, b, c, d], 4);
        R(settle.Rankings.Select(r => r.Id).SequenceEqual([4UL, 3UL, 1UL, 2UL]), "tie-break grams/score/time/id");
        R(settle.WinnerIds.SequenceEqual([4UL]) && settle.PayoutEach == 160 && settle.Payout == 160 && settle.Recycled == 40,
            "unique winner payout");
        var tie = MatchRules.Settle(
        [
            new MatchStanding(1, 88, 300, 44, 500),
            new MatchStanding(2, 88, 300, 44, 500),
            new MatchStanding(3, 10, 100, 10, 600)
        ], 3);
        R(tie.WinnerIds.SequenceEqual([1UL, 2UL]) && tie.Rankings.Count(r => r.Rank == 1) == 2 &&
          tie.PayoutEach == 63 && tie.Payout == 126 && tie.Recycled == 24, "tied winners split pool floor");
        var allTie = MatchRules.Settle(
            Enumerable.Range(1, 4).Select(i => new MatchStanding((ulong)i, 0, 0, 0, 0)), 4);
        R(allTie.WinnerIds.Length == 4 && allTie.PayoutEach == 40 && allTie.Payout == 160 && allTie.Recycled == 40,
            "four-way tie split");
        var forfeited = MatchRules.Settle([new MatchStanding(1, 50, 100, 20, 100)], 3);
        R(forfeited.Pot == 150 && forfeited.WinnerIds.SequenceEqual([1UL]) && forfeited.PayoutEach == 127 &&
          forfeited.Payout == 127 && forfeited.Recycled == 23, "forfeited participant keeps pot contribution");

        // Base score and final score cap.
        foreach (var fish in content.Fish.Where(f => f.Builtin && f.Rank is >= 0 and <= 4).Take(10))
        {
            int grams = fish.Min + (fish.Max - fish.Min) / 2;
            long expected = Economy.Price(fish, grams, shiny: false, origin: FishOrigin.Manual,
                modeMultiplier: 1m, endgameMultiplier: 1m);
            R(MatchRules.BaseScore(fish, grams) == expected, "base score formula");
            R(MatchRules.FinalScore(expected, 0.20, 0) == (long)Math.Floor(expected * 1.20m), "eco bonus floor");
            R(MatchRules.FinalScore(expected, 0.50, 0.10) == (long)Math.Floor(expected * 1.60m), "bonus cap 0.60");
            R(MatchRules.FinalScore(expected, 0.50, 0.10) == MatchRules.FinalScore(expected, 0.99, 0.99),
                "bonus capped");
        }
        R(MatchRules.FinalScore(0, 0.5, 0.5) == 0 && MatchRules.FinalScore(10, 0.2, 0) == 12, "final score edge");
        R(MatchRules.GenerateSeed() != 0, "seed generation");

        // Built-in sites contain 27 ordinary fish in total (30 species - 3 kings), 9 per site.
        R(content.SiteAt("lake") != null && content.SiteAt("creek") != null && content.SiteAt("coast") != null,
            "built-in sites exist");
        var water = MatchWater.Capture("lake", new DateTime(2026, 12, 25, 12, 0, 0));
        var pool = MatchRules.PoolFor(content, water.ToWaters("lake", content));
        R(content.Fish.Count(f => f.Builtin && f.Rank is >= 0 and <= 4) == 27, "27 ordinary builtins overall");
        R(pool.Matches.Count(m => m.Fish.Builtin && m.Fish.Rank is >= 0 and <= 4) == 9,
            "lake match pool has 9 ordinary fish");
        R(pool.Matches.All(m => !m.Fish.Builtin || m.Fish.Rank <= 4), "match pool excludes kings");
        R(MatchRules.PoolFor(content, MatchWater.Capture("creek", new DateTime(2026, 12, 25, 12, 0, 0))
                .ToWaters("creek", content)).Matches.Count(m => m.Fish.Builtin && m.Fish.Rank <= 4) == 9,
            "creek pool size");
        R(MatchRules.PoolFor(content, MatchWater.Capture("coast", new DateTime(2026, 12, 25, 12, 0, 0))
                .ToWaters("coast", content)).Matches.Count(m => m.Fish.Builtin && m.Fish.Rank <= 4) == 9,
            "coast pool size");
        var waters = water.ToWaters("lake", content);
        R(MatchRules.MatchRod.Id == "mp:rod" && MatchRules.MatchRod.Builtin && MatchRules.MatchRod.Price == 0 &&
          MatchRules.MatchBait.Infinite && MatchRules.MatchBait.Price == 0, "temporary rod and bait");

        // Deterministic SplitMix64 and deterministic cast resolution.
        var r1 = MatchRandom.ForCast(123456789L, 5);
        var r2 = MatchRandom.ForCast(123456789L, 5);
        var r3 = MatchRandom.ForCast(123456789L, 6);
        ulong a0 = r1.NextUInt64(), b0 = r2.NextUInt64(), c0 = r3.NextUInt64();
        R(a0 == b0 && a0 != c0, "SplitMix64 seed/cast determinism");
        for (int i = 0; i < 20; i++) R(r1.NextUInt64() == r2.NextUInt64(), "SplitMix64 stream determinism");
        var random = MatchRandom.ForCast(0, 0);
        for (int i = 0; i < 100; i++)
        {
            double roll = random.NextDouble();
            R(roll >= 0 && roll < 1 && int.TryParse(random.Next(1, 5).ToString(), out _), "Range");
            R(random.Next(7) is >= 0 and < 7, "Next(max)");
        }
        var config = new MatchConfig("creek", 5);
        var castA = MatchRules.ResolveCast(content, config, water, 987654321L, 0, 0.5);
        var castB = MatchRules.ResolveCast(content, config, water, 987654321L, 0, 0.5);
        R(castA.Valid && castB.Valid && castA.Fish.SaveId == castB.Fish.SaveId && castA.Grams == castB.Grams &&
          castA.Score == castB.Score, "deterministic cast result");
        R(castA.Fish.Min <= castA.Grams && castA.Grams <= castA.Fish.Max &&
          castA.Score == MatchRules.BaseScore(castA.Fish, castA.Grams), "cast result ranges");
        var castC = MatchRules.ResolveCast(content, config, water, 987654321L, 1, 0.5);
        R(castC.Valid && (castC.Fish.SaveId != castA.Fish.SaveId || castC.Grams != castA.Grams), "different cast index");
        var castD = MatchRules.ResolveCast(content, config, water, 987654321L, 0, 0.95);
        R(castD.Valid, "deep landing resolves");
        R(!MatchRules.ResolveCast(content, new MatchConfig("bad", 3), water, 1, 0, 0.5).Valid &&
          !MatchRules.ResolveCast(null, config, water, 1, 0, 0.5).Valid &&
          !MatchRules.ResolveCast(content, config, water, 1, -1, 0.5).Valid, "invalid cast inputs rejected");
        R(MatchRules.MaybeLowerBaseFromReport(castA.Fish, castA.Grams, castA.Fish.SaveId) == castA.Score &&
          MatchRules.MaybeLowerBaseFromReport(castA.Fish, castA.Grams + 999999, castA.Fish.SaveId) == -1 &&
          MatchRules.MaybeLowerBaseFromReport(castA.Fish, castA.Grams, "other") == -1, "host report recheck");

        var draft = new MatchLoadoutDraft();
        R(draft.Add("DEF-1", 2) == "" && draft.Add("DEF-1", 2) == "" && draft.Add("INF-2", 2) == "", "draft add");
        R(draft.TogglePreInfo("INF-2") == "" && draft.Count == 3 && draft.PreInfo.Count == 1, "draft pre-info");
        draft.Loadout["DEF-1"] = 1;
        draft.PreInfo.Add("INF-2");
        draft.Prune(id => id == "DEF-1" ? 1 : 0);
        R(draft.Count == 1 && draft.Loadout.GetValueOrDefault("DEF-1") == 1 &&
          !draft.Loadout.ContainsKey("INF-2") && draft.PreInfo.Count == 0, "draft prune stale stock");
    }

    static bool matchConfigValid() =>
        new MatchConfig("lake", 3).Valid && new MatchConfig("creek", 5).Valid && new MatchConfig("coast", 10).Valid &&
        !new MatchConfig("lake", 4).Valid && !new MatchConfig("other", 3).Valid;

    static void ProtocolAndLimits()
    {
        R(MatchMessageTypes.Hello == -135001 && MatchMessageTypes.ResyncRequest == -135020 &&
          MatchMessageTypes.IsMatchChannel(-135001) && MatchMessageTypes.IsMatchChannel(-135020) &&
          MatchMessageTypes.IsMatchChannel(-135099) && !MatchMessageTypes.IsMatchChannel(-135000) &&
          !MatchMessageTypes.IsMatchChannel(0) && !MatchMessageTypes.IsMatchChannel(-192001), "channels");
        var messages = new (int Type, object Dto, string Token)[]
        {
            (MatchMessageTypes.Hello, new HelloMsg { Name = "A", ModVersion = "1.1.0" }, "hello"),
            (MatchMessageTypes.RoomState, new RoomStateMsg
            {
                RoomVer = 3, Phase = "lobby", Config = new RoomConfigDto { SiteId = "lake", Duration = 5 },
                Members = [new RoomMemberDto { Id = 10, Name = "A", Ready = true, LoadoutCount = 5 }],
                Busy = true, HostId = 10, ActiveMatchId = "m"
            }, "roomState"),
            (MatchMessageTypes.Ready, new ReadyMsg { Mid = "m", Ready = true, Loadout = ["DEF-1", "", "", "", ""], PreInfo = ["INF-2"] }, "ready"),
            (MatchMessageTypes.Prepare, new PrepareMsg
            {
                MatchId = "m", Config = new RoomConfigDto { SiteId = "coast", Duration = 7 }, Seed = 77,
                Players = [new PlayerSeatDto { Id = 10, Name = "A", Seat = 0 }]
            }, "prepare"),
            (MatchMessageTypes.PrepareAck, new PrepareAckMsg { MatchId = "m", Ok = true, Reason = "" }, "prepareAck"),
            (MatchMessageTypes.Commit, new CommitMsg { MatchId = "m", StartDeadlineMs = 123456 }, "commit"),
            (MatchMessageTypes.CommitAck, new CommitAckMsg { MatchId = "m", Ok = false, Reason = "no coins" }, "commitAck"),
            (MatchMessageTypes.MatchStart, new MatchStartMsg
            {
                MatchId = "m", Seed = 88, Config = new RoomConfigDto { SiteId = "creek", Duration = 10 },
                Water = new WaterDto { Hour = 13, Weather = 2, HighTide = true, DawnDusk = false },
                StartAtLocalMs = 5000, RulesVersion = 1,
                Players = [new PlayerSeatDto { Id = 10, Name = "A", Seat = 0 }]
            }, "matchStart"),
            (MatchMessageTypes.CastReport, new CastReportMsg { Mid = "m", CastIndex = 2, CastPower = 0.66, Landing = 2 }, "castReport"),
            (MatchMessageTypes.CatchReport, new CatchReportMsg
            {
                Mid = "m", CastIndex = 2, Caught = true, SpeciesId = "00", Grams = 321, ElapsedMs = 12000, Score = 44
            }, "catchReport"),
            (MatchMessageTypes.ItemUse, new ItemUseMsg { Mid = "m", Seq = 4, ItemId = "INT-1a", TargetId = 11, CastIndex = 2, AtMs = 12000 }, "itemUse"),
            (MatchMessageTypes.ItemApplied, new ItemAppliedMsg
            {
                Mid = "m", Seq = 4, ActorId = 10, ItemId = "INT-1a", TargetId = 11, AtMs = 12000,
                ExpiresAtMs = 24000, Accepted = true, Reason = "", PendingMs = 3000, ResolveAtMs = 15000,
                Consumed = true, CastIndex = 2
            }, "itemApplied"),
            (MatchMessageTypes.InfoReveal, new InfoRevealMsg
            {
                Mid = "m", RevealKind = "scope",
                Targets = [new RevealTargetDto { Id = 11, UsesLeft = 2, Items = [new RevealItemDto { ItemId = "ECO-1", Used = true, Remaining = 0 }] }]
            }, "infoReveal"),
            (MatchMessageTypes.ScoreSnapshot, new ScoreSnapshotMsg
            {
                Mid = "m", RemainingMs = 5000, Phase = "running",
                Scores = [new ScoreEntryDto { Id = 10, Score = 30, Catches = 1, Status = "caught", UsesLeft = 2 }]
            }, "scoreSnapshot"),
            (MatchMessageTypes.Forfeit, new ForfeitMsg { Mid = "m", PlayerId = 11, Reason = "left" }, "forfeit"),
            (MatchMessageTypes.MatchResult, new MatchResultMsg
            {
                Mid = "m", Rankings = [new RankingDto { Id = 10, Rank = 1, Score = 90, BestGrams = 300, BestScore = 90 }],
                WinnerId = 10, WinnerIds = [10], Pot = 100, Payout = 90, PayoutEach = 90, Recycled = 10, Reason = "time"
            }, "matchResult"),
            (MatchMessageTypes.MatchCancel, new MatchCancelMsg { Mid = "m", Reason = "host_closed" }, "matchCancel"),
            (MatchMessageTypes.Heartbeat, new HeartbeatMsg { Mid = "m", T = 1234, RemainingMs = 60000, Phase = "running" }, "heartbeat"),
            (MatchMessageTypes.Notice, new NoticeMsg
            {
                Mid = "m", Kind = "catch", ActorId = 10, TextKey = "{c0} 上鱼了", Args = ["A", "00", "300", "90"]
            }, "notice"),
            (MatchMessageTypes.ResyncRequest, new ResyncRequestMsg { Mid = "m" }, "resyncRequest")
        };
        R(messages.Length == 20, "20 message types");
        foreach (var (type, dto, token) in messages)
        {
            string json = MatchProtocol.Serialize(dto);
            R(json.StartsWith("{\"v\":1,", StringComparison.Ordinal), "camelCase/v " + token);
            R(MatchRateLimiter.ValidPacket(type, json), "valid packet " + token);
            R(MatchProtocol.TryDecode(type, json, out var decoded, out var error) && decoded != null,
                "decode " + token + " " + error);
            R(decoded.GetType() == dto.GetType(), "decoded type " + token);
        }
        // Round-trip concrete fields and version/malformed rejection.
        R(MatchProtocol.TryDecode(MatchMessageTypes.CastReport,
            MatchProtocol.Serialize(new CastReportMsg { Mid = "x", CastIndex = 3, CastPower = 0.25, Landing = 1 }),
            out var castObj, out _) && castObj is CastReportMsg { CastIndex: 3, Landing: 1 } cr &&
            Math.Abs(cr.CastPower - 0.25) < 1e-9, "cast round trip");
        R(!MatchProtocol.TryDecode(MatchMessageTypes.Hello, "{\"v\":2,\"name\":\"x\"}", out _, out var err) &&
          err == "protocol_version", "version mismatch rejected");
        R(!MatchProtocol.TryDecode(MatchMessageTypes.Hello, "not json", out _, out _), "malformed json rejected");
        R(!MatchProtocol.TryDecode(MatchMessageTypes.Hello, "[1,2,3]", out _, out _), "non-object rejected");
        R(!MatchProtocol.TryDecode(MatchMessageTypes.Hello, "", out _, out _), "empty rejected");
        R(!MatchProtocol.TryDecode(-135000, "{}", out _, out _), "unknown channel rejected");
        R(!MatchProtocol.TryDecode(MatchMessageTypes.Hello, new string('x', 5000), out _, out _), "oversize rejected");
        string big = MatchProtocol.Serialize(new HelloMsg { Name = new string('x', 1100), ModVersion = "1" });
        R(!MatchRateLimiter.ValidPacket(MatchMessageTypes.Hello, big), "packet > 1KB rejected");
        R(MatchRateLimiter.ValidPacket(MatchMessageTypes.RoomState, MatchProtocol.Serialize(new RoomStateMsg
        {
            RoomVer = 1, Phase = "lobby", Config = new RoomConfigDto(), HostId = ulong.MaxValue,
            Members = Enumerable.Range(0, 4).Select(i => new RoomMemberDto
            {
                Id = ulong.MaxValue - (ulong)i, Name = new string('名', 24), Ready = true, LoadoutCount = 5, Connected = true
            }).ToArray()
        })), "max room state fits < 1KB");
        R(MatchRateLimiter.ValidPacket(MatchMessageTypes.ScoreSnapshot, MatchProtocol.Serialize(new ScoreSnapshotMsg
        {
            Mid = Guid.NewGuid().ToString(), RemainingMs = 600000, Phase = "running",
            Scores = Enumerable.Range(0, 4).Select(i => new ScoreEntryDto
            {
                Id = ulong.MaxValue - (ulong)i, Score = 999999, Catches = 99, Status = "caught",
                Active = ["DEF-2a", "ACC-1", "ECO-2", "INT-1a", "INF-4a"], UsesLeft = 0,
                BestGrams = 99999, BestScore = 99999, Connected = true
            }).ToArray()
        })), "max score snapshot fits < 1KB");
        R(MatchRateLimiter.ValidPacket(MatchMessageTypes.MatchStart, MatchProtocol.Serialize(new MatchStartMsg
        {
            MatchId = Guid.NewGuid().ToString(), Seed = long.MaxValue, StartAtLocalMs = long.MaxValue,
            Config = new RoomConfigDto(), Water = new WaterDto(),
            Players = Enumerable.Range(0, 4).Select(i => new PlayerSeatDto
            {
                Id = ulong.MaxValue - (ulong)i, Name = new string('名', 24), Seat = i
            }).ToArray()
        })), "max match start fits < 1KB");
        // Rate limiter: 10 per member per second.
        var limiter = new MatchRateLimiter(10);
        for (int i = 0; i < 10; i++) R(limiter.Allow(1, 1000), "allow " + i);
        R(!limiter.Allow(1, 1000), "11th dropped");
        R(limiter.Allow(2, 1000), "other sender independent");
        R(limiter.Allow(1, 2000), "reset after 1s");
        // Info text content present.
        R(!string.IsNullOrWhiteSpace(MatchStoryTexts.Title) && MatchStoryTexts.Lines.Length >= 1 &&
          StoryCatalog.MultiplayerIntroTitle == MatchStoryTexts.Title, "story texts");

        // INF-4 helpers.
        var state = new MatchItemPlayerState { PlayerId = 1 };
        state.Initialize(0);
        state.AddEffect(MatchItems.Get("INF-4b"), "INF-4b", 0, 30_000);
        R(state.HasActiveInf4(1000), "INF-4 active before trigger");
        var pending = new PendingInterference
        {
            Def = MatchItems.Get("INT-2c"), ActorId = 2, SourceSeq = 9, ResolveAtMs = 4000, DurationMs = 12_500
        };
        R(pending.DurationMs == 12_500, "pending duration stores ACC-1 extension");
    }

    static void SettlementTransactions(DirectoryInfo root, ContentSnapshot content)
    {
        var node = Node(root, "tx");
        var svc = With(node, () => new SettlementService(() => content, () => true));
        With(node, () =>
        {
            ModStorage.Update(j => { j.Coins = 300; return true; }, content);
            svc.Reload();
        });
        R(svc.MultiplayerUnlocked && svc.Journal.Revision == 5, "fixture unlocked rev5");
        // Buy + idempotency.
        var req = Guid.NewGuid();
        var buy = With(node, () => svc.BuyMatchItem("DEF-2a", req));
        R(buy.Ok && buy.Amount == 8 && svc.Journal.Coins == 292 && svc.MatchItemStock("DEF-2a") == 1, "buy item");
        var buyAgain = With(node, () => svc.BuyMatchItem("DEF-2a", req));
        R(buyAgain.Ok && buyAgain.Amount == 0 && svc.Journal.Coins == 292 && svc.MatchItemStock("DEF-2a") == 1,
            "buy idempotent");
        var buyBad = With(node, () => svc.BuyMatchItem("nope"));
        R(!buyBad.Ok && svc.Journal.Coins == 292, "invalid item rejected");
        // Buy enough to test stock/fee atomicity later.
        With(node, () => { for (int i = 0; i < 2; i++) svc.BuyMatchItem("INF-2"); });
        With(node, () => { for (int i = 0; i < 2; i++) svc.BuyMatchItem("DEF-1"); });
        With(node, () => svc.BuyMatchItem("INT-1a"));
        long coinsBefore = svc.Journal.Coins;
        R(svc.MatchItemStock("INF-2") == 2 && svc.MatchItemStock("DEF-1") == 2 && svc.MatchItemStock("INT-1a") == 1 &&
          coinsBefore == 292 - 24 - 24 - 5, "stock setup");

        // Commit: fee + pre-info consumes one copy, idempotent.
        var matchId = Guid.NewGuid();
        var loadout = new Dictionary<string, int>(StringComparer.Ordinal) { ["DEF-1"] = 1, ["INF-2"] = 1 };
        var pre = new[] { "INF-2" };
        var commit = With(node, () => svc.CommitMatch(matchId, loadout, pre));
        R(commit.Ok && commit.Amount == 50 && svc.Journal.Coins == coinsBefore - 50 &&
          svc.MatchItemStock("DEF-1") == 2 && svc.MatchItemStock("INF-2") == 1, "commit fee and pre-info");
        var commitAgain = With(node, () => svc.CommitMatch(matchId, loadout, pre));
        R(commitAgain.Ok && commitAgain.Amount == 0 && svc.Journal.Coins == coinsBefore - 50 &&
          svc.MatchItemStock("INF-2") == 1, "commit idempotent");
        // In-match consume is idempotent per seq and does not touch carry on failure.
        var consume1 = With(node, () => svc.ConsumeMatchItem(matchId, 1, "DEF-1"));
        R(consume1.Ok && svc.MatchItemStock("DEF-1") == 1, "consume match item");
        var consumeAgain = With(node, () => svc.ConsumeMatchItem(matchId, 1, "DEF-1"));
        R(consumeAgain.Ok && svc.MatchItemStock("DEF-1") == 1, "consume idempotent");
        var consume2 = With(node, () => svc.ConsumeMatchItem(matchId, 2, "DEF-1"));
        R(consume2.Ok && svc.MatchItemStock("DEF-1") == 0, "consume last carried copy");
        var consumeTooMuch = With(node, () => svc.ConsumeMatchItem(matchId, 3, "DEF-1"));
        R(!consumeTooMuch.Ok && svc.MatchItemStock("DEF-1") == 0, "consume insufficient stock");
        // Settle: prize + stats + history, idempotent.
        long beforeSettle = svc.Journal.Coins;
        var settle = With(node, () => svc.SettleMatch(matchId, "lake", 3, 1, 1, 123, 456, 90));
        R(settle.Ok && settle.Amount == 90 && svc.Journal.Coins == beforeSettle + 90, "settle prize");
        var st = svc.Journal.Multiplayer.Stats;
        R(st.Matches == 1 && st.Wins == 1 && st.TotalScore == 123 && st.BestScore == 123 && st.BestCatchGrams == 456,
            "settle stats");
        R(svc.Journal.Multiplayer.History.Single() is { SiteId: "lake", DurationMinutes: 3, OpponentCount: 1, Rank: 1,
            Score: 123, Fee: 50, Prize: 90 }, "settle history");
        var settleAgain = With(node, () => svc.SettleMatch(matchId, "lake", 3, 1, 1, 123, 456, 90));
        R(settleAgain.Ok && settleAgain.Amount == 0 && svc.Journal.Multiplayer.Stats.Matches == 1 &&
          svc.Journal.Multiplayer.History.Count == 1, "settle idempotent");
        var refundAfterSettle = With(node, () => svc.RefundMatch(matchId));
        R(refundAfterSettle.Ok && refundAfterSettle.Amount == 0, "no refund after settle");

        // Pre-start cancel refunds fee and restores pre-info exactly once.
        var match2 = Guid.NewGuid();
        var preLoadout = new Dictionary<string, int>(StringComparer.Ordinal) { ["INF-2"] = 1 };
        var commit2 = With(node, () => svc.CommitMatch(match2, preLoadout, pre));
        R(commit2.Ok && svc.MatchItemStock("INF-2") == 0, "second commit");
        long afterCommit2 = svc.Journal.Coins;
        var cancel2 = With(node, () => svc.CancelMatchCommit(match2, pre));
        R(cancel2.Ok && cancel2.Amount == 50 && svc.Journal.Coins == afterCommit2 + 50 &&
          svc.MatchItemStock("INF-2") == 1 && svc.MatchItemStock("DEF-1") == 0,
          "cancel commit refunds and restores pre-info");
        var cancelAgain = With(node, () => svc.CancelMatchCommit(match2, pre));
        R(cancelAgain.Ok && cancelAgain.Amount == 0 && svc.MatchItemStock("INF-2") == 1, "cancel commit idempotent");

        // Running abort refund only entry fee; consumed items/pre-info stay consumed.
        var match3 = Guid.NewGuid();
        var loadout3 = new Dictionary<string, int>(StringComparer.Ordinal) { ["INT-1a"] = 1, ["INF-2"] = 1 };
        var commit3 = With(node, () => svc.CommitMatch(match3, loadout3, pre));
        R(commit3.Ok && svc.MatchItemStock("INF-2") == 0, "third commit pre-info");
        var consume3 = With(node, () => svc.ConsumeMatchItem(match3, 1, "INT-1a"));
        R(consume3.Ok && svc.MatchItemStock("INT-1a") == 0, "consume item before abort");
        long afterCommit3 = svc.Journal.Coins;
        var refund3 = With(node, () => svc.RefundMatch(match3));
        R(refund3.Ok && refund3.Amount == 50 && svc.Journal.Coins == afterCommit3 + 50 &&
          svc.MatchItemStock("INF-2") == 0 && svc.MatchItemStock("INT-1a") == 0, "abort refunds fee only");
        var refund3Again = With(node, () => svc.RefundMatch(match3));
        R(refund3Again.Ok && refund3Again.Amount == 0 && svc.Journal.Coins == afterCommit3 + 50, "refund idempotent");

        // Rejections and atomic rollback: bad loadout, missing pre-info, insufficient coins.
        var match4 = Guid.NewGuid();
        long coinsSnapshot = svc.Journal.Coins;
        var badLoadout = With(node, () => svc.CommitMatch(match4,
            new Dictionary<string, int> { ["DEF-1"] = 5, ["INF-2"] = 1 }, pre));
        R(!badLoadout.Ok && svc.Journal.Coins == coinsSnapshot, "over carry rejected atomically");
        var badPre = With(node, () => svc.CommitMatch(match4,
            new Dictionary<string, int> { ["DEF-1"] = 1 }, pre));
        R(!badPre.Ok && svc.Journal.Coins == coinsSnapshot && svc.MatchItemStock("DEF-1") == 0,
            "pre-info not carried rejected atomically");
        var dupPre = With(node, () => svc.CommitMatch(match4,
            new Dictionary<string, int> { ["INF-2"] = 1 }, ["INF-2", "INF-2"]));
        R(!dupPre.Ok && svc.Journal.Coins == coinsSnapshot, "duplicate pre-info rejected");
        With(node, () => svc.BuyMatchItem("INF-2"));
        // Leave coins below 50, then commit fails without side effects.
        var tempCoins = svc.Journal.Coins;
        long inf2Stock = svc.MatchItemStock("INF-2");
        With(node, () => { ModStorage.Update(j => { j.Coins = 49; return true; }, content); svc.Reload(); });
        var poor = With(node, () => svc.CommitMatch(match4,
            new Dictionary<string, int> { ["INF-2"] = 1 }, pre));
        R(!poor.Ok && svc.Journal.Coins == 49 && svc.MatchItemStock("INF-2") == inf2Stock,
            "insufficient coins rejected");
        With(node, () => { ModStorage.Update(j => { j.Coins = tempCoins; return true; }, content); svc.Reload(); });

        // History truncation to last 50 and settled id cap.
        With(node, () => { ModStorage.Update(j => { j.Coins = 100000; return true; }, content); svc.Reload(); });
        for (int i = 0; i < 55; i++)
        {
            var m = Guid.NewGuid();
            With(node, () =>
            {
                R(svc.CommitMatch(m, new Dictionary<string, int>(), []).Ok, "batch commit " + i);
                R(svc.SettleMatch(m, "lake", 3, 1, 1, i, i, 0).Ok, "batch settle " + i);
            });
        }
        var h = svc.Journal.Multiplayer.History;
        R(h.Count == 50 && h[0].Score == 5 && h[^1].Score == 54, "history truncates to 50");
        R(svc.Journal.Multiplayer.Stats.Matches == 56 && svc.Journal.Multiplayer.SettledMatchIds.Count <= 128,
            "stats accumulate and settled ids cap");

        // ClearAllData clears journal and multiplayer state.
        R(With(node, () => svc.ClearAllData()) && svc.Journal.Multiplayer.History.Count == 0 &&
          svc.Journal.Multiplayer.Stats.Matches == 0 && svc.MatchItemStock("INF-2") == 0, "clear all data");

        // Invalid Rev5 multiplayer payload validation.
        var invalidNode = Node(root, "invalid-mp");
        var invalidFolder = With(invalidNode, () => ExtensionValue.GetMODStorage("Fisher"));
        var jsonOptions = new JsonSerializerOptions
        {
            Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
        };
        var jbytes = JsonSerializer.SerializeToUtf8Bytes(new Journal
        {
            Coins = 10,
            Multiplayer = new MultiplayerState { Items = new Dictionary<string, int> { ["UNKNOWN"] = 1 } }
        }, jsonOptions);
        File.WriteAllBytes(Path.Combine(invalidFolder, "journal.json"), jbytes);
        var badOpen = With(invalidNode, () => ModStorage.Open(content));
        R(badOpen.ReadOnly && badOpen.Reason == JournalMessages.ParseFailed, "invalid item id rejected");
        jbytes = JsonSerializer.SerializeToUtf8Bytes(new Journal
        {
            Multiplayer = new MultiplayerState { Stats = new MultiplayerStats { Matches = 2, Wins = 3 } }
        }, jsonOptions);
        File.WriteAllBytes(Path.Combine(invalidFolder, "journal.json"), jbytes);
        badOpen = With(invalidNode, () => ModStorage.Open(content));
        R(badOpen.ReadOnly && badOpen.Reason == JournalMessages.ParseFailed, "invalid stats rejected");
    }

    static void StoryUnlockAndIntro(ContentSnapshot content)
    {
        var journal = new Journal();
        R(!MultiplayerRules.IsUnlocked(journal) && MultiplayerRules.IsUnlocked(journal, true), "unlock requires ch2/fixture");
        journal.Story.CompletedChapters.Add(StoryCatalog.Ch2Id);
        R(MultiplayerRules.IsUnlocked(journal), "ch2 completion unlocks");
        R(MultiplayerRules.UnlockChapterId == StoryCatalog.Ch2Id, "unlock chapter id");
        var storyJournal = new Journal();
        storyJournal.Story.CompletedChapters.Add(StoryCatalog.Ch1Id);
        storyJournal.Story.CompletedChapters.Add(StoryCatalog.Ch2Id);
        var now = new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.FromHours(8));
        StoryEngine.Evaluate(storyJournal, content, now);
        R(!storyJournal.Story.PendingNotices.Any(n => n.Id == StoryCatalog.MultiplayerIntroEvent) &&
            !storyJournal.Story.SeenEvents.Contains(StoryCatalog.MultiplayerIntroEvent),
            "multiplayer intro waits until ch2 epilogue has been read");
        storyJournal.Story.SeenEvents.Add(StoryCatalog.Ch2CompleteEvent);
        StoryEngine.Evaluate(storyJournal, content, now);
        R(storyJournal.Story.PendingNotices.Any(n => n.Id == StoryCatalog.MultiplayerIntroEvent && n.Kind == "multiplayer") ||
            storyJournal.Story.SeenEvents.Contains(StoryCatalog.MultiplayerIntroEvent), "multiplayer intro queued after ch2 epilogue");
        storyJournal.Story.SeenEvents.Add(StoryCatalog.MultiplayerIntroEvent);
        storyJournal.Story.PendingNotices.RemoveAll(n => n.Id == StoryCatalog.MultiplayerIntroEvent);
        StoryEngine.Evaluate(storyJournal, content, now);
        R(!storyJournal.Story.PendingNotices.Any(n => n.Id == StoryCatalog.MultiplayerIntroEvent),
            "multiplayer intro not queued twice");
        R(!string.IsNullOrWhiteSpace(StoryCatalog.MultiplayerIntroTitle) && StoryCatalog.MultiplayerIntroLines.Length >= 2,
            "multiplayer intro catalog");
    }

    static void UnlockGate(ContentSnapshot content, DirectoryInfo root)
    {
        var node = Node(root, "unlock-gate");
        var svc = With(node, () => new SettlementService(() => content, () => false));
        R(!svc.MultiplayerUnlocked, "fresh journal locked");
        With(node, () =>
        {
            var r = svc.BuyMatchItem("DEF-1");
            R(!r.Ok && r.Error == "未解锁多人对战", "locked purchase rejected");
        });
        With(node, () =>
        {
            ModStorage.Update(j =>
            {
                j.Coins = 100;
                j.Story ??= new StoryState();
                j.Story.CompletedChapters.Add(StoryCatalog.Ch2Id);
                return true;
            }, content);
            svc.Reload();
        });
        R(svc.MultiplayerUnlocked, "ch2 journal unlocks multiplayer store");
        With(node, () =>
        {
            var r = svc.BuyMatchItem("DEF-1");
            R(r.Ok && svc.Journal.Coins == 88, "unlocked purchase works");
            var matchId = Guid.NewGuid();
            var commit = svc.CommitMatch(matchId, new Dictionary<string, int> { ["DEF-1"] = 1 }, []);
            R(commit.Ok && svc.Journal.Coins == 38, "unlocked commit works");
        });
    }

    static void ItemFlowAndFullMatch(DirectoryInfo root, ContentSnapshot content)
    {
        using var w = new RoomWorld(root, content, "full", 0x51ED270B, 500, 500);
        w.Buy(true, "INF-4b", 1);
        w.Buy(true, "DEF-1", 2);
        w.Buy(true, "ECO-1", 2);
        w.Buy(false, "INT-1a", 2);
        w.Buy(false, "INT-2a", 1);
        w.Buy(false, "ECO-1", 1);
        w.Buy(false, "INF-3", 1);
        R(w.Coins(true) == 446 && w.Coins(false) == 460, "purchase coins");
        foreach (var id in new[] { "INF-4b", "DEF-1", "DEF-1", "ECO-1", "ECO-1" })
            R(w.HostRoom.AddToLoadout(id) == "", "host loadout " + id);
        foreach (var id in new[] { "INT-1a", "INT-1a", "INT-2a", "ECO-1", "INF-3" })
            R(w.GuestRoom.AddToLoadout(id) == "", "guest loadout " + id);
        R(w.HostRoom.AddToLoadout("ECO-3") == "携带栏已满", "loadout max 5");
        R(w.GuestRoom.TogglePreInfo("INF-3") == "", "guest preinfo on");
        R(w.GuestRoom.TogglePreInfo("INT-1a") == "该道具本局不可用", "non-preinfo rejected");
        w.HostRoom.ToggleLocalReady();
        w.GuestRoom.ToggleLocalReady();
        w.Pump();
        R(w.HostRoom.Members.Single(m => m.Id == 11).Ready, "guest displayed ready on host");
        R(w.HostRoom.CanStart(out var why), "can start: " + why);
        string startError = "";
        w.WithHost(() => startError = w.HostRoom.StartMatch());
        R(startError == "", "start match: " + startError);
        w.Pump();
        R(w.HostRoom.Session != null && w.GuestRoom.Session != null, "sessions created");
        R(w.HostRoom.Phase == RoomPhase.Running && w.GuestRoom.Phase == RoomPhase.Running, "both running");
        R(w.HostWin.IsGameRunning && w.GuestWin.IsGameRunning, "IsGameRunning set");
        R(w.GuestRoom.Session.Reveals.Any(r => r.RevealKind == "omni" && r.Targets.Any(t => t.Id == 10)),
            "INF-3 omni reveal delivered");
        R(w.GuestRoom.Session.Events.Any(e => e.Kind == "omniAnnounce"), "INF-3 public announcement");
        R(w.HostRoom.Session.PreInfo.Count == 0 && w.GuestRoom.Session.PreInfo.Contains("INF-3"),
            "pre-game info state");
        R(w.JournalOf(true).Coins == 396 && w.JournalOf(false).Coins == 410, "entry fee and preinfo consumed at commit");
        R(w.JournalOf(false).Multiplayer.Items.GetValueOrDefault("INF-3") == 0, "INF-3 inventory consumed");

        long startAt = w.HostRoom.Session.StartAtLocalMs;
        w.Net.Now = startAt + 200;
        w.TickHost();
        w.TickGuest();
        R(w.HostRoom.Session.Running && w.GuestRoom.Session.Running, "countdown finished");

        // Host opens INF-4b; guest attacks after shared cooldown; host DEF-1 cancels pending.
        R(w.HostRoom.Session.TryUseItem("INF-4b", 10) == "", "host INF-4b");
        w.Pump();
        R(w.HostRoom.Session.LocalItems.HasActiveInf4(w.Net.Now), "host INF-4b active");
        R(!w.GuestRoom.Session.LocalItems.HasActiveInf4(w.Net.Now), "guest not affected by host INF-4");
        R(w.JournalOf(true).Multiplayer.Items.GetValueOrDefault("INF-4b") == 0, "INF-4b consumed from stock");
        w.Net.Now += 16_000;
        R(w.GuestRoom.Session.TryUseItem("INT-1a", 10) == "", "guest INT-1a");
        w.Pump();
        R(w.HostRoom.Session.LocalItems.Pending is { Def.Id: "INT-1a" } pending &&
          pending.ResolveAtMs > w.Net.Now, "INF-4 delayed INT warning");
        R(!w.HostRoom.Session.LocalItems.HasActiveInf4(w.Net.Now), "INF-4 ends on first trigger");
        R(w.HostRoom.Session.Events.Any(e => e.Kind == "inf4Warning"), "inf4 warning event");
        R(w.GuestRoom.Session.UseRejection("ECO-1", 11, w.Net.Now) == "共享冷却中", "guest shared cooldown");
        R(w.JournalOf(false).Multiplayer.Items.GetValueOrDefault("INT-1a") == 1, "guest INT-1a consumed once");
        R(w.HostRoom.Session.TryUseItem("DEF-1", 10) == "", "host DEF-1 cancels pending");
        w.Pump();
        R(w.HostRoom.Session.LocalItems.Pending == null, "pending canceled by DEF");
        R(w.HostRoom.Session.Events.Any(e => e.Kind == "inf4Cancel"), "inf4 cancel event");
        R(w.GuestRoom.Session.Events.Any(e => e.Kind == "inf4Cancel"), "inf4 cancel broadcast to guest");
        R(w.JournalOf(true).Multiplayer.Items.GetValueOrDefault("DEF-1") == 1, "DEF-1 consumed once");
        R(w.HostRoom.Session.UseRejection("ECO-1", 10, w.Net.Now) == "共享冷却中", "host shared cooldown after DEF");

        // Next use: ECO-1 one-shot next cast, then catch with +20% score.
        w.Net.Now += 16_000;
        R(w.HostRoom.Session.TryUseItem("ECO-1", 10) == "", "host ECO-1");
        w.Pump();
        R(w.HostRoom.Session.LocalItems.UsesUsed == 3 && w.HostRoom.Session.LocalItems.UsesLeft == 0,
            "host used 3 items");
        R(w.JournalOf(true).Multiplayer.Items.GetValueOrDefault("ECO-1") == 1, "ECO-1 consumed once");
        R(w.HostRoom.Session.UseRejection("DEF-1", 10, w.Net.Now) == "已达每局使用上限",
            "host cannot use 4th item");
        R(w.HostRoom.Session.BeginCast(0.5), "host begins cast");
        R(w.HostRoom.Session.LocalItems.BuildEffects(w.Net.Now, w.HostRoom.Session.ActiveCastIndex).ScoreBonus > 0.19,
            "ECO-1 applied to cast");
        var session = w.HostRoom.Session;
        int guard = 0;
        while (session.Round.Active && guard++ < 6000)
        {
            w.Net.Now += 50;
            if (session.Round.State == Phase.Bite) session.Round.Press();
            bool hold = session.Round.State == Phase.Fighting && session.Round.Tension < 50;
            session.Tick(0.05, hold);
        }
        w.Pump();
        R(session.Round.State == Phase.Caught && session.Score > 0, "host caught fish after " + guard + " ticks");
        var caughtFish = session.Round.Target;
        int caughtGrams = session.Round.Grams;
        long expectedScore = MatchRules.FinalScore(MatchRules.BaseScore(caughtFish, caughtGrams), 0.20, 0);
        R(session.Score == expectedScore, "client ECO-1 catch score matches formula");
        w.TickHost();
        R(w.GuestRoom.Session.Players.Single(p => p.Id == 10).Score == expectedScore,
            "host accepted catch (snapshot score matches)");

        // Time runs out: host settles, both sides record local results exactly once.
        w.Net.Now = startAt + 3 * 60_000 + 500;
        w.TickHost();
        w.TickGuest();
        R(w.HostRoom.Phase == RoomPhase.Result && w.GuestRoom.Phase == RoomPhase.Result, "both result");
        R(w.HostRoom.Session.Result != null && w.GuestRoom.Session.Result != null, "result delivered to both");
        R(!w.HostWin.IsGameRunning && !w.GuestWin.IsGameRunning, "IsGameRunning cleared after match");
        var result = w.GuestRoom.Session.Result;
        R(result.Pot == 100 && result.PayoutEach == 90 && result.Payout == 90 && result.Recycled == 10,
            "result pool numbers");
        R(result.WinnerIds.SequenceEqual([10UL]) && result.Rankings.Single(r => r.Id == 10).Rank == 1 &&
          result.Rankings.Single(r => r.Id == 11).Rank == 2, "result rankings");
        var hostJournal = w.JournalOf(true);
        var guestJournal = w.JournalOf(false);
        R(hostJournal.Coins == 486 && guestJournal.Coins == 410, "prize and fees settled");
        R(hostJournal.Inventory.Count == 0 && guestJournal.Inventory.Count == 0 &&
          hostJournal.Experience == 0 && guestJournal.Experience == 0 &&
          hostJournal.Codex.Count == 0 && guestJournal.Codex.Count == 0, "match catches isolated from solo progress");
        R(hostJournal.Multiplayer.Items.GetValueOrDefault("INF-4b") == 0 &&
          hostJournal.Multiplayer.Items.GetValueOrDefault("DEF-1") == 1 &&
          hostJournal.Multiplayer.Items.GetValueOrDefault("ECO-1") == 1 &&
          guestJournal.Multiplayer.Items.GetValueOrDefault("INT-1a") == 1 &&
          guestJournal.Multiplayer.Items.GetValueOrDefault("INT-2a") == 1 &&
          guestJournal.Multiplayer.Items.GetValueOrDefault("ECO-1") == 1, "stock after match");
        R(hostJournal.Multiplayer.Stats is { Matches: 1, Wins: 1, BestCatchGrams: > 0 } hs &&
          hs.TotalScore == expectedScore && hs.BestScore == expectedScore, "host stats");
        R(guestJournal.Multiplayer.Stats is { Matches: 1, Wins: 0, TotalScore: 0, BestScore: 0, BestCatchGrams: 0 },
            "guest stats");
        R(hostJournal.Multiplayer.History.Single() is { Rank: 1, Score: > 0, Fee: 50, Prize: 90 } &&
          guestJournal.Multiplayer.History.Single() is { Rank: 2, Score: 0, Fee: 50, Prize: 0 }, "history entries");
        string matchId = w.HostRoom.Session.MatchId;
        R(Guid.TryParse(matchId, out _) && hostJournal.Multiplayer.SettledMatchIds.Contains(matchId) &&
          guestJournal.Multiplayer.SettledMatchIds.Contains(matchId), "settled id recorded");
        var duplicate = w.WithHost(() => w.HostSvc.SettleMatch(Guid.Parse(matchId), "lake", 3, 1, 1, 999, 999, 90));
        R(duplicate.Ok && duplicate.Amount == 0 && w.Coins(true) == 486 &&
          w.JournalOf(true).Multiplayer.Stats.Matches == 1, "duplicate settle is idempotent");
    }

    static void Inf4ResolveShieldAndInfo(DirectoryInfo root, ContentSnapshot content)
    {
        using var w = new RoomWorld(root, content, "inf4resolve", 0x2222, 500, 500);
        w.Buy(true, "INF-4a");
        w.Buy(true, "DEF-2c");
        w.Buy(true, "INF-1");
        w.Buy(false, "INT-2c");
        w.Buy(false, "INT-1a");
        foreach (var id in new[] { "INF-4a", "DEF-2c", "INF-1" })
            R(w.HostRoom.AddToLoadout(id) == "", "host loadout " + id);
        foreach (var id in new[] { "INT-2c", "INT-1a" })
            R(w.GuestRoom.AddToLoadout(id) == "", "guest loadout " + id);
        w.HostRoom.ToggleLocalReady();
        w.GuestRoom.ToggleLocalReady();
        w.Pump();
        R(w.HostRoom.CanStart(out var why), "inf4 can start: " + why);
        string startError = "";
        w.WithHost(() => startError = w.HostRoom.StartMatch());
        R(startError == "", "inf4 start: " + startError);
        w.Pump();
        long startAt = w.HostRoom.Session.StartAtLocalMs;
        w.Net.Now = startAt + 200;
        w.TickHost();
        w.TickGuest();
        R(w.HostRoom.Session.Running && w.GuestRoom.Session.Running, "inf4 countdown finished");

        long t0 = w.Net.Now;
        R(w.HostRoom.Session.TryUseItem("INF-4a", 10) == "", "host INF-4a");
        w.Pump();
        R(w.HostRoom.Session.LocalItems.HasActiveInf4(t0), "INF-4a active");
        R(w.GuestRoom.Session.TryUseItem("INT-2c", 10) == "", "guest INT-2c");
        w.Pump();
        R(w.HostRoom.Session.LocalItems.Pending is { Def.Id: "INT-2c" } pending &&
          pending.ResolveAtMs == t0 + MatchItems.Inf4DelayMs, "INF-4 delays first INT for 3s");
        R(!w.HostRoom.Session.LocalItems.HasActiveInf4(t0), "INF-4 ends immediately on trigger");
        R(w.HostRoom.Session.Events.Any(e => e.Kind == "inf4Warning") &&
          w.GuestRoom.Session.Events.Any(e => e.Kind == "inf4Warning"), "INF-4 warning broadcast");

        // No DEF within 3 seconds: the delayed INT resolves normally and applies to the target.
        w.Net.Now = t0 + MatchItems.Inf4DelayMs + 1;
        w.TickHost();
        w.Pump();
        R(w.HostRoom.Session.LocalItems.Pending == null, "pending INT cleared after resolve");
        var applied2c = w.HostRoom.Session.CurrentEffects();
        R(Near(applied2c.TensionDelta, 0.20) && Near(applied2c.UnhookDelta, 0.20),
            "delayed INT resolves after 3 seconds");
        R(w.HostRoom.Session.Events.Any(e => e.Kind == "inf4Resolve") &&
          w.GuestRoom.Session.Events.Any(e => e.Kind == "inf4Resolve"), "INF-4 resolve notice");
        R(!w.GuestRoom.Session.Events.Any(e => e.Kind == "rejected"),
            "INF-4 resolution is not reported as an item rejection");

        // After both cooldowns, DEF-2c shield absorbs the next INT (attacker still consumes it).
        w.Net.Now = t0 + 16_000;
        R(w.HostRoom.Session.TryUseItem("DEF-2c", 10) == "", "host DEF-2c");
        w.Pump();
        R(w.HostRoom.Session.LocalItems.ActiveShield(w.Net.Now) != null, "DEF-2c shield active");
        R(w.GuestRoom.Session.TryUseItem("INT-1a", 10) == "", "guest INT-1a into shield");
        w.Pump();
        R(w.HostRoom.Session.LocalItems.ActiveShield(w.Net.Now) == null, "DEF-2c shield consumed");
        R(Near(w.HostRoom.Session.CurrentEffects().WaitSpeedDelta, 0), "shielded INT does not slow host");
        R(w.GuestRoom.Session.Events.Any(e => e.Kind == "shield"), "shield block notice delivered");
        R(w.JournalOf(true).Multiplayer.Items.GetValueOrDefault("DEF-2c") == 0 &&
          w.JournalOf(false).Multiplayer.Items.GetValueOrDefault("INT-1a") == 0,
            "blocked INT and shield are both consumed");

        // INF-1 reveals the target to the actor only and remains an actor-side information effect.
        w.Net.Now = t0 + 31_001;
        R(w.HostRoom.Session.TryUseItem("INF-1", 11) == "", "host INF-1");
        w.Pump();
        R(w.HostRoom.Session.Reveals.Any(r => r.RevealKind == "scope" && r.Targets.Any(t => t.Id == 11)),
            "INF-1 scope reveal delivered to actor");
        R(!w.GuestRoom.Session.Reveals.Any(r => r.RevealKind == "scope"), "INF-1 reveal private to actor");
        R(w.HostRoom.Session.LocalItems.VisibleEffects(w.Net.Now).Any(e => e.ItemId == "INF-1") &&
          !w.GuestRoom.Session.LocalItems.VisibleEffects(w.Net.Now).Any(e => e.ItemId == "INF-1"),
            "INF-1 mirror belongs to actor, not target");
        R(w.HostRoom.Session.LocalItems.UsesUsed == 3 &&
          w.JournalOf(true).Multiplayer.Items.GetValueOrDefault("INF-1") == 0, "INF-1 third use consumed");
    }

    static void Inf4DelayedShield(DirectoryInfo root, ContentSnapshot content)
    {
        using var w = new RoomWorld(root, content, "inf4shield", 0x2345, 400, 400);
        w.Buy(true, "INF-4b");
        w.Buy(true, "DEF-2c");
        w.Buy(false, "INT-1a");
        R(w.HostRoom.AddToLoadout("INF-4b") == "", "inf4shield host INF-4b");
        R(w.HostRoom.AddToLoadout("DEF-2c") == "", "inf4shield host DEF-2c");
        R(w.GuestRoom.AddToLoadout("INT-1a") == "", "inf4shield guest INT-1a");
        w.HostRoom.ToggleLocalReady();
        w.GuestRoom.ToggleLocalReady();
        w.Pump();
        R(w.HostRoom.CanStart(out var why), "inf4shield can start: " + why);
        string startError = "";
        w.WithHost(() => startError = w.HostRoom.StartMatch());
        R(startError == "", "inf4shield start: " + startError);
        w.Pump();
        long startAt = w.HostRoom.Session.StartAtLocalMs;
        w.Net.Now = startAt + 200;
        w.TickHost();
        w.TickGuest();
        R(w.HostRoom.Session.Running && w.GuestRoom.Session.Running, "inf4shield countdown finished");

        long t0 = w.Net.Now;
        R(w.HostRoom.Session.TryUseItem("INF-4b", 10) == "", "inf4shield INF-4b");
        w.Pump();
        R(w.HostRoom.Session.LocalItems.HasActiveInf4(t0), "inf4shield INF-4b active");
        // Wait for shared cooldown, then raise a shield while INF-4b is still active (30s duration).
        long t1 = t0 + MatchItems.SharedCooldownMs + 1;
        w.Net.Now = t1;
        w.TickHost();
        R(w.HostRoom.Session.LocalItems.HasActiveInf4(t1), "inf4shield INF-4b still active after cooldown");
        R(w.HostRoom.Session.TryUseItem("DEF-2c", 10) == "", "inf4shield DEF-2c");
        w.Pump();
        R(w.HostRoom.Session.LocalItems.ActiveShield(t1) != null, "inf4shield shield active");
        R(w.GuestRoom.Session.TryUseItem("INT-1a", 10) == "", "inf4shield guest INT-1a");
        w.Pump();
        // INF-4 delay takes priority over the existing shield; the shield is consumed at resolution.
        R(w.HostRoom.Session.LocalItems.Pending is { Def.Id: "INT-1a" } &&
          w.HostRoom.Session.LocalItems.ActiveShield(t1) != null, "inf4shield INT delayed, shield kept");
        R(!w.HostRoom.Session.Events.Any(e => e.Kind == "shield"), "inf4shield shield not consumed at use");
        long resolveAt = t1 + MatchItems.Inf4DelayMs + 1;
        w.Net.Now = resolveAt;
        w.TickHost();
        w.Pump();
        R(w.HostRoom.Session.LocalItems.Pending == null, "inf4shield pending resolved");
        R(w.HostRoom.Session.LocalItems.ActiveShield(resolveAt) == null, "inf4shield shield consumed at resolution");
        R(Near(w.HostRoom.Session.CurrentEffects().WaitSpeedDelta, 0), "inf4shield delayed INT blocked by shield");
        R(w.HostRoom.Session.Events.Any(e => e.Kind == "shield") &&
          !w.HostRoom.Session.Events.Any(e => e.Kind == "inf4Resolve"),
            "inf4shield reports shield block instead of resolution");
        R(w.GuestRoom.Session.Events.Any(e => e.Kind == "shield") &&
          w.GuestRoom.Session.Events.Any(e => e.Kind == "inf4Warning") &&
          !w.GuestRoom.Session.Events.Any(e => e.Kind == "inf4Resolve"),
            "inf4shield guest sees warning then shield block");
        R(w.JournalOf(true).Multiplayer.Items.GetValueOrDefault("INF-4b") == 0 &&
          w.JournalOf(true).Multiplayer.Items.GetValueOrDefault("DEF-2c") == 0 &&
          w.JournalOf(false).Multiplayer.Items.GetValueOrDefault("INT-1a") == 0,
            "inf4shield all items consumed even when blocked");
    }

    static void Inf4SecondIntImmediate(DirectoryInfo root, ContentSnapshot content)
    {
        using var w = new RoomWorld(root, content, "inf4second", 0x3333, 300, 300, includeThird: true);
        w.Buy(true, "INF-4b");
        w.Buy(false, "INT-1a");
        w.BuyThird("INT-2a");
        R(w.HostRoom.AddToLoadout("INF-4b") == "", "host loadout");
        R(w.GuestRoom.AddToLoadout("INT-1a") == "", "guest loadout");
        R(w.ThirdRoom.AddToLoadout("INT-2a") == "", "third loadout");
        w.HostRoom.ToggleLocalReady();
        w.GuestRoom.ToggleLocalReady();
        w.ThirdRoom.ToggleLocalReady();
        w.Pump();
        R(w.HostRoom.CanStart(out var why), "3p can start: " + why);
        string startError = "";
        w.WithHost(() => startError = w.HostRoom.StartMatch());
        R(startError == "", "3p start: " + startError);
        w.Pump();
        long startAt = w.HostRoom.Session.StartAtLocalMs;
        w.Net.Now = startAt + 200;
        w.TickHost();
        w.TickGuest();
        w.TickThird();
        R(w.HostRoom.Session.Running && w.GuestRoom.Session.Running && w.ThirdRoom.Session.Running,
            "3p countdown finished");

        long t0 = w.Net.Now;
        R(w.HostRoom.Session.TryUseItem("INF-4b", 10) == "", "host INF-4b");
        w.Pump();
        R(w.GuestRoom.Session.TryUseItem("INT-1a", 10) == "", "guest first INT");
        w.Pump();
        R(w.HostRoom.Session.LocalItems.Pending is { Def.Id: "INT-1a" }, "first INT is delayed");
        R(w.ThirdRoom.Session.TryUseItem("INT-2a", 10) == "", "third second INT");
        w.Pump();
        R(w.HostRoom.Session.LocalItems.Pending is { Def.Id: "INT-1a" }, "pending remains the first INT");
        var effects = w.HostRoom.Session.CurrentEffects();
        R(Near(effects.TensionDelta, 0.10) && Near(effects.UnhookDelta, 0.10) && Near(effects.WaitSpeedDelta, 0),
            "second INT applies immediately while first is pending");
        R(w.JournalOf(true).Multiplayer.Stats.Matches == 0, "no save side effect from item flow");
        R(w.JournalOf(false).Multiplayer.Items.GetValueOrDefault("INT-1a") == 0 &&
          w.ThirdJournal().Multiplayer.Items.GetValueOrDefault("INT-2a") == 0, "both INT items consumed");
        R(!w.ThirdRoom.Session.Events.Any(e => e.Kind == "rejected"), "second INT accepted");

        w.Net.Now = t0 + MatchItems.Inf4DelayMs + 1;
        w.TickHost();
        w.Pump();
        R(w.HostRoom.Session.LocalItems.Pending == null, "first INT resolves after delay");
        var after = w.HostRoom.Session.CurrentEffects();
        R(Near(after.WaitSpeedDelta, -0.10) && Near(after.TensionDelta, 0.10) && Near(after.UnhookDelta, 0.10),
            "delayed INT-1a coexists with immediate INT-2a");
    }

    static void CommitTimeoutRollback(DirectoryInfo root, ContentSnapshot content)
    {
        using var w = new RoomWorld(root, content, "timeout", 111, 200, 200);
        w.Buy(true, "INF-2", 1);
        w.Buy(false, "INT-1a", 1);
        R(w.HostRoom.AddToLoadout("INF-2") == "" && w.HostRoom.TogglePreInfo("INF-2") == "", "host preinfo setup");
        R(w.GuestRoom.AddToLoadout("INT-1a") == "", "guest loadout");
        w.HostRoom.ToggleLocalReady();
        w.GuestRoom.ToggleLocalReady();
        w.Pump();
        R(w.HostRoom.CanStart(out var why), "unlock timeout can start: " + why);
        // Drop Commit to the guest so host hits commit timeout.
        w.Net.Drop = (target, type) => target.ID == 11 && type == MatchMessageTypes.Commit;
        string startError = "";
        w.WithHost(() => startError = w.HostRoom.StartMatch());
        R(startError == "", "start timeout match: " + startError);
        w.Pump();
        R(w.HostRoom.Phase == RoomPhase.Committing && w.GuestRoom.Phase == RoomPhase.Preparing,
            "host committed, guest waiting (commit dropped)");
        R(w.Coins(true) == 200 - 12 - 50 && w.JournalOf(true).Multiplayer.Items.GetValueOrDefault("INF-2") == 0,
            "host fee and preinfo consumed before timeout");
        w.Net.Now += 8100;
        w.Net.Drop = null;
        w.TickHost();
        w.Pump();
        R(w.HostRoom.Phase == RoomPhase.Lobby && w.GuestRoom.Phase == RoomPhase.Lobby, "timeout returns to lobby");
        R(w.Coins(true) == 200 - 12 && w.JournalOf(true).Multiplayer.Items.GetValueOrDefault("INF-2") == 1,
            "timeout refunds fee and restores preinfo");
        R(w.Coins(false) == 200 - 5 && w.JournalOf(false).Multiplayer.Stats.Matches == 0 &&
          w.JournalOf(true).Multiplayer.Stats.Matches == 0, "timeout no history or guest charge");
        R(!w.HostWin.IsGameRunning && !w.GuestWin.IsGameRunning, "timeout clears running flag");
        // Host can start again after rollback.
        R(w.HostRoom.ToggleLocalReady() == "" && w.GuestRoom.ToggleLocalReady() == "", "re-ready after timeout");
        w.Pump();
        R(w.HostRoom.CanStart(out _), "can start again after rollback");
    }

    static void ForfeitAndHostAbort(DirectoryInfo root, ContentSnapshot content)
    {
        using var w = new RoomWorld(root, content, "forfeit", 222, 120, 100);
        w.HostRoom.ToggleLocalReady();
        w.GuestRoom.ToggleLocalReady();
        w.Pump();
        string startError = "";
        w.WithHost(() => startError = w.HostRoom.StartMatch());
        R(startError == "", "start forfeit match: " + startError);
        w.Pump();
        R(w.HostRoom.Phase == RoomPhase.Running && w.GuestRoom.Phase == RoomPhase.Running, "running before forfeit");
        w.GuestRoom.ForfeitLocal("left");
        w.Pump();
        R(w.GuestRoom.Phase == RoomPhase.Lobby, "forfeiter returned to lobby");
        R(w.HostRoom.Phase == RoomPhase.Lobby, "host canceled when active < 2");
        R(w.Coins(true) == 120 && w.Coins(false) == 50, "forfeit loses fee, host refunded");
        R(w.JournalOf(false).Multiplayer.Stats.Matches == 0 && w.JournalOf(true).Multiplayer.Stats.Matches == 0,
            "forfeit writes no history");
        R(!w.HostWin.IsGameRunning && !w.GuestWin.IsGameRunning, "forfeit clears running flag");

        // Second match: host closes/aborts; both present players get refunds.
        string hostReadyResult = w.HostRoom.ToggleLocalReady();
        string guestReadyResult = w.GuestRoom.ToggleLocalReady();
        R(hostReadyResult == "" && guestReadyResult == "", "re-ready " + hostReadyResult + "/" + guestReadyResult);
        w.Pump();
        R(w.HostRoom.CanStart(out var why), "can start second: " + why);
        startError = "";
        w.WithHost(() => startError = w.HostRoom.StartMatch());
        R(startError == "", "start second match: " + startError);
        w.Pump();
        R(w.JournalOf(true).Coins == 70 && w.JournalOf(false).Coins == 0, "second entry deducted");
        w.WithHost(() => w.HostRoom.LeaveMatchWindow());
        w.Pump();
        R(w.HostRoom.Phase == RoomPhase.Lobby && w.GuestRoom.Phase == RoomPhase.Lobby, "host abort returns lobby");
        R(w.Coins(true) == 120 && w.Coins(false) == 50, "host abort refunds both present players");
        R(w.JournalOf(true).Multiplayer.Stats.Matches == 0 && w.JournalOf(false).Multiplayer.Stats.Matches == 0,
            "abort writes no history");
    }

    static void MalformedPacketsAndLeaveJoin(DirectoryInfo root, ContentSnapshot content)
    {
        using var w = new RoomWorld(root, content, "malformed", 333, 200, 200);
        w.Buy(false, "INT-1a", 1);
        R(w.GuestRoom.AddToLoadout("INT-1a") == "", "guest loadout");
        w.HostRoom.ToggleLocalReady();
        w.GuestRoom.ToggleLocalReady();
        w.Pump();
        string startError = "";
        w.WithHost(() => startError = w.HostRoom.StartMatch());
        R(startError == "", "start malformed match: " + startError);
        w.Pump();
        long startAt = w.HostRoom.Session.StartAtLocalMs;
        w.Net.Now = startAt + 200;
        w.TickHost();
        w.TickGuest();
        long coinsBefore = w.Coins(false);
        // Malformed JSON, wrong version, non-object, oversize and unknown item/type do not crash or mutate saves.
        w.GuestWin.SendRaw(10, MatchMessageTypes.ItemUse, "not-json");
        w.GuestWin.SendRaw(10, MatchMessageTypes.ItemUse, "{\"v\":2,\"mid\":\"x\",\"seq\":1}");
        w.GuestWin.SendRaw(10, MatchMessageTypes.ItemUse, "[1,2,3]");
        w.GuestWin.SendRaw(10, MatchMessageTypes.ItemUse, new string('{', 2000));
        w.GuestWin.SendRaw(10, MatchMessageTypes.Hello, "{\"v\":1,\"name\":");
        string mid = w.GuestRoom.Session.MatchId;
        w.GuestWin.SendRaw(10, MatchMessageTypes.ItemUse,
            "{\"v\":1,\"mid\":\"" + mid + "\",\"seq\":1,\"itemId\":\"INT-2a\",\"targetId\":10,\"castIndex\":-1,\"atMs\":" + w.Net.Now + "}");
        w.GuestWin.SendRaw(10, MatchMessageTypes.CatchReport,
            "{\"v\":1,\"mid\":\"" + mid + "\",\"castIndex\":0,\"caught\":true,\"speciesId\":\"00\",\"grams\":100,\"elapsedMs\":1,\"score\":999}");
        w.GuestWin.SendRaw(10, MatchMessageTypes.CastReport,
            "{\"v\":1,\"mid\":\"" + mid + "\",\"castIndex\":0,\"castPower\":2,\"landing\":9}");
        for (int i = 0; i < 12; i++)
            w.GuestWin.SendRaw(10, MatchMessageTypes.ResyncRequest, "{\"v\":1,\"mid\":\"" + mid + "\"}");
        w.Pump();
        R(w.HostRoom.Phase == RoomPhase.Running && w.GuestRoom.Phase == RoomPhase.Running,
            "malformed traffic does not crash or end match");
        R(w.Coins(false) == coinsBefore && w.JournalOf(false).Multiplayer.Stats.Matches == 0,
            "malformed traffic does not mutate saves");
        R(w.GuestRoom.Session.UseRejection("INT-1a", 10, w.Net.Now) == "", "valid item remains usable");
        R(w.HostRoom.Members.Any(m => m.Id == 11 && m.Connected), "connection state intact");

        // A member joining during a running match becomes spectator and cannot receive Prepare/participate.
        var third = new FakeWindow(w.Net, 12, "Third", false, 10, 777);
        third.SetFriends(
            new FakeFriend { FriendID = 10, Name = "Host", LobbyID = 777, IsMe = false },
            new FakeFriend { FriendID = 11, Name = "Guest", LobbyID = 777, IsMe = false },
            new FakeFriend { FriendID = 12, Name = "Third", LobbyID = 777, IsMe = true });
        w.HostWin.SetFriends(
            new FakeFriend { FriendID = 10, Name = "Host", LobbyID = 777, IsMe = true },
            new FakeFriend { FriendID = 11, Name = "Guest", LobbyID = 777, IsMe = false },
            new FakeFriend { FriendID = 12, Name = "Third", LobbyID = 777, IsMe = false });
        w.HostWin.TriggerJoined(12);
        w.Pump();
        R(w.HostRoom.Members.Any(m => m.Id == 12 && m.Spectator), "late joiner is spectator");
        R(w.HostRoom.ActiveMatchId == mid && w.HostRoom.Phase == RoomPhase.Running, "late join does not disrupt match");
        // Leave during match marks the guest forfeited; with 2 initial players remaining < 2 => abort/refund host.
        w.HostWin.TriggerLeft(11);
        w.Pump();
        R(!w.HostRoom.Members.Any(m => m.Id == 11), "left member removed on return to lobby");
        R(w.HostRoom.Phase == RoomPhase.Lobby, "2-player match aborts when opponent leaves");
        R(w.Coins(true) == 200 && w.Coins(false) == 145, "host refunded, leaver loses entry fee");
    }
}
