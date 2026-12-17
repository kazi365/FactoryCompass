# 布局回归与原生预检

当前开发分支与 v0.3.4 的对照、混排规则、塔口净空和供料边界见[二维工序混排与回流塔](PackedLayouts.md)。下表保留早期版本的历史记录。

v0.3.1 以 v0.3.0 为对照，分别检查固定布局、规划结果和游戏内放置条件。三类检查使用不同样本，各自报告通过数。五组全量测试的配置、快照和对比方法见 [Benchmark.md](Benchmark.md)。

| 检查 | v0.3.0 基线 | v0.3.1 实测 | 判定范围 |
| --- | --- | --- | --- |
| 五组全量基准 | 各 168/168 | 各 168/168 | 同模式、同场景比较产量及布局成本 |
| `LayoutChecks` | 8/8 | 8/8 | 场地、科技、限件、吞吐约束下的无塔单页 |
| `StableLayouts` | 8 张及回退通过 | 指纹一致 | 固定蓝图时间后比较布局、模拟输出和原走带 |
| 隔离沙盒原生预检 | 20/20 | 22/22 | 指定页面和位置的粘贴预览，`built=0` |

## 离线复现

在 Windows x64、PowerShell 7 下从项目根目录执行。`$game` 指向提供 `DSPGAME_Data\Managed` 的游戏目录，`$fixture` 指向本地 `vanilla.tsv`。已取得快照后，下列命令只读取游戏托管库。每次使用新目录，防止旧页面混入本轮统计。

```powershell
$dir = Join-Path $PWD "outputs/layout-$(Get-Date -Format yyyyMMdd-HHmmss)"
New-Item -ItemType Directory -Path $dir -ErrorAction Stop | Out-Null
pwsh -NoProfile -File test/verify.ps1 -GameRoot $game
if ($LASTEXITCODE) { throw 'layout verification failed' }
pwsh -NoProfile -File test/Benchmark.ps1 -GameRoot $game -Fixture $fixture `
    -LayoutChecks -Csv "$dir/layout.csv" -Blueprints "$dir/layout"
