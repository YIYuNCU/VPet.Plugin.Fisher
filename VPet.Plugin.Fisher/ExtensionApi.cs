using System;
using System.Collections.Generic;
using System.Linq;

namespace VPet.Plugin.Fisher;

public sealed record ExtensionApiInfo(string ApiVersion, long Generation, bool CanWrite);

public sealed record ExtensionFishView(
    string Id, string Name, string[] Sites, string Rank, int RankIndex, string Group,
    int MinGrams, int MaxGrams, double Weight, double PullSpeed, int Energy, double ReactionSeconds,
    double BandFactor, string Behavior, double Period, double Amplitude, int Wear, int Star,
    string PreferredBait, string LandingPref, string TimePref, string TidePref, string WeatherPref,
    int PriceBase, int XpBase, double WeightFactorMin, double WeightFactorMax,
    bool Builtin, bool UsesModernRules, IReadOnlyDictionary<string, double> BaitRates);

public sealed record ExtensionRodDefView(
    string Id, string Name, int YellowRight, int MaxDurability, int RepairPrice, int Price,
    bool Purchasable, bool Builtin);

public sealed record ExtensionBaitDefView(
    string Id, string Name, double DefaultRate, int UsesPerPortion, int Price,
    bool FreeRefill, bool Purchasable, bool Builtin, IReadOnlyDictionary<string, double> FishRates);

public sealed record ExtensionSiteDefView(
    string Id, string Name, string Image, int Index, int LeftYellow, double PullFactor,
    int UnlockLevel, string RequiresChapter, string[] AllowedGroups, bool Builtin);

public sealed record ExtensionContentSnapshot(
    string Version,
    IReadOnlyList<ExtensionFishView> Fish,
    IReadOnlyList<ExtensionRodDefView> Rods,
    IReadOnlyList<ExtensionBaitDefView> Baits,
    IReadOnlyList<ExtensionSiteDefView> Sites,
    IReadOnlyList<string> PackIssues);

public sealed record ExtensionFishBagView(
    Guid Id, string SpeciesId, int Grams, DateTimeOffset CaughtAt, bool Shiny,
    FishOrigin Origin, FishLocation Location, bool Locked, long PriceAtCatch);

public sealed record ExtensionCodexView(
    string SpeciesId, int Count, int MaxGrams, DateTimeOffset FirstCaughtAt, int ShinyCount);

public sealed record ExtensionRodStateView(
    string Id, string Name, bool Owned, bool Usable, int Durability, int MaxDurability,
    bool Purchasable, int Price, int RepairPrice, bool Builtin);

public sealed record ExtensionBaitStateView(
    string Id, string Name, int Uses, int UsesPerPortion, int Price,
    bool FreeRefill, bool Purchasable, bool Claimable, bool Builtin);

public sealed record ExtensionSiteStateView(
    string Id, string Name, int Index, int LeftYellow, double PullFactor,
    int UnlockLevel, bool Unlocked, bool Builtin);

public sealed record ExtensionPlayerState(
    Guid SaveId, long Sequence, bool ReadOnly, string ReadOnlyReason,
    long Coins, long Experience, int Level,
    IReadOnlyList<ExtensionFishBagView> Inventory,
    IReadOnlyList<ExtensionCodexView> Codex,
    IReadOnlyList<ExtensionRodStateView> Rods,
    IReadOnlyList<ExtensionBaitStateView> Baits,
    IReadOnlyList<ExtensionSiteStateView> Sites,
    IReadOnlyList<string> UnlockedSites,
    int? AutoDeviceDurability, bool AutoRunning, bool AutoPaused, int SiteIndex);

public sealed record ExtensionAddFishRequest(
    Guid? Id, string SpeciesId, int Grams, bool Shiny = false,
    FishOrigin Origin = FishOrigin.Manual, bool? Locked = null);

public sealed record ExtensionOperationResult(bool Ok, string Error = "", Guid? FishId = null, long Amount = 0);

public sealed record ExtensionWriteOptions(Guid? RequestId = null, long? ExpectedSequence = null);

public interface IFisherExtensionApi
{
    string ApiVersion { get; }
    long Generation { get; }
    bool IsAvailable { get; }
    bool CanWrite { get; }
    ExtensionApiInfo Info { get; }
    ExtensionContentSnapshot GetContent();
    ExtensionPlayerState GetState();
    event Action StateChanged;
    event Action ContentChanged;

