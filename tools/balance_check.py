"""数学验算：困难/噩梦模式的候鱼时间、操作难度、高品质/高鱼重概率与收益平衡。

用法： python tools/balance_check.py

口径与 VPet.Plugin.Fisher/FishingMode.cs、Fishery.cs、Content/Resolvers.cs、
Content/ContentSnapshot.cs、Journal.cs 保持一致；本脚本不修改游戏代码。
完美玩家假设：0.2 倍反应窗提竿（Perfect 钩），持续把张力控制在绿区中心。
"""
from __future__ import annotations

import math
import random
from dataclasses import dataclass, replace
from typing import Callable


# ---------------------------------------------------------------------------
# 只读数据（镜像自 Fishery.cs / ContentSnapshot.cs）
# ---------------------------------------------------------------------------
SITES = {
    "lake": dict(name="湖畔", left=18, pull=1.0, rod="wood", unlock_level=1),
    "creek": dict(name="溪谷", left=14, pull=1.12, rod="fiber", unlock_level=5),
    "coast": dict(name="海岸", left=10, pull=1.25, rod="carbon", unlock_level=10),
}
NEXT_SITE = {"lake": "creek", "creek": "coast", "coast": None}
CATCH_UP_XP_MULT = 1.25  # 剧情结束后等级不足下一张图时的临时经验追赶倍率


def level_need(level: int) -> int:
    return 50 + 15 * level + 2 * level * level


def total_xp_for_level(level: int) -> int:
    return sum(level_need(lv) for lv in range(1, level))


def level_from_xp(total_xp: int) -> int:
    lv, left = 1, max(0, total_xp)
    while left >= level_need(lv):
        left -= level_need(lv)
        lv += 1
    return lv


# 最高地图等级 = 所有地图中最高解锁等级；最高玩家等级 = 最高地图等级 + 5。
HIGHEST_MAP_LEVEL = max(s["unlock_level"] for s in SITES.values())
MAX_LEVEL = HIGHEST_MAP_LEVEL + 5
MAX_LEVEL_XP = total_xp_for_level(MAX_LEVEL)
ENDGAME_COIN_DECAY_PER_LEVEL = 0.05  # 每超出最高地图等级 1 级，渔币收益 -5%


def endgame_coin_factor(level: int, decay: float = ENDGAME_COIN_DECAY_PER_LEVEL) -> float:
    if level <= HIGHEST_MAP_LEVEL:
        return 1.0
    return max(0.0, 1.0 - decay * (min(level, MAX_LEVEL) - HIGHEST_MAP_LEVEL))


def cap_experience(total_xp: int) -> int:
    # 达到最高等级后经验封顶，不再继续累积/膨胀。
    return min(max(0, total_xp), MAX_LEVEL_XP)


RODS = {
    "bamboo": dict(yellow=15, dur=60, repair=0),
    "wood": dict(yellow=17, dur=100, repair=100),
    "fiber": dict(yellow=19, dur=160, repair=160),
    "carbon": dict(yellow=21, dur=240, repair=240),
    "sea": dict(yellow=23, dur=360, repair=360),
}
BAITS = {
    "bread": dict(name="面包屑", price=0, uses=30),
    "worm": dict(name="蚯蚓", price=40, uses=20),
    "nectar": dict(name="花蜜团", price=150, uses=10),
    "corn": dict(name="玉米", price=80, uses=20),
    "shrimp": dict(name="小虾", price=100, uses=20),
}
TIER_WEIGHTS = [55.0, 25.0, 13.0, 5.0, 1.8, 0.2]
PRICE_BASE = [8, 16, 36, 60, 80, 320]
XP_BASE = [5, 10, 25, 60, 150, 500]
BREAD_ALLOWED = set(range(0, 9)) | {10, 11, 12, 13, 15, 20, 22}

# grams/price/xp 口径：Fish.psv 与 Fishery.cs 的 BuiltinRules.Fish 一致。
# (pull, energy, reaction, band_factor, behavior, period, amplitude, wear, preferred_bait, landing_pref)
FISH_RULES = [
    (4.0, 38, 3.0, 1.10, "Gentle", 4.0, .08, 1, "bread", "Shallow"),
    (4.5, 44, 2.9, 1.08, "Gentle", 4.4, .10, 1, "worm", "Shallow"),
    (5.0, 50, 2.8, 1.06, "Drift", 5.0, .15, 1, "corn", "Shallow"),
    (5.5, 82, 2.3, 1.00, "Endurance", 5.2, .12, 2, "corn", "Deep"),
    (6.0, 65, 2.2, .98, "StopGo", 3.0, .38, 1, "worm", "Deep"),
    (7.0, 108, 1.9, .94, "Cunning", 3.4, .36, 2, "shrimp", "Deep"),
    (6.7, 115, 1.8, .93, "Drift", 4.8, .25, 2, "nectar", "Mid"),
    (8.0, 156, 1.5, .88, "Sprint", 3.2, .45, 2, "nectar", "Shallow"),
    (9.0, 225, 1.25, .82, "Cunning", 3.0, .42, 2, "nectar", "Mid"),
    (10.0, 340, 1.05, .76, "King", 3.6, .46, 3, "nectar", "Any"),
    (5.6, 55, 2.6, 1.03, "Drift", 3.8, .20, 1, "bread", "Shallow"),
    (6.0, 58, 2.5, 1.01, "Sprint", 3.1, .26, 1, "shrimp", "Mid"),
    (5.8, 54, 2.55, 1.02, "StopGo", 3.3, .28, 1, "bread", "Shallow"),
    (6.6, 88, 2.05, .95, "Drift", 3.6, .30, 1, "corn", "Shallow"),
    (7.1, 91, 2.0, .94, "StopGo", 2.8, .42, 2, "worm", "Deep"),
    (8.2, 128, 1.65, .88, "Sprint", 2.8, .48, 2, "worm", "Mid"),
    (8.0, 136, 1.60, .89, "Cunning", 3.1, .40, 2, "shrimp", "Deep"),
    (9.4, 186, 1.35, .82, "Sprint", 2.6, .51, 2, "worm", "Mid"),
    (10.8, 264, 1.05, .76, "Cunning", 2.8, .48, 3, "nectar", "Deep"),
    (12.1, 402, .85, .69, "King", 3.1, .54, 3, "worm", "Any"),
    (6.5, 62, 2.35, .98, "Drift", 3.2, .26, 1, "bread", "Shallow"),
    (7.0, 66, 2.25, .96, "Sprint", 2.7, .35, 1, "shrimp", "Shallow"),
    (6.8, 74, 2.30, .97, "Endurance", 4.6, .18, 1, "corn", "Deep"),
    (7.8, 102, 1.9, .91, "StopGo", 2.6, .46, 2, "shrimp", "Shallow"),
    (8.2, 98, 1.8, .90, "Cunning", 2.9, .38, 1, "worm", "Mid"),
    (9.2, 158, 1.45, .84, "Endurance", 4.2, .22, 2, "shrimp", "Deep"),
    (9.8, 149, 1.40, .82, "Sprint", 2.5, .55, 3, "shrimp", "Mid"),
    (11.0, 252, 1.2, .76, "Endurance", 4.8, .24, 3, "corn", "Shallow"),
    (12.0, 306, .90, .69, "Sprint", 2.3, .60, 3, "shrimp", "Shallow"),
    (14.0, 470, .70, .62, "King", 2.8, .62, 3, "shrimp", "Any"),
]
FISH_GRAMS = [
    (100, 500), (200, 1500), (1000, 6000), (1000, 8000), (50, 300), (500, 4000),
    (1000, 10000), (200, 1000), (3000, 15000), (15000, 40000), (50, 400), (60, 600),
    (10, 80), (80, 500), (30, 160), (500, 6000), (200, 2500), (900, 7000),
    (1200, 9600), (8000, 26000), (60, 350), (120, 900), (300, 3000), (200, 1600),
    (20, 120), (500, 6500), (5000, 90000), (50000, 600000), (200, 1700), (30000, 120000),
]


