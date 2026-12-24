# 断料、恢复与跨页运输试算

在仓库根目录指定与[原版基准](Benchmark.md)相同的游戏目录和快照，使用独立 PowerShell 7 进程运行。

~~~powershell
pwsh -NoProfile -File test/checks/ModuleSupplyChecks.ps1 -GameRoot $game -Fixture $fixture
pwsh -NoProfile -File test/checks/verify.ps1 -GameRoot $game
~~~

第一项保留整套按量供料检查，另用 [DeliveryAuditTests.cs](../test/checks/DeliveryAuditTests.cs) 检查断料恢复、塔间航程、船队、翘曲器和跨页回收。第二项的 [CourierTests.cs](../test/checks/CourierTests.cs) 对同一对配送箱分别测试有机和无机情形。新增试算仅在显式调用时执行，保留原满供基准、`-SupplyCsv` 及候选排序口径，不写入图纸、缓存或存档。

## 定义场景

在离线测试的同一程序集中，传入规划结果、对应供需链和设备快照。

~~~csharp
var scenario = new DeliveryScenario {
    Seconds = 21600, SampleSeconds = 3600,
    Item = material, Cut = 3601, Resume = 10801,
    LocalMetres = 80, Drones = 50
};
var audit = pick.AuditDeliveries(chain, equipment, scenario, cancel);
double restart = audit.Rate(10801, 21600);
double steady = audit.Rate(18001, 21600);
~~~

- 秒数从 1 开始。第 3601 秒停止指定外料发货，第 10801 秒恢复。默认两个时刻均为 1，即全程送货。`Item=0` 表示所有外料。可用 `Feed[物料]` 输入扣除其他线路分流后的每分到货上限，范围是零至该物料的未取整净需求，未填时按净需求。断料期间保留在途货物、塔槽、传送带和机内余料。
- `Rate` 按首尾均包含的窗口计算成品每分交付量。`First` 是累计达到一件的秒数，未到一件时为 0。`SampleSeconds` 指定各页统计堵塞的末窗，默认 0 取后半段。末窗若包含刚恢复时的空带与等待，欠产会令主产物背压计入 `FatalBlocked`。`SideBlocked` 单列其中的副产物堵塞。更改采样窗口不影响逐秒交付。
- 支持 1800 至 86400 秒。成品与跨页共享物料的时间序列合计至多 8,388,608 个双精度值，超过则拒绝试算。每组模块开始前及仿真每 16 秒检查取消。相同的并行页按一页试算并按份数合计，重复测试逐秒序列一致。

## 运输假设

使用生成时保留的模块子图，按依赖先后逐秒回放。各页只分享外供和上游已送出的成品及副产物。按精确需求比例分配到各页，同页同料有多塔时用带口标注量分摊，汇总到真实需求槽后计运力。单次装货量上限取科技载量和该槽容量的较小值。各需求塔自行取货，首次到货等待一次完整往返，按秒向上取整。此后按满载平均速率到货，同塔同类运输工具不足时按所需航次数同比缩减。`ConstrainedSlots` 统计因此受限的需求槽数量。

- `Drones` 与 `Ships` 分别限制每座塔的本地运输机和星际运输船数，受实际泊位限制，双模式槽优先本地。单程默认 `LocalMetres = 100π` 米、`RemoteLY = 5` 光年。两端各停靠 2 秒，远程航程沿用配船估算的两端各 0.1 AU 常规航段。未解锁曲速时远程服务为零。每座远程需求塔的 `WarpersPerMinute` 限制翘曲器补充量，每趟往返消耗两个。默认假设足量，可从图外另补。
- `Couriers` 限制页内短接的实际配送运输机数量，最多使用原图建议数量。沿用逐架装货、预留收货箱空间、飞行和返程时序。
- 适用于新生成的单目标普通产线及无环模块图。跨页循环需要初始库存，当前显式拒绝。分馏、自循环和超市继续用各自专项。默认供电和喷涂用药充足，成品与未运走的上游余货有其他去处。未模拟供应塔积压引发的反向堵塞、图外抢料、真实航线或离散发船策略。现场仍需核对物料分配、航距和持续出货。
