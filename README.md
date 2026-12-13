# 桌宠钓鱼日记 · Fisher

在 VPet 的 DIY 菜单打开钓鱼窗口，选场地和鱼饵，抛竿后等鱼真正咬钩。收线时控制指针，尽量留在绿色区，黄色仍然有效，红色有脱钩或断线风险。钓到的鱼会记入图鉴。

**想看进度？** 看下表。**要接手开发？** 从 [执行与交接指南](docs/HANDOFF.md) 开始。所有设计、验收记录和美术资料见 [文档导航](docs/README.md)。

| 版本 | 目前能用什么 |
| --- | --- |
| 0.3.1 测试包 | 三处场地、30 种鱼、三种饵、时间天气与潮汐、手动钓鱼、图鉴和重量记录。反复开关窗口仍有偶发残留。 |
| 0.3.2 本地测试版 | 支持外部鱼、竿、饵和角色动作协议，动态色带、拒饵预警、缺包记录恢复。源码已通过[窗口回收隔离复测](docs/0.3.2/RESULTS.md)，现有 ZIP 未含此修复，尚未正式发布。 |
| 0.4.0 设计 | 默认桌宠在桌面和钓鱼页面分别表演钓鱼动作。尚未接入。 |

![迁移时的三场与图鉴预览，颜色以当前源码为准](docs/images/07-overview.png)

## 试玩和回退

1. 使用装有 WebView2 运行时的 Windows 和 VPet。本地 0.3.2 包为 `artifacts/build/Fisher-local-WebView2.zip`，旧版保留在 `artifacts/releases/`，不随 Git 分发。新克隆按[构建指南](docs/HANDOFF.md)生成本地包。
2. 退出 VPet，备份原模组和 `ModData/Fisher`。将解压出的整个 `1350_桌宠钓鱼日记` 文件夹放入 VPet 的 `mod` 目录，替换旧版，不覆盖玩家数据。重启后从 DIY 菜单进入。
3. 可选内容放入 `ModData/Fisher/Packs/<包ID>/`，含 `pack.json` 和 `assets/`，在插件设置刷新。示例不附带 PNG，测试包默认仍为 30 种鱼。
4. 如遇加载阻止，记录检测报告，不绕过检查。退回旧版先另存最新进度，再恢复 `journal.pre-0.3.2.json` 为 `journal.json` 或使用升级前备份，并换回完整旧包。源码回档见 [开发记录](CHANGELOG.md)。

## 目录

| 位置 | 用途 |
| --- | --- |
| [VPet.Plugin.Fisher](VPet.Plugin.Fisher/) | 唯一正式工程。修改这里的 `Web/` 和 `Art/`，不要改构建复制出来的 `plugin/`。 |
| [tests](tests/) | `Smoke` 玩法和存档，`UI` 当前窗口，`Scan` 宿主检查，`Prototype` 旧样板。 |
| [docs](docs/README.md) | 现行规格、任务交接、历史设计与图像资料。 |
| [art-src](art-src/) · [tools](tools/) | 美术源文件、绘制和打包脚本。普通构建无需生图。 |
| `artifacts/` | 本机文件。`releases/` 保留历史包，`build/` 放可重复生成的本地包。 |