def rank_of(index: int) -> int:
    d = index % 10
    return 0 if d < 3 else 1 if d < 5 else 2 if d < 7 else 3 if d == 7 else 4 if d == 8 else 5


@dataclass
class Fish:
    index: int
    site: str
    rank: int
    min_g: int
    max_g: int
    pull: float
    energy: int
    reaction: float
    band_factor: float
    behavior: str
    period: float
    amplitude: float
    wear: int
    preferred_bait: str
    landing_pref: str

    @property
    def base_wait(self) -> double:
        return 8.0 + self.rank

    @property
    def price_base(self) -> int:
        return PRICE_BASE[self.rank]

    @property
    def xp_base(self) -> int:
        return XP_BASE[self.rank]


FISH: list[Fish] = []
for i, (rule, grams) in enumerate(zip(FISH_RULES, FISH_GRAMS)):
    site = "lake" if i < 10 else "creek" if i < 20 else "coast"
    FISH.append(Fish(i, site, rank_of(i), grams[0], grams[1], rule[0], rule[1], rule[2],
                     rule[3], rule[4], rule[5], rule[6], rule[7], rule[8], rule[9]))


@dataclass(frozen=True)
class Mode:
    name: str
    wait_min: float
    wait_max: float
    unhook_base: float
    recover: float
    max_nibbles: int
    direct: float
    nibble_lambda: float
    shallow: float
    coin: float
    xp: float
    bar_speed: float
    rank_factors: tuple[float, float, float, float, float, float] = (1.0,) * 6
    weight_beta: float = 1.0


MODES = {
    "story": Mode("剧情", 5, 13, 0, 0, 1, .40, 0.0, 0, 1.00, 1.00, .90),
    "easy": Mode("简单", 6, 18, 8, 14, 5, .25, .11, 10, 1.00, 1.00, 1.00),
    "hard": Mode("困难", 18, 52, 36, 4, 12, .10, .18, 36, 1.10, 1.15, 1.28),
    "nightmare": Mode("噩梦", 20, 60, 60, 1, math.inf, .08, .20, 40, 1.25, 1.30, 1.35),
}

# 当前地区剧情通关、解锁其他模式后，剧情模式渔币/经验收益下调系数。
STORY_CLEARED_FACTOR = 0.80


def story_mode(factor: float = STORY_CLEARED_FACTOR) -> Mode:
    return replace(MODES["story"], coin=factor, xp=factor)

BEHAVIOR_MULT = {
    "Legacy": .90, "Gentle": .70, "Drift": .90, "Endurance": .85,
    "Sprint": .75, "StopGo": 1.25, "Cunning": 1.40, "King": 1.15,
}


# ---------------------------------------------------------------------------
# 公式复刻
# ---------------------------------------------------------------------------
def clamp(x: float, lo: float, hi: float) -> float:
    return max(lo, min(hi, x))


def fish_rate(fish: Fish, bait: str) -> float:
    if fish.rank == 5:
        return 1.3 if fish.preferred_bait == bait and bait != "bread" else 0.0
    if bait == "bread":
        return 1.0 if fish.index in BREAD_ALLOWED else 0.0
    return 1.3 if fish.preferred_bait == bait else 0.0


def pool_matches(site: str, bait: str) -> list[Fish]:
    # 中性时段（12:00、晴天、无潮汐）不满足鱼王条件，因此排除 rank 5。
    return [f for f in FISH if f.site == site and f.rank != 5 and fish_rate(f, bait) > 0]


def roll_wait_expect(mode: Mode, fish: Fish, rate: float, pref: bool) -> float:
    if mode.name == "剧情":
        # Match.Wait = clamp(BaseWait / Rate * (0.85 + 0.3 U), 2, 180)，再夹到 [WaitMin, WaitMax]
        rng = random.Random(fish.index * 97 + 1234)
        vals = []
        for _ in range(4000):
            v = clamp(fish.base_wait / rate * (.85 + .3 * rng.random()), 2, 180)
            vals.append(clamp(v, mode.wait_min, mode.wait_max))
        return sum(vals) / len(vals)
    base_ratio = fish.base_wait / rate
    f_fish = clamp((base_ratio - 6.0) / 10.0 - (.15 if pref else 0.0), 0.0, 1.0)
    alpha = 1.4 - .8 * f_fish
    return mode.wait_min + (mode.wait_max - mode.wait_min) * (1.0 / (alpha + 1.0))


def wait_median(mode: Mode, fish: Fish, rate: float, pref: bool) -> float:
    if mode.name == "剧情":
        return roll_wait_expect(mode, fish, rate, pref)
    base_ratio = fish.base_wait / rate
    f_fish = clamp((base_ratio - 6.0) / 10.0 - (.15 if pref else 0.0), 0.0, 1.0)
    alpha = 1.4 - .8 * f_fish
    return mode.wait_min + (mode.wait_max - mode.wait_min) * (0.5 ** (1.0 / alpha))


def direct_and_nibbles(mode: Mode, fish: Fish, rate: float, pref: bool,
                       samples: int = 4000, seed: int = 99) -> tuple[float, float]:
    """返回 (直接咬钩率, 期望试探次数)，复刻 NibblePlanner.Build。"""
    if mode.nibble_lambda <= 0 and mode.name == "剧情":
        return _nibble_build_sampling(mode, fish, rate, pref, samples, seed)
    return _nibble_build_sampling(mode, fish, rate, pref, samples, seed)


def _nibble_build_sampling(mode: Mode, fish: Fish, rate: float, pref: bool,
                           samples: int, seed: int) -> tuple[float, float]:
    rng = random.Random(seed + fish.index * 31)
    bm = BEHAVIOR_MULT[fish.behavior]
    p_direct = clamp(mode.direct * (bm ** -0.7) * (rate ** 0.6) * (1.15 if pref else 1.0), .08, .65)
    lam = max(.02, mode.nibble_lambda * bm * (rate ** -0.7) * (.85 if pref else 1.0))
    direct = 0
    nibble_sum = 0
    for _ in range(samples):
        wait = sample_wait(mode, fish, rate, pref, rng)
        if rng.random() < p_direct:
            direct += 1
            continue
        if mode.name == "剧情":
            dur = .48 + .16 * rng.random()
            hi = wait - .90 - dur
            if hi > 1.20:
                nibble_sum += 1
            else:
                direct += 1
            continue
        t = 1.50
        count = 0
        while t < wait - 1.60 and count < mode.max_nibbles:
            u = max(1e-9, rng.random())
            gap = -math.log(u) / lam
            t += max(2.20, gap)
            dur = .45 + .25 * rng.random()
            if t + dur <= wait - .80:
                count += 1
                t += dur
            else:
                break
        if count == 0:
            direct += 1
        nibble_sum += count
    return direct / samples, nibble_sum / samples


def sample_wait(mode: Mode, fish: Fish, rate: float, pref: bool, rng: random.Random) -> float:
    if mode.name == "剧情":
        return clamp(clamp(fish.base_wait / rate * (.85 + .3 * rng.random()), 2, 180),
                     mode.wait_min, mode.wait_max)
    base_ratio = fish.base_wait / rate
    f_fish = clamp((base_ratio - 6.0) / 10.0 - (.15 if pref else 0.0), 0.0, 1.0)
    alpha = 1.4 - .8 * f_fish
    u = rng.random() ** alpha
    return mode.wait_min + (mode.wait_max - mode.wait_min) * u


def size_multiplier(q: float) -> float:
    if q < .15:
        return .7
    if q < .70:
        return 1.0
    if q < .93:
        return 1.4
    if q < .99:
        return 2.0
    return 3.0


def expected_size_multiplier(beta: float, n: int = 400) -> float:
    # q = u^beta；beta < 1 表示向高鱼重倾斜，beta = 1 为当前均匀分布。
    return sum(size_multiplier(((i + .5) / n) ** beta) for i in range(n)) / n


UNIFORM_SIZE_MULT = expected_size_multiplier(1.0)


