# Fisher 开发记录

## 0.7.4 · 鱼篓扩容、旧档清理与冲刺/卸力强化（2026-12-22，本地实现并部署到 Steam VPet 内部试玩，未打标签、未推送）

- 2026-12-22 三次修订（**版本号保持 0.7.4 / ver#704**）：面包屑按卷限制普通原生鱼比例（第一卷 9/9、第二卷 5/9、第三卷 2/9 可钓，其余改为各自偏好饵专供，三王仍只认线索饵），图鉴新增面包屑拒食暗示并在已遭遇/发现后指出偏好饵；新增 `RodStress` 按 YellowRight 容量与鱼负载（含重量/场地冲力）在手动咬钩与自动结算时追加耐久磨损，使青竹竿在溪谷/海岸较难鱼上容易额外损坏；四语 `.lps` 各 548 键。Release Rebuild 0/0、Smoke 33 项、`check.py`、四语 548 键、`Check.exe --story-only`/`--interaction-only`/`--auto` 通过；本地包 119 文件，80,143,460 字节，DLL `0.7.4+997cd4be5c86f3c8b6cfed5eccd2df47188433f4`，SHA-256 `af98efba298ad6e4ee9454c80de223a23278ed34a9809410ab13b557ba8089c4`；2026-12-22 已干净部署到 Steam VPet（备份原 0.7.4 初版模组至 `artifacts/backup/Fisher-0.7.4-initial-steam-mod-before-revisions-20261222-151312`，119/119 文件 SHA-256 一致，`ModData/Fisher` 未触碰，已启动 VPet PID 17952，`Responding=True`；未打标签或推送），详见 [0.7.4 三次修订](docs/0.7.4/RESULTS.md#7-2026-12-22-三次修订原生鱼鱼饵门槛与钓竿梯度版本号保持-074)。
- 2026-12-22 二次修订（**版本号保持 0.7.4 / ver#704**）：面包屑低于 15 开放领取；自动钓鱼改为完成三章剧情后解锁，自定义模式允许自动钓鱼（仍需三章解锁）；咬钩播放 `fish_surface.mp3`、钓到鱼播放 `fish_caught.mp3`；天气按 3 小时时段保持且重启不变，自定义模式可在设置页/模式面板配置六种天气相对概率（Setting 持久化）；冲刺/卸力提示：剧情保留动作指引、简单/困难/自定义仅显示「冲刺/卸力」状态、噩梦隐藏文字仅用橙/青颜色与场景几何提示；自定义模式捕获标记 `Origin=Custom`，不计剧情、图鉴、接取物或销售进度（鱼可入篓/出售，存档校验兼容）；噩梦脱钩基础值 40→60、绿区回落 3→1，困难上调至候鱼 18–52 s / 基础 36 / 回落 4 / 试探上限 12 / 直咬 0.10 / 试探强度 0.18 / 浅钩 36 / 力度速度 1.28。四语 `.lps` 各 **546 键**；Release Rebuild 0/0、Smoke 33 项、`check.py`、`Simulation`/`Scan` 编译与 `Check.exe --story-only` / `--interaction-only` / `--auto` 通过；本地包 `Fisher-local-WPF.zip` 119 文件，80,142,239 字节，DLL `0.7.4+92a94653cd3ebc6e94464dd97b9b2384efe4972e`，SHA-256 `ef91a27bf83e4d9333dea90d96f54680aaf70933ccf80bcf733f076002458232`；二次修订包尚未部署 Steam VPet（线上仍为 0.7.4 初版 `5595378`），详见 [0.7.4 二次修订](docs/0.7.4/RESULTS.md#6-2026-12-22-二次修订版本号保持-074--ver704)。

- 版本与配置：工程版本升级至 `0.7.4`、清单 `ver#704`、DLL `0.7.4.0`；存档维持 `Version=2, Revision=3`，无存档迁移。
- 鱼篓扩容：初始容量降至 **30**，完成第一/二/三章依次解锁 `60 / 100 / 120`；`StoryRewardDef.BagCapacity` + `JournalRules.Capacity` 动态计算，旧存档按已完成章节即时生效；章节奖励行显示目标容量。
- 旧档鱼：`Journal.BagCount`/`Full` 排除 `Origin=Legacy`，`ModStorage.Append` 不再因满篓阻止旧档鱼记录；新增 `SettlementService.ClearLegacyFish()` / `FishingSession.ClearLegacyFish()` 原子清理鱼篓全部旧档鱼并保留图鉴历史；鱼篓面板新增「一键清理旧档鱼 ({0})」按钮；v1 迁移报告按非旧档鱼口径计算 overflow。
- 冲刺/卸力强化：`FishingRound.BehaviorWave` 输出实时波形；噩梦模式新增 `NightmareDifficulty.BehaviorPull`（普通鱼按 Rank 0–5 叠加 `1.9/1.7/1.5/1.2/1.05/1.0` 拉力缩放与 `+8/+6.5/+5/+3/+1/0` 固定冲量，拉力保底 0）与 `BehaviorPeriodScale`（Rank ≤2 0.85×、3–4 0.92×、鱼王 1.0×）。预兆提示放大并按冲刺/卸力切换橙/青配色，文案改为「冲刺！松线」「卸力！补线」；场景绘制白描边橙色感叹号/速度线与青色双层向下箭头，浮漂位移随波形变化，减少动态时停用脉冲动画。
- 四语与版本：四语 `.lps` 新增「鱼篓容量提升至 {0}」「一键清理旧档鱼 ({0})」「已清理 {0} 条旧档鱼」「没有可清理的旧档鱼」「冲刺！松线」「卸力！补线」至各 **540 键** 对齐；`package.py`、`Scan` 与 `info.lps` 同步 `0.7.4` / `ver#704`。详见 [0.7.4 验收记录](docs/0.7.4/RESULTS.md)。
- 自动化验证：Release Rebuild 0 警告 0 错误；Smoke 33 项、`docs/0.3.2/check.py`、四语 540 键逐键对齐、`Simulation`/`Check`/`Scan` 编译通过；`Check.exe --story-only`、`--interaction-only` 通过；`tools/package.py` 产出 `artifacts/build/Fisher-local-WPF.zip`（119 文件，80,137,951 字节，扫描 1/1 DLL 无阻止项，DLL `0.7.4+55953781ca241c3f9ee96e4399f8360ba7369a9c`，SHA-256 `7b7a98033f2a4784ff056c85d0ebdf98f06888c41c653c0284990cc5455e12f4`）。
- 2026-12-22 升级计划核对：仅 v1（0.5.0 及更早）迁入鱼标记 `Legacy`；0.7.1+ 的 `Manual`/`Automatic` 鱼在后续修订迁移中必须原样保留 `Origin` 与既有字段，不得视为旧档鱼。已同步至 [08 · 升级路线图](docs/08-upgrade-roadmap.md) 6.1.1/6.2/版本表/R05/发布阻断与 [12 · 剧情生态](docs/12-v071-story-ecology.md)，并在 `JournalTests` 增加 v2r3 混合来源重载断言；仅注释/测试/文档变更，不改运行逻辑、版本或已部署 0.7.4 包。
- 2026-12-22 部署：备份原 0.7.3 模组至 `artifacts/backup/Fisher-0.7.3-steam-mod-before-0.7.4-20261222-143813` 后，清空 Steam VPet `mod/1350_桌宠钓鱼日记` 并完整解压 `Fisher-local-WPF.zip`（119/119 文件 SHA-256 逐项一致，DLL `0.7.4+5595378`，`ModData/Fisher` 未触碰），已启动 Steam VPet（PID 38940，`Responding=True`）；未打标签或推送远端，真实宿主人工体验仍待验收。

## 0.7.3 · 剧情复看与噩梦强化（2026-12-22，本地实现并部署到 Steam VPet 内部试玩，未打标签、未推送）