    ExtensionOperationResult AddFish(ExtensionAddFishRequest request, ExtensionWriteOptions options = null);
    ExtensionOperationResult RemoveFish(Guid fishId, bool allowLocked = false, ExtensionWriteOptions options = null);
    ExtensionOperationResult SetFishLocked(Guid fishId, bool locked, ExtensionWriteOptions options = null);
    ExtensionOperationResult GrantRod(string rodId, int? durability = null, ExtensionWriteOptions options = null);
    ExtensionOperationResult RevokeRod(string rodId, ExtensionWriteOptions options = null);
    ExtensionOperationResult SetRodDurability(string rodId, int durability, ExtensionWriteOptions options = null);
    ExtensionOperationResult RepairRod(string rodId, ExtensionWriteOptions options = null);
    ExtensionOperationResult SetBaitUses(string baitId, int uses, ExtensionWriteOptions options = null);
    ExtensionOperationResult AddBaitUses(string baitId, int delta, ExtensionWriteOptions options = null);
    ExtensionOperationResult SetDeviceDurability(int? durability, ExtensionWriteOptions options = null);
}

// Public entry point for in-process code extensions. Writes require the plugin setting AllowExtensionWrites.
public static class FisherApi
{
    public const string CodeApiVersion = "1.0";
    static readonly object Gate = new();
    static IFisherExtensionApi current;
    internal static void Register(IFisherExtensionApi api)
    {
        lock (Gate) current = api;
    }
    internal static void Unregister(IFisherExtensionApi api)
    {
        lock (Gate) if (ReferenceEquals(current, api)) current = null;
    }
    public static bool TryGet(out IFisherExtensionApi api)
    {
        lock (Gate) api = current;
        return api != null && api.IsAvailable;
    }
    public static IFisherExtensionApi Get() => TryGet(out var api) ? api : null;
}

internal sealed class FisherExtensionApi : IFisherExtensionApi
{
    readonly FishingSession session;
    readonly ContentStore store;
    readonly Func<bool> available;
    readonly Func<bool> canWrite;
    readonly Action<Action> dispatch;
    readonly long generation = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    bool disposed;

    public string ApiVersion => FisherApi.CodeApiVersion;
    public long Generation => generation;
    public bool IsAvailable => !disposed && (available?.Invoke() ?? true);
    public bool CanWrite => IsAvailable && (canWrite?.Invoke() ?? false);
    public ExtensionApiInfo Info => new(ApiVersion, Generation, CanWrite);
    public event Action StateChanged;
    public event Action ContentChanged;

    internal FisherExtensionApi(FishingSession session, ContentStore store, Func<bool> available,
        Func<bool> canWrite, Action<Action> dispatch)
    {
        this.session = session;
        this.store = store;
        this.available = available;
        this.canWrite = canWrite;
        this.dispatch = dispatch ?? (action => action());
        session.Changed += OnSessionChanged;
        store.Changed += OnContentChanged;
    }

    void OnSessionChanged()
    {
        if (!disposed) StateChanged?.Invoke();
    }
    void OnContentChanged()
    {
        if (!disposed) ContentChanged?.Invoke();
    }
    internal void Dispose()
    {
        if (disposed) return;
        disposed = true;
        session.Changed -= OnSessionChanged;
        store.Changed -= OnContentChanged;
        StateChanged = null;
        ContentChanged = null;
    }

    static string Text(LocalName name)
    {
        if (name == null) return "";
        if (name.Core != null) return name.Core;
        return name.Values.ValueKind == System.Text.Json.JsonValueKind.Object &&
               name.Values.TryGetProperty("zh-Hans", out var value) && value.ValueKind == System.Text.Json.JsonValueKind.String
            ? value.GetString() : "";
    }

    T Run<T>(Func<T> action)
    {
        T result = default;
        Exception error = null;
        dispatch(() =>
        {
            try { result = action(); }
            catch (Exception e) { error = e; }
        });
        if (error != null) throw error;
        return result;
    }
    ExtensionOperationResult Fail(string message) => new(false, message);
    static ExtensionOperationResult FromTrade(TradeResult result, Guid? fishId = null) =>
        new(result.Ok, result.Error, fishId, result.Amount);

