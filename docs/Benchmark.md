# FactoryCompass 原版基准

> 文中的 LayoutStats、PortAudit 等分析脚本已移除，需要时从标签 `v0.4.4` 的 `test/` 目录取回。

## v0.3.8 逐项进料与长图折行

沿用上一轮本地少塔合页、入口混接和折行测试版做布局对照。以下数据是与该测试版的差异。游戏原生预检只检查粘贴条件，产量和首件来自本地模拟。

- 六档 1,008 组达产，144 组带爪组合通过，1,079 组建筑超市与原结果一致。固定集 45,786 张蓝图逐张比对有效载荷，未发现变化。
- 引力矩阵 120/分在 3,600 件上限的默认方案为 1 页、3 座塔、5,229 格、2,743 件。宇宙矩阵 6/分、23 种净入口的单机样例为 31 × 27 格、359 件。
- 盲测先锁定输入，再用上版筛选单页、无塔、至多 3,600 件、长边至少 38 格且长宽比至少 1.8 的长图。排除开发目标，每种产物最多取 3 组，去重后共 40 组，31 组带喷涂。3 组面积下降，37 组蓝图内容保持一致。21 个开发场景交叉计时中，平均冷规划耗时约增 9%，当时有其他验收并行。
- 既有例外仍保留。3 组禁塔或科技限制场景无法出图，替代配方中 1,008 条指定路线未生效，严格供料 5,020/5,025 通过。盲测小型运载火箭目标 11/分，两版按需供料都约为 10.769/分。

### 盲测里发生变化的产线

| 目标 | 占地 | 件数 | 传送带 | 按需首件 |
| --- | --- | --- | --- | --- |
| 近程电浆塔 3/分 | 31 × 82 → 40 × 36 | 908 → 773 | 830 → 695 | 231 → 74 秒 |
| 制造台 Mk.I 151/分 | 52 × 18 → 45 × 18 | 405 → 305 | 332 → 233 | 14 → 14 秒 |
| 引力透镜 7/分 | 49 × 27 → 45 × 27 | 566 → 504 | 448 → 389 | 82 → 53 秒 |

## v0.3.7 子配方与硅石来源

原版 0.10.35.0 配方数据。分别用 6 档偏好、关闭与自动增产、采集与冶炼做两轮切换，48 次高纯硅块规划均达标。关闭增产，以 100 个高纯硅块/分为目标，使用电弧熔炉、一级带和一级分拣器，采集图需 200 个硅石/分，共 34 件。石矿冶炼图需 2,000 个石矿/分，共 324 件。限制每页 300 件时，冶炼产线分为 3 页。

超市按太阳能板和制造台 Mk.III 各 50 件试算。使用三级传送带和三级分拣器，背包无现成设备。以刺笋结晶制碳纳米管、高纯硅块制晶格硅，外接铜块、电路板、制造台 Mk.II、量子芯片和塑料。两种货架共需 2,600 个硅石或 26,000 个石矿。以下时间均为满供仿真，首件指所有货架都至少入箱一件。

| 石矿冶炼方案 | 图纸件数 | 最慢首件 | 补满 |
| --- | ---: | ---: | ---: |
| 自动，共线 | 534 | 2,363 秒 | 4,694 秒 |
| 自动，分路 | 589 | 99 秒 | 4,054 秒 |
| 配送箱，共线 | 597 | 5,494 秒 | 7,128 秒 |
| 配送箱，分路 | 668 | 178 秒 | 4,063 秒 |

900 件上限下，6 种模式都能补满。550 件上限下，自动模式仍用共线方案。300 件上限下，284 件的合并图只有 3 台电弧熔炉生产硅石，每分钟最多 18 个，标准 2 小时试算内太阳能板未出首件。分开生成后，太阳能板图 58 件、首件 54 秒，制造台 Mk.III 图 174 件、首件 119 秒，均能补满。此限制与默认超市组合的回归检查分开记录。

在隔离的游戏主菜单验证了两处选择入口、切回采集、撤销、恢复自动和超市方案重新打开。未在玩家存档中施工。

## v0.3.6 发布复核

普通产线六档各 168 项，满供及六小时按量供料均通过 1,008/1,008。超市常用 64 项、两种上限的五至八货架各 255 项、两种上限的四货架各 210 项，共 994 项均可补满。测试组之间有重叠。加入逐项手选后，把这些默认配置与 `b2ba536` 对照，首件、补满、进料和蓝图压缩主体均一致。

在「原矿优先」指定齿轮外接，传送带、分拣器、小型储物仓和电力感应塔共用铁矿、铜矿、石矿、齿轮四个入口。改回自制后只需三种矿。制造台 Mk.III 测试保留本星粒子宽带供应，单独指定碳纳米管自制或外接，仍在图内生产粒子宽带。在 300 件上限下，两种蓝图分别为 158 和 115 件，满供仿真首件分别为 94 和 93 秒。另在计算器中按 15 台/分测试三种路线偏好、有无本星供货和两种手选状态，共 12 组均保留碳纳米管 240 件/分的用量。

[原生粘贴预检](NativePreflight.md) 使用独立沙盒和 DSP 0.10.35.0。六档产线 3,086 页、布局专项 8 页、超市 994 页和手选进料 22 页，共 4,110 页。取原生蓝图文本双引号内的压缩主体计算 SHA-256 去重，1,828 张逐一通过，全部 `accepted=1`、`condition` 为空、`built=0`。未在玩家存档中建造或实测产量。跨预设严格支配诊断仍有 45 对，详见下文。

## v0.3.6 第二轮蓝图规划

对照为 `d5940a3`，配方快照 SHA-256 为
`BC020116CCF10796E261E8C1F597E33E484DB2997A1F4217D4E435AC0FD34CCD`。
每档 151 个原版产物加 17 个压力场景。箭头左边为对照，右边为本轮结果。
面积按全部蓝图页的宽乘高相加。件数包含塔、带、爪和电力设施。功耗只统计生产设备，原矿按各场景的每分钟当量求和。

| 模式 | 满供 / 六小时 strict | 面积 | 件数 | 页数 | 塔数 | 设备 MW | 原矿 |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Balanced | 168 / 168 | 278077 → 270215 | 109382 → 108422 | 539 → 530 | 525 → 517 | 7898.190 → 7863.285 | 267102.27 → 267040.22 |
| Compact | 168 / 168 | 243511 → 234232 | 98258 → 94404 | 493 → 489 | 468 → 463 | 8822.700 → 8709.210 | 271107.55 → 278662.38 |
| Economy | 168 / 168 | 337820 → 327786 | 128175 → 124685 | 536 → 528 | 490 → 482 | 5984.790 → 5983.170 | 267212.99 → 268131.34 |
| Resources | 168 / 168 | 344590 → 337298 | 135716 → 133831 | 570 → 559 | 548 → 538 | 7271.250 → 7276.125 | 256903.79 → 256852.34 |
| Manual | 168 / 168 | 279874 → 277947 | 111957 → 111244 | 505 → 494 | 449 → 439 | 9421.350 → 9419.910 | 391498.76 → 391498.76 |
| Construction | 168 / 168 | 250002 → 250002 | 98825 → 98825 | 486 → 486 | 463 → 463 | 8669.355 → 8669.355 | 268207.40 → 268207.40 |

### 复测与审计