- 版本与配置：工程版本升级至 `0.7.3`、清单 `ver#703`、DLL `0.7.3.0`；存档维持 `Version=2, Revision=3`，无存档迁移。
- 剧情复看：日记新增「复看剧情」区，只列出 `SeenEvents` 中已看过的序幕、章节开场/完结、尾声与收集品事件；复看以 `replay: true` 走独立播放路径，不调用 `MarkStoryEventSeen` / `Evaluate`、不重复发奖、不显示奖励卡片，结束/跳过后返回日记。
- 回到上一幕：剧情对话新增「上一幕」按钮，首幕禁用，随后续幕可回退并再次「继续」，首次播放与复看共用同一套行索引逻辑。
- 噩梦难度：候鱼 20–60 s、脱钩基础值 40、绿区回落 3/s、浅钩初值 40、直咬 0.08、试探强度 0.20；新增 `NightmareDifficulty`，噩梦模式下鱼种脱钩系数 `max(base, 1.25) × 1.50`（普通白条鱼 0.75→1.875），并按稀有度收窄色带（Rank0–5 `0.58/0.66/0.76/0.85/0.92/1.00`）、提高体力（`2.6/2.3/1.9/1.55/1.25/1.00`）；奖励倍率与禁止自动钓鱼不变。
- 力度条速度：新增 `FishingModeProfile.BarSpeed`，同时绑定遛鱼张力条变化与抛竿蓄力条填充速度（`Tension += dt × BarSpeed × ((held ? 26 : -32) + pull)`；`castPower = clamp((now - castStart) × BarSpeed, 0, 1)`）。模式倍率为剧情 0.90 / 简单 1.00 / 困难 1.12 / 噩梦 1.35 / 自定义 `0.90 + 0.0125 × 脱钩基础值`；模式面板与设置摘要显示「力度速度 ×」。
- 四语与版本：四语 `.lps` 新增「复看剧情」「上一幕」「开场」「力度速度」键至各 **534 键** 对齐；`package.py`、`Scan` 与 `info.lps` 同步 `0.7.3` / `ver#703`。详见 [0.7.3 验收记录](docs/0.7.3/RESULTS.md)。
- 自动化验证：Release Rebuild 0 警告 0 错误；Smoke 33 项、`docs/0.3.2/check.py`、四语 534 键逐键对齐、`Simulation`/`Check`/`Scan` 编译通过；`Check.exe --story-only`、`--story-gallery`、`--interaction-only` 全部 PASS；`tools/package.py` 产出 `artifacts/build/Fisher-local-WPF.zip`（119 文件，80,135,712 字节，扫描 1/1 DLL 无阻止项，DLL `0.7.3+6db7f36e72a206ee38b052ae8d4907302b3950b0`，SHA-256 `5de869fa250a6b47bedf08f0a681b3bf02c70208672679665d177e4e9bfa311d`）。
- 2026-12-22 部署：备份原 0.7.2 设置热修模组至 `artifacts/backup/Fisher-0.7.2-steam-mod-before-0.7.3-20261222-134244` 后，清空 Steam VPet `mod/1350_桌宠钓鱼日记` 并完整解压 `Fisher-local-WPF.zip`（119/119 文件 SHA-256 逐项一致，DLL `0.7.3+6db7f36`，`ModData/Fisher` 未触碰），已启动 Steam VPet（PID 20880，`Responding=True`）；未打标签或推送远端，真实宿主人工体验仍待验收。

## 0.7.2 · 纯 WPF 钓场（2026-12-20，本地实现并部署到 Steam VPet 内部试玩）

- 2026-12-22 修复并部署设置面板启动崩溃：`winSetting.InitializeComponent` 加载自定义候鱼时间滑块时，`Slider` 最小值强制转换提前触发 `CustomParam_Changed`，此时 `SlCustomWaitMax` 尚未赋值导致 `NullReferenceException`。现于 XAML 加载及 `InitSettings` 期间保持 `loadingSettings = true` 阻止早期保存，并在 `CustomParam_Changed` 中对两个滑块字段判空；不改版本、存档与规则。Release Rebuild 0 警告 0 错误、Smoke 全项、`docs/0.3.2/check.py` 与临时 WPF 探针构造/关闭 `winSetting` 均通过。随后以 `bebb828` 重新打包（`Fisher-local-WPF.zip` 119 文件，80,134,496 字节，SHA-256 `ee3d5b319d571c181ae06c4e332873edd10d3e6b1e5a3359ea3b797d1f34bbdc`，DLL `0.7.2+bebb828`），原 Steam 模组备份至 `artifacts/backup/Fisher-0.7.2-steam-mod-before-settings-hotfix-20261222-125249` 后干净部署至 Steam VPet `mod/1350_桌宠钓鱼日记`（119/119 文件逐项 SHA-256 一致，`ModData/Fisher` 未触碰），已启动 Steam VPet（PID 11028，`Responding=True`）；未做真实宿主内人工设置面板点击验收。已推送 `master` 与标签 `v0.7.2-settings-hotfix` 至远端。详见 [WPF.md](docs/0.7.2/WPF.md)。
- 移除浏览器、网页脚本和跨进程通信。原生绘制三场景、天气、角色、浮漂和鱼线，迁移操作面板、剧情与音效。沿用原会话、玩法、内容包协议及存档。
- [实现、性能对照、验证与回退](docs/0.7.2/WPF.md)。本地包改为 `Fisher-local-WPF.zip`（119 文件，1/1 DLL 扫描无阻止项，不含 WebView2 依赖）。
- 2026-12-20 Steam VPet 部署：基于 `d014891` 重建并生成 `Fisher-local-WPF.zip`（80,134,493 字节，SHA-256 `b212314a48d83e9eb4f921fe694dc80a04f007749716b9e142b843992df75073`，DLL `0.7.2+d014891`）；备份原 0.7.1 模组至 `artifacts/backup/Fisher-0.7.1-steam-mod-before-0.7.2-wpf-20261220-212010` 后干净解压覆盖至 `mod/1350_桌宠钓鱼日记`（119/119 文件逐项 SHA-256 一致，未改动 `ModData/Fisher`），已启动 Steam VPet（PID 18316，Responding=True）。
- 2026-12-21 文档收尾：同步 [WPF.md](docs/0.7.2/WPF.md) 的交付包来源/SHA-256/部署状态与 [HANDOFF.md](docs/HANDOFF.md) 当前版本说明，打本地标签 `v0.7.2`（未推送远端）。
- 2026-12-21 预览发布包：基于标签 `v0.7.2`（`962ffb0`）Rebuild（0 警告 0 错误）、Smoke 33 项与 `check.py` 通过后打包，归档 `artifacts/releases/Fisher-0.7.2-962ffb0-preview-WPF.zip`（119 文件，80,134,496 字节，1/1 DLL 扫描通过，DLL `0.7.2+962ffb044ab736ded4cc5a6b15152b5432ec7f28`，SHA-256 `90e6ca9e45e5c10238763ab788f0419f74b1843b284a538e7a2dcc3920bd4114`）；仅本地预览包，未替换 Steam VPet 已部署版本（仍为 `d014891` 包）。

## 0.7.2 · 钓鱼模式、脱钩、试探解耦与钓鱼音效（2026-12-20，本地实现并完成自动化验证，未部署、未打标签、未推送）