if ($LASTEXITCODE -or @(Import-Csv "$dir/layout.csv" | Where-Object met -eq 1).Count -ne 8) {
    throw 'expected eight passing single pages'
}
pwsh -NoProfile -File test/GeometryChecks.ps1 -GameRoot $game -Fixture $fixture -Blueprints "$dir/geometry"
if ($LASTEXITCODE) { throw 'geometry checks failed' }
pwsh -NoProfile -File test/LayoutStats.ps1 -GameRoot $game -Folder "$dir/layout" -Csv "$dir/stats.csv"
if ($LASTEXITCODE) { throw 'layout statistics failed' }
```

### 单页回退和逐项检查

[Benchmark.cs](Benchmark.cs) 中的 `LayoutCases` 固定目标均为 6 件/分。每项应在指定场地内生成一张不含物流塔的蓝图，通过序列化往返、供电与运输检查并稳定达产。以下尺寸、件数与模拟产量在 **v0.3.0 与 v0.3.1** 两轮独立测试中相同。它们便于定位布局变化，脚本的硬性条件为尺寸、页数、件数上限、无塔与达标。

| 场景 | 例数 | 两版宽×高 | 件数 | 产量/分 |
| --- | ---: | ---: | ---: | ---: |
| 2311，80×100，分别允许和禁用物流塔 | 2 | 37×92 | 979 | 6 |
| 2311，79×97，分别允许和禁用物流塔 | 2 | 37×92 | 979 | 6 |
| 2311，宽 80 格且上限 2,535 件 | 1 | 37×92 | 979 | 6 |
| 2103，131×153 | 1 | 63×125 | 2,317 | 6 |
| 1610，连续生产 | 1 | 55×119 | 2,037 | 6.29167 |
| 2014，连续生产 | 1 | 27×99 | 891 | 6.26634 |

出现差异时，查看 `-LayoutChecks` 输出中 `SolveOne`、`KeepOrder+KeepLanes`、`Split` 和 `Publish` 的记录。先确认 `FitsPage`、运输上界和实际产量，再查稳态堵塞分类。例如 2311 的 37×92 方案在 v0.3.0 有 1,011 次正常背压，稳态产量仍为 6 件/分，致命堵塞和副产物堵塞均为零。只看总堵塞数会误判这张图。

v0.3.1 的单页搜索用 [SearchOption](../src/Planning/AutoPlan.cs) 分别记录形状、聚类、历史偏好、排长、原排位、原走带、混合带速、配送及运输档位。每轮按完整选项去重。初筛候选按规模选取 4～6 张实测。欠产时尝试统一带速和原排位，必要时再尝试原走带。原模板仍不满足要求时，按科技条件尝试塔模块或独立并行页。[SearchOptionTests.cs](SearchOptionTests.cs) 在固定设备与配方下检查选项去重、候选数、仿真次数、入选布局和失败提示。

### 固定布局和几何

`verify.ps1` 会运行 [NetworkTests.cs](NetworkTests.cs) 的 `StableLayouts`。对 8 张图统一时间戳，执行蓝图往返、供电与连通性检查，再组合蓝图编码、模拟速率及稳态副产物堵塞计数计算 SHA-256。两版指纹均为 `2D2B82034404CCF1AF3131980791D3FB748E524318DD1B2CCC50E020F145AC79`。另有原排位与原走带、无喷涂子集和未启用自产增产剂子集的独立断言。指纹变化时应先定位具体页面与模拟差异。

[GeometryChecks.ps1](GeometryChecks.ps1) 导出 4 张几何样图、2 张集装干线与立体走廊共存样图、6 张集装样图。重点检查 39/40 型分流器的槽位和高度、坡度、1.5 格直带间距，以及分支与其他带层的净空。共存用例分别为 2030 每分钟 240 件和 2302 每分钟 300 件。

### 占地与带量

对每个全量基准的蓝图目录单独运行 [LayoutStats.ps1](LayoutStats.ps1)。脚本读取目录下所有 `*.txt`，清单、日志与基准 CSV 应存放在其他目录。

- `area` 为各页蓝图外接矩形面积之和。`raised` 统计高度 `localOffset_z > 0.1` 的传送带段。
- 生产设备包含有配方的建筑及分馏塔。设备中心点包围框宽高各加 3 格，分别得到 `blockW` 和 `blockH`。单台设备也按 3×3 计算。
- 机器区外面积占比 `outside = 1 − Σ(blockW × blockH) / Σarea`。按所有生产页汇总后计算，直接平均各页百分比会偏向小图。该值描述布局空隙、供电和运输等外围占地，不能用于判断建筑碰撞。
- `cellsPerMachine` 为每台设备分摊的格数。汇总只包含有生产设备的页面。

## 隔离沙盒原生预检

按 [NativePreflight.md](NativePreflight.md) 建立独立运行目录，使用单独的 `Documents`、`Configs`、日志和插件目录。通过目录联接只读复用游戏资源。测试插件仅装入沙盒，使用新建空厂。运行前不要加载玩家存档。

v0.3.1 在上述 20 张基础上增加 `OptimizationChecks.ps1 -ScaleBlueprints` 输出的双星际塔铁块线 `ils-1101-360.txt` 和 15 层电磁矩阵线 `matrix-6001-600-001.txt`。此轮 22/22 张 `accepted=1`、`condition` 均为空，`built=0`。采用独立文档和存档目录，资源及 Managed 目录经目录联接读取，未复制游戏目录。预检覆盖指定落点的原生粘贴判定，不能据此推断实际通电产量。

v0.3.0 使用上述 8 张单页和 12 张几何样图进行预检。**20/20 页首次通过**，每页 `accepted=1` 且 `condition` 为空。复测时为两个目录分别生成清单，逐项核对 `native.csv` 与清单，并确认日志有正确的隔离路径、`NATIVE DONE`、`END` 和 `built=0`。缺页或中途退出不能计为通过。

预检检查指定位置的原生粘贴条件，未建造生产线。产量与堵塞由离线仿真给出。真实地形、供电、持续供货、取料和跨塔运输仍需在实际工厂验收。
