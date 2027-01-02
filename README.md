# 霓虹街区：法外账本 · V2.3 暗线追踪

在港湾接下合约，穿行在行人、社会车流与巡逻警车交织的霓虹街区，驾车尾随神秘交易目标并在雇主与敌对势力之间做出抉择。警戒等级会影响街道生态与黑市手续费，脱离视野后可通过换车、进掩体或绕行摆脱追捕，并在 F9 总账中核对每一笔收支。

[V2.3 正式源码](https://github.com/Peanora/Neon-District-Outlaw-Ledger/tree/v2.3.0) · [V2.2 → V2.3 源码差异](https://github.com/Peanora/Neon-District-Outlaw-Ledger/compare/v2.2.0...v2.3.0) · [V1 → V2.3 演进总览](https://github.com/Peanora/Neon-District-Outlaw-Ledger/compare/v1.0.0...v2.3.0) · [HANSER V2.3 交付记录](https://github.com/Peanora/HANSER/tree/main/docs/showcase/V2.3)

## V2.3 实机画面（暗线追踪与动态追捕）

| 暗线追踪 · 街道生态与实时战术小地图 | 动态追捕 · 警情态势、路障与搜索区 |
| --- | --- |
| ![暗线追踪实机画面](docs/v23_shadow_trail.png) | ![动态追捕与战术小地图](docs/v23_pursuit_minimap.png) |
| 正式场景中运行行人、社会车辆与「暗线追踪」多阶段合约，右下角实时展示自适应战术小地图与动态导航。 | 高警戒与追捕状态下联动警方拦截、末次位置搜索区、路障与三途径脱战机制。 |

### V2.2 实机演示（延续继承）

| [▶ 人物战斗 · 14.5 秒](https://github.com/Peanora/Neon-District-Outlaw-Ledger/releases/download/v2.2.0/V2.2-combat.mp4) | [▶ 驾驶交易 · 21.4 秒](https://github.com/Peanora/Neon-District-Outlaw-Ledger/releases/download/v2.2.0/V2.2-driving.mp4) |
| --- | --- |
| [![冲刺、起跳与射击](docs/combat.gif)](https://github.com/Peanora/Neon-District-Outlaw-Ledger/releases/download/v2.2.0/V2.2-combat.mp4) | [![轿车驶入雨夜街区](docs/driving.gif)](https://github.com/Peanora/Neon-District-Outlaw-Ledger/releases/download/v2.2.0/V2.2-driving.mp4) |
| 冲刺起跳、横移射击，弹匣从 30 发降到 18 发，换弹后回到 30 发。 | 购车出库、雨夜驾驶、刹停后按 F9，核对购车款和余额。 |

点击动图可下载 V2.2 完整 MP4（1080p / 30 帧 / 无声，Unity PlayMode 正式场景模拟键鼠录制，顶部标注为后期添加）。

## 快速试玩操作

1. **基础移动与战斗**：新建或读取旧档后，用 **WASD** 移动、鼠标环视、**Shift** 冲刺、空格跳跃；右键瞄准、左键开火、**R** 换弹。开火或高速冲撞会触发周边街道行人惊慌逃离。
2. **载具与车库**：按 **G** 打开车库购车出库，**Esc** 返回后在车旁按 **E** 上下车；**W/S** 加减速、**A/D** 转向、空格手刹，**F6** 切换晴朗黄昏与霓虹雨夜。
3. **暗线追踪与追捕脱战**：按 **M** 打开战术地图接取「暗线追踪」，驾车保持安全距离尾随目标（过近触发怀疑与反跟踪，过远触发跟丢倒计时），隐蔽调查获取情报后选择交付雇主或出售给敌对势力；触发通缉后可借助实时小地图观察警车、搜索圈与路障，通过换车、进入街区掩体或绕行搜索区脱战。
4. **总账核验**：按 **F9** 随时展开复式总账，核对现金、银行、黑钱、托管与分支声望带来的后续交易价格变化。

## 从 V1 到 V2.3

| 版本 | 玩法与工程变化 | 最终 Unity 测试 |
| --- | --- | ---: |
| [V1](https://github.com/Peanora/Neon-District-Outlaw-Ledger/tree/v1.0.0) | 第三人称移动、载具、合约和复式总账 | 33/33（Edit 24 · Play 9） |
| [V2](https://github.com/Peanora/Neon-District-Outlaw-Ledger/compare/v1.0.0...v2.0.0) | 警戒等级、动态费用、车库劫案 | 57/57（Edit 40 · Play 17） |
| [V2.1](https://github.com/Peanora/Neon-District-Outlaw-Ledger/compare/v2.0.0...v2.1.0) | 沿街建筑、天际线与环境光照 | 69/69（Edit 51 · Play 18） |
| [V2.2](https://github.com/Peanora/Neon-District-Outlaw-Ledger/compare/v2.1.0...v2.2.0) | 程序化步态、武器反馈、跟随镜头和驾驶提示，修复车位冲突并复验 V2.1 存档 | 113/113（Edit 81 · Play 32） |
| [V2.3](https://github.com/Peanora/Neon-District-Outlaw-Ledger/compare/v2.2.0...v2.3.0) | 城市动态生态、分支合约「暗线追踪」、定向警方追捕与三途径脱战、自适应战术小地图及 V2.2 存档兼容 | 142/142（Edit 90 · Play 52） |

## 工程交付与迭代口径

本仓库五个版本（V1 至 V2.3）均由 **HANSER** 在隔离 Git 工作树中自主完成设计、多 Agent 并发编码、自动返工与受控验收，均取得 `L2_ENGINEERING` 工程验收通过回执、4 席独立代码审查零阻塞放行及 Windows x64 独立构建首帧渲染验证——全过程**未由人工手写修改游戏候选源码，亦未放宽既有测试断言**。

同时如实说明实际研发过程：五个版本均为真实工程环境下的**多轮自动返工与受控断点续跑交付**，并非单次零中断的一镜到底跑通。各版推进过程中均经历了多轮自动测试修复，且部分版本包含模型额度暂停、本机宿主排障或平台侧编排/门禁缺陷修复后从检查点继续执行（例如 V2.2 包含约 3 小时 43 分的额度暂停与宿主排障；V2.3 在运行期间修复了平台侧阶段门禁与宿主误判后从检查点续跑，最终连续 54 分钟一次通过全套 142 项测试、4 席审查与 Windows 打包）。完整运行编号、调用统计、过程节点与可核验 SHA-256 证据见 [HANSER 五版案例库](https://github.com/Peanora/HANSER/tree/main/docs/showcase)。

## 源码与验证

工程使用 Unity 6000.6.5f1 和 URP，入口为 `Assets/Scenes/NeonDistrict.unity`。构建依赖独立挂载的 `Assets/ExternalAssets/Realistic/`，可参考 [素材清单](docs/ASSET_GUIDE.md)。公开内容包括源码与实机素材，外部第三方美术资产和 Windows 安装包未随仓库分发；单独克隆无法完整重建原画面。旧档回归测试另依赖历史版本存档样本。

`v2.3.0` 对应公开快照 `3ffcf98f`，与 HANSER 验收候选 `cf8e96f8` 的 Git 文件树（`3c269aa1`）完全一致。主分支另附本页与演示图。V2.3 最终 Unity 测试通过 **142 项**（EditMode 90/90、PlayMode 52/52，0 失败、0 跳过），MCP 宿主检查 3/3，5 条运行时证明流程（`EXP-01`–`EXP-05`）全部通过。详见 [V2.3 验收证据](https://github.com/Peanora/HANSER/tree/main/docs/showcase/V2.3/evidence) 与 [送审核对表](https://github.com/Peanora/HANSER/blob/main/docs/showcase/REVIEW.md)。
