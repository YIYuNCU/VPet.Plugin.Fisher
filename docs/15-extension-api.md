# 15 · 扩展接口（内容包 API 1.2 与代码扩展 API 1.0）

2026-12-19。本文记录外部非代码内容包与进程内代码扩展的接口约定、版本规则和兼容边界。

## 1. 非代码内容包版本规则

包清单使用 `apiVersion`，格式固定为 `b.c`：

```json
{ "apiVersion": "1.1" }
```

- `b`：主版本；破坏性更新时递增
- `c`：次版本；只增加可选字段/可选内容类型时递增
- 旧清单 `"api": 1` 继续作为 `1.0` 兼容读取，新包禁止同时填写 `api` 与 `apiVersion`
- 当前支持：`1.0`（旧 schema）、`1.1`（新 schema）与 `1.2`（委托扩展 schema）
- 版本 schema 分文件保存并各自校验 SHA-256：
  - `pack.schema.json`：API 1.0
  - `pack.schema.v1_1.json`：API 1.1
  - `pack.schema.v1_2.json`：API 1.2

| 包版本 | 处理 |
|---|---|
| `api: 1` / `1.0` | 按 API 1.0 加载，保持旧默认值 |
| `1.1` | 正常加载 |
| `1.2` | 正常加载，支持可选 `orders[]` 外部委托 |
| 同主版本、较低次版本 | 允许加载，由兼容默认值补齐 |
| 同主版本、较高次版本 | 标记“需要更新 Fisher”，禁止加载 |
| 主版本低于当前 | 标记“过时（Outdated）”，禁止打开/启用/加载 |
| 主版本高于当前 | 标记“需要更新 Fisher”，禁止加载 |
| 格式错误 | 作为坏包隔离并给出 `$.apiVersion` 诊断 |

当发生破坏性更新（例如 `1.x → 2.0`）时，所有落后主版本的包：

- 不解码图片、不解析业务内容、不进入 `ContentSnapshot`
- 在设置页显示过时状态并禁用启用勾选
- 存档中既有外部物种/场地记录保留为未安装占位

兼容更新只能增加可选字段或可选内容类型，旧版本合法包的默认值和语义必须保持不变。

## 2. API 1.1 新增内容扩展

### 2.1 场地 `sites[]`

```json
{
  "sites": [{
    "id": "pond",
    "name": { "zh-Hans": "测试池塘", "en": "Test Pond" },
    "image": "assets/site/pond.png",
    "leftYellow": 20,
    "pullFactor": 1.05,
    "unlockLevel": 2,
    "requiresChapter": "chapter_1",
    "allowedGroups": ["pond_a"],
    "petPlace": [300, 700],
    "petOffset": -20,
    "showTide": true,
    "boss": {
      "fishId": "extension.pond:pond_king",
      "time": "dawn_dusk",
      "weather": "rain",
      "tide": "high",
      "bait": "core:bread"
    }
  }]
}
```

- 场地 ID 命名：`包ID:场地ID`；内置场地仍为 `lake / creek / coast`
- `allowedGroups` 非空时，该场地只生成 `group` 属于列表的鱼；省略或为空表示不按组过滤
- `boss.fishId` 必须引用已注册的 `king` 鱼；自动模式仍排除鱼王
- 场地图片由包资源映射提供，不允许直接文件路径
- 存档 `UnlockedSites` 允许稳定场地 ID，卸载包后保留，不允许非法 ID

### 2.2 外部鱼 0.7.0 字段

在原有必填字段外，API 1.1 `fish[]` 增加可选字段：

```json
{
  "group": "pond_a",
  "behavior": "gentle",
  "period": 4.0,
  "amplitude": 0.1,
  "wear": 2,
  "star": 2,
  "landingPref": "shallow",
  "timePref": "dawn",
  "tidePref": "none",
  "weatherPref": "rain",
  "preferredBait": "core:bread",
  "priceBase": 20,
  "xpBase": 15,
  "weightDifficulty": { "min": 0.8, "max": 1.2 }
}
```

- `group` 默认为 `"default"`；用于场地 `allowedGroups` 过滤
- `behavior`：`legacy/gentle/drift/sprint/stop_go/endurance/cunning/king`
- `rank` 在 API 1.1 允许 `king`，鱼王必须由场地 `boss` 条件引用
- 外部 API 1.0 旧包保持原默认值：`Legacy` 行为、`Wear=1`、`Star=1`、无偏好、重量系数 `w=1`、自动模式沿用旧固定成功率
- 外部 API 1.1 默认重量系数范围 `0.90–1.10`，可用 `weightDifficulty.min/max` 覆盖；所有适用场地的 `pull × weightFactorMax × pullFactor × (1 + amplitude)` 必须小于 32，超限包整包拒绝并报告 `$.fish[i].pullSpeed`
- `rank: king` 的外部鱼必须使用 `behavior: king`，且必须被其所在场地的 `boss.fishId` 引用；场地的 `boss.fishId` 也必须指向本场地内已声明的 king 鱼，否则整包拒绝且不注册该包场地/内容
- 外部鱼同样在命中目标时抽重并沿用至入篓

