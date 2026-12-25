# FactoryCompass 原生蓝图预检

适用于 Windows x64、PowerShell 7、原版 DSP 0.10.35 和 BepInEx 5.4.23.5。测试插件 [NativePreflight.cs.in](../test/tools/NativePreflight.cs.in) 会创建空白沙盒、铺平星球并修改沙盒科技。**只在独立测试目录运行，不得装到日常游戏目录或加载玩家存档。**

## 分流器模型与槽位依据

本机只读检查了 `DSPGAME_Data/resources.assets` 的 `ModelProtoSet` 和三个预制体的 `SlotConfig.slotPoses` 引用数组。按数组下标读取对应 Transform，方向以未旋转时为准。

| modelIndex | 预制体 | 形状 | 槽 0 | 槽 1 | 槽 2 | 槽 3 |
| --- | --- | --- | --- | --- | --- | --- |
| 38 | splitter-a | 平面 | 北下 | 东下 | 南下 | 西下 |
| 39 | splitter-b | 双层同向 | 北下 | 北上 | 南下 | 南上 |
| 40 | splitter-c | 十字立交 | 北上 | 东下 | 南上 | 西下 |

`Assembly-CSharp.dll` 中的 `PrefabDesc.ReadPrefab` 按原下标将这些变换写入 `portPoses`，分拣器则用 `insertPoses`。上层高 1.33333337 米，对照 `BlueprintUtils.RefreshBuildPreview` 的高度乘数 4/3，可得蓝图高度 `z=1`。旋转改变朝向，保留槽号。[Geometry.cs](../src/Layout/Core/Geometry.cs) 在 0.10.35 系列且未启用 `KeepLanes` 时允许生成 39、40。复核时应检查实际模型与端口数据，不能仅按界面模式顺序推断。

## 隔离环境

在项目根目录运行下列片段。设 `$game` 为原版目录，`$fixture` 为按 [Benchmark.md](Benchmark.md) 导出的原版快照，`$box` 为新建的独立测试根目录，三者均用绝对路径。

1. 仅将 `$box\DSPGAME_Data` 作为目录联接指向原版同名目录。全程只读引用，离线编译直接引用 `$game\DSPGAME_Data\Managed`，无需复制游戏资源。
2. 本次复测从已有独立测试副本联接 `MonoBleedingEdge`、`Icarus`、`Verta`、`Wiki`、`Locale` 和 `BepInEx\core`，在同一卷硬链接 `DSPGAME.exe`、`UnityPlayer.dll`、`winhttp.dll`、`doorstop_config.ini`。不要编辑链接目标。没有旧副本时可单独准备匹配的原版运行文件和干净的 BepInEx 5 加载器。
3. `Configs`、`Documents`、`BepInEx\plugins` 和日志目录必须是沙盒内独立的可写目录。不要联接真实文档、存档或插件目录。测试插件只放在此处，避免与其他模组互相影响。

```powershell
$ErrorActionPreference = 'Stop'
foreach ($dir in 'Configs','Documents','BepInEx\plugins','sample') {
    [IO.Directory]::CreateDirectory((Join-Path $box $dir)) | Out-Null
}
foreach ($path in 'path.txt','Configs\path.txt') {
    Set-Content -LiteralPath (Join-Path $box $path) -Value "$box\Documents" -Encoding utf8NoBOM
}
$mg = "$game\DSPGAME_Data\Managed"
$refs = 'mscorlib','System','System.Core','netstandard','Assembly-CSharp' |
    ForEach-Object { "/r:$mg\$_.dll" }
$refs += Get-ChildItem -LiteralPath $mg -Filter 'UnityEngine*.dll' -File |
    ForEach-Object { "/r:$($_.FullName)" }
$refs += "/r:$box\BepInEx\core\BepInEx.dll"
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /noconfig /nostdlib+ /codepage:65001 /target:library @refs `
    "/out:$box\BepInEx\plugins\NativePreflight.dll" .\test\tools\NativePreflight.cs.in
if ($LASTEXITCODE) { throw 'NativePreflight compile failed' }
```

## 生成与检查

每批使用一个全新目录。以下示例导出 39、40 两种分流器和两张三层共列、1.5 格直带样图。全量复测时改用 `Benchmark.ps1` 的 `-Blueprints` 参数导出每批页面，基准 CSV 保存在批次目录外。每个批次清单只写蓝图文件名，省略扩展名。

```powershell
& ./test/checks/GeometryChecks.ps1 -GameRoot $game -Fixture $fixture -Blueprints "$box\sample"
$pages = @(Get-ChildItem -LiteralPath "$box\sample" -Filter '*.txt' -File | Sort-Object Name)
if (!$pages.Count) { throw 'No blueprint pages' }
$pages.BaseName | Set-Content -LiteralPath "$box\sample\checkpages.txt" -Encoding utf8NoBOM
Set-Content -LiteralPath "$box\case.txt" -Value 'sample'
New-Item -ItemType File -Path "$box\start.once" | Out-Null
$oldApp, $oldGame = $env:SteamAppId, $env:SteamGameId
try {
    $env:SteamAppId = $env:SteamGameId = '1366540'
    Start-Process -FilePath "$box\DSPGAME.exe" -WorkingDirectory $box -WindowStyle Hidden `
        -ArgumentList '-screen-fullscreen 0 -screen-width 800 -screen-height 600 -logFile LocalPlayer.log -mute-audio'
} finally {
    $env:SteamAppId, $env:SteamGameId = $oldApp, $oldGame
}
```

一次性标记在四分钟内有效。先看 `$box\run.txt` 的 `isolation` 行，文档和存档都应位于 `$box\Documents\` 下。确认 `New local sandbox`、`ready`、`NATIVE BEGIN` 后再等待 `NATIVE DONE` 与 `END`。路径不符、读图异常、缺少结束标记均不能计为通过。

在 `sample\native.csv` 中核对清单逐页对应、`accepted=1` 且 `condition` 为空，并确认日志中的 `built=0`。后续批次只需准备新目录与清单，再将新目录名写入 `case.txt`，名称限 1～32 位英文字母、数字、下划线或连字符。完成所有批次后执行 `Set-Content -LiteralPath "$box\case.txt" -Value 'done'`，等待该测试进程退出。

## 判定范围

测试使用固定种子 27184714，在空厂、平地、解锁配方、研究站 15 层、仓储 8 层、物流塔 4 叠的条件下，以零旋转朝向在赤道附近最多尝试六个位置。任一位置同时通过 `CheckBuildConditionsPrestage`、启用碰撞器并同步物理后的 `CheckBuildConditions`，且全部预览对象均为 `Ok`、数量与蓝图一致，才算该页通过。失败时可用 `run.txt` 的对象下标定位碰撞。

本测试只打开原生粘贴预览，不建造、不测产。实机预检覆盖已测页面和位置。换纬度、地形、科技、相邻建筑或游戏版本后需重新检查。稳态达标与阻塞由独立的 `TrialFlow` / `FractionFlow` 验证，实际供货、跨塔吞吐和持续产出仍需建成后验收。
