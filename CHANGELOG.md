# Fisher 开发记录

## 0.3.2 · 接口设计稿（2026-12-13，未发布）

- 已改：主工程三色条和四语提示，绿色最佳、黄色有效、红色危险。基准宽度和张力计算未改。`5b3089f`。
- 已设计：[四类内容包、难度与拒饵规则](docs/11-v032-content-api.md)、[示例](docs/0.3.2/example/pack.json)、[Schema](docs/0.3.2/pack.schema.json)。仅文档与参考校验，尚不能把内容包安装进游戏。
- 后续：[路线图](docs/08-upgrade-roadmap.md)、[默认角色与外部角色动作约定](docs/10-v040-action-prompts.md)。

## 0.3.1 · 测试基线（2026-12-13）

- 首个本地提交 `2b3c71c`，标签 `v0.3.1-test`。窗口回收偶发未通过，[复测记录](docs/09-v031-stability.md)。早于本次建档的开发过程见 `docs/01` 至 `docs/08` 对应文件，不伪造历史提交。

## 回档与维护

- 每次按单一功能或修复提交，写明意图、验证结果和遗留问题。设计稿与发布版分开标记，只有通过发布验收的版本才打 `vX.Y.Z` 正式标签。默认本地维护，不自动推送。
- 查看历史：`git log --oneline --decorate --graph`。比较基线：`git diff v0.3.1-test..HEAD -- VPet.Plugin.Fisher`。
- 最安全的只读回看：`git archive --format=zip -o ../Fisher-source-031.zip v0.3.1-test`。这是源码快照，不是可安装包。需要开发时先保存未提交工作，再用 `git switch -c recovery/031 v0.3.1-test` 创建回退分支；用 `git switch master` 返回。撤销单个已提交改动优先 `git revert <提交号>`，不重写历史。
- Git 不跟踪安装包、构建输出、浏览器缓存、凭据与玩家存档。切换源码不会恢复这些文件。回退游戏前备份 `ModData/Fisher`，使用相应版本的完整包，不能只替换 DLL。
