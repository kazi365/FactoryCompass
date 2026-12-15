# FactoryCompass 原版回归

在 Windows x64、PowerShell 7 和对应游戏版本下运行。测试不写入玩家蓝图库，不需要向更新服务器发送请求。

## 取得原版配方快照

`ExportVanilla.cs` 是只用于测试的 BepInEx 插件。在单独的、仅安装测试加载器的游戏副本中使用。把副本的 `path.txt` 指向副本内的 `Documents`，以游戏的 Managed 目录、BepInEx 核心库为引用编译。下面假设 `$copy` 已设为该测试副本的绝对路径。

```powershell
$managed = Join-Path $copy 'DSPGAME_Data\Managed'
$libs = 'mscorlib','System','System.Core','netstandard','Assembly-CSharp','UnityEngine','UnityEngine.CoreModule' |
    ForEach-Object { "/r:$managed\$_.dll" }
$libs += "/r:$copy\BepInEx\core\BepInEx.dll"
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /noconfig /nostdlib+ /target:library @libs "/out:$copy\BepInEx\plugins\Fixture.dll" test\ExportVanilla.cs
if ($LASTEXITCODE) { throw 'fixture compile failed' }
New-Item -ItemType File -Path "$copy\export.once"
```

启动副本。插件仅在存在一次性标记且游戏文档路径指向隔离目录时运行。原版主菜单加载完毕即写出 `vanilla.tsv` 并退出，未进入存档。两次测量复用同一份快照。先用 `Get-FileHash` 核对快照。此文件只用于本机回归，不进入公开包。

## 基准与比较

以项目根目录为工作目录。将 `$game` 指向提供托管库的原版游戏，把 `$oldSrc` 指向待比较的上一版源码目录。基线必须在改算法前留存，也可用旧版源码复核。

[ResolveSources.ps1](ResolveSources.ps1) 递归定位源码，重名文件会报错。当前仓库缺少必需文件时会直接停止。`Benchmark.ps1` 和 `LayoutStats.ps1` 的 `-Source` 也支持 0.2.1 的扁平 `src/`，旧版基准要保留与该目录同级的原版 `test/`。旧版按实际存在的编译单元运行，折算原矿时沿用当前价格。

```powershell
$fixture = Join-Path $copy vanilla.tsv
$common = @{GameRoot=$game; Fixture=$fixture}
pwsh -NoProfile -File test/verify.ps1 -GameRoot $game
& ./test/Benchmark.ps1 @common -Source $oldSrc -Csv before.csv
& ./test/Benchmark.ps1 @common -Csv after.csv -Blueprints sample
python test/CompareBenchmark.py before.csv after.csv --out comparison
```

比较脚本也接受多份 CSV，按命令行顺序输出每一阶段汇总，首尾两份用于逐项对比。默认逐个检查 168 个用例。前面任一版本校验通过或模拟达标，末版却失去该结果时，脚本在写完报告后返回非零退出码。新增达标项不能抵消退步。仅需查看历史差异时可加 `--report-only`。请为各路线分别比较，新 CSV 会检查路线、场地宽度和禁用塔设置，旧 CSV 缺少路线列时需自行确认路线相同。单项调试可加 `-CasePattern '^cap300$'`，只生成该用例，不能拿部分数据跑总表。每次启动独立的 PowerShell 进程，避免在同一进程内加载冲突的 DLL。

`-Blueprints` 保存的蓝图可以用 `test/LayoutStats.ps1` 统计占地和带量。只有游戏托管库、没有完整游戏时的运行方法，以及 improve-layout 的对比记录，见 [布局测试方案](LayoutTesting.md)。

## 单页回退和逐项检查

把 `$oldSrc` 指向待比较版本的 src 目录。下列命令在 PowerShell 7 下使用同一组游戏托管库和本地快照，分别检查三个路线。若已有同口径的基准 CSV，可直接用比较脚本。