在仓库根目录用 PowerShell 7 运行。`$game` 为游戏目录，`$fixture` 为原版 TSV，`$run` 为新的导出目录。
对照使用同一份测试工具，在 Benchmark 参数中额外指定 `-Source` 指向对应版本的 `src`。
Manual 采用均衡权重并关闭自动喷涂。施工优先保留独立的施工成本选择。

```powershell
$null = New-Item -ItemType Directory -Force -Path $run
$modes = 'Balanced','Compact','Economy','Resources','Manual','Construction'
foreach ($mode in $modes) {
    $preset = if ($mode -eq 'Manual') { 'Balanced' } else { $mode }
    $base = Join-Path $run $mode
    $spray = @()
    if ($mode -ne 'Manual') { $spray = @('-AutoSpray') }
    pwsh -NoProfile -File ./test/tools/Benchmark.ps1 -GameRoot $game -Fixture $fixture -Preset $preset -Csv "$base.csv" -SupplyCsv "$base-feed.csv" -Blueprints "$base-pages" @spray
    if ($LASTEXITCODE) { throw "Benchmark $mode" }
    pwsh -NoProfile -File ./test/LayoutStats.ps1 -GameRoot $game -Folder "$base-pages" -Csv "$base-stats.csv"
    if ($LASTEXITCODE) { throw "LayoutStats $mode" }
    pwsh -NoProfile -File ./test/checks/TopologyChecks.ps1 -GameRoot $game -Fixture $fixture -Output "$base-pages" -ReadPages
    if ($LASTEXITCODE) { throw "TopologyChecks $mode" }
}
python -B test/PortAudit.py $run --modes $modes
python -B test/PresetAudit.py $run
python -B -m unittest discover -s test -p 'test_*.py'
```

`beltTier`、`armTier` 汇总全部页面实际安装的等级。混用时按升序写成 `1+3`，没有该类建筑填 `0`。审计用拓扑节点复核，仍可读取旧表。

`python -B test/PresetAudit.py $run --check-dominance` 单独检查六档的所有有序配对。面积、件数、设备功耗、原矿均不高且至少一项更低，页数与塔数均不增加，即构成支配。只要存在一对就返回 1，并写出全部明细。基线 81 对涉及 43 个被支配档位与场景组合，本轮 45 对涉及 26 个组合。只看四个自动预设为 24 → 5 对。严格诊断包含不同工艺和独立档位，不能用同一工艺、可读性或高架带等替换条件过滤。报告模式仍输出 `dominance.csv`、`spray.csv`、`multipage.csv`、`small-pages.csv` 和 `summary.json`。

喷涂密度取均衡有喷涂机的场景与同一场景 Manual 配对。逐场景面积除以设备数后计算中位数，总面积除以总设备数得到加权值。叠层研究站逐层计数，小页指多页方案中设备数 ≤ 2 的页。喷涂拟合的取样与重算见 [SprayFit.py](../test/tools/SprayFit.py)。

对纯排布步骤逐档执行 `python -B test/tools/CompareBenchmark.py $previous/Balanced.csv $run/Balanced.csv --out $run/diff-Balanced --check-costs`，再对另外四档重复。涉及工艺取舍时执行 `python -B test/ScoreChanges.py $previous $run`。分数为面积、件数、设备功耗和原矿四个新旧比值的加权和，每项 ≤ 1。均衡仍不增加功耗和原矿，不放弃已有喷涂。省原矿逐项不增加原矿。原有 `LineAcceptance.py`、`verify.ps1`、`OptimizationChecks.ps1`、`ModuleSupplyChecks.ps1` 和 `-LayoutChecks` 继续独立运行。

以下验收用 `$before` 指向 d5940a3 的导出，`$previous` 指向上一步导出。单独启动 PowerShell 进程，避免复用已加载的测试程序集。

```powershell
pwsh -NoProfile -File ./test/checks/verify.ps1 -GameRoot $game
pwsh -NoProfile -File ./test/checks/OptimizationChecks.ps1 -GameRoot $game -Fixture $fixture
pwsh -NoProfile -File ./test/checks/ModuleSupplyChecks.ps1 -GameRoot $game -Fixture $fixture
pwsh -NoProfile -File ./test/tools/Benchmark.ps1 -GameRoot $game -Fixture $fixture -LayoutChecks -Csv "$run/layout.csv" -Blueprints "$run/layout-pages"
python -B test/LineAcceptance.py $previous $run "$run/layout.csv" --original $before
```

### 固定带爪矩阵

```powershell
$tiers = Join-Path $run 'tiers'
$null = New-Item -ItemType Directory -Force -Path $tiers
pwsh -NoProfile -File ./test/tools/Benchmark.ps1 -GameRoot $game -Fixture $fixture -FixedTiers -AutoSpray -Csv "$tiers/matrix.csv" -SupplyCsv "$tiers/strict.csv" -Blueprints "$tiers/pages"
pwsh -NoProfile -File ./test/checks/TopologyChecks.ps1 -GameRoot $game -Fixture $fixture -Output "$tiers/pages" -ReadPages
pwsh -NoProfile -File ./test/LayoutStats.ps1 -GameRoot $game -Folder "$tiers/pages" -Csv "$tiers/stats.csv"
```

从现有 `base-*` 用例重建，未核对上轮临时清单。铁块、钢材每分钟 360，硫酸、电动机、电磁涡轮、电路板、处理器、太阳帆、压制胶囊每分钟 6，电磁矩阵、信息矩阵、宇宙矩阵每分钟 10。每种产物跑 3 级传送带 × 4 级分拣器。检查序列化、实际带爪等级、满供和 21,600 秒按量供料。均衡自动喷涂下 144/144 通过，两项各 144，合计 372 页。固定一级分拣器的宇宙矩阵在原基线三种带速均无法成图。回归保留这三组。

### 单进程冷规划

每个版本用独立进程轮流运行均衡自动喷涂与 Manual，各三轮。每次只生成主 CSV。用 `ms` 计算 168 项的 P50、第 152 小值和最大值，再分别取三轮中位数。并发导出、布局审计和游戏内操作不参与统计。均衡代表共享冷搜索，其他三个自动预设和施工优先未单独串行计时。下表单位为毫秒。

```powershell
foreach ($i in 1..3) {
    pwsh -NoProfile -File ./test/tools/Benchmark.ps1 -GameRoot $game -Fixture $fixture -Preset Balanced -AutoSpray -Csv "$run/Balanced-$i.csv"
    if ($LASTEXITCODE) { throw "Balanced $i" }
    pwsh -NoProfile -File ./test/tools/Benchmark.ps1 -GameRoot $game -Fixture $fixture -Preset Balanced -Csv "$run/Manual-$i.csv"
    if ($LASTEXITCODE) { throw "Manual $i" }
}
```

| 路径 | d5940a3 P50 / P90 / 最大 | 第 3 步 | 第 4 步 | 一级分拣器修复后 |
| --- | ---: | ---: | ---: | ---: |
| Balanced | 104.415 / 1590.74 / 3775.05 | 113.885 / 2222.67 / 6337.51 | 116.910 / 1971.12 / 4777.19 | 115.145 / 1988.70 / 4807.23 |
| Manual | 48.020 / 925.59 / 3409.26 | 47.805 / 1142.01 / 5837.73 | 55.985 / 1042.60 / 4431.08 | 49.090 / 1040.73 / 4409.14 |

