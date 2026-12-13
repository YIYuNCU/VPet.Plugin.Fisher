# Fisher 开发记录

## 0.3.2 · 本地测试版（2026-12-13，未发布）

- 源码修复 WebView2 自动化节点保留旧窗口的问题。强持有节点专项残留从 20 降为 0，默认两轮各 20 次均为 0。未更新下述 ZIP。[复测与回退](docs/0.3.2/RESULTS.md)。
- 修复 Windows 普通账户无法读取测试包的问题。打包脚本在输出目录创建暂存文件并原子替换 ZIP，重新打包后内容和哈希不变。
- P1–P5：API 1 内容包、动态竿饵与色带、拒饵确认、v1 备份和卸包恢复、角色动作事件。未接入动作播放器。
- `cc69d4f` 对应测试包 49 项，解包扫描 5/5 DLL，未阻止；仍有文件读写提示。窗口回收复测未通过，尚未真实宿主验收。[提交、命令、哈希与回退](docs/0.3.2/RESULTS.md)。

## 工作区整理（2026-12-13，不改变游戏版本）

- 新增[项目首页](README.md)、[专题导航](docs/README.md)和[开发交接](docs/HANDOFF.md)。历史方案移入 `docs/archive/`。测试工程统一在 `tests/`；旧包移入 `artifacts/releases/`，四份哈希不变。新包在 `artifacts/build/`。
- 正式工程与测试工程构建成功，NuGet 审计源不可用（NU1900）。Smoke、3,120 组色带等设计校验通过；本地包 48 项，扫描 5/5 DLL，仍提示文件读写。未重跑窗口压测或实机加载。

## 0.3.2 · 接口设计稿（2026-12-13，未发布）

- 已改：主工程三色条和四语提示，绿色最佳、黄色有效、红色危险。基准宽度和张力计算未改。`5b3089f`。
- 已设计：[四类内容包、难度与拒饵规则](docs/11-v032-content-api.md)、[示例](docs/0.3.2/example/pack.json)、[Schema](docs/0.3.2/pack.schema.json)。仅文档与参考校验，尚不能把内容包安装进游戏。
- 后续：[路线图](docs/08-upgrade-roadmap.md)、[默认角色与外部角色动作约定](docs/10-v040-action-prompts.md)。

## 0.3.1 · 测试基线（2026-12-13）

- 首个本地提交 `2b3c71c`，标签 `v0.3.1-test`。窗口回收偶发未通过，[复测记录](docs/09-v031-stability.md)。建档前的过程见[历史资料](docs/archive/)。

## 回档与维护

- 每次按单一功能或修复提交，写明意图、验证结果和遗留问题。设计稿与发布版分开标记，只有通过发布验收的版本才打 `vX.Y.Z` 正式标签。默认本地维护，不自动推送。
- 查看历史：`git log --oneline --decorate --graph`。比较基线：`git diff v0.3.1-test..HEAD -- VPet.Plugin.Fisher`。
- 最安全的只读回看：`git archive --format=zip -o ../Fisher-source-031.zip v0.3.1-test`。这是源码快照，不是可安装包。需要开发时先保存未提交工作，再用 `git switch -c recovery/031 v0.3.1-test` 创建回退分支；用 `git switch master` 返回。撤销单个已提交改动优先 `git revert <提交号>`，不重写历史。
- Git 不跟踪安装包、构建输出、浏览器缓存、凭据与玩家存档。切换源码不会恢复这些文件。回退游戏前备份 `ModData/Fisher`，使用相应版本的完整包，不能只替换 DLL。