- 版本与配置：工程版本升级至 `0.7.2`、清单 `ver#702`、DLL `0.7.2.0`；存档维持 `Version=2, Revision=3`（新增模式、自定义时间与音效配置写入 `Setting.cs`，零存档迁移风险）。
- 五种钓鱼模式与时间范围：新增 `FishingMode.cs`，默认剧情模式（5–13s、脱钩基础值 0、试探 ≤1、允许自动钓鱼），补充简单（6–18s、基础值 8、试探 ≤5、允许自动钓鱼）、困难（10–30s、基础值 16、试探 ≤10、手动渔币 ×1.10 / 经验 ×1.15、禁止自动钓鱼）、噩梦（15–45s、基础值 26、试探不限、手动渔币 ×1.25 / 经验 ×1.30、禁止自动钓鱼）与自定义模式（可调候鱼区间 2–120s 与脱钩基础值 0–40、×1.00 倍率、禁止自动钓鱼）。
- 脱钩与试探解耦：新增 `UnhookMath`（综合模式基础值、绿/黄/红张力区、鱼种品质与行为、鱼重相对分位与绝对体型、竿类型 `YellowRight` 抗脱钩系数与阈值 100 判定；剧情模式恒为 0）与 `NibblePlanner`（彻底解耦鱼试探与最终咬钩，允许 0 次试探直咬，与鱼种行为/鱼饵/环境偏好嵌合）；保留提竿时机联动（前 40% 精准刺鱼获 1.5s 50% 抗脱钩缓冲，后 20% 浅钩附加初始脱钩值）。
- 音效与界面：新增 `Web/Audio/fish_surface.mp3`（1.05s DSP 合成单声破水声）与 `Web/Audio/fish_caught.mp3`（Freesound #456965 CC0 1.0 铝板琴收获音，2.40s）；更新 CSP（`media-src 'self'`）、`winSetting` 新增「模式与音效」页（支持 0–100% 步长 1% 音量调节与实时「试听」）、主界面新增顶栏模式按钮/弹窗与遛鱼脱钩风险条，四语 `.lps` 同步至 530 键 100% 对齐。
- 文案与商店介绍：润色 `StoryCatalog.cs` 122 条剧情与三阶段图鉴文案并同步四语 `.lps`、优化 `info.lps` 四语简介、产出四语 Steam 商店介绍 [docs/0.7.2/STEAM_STORE.md](docs/0.7.2/STEAM_STORE.md)（迁移前 WebView2 性能基线与低配双渲染规划已随纯 WPF 迁移清理，现行性能复测以 [docs/0.7.2/WPF.md](docs/0.7.2/WPF.md) 为准）。
- 自动化验证：Release Rebuild 0 警告 0 错误；Smoke 33 项（含新增 `ModeTests.cs`）、`Simulation`/`Check`/`Scan` 编译、JS 语法、`check.py`、`test_lake.py`、`Check.exe --interaction-only`/`--auto`/`--story-only` 全部通过；`tools/package.py` 产出 **129 文件** ZIP（SHA-256 `0ba502665f3dcf807d988e33b407e35c909dff02da74d7027c7631827651d453`），扫描 5/5 DLL 无阻止项。详见 [0.7.2 设计与验收记录](docs/0.7.2/RESULTS.md)。

## 0.7.1 · 远游渔记（2026-12-20，本地实现并部署到 Steam VPet 内部试玩构建，未上架商店、未对外发布、未打标签）