相对第 3 步，两个路径的 P90 和最大值均下降。均衡的三次最大值为 4820.68、4762.85、4807.23 毫秒，均来自微型聚变发电站，仍高于上轮的 4640 毫秒参考值。末版与第 3 步的 1008 个用例成本、拓扑、供料表和 3086 页蓝图的压缩数据全部一致。比对排除了创建时间和相关校验码。

## 开局超市的首件与补满时间

基线为 `430f9ea`。使用原版配方、一级带爪、每种建筑一组的限容箱，从空带空箱启动。
150 和 300 指单页建筑件数上限。混合上限按 5、6 种限 150 件，7、8 种限 300 件。
出齐时间取每种货架第一件入箱时间的最大值。P90 取升序第 ⌈0.9 × 组数⌉ 项，单位为秒。

| 组合 | 次数 | 出齐 P90 | 最慢出齐 | 出齐提前 | 补满提前 |
| --- | ---: | ---: | ---: | ---: | ---: |
| 常用 | 64 | 526 → 198 | 725 → 567 | 14 | 14 |
| 5 至 8 种混合上限 | 255 | 565 → 198 | 1039 → 567 | 78 | 79 |
| 5 至 8 种统一限 300 件 | 255 | 377 → 116 | 675 → 550 | 50 | 51 |
| 4 种分别限 150 与 300 件 | 各 210 | 均为 70 | 均为 90 | 0 | 0 |

各套有重叠。满供下逐组合比较，外接物料集合相同，出齐和补满均没有变慢。混合上限中仍有 18 个六货架组合需外接零件。
单个货架的先后顺序会变化。`starter-63` 的采矿机从 675 秒提前到 67 秒，分拣器从 10 秒变为 79 秒。
整组从 675 秒缩短到 89 秒，补满从 1243 秒缩短到 1128 秒，单页从 202 件增到 228 件。
该图铁矿供给为每分钟 300 个时出齐用 89 秒。空仓持续供 180 个时出齐用 1089 秒，对照为 908 秒。
满供成绩不代表矿量不足时的实际体验。以上均为离线仿真。

在仓库根目录使用与产线复测相同的 `$game`、`$fixture`，每组使用新的导出目录。

```powershell
$shop = './test/checks/StarterShopChecks.ps1'
pwsh -NoProfile -File $shop -GameRoot $game -Fixture $fixture -Blueprints "$run/core"
pwsh -NoProfile -File $shop -GameRoot $game -Fixture $fixture -Blueprints "$run/wide" -Exhaustive
pwsh -NoProfile -File $shop -GameRoot $game -Fixture $fixture -Blueprints "$run/large" -Exhaustive -LargerCap
pwsh -NoProfile -File $shop -GameRoot $game -Fixture $fixture -Blueprints "$run/four" -Four
pwsh -NoProfile -File $shop -GameRoot $game -Fixture $fixture -Blueprints "$run/four300" -Four -LargerCap
```

对照各组额外指定 `-Source` 指向基线的 `src`，并加 `-Baseline`。逐行核对两侧 `shop.csv` 的场景、货架 ID、上限、进料和出货时间。通过 `TopologyChecks.ps1 -ReadPages` 回读后，可用 `TopologyReport.compare(old, new, True)` 复核图纸与统计。

## 历史版本

v0.3.1 的对照版本为 **v0.3.0**。全量基准含 151 个原版产物和 17 个压力场景，每组 168 项。另行运行 [布局回归](LayoutTesting.md) 和 [隔离沙盒原生预检](NativePreflight.md)，分别检验单页布局和指定页面在游戏中的放置条件。

## v0.3.0 基线

按标签 `v0.3.0`（`aee9c4d`）复跑，算法与 `f559f2e` 一致。每组均生成并达标 **168/168**。840 条结果的 `fatalBlocked`、`steadySideBlocked` 均为零。下表按模式汇总全部成功场景，原矿按各行 `raw` 相加后保留两位小数。

| 模式 | 达标 | 页数 | 面积（格） | 件数 | 传送带 | 机器区外面积 | 生产设备 MW | 折算原矿/分 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Balanced | 168/168 | 579 | 575,387 | 167,392 | 144,789 | 73.37% | 7,928.220 | 267,144.95 |
| Compact | 168/168 | 536 | 536,810 | 156,268 | 135,876 | 73.47% | 8,816.850 | 270,926.20 |
| Economy | 168/168 | 568 | 637,895 | 189,760 | 162,231 | 67.48% | 5,982.630 | 267,212.99 |
| Resources | 168/168 | 597 | 651,442 | 192,101 | 167,189 | 74.76% | 7,282.860 | 256,922.83 |
| Manual | 168/168 | 557 | 573,019 | 172,599 | 146,584 | 63.28% | 9,496.230 | 391,498.76 |

五组合计 2,837 页。另有 `LayoutChecks` 8/8 无塔单页达标，`StableLayouts` 固定指纹通过。沙盒对 8 张单页和 12 张几何样图做了原生预检，20/20 通过，`built=0`。该结果只覆盖已测样图和位置，未在游戏内建造或长期测产。

## v0.3.1 逐项对照

| 模式 | 达标 0.3.0 → 0.3.1 | 页数 | 面积（格） | 件数 | 带数 | 设备 MW | 折算原矿/分 | 冷搜索合计（秒） |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Balanced | 168/168 → 168/168 | 579 | 575,387 | 167,392 | 144,789 | 7,928.220 | 267,144.95 | 43.63 → 103.02 |
| Compact | 168/168 → 168/168 | 536 | 536,810 | 156,268 | 135,876 | 8,816.850 | 270,926.20 | 43.02 → 103.72 |
| Economy | 168/168 → 168/168 | 568 | 637,895 → 637,795 | 189,760 → 189,704 | 162,231 → 162,178 | 5,982.630 | 267,212.99 | 45.45 → 103.74 |
| Resources | 168/168 → 168/168 | 597 | 651,442 | 192,101 | 167,189 | 7,282.860 | 256,922.83 | 43.43 → 103.56 |
| Manual | 168/168 → 168/168 | 557 | 573,019 | 172,599 | 146,584 | 9,496.230 | 391,498.77 | 24.31 → 47.13 |

各模式逐项对齐 151 个基础场景与 17 个压力场景。表中单值表示两版相同。两版各导出 2,837 页并用 LayoutStats 检查，所有 840 对结果都达标，致命堵塞与稳态副产物堵塞均为 0。面积、件数、设备功率、原矿、带数、塔数、页数和单页最大件数逐项均未增加。

省电档无线输电塔（base-2202）从 1,225 格降至 1,125 格，317 件降至 261 件，传送带 275 段降至 222 段。设备功率仍为 3.51 MW，原矿当量仍为 237/分。其余 839 项四个目标值相同。

每组 168 项分别独立冷启动，不跨行或跨进程复用。上表取一次五组并行测试，各行相加共 199.84 → 461.17 秒，约 2.31 倍。多组同时运行，实际等待时间短于累计值。首次搜索需要覆盖四个方向，只有输入快照不变的后续切换享受缓存提速。

## 切换权重

固定原版产物 1804（奇异湮灭燃料棒）6 件/分，标准路线、自动分层增产，外接氢、重氢和临界光子。先预热，再交替切换四预设和两组自定义权重。0.3.0 每档独立搜索 11 次。0.3.1 首次建池保留 9 个非劣点，每档测 21 次，126/126 命中。每档另用独立冷搜索对比四项指标、满足率和各页蓝图有效载荷，全部一致。

