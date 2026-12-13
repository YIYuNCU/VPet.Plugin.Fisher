using System;
using System.Collections.Generic;

namespace VPet.Plugin.Fisher;

internal record Species(int Index, string Name, int Min, int Max)
{
    public string Id => Index.ToString("D2", System.Globalization.CultureInfo.InvariantCulture);
    public int Site => Index switch { < 10 => 0, < 20 => 1, _ => 2 };
    public int Rank => (Index % 10) switch { < 3 => 0, < 5 => 1, < 7 => 2, 7 => 3, 8 => 4, _ => 5 };
    public int Energy => Rank switch { 0 => 50, 1 => 80, 2 => 120, 3 => 180, 4 => 260, _ => 400 };
    public double Reaction => Rank switch { 0 => 2.5, 1 => 2, 2 => 1.6, 3 => 1.3, 4 => 1, _ => .8 };

    // Stable IDs are shared by journal.json and Art/Fish. Never renumber existing species.
    public static readonly Species[] All =
    [
        // 萝莉湖畔
        new(0, "白条鱼", 100, 500),
        new(1, "鲫鱼", 200, 1500),
        new(2, "草鱼", 1000, 6000),
        new(3, "鲤鱼", 1000, 8000),
        new(4, "泥鳅", 50, 300),
        new(5, "鳜鱼", 500, 4000),
        new(6, "锦鲤", 1000, 10000),
        new(7, "樱花金鱼", 200, 1000),
        new(8, "月白锦鲤", 3000, 15000),
        new(9, "春樱湖主", 15000, 40000),
        // 枫叶溪谷
        new(10, "溪哥", 50, 400),
        new(11, "马口鱼", 60, 600),
        new(12, "麦穗鱼", 10, 80),
        new(13, "香鱼", 80, 500),
        new(14, "花鳅", 30, 160),
        new(15, "虹鳟", 500, 6000),
        new(16, "山女鱼", 200, 2500),
        new(17, "红叶鳟", 900, 7000),
        new(18, "琥珀溪灵", 1200, 9600),
        new(19, "枫焰龙鳟", 8000, 26000),
        // 晴空海岸
        new(20, "沙丁鱼", 60, 350),
        new(21, "竹荚鱼", 120, 900),
        new(22, "鲻鱼", 300, 3000),
        new(23, "河豚", 200, 1600),
        new(24, "小丑鱼", 20, 120),
        new(25, "鲷鱼", 500, 6500),
        new(26, "金枪鱼", 5000, 90000),
        new(27, "翻车鱼", 50000, 600000),
        new(28, "虹光飞鱼", 200, 1700),
        new(29, "苍蓝剑皇", 30000, 120000),
    ];
}

internal readonly record struct Waters(int Site, string Bait, int Weather, bool DawnOrDusk, bool HighTide, long Slot = 0)
{
    public static Waters At(int site, string bait, DateTime local)
    {
        int slot = (int)(local.Ticks / TimeSpan.FromMinutes(30).Ticks);
        int roll = new Random(slot * 3 + site).Next(100);
        int weather = roll switch { <35 => 0, <60 => 1, <80 => 2, <90 => 3, <97 => 4, _ => 5 };
        return new(site,bait,weather,local.Hour is >=5 and <8 or >=17 and <20, local.Minute < 30, slot);
    }

    public bool BossAllowed => DawnOrDusk && (Site switch
    {
        0 => Weather == 2 && Bait == ContentSnapshot.Nectar,
        1 => Bait == ContentSnapshot.Worm,
        _ => HighTide
    });

}

internal sealed class Journal
{
    public int Version { get; init; } = 1;
    public List<FishInstance> Catches { get; init; } = new();
}
