# FactoryCompass · 统一生产规划验收

## 0.4.3 · 超市逐项混接、右栏与净空

隔离游戏使用发行版单插件 DLL、新建沙盒、满科技、空背包及 45,000 件建造上限。测试程序调用实际按钮的点击回调，读取生成结果，在游戏里执行原生蓝图粘贴条件检查。共 13 张图，全部通过，异常建筑数为 0。没有在玩家存档施工。下表补齐时间来自供料仿真。

| 13 种成品的同一清单 | 总件数 | 预计补齐 | 原生预检 |
| --- | ---: | ---: | --- |
| 15 种入口、3 座星际塔 | 1,892 | 48 分 05 秒 | 通过 |
| 铁块用带、钢材用箱、其余用塔 | 1,991 | 48 分 04 秒 | 通过 |
| 铁块改自制，保留钢材配送箱 | 7,390 | 4 小时 11 分 55 秒 | 通过 |

- **实机交互**　覆盖 10、13、14 种成品的带、箱、塔混接，10 和 13 种成品的自制与撤销，以及 FC13 三项指定的保存和回读。两份运行日志未发现异常。
- **右栏和窗口**　在 1920×1080 和 1280×720 切换产线与超市，核对等级、树、放大、本星产能。首轮产线切窄屏后仍用旧宽度，修复后重复实机测试，13 次边界检查全部通过。窄屏窗口左右各留 16 像素。
- **组合回归**　用 PowerShell 7 运行 `test/checks/ShopCombinationChecks.ps1`，指定 `-GameRoot`、`-Fixture` 和不同的 `-Report`，两次均加 `-Mixed -SixHourProbe`，分别用默认样本数和 `-Samples 1`。按模式、科技、清单和入口指定去重后共 369 组。311 组补齐货架，含 36 组混接。39 组超过三座行星塔槽位，19 组超过三座星际塔槽位，均给出容量提示。没有净空失败。
- **供料**　有存量上限的超市补满即结束仿真。另用 `ShopPortChecks.ps1` 取消货架上限，两种配送设置各连续仿真 21,600 秒，均达到 6 件/分。逐项断供后产量归零。
- **自动检查**　`ShopWorkbenchChecks.ps1`、`ShopRouteLevelChecks.ps1`、`ShopEquipmentChecks.ps1`、`ProductionWorkspaceChecks.ps1`、`DiagnosticClosedLoopChecks.ps1`、打包及更新文件检查均通过。

## 0.4.1 发版后首次对齐右栏的记录（逐项混接之前）

- `ShopWorkbenchChecks.ps1` 直接编译并调用两种目标共享的入口、等级、配方树、材料卡、页脚和本星产能控件。检查 1280×720 和 1920×1080 下的对齐、放大、单位宽度、供料按钮、批量撤销和计算失败回滚。产线有逐项接入，超市按整图接入。
- `ShopRouteLevelChecks.ps1` 检查外供后层级稳定、隐藏配方与跨货架去重、成品保护、科技限制、纯副产和环路。层级仅供显示和手动操作，不改变配产或布局。
- 隔离新世界使用满科技和空背包，轨道采集器同时按 1 件/分及库存 10 件规划。10 种成品的超市生成 15 个入口、3 座星际塔。两种分辨率均已实拍等级、树、合计、放大与本星产能。已纠正首轮的批次单位折行及放大时重复显示总用量。另一个 13 种成品的组合报传送带净空不足，未用于画面验收。未修改净空检查。
- `DualTargetChecks.ps1` 的 6 次产线净供仿真各运行 6 小时，目标均为 6 件/分，另有 8 次超市仿真备齐全部货架。实机截图验证未在生产存档施工。

## 站点记录及工作台复核 · 基于 793687c

