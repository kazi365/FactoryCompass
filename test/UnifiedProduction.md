# FactoryCompass 0.4.1 · 统一生产规划验收

## P4 第二步 · 基于 8da5cae

改动分两次提交。两套规划器、配产和布局逻辑沿用原实现。界面仍使用工作台现有控件。没有增加组件池扫描。

| 范围 | 文件 | 对应测试和结果 |
| --- | --- | --- |
| 先修复跨星球切换和目标下拉框 | `src/UI/ProductionSession.cs`、`src/UI/ProductionControls.cs`、`test/ProductionWorkspaceTests.cs.in`、`test/ShopWorkbench/Geometry.cs.in` | `ProductionWorkspaceChecks.ps1` 第一批 96 项通过。两条线在星球切换后各自恢复配方、布局、分馏、设备、折叠、接口与页签。本星供料选择和撤销记录失效。换存档后重新选中旧行也不会恢复旧路线 |
| 先修复存档轮换、大小写覆盖和旧记录迁移 | `src/Monitor/ShopSites.cs`、`src/Monitor/ShopSaveSession.cs`、`test/FactoryLocatorTests.cs`、`test/ShopSaveHookTests.cs`、`test/FactoryLocator.md` | `DiagnosticClosedLoopChecks.ps1` 144 项、`ShopSaveHookChecks.ps1` 11 项通过。含轮换中断后目标文件已存在，以及本次写入失败后下次轮换。见[站点记录](FactoryLocator.md) |
| 双目标和清单格式 | `src/Planning/ProductionWorkspace.cs`、`src/UI/ProductionSession.cs`、`src/UI/ProductionTabs.cs`、`test/ProductionWorkspaceChecks.ps1`、`test/ProductionWorkspaceTests.cs.in` | 第二步合计 116 项通过。检查成对的新增、重复选品、切换、单独删除、批量修改、数据和路线隔离、过期请求。独立构造 FCW v1 文件读取，v2 双行往返，缺少配方时保留其他行并提示，损坏文件保留原工作区 |
| 加入超市、切换和不可用提示 | `src/UI/ProductionControls.cs`、`test/ShopWorkbench/Geometry.cs.in` | `ShopWorkbenchChecks.ps1` 两档分辨率各 16 种设备组合，含双行和按钮回调。`UiChecks.ps1` 检查 23 页、4,840 个几何参数。均通过 |
| 两套图纸的物料边界 | `src/UI/ProductionSupply.cs`、`src/UI/PlanningView.cs`、`src/Planning/ProductionWorkspace.cs`、`test/DualTargetChecks.ps1`、`test/DualTargetTests.cs` | 高速传送带与高速分拣器分别测试自制、明确外供和恢复自制。6 次产线净供仿真各 21,600 秒，均达到 6 件/分，未带入成品箱。8 次超市仿真 69 至 270 秒备齐，无堵机。外供只作用于用料方，撤销后缓存恢复正确 |
| 使用和验收说明 | `README.md`、`docs/UnifiedProductionPlan.md`、`test/UnifiedProduction.md` | 记录清单升级、独立生产、操作方式与测试入口 |

离线以 .NET Framework 4 编译器构建并检查插件，警告视为错误。28 个回归任务退出码均为 0。固定带爪 144 组、布局 8 组全部完成 6 小时实供仿真，达标且无堵机。另测早期产线 336 组、分拣器 22 组、超市设备 20 组和周期计数 17 项。附加测试宿主通过 213 项存档和 6,026 项工作区断言，含 1,024 次快速切换和 36 条嵌套返回路径。这些附加宿主和隔离游戏驱动仅在本地运行。此次未重跑历史 6,079 组全量基准。

## 隔离游戏实测

使用新沙盒和独立存档目录，自动化调用插件接口与游戏原生 API。手动保存 `FC_A`，建第一座超市后自动保存，建第二座后再手动覆盖。读取 `_autosave_0` 时 `gameName=FC_A`，日志显示 `restored saveName=_autosave_0 source=exact sites=1`。读回 `FC_A` 为两座、42 个登记设施。用 `fc_case` 覆盖 `FC_CASE` 再按原拼写读回，仍有两座。拆除后退出保存，读取 `_lastexit_` 为零座。

在 1280×720 和 1920×1080 查看传送带 75 件/分与库存 300 件，两个视图均有两处「独立生产」提示，目标类型无折行。产线图 6×8，共 20 件，成品箱 0 个。一体超市含另四种成品，图纸 28×14，共 107 件、5 个成品箱。

用独占锁阻止一次插件临时文件写入，三次游戏自动保存均成功。警告只出现在注入故障的那次。随后读回 `_autosave_2`，恢复 2 座、42 个登记设施。四次无保存回读前后，游戏存档和站点文件的 SHA-256 均未发生变化。记录目录完全不可写时无法保证轮换，也无法补回过去已丢失的站点。

六次隔离启动全部正常退出，驱动的 37 项检查通过。最后一次回读后用上述两张实时生成的图分别打开找空地，核对图纸引用并返回原行。在独立落点执行游戏原生粘贴预检和施工，两个任务标识不同。产线预检 0 错误，新增 20 个实体、0 座超市。库存图预检 0 错误，新增 107 个实体、1 座超市。两次预建余量均为 0。分别进入产品定位和超市定位，返回后仍选中各自的目标。存读档轮换用的两座超市使用独立的 123 件测试图。

### 仍需玩家在游戏内复核

- 通过鼠标和键盘编辑、滚动、切换目标和关闭下拉框。核对有模组或不同 UI 缩放时的焦点、文字和提示。
- 两条线选不同配方后实际飞往另一颗星球，逐行切回并检查本星供料刷新、定位与导航。离线测试模拟了星球和存档变化。
- 在有地形障碍的星球上采用找空地的推荐落点，手动旋转、连续拖放、取消部分预建、存档后继续施工。沙盒用平整地面和指定测试落点。
- 通电并接料后核对两条线的长期产出与分箱补货，测试玩家大存档帧耗。6 小时数据来自离线仿真。

## 第一步历史记录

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