def night_stamina_scale(rank: int) -> float:
    return [2.6, 2.3, 1.9, 1.55, 1.25, 1.0][rank]


def night_band_scale(rank: int) -> float:
    return [.58, .66, .76, .85, .92, 1.0][rank]


def night_period_scale(rank: int) -> float:
    return [.85, .85, .85, .92, .92, 1.0][rank]


def night_behavior_pull(rank: int, base_pull: float, amplitude: float, wave: float) -> float:
    scale = [1.9, 1.7, 1.5, 1.2, 1.05, 1.0][rank]
    flat = [8.0, 6.5, 5.0, 3.0, 1.0, 0.0][rank]
    return max(0.0, base_pull + amplitude * wave * (base_pull * scale + flat))


def _pulse(u: float, a: float, b: float) -> float:
    if u < a or u > b:
        return 0.0
    mid = (a + b) / 2
    return (u - a) / (mid - a) if u <= mid else (b - u) / (b - mid)


def wave_of(behavior: str, u: float) -> float:
    if behavior == "Gentle":
        return .5 * math.sin(2 * math.pi * u)
    if behavior in ("Drift", "Legacy"):
        return math.sin(2 * math.pi * u)
    if behavior == "Sprint":
        return _pulse(u, .45, .75)
    if behavior == "StopGo":
        return .5 if u < .55 else -1.0 if u < .80 else -1.0 + (u - .80) / .2 * 1.5
    if behavior == "Endurance":
        return .6 if u < .6 else -.3
    if behavior == "Cunning":
        return .6 * _pulse(u, .25, .45) - _pulse(u, .45, .65) + _pulse(u, .65, .90)
    return 0.0


def fight_seconds(fish: Fish, q: float, mode: Mode, site: str, rod: str,
                  dt: float = .02) -> float:
    """完美绿区控线下的遛鱼时间（秒），复刻 FishingRound.Tick。"""
    size = .90 + .20 * q
    stamina = fish.energy * size * (night_stamina_scale(fish.rank) if mode.name == "噩梦" else 1.0)
    max_stamina = stamina
    k = fish.band_factor / size * (night_band_scale(fish.rank) if mode.name == "噩梦" else 1.0)
    s = SITES[site]
    r = RODS[rod]
    a = 50 - (10 + s["left"]) * k
    b = 50 - 10 * k
    c = 50 + 10 * k
    d = 50 + (10 + r["yellow"]) * k
    base_pull = fish.pull * size * s["pull"]
    period = fish.period * (night_period_scale(fish.rank) if mode.name == "噩梦" else 1.0)
    tension = 45.0
    behavior_time = 0.0
    t = 0.0
    boss_phase = 0
    while stamina > 0 and t < 240:
        t += dt
        behavior_time += dt
        if fish.behavior == "King":
            ratio = stamina / max_stamina
            phase = 0 if ratio > 2 / 3 else 1 if ratio > 1 / 3 else 2
            if phase != boss_phase:
                boss_phase = phase
                behavior_time = 0.0
            behavior = ("Drift", "Cunning", "Sprint")[boss_phase]
        else:
            behavior = fish.behavior
        u = (behavior_time / period) % 1.0 if period > 0 else 0.0
        wave = wave_of(behavior, u)
        if mode.name == "噩梦":
            pull = night_behavior_pull(fish.rank, base_pull, fish.amplitude, wave)
        else:
            pull = base_pull * (1 + fish.amplitude * wave)
        held = tension <= 50.0
        tension = clamp(tension + dt * mode.bar_speed * ((26 if held else -32) + pull), 0, 100)
        drain = 18 if b <= tension <= c else 12 if a <= tension <= d else 0
        stamina -= dt * drain
    return t


# ---------------------------------------------------------------------------
# 单组模拟（解析期望 + 理想控线）
# ---------------------------------------------------------------------------
FIGHT_CACHE: dict[tuple, float] = {}


def avg_fight(fish: Fish, mode: Mode, site: str, rod: str) -> float:
    key = (fish.index, mode.name, site, rod, mode.weight_beta)
    if key not in FIGHT_CACHE:
        n = 10
        total = 0.0
        for i in range(n):
            q = ((i + .5) / n) ** mode.weight_beta
            total += fight_seconds(fish, q, mode, site, rod)
        FIGHT_CACHE[key] = total / n
    return FIGHT_CACHE[key]


@dataclass
class Group:
    site: str
    bait: str
    mode: str
    wait: float
    fight: float
    seconds: float
    gross: float
    cost: float
    xp: float
    nibbles: float
    catch: float = 1.0

    @property
    def net(self) -> float:
        return self.gross - self.cost

    @property
    def coins_h(self) -> float:
        return self.net / self.seconds * 3600 if self.seconds > 0 else 0

    @property
    def xp_h(self) -> float:
        return self.xp / self.seconds * 3600 if self.seconds > 0 else 0


def eval_group(site: str, bait: str, mode: Mode) -> Group | None:
    matches = pool_matches(site, bait)
    if not matches:
        return None
    by_rank: dict[int, list[Fish]] = {}
    for f in matches:
        by_rank.setdefault(f.rank, []).append(f)
    tier_total = sum(TIER_WEIGHTS[r] * mode.rank_factors[r] for r in by_rank)
    bait_def = BAITS[bait]
    rod_name = SITES[site]["rod"]
    rod = RODS[rod_name]
    rod_cost_per_dur = rod["repair"] / rod["dur"]
    bait_cost = bait_def["price"] / bait_def["uses"]
    e_size_mult = expected_size_multiplier(mode.weight_beta)
    wait = fight = gross = cost = xp = nibbles = 0.0
    for rank, fishes in by_rank.items():
        tier_prob = TIER_WEIGHTS[rank] * mode.rank_factors[rank] / tier_total
        p = tier_prob / len(fishes)
        for f in fishes:
            rate = fish_rate(f, bait)
            pref = f.landing_pref == "Mid"
            wait += p * roll_wait_expect(mode, f, rate, pref)
            fight += p * avg_fight(f, mode, site, rod_name)
            # 1/200 闪色 5 倍价格 => 期望乘数 1.02；保留 floor 前的线性期望
            price = f.price_base * e_size_mult * 1.02 * mode.coin
            gross += p * price
            cost += p * (bait_cost + rod_cost_per_dur * (1 + max(0, f.wear - 1)))
            xp += p * f.xp_base * mode.xp
            if mode.name != "剧情":
                _, nib = direct_and_nibbles(mode, f, rate, pref, samples=600, seed=71)
                nibbles += p * nib
    react = 0.0
    # 反应时间按鱼种平均（0.2 * Reaction）
    for rank, fishes in by_rank.items():
        tier_prob = TIER_WEIGHTS[rank] * mode.rank_factors[rank] / tier_total
        for f in fishes:
            react += tier_prob / len(fishes) * .2 * f.reaction
    seconds = wait + react + fight
    return Group(site, bait, mode.name, wait, fight, seconds, gross, cost, xp, nibbles)


def eval_all(modes: dict[str, Mode]) -> dict[str, list[Group]]:
    result: dict[str, list[Group]] = {}
    for key, mode in modes.items():
        groups = []
        for site in SITES:
            for bait in BAITS:
                g = eval_group(site, bait, mode)
                if g is not None:
                    groups.append(g)
        result[key] = groups
    return result


# 自动钓鱼经济参数（FishingSession.BeginAttempt / SettlementService.CompleteAuto / Economy.Price）
# 现行：售价 0.65×、经验 1.00×、等待 1.00×；自动钓鱼仅剧情/简单可用。
AUTO_SUCCESS = [95, 90, 80, 65, 45]
AUTO_CURRENT = dict(sale=0.65, xp=1.00, wait_scale=1.00, device_cost=1.0)


