using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using VPet.Plugin.Fisher;

var content = new ContentSnapshot(new([], []));
var baitIds = new[] { ContentSnapshot.Bread, ContentSnapshot.Worm, ContentSnapshot.Nectar, ContentSnapshot.Corn, ContentSnapshot.Shrimp };
var options = new SimOptions("Uniform", NeutralWater(0, ContentSnapshot.Bread), true, 0);
var main = new List<GroupResult>();
for (int site = 0; site < 3; site++)
    foreach (bool auto in new[] { false, true })
        foreach (var bait in baitIds)
        {
            var water = NeutralWater(site, bait);
            var opts = options with { Water = water };
            int seed = 1000 + site * 1000 + (auto ? 500 : 0) + Array.IndexOf(baitIds, bait) * 37;
            main.Add(Simulate(content, site, bait, auto, 100000, seed, opts));
        }

var sb = new StringBuilder();
sb.AppendLine("# Fisher 0.7.0 经济与规则模拟");
sb.AppendLine();
sb.AppendLine($"> 生成日期：{DateTime.Now:yyyy-MM-dd} · 固定随机种子（各组可复现）· 程序 `tests/Simulation` · 候选规则来自 `docs/12` 第 3–5 节。");
sb.AppendLine();
sb.AppendLine("## 口径");
sb.AppendLine();
sb.AppendLine("- 主矩阵：3 场地 × 手动/自动 × 5 饵，每组 100,000 次，共 3,000,000 次。主矩阵采用中性环境（本地时间 12:00、晴天、非晨昏、非涨潮）与手动均匀落点；手动开启保底，自动不抽王、不推进保底。");
sb.AppendLine("- 鱼竿按场地阶段统一使用轻木竿 / 玻纤竿 / 碳素竿，手动与自动同阶段同竿；饲料按每份次数摊销；鱼竿维修按 `满修价 / 最大耐久 × 实际磨损` 摊销；自动装置按 `120 / 120 = 1` 渔币/次摊销。只计算自动售价 0.65 一次，出售不再二次折价。");
sb.AppendLine("- 每次遭遇先按物种克重区间均匀抽重；内置鱼的重量系数 `w = 0.90 + 0.20 × 克重分位`，作用于拉力、体力、色带 `k / w` 与自动惩罚；外部 API 1 鱼保持 `w = 1`。手动单次时间 = 咬钩等待 + 遛鱼时间（体力 × w / 18），中等熟练度按鱼星级、场地与重量系数取 `0.98 − 0.05×(星−1) − 0.015×场地 − 0.03×(w−1)/0.10`，范围 [0.35, 0.99]；自动按第 3 节公式以百分数判定并直接使用咬钩等待时间。时间用于每小时净收益折算，不替代逐帧验证。");
sb.AppendLine("- 拒绝、空池或无效饵的单组没有可执行轮次，不计入收益；P10/P50/P90 为单次净收益分位数（含失败与成本）。");
sb.AppendLine();
sb.AppendLine("## 1. 主矩阵（100,000 次/组）");
sb.AppendLine();
sb.AppendLine("| 场地 | 模式 | 鱼饵 | 状态 | 有效/试验 | 上钩率 | 单次净收益 | 每小时净收益 | 失败率 | 平均秒/次 | P10 | P50 | P90 |");
sb.AppendLine("|---|---|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|");
foreach (var g in main)
{
    if (g.Fit is not (Fit.Available or Fit.Partial))
    {
        sb.AppendLine($"| {SiteName(g.Site)} | {ModeName(g.Auto)} | {BaitName(g.Bait)} | {g.Fit}（无适配鱼，不可开始） | 0/{g.Trials} | — | — | — | — | — | — | — | — |");
        continue;
    }
    sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
        $"| {SiteName(g.Site)} | {ModeName(g.Auto)} | {BaitName(g.Bait)} | {g.Fit} | {g.Trials}/{g.Trials} | {g.CatchRate:P2} | {g.MeanNet:F2} | {g.NetPerHour:F0} | {g.FailRate:P2} | {g.AvgSeconds:F2} | {g.P10:F1} | {g.P50:F1} | {g.P90:F1} |"));
}
sb.AppendLine();
var playableManual = main.Where(g => !g.Auto && g.Fit is Fit.Available or Fit.Partial).ToArray();
var nonPositive = playableManual.Where(g => g.NetPerHour <= 0).ToArray();
sb.AppendLine($"- 可执行手动组合 {playableManual.Length} 组，净收益全部为正：{(nonPositive.Length == 0 ? "是" : "否（" + string.Join("、", nonPositive.Select(g => $"{SiteName(g.Site)}/{BaitName(g.Bait)}")) + "）")}。");
var autoRows = main.Where(g => g.Auto).ToList();
var ratios = new List<(GroupResult Auto, GroupResult Manual, double Ratio)>();
foreach (var a in autoRows)
{
    var m = main.First(g => !g.Auto && g.Site == a.Site && g.Bait == a.Bait);
    if (m.Fit is Fit.Available or Fit.Partial && m.NetPerHour > 0 && a.Fit is Fit.Available or Fit.Partial)
        ratios.Add((a, m, a.NetPerHour / m.NetPerHour));
}
var over = ratios.Where(r => r.Ratio > .40).ToList();
sb.AppendLine($"- 自动/中等手动每小时净收益比：最高 {ratios.Max(r => r.Ratio):P1}（{SiteName(ratios.MaxBy(r => r.Ratio).Auto.Site)}/{BaitName(ratios.MaxBy(r => r.Ratio).Auto.Bait)}），超过 40% 的组 {over.Count}/{ratios.Count}。");
if (over.Count > 0)
    sb.AppendLine("- **内部待校准项**：按 0.5.0 基线不额外叠加后台尝试间隔时，自动净收益仍高于 40% 目标；本报告如实记录，0.7.0 仅内部冻结、未对外发行，进入 0.7.1 前必须调整自动节拍或在授权下调整规则并复跑本模拟。");
