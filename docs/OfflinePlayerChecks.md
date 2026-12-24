# FactoryCompass v0.4.0 玩家存档场景离线复核

在原版游戏目录以外的源码根目录使用 PowerShell 7。以下命令只读取游戏程序集。先将 $game 设为游戏安装目录，$core 设为 BepInEx 的 core 目录，$fixture 设为原版配方与设备快照 TSV 的绝对路径。测试目录每轮使用新名称，保留首轮输出。

~~~powershell
$run = Join-Path ([IO.Path]::GetTempPath()) ('factory-checks-'+[guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $run
$offline = @{GameRoot=$game;Fixture=$fixture}
./build.ps1 -GameRoot $game -BepInExCore $core -Public
./test/checks/verify.ps1 -GameRoot $game
./test/checks/UiChecks.ps1
./test/checks/ShopWorkbenchChecks.ps1
./test/checks/ShopEquipmentChecks.ps1 @offline -Blueprints "$run/shop"
./test/checks/StarterShopChecks.ps1 @offline -Blueprints "$run/starter"
./test/checks/ProcessMergeChecks.ps1 @offline -Directory "$run/green"
./test/checks/ProcessMergeChecks.ps1 @offline -Directory "$run/pinned" -Technology Pinned
./test/checks/ProcessMergeChecks.ps1 @offline -Directory "$run/partial" -Inventory Partial
./test/checks/ProcessMergeChecks.ps1 @offline -Directory "$run/depth" -Depths '4,5,6' -Limits '-1'
./test/checks/ProcessMergeChecks.ps1 @offline -Directory "$run/low" -Technology Fog -Inventory Offline -Depths '3' -Limits '-1'
./test/checks/SorterCapacityChecks.ps1 @offline -OutputDirectory "$run/receiver"
./test/checks/SorterCapacityChecks.ps1 @offline -RegularTechnology -OutputDirectory "$run/regular"
./test/checks/ModuleSupplyChecks.ps1 @offline
./test/checks/OptimizationChecks.ps1 @offline
~~~

## 按实际物料表衡量合页

只在原图无缺件且新图出现缺件时，缺件本身能够否决合页。若本来就有缺件，仍在完整材料表上逐项扣除背包，旧方案保留为可切回的替代页。测试分别核对全空、部分库存和离线。InGame 字段是求解器的输入快照，不代表读取了用户存档。

研究站最大层数是上限。合页搜索按层数、生产台数、料口数、候选宽度与塔区通道推导列数和端部余量。优先尝试矩阵，继而检查联合货架。将地面研究站压得过少时，多条进出路径需要在很短的端部水平带上同时完成接入与跨层。调整有效堆叠、预留引线与更换接入方向可增加实际能放下的路径。常规合页与矩阵走廊的几何约束不同，结果可能保留内部转向和集中喷涂。

无法整图粘贴时先按工序依赖和跨页物流切分。小规模分区通过供料验证后可做有限的子集组合。组合保留塔口和供料链，重建建造索引，比较全局面积并复核电网与粘贴边界。原始逻辑模块、减少后的物流模块和最终可粘贴页数应分别统计。

## 运输能力与设备选择

普通工序以每台实际制造速度和分拣吞吐的较小值累加。按两侧槽位、跨度、可用并联口、分拣科技以及主副出口估算。原顺序足够时保留原带序，五进一出的满口行仅在有效运力不足时换用优先近轨。用导出物件再次核对分拣器跨距以及实际等级。每个受限的验证样本都要核对冷规划、缓存重开、满供和按需净供。单页和塔模块使用各自的仿真接口。

超市的自动档、设备族手动档和成品箱目标一同保存在规划快照中。开荒期优先消耗可用库存，缺件、沙盒或中后期按已解锁常规档规划，黑雾设备需主动指定。成品箱按游戏堆叠格取整，满箱停产。有限订单检查所有箱子备齐时间，另用无箱上限的连续订单核对 21,600 秒吞吐。

## 结果口径

生产线每次模拟 21,600 秒，后 10,800 秒统计速率。单页绿糖检查满供、按需、主料减半与全部减半。限供时停止计数仍以满额为参照，需同时看实际速率和副产物阻塞。塔间理想分配、真实物流时延和供需反馈是不同模型。

工作台测试编入当前源码中的交互方法并替代 Unity 绘制函数，验证尺寸、回调、存取和恢复。文字渲染、鼠标事件、游戏原生蓝图粘贴与实际存档运行仍需隔离游戏验证。