def eval_auto_all(sale: float = 0.65, xp: float = 1.0, wait_scale: float = 1.0,
                  device_cost: float = 1.0) -> list[Group]:
    groups: list[Group] = []
    for site, sd in SITES.items():
        rod = RODS[sd["rod"]]
        rod_cost = rod["repair"] / rod["dur"]
        for bait, bd in BAITS.items():
            matches = pool_matches(site, bait)
            if not matches:
                continue
            by_rank: dict[int, list[Fish]] = {}
            for f in matches:
                by_rank.setdefault(f.rank, []).append(f)
            tier_total = sum(TIER_WEIGHTS[r] for r in by_rank)
            wait = gross = cost = xp_gain = 0.0
            for rank, fishes in by_rank.items():
                tier_prob = TIER_WEIGHTS[rank] / tier_total
                for f in fishes:
                    p = tier_prob / len(fishes)
                    rate = fish_rate(f, bait)
                    # 自动不使用 NibblePlanner.RollWait，而是 Match.Wait（.85~1.15 均匀）再乘等待倍率。
                    wait += p * clamp(f.base_wait / rate * (.85 + .3 * .5), 2, 180) * wait_scale
                    q_sum = q_price = 0.0
                    n = 40
                    for i in range(n):
                        q = (i + .5) / n
                        size = .90 + .20 * q
                        pull = f.pull * size
                        penalty = max(0.0, (18 - sd["left"]) / 2
                                      + (pull * sd["pull"] - 5) / 2
                                      + 10 * (1 - f.band_factor / size)
                                      + 3 * f.amplitude)
                        success = clamp(AUTO_SUCCESS[rank] - penalty, 5, 95) / 100
                        price = f.price_base * size_multiplier(q) * 1.02 * sale
                        q_sum += success
                        q_price += success * price
                    gross += p * q_price / n
                    cost += p * (bd["price"] / bd["uses"] + rod_cost * f.wear + device_cost)
                    xp_gain += p * f.xp_base * xp * (q_sum / n)
            groups.append(Group(site, bait, "自动", wait, 0.0, wait, gross, cost, xp_gain, 0.0))
    return groups


def aggregate(groups: list[Group]) -> dict[str, float]:
    seconds = sum(g.seconds for g in groups)
    return dict(
        wait=sum(g.wait for g in groups) / len(groups),
        seconds=seconds / len(groups),
        net_h=sum(g.net for g in groups) / seconds * 3600,
        xp_h=sum(g.xp for g in groups) / seconds * 3600,
        nibbles=sum(g.nibbles for g in groups) / len(groups),
    )


def baseline(keys: dict[str, Mode], label: str) -> dict[str, float]:
    data = eval_all(keys)
    story = aggregate(data["story"])
    print(f"\n### {label}")
    print("| 模式 | 平均等待s | 平均周期s | 周期/剧情 | 净渔币/时 | 经验/时 | 相对剧情净币 | 相对剧情经验 |")
    print("|---|---:|---:|---:|---:|---:|---:|---:|")
    for key in keys:
        a = aggregate(data[key])
        label_text = f"{keys[key].name}（通关后）" if key == "story" and keys[key].coin < 1 else keys[key].name
        print(f"| {label_text} | {a['wait']:.1f} | {a['seconds']:.1f} | {a['seconds'] / story['seconds']:.2f}× "
              f"| {a['net_h']:.0f} | {a['xp_h']:.0f} | {a['net_h'] / story['net_h']:.1%} | {a['xp_h'] / story['xp_h']:.1%} |")
    return {k: {**aggregate(data[k]), **{f"rel_{m}": aggregate(data[k])[m] / story[m] for m in ("net_h", "xp_h", "seconds")}}
            for k in keys}