- 基于 `v0.7.0`（`70d91a8`）实现提交 `95b51b1`：工程版本升级至 `0.7.1`、清单 `ver#701`、DLL `0.7.1.0`；0.7.0 核心规则、30 鱼参数、5×30 饵表、落点/环境权重与经济公式冻结不变。
- 剧情与图鉴：新增 `Content/StoryCatalog.cs` 与 `Content/StoryEngine.cs`，落地首卷《从樱岸到灯塔》序幕与三章目标/幂等奖励（第一章唯一正常发放满耐久自动装置与 20 蚯蚓）、30 种鱼三阶段百科与区域线索底表、2% 信物独立抽取、首次出售保护引导（绝不自动解锁保护鱼）、三王历史图鉴隐藏尾声、明信片/称号/沿途拾光与外部 `reed_marsh` 夹具隔离回归；双门槛开图对齐 `vol1.ch1`/`vol1.ch2` 并清除旧 `UnlockedSites` 绕过；`Setting.TestFixture` 默认关闭（`false`）。
- 界面、四语与存档：新增顶栏「日记」弹窗（`#diaryDialog`）、三阶段图鉴、鱼篓首次出售引导与剧情演出浮层（`#storyDialog`，CSS/DOM 关键帧与静态卡片回退，遵循减少动态/高对比，预留 `storyEvent.frames` 接口）及 `storyseen` 协议校验；四语文件同步新增 210 键至 496 键 100% 对齐；存档升级为 `Version=2, Revision=3`，Rev2→Rev3 升级先写独立备份 `journal.v2r2.backup.json`，设置页新增「从 0.7.0 备份恢复」。
- 自动化验证：Release Rebuild 0 警告 0 错误（DLL `0.7.1+95b51b117c00d48588a6aed38cc0151b104e36b5`）；Smoke 全部 32 项 PASS（含新增 `tests/Smoke/StoryTests.cs`）；JS 语法、`docs/0.3.2/check.py`、`test_lake.py` 17 项、`Check.csproj`/`Scan.csproj` 编译通过；`tests/Simulation` 与 [0.7.0 模拟](docs/0.7.0/SIMULATION.md) 对比仅日期行变化（规则数值零漂移）；本地包 `artifacts/build/Fisher-local-WebView2.zip` **113 文件**、58,889,051 字节、SHA-256 `fa82c554b6934dd67cbbc226a961686d41201d12bd4059a51a55ac19806ab5db`，扫描 5/5 DLL 无阻止项（仍保留文件读写/删除中风险与 WPF 低风险提示）。详见 [0.7.1 验收记录](docs/0.7.1/RESULTS.md)。
- 2026-12-20 演出素材接入（提交 `8a188e3`）：按负责人提供的本地 `本地配置` 配置（未读取/输出配置或凭据），通过 `tools/lake.py --provider 制作工具 --protocol 美术制作` 生成 13 张 1248×832 RGB 全场景故事插画（序幕 2、三章初访/完成 6、尾声 2、信物 3），原始图保留在 `artifacts/channel-tests/story/`，提示词位于 `docs/prompts/story/`，无损重编码后放入 `VPet.Plugin.Fisher/Web/Story/`（含 `story.json` 清单）并在 `FishingWindow.StoryFrames` 接入 `storyEvent.frames`；`csproj` 与 `tools/package.py` 白名单同步。Rebuild 0/0、Smoke 32 项全通过、JS/schema 通过；包更新为 **127 文件**、80,035,093 字节、SHA-256 `451d71cec61cb6d40f479b055ff0741e07b5453df212c15bb820335b52ffe3d9`，DLL ProductVersion `0.7.1+8a188e3462e754482047c504e803329c4ead0c71`，扫描 5/5 DLL 无阻止项。
- 2026-12-20 真实 WPF/WebView2 窗口回归（经用户授权，提交 `8d70636` 新增 `--story-only`）：`--story-only`（2 次）、`--interaction-only`、`--auto`、`--hold-browser-peers`（20 次重开 `alive=[]`、`0 retained`）全部退出码 0；成功验证序幕 2 张插画加载/逐行继续/关闭、第一章初访帧加载/跳过、日记 3 章/8 目标/11 收集品与阶段 0 图鉴剪影线索，截图 `tests/UI/bin/Release/net10.0-windows/shots/story-*.png`。默认完整流程运行 4 次：3 次退出码 0、两轮均 `0 retained`；1 次退出码 1，第一轮首窗残留 1 个（`watchdog/timer disabled`、`browser disposed=True`），第二轮与随后两次完整运行均通过，记录为与 [16 窗口回收](docs/archive/16-window-lifecycle-gc.md) 同类的极低概率待跟踪偶发风险。未部署到 Steam/VPetMain；真实宿主加载、其余插画帧抽查与真人试玩待补。
- 2026-12-20 真实窗口补测与排查（提交 `178424f`）：新增 `--story-gallery`（11 事件/13 帧逐一真窗截图 `story-gallery-*.png` 并断言加载）与残留诊断钩子 `FISHER_RETENTION_PAUSE_MS`/`--retention-stress`；`--story-only` 增加未解锁章节/尾声/收集品 payload 与 DOM 隐藏断言（日记中锁定章节仅显示“未解锁”，无人物/目标/奖励/线索/回顾），同步在 `FishingWindow.BuildStory`/`game.js` 裁剪锁定内容。回归：`--story-only`、`--story-gallery`、`--interaction-only`、`--auto`、`--hold-browser-peers` 均通过；残留复现尝试 8 次 stress（160 次重开）+ 4 次默认全量（320 次重开）全部 0 残留，未抓到新堆转储，失败与 [docs/16](docs/archive/16-window-lifecycle-gc.md) 外部 UIA/焦点残留边界一致，保留待跟踪。提交 `178424f` 重新 Rebuild/包：127 文件、80,035,293 字节、SHA-256 `bd6b783f79be2fc47a0bc4610424b5100142e42fef4cb1d182f01106ef58cc73`，DLL ProductVersion `0.7.1+178424f5530285afa5e5ac07ec70906c0b90623d`。
- 2026-12-20 新封面/宣传草稿/部署（提交 `a0ab846`）：按负责人要求经本地 `本地配置` 的 **制作工具** 美术制作 生成 1024×1024 封面插画（`artifacts/channel-tests/cover/制作工具-cover-v1.png`，提示词 `docs/prompts/cover/cover_v1.txt`），裁切为 512×512 RGBA 圆角新图标替换 `1350_桌宠钓鱼日记/icon.png`（SHA-256 `d444f017...ecea7`，旧封面备份 `artifacts/backup/icon-before-0.7.1-cover.png`）。新增 [发布宣传草稿](docs/0.7.1/RELEASE_DRAFTS.md)（Steam 介绍、发布清单、宣传图文案与小黑盒预热帖）及 `docs/0.7.1/promo/` 7 张素材。Rebuild 0/0、Smoke 32 项 PASS、JS/`check.py`/`test_lake.py` 通过；包 127 文件、80,404,815 字节、SHA-256 `dc7454ec1d777396eed00885aeeea643188d0f2e5753e684d51fd9fefa116505`（归档 `artifacts/releases/Fisher-0.7.1-a0ab846-WebView2.zip`，DLL `0.7.1+a0ab846`，扫描 5/5 DLL 无阻止项）。已停止 PID 7840、备份原 113 文件 0.7.0 Steam 模组至 `artifacts/backup/Fisher-0.7.0-steam-mod-before-0.7.1-20261220-143148`，干净部署 127 文件到 Steam VPet `mod/1350_桌宠钓鱼日记` 并逐项哈希一致，重启 PID 35960（Responding=True）；未部署 VPetMain、未上架商店、未打标签。
- 2026-12-20 模组信息与最终部署（提交 `55b0e8d`、`6093d5a`、`d98454a`）：按负责人要求更新 `1350_桌宠钓鱼日记/info.lps` 模组名为**钓鱼日记**、作者为 **Evian**（四语标题 `钓鱼日记`/`Fishing Diary`/`釣魚日記`），简介改为意境化模糊表述（不含具体地点名、鱼种数量或章节数量，四语同步：“翻开一本会续写的《远游渔记》，循着水声与晨昏，在流转的水岸间静候鱼汛；看漂、收线、放线，把沿途风景与旅途印记一页页写进日记。支持手动与自动钓鱼。”），`ver#701` 保持。提交 `d98454a` 重新 Release Rebuild + 打包：127 文件、80,405,079 字节、SHA-256 `96eb36f7737c5b958ae04fabb85edf0f2711b614d403dfbe1c49d39cc018c08a`（归档 `artifacts/releases/Fisher-0.7.1-d98454a-WebView2.zip`，DLL `0.7.1+d98454a`，扫描 5/5 DLL 无阻止项）；备份当前 Steam 模组至 `artifacts/backup/Fisher-0.7.1-steam-mod-before-intro-20261220-143848`，停止 PID 3208，部署 127 文件逐项哈希一致并校验新简介/无剧透词，重启 Steam VPet（PID 39188，2026-12-20 14:38:53，Responding=True）。当前 Steam VPet 为 `d98454a` 构建；未部署 VPetMain、未上架商店、未打标签。
- 2026-12-20 中英繁日本地化（提交 `b92a5e9`、`b7b8b54`）：按负责人要求去除全部台湾繁体翻译并改为中英繁日四语（`zh-Hans`/`en`/`zh-Hant`/`ja`）；删除 `lang/zh-TW.lps`，新增 `lang/ja.lps`（496 键、键集合与简体完全一致、自然日语译名）；`info.lps` 改 `lang#ja` 并移除台湾繁体语言行；内容包 Schema 语言枚举改为 `zh-Hans`/`zh-Hant`/`en`/`ja`、`ContentSnapshot` 移除台湾繁体回退、`PackLoader` 更新 Schema 摘要、`tools/package.py` 白名单与 `PackTests` 同步；文档同步为“中英繁日”。Rebuild 0/0、Smoke 全部 32 项 PASS、`check.py`/`test_lake.py`/JS/Check/Scan 编译与 5/5 DLL 扫描通过；最终包 127 文件、80,409,126 字节、SHA-256 `db487723360c7be16e915eecb25ca24e52a5f0ff3a5b1ac4d1d6727a50cb02b7`（归档 `artifacts/releases/Fisher-0.7.1-b7b8b54-ja-WebView2.zip`，DLL `0.7.1+b7b8b54`，SHA-256 `ca20507e...07763`）。备份原 Steam 模组至 `artifacts/backup/Fisher-0.7.1-steam-mod-before-ja-20261220-144538`，停止 PID 39188，部署 127 文件逐项哈希一致（语言目录 `en.lps, ja.lps, zh-Hans.lps, zh-Hant.lps`），校验 info.lps 含 `lang#ja` 且无台湾繁体语言行，重启 Steam VPet（PID 36592，2026-12-20 14:45:42，Responding=True）。当前 Steam VPet 为 `b7b8b54` 构建；未部署 VPetMain、未上架商店、未打标签。
- 2026-12-20 小黑盒预热帖修订：按负责人要求改为无 Markdown 语法纯文本（`docs/0.7.1/xiaoheihe-post.txt`），正文预留 5 处图片插入标记；宣传重点转向“有剧情、有动画”，但不透露具体剧情内容与动画内容，配图仅保留封面、钓场、遛鱼界面、图鉴与自动钓鱼界面。新增 `docs/0.7.1/promo/xiaoheihe/` 5 张压缩 JPG（1,140,108 字节）并打包 `artifacts/releases/Fisher-0.7.1-xiaoheihe-preheat-images.zip`（1,118,738 字节）；更新 [RELEASE_DRAFTS.md](docs/0.7.1/RELEASE_DRAFTS.md) 第 2/3 节。未改游戏源码/模组包，Steam VPet 仍为 `b7b8b54` 构建。
- 未验证项与回退：真实 VPet 宿主内人工验收、商店上架/对外发布、宣传图原生 16:9 重拍与小规模真人试玩待补；4 份 `.lps` 存在旧行 CRLF 与新增行 LF 混合行尾（仅格式提示）；默认全量偶发窗口残留保留待跟踪。回退可本地 `git revert` 文档提交与 `b7b8b54 b92a5e9 ffffad3 d98454a 4a75fa9 6093d5a 55b0e8d a0ab846 178424f 8d70636 8a188e3 95b51b1` 后重编译，存档回退使用 `journal.v2r2.backup.json`，Steam 模组可用部署前备份还原。

## 0.7.0 · 内部规则冻结与经济闭环（2026-12-19–2026-12-20，内部里程碑，不对外发行，内部标签 `v0.7.0`）

