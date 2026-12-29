# 测试

平时只用 [flow](flow/README.md)：双击 `flow/run.cmd`，在打开的网页上点「快速测试」。它会编译插件、跑检查、出图，再用游戏自己的代码查图纸能不能放下、模拟产线。

| 目录 | 内容 |
| --- | --- |
| [flow](flow/README.md) | 一键测试、网页测试台和产线模拟 |
| [checks](checks/) | 各项离线检查，flow 会自动调用 |
| [tools](tools/) | 日常测试用不到的工具 |

## 单独跑一项检查

需要 PowerShell 7 和游戏的 `DSPGAME_Data\Managed`。每项用一个新的 PowerShell 进程：

```powershell
pwsh -NoProfile -File test\checks\UiChecks.ps1
pwsh -NoProfile -File test\checks\LatitudeChecks.ps1 -GameRoot $game -Fixture $fixture
```

`$game` 是含有 `DSPGAME_Data` 的目录。`$fixture` 是原版配方快照，由 `tools\ExportVanilla.cs` 导出，方法见 [Benchmark](../docs/Benchmark.md)。

`MineGameChecks.ps1` 要先跑过一次 flow（它用编译好的模拟引擎），`-Fixture` 给导出的 `GameData` 目录，不是配方快照。`-Part Work` 查旁边有建筑、接电和开采，`-Part Wire` 查远处接电，`-Part Lines` 查普通采矿机和传送带的排法，`-Part Haul` 在带子出口数矿石（`-Speed` 是采矿速度倍数），`-Part Near` 查旁边有建筑、整排传送带和围墙，`-Part Batch` 查勾选的几片矿依次建起来，`-Part Deploy` 查整颗星球的矿一起部署（`-Fields` 是每个种子查几颗星球），`-Part Rings` 比较三种排法，`-Part Rules` 查坡地、混矿、水面和挡路的矿点，`-Seeds 11,12 -Fields 10` 换星球和片数。

`ShopSaveHookChecks.ps1` 要用 BepInEx 自带的 `0Harmony.dll`，flow 不跑它，发版前在装了 BepInEx 的电脑上单独跑。

## 工具

| 文件 | 用途 |
| --- | --- |
| `Benchmark.ps1`、`CompareBenchmark.py` | 跑 168 个固定场景，比较两个版本 |
| `ExportVanilla.cs`、`ExportPower.cs` | 游戏更新后，重新导出原版配方和发电数据 |
| `NativePreflight.cs.in` | 在游戏里批量检查蓝图能不能放，见 [NativePreflight](../docs/NativePreflight.md) |
| `guard.py` | 提交前扫描游戏文件、反编译的源码、本机路径和个人信息。运行一次 `git config core.hooksPath .githooks` 就会自动执行，快速测试也会查整个仓库 |
| `PublicArchiveChecks.py` | 检查发布包里有没有混入不该有的文件 |
| `SprayFit.py`、`spray-d5940a3.csv` | 增产剂成本系数的来源 |