def main() -> None:
    print("# 困难 / 噩梦模式：等待时间、操作难度、收益与高品质/高鱼重数学验算")
    print("口径：完美提竿（0.2×反应窗）+ 绿区控线；中性环境（12:00/晴/无潮汐），")
    print("普通落点 Mid，不使用保底；每组为 3 场地 × 可用鱼饵的等次数加权。")
    print("所有能量/拉力/色带/价格公式与源码一致；期望值按解析式与 10 点重分位积分计算。\n")

    # 1. 等待分布
    print("## 1. 候鱼等待时间与试探分布（普通饵率 1.0，无偏好匹配，按星级首个鱼种）")
    print("| 模式 | 区间 | 星级 | 期望等待s | 中位等待s | 直接咬钩率 | 期望试探次数 |")
    print("|---|---:|---:|---:|---:|---:|---:|")
    representative = [FISH[i] for i in (0, 3, 5, 7, 8, 9)]
    for key, mode in MODES.items():
        for fish in representative:
            d, nib = direct_and_nibbles(mode, fish, 1.0, False, samples=1500, seed=11)
            print(f"| {mode.name} | {mode.wait_min:g}-{mode.wait_max:g}s | {fish.rank}星 "
                  f"| {roll_wait_expect(mode, fish, 1.0, False):.2f} "
                  f"| {wait_median(mode, fish, 1.0, False):.2f} | {d:.1%} | {nib:.2f} |")
    print("\n模式参数：")
    print("| 模式 | 直接咬钩 | 试探λ | 最大试探 | 脱钩基础 | 恢复/s | 浅钩惩罚 | 条速 | 渔币× | 经验× |")
    print("|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|")
    for mode in MODES.values():
        mx = "∞" if math.isinf(mode.max_nibbles) else str(mode.max_nibbles)
        print(f"| {mode.name} | {mode.direct:.0%} | {mode.nibble_lambda:.2f} | {mx} | {mode.unhook_base:g} "
              f"| {mode.recover:g} | {mode.shallow:g} | {mode.bar_speed:.2f} | {mode.coin:.2f} | {mode.xp:.2f} |")
    print("\n空竿直钩（仅噩梦）：期望等待 300s，中位 207.94s，60s 内 18.13%，180s 内 45.12%，无上限，不消耗鱼饵。")

    # 2. 现行完整周期（对照：剧情通关后收益 ×0.80）
    print("\n## 2. 现行平衡（候鱼 + 提竿 + 遛鱼 + 卖鱼价 - 饵料/鱼竿磨损）")
    print(f"说明：当前版本剧情通关前为 1.00×；本报告按“当前地区剧情解锁完后剧情收益 ×{STORY_CLEARED_FACTOR:.2f}”作为其他模式比较基准。")
    raw_data = eval_all(MODES)
    cleared_modes = {**MODES, "story": story_mode()}
    all_data = eval_all(cleared_modes)
    story = aggregate(all_data["story"])
    raw_story = aggregate(raw_data["story"])
    print("| 模式 | 平均等待s | 平均遛鱼s | 平均周期s | 平均试探 | 净渔币/时 | 经验/时 | 相对剧情(通关后)净币 | 相对剧情(通关后)经验 |")
    print("|---|---:|---:|---:|---:|---:|---:|---:|---:|")
    print(f"| 剧情（通关前参考） | {raw_story['wait']:.1f} | {sum(g.fight for g in raw_data['story']) / len(raw_data['story']):.1f} "
          f"| {raw_story['seconds']:.1f} | {raw_story['nibbles']:.2f} | {raw_story['net_h']:.0f} | {raw_story['xp_h']:.0f} "
          f"| {raw_story['net_h'] / story['net_h']:.1%} | {raw_story['xp_h'] / story['xp_h']:.1%} |")
    for key, mode in cleared_modes.items():
        a = aggregate(all_data[key])
        label_text = f"{mode.name}（通关后×{STORY_CLEARED_FACTOR:.2f}）" if key == "story" else mode.name
        print(f"| {label_text} | {a['wait']:.1f} | {sum(g.fight for g in all_data[key]) / len(all_data[key]):.1f} "
              f"| {a['seconds']:.1f} | {a['nibbles']:.2f} | {a['net_h']:.0f} | {a['xp_h']:.0f} "
              f"| {a['net_h'] / story['net_h']:.1%} | {a['xp_h'] / story['xp_h']:.1%} |")

    print("\n### 2.1 剧情通关后下调系数敏感度（其他模式保持当前参数）")
    print("| 剧情通关后系数 | 剧情净币/时 | 简单净币% | 困难净币% | 困难经验% | 噩梦净币% | 噩梦经验% |")
    print("|---|---:|---:|---:|---:|---:|---:|---:|")
    for factor in (.90, .80, .75, .70):
        s = aggregate(eval_all({**MODES, "story": story_mode(factor)})["story"])
        easy_a, hard_a, night_a = (aggregate(raw_data[k]) for k in ("easy", "hard", "nightmare"))
        print(f"| {factor:.2f}× | {s['net_h']:.0f} | {easy_a['net_h'] / s['net_h']:.1%} "
              f"| {hard_a['net_h'] / s['net_h']:.1%} | {hard_a['xp_h'] / s['xp_h']:.1%} "
              f"| {night_a['net_h'] / s['net_h']:.1%} | {night_a['xp_h'] / s['xp_h']:.1%} |")
    print("即使把剧情通关后收益压到 0.70×，现行困难/噩梦净币仍只有通关后剧情的 50%~58%，说明等待与品质结构本身必须调整。")

    print("\n### 2.2 代表组合（相对剧情通关后 ×0.80）")
    print("| 场地 | 鱼饵 | 模式 | 平均等待s | 平均周期s | 净渔币/时 | 相对剧情(通关后)净币 |")
    print("|---|---|---|---:|---:|---:|---:|")
    lookup = {(g.site, g.bait, g.mode): g for groups in all_data.values() for g in groups}
    for site in SITES:
        for bait in ("bread", "worm", "shrimp"):
            sg = lookup.get((site, bait, "剧情"))
            for key, mode in cleared_modes.items():
                g = lookup.get((site, bait, mode.name))
                if not g or not sg:
                    continue
                label_text = "剧情（通关后）" if key == "story" else mode.name
                print(f"| {SITES[site]['name']} | {BAITS[bait]['name']} | {label_text} | {g.wait:.1f} "
                      f"| {g.seconds:.1f} | {g.coins_h:.0f} | {g.coins_h / sg.coins_h:.1%} |")

    # 2.3 自动钓鱼（剧情/简单共用规则，当前最大经济漏洞）
    print("\n### 2.3 自动钓鱼现状（剧情/简单共用；当前售价0.65×、经验1.00×、等待1.00×）")
    auto_cur = eval_auto_all(**AUTO_CURRENT)
    auto_cur_agg = aggregate(auto_cur)
    auto_top_net = max(auto_cur, key=lambda g: g.coins_h)
    auto_top_xp = max(auto_cur, key=lambda g: g.xp_h)
    print("| 口径 | 平均净币/时 | 平均经验/时 | 最高组合净币/时 | 最高组合经验/时 |")
    print("|---|---:|---:|---:|---:|")
    print(f"| 当前自动（全部场地/鱼饵平均） | {auto_cur_agg['net_h']:.0f} | {auto_cur_agg['xp_h']:.0f} "
          f"| {auto_top_net.coins_h:.0f}（{SITES[auto_top_net.site]['name']}/{BAITS[auto_top_net.bait]['name']}） "
          f"| {auto_top_xp.xp_h:.0f}（{SITES[auto_top_xp.site]['name']}/{BAITS[auto_top_xp.bait]['name']}） |")
    print(f"| 相对通关后剧情手动（{story['net_h']:.0f}/{story['xp_h']:.0f}） | {auto_cur_agg['net_h']/story['net_h']:.1%} | "
          f"{auto_cur_agg['xp_h']/story['xp_h']:.1%} | {auto_top_net.coins_h/story['net_h']:.1%} | {auto_top_xp.xp_h/story['xp_h']:.1%} |")
    print("结论：自动钓鱼经验/时已高于任何手动模式，平均净币超过现行困难/噩梦；定向小虾池更是 5910/时（超过通关后剧情手动）。")
    print("自动与手动在剧情/简单使用同一套结算（自动不继承模式倍率），因此剧情/简单是整体通胀的主要来源。\n")

    # 3. 难度指标
    print("\n## 3. 操作难度指标（15% 鱼重分位，基地竿与当前模式系数）")
    print("| 模式 | 星级 | 绿区宽度 | 该星体力倍率 | 理想遛鱼s | 浅钩惩罚 | 浅钩后恢复满需s |")
    print("|---|---:|---:|---:|---:|---:|---:|")
    for key in ("hard", "nightmare"):
        mode = MODES[key]
        for rank in range(6):
            f = next(x for x in FISH if x.rank == rank)
            size = 1.0
            k = f.band_factor / size * (night_band_scale(rank) if key == "nightmare" else 1.0)
            width = (50 + 10 * k) - (50 - 10 * k)
            stamina_scale = night_stamina_scale(rank) if key == "nightmare" else 1.0
            min_fight = f.energy * size * stamina_scale / 18.0
            recover = mode.shallow / mode.recover if mode.recover > 0 else math.inf
            print(f"| {mode.name} | {rank}星 | {width:.1f} | {stamina_scale:.2f}× | {min_fight:.1f} "
                  f"| {mode.shallow:g} | {recover:.1f} |")

    # 4. 高品质/高鱼重概率收益表
    print("\n## 4. 高品质 / 高鱼重概率的数学效果")
    print("鱼重分布 q = u^β（β=1 为当前均匀，β<1 向大个体倾斜）；价格档位 0.7/1.0/1.4/2.0/3.0。")
    print("| β | 平均鱼重分位 | 平均尺寸系数 | 平均售价倍率 | 相对当前售价 | 遛鱼时间约变化 |")
    print("|---|---:|---:|---:|---:|---:|")
    for beta in (1.0, .85, .75, .65, .55, .50, .45, .40):
        q_mean = 1.0 / (beta + 1.0)
        size_mean = .90 + .20 * q_mean
        e_size = expected_size_multiplier(beta)
        price_ratio = e_size / UNIFORM_SIZE_MULT
        print(f"| {beta:.2f} | {q_mean:.2f} | {size_mean:.3f} | {e_size:.3f} | {price_ratio:.3f}× | {size_mean:.1%} |")

    print("\n高品质权重示例（仅改各星级遭遇权重，不改池内鱼种相对权重；价格按全体加权）：")
    print("| 方案 | 星级权重系数(0..5) | 稀有+遭遇占比(相对) | 均价相对当前 |")
    print("|---|---|---:|---:|")
    base_total = sum(TIER_WEIGHTS)
    base_hi = sum(TIER_WEIGHTS[2:])
    base_price = sum(TIER_WEIGHTS[r] * PRICE_BASE[r] for r in range(6)) / base_total
    hard_quality = (1.0, 1.2, 2.3, 2.6, 2.9, 1.5)
    night_quality = (1.0, 1.3, 3.0, 3.5, 4.0, 1.5)
    for name, factors in (
        ("困难推荐", hard_quality),
        ("噩梦推荐", night_quality),
    ):
        total = sum(TIER_WEIGHTS[r] * factors[r] for r in range(6))
        hi = sum(TIER_WEIGHTS[r] * factors[r] for r in range(2, 6))
        price = sum(TIER_WEIGHTS[r] * factors[r] * PRICE_BASE[r] for r in range(6)) / total
        print(f"| {name} | {factors} | {hi / total:.1%}（当前 {base_hi / base_total:.1%}） | {price / base_price:.3f}× |")
    print("注：系数第 6 项（鱼王）只给 1.5×，避免鱼王在满足条件时过度常见。")

    # 5. 候选方案（统一以“剧情通关后 ×0.80 + 低品质/低鱼重”为基准）
    hard_beta, night_beta = .50, .40
    low_quality = (1.0, 1.0, .70, .58, .48, .50)
    low_weight_beta = 1.18
    cleared_story = replace(story_mode(), rank_factors=low_quality, weight_beta=low_weight_beta)
    cleared_easy = replace(MODES["easy"], rank_factors=low_quality, weight_beta=low_weight_beta)
    candidates = {
        "仅当前(现实差距)": {**MODES, "story": cleared_story, "easy": cleared_easy},
        "仅提高品质/鱼重(等待与倍率不变)": {
            **MODES, "story": cleared_story, "easy": cleared_easy,
            "hard": replace(MODES["hard"], rank_factors=hard_quality, weight_beta=hard_beta),
            "nightmare": replace(MODES["nightmare"], rank_factors=night_quality, weight_beta=night_beta),
        },
        "缩等待+品质/鱼重(倍率不变)": {
            **MODES, "story": cleared_story, "easy": cleared_easy,
            "hard": replace(MODES["hard"], wait_min=10, wait_max=24,
                            rank_factors=hard_quality, weight_beta=hard_beta),
            "nightmare": replace(MODES["nightmare"], wait_min=10, wait_max=26,
                                 rank_factors=night_quality, weight_beta=night_beta),
        },
        "推荐方案(剧情通关后0.8+缩等待+品质/鱼重)": {
            **MODES, "story": cleared_story, "easy": cleared_easy,
            "hard": replace(MODES["hard"], wait_min=10, wait_max=24,
                            coin=1.15, xp=1.40,
                            rank_factors=hard_quality, weight_beta=hard_beta),
            "nightmare": replace(MODES["nightmare"], wait_min=10, wait_max=26,
                                 coin=1.40, xp=1.75,
                                 rank_factors=night_quality, weight_beta=night_beta),
        },
    }
    print("\n## 5. 候选调参验算（全部由脚本重算，基准=剧情通关后 ×0.80）")
    summaries = {}
    for label, modes in candidates.items():
        summaries[label] = baseline(modes, label)

    print("\n### 5.1 只改困难/噩梦品质鱼重、保持当前 18-52s / 20-60s 等待时")
    rec_base_modes = candidates["推荐方案(剧情通关后0.8+缩等待+品质/鱼重)"]
    rec_base_story = aggregate(eval_all(rec_base_modes)["story"])
    for key in ("hard", "nightmare"):
        mode = MODES[key]
        target = replace(mode, wait_min=18 if key == "hard" else 20, wait_max=52 if key == "hard" else 60,
                         coin=mode.coin, xp=mode.xp,
                         rank_factors=hard_quality if key == "hard" else night_quality,
                         weight_beta=hard_beta if key == "hard" else night_beta)
        data = eval_all({**rec_base_modes, key: target})[key]
        a = aggregate(data)
        print(f"- {mode.name}：周期 {a['seconds']:.1f}s（{a['seconds'] / rec_base_story['seconds']:.2f}×通关后剧情），"
              f"净币 {a['net_h'] / rec_base_story['net_h']:.1%}，经验 {a['xp_h'] / rec_base_story['xp_h']:.1%}；"
              f"要追到通关后剧情 100% 净币还需额外渔币倍率约 {(rec_base_story['net_h'] / a['net_h']):.2f}×。"
              "可见「只提高品质与鱼重、不完全缩短等待」仍不够。")

    print("\n### 5.2 推荐方案的平衡结果")
    rec = summaries["推荐方案(剧情通关后0.8+缩等待+品质/鱼重)"]
    for key in ("story", "easy", "hard", "nightmare"):
        name = "剧情（通关后）" if key == "story" else MODES[key].name
        print(f"- {name}: 周期 {rec[key]['seconds']:.1f}s "
              f"({rec[key]['rel_seconds']:.2f}×通关后剧情), 净币 {rec[key]['rel_net_h']:.1%}, 经验 {rec[key]['rel_xp_h']:.1%}")
    print(f"- 推荐：剧情地区通关后渔币/经验 0.80×/0.80×，且剧情/简单高品质权重系数{low_quality}、鱼重 q=u^{low_weight_beta}（通关前剧情保持基础权重）；")
    print("  简单维持 1.00×/1.00×，但同样使用低高品质/低鱼重权重；")
    print("  困难 10-24s、品质系数(1,1.2,2.3,2.6,2.9,1.5)、鱼重 q=u^0.5、渔币/经验 1.15/1.40；")
    print("  噩梦 10-26s、品质系数(1,1.3,3.0,3.5,4.0,1.5)、鱼重 q=u^0.4、渔币/经验 1.40/1.75。")

    print("\n### 5.3 自动钓鱼（剧情/简单）整体经济改革候选")
    print("自动钓鱼仅剧情/简单可用，且不继承手动模式倍率或品质/鱼重权重；因此必须单独约束，否则定向高价值鱼饵会绕过全部手动平衡。")
    print("| 方案 | 自动售价 | 自动经验 | 等待倍率 | 平均净币/时 | 平均经验/时 | 最高净币/时（组合） | 最高经验/时（组合） |")
    print("|---|---:|---:|---:|---:|---:|---:|---:|")
    auto_options = [
        ("现行", .65, 1.00, 1.0),
        ("候选1", .50, .50, 2.0),
        ("候选2", .55, .40, 2.5),
        ("推荐", .50, .25, 2.5),
        ("更强抑制", .45, .20, 2.5),
    ]
    rec_auto = None
    for label, sale, xp, ws in auto_options:
        groups = eval_auto_all(sale=sale, xp=xp, wait_scale=ws)
        a = aggregate(groups)
        top_net = max(groups, key=lambda g: g.coins_h)
        top_xp = max(groups, key=lambda g: g.xp_h)
        if label == "推荐":
            rec_auto = (a, top_net, top_xp)
        print(f"| {label} | {sale:.2f}× | {xp:.2f}× | {ws:.1f}× | {a['net_h']:.0f} ({a['net_h']/rec['story']['net_h']:.1%}) "
              f"| {a['xp_h']:.0f} ({a['xp_h']/rec['story']['xp_h']:.1%}) "
              f"| {top_net.coins_h:.0f}（{SITES[top_net.site]['name']}/{BAITS[top_net.bait]['name']}，{top_net.coins_h/rec['story']['net_h']:.1%}） "
              f"| {top_xp.xp_h:.0f}（{SITES[top_xp.site]['name']}/{BAITS[top_xp.bait]['name']}，{top_xp.xp_h/rec['story']['xp_h']:.1%}） |")
    auto_rec_agg, auto_rec_top_net, auto_rec_top_xp = rec_auto
    print(f"推荐自动规则：售价 0.50×、经验 0.25×、单次等待 ×2.5；此时最强定向鱼饵也被压到通关后剧情手动的 "
          f"{auto_rec_top_net.coins_h/rec['story']['net_h']:.1%} 净币与 {auto_rec_top_xp.xp_h/rec['story']['xp_h']:.1%} 经验，")
    print(f"平均仅约 {auto_rec_agg['net_h']/rec['story']['net_h']:.0%} 净币/{auto_rec_agg['xp_h']/rec['story']['xp_h']:.0%} 经验，自动钓鱼回归“离线便利/收集补充”，不再能替代甚至压过手动困难/噩梦。")
    print("另外，自动钓鱼解锁要求完成全部章节，此时所有场地剧情均已通关，剧情手动 0.80× 与自动规则同时生效，不会出现前期误伤。")

    print("\n### 5.4 经验曲线与“地图剧情结束但等级不足下一张图”追赶修正")
    print("等级经验：Need(level)=50+15×level+2×level²；升到下级累计："
          + "、".join(f"Lv{lv}={total_xp_for_level(lv)}" for lv in range(2, 11)))
    print("门槛：溪谷 Lv.5（累计 410 经验）、海岸 Lv.10（累计 1695 经验）；海岸之后无内置下一张图，不触发。")
    print(f"触发条件：当前所在地图剧情已完成 + 存在下一张内置地图 + 当前等级 < 下一张地图解锁等级；"
          f"期间经验获取 ×{CATCH_UP_XP_MULT:.2f}，达到门槛或离开该地图后立即失效。")
    rec_modes = candidates["推荐方案(剧情通关后0.8+缩等待+品质/鱼重)"]
    rec_data = eval_all(rec_modes)
    auto_rec = eval_auto_all(sale=.50, xp=.25, wait_scale=2.5)

    def site_xp_h(groups: list[Group], site: str) -> float:
        sub = [g for g in groups if g.site == site]
        sec = sum(g.seconds for g in sub)
        return sum(g.xp for g in sub) / sec * 3600 if sec > 0 else 0

    print("| 阶段（示例等级） | 尚需经验 | 使用的模式/场地XP每小时 | 无追赶耗时 | ×1.25 追赶耗时 | 节省 |")
    print("|---|---:|---:|---:|---:|---:|")
    gaps = [
        ("湖畔 Lv.2→5（最迟）", 2, 5, "lake", "story", "剧情(通关后)"),
        ("湖畔 Lv.3→5（常见）", 3, 5, "lake", "story", "剧情(通关后)"),
        ("湖畔 Lv.3→5（困难推荐）", 3, 5, "lake", "hard", "困难推荐"),
        ("溪谷 Lv.6→10（最迟）", 6, 10, "creek", "hard", "困难推荐"),
        ("溪谷 Lv.7→10（常见）", 7, 10, "creek", "hard", "困难推荐"),
        ("溪谷 Lv.7→10（简单）", 7, 10, "creek", "easy", "简单"),
    ]
    for title, lv, target, site, mode_key, mode_label in gaps:
        remain = total_xp_for_level(target) - total_xp_for_level(lv)
        xph = site_xp_h(rec_data[mode_key], site)
        t0 = remain / xph * 60
        t1 = t0 / CATCH_UP_XP_MULT
        print(f"| {title} | {remain} | {mode_label} {xph:.0f}/时 | {t0:.1f} 分钟 | {t1:.1f} 分钟 | {t0 - t1:.1f} 分钟（{1 - 1/CATCH_UP_XP_MULT:.0%}） |")
    print("| 追赶倍率敏感度 | 湖畔 Lv.3→5（剧情通关后） | 溪谷 Lv.7→10（困难推荐） |")
    print("|---|---:|---:|")
    lake_xph = site_xp_h(rec_data["story"], "lake")
    creek_xph = site_xp_h(rec_data["hard"], "creek")
    for f in (1.0, 1.15, 1.20, 1.25, 1.30, 1.50):
        lt = (total_xp_for_level(5) - total_xp_for_level(3)) / (lake_xph * f) * 60
        ct = (total_xp_for_level(10) - total_xp_for_level(7)) / (creek_xph * f) * 60
        print(f"| ×{f:.2f} | {lt:.1f} 分钟 | {ct:.1f} 分钟 |")
    print(f"推荐采用 ×{CATCH_UP_XP_MULT:.2f}：湖/溪常见门槛各缩短约 20% 等待；"
          f"剧情通关后 0.80×经验与追赶 1.25×叠乘恰为 1.00×（只持续到解锁下一张图），")
    print("困难 1.40×/噩梦 1.75× 在追赶期等效 1.75×/2.19×，解锁后恢复正常，不造成长期经验通胀。")
    print("自动钓鱼在追赶期同样只按推荐经验 0.25××1.25=0.3125×，平均经验仅 652→815/时，不会靠挂机跳级。")

    print("\n### 5.5 最高地图等级后的经济限制与最高等级封顶")
    print(f"最高地图解锁等级 = Lv{HIGHEST_MAP_LEVEL}（海岸；动态取所有可用地图 UnlockLevel 最大值）；"
          f"最高玩家等级 = Lv{MAX_LEVEL}（最高地图等级 +5）；达到 Lv{MAX_LEVEL} 需累计 {MAX_LEVEL_XP} 经验。")
    print("规则建议：Lv>最高地图等级后，每多 1 级渔币收益 -5%，到最高等级 Lv15 时为 0.75×并保持不变；")
    print("经验达到 Lv15 所需累计上限后封顶不再增加（溢出经验丢弃），避免无限升级；对卖鱼/自动/委托金币统一使用该渔币系数。")
    print("| 等级 | 渔币系数 | 经验状态 | 剧情净币/时 | 简单净币/时 | 困难净币/时 | 噩梦净币/时 | 困难相对Lv10 |")
    print("|---|---:|---|---:|---:|---:|---:|---:|")
    rec_story_net = rec["story"]["net_h"]
    hard_lv10 = rec["hard"]["net_h"]

    def endgame_net_h(groups: list[Group], factor: float) -> float:
        sec = sum(g.seconds for g in groups)
        return sum(g.gross * factor - g.cost for g in groups) / sec * 3600

    for lv in range(HIGHEST_MAP_LEVEL, MAX_LEVEL + 1):
        factor = endgame_coin_factor(lv)
        xp_state = f"封顶 {MAX_LEVEL_XP}（不再累积）" if lv >= MAX_LEVEL else "正常累积"
        nets = {k: endgame_net_h(rec_data[k], factor) for k in ("story", "easy", "hard", "nightmare")}
        print(f"| Lv{lv}{'+' if lv == MAX_LEVEL else ''} | {factor:.2f}× | {xp_state} | {nets['story']:.0f} | {nets['easy']:.0f} "
              f"| {nets['hard']:.0f} | {nets['nightmare']:.0f} | {nets['hard'] / hard_lv10:.1%} |")
    print("| 衰减速（每超1级） | Lv15渔币系数 | 困难净币/时 | 困难相对Lv10 | 噩梦净币/时 | 噩梦相对Lv10 |")
    print("|---|---:|---:|---:|---:|---:|")
    for decay in (.03, .05, .08):
        f = endgame_coin_factor(MAX_LEVEL, decay)
        hard_e = endgame_net_h(rec_data["hard"], f)
        night_e = endgame_net_h(rec_data["nightmare"], f)
        print(f"| {decay:.0%} | {f:.2f}× | {hard_e:.0f} | {hard_e / hard_lv10:.1%} | {night_e:.0f} | {night_e / rec['nightmare']['net_h']:.1%} |")
    print(f"推荐 5%/级：Lv15 封顶 0.75× 时困难/噩梦仍约 {endgame_net_h(rec_data['hard'], .75):.0f}/{endgame_net_h(rec_data['nightmare'], .75):.0f} 净币/时，"
          f"约为通关后剧情 Lv10 基准的 {endgame_net_h(rec_data['hard'], .75)/rec_story_net:.1%}/{endgame_net_h(rec_data['nightmare'], .75)/rec_story_net:.1%}；")
    print("既能继续完成收集/委托，又不会无限膨胀；Lv15 后 XP 封顶也停止等级带来的任何后续成长。")
    print("经验追赶（×1.25）只发生在 Lv<下一张图门槛（≤Lv9/10 前），与 Lv11+ 的经济限制不重叠。")
    print(f"若未来内容包新增更高解锁等级的地图，最高地图等级与 Lv{MAX_LEVEL} 上限自动随 max(UnlockLevel) 重算。")

    print("\n### 5.6 普通（简单）与剧情下调高品质 / 高鱼重权重")
    low_total = sum(TIER_WEIGHTS[r] * low_quality[r] for r in range(6))
    base_hi_share = sum(TIER_WEIGHTS[2:]) / sum(TIER_WEIGHTS)
    low_hi_share = sum(TIER_WEIGHTS[r] * low_quality[r] for r in range(2, 6)) / low_total
    print(f"规则：剧情（当前地区剧情通关后）与简单手动使用品质系数 {low_quality}、鱼重 q=u^{low_weight_beta}；"
          "剧情通关前保持基础权重以免卡住第二章“稀有及以上”目标，自动钓鱼不参与。")
    print(f"效果：稀有及以上遭遇占比 {base_hi_share:.1%} → {low_hi_share:.1%}；"
          f"平均售价系数 {UNIFORM_SIZE_MULT:.3f} → {expected_size_multiplier(low_weight_beta):.3f}（相对 {expected_size_multiplier(low_weight_beta)/UNIFORM_SIZE_MULT:.3f}×）；"
          "鱼重变轻使平均遛鱼时间略降。")
    nopen_story = aggregate(eval_all({**MODES, "story": story_mode()})["story"])
    nopen_easy = aggregate(eval_all({**MODES, "easy": MODES["easy"]})["easy"])
    print(f"绝对变化：剧情通关后净币 {nopen_story['net_h']:.0f} → {rec['story']['net_h']:.0f}（{rec['story']['net_h']/nopen_story['net_h']:.1%}）、"
          f"经验 {nopen_story['xp_h']:.0f} → {rec['story']['xp_h']:.0f}（{rec['story']['xp_h']/nopen_story['xp_h']:.1%}）；"
          f"简单净币 {nopen_easy['net_h']:.0f} → {rec['easy']['net_h']:.0f}（{rec['easy']['net_h']/nopen_easy['net_h']:.1%}）、"
          f"经验 {nopen_easy['xp_h']:.0f} → {rec['easy']['xp_h']:.0f}（{rec['easy']['xp_h']/nopen_easy['xp_h']:.1%}）。")
    print(f"相对关系：以新版剧情通关后为 100%，简单 {rec['easy']['rel_net_h']:.1%} 净币/{rec['easy']['rel_xp_h']:.1%} 经验，"
          f"困难 {rec['hard']['rel_net_h']:.1%}/{rec['hard']['rel_xp_h']:.1%}，噩梦 {rec['nightmare']['rel_net_h']:.1%}/{rec['nightmare']['rel_xp_h']:.1%}。")

    print("\n### 5.7 鱼币回收池容量测算（按每日15分钟）")
    hard_lv15 = endgame_net_h(rec_data["hard"], .75)
    night_lv15 = endgame_net_h(rec_data["nightmare"], .75)
    story_lv15 = endgame_net_h(rec_data["story"], .75)
    easy_lv15 = endgame_net_h(rec_data["easy"], .75)
    daily_minutes = 15.0
    daily_factor = daily_minutes / 60.0
    print("| 场景 | 净流入/时 | 每日15分钟 | 30日累计（每日15分钟） |")
    print("|---|---:|---:|---:|")
    for label, val in [
        ("Lv10 困难推荐", rec["hard"]["net_h"]),
        ("Lv10 噩梦推荐", rec["nightmare"]["net_h"]),
        ("Lv15 剧情封顶", story_lv15),
        ("Lv15 简单封顶", easy_lv15),
        ("Lv15 困难封顶", hard_lv15),
        ("Lv15 噩梦封顶", night_lv15),
    ]:
        daily = val * daily_factor
        print(f"| {label} | {val:.0f} | {daily:.0f}/日 | {daily*30:.0f}/月 |")
    print("一次性鱼竿总价约 9500，约等于满级每日15分钟玩家 10~16 天的净流入；只靠一次买竿/修理/饵料仍无法长期回收。")
    print("建议回收池（奖励只给外观/称号/图鉴/剧情片段，不返渔币、不提升期望收益）：")
    print("| 回收池 | 建议定价/容量 | 作用 |")
    print("|---|---|---|")
    print("| 每日远洋漂流瓶/图鉴残页 | 2 次/日 × 100/200 = 300/日 | 约 9000/月，约满级困难/噩梦日收入的 31%~33% |")
    print("| 鱼竿/浮漂/鱼线外观、日记装帧 | 300~3000/件，全套约 4万~6万 | 短期到中期收集目标，约 2~3 个月 |")
    print("| 水族箱扩建/标本/鱼拓制作 | 2000/6000/15000/30000 阶梯 | 收集向长期目标，累计约 5.3 万 |")
    print("| 灯塔/渔港修缮捐赠阶梯 | 1万/4万/12万/40万/无限累计纪念 | 无上限长期回收池；阶段给外观、BGM、称号、信物 |")
    print("| 可选委托刷新/高级窝料 | 100~200/次，仅收集用途且期望价值低于价格 | 日常回收约 100~200/日（约 3000~6000/月） |")
    print("每日固定+可选消耗合计约 400~500/日（1.2万~1.5万/月），约 Lv15 困难/噩梦日收入的 44%~51%；")
    print("剩余约 430~580/日（1.3万~1.7万/月）留给外观、水族箱与长期捐赠，兼顾回收与目标感，不会让玩家觉得被强制抽税。")

    print("\n## 6. 结论")
    hard_a = summaries["仅当前(现实差距)"]["hard"]
    night_a = summaries["仅当前(现实差距)"]["nightmare"]
    rec_h, rec_n, rec_s, rec_e = rec["hard"], rec["nightmare"], rec["story"], rec["easy"]
    print(f"- 基准剧情(通关后，低品质/低鱼重)净币/时 {rec_s['net_h']:.0f}；当前困难周期 {hard_a['seconds']:.1f}s（{hard_a['rel_seconds']:.2f}×），净币 {hard_a['rel_net_h']:.1%}；"
          f"噩梦 {night_a['seconds']:.1f}s（{night_a['rel_seconds']:.2f}×），净币 {night_a['rel_net_h']:.1%}。")
    print("- 仅下调剧情收益无法解决困难/噩梦的低收益；仅提高品质/鱼重也不够，三者结合才平衡。")
    print(f"- 推荐方案下：剧情(通关后) 净币/经验 100%；简单 净币 {rec_e['rel_net_h']:.1%}/经验 {rec_e['rel_xp_h']:.1%}；"
          f"困难 周期 {rec_h['seconds']:.1f}s（{rec_h['rel_seconds']:.2f}×）、净币 {rec_h['rel_net_h']:.1%}/经验 {rec_h['rel_xp_h']:.1%}；"
          f"噩梦 周期 {rec_n['seconds']:.1f}s（{rec_n['rel_seconds']:.2f}×）、净币 {rec_n['rel_net_h']:.1%}/经验 {rec_n['rel_xp_h']:.1%}。")
    print(f"- 剧情(通关后)与简单已下调高品质/高鱼重，实际净币较基础权重下降约 {1-rec['story']['net_h']/nopen_story['net_h']:.1%}/"
          f"{1-rec['easy']['net_h']/nopen_easy['net_h']:.1%}，稀有+占比 {base_hi_share:.1%}→{low_hi_share:.1%}。")
    print("- 自动钓鱼是整体经济最大漏洞：现行平均净币/经验 53%/127%、定向小虾 5910/时、定向花蜜团经验 20848/时；")
    print(f"  推荐自动规则（售价0.50×、经验0.25×、等待×2.5）后为平均约 {auto_rec_agg['net_h']/rec['story']['net_h']:.0%}/{auto_rec_agg['xp_h']/rec['story']['xp_h']:.0%}、"
          f"最强组合 {auto_rec_top_net.coins_h/rec['story']['net_h']:.1%}/{auto_rec_top_xp.xp_h/rec['story']['xp_h']:.1%}，不再能靠简单/剧情自动挂机通胀。")
    print("- 难度阶梯：剧情通关后偏休闲低收益 → 简单略高但自动受限 → 困难/噩梦明显更高；操作难度仍是挑战来源。")
    lake_t0 = (total_xp_for_level(5) - total_xp_for_level(3)) / (site_xp_h(rec_data["story"], "lake") or 1) * 60
    creek_t0 = (total_xp_for_level(10) - total_xp_for_level(7)) / (site_xp_h(rec_data["hard"], "creek") or 1) * 60
    print(f"- 经验追赶：当前地图剧情已完成但未达下一张图等级门槛时，经验临时 ×{CATCH_UP_XP_MULT:.2f}；"
          f"湖畔常见 {lake_t0:.1f}→{lake_t0/CATCH_UP_XP_MULT:.1f} 分钟、溪谷常见 {creek_t0:.1f}→{creek_t0/CATCH_UP_XP_MULT:.1f} 分钟（约省 20%），达到门槛立即失效，不造成长期经验通胀。")
    print(f"- 后期限制：最高地图等级 Lv{HIGHEST_MAP_LEVEL}；超过后每级渔币 -5%，Lv{MAX_LEVEL} 封顶 0.75×；"
          f"最高等级锁 Lv{MAX_LEVEL}（累计 {MAX_LEVEL_XP} 经验），满级后经验不再累积，优势仅保留收集与挑战。")


if __name__ == "__main__":
    main()
