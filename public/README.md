# FactoryCompass · 戴森球计划工业助手

按 **F8** 打开规划工作台。选产品、填目标产量、勾选已经有的材料，直接预览生产线。按 **Esc** 返回，按 **F8** 收起。

## 安装

在 Dyson Sphere Program 的 r2modman 配置中安装本包及其依赖，用 Mod 模式启动游戏。请勿与手动安装的同名 DLL 同时启用。手动安装时先配置 BepInEx 5，再将包内的 `plugins` 合并到 `BepInEx` 目录。

适用于 Windows x64。游戏测试版本为 0.10.35.29659，界面为简体中文。

## 主要功能

- **产线规划** 根据目标和外接物料预览一体图。支持全量原版配方（含重氢分馏、X 射线裂解、重整精炼自循环闭环）、设备等级、内置物理自喷环、供电及多口物流塔（含 4 叠出货与翘曲器槽）。
- **建筑超市** 多选建筑并规划共用供料，支持传送带与物流配送器。
- **黑雾回收** 为选定掉落物生成拾取和分流布局。
- **本地蓝图库** 从自己的游戏目录读取蓝图。新增蓝图后点刷新，可按文件夹、定制和收藏查找。发行包不附带私人图纸。
- **工厂监测** 在存档中查看工厂诊断（覆盖加工设备、研究站、分馏塔、发电厂、物流塔、配送器与带路）、星球供需、施工验收（含分馏塔）和科技建议。

## 使用边界与卸载

主菜单支持试算，存档内按实际解锁、库存、集装科技和建筑上限检查。施工前请核对地形、供电、供料与出料。自循环蓝图（X 射线裂解、重整精炼）首次启动时需投入少量启动料；目前仅保证适配原版配方。

本地运行，不上传图纸，不修改存档数值。助手会保存设置、收藏和施工进度。选择保存时会生成原版蓝图和配套的规划文件，放置由玩家确认。用管理器停用或卸载即可，已保存的蓝图仍然保留。

## English

A Simplified Chinese production planner for Dyson Sphere Program. Press **F8** in the main menu or a game to plan production lines, build malls, browse local blueprints and inspect factory throughput. Saves vanilla blueprints on request. Requires BepInEx 5.