sb.AppendLine();

// Appendix: normalized weight vs actual encounter probability per site/bait.
sb.AppendLine("## 2. 归一化权重与实际遭遇概率（主矩阵）");
sb.AppendLine();
sb.AppendLine("归一化权重为忽略保底时按品质权重与鱼种权重归一的理论遭遇概率；实际概率为 100,000 次主矩阵中该鱼种被抽中的比例。");
sb.AppendLine();
sb.AppendLine("| 场地 | 鱼饵 | 鱼种 | 归一化权重 | 手动实际（含保底） | 自动实际 |");
sb.AppendLine("|---|---|---|---:|---:|---:|");
foreach (var site in Enumerable.Range(0, 3))
foreach (var bait in baitIds)
{
    var manual = main.First(g => !g.Auto && g.Site == site && g.Bait == bait);
    var auto = main.First(g => g.Auto && g.Site == site && g.Bait == bait);
    if (manual.Fit is not (Fit.Available or Fit.Partial) && auto.Fit is not (Fit.Available or Fit.Partial)) continue;
    foreach (var fish in content.Fish)
    {
        int idx = int.Parse(fish.SaveId);
        double norm = manual.NormProb[idx];
        double mp = manual.Trials > 0 ? manual.EncounterCounts[idx] / (double)manual.Trials : 0;
        double ap = auto.Trials > 0 ? auto.EncounterCounts[idx] / (double)auto.Trials : 0;
        if (norm == 0 && mp == 0 && ap == 0) continue;
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"| {SiteName(site)} | {BaitName(bait)} | {fish.SaveId} {fish.Name.Core} | {norm:P3} | {mp:P3} | {ap:P3} |"));
    }
}
sb.AppendLine();