```powershell
New-Item -ItemType Directory -Force outputs | Out-Null
python test/test_compare_benchmark.py
if ($LASTEXITCODE) { throw 'comparison self-test failed' }
pwsh -NoProfile -File test/Benchmark.ps1 -GameRoot $game -Fixture $fixture -LayoutChecks -Csv outputs/layout-checks.csv
if ($LASTEXITCODE) { throw 'layout checks failed' }
foreach ($route in 'Standard','Rare','Economy') {
    foreach ($stage in 'before','after') {
        $src = if ($stage -eq 'before') { $oldSrc } else { 'src' }
        pwsh -NoProfile -File test/Benchmark.ps1 -GameRoot $game -Fixture $fixture -Source $src -Preference $route -Csv "outputs/$stage-$route.csv"
        if ($LASTEXITCODE) { throw "benchmark failed $stage $route" }
    }
    python test/CompareBenchmark.py "outputs/before-$route.csv" "outputs/after-$route.csv" --out "outputs/check-$route"
    if ($LASTEXITCODE) { throw "regression detected $route" }
}
```

`-LayoutChecks` 单独运行 8 个固定场景，覆盖场地 80×100、79×97、131×153、塔未解锁、单页 2,535 件边界和 1610、2014 的吞吐。每张必须单页、无塔、通过原有校验且达标。它的 CSV 不与 168 项全量基准混用。

## 切换路线进行预览核对

默认路线为 `Standard`。在 0.2.1 源码上，可以用相同快照补跑 `-Preference Rare` 和 `-Preference Economy`。例如只复测基础集时运行下列命令。为每种偏好保留单独的输出文件。

```powershell
pwsh -NoProfile -File test/Benchmark.ps1 -GameRoot $game -Fixture $fixture -CasePattern '^base-' -Preference Rare -Csv rare.csv
pwsh -NoProfile -File test/Benchmark.ps1 -GameRoot $game -Fixture $fixture -CasePattern '^base-' -Preference Economy -Csv economy.csv
```

## 口径

- 151 个唯一物品由配方索引动态枚举，不重复计算多配方物品。1101 至 1113 范围内的产物为 360/分，六种矩阵为 10/分，其他为 6/分。再跑 17 个单列的高流量、强制闭环和限件限高用例。
- 全解锁模拟，忽略背包缺件，无喷涂，无本星现成供料。氢、重氢、临界光子作为边界原料，成品自身除外。基础套件不预设物流站，压力组允许四叠行星物流站。
- `ok` 要求生成、序列化往返、布局、供电、物料运输和尺寸检查全部通过。闭环有专用回流与端口检查。0.2.1 还核对普通图的预览、配方、机器、功率和净物料守恒。失败行的几何值可能是被拒绝的候选图，汇总仅统计成功行。
- `met` 还要求模拟满足率至少为 1 − 10⁻¹⁰，且致命堵塞和稳态副产物堵塞均为零。满足率按双精度往返格式保存。无新计数的旧 CSV 保留原阈值 0.999999。失败计为未达标。多页按各工序可持续供给比例的最小值计算。默认时间窗沿用原有普通图口径，额外长链试算不参与排名或达标判定。
- `area` 为各页外接矩形格数之和。`parts` 包括带、分拣器、供电设施等全部蓝图实体。`belts` 是其中的传送带件数，`lowBelts` 统计一、二级带。`MW` 仅为生产设备额定功率。`ports` 统计接入物流塔的带口，含副产物。`ms` 只计规划搜索时间，含预筛及仿真，不含读库、写文件、校验及游戏建造。
- `tested` 计入生成的候选图，`forecasts` 是新版本完整模拟数，包含缺料重试、分馏另一种喷涂状态以及长链复测。拆页并联的同构副本复用容量结果。旧版不提供该计数。供电波动、仓满与船队航程均留给现场验收。


## 0.3.0 的规划与测量

原版快照与上文相同。在项目根目录运行脚本，`$fixture` 指向同一份 `vanilla.tsv`，`$results` 指向全新的空目录。每次脚本单独运行 PowerShell 进程，避免复用已加载的程序集。`$game` 指向本机游戏目录，离线阶段只读取托管库。

