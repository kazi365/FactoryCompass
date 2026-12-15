# FactoryCompass · 戴森球计划工业助手

一款用于《戴森球计划》（Dyson Sphere Program）的游戏内产线规划、蓝图生成与工厂监测 BepInEx 5 插件。  
游戏内按 **`F8`** 打开工作台，按 **`Esc`** 返回，按 **`F8`** 收起。

---

## 0.3.0 规划引擎测试版

在 F8 工作台输入产量，可用小数、算式或切换每分和每秒。点均衡、省地省件、省电、省原矿切换，或展开自定义权重后拖动四条滑杆并应用。四项都为零时回到均衡。切换前后保持同一产品和目标，可查看面积、件数、生产功率和原矿当量的差值。

选择增产剂等级和额外产出后，打开「分层」让规划器比较不喷、分工序喷涂与全喷。手动关闭增产剂时保持关闭。每分钟原矿当量包括净耗药。配置文件的 `[Planning]` 区保存 `Preset`、`Area`、`Parts`、`Power`、`Raw` 和 `AutoSpray`。低流量配送器需要解锁相关科技并自行启用 `AllowCouriers`，默认关闭。

连续产线先模拟候选再出图。单页不能通过时会尝试拆成物流塔模块，无法拆页时可能没有解。需要持续供应入料、供电、补充运输工具并取走副产物。塔间运力与真实落点依赖所在存档，施工前请查看游戏预览。耗电按生产设备额定功率和配送估算统计，未计全部物流设施。已完成的是模拟和沙盒贴图预检，尚未完成实机长时间测产。测试和局限见 [回归说明](test/Benchmark.md) 与 [原生预检](test/NativePreflight.md)。

## 已发布版本下载（含国内高速镜像）

- **国内高速直链下载页（无需访问 GitHub）**：https://42.193.243.223/factorycompass/
- **GitHub Releases**：https://github.com/kazi365/FactoryCompass/releases

每个版本提供三个安装包：
1. **`AllInOne_BepInEx.zip`（推荐纯新手）**：内置官方干净 BepInEx 5.4.23.5 + 插件本体，解压到游戏根目录（与 `DSPGAME.exe` 同级），启动游戏按 `F8` 即用。
2. **`PluginOnly.zip`（已装 BepInEx 5）**：解压合并到游戏 `BepInEx` 目录即可。
3. **`Thunderstore.zip`**：适用于 r2modman 本地导入。

---

## 0.2.1 的产线规划

- **配方选择** 可选常规默认、优先稀有矿或省电省地。点「自动配方」可锁定成品配方。切换路线偏好会清除手选配方。图纸生成后，合成路线显示该方案使用的配方、设备和扣除副产回用后的外接量。
- **布局与吞吐** 先根据设备、传送带与分拣能力筛选，再对入选方案按秒模拟。低流量支路可以自动选用低级带。可用集装机和分流器把两条或四条同种成品满带合流进塔，无需研究物流塔出货集装。化工厂、对撞机和精炼厂在有空余接口时可补第二个分拣器。
- **闭环产线** 分馏估算计入连续分馏造成的叠层衰减。X 射线裂解和重整精炼按净产量验收。启动时给每台机器放入一轮回流原料，并保持副产出口畅通。
- **大图拆页** 已解锁物流站时，超出件数、纬线或场地限制的全链方案会尝试合并相邻小工序，并优先使用库存充足、运力达标的传送带和分拣器。逐页检查接线表，接好电源，补充同星物流运输机。整套保存可保留分页和外接需求。页间运力、实际供电和仓储情况请用施工验收核对。

- **带塔超市** 最多可用三座物流塔。未预留翘曲器槽时，三座星际塔最多接入 15 种零件。紧凑布局建议在赤道带铺设，也可选「保守塔距」。

### 合成路线与本星产能

按 **F8** 打开产线规划。选择成品并填入目标产量，在右侧三个页签间切换。按 **Esc** 返回，按 **F8** 收起。

- **合成路线** 可选每轮、每分、每秒。每行显示上一级配方的用量。共用原料只展开一次，悬停可看合计需求、设备和功率。点击图标在预览图中定位，点击中间品名称切换外接或自制。
- **外接推荐** 在当前设备、物流和场地条件下，最多试排 6 个单项和 3 个双项组合。列表显示新增外接量和设备、总件数、占地、设备功率的变化。可应用或撤销上一次外接。预计达标以满电、连续进料和出货畅通为前提。
- **本星产能** 进入存档后点刷新，按近一分钟实产减实耗估算余量。只有本地供应物流站或供电正常的供应配送器有现货时才计为可接。库存不折算为产量，实际物流吞吐还需核对。悬停可看名义产耗与库存。