// Landing controls.
sb.AppendLine("## 3. 落点对照组（20,000 次/组）");
sb.AppendLine();
sb.AppendLine("场地：枫叶溪谷，面包屑，手动中等熟练度；`偏好匹配遭遇占比` 指抽中鱼种的 `LandingPref` 与固定落点一致的比例。");
sb.AppendLine();
sb.AppendLine("| 落点 | 归一化权重匹配 | 偏好匹配遭遇占比 | 上钩率 | 每小时净收益 | 平均秒/次 |");
sb.AppendLine("|---|---:|---:|---:|---:|---:|");
foreach (var (label, landing) in new[] { ("Any（不指定）", Landing.Any), ("浅", Landing.Shallow), ("中", Landing.Mid), ("深", Landing.Deep) })
{
    var opts = new SimOptions(landing == Landing.Any ? "Any" : landing.ToString(), NewWater(1, ContentSnapshot.Bread, 12, 0, false, false), true, 0, landing);
    var g = Simulate(content, 1, ContentSnapshot.Bread, false, 20000, 5000 + (int)landing * 11, opts);
    double matchShare = 0, normMatch = 0;
    if (landing != Landing.Any)
    {
        for (int i = 0; i < 30; i++)
        {
            matchShare += g.EncounterCounts[i];
            if (content.Fish[i].LandingPref == landing) normMatch += g.NormProb[i];
        }
        var matched = 0;
        for (int i = 0; i < 30; i++) if (content.Fish[i].LandingPref == landing) matched += g.EncounterCounts[i];
        matchShare = matched / (double)Math.Max(1, g.EncounterCounts.Sum());
    }
    sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
        $"| {label} | {(landing == Landing.Any ? "—" : normMatch.ToString("P1"))} | {(landing == Landing.Any ? "—" : matchShare.ToString("P1"))} | {g.CatchRate:P2} | {g.NetPerHour:F0} | {g.AvgSeconds:F2} |"));
}
sb.AppendLine();

// Environment controls.
sb.AppendLine("## 4. 环境权重对照组（20,000 次/组，手动，面包屑）");
sb.AppendLine();
sb.AppendLine("| 场地/条件 | 鱼 00 实际 | 鱼 01 实际 | 鱼 04 实际 | 鱼 10 实际 | 鱼 22 实际 | 鱼 25 实际 | 每小时净收益 |");
sb.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|");
var envRows = new (string Name, int Site, Waters Water)[]
{
    ("湖畔 白天晴", 0, NewWater(0, ContentSnapshot.Bread, 12, 0, false, false)),
    ("湖畔 清晨晴", 0, NewWater(0, ContentSnapshot.Bread, 6, 0, false, false)),
    ("湖畔 夜间大雨", 0, NewWater(0, ContentSnapshot.Bread, 22, 3, false, false)),
    ("溪谷 白天晴", 1, NewWater(1, ContentSnapshot.Bread, 12, 0, false, false)),
    ("溪谷 清晨小雨", 1, NewWater(1, ContentSnapshot.Bread, 6, 2, false, false)),
    ("海岸 白天晴 退潮", 2, NewWater(2, ContentSnapshot.Bread, 12, 0, false, false)),
    ("海岸 白天晴 涨潮", 2, NewWater(2, ContentSnapshot.Bread, 12, 0, false, true))
};
foreach (var (name, site, water) in envRows)
{
    var opts = new SimOptions("Uniform", water, true, 0);
    var g = Simulate(content, site, ContentSnapshot.Bread, false, 20000, 7000 + Array.IndexOf(envRows, (name, site, water)) * 13, opts);
    double P(int id) => g.Trials > 0 ? g.EncounterCounts[id] / (double)g.Trials : 0;
    sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
        $"| {name} | {P(0):P2} | {P(1):P2} | {P(4):P2} | {P(10):P2} | {P(22):P2} | {P(25):P2} | {g.NetPerHour:F0} |"));
}
sb.AppendLine();

// King condition control.
sb.AppendLine("## 5. 鱼王条件与保底对照组（20,000 次/组，手动，线索饵）");
sb.AppendLine();
sb.AppendLine("| 场地/鱼王 | 条件 | 保底 | 王遭遇占比 | 王捕获占比 | 总上钩率 | 每小时净收益 |");
sb.AppendLine("|---|---|---|---:|---:|---:|---:|");
foreach (var (site, bait, kingId) in new[] { (0, ContentSnapshot.Nectar, 9), (1, ContentSnapshot.Worm, 19), (2, ContentSnapshot.Shrimp, 29) })
{
    var water = BossWater(site, bait);
    foreach (bool pityOn in new[] { false, true })
    {
        var opts = new SimOptions("Uniform", water, pityOn, 0);
        var g = Simulate(content, site, bait, false, 20000, 9000 + site * 17 + (pityOn ? 1 : 0), opts);
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"| {SiteName(site)} {kingId:00} | {(site == 0 ? "小雨、晨昏、花蜜团" : site == 1 ? "晨昏、蚯蚓" : "晨昏、涨潮、小虾")} | {(pityOn ? "开" : "关")} | {g.EncounterCounts[kingId] / (double)g.Trials:P3} | {g.CatchCounts[kingId] / (double)g.Trials:P3} | {g.CatchRate:P2} | {g.NetPerHour:F0} |"));
    }
}
sb.AppendLine();

