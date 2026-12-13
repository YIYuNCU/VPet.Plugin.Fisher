using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace VPet.Plugin.Fisher;

internal record LocalName(string Core, JsonElement Values = default)
{
    public string Text(string language, Func<string,string> translate)
    {
        if (Core != null) return translate(Core);
        if (Values.TryGetProperty(language, out var text)) return text.GetString();
        if (language is "zh-TW" or "zh-Hant" && Values.TryGetProperty(language == "zh-TW" ? "zh-Hant" : "zh-TW", out text)) return text.GetString();
        return Values.GetProperty("zh-Hans").GetString();
    }
}

internal record FishDef(string Id, LocalName Name, string Image, ImmutableArray<int> Sites, int Rank,
    double Weight, int Min, int Max, int Energy, double Reaction, decimal BandFactor, double PullSpeed,
    double BaseWait, ImmutableDictionary<string,double> BaitRates)
{
    public string SaveId => Id.StartsWith("core:", StringComparison.Ordinal) ? Id[5..] : Id;
}
internal record RodDef(string Id, LocalName Name, string Icon, int YellowRight);
internal record BaitDef(string Id, LocalName Name, string Icon, double DefaultRate, ImmutableDictionary<string,double> FishRates);
internal record AnimationDef(string Id, string PetId, JsonElement Actions, ImmutableDictionary<string,string> Resources);
internal record PackInfo(string Id, LocalName Name, string Version, bool Enabled);

internal sealed class ContentSnapshot
{
    public const string Bamboo = "core:bamboo", Bread = "core:bread", Worm = "core:worm", Nectar = "core:nectar";
    public static readonly ImmutableArray<string> Sites = ["lake", "creek", "coast"];
    static readonly string[] Ranks = ["common", "fine", "rare", "epic", "legendary"];
    public readonly ImmutableArray<FishDef> Fish;
    public readonly ImmutableArray<RodDef> Rods;
    public readonly ImmutableArray<BaitDef> Baits;
    public readonly ImmutableArray<AnimationDef> Animations;
    public readonly ImmutableArray<PackInfo> Packs;
    public readonly ImmutableArray<PackIssue> Issues;
    readonly ImmutableDictionary<string, byte[]> images;
    public readonly string Version = Guid.NewGuid().ToString("N");
    public Stream OpenImage(string key) => images.TryGetValue(key, out var bytes) ? new MemoryStream(bytes, false) : null;
    public IEnumerable<FishDef> At(int site) => Fish.Where(f => f.Sites.Contains(site));

