# FactoryCompass 0.4.1 · 第一阶段复审

基于 `d96a2af`，仅涉及开发分支 `feat/v0.4.1-factory-locator`。本轮未合并主线、发版、启动游戏、更换插件或读写玩家存档。生产规划入口、边界和操作说明见[第一步设计与使用](../docs/UnifiedProductionPlan.md)。

## 存档快照 · 0eecf85

[站点改动、对应测试与实机日志](FactoryLocator.md)列出第一个提交的 13 个文件。HarmonyX 使用实际读写参数，另存和覆盖只替换对应槽位，自动存档等待游戏轮换成功。游玩中的增删和校验只改内存。缺文件时仍按开局时间和种子回退，同世界已有的独立空快照有效。

- `ShopSaveHookChecks.ps1` 核对 5 个游戏方法，并用本机 HarmonyX 在隔离的模拟宿主中通过 9 项检查。
- `DiagnosticClosedLoopChecks.ps1` 通过 133 项断言，含读自动档后名称仍为 A、A 文件字节不变、无保存退出、轮换、退出保存、写盘与日志异常。
- `LineMeterChecks.ps1` 的 17 项周期计数检查通过。

## P4 第一步

以下为第二个提交的 38 个文件。同目录下的文件沿用上一项的路径前缀。

| 改动 | 文件 | 对应检查 |
| --- | --- | --- |
| 工作区、独立数值、整格进位和本机存取 | `src/Planning/ProductionWorkspace.cs`、`src/UI/ProductionSession.cs` | 工作区会话测试，包含重复定位、删除与清空、两种数值恢复、版本过滤、损坏或新版本文件拒读 |
| 统一工作台和高亮 | `src/UI/ProductionControls.cs`、`ProductionTabs.cs`、`Dashboard.cs`、`Dense.cs`、`Workbench.cs`、`ShopWorkbench.cs`、`MallView.cs`、`PlanDrawing.cs` | UI 规则和工作台几何通过。1280×720 与 1920×1080 各覆盖 16 种设备族组合，货架编辑、7,200 组设备选型序列化、4 档旧配置通过 |
| 来源、供料预设、设备等级和优化偏好 | `src/UI/CraftView.cs`、`LinePanel.cs`、`WeightControls.cs`、`src/Mall/ShopRoute.cs` | 六档超市供料、塔距、配方、撤销和拒绝回滚通过。跨模式不支持的预设和解锁变化由工作区会话测试覆盖 |
| 计算上下文、分帧采样和过期结果拦截 | `src/Core/Assistant.cs`、`src/Planning/LivePlanner.cs`、`src/Mall/Optimise.cs`、`src/UI/PlanningView.cs`、`ProductionSupply.cs`、`LocationView.cs`、`SupplyDesk.cs` | `ReviewChecks.ps1` 通过，含逐设备让出执行、稀疏统计和塔池访问、分帧与原汇总一致。版本过滤另由工作区会话测试覆盖 |
| 入口、旧配置、返回及补产 | `src/UI/View.cs`、`BookView.cs`、`ResourceView.cs`、`Generator.cs`、`src/Planning/Calculator.cs`、`Job.cs`、`src/Simulation/Acceptance.cs` | 蓝图、资源及旧配置检查通过。工作区会话测试覆盖首页、选品、批量选建筑、监测、定位、明细、选址、施工、补产和嵌套返回 |
| 测试与文档 | `test/ProductionWorkspaceChecks.ps1`、`ProductionWorkspaceTests.cs.in`、`ReviewTests.cs.in`、`ShopWorkbenchChecks.ps1`、`ShopWorkbench/Geometry.cs.in`、`ShopWorkbench/Interactions.cs.in`、`UiChecks.ps1`、`README.md`、`docs/UnifiedProductionPlan.md`、本文件 | [运行方式](../README.md#测试与打包) |

### 离线结果

- `build.ps1 -Public` 严格编译和 `public/inspect-plugin.ps1` 通过。UI 规则检查涵盖 139 个源码文件、4,822 个几何参数和 23 个页面。
- 既有 28 项离线任务全部成功。144 组固定带爪和 8 组结构样例在 CSV 中均为达产，严重阻塞为 0，严格供料时长均为 21,600 秒，供料报告中的 `blocked` 和 `side` 均为 0。另有 336 条早期产线、22 组分拣容量和 20 组超市设备与订单检查通过。未改排布和配产求解器。28 项任务退出码均为 0。任务前后对照 218 个源码和测试文件的哈希，无内容变化。
- `ProductionWorkspaceChecks.ps1` 在离线宿主中通过 85 项断言。复用实际会话、返回和补产代码，渲染和求解使用替身。旧超市导入按各物品编号核对箱上限，另验首行顺序。新增同一行在嵌套查找中切换目标类型、库存行修改公共选级后清除隐藏产线旧档位的检查。

### 游戏内复核清单

1. 查看 `BepInEx/LogOutput.log`。手动保存 A、另存 B、覆盖 B 只更新相应目标。自动存档依次出现 `saved saveName=_autosave_tmp` 和 `autosave committed saveName=_autosave_0`。加载该槽应记录 `loaded saveName=_autosave_0` 和 `restored saveName=_autosave_0 source=exact`。确认之后在 A 新建的超市仍在。
2. 拆除后不覆盖 A。退出时若游戏自动保存，应记录 `saved saveName=_lastexit_`。重读 A 仍有站点，读退出存档则已拆除。检查缺文件时的同世界回退和跨星延迟加载。
3. 核对列表滚动、重复物品定位、键鼠输入和 Esc，比较宽窄屏字体、弹层与高亮。观察大存档本星采样的实际帧耗。
4. 在计算中切换目标、星球、存档及解锁条件。检查旧结果不会覆盖当前图，库存行停用增产剂时保留产量设置。
5. 分别为产线和库存一体图定位、找空地、保存、粘贴与施工，确认站点只跟踪实际超市，施工进度和补产确认各自独立。
