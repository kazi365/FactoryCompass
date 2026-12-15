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
- `met` 还要求模拟满足率至少 0.999999。取判断前的浮点结果。失败计为未达标。多页按各工序可持续供给比例的最小值计算。默认时间窗沿用原有普通图口径，额外长链试算不参与排名或达标判定。
- `area` 为各页外接矩形格数之和。`parts` 包括带、分拣器、供电设施等全部蓝图实体。`belts` 是其中的传送带件数，`lowBelts` 统计一、二级带。`MW` 仅为生产设备额定功率。`ports` 统计接入物流塔的带口，含副产物。`ms` 只计规划搜索时间，含预筛及仿真，不含读库、写文件、校验及游戏建造。
- `tested` 计入生成的候选图，`forecasts` 是新版本完整模拟数，包含缺料重试、分馏另一种喷涂状态以及长链复测。拆页并联的同构副本复用容量结果。旧版不提供该计数。供电波动、仓满与船队航程均留给现场验收。
