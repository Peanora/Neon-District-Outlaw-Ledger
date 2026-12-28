# 霓虹街区：法外账本 · V2.2

在港湾接下合约，穿过有路障的街区，再到安全屋查账。警戒等级会改变巡逻密度和黑市手续费。你可以在 F9 总账里追溯每笔交易。

[正式源码](https://github.com/Peanora/Neon-District-Outlaw-Ledger/tree/v2.2.0) · [视频与发布说明](https://github.com/Peanora/Neon-District-Outlaw-Ledger/releases/tag/v2.2.0) · [V2.1 → V2.2 的源码差异](https://github.com/Peanora/Neon-District-Outlaw-Ledger/compare/v2.1.0...v2.2.0) · [HANSER 交付记录](https://github.com/Peanora/HANSER/tree/main/docs/showcase/V2.2)

| [▶ 人物战斗 · 14.5 秒](https://github.com/Peanora/Neon-District-Outlaw-Ledger/releases/download/v2.2.0/V2.2-combat.mp4) | [▶ 驾驶交易 · 21.4 秒](https://github.com/Peanora/Neon-District-Outlaw-Ledger/releases/download/v2.2.0/V2.2-driving.mp4) |
| --- | --- |
| [![冲刺、起跳与射击](docs/combat.gif)](https://github.com/Peanora/Neon-District-Outlaw-Ledger/releases/download/v2.2.0/V2.2-combat.mp4) | [![轿车驶入雨夜街区](docs/driving.gif)](https://github.com/Peanora/Neon-District-Outlaw-Ledger/releases/download/v2.2.0/V2.2-driving.mp4) |
| 冲刺起跳、横移射击，弹匣从 30 发降到 18 发，换弹后回到 30 发。 | 购车出库、雨夜驾驶、刹停后按 F9，核对购车款和余额。 |

点击动图下载完整 MP4。两段均在 Unity PlayMode 中运行正式版场景，通过模拟键鼠输入录制。视频为 1080p、30 帧、无声，顶部操作提示和金额标注为后期添加。

## 跟着视频试玩

1. 新建游戏。用 **WASD** 移动，鼠标环视，**Shift** 冲刺，空格跳跃。按住右键瞄准，左键开火，**R** 换弹。
2. 按 **G** 进入车库。选择银行付款，购入轿车并选定出库。按 **Esc** 返回，走到车旁按 **E** 上车。
3. 用 **W** 加速，**A / D** 转向，空格拉手刹。**F6** 切换黄昏与雨夜，**M** 查看地图和合约。
4. 停车后按 **F9** 展开总账。视频从新档开始，银行余额 ¥12,000，现金 ¥2,500。轿车扣了 ¥7,840，银行还剩 ¥4,160。加上未动用的现金，实有资金 ¥6,660，与初始资金减去支出一致。

## 从 V1 到 V2.2

| 版本 | 玩法与工程变化 |
| --- | --- |
| [V1](https://github.com/Peanora/Neon-District-Outlaw-Ledger/tree/v1.0.0) | 第三人称移动、载具、合约和复式总账 |
| [V2](https://github.com/Peanora/Neon-District-Outlaw-Ledger/compare/v1.0.0...v2.0.0) | 警戒等级、动态费用、车库劫案 |
| [V2.1](https://github.com/Peanora/Neon-District-Outlaw-Ledger/compare/v2.0.0...v2.1.0) | 沿街建筑、天际线与环境光照 |
| [V2.2](https://github.com/Peanora/Neon-District-Outlaw-Ledger/compare/v2.1.0...v2.2.0) | 程序化步态、武器反馈、跟随镜头和驾驶提示，修复车位冲突并复验 V2.1 存档 |

## 源码与验证

工程使用 Unity 6000.6.5f1 和 URP，入口为 `Assets/Scenes/NeonDistrict.unity`。构建依赖独立挂载的 `Assets/ExternalAssets/Realistic/`，可参考[素材清单](docs/ASSET_GUIDE.md)。公开内容包括源码与演示视频，外部素材和 Windows 安装包未随仓库分发。单独克隆无法完整重建原画面。旧档测试还需要独立采集的 V2.1 存档和校验凭据。

`v2.2.0` 对应公开快照 `0c9152c9`，与 HANSER 验收候选 `58260a98` 的 Git 文件树一致。主分支另附本页和动图。最终 Unity 测试通过 113 项，含 EditMode 81 项和 PlayMode 32 项。[验收记录](https://github.com/Peanora/HANSER/tree/main/docs/showcase/V2.2/evidence)另列早期未判定项、需求映射缺口和 Windows 启动验证范围。
