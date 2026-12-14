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

## 隐私、兼容性与许可

- 纯本地运行，不修改存档数值，不上传蓝图或存档。
- 测试游戏版本：`0.10.35.29659`（Windows x64），简体中文界面，目前仅保证适配原版配方。
- 开源协议：[MIT License](LICENSE)。

## English

**FactoryCompass** is an open-source, Simplified Chinese in-game production planner, blueprint generator, mall builder, Dark Fog salvage layout tool, and read-only factory monitor for *Dyson Sphere Program* (BepInEx 5). Press **`F8`** in the main menu or in-game to open. Licensed under MIT.