### 2.3 钓竿与饵料经济属性

`rods[]` API 1.1 新增可选字段：

- `maxDurability`（默认 100）
- `repairPrice`（默认 20）
- `price`（默认 0）
- `purchasable`（默认 `price > 0`；API 1.0 旧包保持不可购买兼容行为）

`baits[]` API 1.1 新增可选字段：

- `usesPerPortion`（默认 20）
- `price`（默认 40）
- `purchasable`（默认 `price > 0`）
- `freeRefill`（默认 false；支持任意声明免费补充的饵，不再写死面包屑命令）

## 3. 代码扩展 API 1.0

通过公开门面访问：

```csharp
if (FisherApi.TryGet(out var fisher))
{
    var state = fisher.GetState();
    var content = fisher.GetContent();
}
```

- 代码 API 版本：`FisherApi.CodeApiVersion = "1.0"`；同样遵循 `b.c` 语义
- 只读能力默认开启：读取内容定义、鱼篓、图鉴、钓竿、饵料、场地、渔币、经验、只读状态
- 写入能力默认关闭，必须由插件代码配置 `Setting.AllowExtensionWrites = true` 开启
- 所有写操作经插件 UI 调度线程、`SettlementService`/`ModStorage.Update` 原子事务执行，校验只读、容量、ID、克重、耐久、余量等不变量；不允许外部直接修改 `journal.json`
- 写入接口：
  - 鱼篓：`AddFish`（支持幂等 ID）、`RemoveFish`、`SetFishLocked`
  - 钓竿：`GrantRod`、`RevokeRod`、`SetRodDurability`、`RepairRod`；当前禁止同名多把叠放
  - 饵料：`SetBaitUses`、`AddBaitUses`
  - 装置：`SetDeviceDurability`
- 自动运行未暂停或手动回合进行中拒绝写入；只读存档拒绝写入
- 写入方法接受可选 `ExtensionWriteOptions(Guid? RequestId, long? ExpectedSequence)`：
  - `RequestId` 写入交易记录并用于重复请求幂等返回；失败或已应用的请求不会二次修改
  - `ExpectedSequence` 在事务锁内校验当前存档 `Sequence`，不一致返回“存档序号已变化，请刷新状态后重试”
- 插件禁用或退出后旧 API 句柄失效，`FisherApi.TryGet` 返回 false

## 4. 外部委托包 API 1.2（0.8.0 已实现）

API 1.2 只增加可选内容类型 `orders[]`，1.0/1.1 字段与语义不变；1.1 及更早 schema 仍通过 `additionalProperties: false` 拒绝 `orders[]`。

```json
{
  "apiVersion": "1.2",
  "id": "example.orders",
  "version": "1.0.0",
  "name": { "zh-Hans": "每日委托样例" },
  "orders": [{
    "id": "first_delivery",
    "requirement": { "zh-Hans": "提交 1 条鲫鱼", "en": "Submit 1 crucian carp" },
    "kind": "species",
    "speciesId": "core:01",
    "siteId": "lake",
    "count": 1,
    "rewardCoins": 33,
    "rewardXp": 17,
    "rewardBaitId": "core:worm",
    "rewardBaitUses": 7,
    "weight": 1.5
  }]
}
```

- 纯委托包可只声明 `orders[]`，引用 `core:*` 鱼/饵与内置场地；也可与 `fish`/`sites`/`baits`/`rods`/`animations` 同包声明，引用包内 `包ID:对象ID`。
- 字段：
  - `id`：包内局部 ID，注册为稳定 ID `包ID:orders.id`；
  - `requirement`：四语本地化文案对象（至少 `zh-Hans`，支持 `zh-Hant`/`en`/`ja`，按 `LocalName` 回退）；委托面板优先显示该文本；
  - `kind`：`species`（指定鱼种，需 `speciesId`）、`site`（指定钓场）、`quality`（指定品质，需 `minRank` 1–4）；
  - `siteId`：必填；可为内置 `lake/creek/coast` 或已安装外部场地；
  - `speciesId`：`species` 必填；支持 `core:00`–`core:29` 或外部稳定鱼 ID；不得指向 `rank: king` 鱼；该鱼必须分布于 `siteId`；
  - `count`：1–10；
  - `minRank`：仅 `quality` 使用，1–4（不要求鱼王）；该场地必须存在对应品质的非鱼王鱼种；
  - `rewardCoins`、`rewardXp`：非负整数；**`rewardXp > 0` 或 `rewardBaitUses > 0` 至少满足一项**，避免订单奖励沦为纯渔币数字；
  - `rewardBaitId` / `rewardBaitUses`：可选；奖励鱼饵必须是内置或已安装外部饵料，给次数时必须有 `rewardBaitId`；
  - `weight`：0.1–100，可选，默认 `1.0`，用于多外部委托间的加权抽取。