```powershell
New-Item -ItemType Directory -Path $results -Force
pwsh -NoProfile -File test/OptimizationChecks.ps1 -GameRoot $game -Fixture $fixture -ScaleBlueprints "$results\scale"
pwsh -NoProfile -File test/GeometryChecks.ps1 -GameRoot $game -Fixture $fixture -Blueprints "$results\examples"
foreach ($name in 'Balanced','Compact','Economy','Resources','Manual') {
    $argsForMode = if ($name -eq 'Manual') { @('-Preset','Balanced') } else { @('-Preset',$name,'-AutoSpray') }
    foreach ($round in 1..3) {
        $export = if ($round -eq 1) { @('-Blueprints',"$results\$name") } else { @() }
        pwsh -NoProfile -File test/Benchmark.ps1 -GameRoot $game -Fixture $fixture -Csv "$results\$name-$round.csv" @argsForMode @export
        if ($LASTEXITCODE -or @(Import-Csv "$results\$name-$round.csv" | Where-Object met -eq 1).Count -ne 168) { throw "$name $round" }
    }
    pwsh -NoProfile -File test/LayoutStats.ps1 -GameRoot $game -Folder "$results\$name" -Csv "$results\stats-$name.csv"
}
```

- 基准用 `Standard`，不自动假设未知珍奇矿存在。17 个压力案例沿用固定三级机器、四叠塔口等原始约束。`Manual` 是均衡权重、关闭增产的对照组。`AutoSpray` 允许候选比较不喷和三级增产，未强制喷涂。计算器中需选择三级增产剂、额外产出和分层。
- `ms` 记录单个目标选出最终方案的耗时，含物理布局、候选仿真和发布前检查。比较每轮 168 行之和的三轮中位数。`processMs` 只计工艺搜索，初次调用含 JIT，5 个显式指定环路的案例绕过普通候选搜索。`candidates` 是送往布局的工艺数，必要时另试原路线。
- `raw` 为每分钟外接净流按相同原矿价格折算之和，`inputs` 列可复算。向 `-Source` 传入旧版 0.2.1 的 src 时，需保留旁边对应版本的 test。复跑以旧版解算器和新版价格表记录基线原矿、阻塞和等待，旧版多页统计可能缺少子页阻塞。
- `waiting` 是第 60 秒以后设备的输入不足次数，`steadyWaiting` 仅计末段采样窗口。等待期间仍输出达标的方案可以保留。连续生产仅统计稳态窗口内的堵塞。主输出满带时继续仿真到采样结束，达标时记为 `backpressure`，包含整数取整导致的富余产能。副产物出口与分馏重氢出口在稳态受阻、未达标时的出料受阻均记入 `fatalBlocked`。副产物子集同时计入 `steadySideBlocked`。旧列 `blocked` 表示全部稳态受阻事件，仅供诊断，缺料掉产也会被拒绝。出图假定入料和取料畅通，塔间运力充足。分馏属于期望流量模型。实际运行必须另测。
- `outside` 按 1 减去所有页的 `blockW × blockH` 之和除以总面积。单页单机的边界仍按 3 × 3 计算。请保留原口径。`LayoutChecks` 单独要求 8 例均为无塔单页。日志逐候选输出初选、原走带重试、拆页和发布结果，包括尺寸、最大件数、运输上界、实测产量与堵塞分类。
- 原生槽位核实、隔离沙盒和原生预检见 [NativePreflight.md](NativePreflight.md)。请勿把测试插件装入日常游戏或发行包。

### 大规模产线与研究站

`OptimizationChecks.ps1` 默认运行 `ScaleTests.cs`。可选参数 `-ScaleBlueprints` 将各页蓝图导出到指定目录，供原生预检。建议使用空目录。

| 条件 | 本次结果 |
| --- | --- |
| 外接蓝糖原料，600 / 分，普通研究站，三级分拣器 | 30 台，15 层时 2 组，3 层时 10 组，平铺时 30 组 |
| 上例改为一级分拣器 | 8 组，最高 4 层 |
| 外接绿糖原料，2,005 / 分，禁塔，15 层 | 单张 401 台、27 组，共 1,104 件。单页限 900 件时分 2 张，限 300 件时分 4 张 |
| 蓝糖全链，7,200 / 分，禁塔，3 层，单张 300 件 | 60 张独立并行，每张 120 / 分，合计 1,020 台生产设备 |
| 白糖 900 / 分，外接氢、重氢、临界光子，单张 300 件 | 428 张物流塔模块，6,372 台生产设备 |

每页均执行蓝图往返、叠放连接、供电及运输检查。相同并行副本复用单页稳态结果，按实际页数合计物料、产能与件数。各页设备向上取整，拆页后总台数可能高于单张方案。对照用例还会破坏垂直接口并设置无法容纳最小产线的件数上限，以确认拒绝无效蓝图。分页配置覆盖大于 400 张、2,048 张边界和超限拒绝。