- 相对 `v0.6.0`/`84146b2`：版本与清单升级到 `0.7.0`/`ver#700`；落地 `docs/12` 30 种鱼逐鱼参数、七类行为波形与 0.4 秒非颜色预兆、浅/中/深蓄力落点、5×30 饵表、环境/落点权重、5 竿 5 饵耐久与每份次数、自动装置独立槽/耐久、保底优先级、渔币/经验/等级/双门槛开图、商店/维修/免费面包屑/原子出售、Legacy 禁售与 API 1 旧包兼容默认。
- 存档升级为 `Version=2, Revision=2`，追加 `PriceAtCatch`、渔币、经验、解锁场地、竿实例耐久、装置耐久（未持有 `null` 与 `0` 区分）、分饵次数、保底、交易和回合阶段；Rev1→Rev2 先写独立 `journal.v2r1.backup.json`，冲突/失败只读，恢复入口支持 rev 备份；v1 与 Rev1 旧鱼保持 Legacy 只收藏。
- 网页新增落点圈与浅/中/深文字、将冲刺/将卸力提示、鱼篓保护/默认选择/批售确认、商店与交易确认、耐久久期预警、装备/饵料余量、自动轮数区间预览与未获装置提示；四份语言文件同步新增 83 条文案。C# 负责全部判定与报价，暂停的自动会话可在补给/腾位后由玩家确认继续。
- 新增 `tests/Smoke/RulesTests.cs`、`EconomyTests.cs`、`tests/Simulation/` 与 [0.7.0 验收记录](docs/0.7.0/RESULTS.md)、[模拟报告](docs/0.7.0/SIMULATION.md)。Release Rebuild 0 警告 0 错误；Smoke 全部通过；3,000,000 次主矩阵与 1000 新档玩家模拟完成（手动 14 组净收益全正，但自动/手动比超过 40% 的组 11/14，重量难度复跑后最高 86.1%，列为进入 0.7.1 前必须校准项）；JS 语法、`docs/0.3.2/check.py`、`test_lake.py` 17 项、`Check.exe` 编译通过（本轮未运行真实窗口 UI 测试）。
- 本地包 `artifacts/build/Fisher-local-WebView2.zip` 112 文件、58,769,075 字节、DLL `0.7.0.0`、SHA-256 `2f50ccbaad6d6718fa82c32f26d27702794c5cf8ea399c7f8b24773883dfb36b`，解包扫描 5/5 DLL 无阻止项（保留文件读写/删除中风险提示）。未推送、未移动旧标签、未打 0.7.0 标签；真实宿主与 DPI/多模组/外部包视觉验收待补。
- 2026-12-19 按用户要求部署 0.7.0 到 Steam VPet：在 HEAD `3e66106` 重新构建，Release Rebuild 0/0、Smoke 全通过、JS/schema 检查与打包扫描通过；归档 `artifacts/releases/Fisher-0.7.0-3e66106-WebView2.zip` 112 文件、58,769,062 字节、SHA-256 `5d4dac7ef4d5ab159e68830c4c7e1d1caad21189f6d243c2e3e1f43304094b85`，DLL `0.7.0+3e66106`、清单 `ver#700`；原 0.6.0 Steam 模组已备份，目标 112 文件逐项哈希一致，已重启 Steam VPet（PID 37392，Responding=True）。未部署 VPetMain，未对外发行；自动收益校准门槛仍未解决。
- 2026-12-19 修复抛出竿后落点提示残留：`Web/game.js` 落点文字与 `Web/scene.js` 预测落点圈仅在手动 `Ready` 蓄力阶段显示，抛出后立即隐藏；不改规则/存档/自动逻辑。JS 语法、schema 检查、Release Rebuild 0/0、Smoke 全通过与打包扫描 112 文件通过；归档 `artifacts/releases/Fisher-0.7.0-1da45e6-landingfix-WebView2.zip`（58,769,045 字节，SHA-256 `954dfce158c3625ecfb20b67a15f58255aaddf48a50bfbd1d386d4813c576057`），原 Steam 模组已备份并覆盖部署，重启 Steam VPet（PID 39760，Responding=True）；未运行窗口 UI 测试。
- 2026-12-19 鱼重量纳入钓鱼难度：命中目标时均匀抽重并沿用至入篓；内置鱼重量系数 `w = 0.90 + 0.20 × 克重分位`，作用于拉力、体力、色带 `k/w`、自动惩罚与鱼王阈值（外部 API 1 保持 `w=1`）；`RulesTests`/`EconomyTests`/模拟器同步更新，`SIMULATION.md` 重跑（自动/手动最高 86.1%、11/14 超 40%，校准门槛仍在）。Release Rebuild 0/0、Smoke、JS/schema、打包扫描通过；归档 `artifacts/releases/Fisher-0.7.0-b90c1f7-weight-WebView2.zip`（58,769,491 字节，SHA-256 `a636380cf3ec8988dba85e710d6c2d00519e7ff435eaca44188c2d97f4b7c3f1`），已备份并覆盖部署 Steam VPet，重启 PID 31296（Responding=True）。
- 2026-12-19 扩展接口更新：新增内容包 API 1.1 schema 与 `apiVersion b.c` 门禁（旧 `api:1`→`1.0`，过时/高版本禁止加载并在设置页标记）、外部场地 `sites[]`、鱼 `group` 与场地 `allowedGroups` 过滤、外部鱼 0.7.0 字段（行为/周期/振幅/磨损/星级/偏好/价格经验/重量难度/鱼王）、竿饵经济属性与通用免费领取；新增公开代码扩展 API 1.0（只读默认可用，`Setting.AllowExtensionWrites` 开启鱼篓/钓竿/饵料/装置事务写入，禁止同名多把叠放）；新增 [扩展接口文档](docs/15-extension-api.md)。Release Rebuild 0/0、Smoke（含 API 1.1 与代码 API 测试）、UI Check/Simulation 编译、JS/schema/17 项 lake 测试与 113 文件打包扫描通过；归档 `artifacts/releases/Fisher-0.7.0-633d52c-extension-WebView2.zip`（58,803,264 字节，SHA-256 `3fe76a95998fffeeec98b69bde31d533b5ced7cae40d7ee430284b022ed85fe9`）。**按用户要求未部署、未停止/重启 VPet。**
- 2026-12-19 补全扩展校验与代码写入并发/幂等：外部鱼每场地重量/拉力上界 `<32` 校验与整包拒绝回滚、外部王/场地 Boss 引用校验；`ExtensionWriteOptions(RequestId, ExpectedSequence)` 幂等与存档序号乐观并发校验；新增对应 Smoke 测试。归档 `artifacts/releases/Fisher-0.7.0-07618f3-extension-r2-WebView2.zip`（58,806,865 字节，SHA-256 `77b62cfeaa2c83239bf481019e61d8c4d309abe9bc73fbc6e3f47583f681cbf1`），未部署、未操作运行中的 VPet。
- 2026-12-19 测试并部署扩展版 0.7.0 到 Steam VPet：Release Rebuild 0/0、Smoke 全通过、UI Check/Simulation 编译、Simulation 实跑、JS/schema/`test_lake.py` 17 项与 113 文件打包扫描通过；归档 `artifacts/releases/Fisher-0.7.0-4e7634a-extension-r3-WebView2.zip`（58,806,867 字节，SHA-256 `765b02cedec0db3b76e576a04bfcaea0dfc4131238253102461ce597d0b99010`，DLL `0.7.0+4e7634a`）；原 112 文件模组已备份至 `artifacts/backup/Fisher-0.7.0-steam-mod-before-extension-r3-20261219-194149`，113 文件逐项哈希一致后重启 Steam VPet（PID 43144，Responding=True）；未运行窗口 UI 测试，未部署 VPetMain。
- 2026-12-19 连续距离甩杆与最近落点调整：甩杆蓄力改为 0–1 连续距离，`FishingRound.CastPower` 保存实际进度并传给前端；界面以连续变色蓄力条替换落点浅/中/深文字，浮漂和预测落点连续移动；最近落点调整为 `waterBaseX+260`，避开木栈桥甲板与支柱。Release Rebuild 0/0、Smoke（新增连续蓄力断言）、UI Check 编译、JS/schema、打包扫描 113 文件通过；归档 `artifacts/releases/Fisher-0.7.0-acfe884-continuouscharge-WebView2.zip`（58,807,238 字节，SHA-256 `7eef3858ee76f2ccb78e96971916e7ccc46c2ef862c439fad161635f252745b7`）；未部署，设置面板待确认计划。
- 2026-12-19 设置面板接入 VPet 设置下拉菜单：通过宿主 `ToolBar.AddMenuButton(MenuType.Setting, ...)` 添加“桌宠钓鱼日记 设置”入口；`winSetting` 新增蓄力百分比/颜色提示/操作提示/预测落点圈（默认关闭）/动态效果/高对比/自动默认时长与关闭窗口继续/代码扩展写入开关/恢复默认设置，并实时同步到打开的钓鱼窗口；四语补齐 16 条文案。Release Rebuild 0/0、Smoke、UI Check 编译、JS/schema、打包扫描通过；归档 `artifacts/releases/Fisher-0.7.0-aa8c741-settings-WebView2.zip`（58,812,831 字节，SHA-256 `48dbab9c4e8f253aa9966adc0ef0ce17b5419f36fb729f039e261918c6828534`）；未部署、未操作运行中的 VPet。
- 2026-12-19 部署设置面板与连续甩杆版到 Steam VPet：Release Rebuild 0/0、Smoke、UI Check 编译、JS/schema 与 113 文件打包扫描通过；归档 `artifacts/releases/Fisher-0.7.0-8f83e94-settings-r2-WebView2.zip`（58,812,827 字节，SHA-256 `efb9119908755bdd530876fcb7f26a5a94d2c9c37251b97e71f021580a2ff45f`，DLL `0.7.0+8f83e94`）；原 113 文件模组已备份至 `artifacts/backup/Fisher-0.7.0-steam-mod-before-settings-r2-20261219-212219`，113 文件逐项哈希一致后重启 Steam VPet（PID 37484，Responding=True）；未运行窗口 UI 测试，未部署 VPetMain。
- 2026-12-19 修正设置入口并参考 Demo 重排设置页：移除主工具栏 `MenuType.Setting` 入口，改由插件 `MainPlugin.Setting()` 接口从 VPet 模组设置页打开；`winSetting.xaml` 采用 Demo 风格 `PrimaryLighter` 背景、`PrimaryLight` TabControl 四页签、`Panuon.WPF.UI.Switch`、`StandardComboBoxStyle` 与 `Secondary` 按钮，保留全部设置持久化/同步逻辑。Release Rebuild 0/0、Smoke、UI Check 编译、JS/schema、113 文件扫描通过；归档 `artifacts/releases/Fisher-0.7.0-a7ceeb2-settings-style-WebView2.zip`（58,813,434 字节，SHA-256 `d2f9a3a190fb12329a2ff90980f40ca845ef768dd1f58c2c8e1979ddf09a6fe6`）；未部署、未操作运行中的 VPet。
- 2026-12-19 部署设置入口修正与 Demo 风格设置页到 Steam VPet：Release Rebuild 0/0、Smoke、UI Check 编译、JS/schema 与 113 文件打包扫描通过；归档 `artifacts/releases/Fisher-0.7.0-9f03546-settings-style-r2-WebView2.zip`（58,813,433 字节，SHA-256 `f8d5642d5eaaf7eea04494214ba8eac6b19a7bb512311ed9a22ed5ce8c8b7364`，DLL `0.7.0+9f03546`）；原 113 文件模组已备份至 `artifacts/backup/Fisher-0.7.0-steam-mod-before-settings-style-r2-20261219-213050`，113 文件逐项哈希一致后启动 Steam VPet（PID 42088，Responding=True）；未运行窗口 UI 测试，未部署 VPetMain。
- 2026-12-19 标题改名与设置菜单入口部署：窗口标题“钓鱼日记”、设置窗口标题“钓鱼日记 设置”，四语新增翻译键；保留用户对 `FisherPlugin.cs`/`FishingEntry.xaml` 的未提交修改并随包部署（`MenuMODConfig` 下“钓鱼日记”项调用 `Setting()`）；文件夹名与翻译文件名不变。Release Rebuild 0/0、Smoke、UI Check 编译、JS/schema、113 文件扫描通过；归档 `artifacts/releases/Fisher-0.7.0-0cdbc58-title-WebView2.zip`（58,813,539 字节，SHA-256 `851cd0de1934250c2a53ced36dff1eb213bec2842b159d174267a640a336751d`，DLL `0.7.0+0cdbc58`）；原模组已备份至 `artifacts/backup/Fisher-0.7.0-steam-mod-before-title-20261219-214214`，113 文件逐项哈希一致后重启 Steam VPet（PID 44444，Responding=True）；未运行窗口 UI 测试，未部署 VPetMain。
- 2026-12-19 自动化窗口回归：实际运行 `Check.exe --interaction-only`、默认完整流程（两轮 20 次重开）、`--hold-browser-peers`、`--auto` 全部通过；修复自动落地动画被 `elapsed===0` 重复状态清空的问题（`game.js`/`scene.js`），并前移 `tests/UI/Program.cs` 手动收线定时器到截图前以避免测试竞态。首次默认全量曾出现一次 `0xC000041D` 偶发退出，随后两次完整运行通过。Release Rebuild 0/0、Smoke 16 项全过、JS 语法与 `docs/0.3.2/check.py` 通过；未改核心规则，未重新打包/部署。
- 2026-12-19 0.7.1 前技术债清理（场地稳定 ID 与 API 口径）：`FishDef.Sites`/`Waters`/`FishingSession.SiteId`/解锁与鱼池查询统一使用稳定 `siteId`，移除规则层整数场地入口；内置三场保留 `slot*3+0/1/2` 天气流，外部场地按 `siteId` FNV-1a 稳定映射，重排/重装不改变语义；`scene.js` 改读 C# 输出的 `siteLayouts`（含 `id/petalCount/petalColor`），不再按 `info.site===1/2` 特判。API 口径统一为当前最高 `1.1`（`2.0` 仅预留、未实现），同步更新 `docs/12`、`docs/15`、`docs/08`、`docs/README.md`、`docs/HANDOFF.md`，并澄清自动 40% 为内部参考指标、人工验收已完成。Release Rebuild 0/0、Smoke 全通过（新增 `StableSiteIds` 与 API 2.0 拒绝回归）、Simulation 输出与既有报告一致、JS/`docs/0.3.2/check.py` 通过；未改数值/存档/版本，未打包部署；**UI 窗口回归未完成**（用户正在用电脑，已停止，待空闲复测）。
- 2026-12-20 窗口关闭残留定位与回收加固：`FishingWindow.xaml.cs` 在 `OnClosing` 提前清理窗口焦点并执行 `StopBrowser()`，`Closed` 新增 `ReleaseWindowTree()` 清除绑定与动态资源、分离根容器并将 `Notice` 自动化节点重挂至脱离窗口的容器、重置 `WindowAutomationPeer` 子级缓存；`Start()` 冷却 `Task.Delay` 改为可随关窗取消，追踪 `attachedView` 解绑全部 8 个 `CoreWebView2` 事件。`tests/UI/Program.cs` 将 `--hold-browser-peers` 扩展为同时强持有 `Browser` 与 `Notice` 节点，并保护异常日志避免 `Browser` 已释放时卡死。Release Rebuild 0/0、Smoke、JS/schema 检查通过；UI 回归 `--interaction-only`、`--auto`、`--hold-browser-peers` 及默认完整流程连续 3 次（6 轮 120 次重开）全部退出码 0、0 残留。未改规则/存档/版本，未重新打包或部署。
- 2026-12-20 0.7.0 收尾基线与 0.7.1 剧情准备：在 `70d91a8` 打内部基线标签 `v0.7.0`；Release Rebuild 0/0、Smoke 20 项全通过、JS/schema 检查与打包扫描通过，归档 `artifacts/releases/Fisher-0.7.0-3a634d5-v070final-WebView2.zip`（113 文件，58,814,698 字节，SHA-256 `f144765af719e9d9ebd15a6d3d5a8b977ab8085eb3efe3b3b2e7761815142fa4`，DLL `0.7.0+3a634d5`，清单 `ver#700`）；备份原 Steam 模组至 `artifacts/backup/Fisher-0.7.0-steam-mod-before-v070final-20261220-111138`，停止 PID 18452 并干净覆盖部署到 Steam VPet（113 文件逐项哈希一致），重启 PID 7840（Responding=True，未部署 VPetMain）。新增 [0.7.1 剧情准备稿](docs/archive/17-v071-story-prep.md)（首卷三章与尾声台本、30 鱼三阶段线索底表、稳定 ID、`reed_marsh` 测试夹具与 v2 修订 3 草案），已确认 0.7.1 默认关闭 `TestFixture`。