    public ContentSnapshot(PackScan scan, IReadOnlySet<string> disabled = null)
    {
        var issues = scan.Issues.ToList();
        var fish = new List<FishDef>();
        var rods = new List<RodDef>{ new(Bamboo, new("青竹竿"), null, 15) };
        var baits = new List<BaitDef>();
        var animations = new List<AnimationDef>();
        var assets = ImmutableDictionary.CreateBuilder<string,byte[]>();
        var empty = ImmutableDictionary<string,double>.Empty;
        foreach (var f in Species.All)
        {
            var rates = f.Index is >=13 and <=19 ? empty.Add(Worm,1.3) : f.Index is >=6 and <=9 ? empty.Add(Nectar,1.6) : empty;
            fish.Add(new("core:"+f.Id, new(f.Name), $"Fish/{f.Id}.png", [f.Site], f.Rank, 1, f.Min, f.Max, f.Energy,
                f.Reaction, 1m - .05m*f.Rank, 6+f.Rank, 8+f.Rank, rates));
        }
        baits.Add(new(Bread, new("面包屑"), null, 1, empty));
        baits.Add(new(Worm, new("蚯蚓"), null, 1, empty));
        baits.Add(new(Nectar, new("花蜜团"), null, 1, empty));
        var active = scan.Packs.Where(p => disabled?.Contains(p.Id) != true).ToList();
        static string Get(JsonElement el, string key) => el.GetProperty(key).GetString();
        static LocalName Name(JsonElement el) => new(null, el.GetProperty("name"));
        Packs = scan.Packs.Select(p => new PackInfo(p.Id, Name(p.Data), Get(p.Data,"version"), active.Contains(p))).ToImmutableArray();
        // Register both sides before checking references; optional targets may be installed later.
        var fishIds = fish.Select(f=>f.Id).ToHashSet();
        var baitIds = baits.Select(b=>b.Id).ToHashSet();
        foreach (var p in active)
        {
            fishIds.UnionWith(p.Items("fish").Select(x=>p.Id+":"+Get(x,"id")));
            baitIds.UnionWith(p.Items("baits").Select(x=>p.Id+":"+Get(x,"id")));
        }
        bool Check(Pack p, bool local)
        {
            bool valid = true;
            foreach (var (kind, field, ids) in new[]{("fish","baitRates",baitIds), ("baits","fishRates",fishIds)})
            {
                int i = 0;
                foreach (var entry in p.Items(kind))
                {
                    foreach (var rate in entry.GetProperty(field).EnumerateObject())
                    {
                        string owner = rate.Name.Split(':')[0];
                        if (local != (owner == p.Id || owner == "core") || ids.Contains(rate.Name)) continue;
                        issues.Add(new(p.Id, $"$.{kind}[{i}].{field}.{rate.Name}", local ? "引用错误，请核对对象 ID。" : "引用未安装，已忽略。", Warning: !local));
                        if (local) valid = false;
                    }
                    i++;
                }
            }
            return valid;
        }
        foreach (var p in active.Where(p=>!Check(p,true)).ToArray())
        {
            active.Remove(p);
            fishIds.RemoveWhere(id=>id.StartsWith(p.Id+":", StringComparison.Ordinal));
            baitIds.RemoveWhere(id=>id.StartsWith(p.Id+":", StringComparison.Ordinal));
        }
        static ImmutableDictionary<string,double> Rates(JsonElement item,string property,HashSet<string> targets) =>
            item.GetProperty(property).EnumerateObject().Where(pair=>targets.Contains(pair.Name)).ToImmutableDictionary(pair=>pair.Name,pair=>pair.Value.GetDouble());
        foreach (var pack in active)
        {
            Check(pack,false);
            var resources = ImmutableDictionary.CreateBuilder<string,string>();
            foreach (var (file, bytes) in pack.Images)
            {
                string key = $"assets/{Version}/{assets.Count}.png";
                resources.Add(file,key);
                assets.Add(key,bytes);
            }
            string Id(JsonElement item) => pack.Id+":"+Get(item,"id");
            foreach (var item in pack.Items("fish"))
            {
                var g = item.GetProperty("grams");
                var sites = item.GetProperty("sites").EnumerateArray().Select(s=>Sites.IndexOf(s.GetString())).ToImmutableArray();
                double Number(string key) => item.GetProperty(key).GetDouble();
                fish.Add(new(Id(item), Name(item), resources[Get(item,"image")], sites, Array.IndexOf(Ranks,Get(item,"rank")),
                    Number("weight"), (int)g[0].GetDecimal(), (int)g[1].GetDecimal(), (int)Number("energy"), Number("reactionSeconds"),
                    item.GetProperty("bandFactor").GetDecimal(), Number("pullSpeed"), Number("baseWaitSeconds"), Rates(item,"baitRates",baitIds)));
            }
            foreach (var item in pack.Items("rods"))
                rods.Add(new(Id(item), Name(item), resources[Get(item,"icon")], (int)item.GetProperty("yellowRight").GetDecimal()));
            foreach (var item in pack.Items("baits"))
                baits.Add(new(Id(item), Name(item), resources[Get(item,"icon")], item.GetProperty("defaultRate").GetDouble(), Rates(item,"fishRates",fishIds)));
            var map = resources.ToImmutable();
            int index=0;
            foreach (var item in pack.Items("animations"))
            {
                var actions=item.GetProperty("actions");
                animations.Add(new(Id(item), Get(item,"petId"), actions, map));
                foreach(var clip in actions.EnumerateObject())
                    if(clip.Value.TryGetProperty("desktopGraph",out var graph))
                        issues.Add(new(pack.Id,$"$.animations[{index}].actions.{clip.Name}.desktopGraph","桌面动作未登记，已跳过。",graph.GetString(),true));
                index++;
            }
        }
        Fish = [..fish]; Rods = [..rods]; Baits = [..baits]; Animations = [..animations]; Issues = [..issues]; images = assets.ToImmutable();
    }
}

// Single dispatcher owner. A pending refresh never replaces resources used by an open result card.
internal sealed class ContentStore
{
    public ContentSnapshot Current { get; private set; } = new(new([],[]));
    ContentSnapshot pending;
    public bool Pending => pending != null;
    public event Action Changed;
    public void Refresh(string root, IReadOnlySet<string> disabled, bool idle)
    {
        pending = new(PackLoader.Scan(root), disabled);
        if (idle) Publish();
    }
    public void Publish()
    {
        if (!Pending) return;
        Current = pending;
        pending = null;
        Changed?.Invoke();
    }
}