// No pity control.
sb.AppendLine("## 6. 关闭全部保底对照组（手动，20,000 次/组）");
sb.AppendLine();
sb.AppendLine("| 场地 | 鱼饵 | 保底开净收益/时（主矩阵） | 保底关净收益/时 | 保底关上钩率 | 差异 |");
sb.AppendLine("|---|---|---:|---:|---:|---:|");
foreach (var site in Enumerable.Range(0, 3))
foreach (var bait in baitIds)
{
    var m = main.First(g => !g.Auto && g.Site == site && g.Bait == bait);
    if (m.Fit is not (Fit.Available or Fit.Partial)) continue;
    var opts = new SimOptions("Uniform", NeutralWater(site, bait), false, 0);
    var off = Simulate(content, site, bait, false, 20000, 11000 + site * 100 + Array.IndexOf(baitIds, bait), opts);
    sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
        $"| {SiteName(site)} | {BaitName(bait)} | {m.NetPerHour:F0} | {off.NetPerHour:F0} | {off.CatchRate:P2} | {off.NetPerHour - m.NetPerHour:+0;-0;0} |"));
}
sb.AppendLine();

// 1000 new players.
var players = SimulatePlayers(content, 1000);
sb.AppendLine("## 7. 1000 名新档玩家模拟");
sb.AppendLine();
sb.AppendLine("玩家从空钱包、青竹竿、免费面包屑开始；低/中/高熟练度使用主模拟的手动成功率偏移 −0.12/0/+0.06；收藏优先保留每个鱼种 3 条普通重复后再出售，出售优先立即出售未受保护重复鱼。首次购竿指攒够 200 渔币购买轻木竿；求 Lv.5/ Lv.10 的时间按当前已解锁场地推进，最长为 180 分钟，未达标记入未完成率。");
sb.AppendLine();
sb.AppendLine("| 熟练度 | 策略 | 人数 | 首次购竿中位(分) | Lv.5 中位(分) | Lv.10 中位(分) | 180 分到达 Lv.10 | 最终渔币中位 | 净收益/时中位 | 最长连续失败 |");
sb.AppendLine("|---|---|---:|---:|---:|---:|---:|---:|---:|---:|");
foreach (var group in players.GroupBy(p => (p.Skill, p.Strategy)).OrderBy(g => g.Key.Skill).ThenBy(g => g.Key.Strategy))
{
    var list = group.ToList();
    double Med(Func<PlayerResult, double> f, Func<PlayerResult, bool> where = null)
    {
        var vals = list.Where(where ?? (_ => true)).Select(f).OrderBy(x => x).ToArray();
        if (vals.Length == 0) return double.NaN;
        return vals[vals.Length / 2];
    }
    int reached = list.Count(p => p.CoastMinutes is not null);
    sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
        $"| {SkillName(group.Key.Skill)} | {(group.Key.Strategy == "sell" ? "出售优先" : "收藏优先")} | {list.Count} | {Med(p => p.FirstRodMinutes ?? double.NaN):F1} | {Med(p => p.CreekMinutes ?? double.NaN):F1} | {Med(p => p.CoastMinutes ?? double.NaN):F1} | {reached / (double)list.Count:P1} | {Med(p => p.Coins):F0} | {Med(p => p.NetPerHour):F0} | {list.Max(p => p.MaxFailStreak)} |"));
}
sb.AppendLine();
sb.AppendLine("> 说明：玩家模拟是首轮粗粒度模型，用于检查新手购竿与解锁节奏、负收益和连续失败暴露；不替代 0.7.1 真人试玩。");
sb.AppendLine();