例如电路板需要 180 件/分，本星可接 120 件/分。点击“补差额”预览 60 件/分的补产图。先保存补产图，点击“外接并返回主线”，再保存主线图。两张图需自行用传送带或物流站连接。

施工验收和本星补缺按配方净产量计算。反向或转向后，接线提示跟随实际端口。

## 主要功能

- **产线规划**：输入目标产量（支持算式如 `60 × 3`）、勾选已有外接原料，实时生成可落地原版蓝图。支持设备/传送带/分拣器选型、内置物理自喷环、供电自动布置、多口物流塔（含 4 叠出货与星际塔翘曲器槽）、重氢分馏循环以及 X 射线裂解 / 重整精炼自循环闭环。
- **建筑超市**：多选常用建筑，自动规划共用供料（传送带或物流配送器）。
- **黑雾回收**：按选定掉落物一键生成战场分析基站拾取与分类蓝图。
- **本地蓝图库**：扫描玩家自己游戏目录下的蓝图，支持搜索、分组与收藏（本仓库与发行包不附带任何私人蓝图）。
- **工厂监测**：只读扫描工厂诊断（加工设备、矩阵研究站、分馏塔、燃料发电厂、物流塔、配送器与带路）、星球供需、施工验收与科技建议。
- **在线自动更新**：内置 HTTPS 更新检查（默认从国内镜像 `https://42.193.243.223/factorycompass/latest.json` 拉取清单）。发现新版本后由玩家主动点击更新，自动校验 **SHA-256**，重启游戏生效（可在 `BepInEx/config` 中关闭自动检查；Thunderstore 构建版仅打开下载页，不自修改 DLL）。

---

## 自行编译（源码构建）

环境要求：Windows、.NET Framework 4.x（系统自带 `csc.exe`）、《戴森球计划》本体与 BepInEx 5。

```powershell
# 编译干净公开版（自动定义 PUBLIC_RELEASE，无私人资源）
.\build.ps1 -GameRoot "C:\Program Files (x86)\Steam\steamapps\common\Dyson Sphere Program" -Public

# 编译并直接安装到游戏插件目录
.\build.ps1 -GameRoot "C:\Program Files (x86)\Steam\steamapps\common\Dyson Sphere Program" -Public -Install

# 编译 Thunderstore 兼容版（关闭游戏内自替换 DLL，仅提示更新并打开网页）
.\build.ps1 -GameRoot "C:\Program Files (x86)\Steam\steamapps\common\Dyson Sphere Program" -Thunderstore
```

---

## 测试与打包

[原版基准与复现方法](test/Benchmark.md)覆盖 151 个产物及 17 个压力用例。0.2.1 常规默认路线在全解锁条件下成功生成 151 种，规定模拟窗口内 146 种达标。17 个压力用例全部达标。这些是离线模拟结果。

使用 PowerShell 7。将游戏目录传给 `test/verify.ps1` 和 `test/ReviewChecks.ps1` 的 `-GameRoot` 参数。前者检查规划和布局，后者用模拟设备计数及配方数据检查验收、产能、耗药、接线和更新清单。编译普通公开版后可运行 `test/UpdateFileChecks.ps1`，在临时目录测试更新重试和备份，不会操作游戏中的插件。

打包脚本需要 Python 3、原版 BepInEx 5.4.23.5 Windows x64 压缩包及原版 Doorstop 4.5.0 源码包。将 `BepInEx_win_x64_5.4.23.5.zip` 放在仓库根目录，解压到 `loader/`。将 `UnityDoorstop-4.5.0.zip` 放在 `public/notices/`，可从现有一体包的 `BepInEx/third_party/` 中提取。脚本会校验原始文件的 SHA-256。

运行 `package-public.ps1 -GameRoot <游戏目录>` 生成两个手动安装包和一个独立的 Thunderstore 包，运行 `package-public.ps1 -CheckOnly` 复核。`python test/PublicArchiveChecks.py` 会验证手动版混入管理器包等情况能被拒绝。

## 隐私、兼容性与许可

- 生产规划和蓝图库在本机运行，不上传蓝图或存档。默认联网检查版本，如需关闭可在插件配置的 [Update] 中设 AutoCheck = false。
- 测试游戏版本：`0.10.35.29659`（Windows x64），简体中文界面，目前仅保证适配原版配方。
- 开源协议：[MIT License](LICENSE)。

## English

**FactoryCompass** is an open-source, Simplified Chinese in-game production planner, blueprint generator, mall builder, Dark Fog salvage layout tool, and read-only factory monitor for *Dyson Sphere Program* (BepInEx 5). Press **`F8`** in the main menu or in-game to open. Licensed under MIT.