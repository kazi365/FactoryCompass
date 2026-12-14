# FactoryCompass · 戴森球计划工业助手

一款用于《戴森球计划》（Dyson Sphere Program）的游戏内产线规划、蓝图生成与工厂监测 BepInEx 5 插件。  
游戏内按 **`F8`** 打开工作台，按 **`Esc`** 返回，按 **`F8`** 收起。

---

## 快速下载（含国内高速镜像）

- **国内高速直链下载页（无需访问 GitHub）**：https://42.193.243.223/factorycompass/
- **GitHub Releases**：https://github.com/kazi365/FactoryCompass/releases

每个版本提供三个安装包：
1. **`AllInOne_BepInEx.zip`（推荐纯新手）**：内置官方干净 BepInEx 5.4.23.5 + 插件本体，解压到游戏根目录（与 `DSPGAME.exe` 同级），启动游戏按 `F8` 即用。
2. **`PluginOnly.zip`（已装 BepInEx 5）**：解压合并到游戏 `BepInEx` 目录即可。
3. **`Thunderstore.zip`**：适用于 r2modman 本地导入。

---

## 0.1.2 的合成路线

工作台右侧按配方逐级列出中间品和原料。数字表示每轮投入，实际每分钟用量见蓝图进料栏。点击中间品可以在自制和外接之间切换。共用原料只展开一次，切换后所有分支同步重算。用加减号折叠分支，用滚轮查看长路线。顶部的“收起路线”可以隐藏整栏。

施工验收和本星补缺按配方净产量计算。分馏、裂解及重整方案支持查看稳态估算。反向或转向后，接线提示跟随实际端口。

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

使用 PowerShell 7。将游戏目录传给 `test/verify.ps1` 和 `test/ReviewChecks.ps1` 的 `-GameRoot` 参数。前者检查规划和布局，后者用模拟设备计数及配方数据检查验收、产能、耗药、接线和更新清单。编译普通公开版后可运行 `test/UpdateFileChecks.ps1`，在临时目录测试更新重试和备份，不会操作游戏中的插件。

打包脚本需要 Python 3、原版 BepInEx 5.4.23.5 Windows x64 压缩包及原版 Doorstop 4.5.0 源码包。将 `BepInEx_win_x64_5.4.23.5.zip` 放在仓库根目录，解压到 `loader/`。将 `UnityDoorstop-4.5.0.zip` 放在 `public/notices/`，可从现有一体包的 `BepInEx/third_party/` 中提取。脚本会校验原始文件的 SHA-256。

运行 `package-public.ps1 -GameRoot <游戏目录>` 生成两个手动安装包和一个独立的 Thunderstore 包，运行 `package-public.ps1 -CheckOnly` 复核。`python test/PublicArchiveChecks.py` 会验证手动版混入管理器包等情况能被拒绝。

## 隐私、兼容性与许可

- 生产规划和蓝图库在本机运行，不上传蓝图或存档。默认联网检查版本，如需关闭可在插件配置的 [Update] 中设 AutoCheck = false。
- 测试游戏版本：`0.10.35.29659`（Windows x64），简体中文界面，目前仅保证适配原版配方。
- 开源协议：[MIT License](LICENSE)。

## English

**FactoryCompass** is an open-source, Simplified Chinese in-game production planner, blueprint generator, mall builder, Dark Fog salvage layout tool, and read-only factory monitor for *Dyson Sphere Program* (BepInEx 5). Press **`F8`** in the main menu or in-game to open. Licensed under MIT.