var output = sb.ToString().Replace("\r\n", "\n");
var outPath = args.Length >= 2 && args[0] == "--out" ? args[1] : null;
if (outPath != null)
{
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
    File.WriteAllText(outPath, output, new UTF8Encoding(false));
}
Console.Write(output);
Console.WriteLine($"Simulation complete: {main.Count} main groups, {main.Sum(g => g.Trials)} main trials.");

static string SiteId(int site) => site switch { 0 => "lake", 1 => "creek", _ => "coast" };
static Waters NeutralWater(int site, string bait) => new(SiteId(site), bait, 0, false, false) { Hour = 12 };
static Waters NewWater(int site, string bait, int hour, int weather, bool dawnDusk, bool highTide) =>
    new(SiteId(site), bait, weather, dawnDusk, highTide) { Hour = hour };
static Waters BossWater(int site, string bait) => site switch
{
    0 => new Waters("lake", bait, 2, true, false) { Hour = 6 },
    1 => new Waters("creek", bait, 0, true, false) { Hour = 6 },
    _ => new Waters("coast", bait, 0, true, true) { Hour = 6 }
};
static string SiteName(int site) => site switch { 0 => "萝莉湖畔", 1 => "枫叶溪谷", _ => "晴空海岸" };
static string ModeName(bool auto) => auto ? "自动" : "手动";
static string BaitName(string id) => id switch
{
    ContentSnapshot.Bread => "面包屑", ContentSnapshot.Worm => "蚯蚓", ContentSnapshot.Nectar => "花蜜团",
    ContentSnapshot.Corn => "玉米", _ => "小虾"
};
static string SkillName(string skill) => skill switch { "low" => "低", "medium" => "中", _ => "高" };

static RodDef RodFor(int site, ContentSnapshot content) => content.Rods.First(r => r.Id == (site switch
{
    0 => ContentSnapshot.WoodRod, 1 => ContentSnapshot.FiberRod, _ => ContentSnapshot.CarbonRod
}));