    public ExtensionContentSnapshot GetContent()
    {
        if (!IsAvailable) return new ExtensionContentSnapshot("", [], [], [], [], []);
        return Run(() =>
        {
            var data = store.Current;
            return new ExtensionContentSnapshot(
                data.Version,
                data.Fish.Select(f => new ExtensionFishView(
                    f.Id, Text(f.Name), f.Sites.Select(i => data.SiteIds[i]).ToArray(),
                    Ranks(f.Rank), f.Rank, f.Group, f.Min, f.Max, f.Weight, f.PullSpeed, f.Energy,
                    f.Reaction, (double)f.BandFactor, f.Behavior.ToString(), f.Period, f.Amplitude,
                    f.Wear, f.Star, f.PreferredBait ?? "", f.LandingPref.ToString(), f.TimePref.ToString(),
                    f.TidePref.ToString(), f.WeatherPref.ToString(), f.PriceBase, f.XpBase,
                    f.WeightMin, f.WeightMax, f.Builtin, f.ModernAuto,
                    new Dictionary<string,double>(f.BaitRates))).ToArray(),
                data.Rods.Select(r => new ExtensionRodDefView(
                    r.Id, Text(r.Name), r.YellowRight, r.MaxDurability, r.RepairPrice, r.Price,
                    r.Purchasable, r.Builtin)).ToArray(),
                data.Baits.Select(b => new ExtensionBaitDefView(
                    b.Id, Text(b.Name), b.DefaultRate, b.UsesPerPortion, b.Price, b.FreeRefill,
                    b.Purchasable, b.Builtin, new Dictionary<string,double>(b.FishRates))).ToArray(),
                data.SiteDefs.Select((s, i) => new ExtensionSiteDefView(
                    s.Id, Text(s.Name), s.Image, i, s.LeftYellow, s.PullFactor, s.UnlockLevel,
                    s.RequiresChapter ?? "", s.AllowedGroups.ToArray(), s.Builtin)).ToArray(),
                data.Issues.Select(i => $"{i.Folder} {i.Path}: {i.Reason} {i.Detail}".Trim()).ToArray());
        });
    }

    public ExtensionPlayerState GetState()
    {
        if (!IsAvailable) return new ExtensionPlayerState(Guid.Empty, 0, true, "扩展 API 不可用", 0, 0, 1, [], [], [], [], [], [], null, false, false, 0);
        return Run(() =>
        {
            var j = session.Journal;
            var data = store.Current;
            var inventory = j.Inventory.Select(f => new ExtensionFishBagView(
                f.Id, f.SpeciesId, f.Grams, f.CaughtAt, f.Shiny, f.Origin, f.Location, f.Locked, f.PriceAtCatch)).ToArray();
            var codex = j.Codex.Select(c => new ExtensionCodexView(
                c.SpeciesId, c.Count, c.MaxGrams, c.FirstCaughtAt, c.ShinyCount)).ToArray();
            var rods = data.Rods.Select(r =>
            {
                bool owned = session.RodSelectable(r.Id);
                int durability = owned ? session.RodDurability(r.Id) : 0;
                return new ExtensionRodStateView(r.Id, Text(r.Name), owned, session.RodUsable(r.Id),
                    durability, r.MaxDurability, r.Purchasable, r.Price, r.RepairPrice, r.Builtin);
            }).ToArray();
            var baits = data.Baits.Select(b =>
            {
                int uses = session.BaitUses(b.Id);
                return new ExtensionBaitStateView(b.Id, Text(b.Name), uses, b.UsesPerPortion, b.Price,
                    b.FreeRefill, b.Purchasable, b.FreeRefill && uses <= 0, b.Builtin);
            }).ToArray();
            var sites = data.SiteDefs.Select((s, i) => new ExtensionSiteStateView(
                s.Id, Text(s.Name), i, s.LeftYellow, s.PullFactor, s.UnlockLevel, session.SiteUnlocked(i), s.Builtin)).ToArray();
            return new ExtensionPlayerState(j.SaveId, j.Sequence, session.ReadOnly, session.JournalIssue,
                j.Coins, j.Experience, JournalRules.Level(j.Experience), inventory, codex, rods, baits, sites,
                j.UnlockedSites.ToArray(), j.AutoDeviceDurability, session.Running,
                session.Running && session.Pause != PauseReason.None, session.Site);
        });
    }

    static string Ranks(int rank) => rank switch
    {
        0 => "common", 1 => "fine", 2 => "rare", 3 => "epic", 4 => "legendary", 5 => "king", _ => "unknown"
    };