从冻结后的规划输入开始计时，含构造搜索、计算签名、查找、重排和发布结果，不含读取游戏库存、扫描本星供料或 Unity 绘制。缓存命中不重排建筑、不重跑离散仿真。计时受机器和后台任务影响。

| 权重 | 0.3.0 重算中位数 ms | 0.3.1 命中中位数 ms | 命中 p95 ms | 命中最大 ms |
| --- | ---: | ---: | ---: | ---: |
| 均衡 | 262.11 | 0.2571 | 0.3469 | 0.4658 |
| 省地省件 | 250.40 | 0.2530 | 0.4386 | 0.4836 |
| 省电 | 312.56 | 0.2573 | 0.3682 | 0.4180 |
| 省原矿 | 313.49 | 0.2553 | 0.3829 | 0.5388 |
| 自定义 5/20/20/55 | 318.20 | 0.2663 | 0.3909 | 0.3982 |
| 自定义 70/10/15/5 | 259.85 | 0.2624 | 0.3713 | 0.6598 |

[CacheTests.cs](../test/checks/CacheTests.cs) 由 `OptimizationChecks.ps1` 调用。四向搜索复用相同工艺与布局的探测结果，仅在通过实测、场地、几何和序列化往返检查后纳入候选。先比较外接、供料、解锁和缺件等约束，再筛选占地、件数、设备功率和原矿四维非劣点。标准预设同时保留本档独立搜索结果，在既有页数、最大单页、塔数和正常背压上限内重排，必要时回用该结果。纯单项极值首次请求增量采样，并在该组输入内单独保存扩展结果，避免拖动顺序影响普通权重。

LRU 按完整输入快照保存至多 16 组，键逐字节比对，权重不参与键计算。修改库存、科技或场地会重新匹配。进入编辑前移除对应条目，存档切换或重开时清空并阻止旧任务回填。专项检查还覆盖精确产量、外接、站点配置、配送、叠层、增产等级、取消和 LRU 淘汰。

## 取得原版配方快照

`ExportVanilla.cs` 是只用于测试的 BepInEx 插件。仅在按 [原生预检说明](NativePreflight.md) 准备的独立沙盒中导出快照。把沙盒的 `path.txt` 指向沙盒内的 `Documents`，以游戏的 Managed 目录、BepInEx 核心库为引用编译。下面假设 `$copy` 已设为该沙盒的绝对路径。

```powershell
$managed = Join-Path $copy 'DSPGAME_Data\Managed'
$libs = 'mscorlib','System','System.Core','netstandard','Assembly-CSharp','UnityEngine','UnityEngine.CoreModule' |
    ForEach-Object { "/r:$managed\$_.dll" }
$libs += "/r:$copy\BepInEx\core\BepInEx.dll"
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /noconfig /nostdlib+ /target:library @libs "/out:$copy\BepInEx\plugins\Fixture.dll" test\tools\ExportVanilla.cs
if ($LASTEXITCODE) { throw 'fixture compile failed' }
New-Item -ItemType File -Path "$copy\export.once"
```

仅启动沙盒。插件仅在存在一次性标记且游戏文档路径指向隔离目录时运行。原版主菜单加载完毕即写出 `vanilla.tsv` 并退出，未进入存档。后续所有测量复用同一份快照。先用 `Get-FileHash` 核对快照。此文件只用于本机回归，不进入公开包。

## 五组复测

在项目根目录用 Windows x64、PowerShell 7 和 Python 3 执行。`$game` 指向提供托管库的游戏目录，`$fixture` 为本地快照的绝对路径。基线使用原版 `0.10.35.0` 的同一份快照。SHA-256 为 `BC020116CCF10796E261E8C1F597E33E484DB2997A1F4217D4E435AC0FD34CCD`。改变配方库、科技或目标时应重新建立对照。

所有组使用 `-Preference Standard`。前四组分别取均衡、省地省件、省电和省原矿权重，启用 `-AutoSpray` 比较不喷涂与增产方案。`Manual` 使用 `-Preset Balanced` 且关闭自动增产。`-Preference Economy` 是配方路线偏好，与优化权重 `-Preset Economy` 分属两个参数。

### 准备基线和校验脚本

下面的命令从本地标签导出 v0.3.0 的源码和测试，以便两边分别使用各自版本的依赖清单。已有对应版本目录时也可直接设置 `$baseline`。离线脚本仅读取游戏托管库与快照。每项测试启动独立 PowerShell 进程，避免复用其他版本的程序集。

```powershell
$ErrorActionPreference = 'Stop'
$results = Join-Path $PWD "outputs/regression-$(Get-Date -Format yyyyMMdd-HHmmss)"
New-Item -ItemType Directory -Path $results | Out-Null
$baseline = Join-Path $results 'v030'
git archive --format=zip --output="$results/v030.zip" v0.3.0 src test
if ($LASTEXITCODE) { throw 'missing v0.3.0 source' }
Expand-Archive -LiteralPath "$results/v030.zip" -DestinationPath $baseline
Get-FileHash -LiteralPath $fixture -Algorithm SHA256
python test/tools/test_compare_benchmark.py
if ($LASTEXITCODE) { throw 'comparison self-test failed' }
pwsh -NoProfile -File test/checks/verify.ps1 -GameRoot $game
if ($LASTEXITCODE) { throw 'verification failed' }
pwsh -NoProfile -File test/checks/OptimizationChecks.ps1 -GameRoot $game -Fixture $fixture `
    -ScaleBlueprints "$results/scale"
