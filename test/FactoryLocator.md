# FactoryCompass 0.4.1 定位与诊断验收记录

## 0.4.1 站点快照

使用 BepInEx 自带的 HarmonyX 观察游戏存读档方法的成功返回。以 `LoadCurrentGame` 和 `SaveCurrentGame` 的实际参数为准，Windows 普通槽位名忽略大小写。建造、拆除和分帧校验只改内存。另存和覆盖会写入当前完整快照，包括最后一座超市拆除后的空记录。

站点仅使用插件配置目录中的 `<世界>.slot.<槽位>.shops` 和 `<世界>.auto0.shops` 至 `<世界>.auto3.shops`。未发布的其他格式不再读取。优先加载本档快照，即使该快照为空。仅当文件缺失时，回退开局时间、种子都相同且最近更新的快照，按实体、原型和坐标校验。损坏文件保留原件并记警告。

`AutoSave` 成功后淘汰所有世界的 3 号快照，依次将 2、1、0 号移到下一槽，再放入本次快照。已有目标会被替换。插件临时快照写入失败时，已有快照仍随游戏轮转，缺失槽照常回退。临时文件不参与回退。目录整体不可写时无法保证轮换。

| 变更文件 | 验证 |
| --- | --- |
| `src/Monitor/ShopSaveSession.cs`、`test/ShopSaveHookTests.cs` | `test/ShopSaveHookChecks.ps1` 确认 5 个游戏方法，隔离 HarmonyX 宿主通过 11 项检查，覆盖安装、原返回值、回调异常、轮换顺序和卸载。 |
| `src/Monitor/ShopSiteRuntime.cs`、`ShopSites.cs`、`test/DiagnosticClosedLoopTests.cs`、`FactoryLocatorTests.cs` | `test/DiagnosticClosedLoopChecks.ps1` 共 143 项断言通过，含读档、另存、大小写覆盖、跨世界轮换、重复文件、写入失败后回退和分帧校验、空快照、退出与出错后保存。 |

实机查看 `BepInEx/LogOutput.log`，以下为预期日志和复核步骤，离线测试未启动游戏。

1. 玩 A 时手动保存，看到 `Shop sites: saved saveName=A`。另存 B，确认 A 的文件保持不变。
2. 触发自动保存，依次看到 `saved saveName=_autosave_tmp` 与 `autosave committed saveName=_autosave_0`。再建一座超市并手动保存 A。读较早的自动存档，确认出现 `loaded saveName=_autosave_0` 和 `restored saveName=_autosave_0 source=exact`。载入 A 仍有后来建造的站点。
3. 拆除后不覆盖 A，正常退出时若游戏执行退出保存，确认 `saved saveName=_lastexit_`。重新读 A 仍有该站点，读退出存档时已拆除。出错后保存对应 `_autosave_errored`，无需为测试人为制造游戏崩溃。
4. 在隔离沙盒阻止一次插件临时文件写入，再读缺失记录的自动档，确认有同世界快照时显示 `source=fallback`。工厂加载前不误删，实体编号、原型或坐标不符时仅剔除当前内存记录。

## 历史记录 · 8da5cae 之后的工作台切换修复

- `ProductionWorkspaceChecks.ps1` 通过 96 项断言，含两条线切换星球后各自恢复配方、分馏、设备、折叠、接口与页签。换星球清除本星供料决策和撤销记录，换存档清除旧路线。宽高、布局、塔供需、集装和预留翘曲器按行保留，读清单不会带入旧面板状态。
- `ShopWorkbenchChecks.ps1` 和 `UiChecks.ps1` 通过。目标下拉框扣除箭头和内边距后需能放下三个汉字。

## 初版记录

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
