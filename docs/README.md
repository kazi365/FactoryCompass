# 开发文档

玩家说明在[仓库首页](../README.md)，测试怎么跑见 [test](../test/README.md)，AI 代理先读 [AGENTS.md](../AGENTS.md)。

## 现在要用的

| 文档 | 内容 |
| --- | --- |
| [InGame](InGame.md) | 这一版的实机清单和每条的结果，最多 10 条 |
| [KnownLimits](KnownLimits.md) | 已知的弱点：产品、实际和目标产量、原因 |
| [UiRefresh](UiRefresh.md) | 0.4.4 以来的界面、直接建造、施工跟进、按纬度出图和大图，附 29 条实机核验清单 |
| [FactoryLocator](FactoryLocator.md) | 设备定位和工厂诊断，附实机核验清单 |
| [UnifiedProduction](UnifiedProduction.md) | 统一生产规划和超市混接的验收，设计见 [UnifiedProductionPlan](UnifiedProductionPlan.md) |
| [NativePreflight](NativePreflight.md) | 怎样在游戏里批量检查蓝图能不能放 |
| [Benchmark](Benchmark.md) | 168 个固定场景的跑法，以及各版本的对照数据 |

## 早期版本的记录

| 文档 | 内容 |
| --- | --- |
| [MatrixEngine](MatrixEngine.md) | 0.4.0 紧凑矩阵的设计和验证 |
| [OfflinePlayerChecks](OfflinePlayerChecks.md) | 0.4.0 用玩家存档条件做的复核 |
| [Refinements](Refinements.md) | 0.3.6 起的成图精化和施工优先 |
| [DeliveryAudit](DeliveryAudit.md) | 断料、恢复和跨页运输的试算 |
| [LayoutTesting](LayoutTesting.md) | 0.3.1 起的布局回归 |
| [PackedLayouts](PackedLayouts.md) | 二维工序混排的中间结果 |
| [PowerAndMonitoring](PowerAndMonitoring.md) | 0.3.2 的发电、监测、矿产和蓝图库 |

这些记录里提到的 LayoutStats、PortAudit、LineAcceptance 等分析脚本已经移除，需要时从标签 `v0.4.4` 的 `test/` 目录取回。