static double AutoRate(FishDef fish, Scene scene, int grams)
{
    double[] success = { 95, 90, 80, 65, 45 };
    if (!fish.Builtin) return success[Math.Min(fish.Rank, 4)] / 100.0;
    return Math.Clamp(success[Math.Min(fish.Rank, 4)] - FishDifficulty.AutoPenalty(fish, scene, grams), 5, 95) / 100.0;
}
static double ManualRate(FishDef fish, int site, double skillOffset, double sizeFactor)
{
    double weightOffset = -0.03 * (sizeFactor - 1.0) / 0.10;
    return Math.Clamp(0.98 - 0.05 * (fish.Star - 1) - 0.015 * site + skillOffset + weightOffset, 0.35, 0.99);
}
static PityState AdvancePity(PityState pity, FishDef target, bool bossEligible)
{
    if (target.Rank == 5) return new PityState();
    int rare = target.Rank >= 2 ? 0 : Math.Min(1_000_000, pity.Rare + 1);
    int epic = target.Rank >= 3 ? 0 : Math.Min(1_000_000, pity.Epic + 1);
    int legendary = target.Rank >= 4 ? 0 : Math.Min(1_000_000, pity.Legendary + 1);
    int boss = bossEligible ? Math.Min(1_000_000, pity.Boss + 1) : pity.Boss;
    return new PityState(rare, epic, legendary, boss);
}
static double[] Normalized(ContentSnapshot content, Pool pool)
{
    var result = new double[30];
    if (!pool.CanStart) return result;
    var groups = pool.Matches.GroupBy(m => m.Fish.Rank).ToArray();
    double tierSum = groups.Sum(g => BuiltinRules.TierWeights[g.Key]);
    foreach (var group in groups)
    {
        double tierProb = BuiltinRules.TierWeights[group.Key] / tierSum;
        double fishSum = group.Sum(m => m.Fish.Weight);
        foreach (var match in group)
        {
            int index = int.Parse(match.Fish.SaveId);
            result[index] = tierProb * match.Fish.Weight / fishSum;
        }
    }
    return result;
}
static GroupResult Simulate(ContentSnapshot content, int site, string baitId, bool auto, int trials, int seed,
    SimOptions options)
{
    var bait = content.Baits.First(b => b.Id == baitId);
    var water = options.Water with { Bait = baitId };
    var pool = BaitResolver.Resolve(content, water, automatic: auto, landing: Landing.Any);
    var norm = Normalized(content, pool);
    var encounter = new int[30];
    var catches = new double[30];
    if (!pool.CanStart)
        return new GroupResult(site, auto, baitId, pool.Fit, norm, encounter, catches, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
    var rng = new Random(seed);
    var nets = new double[trials];
    var pity = new PityState();
    double sumNet = 0, sumTime = 0, sumGross = 0, sumCost = 0;
    long totalCatch = 0;
    var rod = RodFor(site, content);
    double baitCost = bait.Price / (double)bait.UsesPerPortion;
    double deviceCost = ContentSnapshot.AutoDeviceRepair / (double)ContentSnapshot.AutoDeviceMax;
    for (int i = 0; i < trials; i++)
    {
        Landing landing;
        if (options.FixedLanding != Landing.Any) landing = options.FixedLanding;
        else if (options.LandingMode == "Uniform") landing = (Landing)(rng.Next(3) + 1);
        else landing = Landing.Any;
        var trialPool = pool with { Landing = landing };
        Match pick = auto ? trialPool.Choose(rng, null, false) : trialPool.Choose(rng, options.Pity ? pity : null, true);
        var fish = pick.Fish;
        int idx = int.Parse(fish.SaveId);
        encounter[idx]++;
        if (!auto && options.Pity) pity = AdvancePity(pity, fish, water.BossAllowed);
        double wait = pick.Wait(rng);
        int grams = rng.Next(fish.Min, fish.Max + 1);
        double sizeFactor = FishDifficulty.SizeFactor(fish, grams);
        double fight = FishDifficulty.Energy(fish, grams) / 18.0;
        double seconds = wait + (auto ? 0 : fight);
        double probability = auto ? AutoRate(fish, Scene.From(content.SiteDefs[site]), grams) : ManualRate(fish, site, options.SkillOffset, sizeFactor);
        bool success = rng.NextDouble() < probability;
        double price = 0;
        if (success)
        {
            catches[idx]++;
            totalCatch++;
            bool shiny = rng.Next(200) == 0;
            price = Economy.Price(fish, grams, shiny, auto ? FishOrigin.Automatic : FishOrigin.Manual);
        }
        double rodCost = rod.RepairPrice / (double)rod.MaxDurability * fish.Wear;
        double cost = baitCost + rodCost + (auto ? deviceCost : 0);
        double net = price - cost;
        nets[i] = net;
        sumNet += net;
        sumTime += seconds;
        sumGross += price;
        sumCost += cost;
    }
    Array.Sort(nets);
    double p10 = nets[(int)(trials * .10)], p50 = nets[(int)(trials * .50)], p90 = nets[(int)(trials * .90)];
    double meanNet = sumNet / trials;
    double netHour = sumTime > 0 ? sumNet / sumTime * 3600.0 : 0;
    return new GroupResult(site, auto, baitId, pool.Fit, norm, encounter, catches,
        trials, totalCatch / (double)trials, meanNet, netHour, 1 - totalCatch / (double)trials,
        sumTime / trials, p10, p50, p90, sumGross / trials, sumCost / trials);
}
static PlayerResult PlayPlayer(ContentSnapshot content, int index)
{
    string[] skills = { "low", "medium", "high" };
    string skill = skills[index % 3];
    string strategy = ((index / 3) % 2) == 0 ? "collect" : "sell";
    double offset = skill switch { "low" => -.12, "medium" => 0, _ => .06 };
    var rng = new Random(200000 + index);
    double coins = 0, earned = 0, time = 0, xp = 0;
    bool wood = false, fiber = false, carbon = false;
    double? firstRod = null, creek = null, coast = null;
    int maxFail = 0, failStreak = 0;
    var seen = new HashSet<string>();
    var records = new Dictionary<string, int>();
    var kept = new Dictionary<string, int>();
    var pity = new PityState();
    for (int attempt = 0; attempt < 1200 && time < 180 * 60; attempt++)
    {
        int level = JournalRules.Level((long)Math.Round(xp));
        int site = level >= 10 ? 2 : level >= 5 ? 1 : 0;
        if (level >= 5 && creek == null) creek = time / 60;
        if (level >= 10 && coast == null) coast = time / 60;
        var water = NeutralWater(site, ContentSnapshot.Bread);
        var pool = BaitResolver.Resolve(content, water, false, Landing.Any);
        var landing = (Landing)(rng.Next(3) + 1);
        var trialPool = pool with { Landing = landing };
        Match pick = trialPool.Choose(rng, pity, true);
        var fish = pick.Fish;
        pity = AdvancePity(pity, fish, false);
        double wait = pick.Wait(rng);
        int grams = rng.Next(fish.Min, fish.Max + 1);
        double sizeFactor = FishDifficulty.SizeFactor(fish, grams);
        double fight = FishDifficulty.Energy(fish, grams) / 18.0;
        time += wait + fight;
        bool success = rng.NextDouble() < ManualRate(fish, site, offset, sizeFactor);
        if (!success)
        {
            failStreak++;
            if (failStreak > maxFail) maxFail = failStreak;
        }
        else
        {
            failStreak = 0;
            xp += fish.XpBase;
            bool shiny = rng.Next(200) == 0;
            double price = Economy.Price(fish, grams, shiny, FishOrigin.Manual);
            bool first = !seen.Contains(fish.SaveId);
            bool record = !records.TryGetValue(fish.SaveId, out var max) || grams > max;
            seen.Add(fish.SaveId);
            if (record) records[fish.SaveId] = grams;
            bool protectedFish = first || record || shiny || fish.Rank >= 3;
            bool sell = !protectedFish;
            if (sell && strategy == "collect")
            {
                kept.TryGetValue(fish.SaveId, out var count);
                if (count < 2) { kept[fish.SaveId] = count + 1; sell = false; }
            }
            if (sell)
            {
                coins += price;
                earned += price;
            }
            if (level >= 10 && coast == null) coast = time / 60;
        }
        double rodWearCost;
        if (site == 2) rodWearCost = (carbon ? 150.0 / 240 : fiber ? 60.0 / 160 : wood ? 20.0 / 100 : 0) * fish.Wear;
        else if (site == 1) rodWearCost = (fiber ? 60.0 / 160 : wood ? 20.0 / 100 : 0) * fish.Wear;
        else rodWearCost = (wood ? 20.0 / 100 : 0) * fish.Wear;
        coins -= rodWearCost;
        if (!wood && coins >= 200) { coins -= 200; wood = true; firstRod = time / 60; }
        if (JournalRules.Level((long)Math.Round(xp)) >= 5 && !fiber && coins >= 800) { coins -= 800; fiber = true; }
        if (JournalRules.Level((long)Math.Round(xp)) >= 10 && !carbon && coins >= 2500) { coins -= 2500; carbon = true; }
    }
    if (JournalRules.Level((long)Math.Round(xp)) >= 5 && creek == null) creek = time / 60;
    if (JournalRules.Level((long)Math.Round(xp)) >= 10 && coast == null) coast = time / 60;
    return new PlayerResult(skill, strategy, firstRod, creek, coast, coins, time > 0 ? coins / (time / 3600.0) : 0, maxFail);
}
static List<PlayerResult> SimulatePlayers(ContentSnapshot content, int count)
{
    var list = new List<PlayerResult>();
    for (int i = 0; i < count; i++) list.Add(PlayPlayer(content, i));
    return list;
}

record SimOptions(string LandingMode, Waters Water, bool Pity, double SkillOffset, Landing FixedLanding = Landing.Any);
record GroupResult(int Site, bool Auto, string Bait, Fit Fit, double[] NormProb, int[] EncounterCounts, double[] CatchCounts,
    int Trials, double CatchRate, double MeanNet, double NetPerHour, double FailRate, double AvgSeconds,
    double P10, double P50, double P90, double Gross, double Cost);
record PlayerResult(string Skill, string Strategy, double? FirstRodMinutes, double? CreekMinutes, double? CoastMinutes,
    double Coins, double NetPerHour, int MaxFailStreak);
