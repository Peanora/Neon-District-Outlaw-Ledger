# 霓虹街区：法外账本

在港湾接下一份合约，开车穿过路障，再回到安全屋核对账本。街区警戒会改变巡逻密度和黑市手续费。

**[下载 Windows x64 试玩包](https://github.com/Peanora/Neon-District-Outlaw-Ledger/releases/download/v2.2.0/Windows.zip)** · [版本说明与校验值](https://github.com/Peanora/Neon-District-Outlaw-Ledger/releases/tag/v2.2.0) · [查看四个版本](https://github.com/Peanora/Neon-District-Outlaw-Ledger/tags)

![V2.2 雨夜驾驶](docs/driving.png)

## 第一次进入街区

1. 完整解压 Windows.zip，在解压目录运行 `Game.exe`，保留同级的 `Game_Data` 和运行库。
2. 选择新游戏并关闭引导。用 WASD 移动，鼠标转动视角，按 M 打开战术地图查看合约。
3. 关闭地图，靠近车辆按 E 上车，按 W 前进。按 F6 对比黄昏和雨夜。
4. 用 G 查看车库，Tab 打开洗钱终端，F9 核对总账。

## 版本与源码

本仓库按 HANSER 的交付归档导入四份 Unity 工程快照。标签保留各版受 Git 跟踪的文件，导入提交说明列出原始候选提交和运行编号。主分支另附本页与截图。

| 版本 | 重点 |
| --- | --- |
| [V1](https://github.com/Peanora/Neon-District-Outlaw-Ledger/tree/v1.0.0) | 第三人称移动、载具、合约和复式总账 |
| [V2](https://github.com/Peanora/Neon-District-Outlaw-Ledger/compare/v1.0.0...v2.0.0) | 警戒等级、动态费用、车库劫案 |
| [V2.1](https://github.com/Peanora/Neon-District-Outlaw-Ledger/compare/v2.0.0...v2.1.0) | 街区密度、天际线与环境光照 |
| [V2.2](https://github.com/Peanora/Neon-District-Outlaw-Ledger/compare/v2.1.0...v2.2.0) | 角色动作、射击反馈、驾驶与中文界面 |

工程使用 Unity 6000.6.5f1（URP），场景入口为 `Assets/Scenes/NeonDistrict.unity`。构建和测试依赖独立挂载的 `Assets/ExternalAssets/Realistic/`，[素材清单](docs/ASSET_GUIDE.md)列出了部分路径。仓库不分发外部素材源文件，单独克隆无法完整重建原画面。试玩请使用上方 Windows 包。