## 0.6.0 · 内部地基（2026-12-17，内部里程碑，未发布，内部标签 `v0.6.0`）

- 源码 `e686de6`：v2 最小存档（档头、`Inventory` + `Origin`/`Location`/`Locked`、`Codex` 历史、不写未来货币/装备/订单字段）；v1 迁移先写 `journal.v1.backup.json`，去重/冲突/缺包占位、原子替换回读、未来版本与损坏只读、滚动/v1 备份恢复并保留损坏副本。
- 鱼篓 60 格、超容量保留只限制新增、排序/锁定与默认保护、图鉴历史分离；满篓禁止手动新抛竿并暂停自动，不开放出售或货币。设置页显示只读原因、恢复入口与迁移摘要；四语同步。工程/清单 `0.6.0`/`ver#600`，API 1 与打包白名单不变。
- 自动化：Release Rebuild 0 警告 0 错误；Smoke 6 项与 `JournalTests` 全部通过；两份 JS 语法、`docs/0.3.2/check.py`、打包解包与扫描 5/5 DLL 通过（仍有文件读写/删除中风险）。验收包 `Fisher-0.6.0-e686de6-WebView2.zip`（8,899,046 字节，DLL `0.6.0.0`，ProductVersion `0.6.0+e686de6`，SHA-256 `22a85c7d059bd865baccf2b23e5ed2982f30d557eab3bbb68233c9f7d9c8c915`）。[验证与未验证项](docs/0.6.0/RESULTS.md)。
- 隔离 UI：`--interaction-only`、默认完整两轮重开、`--auto` 两次、`--hold-browser-peers` 复测（普通前台聚焦，20 次关闭残留 0）均通过；真实 VPet 宿主验收（0.5.0/0.6.0）待项目负责人执行。
- 2026-12-19 按任务要求从 `v0.6.0` 标签（`84146b2`）干净重建并部署到 Steam VPet：Release Rebuild 0/0、Smoke/存档/桌面测试、JS 与 schema 检查、打包扫描通过；包 `artifacts/releases/Fisher-0.6.0-84146b2-WebView2.zip` 112 文件 SHA-256 `d88c3f6e5fd65b77411a694b6532de91a0295002d13f9f3707a94d68e7cddfe7`，目标 112 文件逐项哈希一致，DLL `0.6.0+84146b2`；原 Steam 模组已备份，旧 PID 9544 已停止并重启 Steam VPet（PID 37492，Responding=True）。当前 0.7.0 工作区未改动、未部署。