以下为本轮四段改动和对应测试。各测试均使用 PowerShell 7，运行命令见 [README](../README.md#测试与打包)。下面的 P4 第二步及第一步章节记录当时版本的结果，站点格式和缺档行为以[当前规则](FactoryLocator.md)为准。

| 改动 | 文件 | 自动检查 |
| --- | --- | --- |
| 清理开发期站点兼容逻辑 | `src/Monitor/ShopSites.cs`、`ShopSaveSession.cs`、`ShopSiteRuntime.cs`，`test/checks/DiagnosticClosedLoopTests.cs`、`FactoryLocatorTests.cs`、`ShopSaveHookTests.cs`、`FactoryLocator.md` | `DiagnosticClosedLoopChecks.ps1` 143 项及 `ShopSaveHookChecks.ps1` 11 项通过。精确空快照、跨世界轮换、另存、覆盖、读档、写入失败后缺档回退、坐标校验和退出保存均有覆盖 |
| 独立生产提示与外供按钮 | `src/UI/Planning/IndependentSupply.cs`、`CraftView.cs`、`src/Mall/ShopRoute.cs`，`test/checks/IndependentSupplyHost.cs`、`DualTargetTests.cs`、`DualTargetChecks.ps1`、`docs/UnifiedProductionPlan.md` | `DualTargetChecks.ps1` 核对已生成的配方图与供料快照，验证实际余量、库存、外供、自制、原矿优先以及旧按钮失效。高速传送带与高速分拣器共 6 次产线净供仿真各 6 小时，均达到 6 件/分。8 次超市仿真均备齐货架 |
| 四行清单与滚动 | `src/UI/Planning/ProductionControls.cs`、`ProductionSession.cs`，`test/checks/ProductionWorkspaceChecks.ps1`、`ProductionWorkspaceTests.cs.in`、`ShopWorkbench/Geometry.cs.in` | 工作区 119 项断言通过，包括选中第 4、5 行后切回首行。两档屏幕均验证带滚动条和不带滚动条时的四行布局，数值编辑区和公共设置位置不变 |
| 统一接入方式与双目标标题 | `src/Planning/ProductionWorkspace.cs`、`src/Mall/ShopRoute.cs`、`src/UI/Planning/CraftView.cs`、`ProductionControls.cs`、`ShopWorkbench.cs`、`Workbench.cs`，`test/checks/ProductionWorkspaceChecks.ps1`、`ProductionWorkspaceTests.cs.in`、`ShopWorkbenchChecks.ps1`、`ShopWorkbench/Geometry.cs.in`、`ShopWorkbench/Interactions.cs.in`、`UiChecks.ps1`、本文、`README.md`、`docs/UnifiedProductionPlan.md` | 集成后工作区共 126 项通过，含右栏改动后的重新计算、跨页面同步和禁用项。工作台检查覆盖 16 种设备族组合、两栏按钮位置、塔数、配送箱、带头、待计算状态及回调。UI 规则补充配对标题检查后通过 23 页、4,857 个几何参数 |

另执行 25 个离线回归任务，退出码全部为 0。固定带爪 144 组与布局 8 组实供仿真均为 21,600 秒，全部达标，主产物和副产物堵塞计数均为 0。还覆盖 336 组早期线、22 组分拣器、20 组超市设备。检查前后 222 个源文件和测试文件哈希一致。公开版构建和程序集检查通过，测试插件与构建产物哈希一致。

### 游戏内验证范围

隔离沙盒共启动 7 次，驱动 53 项检查通过。旧自动档回读 1 座，主档与大小写覆盖档各回读 2 座，拆除后退出保存回读 0 座。用独占锁模拟一次临时快照写入失败后再正常保存。回读 `_autosave_2` 精确恢复 2 座。回读缺文件的 `_autosave_1` 时日志为 `source=fallback sites=0`，同世界最新记录是拆除后的空快照。非空回退和过期坐标剔除由离线测试覆盖。五次无保存退出前后游戏存档和快照哈希不变。产线与超市分别通过游戏粘贴检查，建成 20 和 107 个实体，只有超市新增站点。

在独立沙盒通过 Unity 控件回调打开两套菜单。1280×720 下两个选择器的矩形完全一致。超市「纯传送带」不可点，在右栏选「原矿优先」后，左侧和产线同步更新。1280×720 与 1920×1080 的两种页面均在 148 像素视窗内完整显示四个 37 像素行，按目标行矩形与裁剪边界实测。

在隔离驱动中模拟本星有 300 件传送带可取、每分钟净余 3,600 件，分别生成高速传送带产线与超市。两次都在结果中显示提示，点击「设为外供」后对应来源改变、图纸重新计算、提示消失。模拟数据只存在于测试进程内。仍需玩家核对真实产耗波动、实体货物流转、科技解锁后的箱塔切换、手动键鼠及模组分辨率。

## P4 第二步历史记录 · 基于 8da5cae

改动分两次提交。两套规划器、配产和布局逻辑沿用原实现。界面仍使用工作台现有控件。没有增加组件池扫描。

| 范围 | 文件 | 对应测试和结果 |
| --- | --- | --- |
| 先修复跨星球切换和目标下拉框 | `src/UI/Planning/ProductionSession.cs`、`src/UI/Planning/ProductionControls.cs`、`test/checks/ProductionWorkspaceTests.cs.in`、`test/checks/ShopWorkbench/Geometry.cs.in` | `ProductionWorkspaceChecks.ps1` 第一批 96 项通过。两条线在星球切换后各自恢复配方、布局、分馏、设备、折叠、接口与页签。本星供料选择和撤销记录失效。换存档后重新选中旧行也不会恢复旧路线 |
| 先修复存档轮换、大小写覆盖和旧记录迁移 | `src/Monitor/ShopSites.cs`、`src/Monitor/ShopSaveSession.cs`、`test/checks/FactoryLocatorTests.cs`、`test/checks/ShopSaveHookTests.cs`、`docs/FactoryLocator.md` | `DiagnosticClosedLoopChecks.ps1` 144 项、`ShopSaveHookChecks.ps1` 11 项通过。含轮换中断后目标文件已存在，以及本次写入失败后下次轮换。见[站点记录](FactoryLocator.md) |
| 双目标和清单格式 | `src/Planning/ProductionWorkspace.cs`、`src/UI/Planning/ProductionSession.cs`、`src/UI/Planning/ProductionTabs.cs`、`test/checks/ProductionWorkspaceChecks.ps1`、`test/checks/ProductionWorkspaceTests.cs.in` | 第二步合计 116 项通过。检查成对的新增、重复选品、切换、单独删除、批量修改、数据和路线隔离、过期请求。独立构造 FCW v1 文件读取，v2 双行往返，缺少配方时保留其他行并提示，损坏文件保留原工作区 |
| 加入超市、切换和不可用提示 | `src/UI/Planning/ProductionControls.cs`、`test/checks/ShopWorkbench/Geometry.cs.in` | `ShopWorkbenchChecks.ps1` 两档分辨率各 16 种设备组合，含双行和按钮回调。`UiChecks.ps1` 检查 23 页、4,840 个几何参数。均通过 |
| 两套图纸的物料边界 | `src/UI/Planning/ProductionSupply.cs`、`src/UI/Planning/PlanningView.cs`、`src/Planning/ProductionWorkspace.cs`、`test/checks/DualTargetChecks.ps1`、`test/checks/DualTargetTests.cs` | 高速传送带与高速分拣器分别测试自制、明确外供和恢复自制。6 次产线净供仿真各 21,600 秒，均达到 6 件/分，未带入成品箱。8 次超市仿真 69 至 270 秒备齐，无堵机。外供只作用于用料方，撤销后缓存恢复正确 |
| 使用和验收说明 | `README.md`、`docs/UnifiedProductionPlan.md`、`docs/UnifiedProduction.md` | 记录清单升级、独立生产、操作方式与测试入口 |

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

基于 `d96a2af`，仅涉及开发分支 `feat/v0.4.1-factory-locator`。本轮未合并主线、发版、启动游戏、更换插件或读写玩家存档。生产规划入口、边界和操作说明见[第一步设计与使用](UnifiedProductionPlan.md)。

## 存档快照 · 0eecf85

[站点改动、对应测试与实机日志](FactoryLocator.md)列出第一个提交的 13 个文件。HarmonyX 使用实际读写参数，另存和覆盖只替换对应槽位，自动存档等待游戏轮换成功。游玩中的增删和校验只改内存。缺文件时仍按开局时间和种子回退，同世界已有的独立空快照有效。

- `ShopSaveHookChecks.ps1` 核对 5 个游戏方法，并用本机 HarmonyX 在隔离的模拟宿主中通过 9 项检查。
- `DiagnosticClosedLoopChecks.ps1` 通过 133 项断言，含读自动档后名称仍为 A、A 文件字节不变、无保存退出、轮换、退出保存、写盘与日志异常。
- `LineMeterChecks.ps1` 的 17 项周期计数检查通过。

## P4 第一步

以下为第二个提交的 38 个文件。同目录下的文件沿用上一项的路径前缀。

| 改动 | 文件 | 对应检查 |
| --- | --- | --- |
| 工作区、独立数值、整格进位和本机存取 | `src/Planning/ProductionWorkspace.cs`、`src/UI/Planning/ProductionSession.cs` | 工作区会话测试，包含重复定位、删除与清空、两种数值恢复、版本过滤、损坏或新版本文件拒读 |
| 统一工作台和高亮 | `src/UI/Planning/ProductionControls.cs`、`ProductionTabs.cs`、`Dashboard.cs`、`Dense.cs`、`Workbench.cs`、`ShopWorkbench.cs`、`MallView.cs`、`PlanDrawing.cs` | UI 规则和工作台几何通过。1280×720 与 1920×1080 各覆盖 16 种设备族组合，货架编辑、7,200 组设备选型序列化、4 档旧配置通过 |
| 来源、供料预设、设备等级和优化偏好 | `src/UI/Planning/CraftView.cs`、`LinePanel.cs`、`WeightControls.cs`、`src/Mall/ShopRoute.cs` | 六档超市供料、塔距、配方、撤销和拒绝回滚通过。跨模式不支持的预设和解锁变化由工作区会话测试覆盖 |
| 计算上下文、分帧采样和过期结果拦截 | `src/Core/Assistant.cs`、`src/Planning/LivePlanner.cs`、`src/Mall/Optimise.cs`、`src/UI/Planning/PlanningView.cs`、`ProductionSupply.cs`、`LocationView.cs`、`SupplyDesk.cs` | `ReviewChecks.ps1` 通过，含逐设备让出执行、稀疏统计和塔池访问、分帧与原汇总一致。版本过滤另由工作区会话测试覆盖 |
| 入口、旧配置、返回及补产 | `src/UI/Common/View.cs`、`BookView.cs`、`ResourceView.cs`、`Generator.cs`、`src/Planning/Calculator.cs`、`Job.cs`、`src/Simulation/Acceptance.cs` | 蓝图、资源及旧配置检查通过。工作区会话测试覆盖首页、选品、批量选建筑、监测、定位、明细、选址、施工、补产和嵌套返回 |
| 测试与文档 | `test/checks/ProductionWorkspaceChecks.ps1`、`ProductionWorkspaceTests.cs.in`、`ReviewTests.cs.in`、`ShopWorkbenchChecks.ps1`、`ShopWorkbench/Geometry.cs.in`、`ShopWorkbench/Interactions.cs.in`、`UiChecks.ps1`、`README.md`、`docs/UnifiedProductionPlan.md`、本文件 | [运行方式](../README.md#测试与打包) |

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
