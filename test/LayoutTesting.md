# 布局测试方案

评估一体产线的占地、带量、达标率和规划耗时。全部离线运行，不启动游戏。基准口径见 [Benchmark.md](Benchmark.md)。

## 运行环境

- **PowerShell 7**：可用官方免安装 zip，解压即用。Windows PowerShell 5.1 能编译，但运行布局测试会报 `Method not found: String.Split(Char, StringSplitOptions)`。这是游戏 DLL 内部的调用，.NET Framework 没有这个重载。
- **游戏托管库**。用 `-GameRoot` 指向已有的游戏根目录，脚本只读取 `DSPGAME_Data\Managed` 中的引用。
- **配方快照**：按 Benchmark.md 用 `ExportVanilla.cs` 在隔离副本里导出 `vanilla.tsv`。快照只用于本机，不提交。

## 步骤

以项目根目录为工作目录。`outputs/` 已被 .gitignore 忽略。

1. 改算法前留基线。也可以用 `-Source` 指向旧版源码补跑。

```powershell
pwsh -NoProfile -File test/verify.ps1 -GameRoot $game
pwsh -NoProfile -File test/Benchmark.ps1 -GameRoot $game -Fixture $fixture -Csv outputs/before.csv -Blueprints outputs/bp-before
```

2. 改动后重跑回归和基准，再对比。

```powershell
pwsh -NoProfile -File test/verify.ps1 -GameRoot $game
pwsh -NoProfile -File test/Benchmark.ps1 -GameRoot $game -Fixture $fixture -Csv outputs/after.csv -Blueprints outputs/bp-after
python test/CompareBenchmark.py outputs/before.csv outputs/after.csv --out outputs/comparison
```

3. 统计两组蓝图的占地。

```powershell
pwsh -NoProfile -File test/LayoutStats.ps1 -GameRoot $game -Folder outputs/bp-before -Csv outputs/stats-before.csv
pwsh -NoProfile -File test/LayoutStats.ps1 -GameRoot $game -Folder outputs/bp-after -Csv outputs/stats-after.csv
```

4. 比较耗时。单次计时波动约 ±10%，因此新旧源码交替各跑三轮，取 `ms` 合计的中位数。

## 占地统计口径

- `outside` 估算机器区以外的面积占比。生产设备中心点的包围盒宽高各加 3 格，不等于真实碰撞体积。机器计数包含没有 recipeId 的分馏塔。
- `raised`：架空的传送带（z > 0），主要来自走带交叉。
- `cellsPerMachine`：页面面积除以生产设备数。
- 汇总行只统计含生产设备的页。

## 单页与欠产回退

常规搜索保留换排、侧边竖带重排和直连补试。每侧按实际出入口计算外沿，普通带加 4 格、干线加 5 格，东侧同时保留设备和喷涂空间。外沿相同时按端点数加权比较横向带长。

- 没有单页候选或选中图不满足件数、场地、纬线限制时，再试一次原排位与原竖带。此轮沿用正常混合带、背包和档位设置，仍不合适才进入原有拆塔或提示流程。
- 单页欠产时先补试原排位。若仍未达标，只对发生竖带移动或几何生成失败的候选补试原走带，每次单页搜索最多追加 4～6 个候选。两轮均运行完整模拟。
- 验证步骤见 [逐项检查](Benchmark.md#单页回退和逐项检查)。同一快照三路线各为 147/151 个产物和 17/17 个压力场景达标。常规原版集占地 752,005 格，总件数 250,723，传送带 215,027。相对 0.2.1 和下方原分支，均未丢失达标项。

## 2026-12 布局改进（原分支 8d89b40，回退修复前）

基线为 0.2.1。使用同一份快照（`0.10.35.0`，SHA-256 `bc020116ccf10796e261e8c1f597e33e484db2997a1f4217d4e435ac0fd34ccd`），全解锁。

### 改动

1. **排行顺序**（`PairRows.cs` 的 `ImproveOrder`）：用相邻交换缩短每条带的竖向跨度。约束是同一物料的所有生产排都在其所有消费排上方。约束必须按物料而不是按单条带，否则 `SelectTrunks` 合并出的集装干线会断。兜底搜索（变体号 ≥ 36）保留原排序（`Stock.KeepOrder`），因为原排序有时装填更快。
2. **侧边竖带**（`Trunks.cs` 的 `Repack`）：每侧竖带按区间下端重新排列（左边缘算法），只在该侧不变宽时采用。
3. **补测直连**（`AutoPlan.cs`）：首选方案带集装时，原先会跳过直连探测。现在试完各走带方式后，如果最优方案不集装，再试一次直连。

### 结果

| 范围 | 达标 | area | parts | belts |
|---|---|---|---|---|
| 原版 151 | 146 → 146 | 797,137 → 747,006（−6.3%） | 267,278 → 248,997（−6.8%） | 230,463 → 213,280（−7.5%） |
| 压力 17 | 17 → 17 | 86,785 → 85,653（−1.3%） | 31,966 → 31,398（−1.8%） | 26,836 → 26,269（−2.1%） |

- **占地统计**（原脚本漏计两张分馏页，下列为当时数据）机器区外面积 61.2% → 59.8%，架空带 56,410 → 45,936（−18.6%），每台设备 86.5 → 83.8 格。
- **规划耗时**：交替三轮中位数 12.99 s → 13.64 s（+5%）。
- **单项**：
  - 120/分电动机，设备档 3 且未要求物流塔时，一体图 306 → 281 件，300 件上限下不再拆成两页。预选物流塔的 cap300 用例仍为两页。
  - 一级带 720/分齿轮在自动模式下改为直连，324 → 167 件。
- **达标变化**：
  - base-1610 在窗口内为 4.67/分，延长到 3,600 秒后末三分钟为 4.15/分，目标 6/分。
  - base-2014 新达标。
- **最大面积增幅**为 base-1304 的 101%。原版选用光栅石配方 29，分支中常规配方 28 补试后已达标，配方搜索跳过了需要额外原料的路线。

### 测试调整

- `UpgradeTests`：三处 300 件上限改为 250 或 200。一体图现在已能放进 300 件，原上限测不到拆页。
- `NetworkTests` 的 `StableLayouts`：更新两个指纹。更新前确认 8 张图都通过往返、放置、供电和连通校验，件数最多多 1 件。
- `NetworkTests` 的 10/分翘曲器：去掉"必须使用分流器"，保留 1666 件上限。不用分流器的方案更省（1321 对 1447 件）。

### 尚未验证

游戏内原生放置预检和实际建造抽测。