## 0.5.0 · 自动钓鱼开发版验收（2026-12-17，内部标签 `v0.5.0`）

- 修复 `3a9d309`：钓鱼窗口关闭后 1 秒内快速重开时，等待旧 WebView2 浏览器进程收尾后再创建新控制器，避免运行时控制器创建挂起；不改变玩法、API 1、存档 v1 或自动规则。
- 本地自动化验收通过：Release 构建、Smoke、JS 语法、Schema/色带校验、隔离 UI 默认两轮各 20 次重开残留 0、`--auto` 两次、`--hold-browser-peers` 强持有节点残留 0、扫描与打包 5/5 DLL。验收包 `Fisher-0.5.0-3a9d309-WebView2.zip`（8,881,671 字节，成包 HEAD `abc9529`，SHA-256 `689a9b2b39771562ca4ba26b33c497b0cb9a2bd65df251fded412b701ba84001`）。[验证记录](docs/0.5.0/RESULTS.md)。
- 真实 VPet 宿主 DIY、重载退出、换档、数值开关、稀有文字提示与设置持久化由项目负责人自行实机验收，尚未记为通过；不对外发布。

## 版本方案修订（2026-12-17，仅文档）

- 主线改为 0.5.0 技术基线 → 0.6.0 内部地基 → 0.7.0 内部规则冻结与经济闭环 → 0.7.1 首个对外试玩（远游渔记）→ 0.8.0 → 0.9.0 → 1.0.0 → 1.1.0；0.4.x、0.5.1 保持暂缓。[路线图](docs/08-upgrade-roadmap.md)与[远游渔记专题](docs/12-v071-story-ecology.md)同步修订。
- 0.6.0 的 v2 只做最小地基，不再预写后续货币/订单字段；每次修订独立备份。旧档迁入鱼只收藏、不出售、不计订单、不换本体钱。0.7.0 一次冻结逐鱼规则、行为、浅/中/深落点、五饵资格表（面包屑保底、付费饵定向）、环境权重、耐久、饵次、自动装置与保底；修正自动装置轮数预告，不能把竿耐久直接当最多轮数。0.7.1 只加剧情、线索、双门槛和装置获取，不重写核心规则。未改源码、存档或包，工程仍为 0.5.0。

## 生图工具 · 美术制作 渠道与 P03 校样（2026-12-18，不改变游戏版本）

- `tools/lake.py` 增加 `--protocol 美术制作`（`auto` 识别 美术制作 域名或 `图像工具*` 模型）：`/images/generations` 文生图、`/images/edits` multipart `image[]` 参考图改图；每张图成功保存后随机冷却 5–10 秒。离线测试 17 项通过。
- 制作工具 生成首张 [P03 页面等待校样](docs/10-v040-action-prompts.md)：`artifacts/channel-tests/制作工具-P03.png`，透明 RGBA PNG，实际 `1248×832`（`SAVED_SIZE_MISMATCH`，不缩放）；风格、服饰和双手持竿可用，但发夹左右与参考图相反、视线/朝向偏正面、像素落点与设计稿有偏差。微调提示词后的 `制作工具-P03-v2.png` 已纠正发夹侧；继续优化后的 `制作工具-P03-v3.png` 竿尖接近设计位置且竿身更平，但朝向/视线仍偏正面，脚底偏高/底部留白仍不足，实际仍为 `1248×832`；透明边框适配候选 `制作工具-P03-v3-anchored-1536x1024.png` 已把画布补到 1536×1024 且脚底对齐 (约 385,900)，竿尖实测约 (1101,317)。已补充[P03 页面角色试接方案](docs/14-ui-art-integration.md)：采用透明画布归一化和脚点/竿尖元数据驱动渲染，不硬编码设计竿尖坐标，缺图回退单竿。未接入游戏，待负责人决定是否继续或重试。变更尚未提交。

- 最小动态与自动坐姿：新增 `P03_blink.png` 眨眼帧与 `AutoSit_0.png` / `AutoSit_1.png` 自动钓鱼坐姿动作（透明 1536×1024）；`scene.js` 自动会话显示坐姿并按新竿尖锚点接线，手动/自动互斥回退程序竿；`--interaction-only`、`--auto`、打包 53 项扫描 5/5 DLL 通过。
- 桌面 27 帧与同步接入：新增 `pet/vup.lps`、8 组 `pet/vup/Fisher*` 动作（`Fisher_Wait` 9 帧、`Fisher_Reel` 9 帧、`Fisher_Land` 5 帧、`Fisher_Miss` 4 帧，共 27 张 1024×1024 RGBA）；`Content/DesktopSequence.cs` + `DesktopActionPlayer.cs` 通过 `GraphCore.FindGraph` / `Main.Display` 驱动内置 vup 桌宠动作，支持手动投抛/等待/提竿/遛鱼/结果、自动运行等待循环、宿主抢占让出与 C 收尾，资源缺失/非 vup/非 Normal/生病自动跳过；`FishingWindow` 增加 `ActionEmitted` 事件并由 `FisherPlugin` 接入。Smoke 测试新增 `DesktopTests`；Release Rebuild 0/0、Smoke、`Check.exe --interaction-only`/`--auto`、打包 112 文件（SHA-256 `69070b4a65146e6427e1ac25a4c9963e27270abf32e77b6a9acdfa5aaafaef11`，归档 `artifacts/releases/Fisher-0.6.0-2d2e523-dirty-external-r4-WebView2.zip`，扫描 5/5 DLL）通过；显式将 Happy/Nomal/PoorCondition 三种非生病状态统一保底使用 Nomal 动作帧，宿主抢占/非 vup/生病时让出。已部署到 VPetMain 与 Steam VPet 并重启（PID 8592）。并新增外部包页面动画帧与桌面 `desktopGraph` 动作接入（`FishingWindow.SendActions`、`scene.js setPetActions`、`DesktopActionPlayer.RefreshPlan/ExternalGraph`），外部包示例 `petMode=external` 隔离 UI 回归通过，Happy/Nomal/PoorCondition 统一按 Nomal 保底。多 DPI 与多模组真实宿主抢占、外部包真实宿主视觉确认仍待人工验收；2026-12-18 负责人已确认 0.6.0 完整版真实宿主视觉效果无问题；相关改动已随 `4e39799` 本地提交（未推送）。
- 页面全量帧接入：补齐 P00–P09 24 帧 + P10 自动坐姿 2 帧，共 26 帧（1536×1024 RGBA 归一化；`P02_0` 竿尖取左侧实测 `(5,147)`；其余帧取右侧）；新增 `Web/Pet/vup/actions.js` 动作表，`scene.js` 按 C# 状态/张力选帧并保留眨眼循环、自动坐姿与单竿回退；`index.html`、csproj、`tools/package.py`、UI 测试等待条件同步。Release 构建 0 警告 0 错误；Smoke 6 项+存档迁移、docs 检查、lake 17 项测试、`Check.exe --interaction-only`、`Check.exe --auto` 通过；打包 76 文件 SHA-256 `e87de5b37b71d8c746c206516dc4f8f784cb09f18ebedf24fc5a17f89a3c45c5`，扫描 5/5 DLL 通过；归档副本 `artifacts/releases/Fisher-0.6.0-2d2e523-dirty-floatfix-WebView2.zip`。修复战斗时浮漂脱离水面及鱼线与竿尖角度不自然（浮漂落水点与帧锚点解耦；`actions.js` 增加每帧竿尖切向 `dir`，战斗鱼线沿竿尖切向弯向浮漂）。已部署到 VPetMain 与 Steam VPet 的 `mod/1350_桌宠钓鱼日记`，旧 Steam 0.2.0 备份并重启 Steam VPet（PID 46384）。真实 VPet 宿主内验收、桌面 D03/27 帧与 100%/150%/200% DPI 专项仍未验证；相关改动未提交。