- **生成规则**：
  - 每日仍固定 3 笔；slot 0 永远是内置「湖畔 + 面包屑可钓普通鱼」，保证免费饵可完成；
  - slot 1–2 各自先以 50% 概率尝试外部委托：只从「目标场地已解锁且存在可钓鱼种」的外部 `OrderDef` 中按 `weight` 加权抽取，同一自然日不重复同一外部 `OrderDef`；否则沿用内置委托生成；
  - 外部委托同样只接受非 `Legacy`/非 `Custom` 的 `Manual`/`Automatic` 当日/历史合格渔获，提交、图鉴保留、集章、防回拨、本体金钱联动与内置委托共用同一套 `SettlementService` 事务与上限（单笔本体金钱仍封顶 1.00）；
  - 外部包未安装或被禁用时，存档中已生成的订单保留原持久化字段（`Kind/SpeciesId/SiteId/Count/Reward*`）仍可读取、提交；显示文本回退到内置要求模板（`definitionId` 仅用于解析四语自定义文本，缺失不破坏结算）；
  - 非法本地/核心引用、缺失 `minRank`、纯渔币奖励、指向鱼王等导致该包被 ContentSnapshot 拒绝并在设置页报告 `$.orders[i]...`；引用未安装的其他包目标以警告跳过该条委托，不污染内置池；
  - 内容包中不执行脚本、DLL、HTML 或外部 URL；奖励与条件全部由 C# 校验/结算。

## 5. 后续玩法内容类型与发布边界

`ContentSnapshot` 已经通过稳定的场地/鱼/竿/饵/委托定义与包范围注册支持当前版本；后续章节、特殊渔获等内容类型按核心版本接入时，沿用：

- 数据类型版本化
- 稳定命名空间 ID
- 跨包引用两阶段解析
- 条件与奖励全部由 C# 校验/结算
- 不在内容包中执行脚本、DLL、HTML 或外部 URL

## 6. 稳定场地 ID 与 API 2.0 口径（2026-12-22 更新）

- **当前最高内容包版本为 API 1.2**：`PackLoader.CurrentApiMajor = 1, CurrentApiMinor = 2`。外部场地 `sites[]`、外部鱼 `group` 与 0.7.0 规则/经济字段在 1.1 次版本内提供，外部委托 `orders[]` 在 1.2 次版本内提供，不另开 2.0；`1.0`、`1.1` 与 `1.2` 各自 schema 语义保持不变，版本 `1.3` 及以上仍标记 `NeedsUpdate`。
- **API 2.0 仅预留**：用于未来不兼容的主版本结构变更，当前没有 schema、加载器分支或白名单条目；`apiVersion: "2.0"` 会按“主版本高于当前”标记 `NeedsUpdate` 并禁止加载。测试同时锁定当前支持版本为 `1.2`。
- **场地只认稳定 ID**：规则层 `FishDef.Sites`、`Waters.SiteId`、`FishingSession.SiteId`、解锁集合与命令 `site <siteId>` 均使用稳定 `siteId`（内置 `lake`/`creek`/`coast`，外部 `pack:site`）。`ContentSnapshot.SiteIndex`、界面 `info.site` 以及公共代码扩展视图中的 `Index`/`SiteIndex` 仅表示当前快照的显示顺序，不是存档、天气种子或规则身份。
- **天气种子**：内置三场保留 `slot*3+0/1/2` 原种子流；外部场地由 `siteId` 的稳定 FNV-1a 映射生成，重排或重装包不会改变同一 ID 的半小时天气结果。纯 WPF 场景 `FishingScene` 直接从 `ContentSnapshot` 的 `SiteDef` 读取栈桥、宠物位置与落花等表现字段。
- **代码扩展 API 1.0** 不改版本号或现有字段：`ExtensionSiteDefView.Index`/`ExtensionSiteStateView.Index` 仍为显示序号，稳定引用请使用 `Id`；`ExtensionFishView.Sites` 与 `ExtensionPlayerState.UnlockedSites` 为稳定 `siteId` 数组。
