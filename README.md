# FactoryCompass · 戴森球计划工业助手

《戴森球计划》游戏内原生 BepInEx 5 辅助插件。按 **F8** 打开工作台，选产品、填目标产量、勾选已有原料，结合当前存档的科技与背包直接生成可落地的原版蓝图。按 **Esc** 返回，按 **F8** 收起。

> 适用于 Windows x64，游戏测试版本 `0.10.35.29659`，界面为简体中文。

## 下载与安装（前往右侧 [Releases](../../releases)）

- **纯新手（没装过 Mod）**：下载 `FactoryCompass_0.1.0_AllInOne_BepInEx.zip`（新手整合包，含干净官方 BepInEx 5.4.23.5），解压到《戴森球计划》游戏根目录（确保 `winhttp.dll` 与 `DSPGAME.exe` 在同一层），正常启动游戏按 **F8** 即可。
- **已有 BepInEx / r2modman 的老玩家**：下载 `FactoryCompass_0.1.0_PluginOnly.zip`（单插件包），将 `BepInEx/plugins/FactoryCompass/FactoryCompass.dll` 放入游戏 `BepInEx` 目录（请勿覆盖原有 BepInEx）。
- **r2modman 本地导入**：也可直接导入 `FactoryCompass_0.1.0_Thunderstore.zip`。

## 主要功能

- **产线规划**：根据目标产量和外接物料实时生成一体蓝图；支持纯带 / 行星物流站 / 星际物流站切换、窄纬带压缩、增产剂药带与图外自喷估算、双产物图内优先回用、方案对比，以及 2D 放大编辑（物料追带、供电蓝圈、局部换级）。
- **建筑超市**：多选建筑并规划共用供料，支持传送带、五带续接与物流配送器。
- **黑雾回收**：1~4 座战场分析基站同料共线分拣导出选定掉落物。
- **本地蓝图库**：扫描玩家自己的游戏蓝图目录，支持按文件夹、定制和收藏查找。发行包不附带任何私人蓝图。
- **工厂监测**：在存档内只读查看工厂诊断、星球供需、施工验收和科技建议。

## 使用边界与卸载

- 纯本地运行，不上传图纸，不修改存档数值；主菜单可试算，进档后按实际科技、背包与蓝图上限核对。
- 模拟不保证实产，循环配方目前只提供净产量与启动料参考。
- 卸载只需移除插件文件（新手整合包移除 `BepInEx`、`winhttp.dll`、`doorstop_config.ini`、`.doorstop_version`），已保存的原版蓝图全部保留不受影响。

## English

A Simplified Chinese in-game production planner and blueprint generator for Dyson Sphere Program (BepInEx 5, Windows x64). Press **F8** in the main menu or in-game to plan production lines, generate vanilla blueprints (belts or PLS/ILS), build malls, set up Dark Fog salvage lines, and inspect factory diagnostics.