## 生图工具 · 渠道与自定义样图（2026-12-13，不改变游戏版本）

- `tools/lake.py` 支持按渠道选择配置模型、火山方舟 图像工具 原生请求、多张参考图、提示词、尺寸与输出路径。`--pet` 请求 1024×1024，不缩放返回图。[用法与验证](docs/HANDOFF.md)：14 项离线测试通过，P03 真实渠道最后返回 HTTP 429，未出图。

## 规划拆分（2026-12-13，仅文档）

- 原 0.4.0、0.4.1 和 0.5.1 移入[角色动作与桌面钓鱼独立规划](docs/13-deferred-presentation.md)，暂缓实施。[主线](docs/08-upgrade-roadmap.md)由 0.5.0 直接衔接 0.6.0，保留钓场内动画与关窗续钓。

## 0.7.1 · 远游渔记（2026-12-13，仅规划）

- [首卷与后续地图设计](docs/12-v071-story-ecology.md)：按剧情和等级开图，不收地图费。补齐 30 种鱼的行为与难度、装备维修、饵料次数、自动装置和结算验收。三王只解锁首卷尾声。工程仍为 0.5.0。
- 2026-12-20 剧情准备稿更新：按负责人确认，0.7.1 允许做可跳过、可降级的剧情演出动画（仅表现层，不驱动判定，缺素材/减少动态回退静态卡片），生图统一走本地 `tools/lake.py` 的 **制作工具** 渠道（本地配置隔离、先离线 `--check`、授权后 `--test`、逐张随机冷却 5–10 秒、原始图存 `artifacts/channel-tests/story/` 并按 docs/14 归一化）。分镜清单、资源目录与降级约束见 [17 · 0.7.1 剧情准备稿](docs/archive/17-v071-story-prep.md) 第 2.7 节，并同步更新 [12](docs/12-v071-story-ecology.md)。本次仅改文档，未生成图片、未改源码/存档/版本。

## 0.5.0 · 自动钓鱼开发版（2026-12-13，未发布）

- [动画测试包](docs/0.5.0/RESULTS.md) `Fisher-0.5.0-auto-animation-WebView2.zip`：自动钓鱼跟随会话进度抛竿、咬钩、弯竿和收线，成功显示实际渔获，跑鱼空钩，重开不补播。
- [本地测试包](docs/0.5.0/RESULTS.md) `Fisher-0.5.0-test-WebView2.zip`，源码 `5284ca9`，解包复核 49 项、扫描 5/5 DLL，真实宿主待测。
- 按负责人决定跳过 0.4.x。手动与自动共享插件会话和 v1 图鉴，增加定时、暂停、关窗续钓、DIY 停止、稀有提醒和防重复结算。[验证与回退](docs/0.5.0/RESULTS.md)。

## 0.4.0 · 动作设计修订（2026-12-13，已跳过）

- [双端动作方案](docs/10-v040-action-prompts.md)：桌面等待和遛鱼用 ABC，成功和失败用 Single；页面保留十个动作键。补充成功提竿时机、宿主抢占、外部包兼容和后续验收清单。仅文档变更，未生图、开发或运行测试；当前版本仍为 `v0.3.2`。

## 0.3.2 · 已完成（2026-12-13，`v0.3.2`）

- 归档 `Fisher-0.3.2-WebView2.zip`，成包源码 `f4649dd`。修复 WebView2 自动化节点持有旧窗口的问题。强持有节点专项残留从 20 降为 0，默认两轮各 20 次均为 0。[版本包、复测与回退](docs/0.3.2/RESULTS.md)。
- 修复 Windows 普通账户无法读取测试包的问题。打包脚本在输出目录创建暂存文件并原子替换 ZIP，重新打包后内容和哈希不变。
- P1–P5：API 1 内容包、动态竿饵与色带、拒饵确认、v1 备份和卸包恢复、角色动作事件。未接入动作播放器。
- 版本包共 49 项，解包扫描 5/5 DLL，未阻止；仍有文件读写提示。`cc69d4f` 是修复前测试包，不是本次版本包。

## 工作区整理（2026-12-13，不改变游戏版本）

- 新增[项目首页](README.md)、[专题导航](docs/README.md)和[开发交接](docs/HANDOFF.md)。历史方案移入 `docs/archive/`。测试工程统一在 `tests/`；旧包移入 `artifacts/releases/`，四份哈希不变。新包在 `artifacts/build/`。
- 正式工程与测试工程构建成功，NuGet 审计源不可用（NU1900）。Smoke、3,120 组色带等设计校验通过；本地包 48 项，扫描 5/5 DLL，仍提示文件读写。未重跑窗口压测或实机加载。

## 0.3.2 · 接口设计稿（2026-12-13，未发布）

- 已改：主工程三色条和四语提示，绿色最佳、黄色有效、红色危险。基准宽度和张力计算未改。`5b3089f`。
- 已设计：[四类内容包、难度与拒饵规则](docs/11-v032-content-api.md)、[示例](docs/0.3.2/example/pack.json)、[Schema](docs/0.3.2/pack.schema.json)。仅文档与参考校验，尚不能把内容包安装进游戏。
- 后续：[路线图](docs/08-upgrade-roadmap.md)、[默认角色与外部角色动作约定](docs/10-v040-action-prompts.md)。

## 0.3.1 · 测试基线（2026-12-13）

- 首个本地提交 `2b3c71c`，标签 `v0.3.1-test`。窗口回收偶发未通过，[复测记录](docs/archive/09-v031-stability.md)。建档前的过程见[历史资料](docs/archive/)。

## 回档与维护

- 每次按单一功能或修复提交，写明意图、验证结果和遗留问题。设计稿与发布版分开标记，只有通过发布验收的版本才打 `vX.Y.Z` 正式标签。默认本地维护，不自动推送。
- 查看历史：`git log --oneline --decorate --graph`。比较基线：`git diff v0.3.1-test..HEAD -- VPet.Plugin.Fisher`。
- 最安全的只读回看：`git archive --format=zip -o ../Fisher-source-031.zip v0.3.1-test`。这是源码快照，不是可安装包。需要开发时先保存未提交工作，再用 `git switch -c recovery/031 v0.3.1-test` 创建回退分支；用 `git switch master` 返回。撤销单个已提交改动优先 `git revert <提交号>`，不重写历史。
- Git 不跟踪安装包、构建输出、浏览器缓存、凭据与玩家存档。切换源码不会恢复这些文件。回退游戏前备份 `ModData/Fisher`，使用相应版本的完整包，不能只替换 DLL。