if ($LASTEXITCODE) { throw 'optimization checks failed' }
```

[ResolveSources.ps1](../test/checks/ResolveSources.ps1) 按文件名递归定位源码，重名和当前仓库缺件会报错。复查更早的扁平源码时，`Benchmark.ps1` 和 `LayoutStats.ps1` 还支持 `-Source` 指向 v0.3.0 的模块目录或 v0.2.1 的扁平 `src`，后者需保留同级的旧版 `test`。不同版本的历史 CSV 缺少新计数时，不能推断它们满足 v0.3.0 的稳态条件。

### 运行和逐项对比

每组首轮导出蓝图，三轮都保存 CSV。比较耗时取每轮 168 项 `ms` 之和的中位数。计时易受 JIT、并行负载和硬件影响，应使用同一机器和一致的并发设置。只复核一次布局时可把 `1..3` 改为 `1..1`。

```powershell
foreach ($name in 'Balanced','Compact','Economy','Resources','Manual') {
    $mode = if ($name -eq 'Manual') { @('-Preset','Balanced') } else { @('-Preset',$name,'-AutoSpray') }
    foreach ($round in 1..3) {
        foreach ($stage in 'before','after') {
            $root = if ($stage -eq 'before') { $baseline } else { $PWD.Path }
            $prefix = Join-Path $results "$stage-$name"
            $csv = "$prefix-$round.csv"
            $export = if ($round -eq 1) { @('-Blueprints',"$prefix-pages") } else { @() }
            $tool = "$root/test/tools/Benchmark.ps1"
            if (!(Test-Path $tool)) { $tool = "$root/test/Benchmark.ps1" }  # v0.4.4 及更早
            pwsh -NoProfile -File $tool -GameRoot $game -Fixture $fixture `
                -Preference Standard -Csv $csv @mode @export
            if ($LASTEXITCODE) { throw "benchmark failed $stage $name $round" }
            $rows = @(Import-Csv -LiteralPath $csv)
            $bad = @($rows | Where-Object {
                $_.ok -ne '1' -or $_.met -ne '1' -or $_.fatalBlocked -ne '0' -or $_.steadySideBlocked -ne '0'
            })
            if ($rows.Count -ne 168 -or $bad.Count) { throw "check $csv" }
            if ($round -eq 1) {
                pwsh -NoProfile -File "$root/test/LayoutStats.ps1" -GameRoot $game `
                    -Folder "$prefix-pages" -Csv "$prefix-stats.csv"
                if ($LASTEXITCODE) { throw "layout statistics failed $prefix" }
            }
        }
        python test/tools/CompareBenchmark.py "$results/before-$name-$round.csv" `
            "$results/after-$name-$round.csv" --check-costs --out "$results/check-$name-$round"
        if ($LASTEXITCODE) { throw "regression detected $name $round" }
    }
}
```

[CompareBenchmark.py](../test/tools/CompareBenchmark.py) 按场景检查 `ok` 和 `met`，也接受多份完整 CSV。任一旧版通过而末版丢失该项时，默认写完报告后返回非零退出码。`--report-only` 仅供查看历史差异。`-CasePattern '^cap300$'` 可调试单项，局部 CSV 和 `-LayoutChecks` 的 8 项 CSV 均不进入全量比较。

**质量对照还需核对布局成本。** 以 v0.3.0 或更新的同预设数据为首份 CSV 时，增加 `--check-costs` 会逐项拦截面积、件数、设备功率、原矿当量、页数、带数、塔数或单页最大件数的增加。 用 `case` 对齐同组前后两版，逐项比较 `area`、`parts`、`MW` 与 `raw`，同时核查页数、传送带和各页占地统计。新增达标项或汇总值改善不能抵消单项退化。单页限制、固定指纹、几何样图与原生放置条件按 [布局测试步骤](LayoutTesting.md) 单独验证。

## 统计口径

- 基础组按配方索引枚举唯一产物。1101～1113 范围内目标为 360 件/分，六种矩阵为 10 件/分，其余为 6 件/分。压力组覆盖高流量、分馏、自循环、限件和限高。基础组不预设物流塔，压力组指定行星物流塔、四叠塔口和三级设备偏好。
- 快照默认解锁设备，忽略背包缺件，无本星现成供料。研究站默认 3 层，仓储 2 层。氢、重氢和临界光子作为边界原料，目标产物本身除外。
- `ok` 要求生成成功、蓝图序列化往返、布局、供电、运输和尺寸检查通过。普通图另核对预览中的配方、机数、功率、进料及物料守恒，闭环有专门的回流与槽位检查。失败行可能保留被拒绝的候选数据，成本汇总只统计成功行。
- `met` 要求 `ok=1`、`fulfilment ≥ 1 − 10⁻¹⁰` 且 `fatalBlocked=0`、`steadySideBlocked=0`。多页取各工序持续供给比例的最小值。达标使用双精度满足率，`rate` 列为显示用舍入值，`lateRate` 只用于长链诊断。
- `backpressure` 是稳态达标、无致命堵塞时的主产物背压，包含整数设备取整产生的富余产能。稳态副产物堵塞、分馏重氢出口堵塞、欠产时的主出料堵塞均计入 `fatalBlocked`。`steadySideBlocked` 是其副产物子集。`blocked` 为背压和致命堵塞之和。`waiting` 统计第 60 秒以后的缺料事件，`steadyWaiting` 只统计末段采样窗口。
- `area` 为各页外接矩形格数之和。`parts` 统计全部蓝图实体，`belts` 统计传送带，`lowBelts` 只统计一、二级带。`MW` 沿用生产设备额定功率，未合并物流设施功耗估算。`raw` 根据每分钟外接净流和统一原矿价格折算，可由 `inputs` 复核。
- `ms` 统计从启动搜索至取得结果的耗时，包括预筛、物理布局、仿真和发布前检查。导出蓝图和测试脚本后续校验不计入。`processMs` 记录工艺搜索时间。`candidates` 是工艺候选数，`tested` 统计各轮候选，`forecasts` 统计各轮完整实测结果的使用次数。跨权重复用的探测结果可以重复计数，不能直接据此推断仿真实际执行次数。同构并行副本复用单页结果。
- 仿真假设入料、取货和跨塔供给可持续。分馏按期望流量计算。实际供电、仓储、塔间航程及持续产量需在建成后另行验收。

## 大规模产线与研究站

`OptimizationChecks.ps1` 运行权重、候选池、结构化选项、全设施功率与物流估算、规模等专项。物流测试使用每个塔的入出带标记、每层运力与供需槽模式。塔和配送器按设定充电上限计入，已计入历史 `Power` 的配送能耗不会重复计入 `AuxiliaryMW`。`TotalMW = Power + AuxiliaryMW`，不参与历史 `MW` 排名。

本地航距取半径 200 米行星的四分之一圆周。运输船每段预留两端各 0.1 AU 常规航程，剩余使用曲速。每次到站留 2 秒，最低配额按每秒吞吐乘往返时间除以载货量向上取整。远程翘曲器消耗按两倍每分钟远程货量除以船载量估算。未解锁曲速时显示提示，全量双模式估算不含实际航线竞争。可选参数 `-ScaleBlueprints` 将各页蓝图导出到指定目录，供原生预检。建议使用空目录。

| 条件 | v0.3.0 与 v0.3.1 结果 |
| --- | --- |
| 外接蓝糖原料，600 / 分，普通研究站，三级分拣器 | 30 台，15 层时 2 组，3 层时 10 组，平铺时 30 组 |
| 上例改为一级分拣器 | 8 组，最高 4 层 |
| 外接绿糖原料，2,005 / 分，禁塔，15 层 | 单张 401 台、27 组，共 1,104 件。单页限 900 件时分 2 张，限 300 件时分 4 张 |
| 蓝糖全链，7,200 / 分，禁塔，3 层，单张 300 件 | 60 张独立并行，每张 120 / 分，合计 1,020 台生产设备 |
| 白糖 900 / 分，外接氢、重氢、临界光子，单张 300 件 | 428 张物流塔模块，6,372 台生产设备 |

每页均执行蓝图往返、叠放连接、供电及运输检查。相同并行副本复用单页稳态结果，按实际页数合计物料、产能与件数。各页设备向上取整，拆页后总台数可能高于单张方案。对照用例还会破坏垂直接口并设置无法容纳最小产线的件数上限，以确认拒绝无效蓝图。分页配置覆盖大于 400 张、2,048 张边界和超限拒绝。

## 0.3.3 开局单页回归

用与 Benchmark 相同的原版快照运行。输出目录各自独立，方便直接交给隔离沙盒。

~~~powershell
pwsh -NoProfile -File test/checks/StarterMatrixChecks.ps1 -GameRoot $game -Fixture $fixture -Blueprints "$out\matrix"
pwsh -NoProfile -File test/checks/StarterShopChecks.ps1 -GameRoot $game -Fixture $fixture -Blueprints "$out\shop"
~~~

- 黄带黄爪、无塔。45 蓝糖/分，90 铁矿和 45 铜块/分，原先的 150 件上限会触发两份 146 件的并行线。共用上游后，三层、两层、平铺分别为 60、84、104 件，全部单页。铜矿起步，三层、两层为 69、93 件。另测 30、60、90/分、旋转场地和不能容纳单页的边界。小于等于 90/分的原版路线会尝试紧凑布局，仍由正式仿真检查供料、产能和出口。
- 开局超市固定选传送带、分拣器，其余五类取所有子集。模拟每类各补一组，以所有货架首次出货和全部补满的秒数衡量。再加电力感应塔、制造台 Mk.I、电弧熔炉的五件组合，纯矿方案从 139 件、1 座铁块炉、2883/3539 秒变为 134 件、5 座铁块炉、54/707 秒。31 个组合不超过 150 件，七件全选为 162 件，在 300 件上限下单页验证。
- 原版 0.10.35.0 隔离沙盒预检覆盖 13 张蓝糖图和 32 张超市图，45/45 通过，condition 为空、built=0。预检验证原生粘贴条件，补货时间和产能来自离线模拟。实际产量还受供电、带头来料和出口影响。

## 钢材供矿与尾炉回归

~~~powershell
pwsh -NoProfile -File test/checks/SteelChecks.ps1 -GameRoot $game -Fixture $fixture -Blueprints "$out\steel"
pwsh -NoProfile -File test/checks/ResourceSurveyChecks.ps1 -GameRoot $game
~~~

- 目标取 20、30、60、80、90、120、130、160、180、240 钢材/分，交叉 3 档带和 4 档分拣器，另测 2 张旋转图和 1 张限宽图。123 张电弧炉单页图的传送带均为地面带。另测自动选档、外接铁块、场地拒绝和按供量调整目标。
- 下表对照公开版 0.3.3（`02a2c17`）和紧排方案，固定电弧熔炉、一级带、一级分拣器、电力感应塔。尺寸按蓝图拖框统计，不含外接矿机及接入带。两版均允许 900 件，紧排版在 150 件上限下生成的三张图与 900 件上限时的建筑数据逐字节相同。

| 钢材/分 | 紧排版铁矿/分 | 0.3.3 尺寸 · 件数 | 紧排尺寸 · 件数 | 拖框面积减少 |
| ---: | ---: | ---: | ---: | ---: |
| 60 | 180 | 15×9 · 47 | 7×9 · 29 | 53.3% |
| 90 | 270 | 23×9 · 76 | 14×8 · 49 | 45.9% |
| 180 | 300 + 240 | 33×18 · 169 | 27×9 · 105 | 59.1% |

- 正对排法保留两格直连，黄爪每把 45/分，需两把。错位排法将钢炉横移一格，侧槽间可用一格分拣器，黄爪每把 90/分。两排正对时直接压到三格中心距会触发原生 `TooClose`。均衡权重同时考虑件数，180 钢材/分换绿爪后选 25×10 的 101 件方案。只看面积时可选 27×9 的 105 件方案。
- 常规产线在输出蓝图前检查直线进出带下方的占用，包括加长带段的内部。均衡组对照中有 92 张图共 1,567 节带回到地面。原版 0.10.35.0 隔离粘贴预检覆盖这 92 张、上述 123 张钢材图和 3 张 360 钢材/分的预设图，共 218/218，全部 `accepted=1`、`condition` 为空、`built=0`。结果仅覆盖预检所用位置，未做通电实产验收。
- 逐秒模拟按进料带顺序扣除已取物料，按每种原料的合计实送量限制输入。90 目标投矿 180、270、300，每分钢材依次为 60、90、100。测试检查头尾带量及每对炉的供给，达标时不会把剩余产能视为缺料。130 目标投矿 390 时，黄带拆为 240 与 150 两条独立进带，绿带可用一路。多路试算以料能按需分配为前提，不能自动追踪图外合流、分流和其他用户抢料。

## 跨产线限量供料回归

从项目根目录运行以下命令。用 `$game` 指向本机原版游戏，`$fixture` 指向只读原型快照。仅在需要记录额外供料测试时指定 `-SupplyCsv`，常规基准与旧源码对比不传此参数。

~~~powershell
$out = Join-Path $PWD 'build/supply'
$null = New-Item -ItemType Directory -Force $out
./test/checks/EarlySupplyChecks.ps1 -GameRoot $game -Fixture $fixture -Csv "$out/early.csv" -Blueprints "$out/pages"
./test/checks/ModuleSupplyChecks.ps1 -GameRoot $game -Fixture $fixture
./test/checks/SpecialSupplyChecks.ps1 -GameRoot $game -Fixture $fixture
foreach ($name in 'Balanced','Compact','Economy','Resources','Manual') {
    $preset = if ($name -eq 'Manual') {'Balanced'} else {$name}
    $auto = $name -ne 'Manual'
    ./test/tools/Benchmark.ps1 -GameRoot $game -Fixture $fixture -Preset $preset -AutoSpray:$auto -Csv "$out/$name.csv" -SupplyCsv "$out/$name-feed.csv" -Blueprints "$out/$name-pages"
}
~~~

常规基准检查满供产量、几何、供电及往返序列化。供料回归另取相同方案，从空带开始，用未取整的配方净需求限制每种原料的所有带头合计来料。独立测按标注量、所有原料减半、用量最大的单一原料减半、全部断料。增产剂保持充足。分馏只扣新氢，自循环保留启动种料。拆页按需求共享外料，逐页回传实际出口与副产物，假定运输及时。多个产品出同一页时，用需求上限和有限接收缓冲模拟积压。工厂外的矿机接线、分带、抢料、船队与供电情况需现场确认。

- `initial` 记录常规时长的限料读数。`first` 为首件抵达秒数，拆页不合并各页首件。`exact`、`half`、`weak` 取 6 小时仿真末 3 小时，炼油循环和分馏沿用各自末窗。`cut` 为断料的末窗交货率。`maxBudget` 用于普通单页，取按量及全减半两次累计交货与供料预算之比的较大值。空缺数值用 -1 表示。
- `strict=1` 要求按量测得出货达标且 `AutoPlan.Safe` 通过。未过的保留 `short`，再单独测 24 小时末 3 小时、6 小时全外料增加 5%。两者仍未达标时按物品 ID 顺序逐一测试单一原料增加 5%，`oneInput` 与 `oneRate` 记录首个达标的物料与测量值。补测不改写严格结果。
- 脚本对缺行、异常、全断料仍出货、减料无响应、普通单页累计超预算、按量停产或副产物堵塞、补测均未解决的短缺报错。退出成功仍需检查严格达标数。开局专项另逐种断料与限至 60%，核对爪距、按实际档位的带爪运力和累计守恒。

旧版 `73b5a91` 基线，游戏 0.10.35.0 的 151 个产物加 17 个压力场景。满供单列。其余四列从左到右只统计首次达标的场景，后面三列属于补测。

| 模式 | 满供 | 6 小时按量 | 延长至 24 小时 | 全外料加 5% | 单项加 5% |
|---|---:|---:|---:|---:|---:|
| Balanced | 168 | 143 | 11 | 11 | 3 |
| Compact | 168 | 146 | 7 | 12 | 3 |
| Economy | 168 | 145 | 11 | 11 | 1 |
| Resources | 168 | 134 | 15 | 19 | 0 |
| Manual | 168 | 147 | 8 | 10 | 3 |
| 合计 | 840 | 715 | 52 | 63 | 10 |

同样按目标 6/分测试，六个引力透镜和黑雾引力透镜组合只将铁矿从 252 增至 264.6/分，四个位面过滤器组合只将石矿从 36 增至 37.8/分，均达到 6/分。这是特定配方与布局的实测值，不能当作所有产线通用的原料系数。单页存在回收与外补共用同一物料的情况时，规划器另测 7200 秒，淘汰发生副产物堵塞且未达标的候选。新版增加了下文所述的限量供料复核。24 小时和加料补测仍只在离线审计运行。

开局 19 种产品的 336 个档位和产量组合单页通过，单项减料及断料各 516 次。拆页 7 组与回用启动 2 组通过，分馏和自循环 23 张布局共 100 个条件通过。隔离沙盒对黄带一级爪 28 张和两张回用改选样图做原生粘贴预检，30/30 接受、condition 为空、built=0。这里没有在实际存档建造或长期测产。

## 跨产线紧凑布局对照

此节记录提交 `2facb85` 的历史对照。最新数据见下节。

对照组为 `73b5a91`。每组使用相同 168 个场景，合计 670 个常规产线、140 个拆页方案和 30 个分馏或炼油回路。Manual 使用均衡权重，关闭自动增产。占地按各页拖框的宽乘高求和。高架带按 `LayoutStats.ps1` 的 raised 列统计。各列从旧版指向新版。

| 模式 | 满供达标 | 6 小时按量达标 | 总占地（格） | 总件数 | 高架带（节） |
|---|---:|---:|---:|---:|---:|
| Balanced | 168 → 168 | 143 → 147 | 575,468 → 499,817 | 167,577 → 156,398 | 29,523 → 24,437 |
| Compact | 168 → 168 | 146 → 152 | 536,891 → 470,759 | 156,428 → 146,053 | 29,014 → 24,003 |
| Economy | 168 → 168 | 145 → 149 | 637,291 → 554,580 | 189,774 → 177,288 | 31,887 → 26,588 |
| Resources | 168 → 168 | 134 → 142 | 651,667 → 569,905 | 192,211 → 180,083 | 36,550 → 32,195 |
| Manual | 168 → 168 | 147 → 153 | 574,783 → 509,443 | 173,805 → 163,502 | 27,862 → 20,502 |
| 合计 | 840 → 840 | 715 → 743 | 2,976,100 → 2,604,504 | 879,795 → 823,324 | 154,836 → 127,725 |

- 618 项占地缩小，686 项件数下降。总页数保持 2,837。逐项检查占地、件数、页数、传送带数、设备 MW 与原料折价，均无增加，原已达标的项目无掉项。总带数由 758,123 降至 702,586。逐页对比高架带数，无增加。
- 仍有 97 项在标注量下未达标。按补测首次达标条件分组，33 项在 24 小时窗口达标，58 项在所有外料增加 5% 后达标，6 项在单项外料增加 5% 后达标。补测结果独立计数，不能据此给全部原料统一加量。
- 先按原权重确定工艺候选，再在现有拓扑上压缩。保护机器占地、带口、喷涂点、不同带速的交界和分拣器作业路径。水平与垂直轴分别收缩，整段降带前检查半格交叉与空口。保留能通过供电、几何、运力与仿真的改良方案。替换已有可行方案前另做 6 小时限量供料复核。仍受搜索预算、走线顺序和地形限制，无法保证全局最小面积。
- 五组并行测试，首次规划耗时中位数从 125.0 增至 189.8 毫秒，含搜索和额外复核。受并发负载影响，仅供参考。权重切换命中 126/126，各组中位数 0.125 至 0.133 毫秒，最慢 1.50 毫秒。
- LayoutChecks 8/8 单页无塔，StableLayouts 的八张基准指纹不变。开局供料 336 项、钢材 123 张、分馏与自循环 100 个供料条件通过。电动机 120/分的二级带爪库存用例在 250 件上限下用 223 件单页完成，在 200 件上限下分两页，验证库存与塔间交接。
- 原版 0.10.35.0 隔离预检只检查粘贴。2,837 页按蓝图载荷去重，1,305/1,305 通过，额外专项样本 790/790 通过。均为 `accepted=1`、`condition` 为空、`built=0`。旧版省地组 base-2208 和 base-3008 的对向分拣器碰撞在新版通过。未在实际存档通电测产。

分别在两版按上节导出五组 CSV、供料记录与蓝图，令 `$old` 和 `$new` 指向对应输出目录。用新版脚本复核两版。

~~~powershell
python test/CompareCompaction.py $old $new --out build/compaction --check-costs
foreach ($folder in $old,$new) {
    foreach ($name in 'Balanced','Compact','Economy','Resources','Manual') {
        ./test/LayoutStats.ps1 -GameRoot $game -Folder "$folder/$name-pages" -Csv "$folder/$name-stats.csv"
    }
}
~~~


## 二维布局与货架补货对照

本节对照 `2facb85` 和 0.3.4 的布局实现 `eeb9235`。两版使用同一份原版配方快照，五组并行。Manual 使用 Balanced 权重，关闭自动喷涂。下表的总占地为各页包围盒格数之和。按量供料从空带启动，按未取整的标注量持续输入 6 小时，统计后 3 小时。满供与按量供料分别计数。

| 组别 | 满供 | 按量供料 | 占地 | 件数 | 传送带 | 高架段 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Balanced | 168/168 | 147 → 149 | 499817 → 490066 | 156398 → 153758 | 134005 → 131413 | 24437 → 23805 |
| Compact | 168/168 | 152 → 155 | 470759 → 459185 | 146053 → 143207 | 125852 → 123064 | 24003 → 23397 |
| Economy | 168/168 | 149 → 153 | 554580 → 543309 | 177288 → 174342 | 150000 → 147115 | 26588 → 25846 |
| Resources | 168/168 | 142 → 143 | 569905 → 558666 | 180083 → 177378 | 155297 → 152624 | 32195 → 31616 |
| Manual | 168/168 | 153 → 154 | 509443 → 500363 | 163502 → 160867 | 137432 → 134842 | 20502 → 19812 |
| 合计 | 840/840 | 743 → 754 | 2604504 → 2551589 | 823324 → 809552 | 702586 → 689058 | 127725 → 124476 |

- 原已达标的项目没有掉项。224 项占地缩小，250 项件数下降。逐项比较面积、件数、页数、带数及原料折价均无增加。仍未通过按量供料的 86 项中，27 项延长至 24 小时达标，53 项在全部进料增加 5% 后达标，6 项在单项增量后达标。补测不计入 754 项。
- 超级磁场环在 Balanced、Compact、Economy、Manual 四组及无线输电塔在 Economy 组，额定设备功耗各增加 1.44 MW。Economy 的湮灭约束球少用 26 节带，高架段增加 25 节。这六项均由未达标变为按量达标。比较脚本的 `--check-costs` 会报告功耗增加。
- 首次规划中位耗时 159.69 → 104.81 毫秒。权重切换命中 126/126，最慢 1.423 毫秒。时延受机器负载影响。短时筛选和提前收敛只用于搜索淘汰，专项另做完整供料复核。170 组提前判定与完整仿真结论一致。
- 开局和标准均衡各 17 项均为无塔单页，按量达标，无致命或副产物堵机，高架合计 258 → 0。开局钢材 90、180/分为对齐炉组分别多占 5、7 格。旧版电动机 6/分超出 150 件，图示旧版为放宽上限后取得的参照。红糖以外接氢为前提。搜索有预算，不能证明全局最小。
- 开局超市验证 64 组及另两组各 255 个五至八件套。第一组穷举按 5/6 件上限 150、7/8 件上限 300 组合检查时，126 个五件套与 66 个六件套从原矿生产，18 个六件套需要外接零件。统一上限 300 后 255 组都能从原矿生产。各组均单页补满，首件最慢 1039 秒。限容箱装满会停机，超市看各货架出首件和补满时间。报告会标出新旧外接物料不同的组合。
- LayoutChecks 8/8 无塔单页，StableLayouts 指纹未变。开局供料 336 项、钢材 124 张、分馏及自循环 100 组供料条件通过。原版 0.10.35.0 隔离预检覆盖基准与前期对照 1317 张、超市 357 张、其他专项 656 张，跨批去重 2256 张。全部 accepted=1，condition 为空，built=0。只预检粘贴，未在玩家存档施工或实测产量。

用旧版源码目录 `$oldSrc` 和新版脚本分别导出到新的空目录。下列命令在仓库根目录运行，`$game` 与 `$fixture` 取值同本文件前文。完整补货穷举可追加 `-Exhaustive`，统一 300 件再追加 `-LargerCap`。用第二对 `--mall-old` 与 `--mall-new` 参数可把穷举结果一并加入报告。

~~~powershell
$common = @{ GameRoot=$game; Fixture=$fixture }
./test/checks/TopologyChecks.ps1 @common -Source $oldSrc -Output build/old-lines
./test/checks/TopologyChecks.ps1 @common -RequireSingle -Output build/new-lines
./test/checks/StarterShopChecks.ps1 @common -Source $oldSrc -Baseline -Blueprints build/old-shop
./test/checks/StarterShopChecks.ps1 @common -Blueprints build/new-shop
foreach ($shop in 'build/old-shop','build/new-shop') {
    ./test/checks/TopologyChecks.ps1 @common -ReadPages -Output $shop
}
python test/TopologyReport.py build/old-lines build/new-lines --mall-old build/old-shop --mall-new build/new-shop --check --out build/Topology.html
~~~

## 开局四货架的首次出货与限量供矿

在上面的 PowerShell 环境中运行以下检查。四件套从传送带、分拣器、储物仓、电力感应塔、风力涡轮机、制造台、电弧熔炉、采矿机、矩阵研究站、火力发电厂中任选四件。每件备一组，使用一级设备，禁止额外接入中间件。

~~~powershell
./test/checks/StarterShopChecks.ps1 @common -Four -Source $oldSrc -Baseline -Blueprints build/old-four
./test/checks/StarterShopChecks.ps1 @common -Four -Blueprints build/four
./test/checks/StarterShopChecks.ps1 @common -Four -LargerCap -Blueprints build/four-300
~~~

`-Baseline` 只导出历史结果。新检查要求所有组合单页、地面带、纯原矿、各货架 90 秒内出首件、30 分钟内全补满，并校验进料、爪速、供电净空和蓝图往返。限量试算沿用同一张图的真实取料顺序。供给量按整条原料入口计，其他原料保持满供。

| 150 件上限，210 组 | 纯原矿 | 60 秒内全品出货 | 90 秒内全品出货 |
| --- | ---: | ---: | ---: |
| 0.3.4 `d03259f` | 195 | 98 | 149 |
| 改进后 | 210 | 163 | 210 |

旧版有 15 组改用零件入口。对照同样纯原矿的 195 组，109 组最后一个货架更早收到首件，其余持平。32 组整批补满变慢，最多增加 107 秒。提早全品出货和整批备齐分开计量。

矩阵研究站、采矿机、电弧熔炉、火力发电厂各 50 件的回归样例为 `four-power.txt`。原矿标记 2700 铁矿、550 铜矿、700 石矿是本批净用量。4 座铁块炉与 2 座磁铁炉满负荷合计消耗 320 铁矿/分。铜矿、石矿满负荷分别为 60、120 件/分。低于此速度时仍可补货，后面的取料口可能延迟。

| 铁矿/分 | 研究站首件 | 采矿机首件 | 电弧熔炉首件 | 火电厂首件 | 全部备齐 |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 320 | 38 秒 | 38 秒 | 45 秒 | 24 秒 | 1004 秒 |
| 300 | 42 秒 | 44 秒 | 44 秒 | 24 秒 | 1004 秒 |
| 180 | 205 秒 | 280 秒 | 156 秒 | 56 秒 | 1246 秒 |

以上时间来自一秒步长的流量模拟。首件按累计入箱达到一件计，另查前 120 秒的累计量，防止只出一件后长时间卡住。原生粘贴预检在独立空沙盒执行，要求 `accepted=1`、`condition` 为空、`built=0`。预检只证明空地可粘贴，实际产量仍须在供电、供矿正常的存档里核对。

## 共轨布局与供料验收

对照 0.3.4 和 0.3.5（布局实现 73c8791）。五组各 168 项，使用同一份原版配方与产量快照。前四组开启自动喷涂，Manual 采用均衡权重并关闭自动喷涂。按量供料从空带启动，按未取整用量连续模拟 21,600 秒，统计后 10,800 秒。满供单独验证。面积为所有页面拖框格数之和。

| 预设 | 满供 | 按量供料 | 页数 | 总面积 |
| --- | ---: | ---: | ---: | ---: |
| Balanced | 168 → 168 | 149 → 168 | 579 → 540 | 490,066 → 281,616 |
| Compact | 168 → 168 | 155 → 168 | 536 → 494 | 459,185 → 245,585 |
| Economy | 168 → 168 | 153 → 168 | 568 → 537 | 543,309 → 341,475 |
| Resources | 168 → 168 | 143 → 168 | 597 → 570 | 558,666 → 348,482 |
| Manual | 168 → 168 | 154 → 168 | 557 → 511 | 500,363 → 284,707 |
| 合计 | 840 → 840 | 754 → 840 | 2,837 → 2,652 | 2,551,589 → 1,501,865 |

- 无塔 644 页的 3,354 个外接口中，3,167 个在外圈，其余 187 个沿带口外向有无障碍直线通道。朝向属于软偏好，仍可能从多面接带。
- 均衡档含塔页的机器区外占比由 72.37% 降到 52.83%，按塔距判定的赤道限定页从 15/454 降至 2/413。五档均无原单页反向拆页。均衡档每项生产设备额定功耗和原矿折价均未增加。
- 全套面积较 0.3.4 下降 41.1%，较中间版本 3e2b28f 增加 5.0%。保留喷涂、接带空间和塔距会让部分图变大。省地档可能为单页牺牲原矿消耗，例如 base-5103 的无喷涂方案。请核对成本提示。
- DSP 0.10.35.0 隔离沙盒原生粘贴预检覆盖 2,652 张产线页和 8 张 LayoutChecks 专项图。全部 accepted=1，condition 为空，built=0。预检只核对空地可粘贴性，按量测试采用模块可交付预算，真实产量受供电、物流运输与进出料影响。

复测方法见[布局测试](LayoutTesting.md)，使用 LineAcceptance.py、PortAudit.py 和 LayoutBoard.py 检查逐项差异。