    bool CanModify(out ExtensionOperationResult error)
    {
        error = null;
        if (!IsAvailable) { error = Fail("扩展 API 不可用"); return false; }
        if (!CanWrite) { error = Fail("代码扩展写入未通过插件配置开启"); return false; }
        if (session.Running && session.Pause == PauseReason.None) { error = Fail("正在自动钓鱼"); return false; }
        if (session.Manual.State != Phase.Ready) { error = Fail("正在手动钓鱼"); return false; }
        return true;
    }

    ExtensionOperationResult Modify(string transactionKind, ExtensionWriteOptions options, Func<ExtensionOperationResult> action)
    {
        if (!CanModify(out var error)) return error;
        if (options?.ExpectedSequence is long expected && Run(() => session.Journal.Sequence != expected))
            return Fail("存档序号已变化，请刷新状态后重试");
        var result = Run(() =>
        {
            if (transactionKind != null && options?.RequestId is Guid rid && rid != Guid.Empty &&
                session.Journal.Transactions.Any(t => t.Kind == transactionKind && t.RoundId == rid.ToString()))
                return new ExtensionOperationResult(true);
            return action();
        });
        if (result.Ok) Run(() => { session.NotifyChanged(); return 0; });
        return result;
    }

    public ExtensionOperationResult AddFish(ExtensionAddFishRequest request, ExtensionWriteOptions options = null)
    {
        if (request == null) return Fail("请求不能为空");
        return Modify("ext_add_fish", options, () =>
        {
            var def = store.Current.Fish.FirstOrDefault(f => f.SaveId == request.SpeciesId || f.Id == request.SpeciesId);
            if (def == null) return Fail("鱼种不存在或未安装");
            Guid id = request.Id ?? Guid.NewGuid();
            var result = session.Settlement.AddFish(id, def, request.Grams, request.Shiny, request.Origin, request.Locked,
                options?.RequestId, options?.ExpectedSequence);
            return FromTrade(result, id);
        });
    }

    public ExtensionOperationResult RemoveFish(Guid fishId, bool allowLocked = false, ExtensionWriteOptions options = null) =>
        Modify("ext_remove_fish", options, () => FromTrade(session.Settlement.RemoveFish(fishId, allowLocked,
            options?.RequestId, options?.ExpectedSequence)));

    public ExtensionOperationResult SetFishLocked(Guid fishId, bool locked, ExtensionWriteOptions options = null) =>
        Modify(null, options, () => session.SetLocked(fishId, locked) ? new ExtensionOperationResult(true) : Fail("无法修改鱼篓记录"));

    public ExtensionOperationResult GrantRod(string rodId, int? durability = null, ExtensionWriteOptions options = null) =>
        Modify("ext_grant_rod", options, () => FromTrade(session.Settlement.GrantRod(rodId, durability,
            options?.RequestId, options?.ExpectedSequence)));

    public ExtensionOperationResult RevokeRod(string rodId, ExtensionWriteOptions options = null) =>
        Modify("ext_revoke_rod", options, () => FromTrade(session.Settlement.RevokeRod(rodId,
            options?.RequestId, options?.ExpectedSequence)));

    public ExtensionOperationResult SetRodDurability(string rodId, int durability, ExtensionWriteOptions options = null) =>
        Modify("ext_set_rod_durability", options, () => FromTrade(session.Settlement.SetRodDurability(rodId, durability,
            options?.RequestId, options?.ExpectedSequence)));

    public ExtensionOperationResult RepairRod(string rodId, ExtensionWriteOptions options = null) =>
        Modify("repair_rod", options, () => FromTrade(session.Settlement.RepairRod(rodId,
            options?.RequestId, options?.ExpectedSequence)));

    public ExtensionOperationResult SetBaitUses(string baitId, int uses, ExtensionWriteOptions options = null) =>
        Modify("ext_set_bait_uses", options, () => FromTrade(session.Settlement.SetBaitUses(baitId, uses,
            options?.RequestId, options?.ExpectedSequence)));

    public ExtensionOperationResult AddBaitUses(string baitId, int delta, ExtensionWriteOptions options = null) =>
        Modify("ext_add_bait_uses", options, () => FromTrade(session.Settlement.AddBaitUses(baitId, delta,
            options?.RequestId, options?.ExpectedSequence)));

    public ExtensionOperationResult SetDeviceDurability(int? durability, ExtensionWriteOptions options = null) =>
        Modify("ext_set_device_durability", options, () => FromTrade(session.Settlement.SetDeviceDurability(durability,
            options?.RequestId, options?.ExpectedSequence)));
}
