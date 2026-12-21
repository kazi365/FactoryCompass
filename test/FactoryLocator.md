# FactoryCompass 0.4.1 定位与诊断验收记录

基线为 `72154b9`。使用 PowerShell 7 和 .NET Framework 4 的 C# 编译器离线检查，运行入口见 [README](../README.md#测试与打包)。本次没有启动游戏、写入玩家存档或更换已安装的插件。

## 改动与对应检查

| 项目 | 文件 | 离线证据 |
| --- | --- | --- |
| P1 建造与读档 | `src/Core/Assistant.cs`、`src/UI/Generator.cs`、`src/Monitor/PlacedSites.cs`、`ShopSiteRuntime.cs`、`ShopSites.cs` | 调用游戏组件的建成、拆除和摧毁事件，覆盖取消预建、跨读档建造、校验中建成、编号复用、原型和坐标变化、同帧多份、另存、同一设施编号跨存档、损坏记录拒读 |
| P1 超市卡片 | `src/Monitor/ShopStock.cs`、`src/UI/ShopLocationView.cs` | 空箱可定位，按站点排除邻近同物品仓库和物流塔，单箱多格及同品多箱合计，多个站点之间隔离，拆后重新计算中心和范围 |
| P2 产线与取货 | `src/Monitor/FactoryLocations.cs`、`LocationGroups.cs`、`src/UI/LocationView.cs`、`SiteGlobe.cs`、`View.cs` | 48 台连续设备、50 米边界、51 米分离、不同星球及配方、运行台数、球面中心、实产排序、箱群和单塔、需求槽末位、库存清空、稀疏大池分帧 |
| P2 计数 | 同上 | 预热、完整一分钟、窗口边界插值、实测零产、额外周期、回流扣除、计数回退、离开超过一分钟和实体编号复用 |
| P3 诊断 | `src/Monitor/DiagnosticClosedLoop.cs`、`DiagnosticPriority.cs`、`Diagnostics.cs`、`PlanetReport.cs`、`src/UI/DiagnosticSummary.cs`、`DiagnosticView.cs` | 持续和暂态、部分和全线积货、等料与缺矩阵、联产少产量、上下游与物流合并去重、影响排序、暂停及新旧采样隔离 |
| P4 设计 | [docs/UnifiedProductionPlan.md](../docs/UnifiedProductionPlan.md) | 仅提交方案。统一清单、双目标、共享设置及返回栈等待确认 |
| P5 测试与说明 | `test/DiagnosticClosedLoopChecks.ps1`、`DiagnosticClosedLoopTests.cs`、`FactoryLocatorTests.cs`、`UiChecks.ps1`、`test/FactoryLocator.md`、`README.md` | 事件夹具、临时文件、聚类和诊断断言，检查重绘方法不会直接遍历池、调用排名或库存扫描，只保留一个「查看全部」 |

## 结果

| 检查 | 结果 |
| --- | --- |
| `build.ps1 -Public` 与 `public/inspect-plugin.ps1` | 通过，`/warn:4 /warnaserror+`，0.4.1 手动渠道程序集 |
| `DiagnosticClosedLoopChecks.ps1` | 106 个断言通过。使用真实组件结构和事件，模拟玩家、目录、时钟、帧号和副本序号，使用临时站点文件 |
| `LineMeterChecks.ps1` | 17 项周期计数检查通过 |
| `UiChecks.ps1` | 133 个源文件、4,764 个几何参数、23 个页面通过规则检查 |
| `ShopWorkbenchChecks.ps1` | 工作台布局规则、回调、六种路线、状态恢复和四次模式往返通过 |
| 额外回归 | 28 项任务全部退出成功，包含上表诊断、UI 和超市工作台三项。固定带爪 144/144，结构 8/8，早期产线 336 组无失败，分拣器容量 22 例含 21,600 秒满供和净供，超市设备与订单 20 例通过 |

28 项任务覆盖通用验证、优化、模块供料、几何、入口、早期矩阵、特殊供料、钢材、蓝图升级、紧凑矩阵、电厂、早期供料、拓扑、资源勘探、复核、诊断、目录、UI、更新文件、Python 单元测试、超市工作台、三组既有蓝图统计、分拣器容量、超市设备及两组基准。产线与超市的布局、配产源文件没有改动。

## 留给游戏内核验的场景

1. 从超市工作台、蓝图库和继续建造入口分别落图。拖拽多份、取消部分预建、施工中保存退出，重新载入后核对每座超市。再测试另存、自动存档、拆除和被敌人摧毁。确认实际预建参数、事件时序和成品箱过滤与夹具一致。
2. 在两颗星球分别建超市。切换卡片，核对本地距离、星际距离和坐标。取空成品箱后检查缺货与箱子标记。跨星导航中拆除目标，到达后检查失效处理。
3. 选择含多排同配方设备的工厂。持续观察至少一个游戏分钟，逐台对照启停、周期计数和实际产物。无独立累计计数的矿机、射线接收站和采集站只展示状态，不按整星统计推算单条线产量。
4. 让全部生产设备堵塞，再让一台恢复或安排下游等料。检查前三项、说明和库存地图更新。在 904×588 窗口实测焦点、翻页、鼠标拖动、缩放、文字及返回路径。
5. 在大型存档记录主线程帧耗。2 毫秒是分帧任务共享的调度预算。离线验证了过期让出、空槽让出及恢复遍历，实际帧耗还受单批工作、排序、文件读写和渲染影响。
