# 万物分馏附属资源（图标与本地化）

此项目把 `Icons/` 内的 PNG 和 `Locale/` 内的 8 种官方语言扁平 JSON 翻译文件嵌入 `FractionateEverything.Resource.dll`，随 FE 一起发布。它不包含插件、游戏逻辑或 Unity 依赖。主项目只声明构建顺序并复制产物，不编译引用此程序集。

## 本地化约定

- 翻译文件位于 `Locale/`，按 8 种官方语言代码分文件存放（`zh-CN.json`、`en-US.json`、`fr-FR.json`、`de-DE.json`、`ja-JA.json`、`ko-KO.json`、`es-ES.json`、`ru-RU.json`），嵌入资源名为 `FE.Locale.<语言代码>.json`。
- 运行时由主插件通过 `mod.LoadResourceAssembly("FractionateEverything.Resource.dll")` 与 `mod.Localization.LoadEmbeddedByLanguage("FE.Locale.", res, defaultLanguage: "zh-CN")` 统一加载。

## 图标约定

- 图片为 80×80 透明 PNG，资源名固定为 `FE.Icons.<文件名>.png`。
- 原型使用 `Assets/fe/<文件名>` 虚拟路径，不带扩展名；加载由主项目 `IconResources` 负责。
- 物品图标使用彩色素材。科技文件名与中文科技系列名一致，等级共用；科技图案为纯白 RGB，通过 alpha 表达透明背景与抗锯齿。
- 科技图标可用已有 Pillow 环境运行 `python tools/generate_technology_icons.py` 重绘；PNG 是构建输入，正常编译不运行绘图脚本，也不需要 Python 或 Unity。
- 分馏塔图标可用 `python tools/recolor_tower_icons.py` 重绘；脚本从五塔定义读取材质主色，以 `tools/assets/fractionator-template.png` 为固定源图，只调外壳颜色，保留原版塔形状、玻璃和高光。基础矿物塔与高级矿物塔分别使用绿色和金橙色资源。
- 新增图标应同时更新原型引用，删除资源前应核对全部引用。资源 DLL 与主 DLL 必须成套安装。

## 构建与部署

按仓库根目录规范，用 Windows MSBuild 构建 `MLJ_DSPmods.sln`。主项目构建后将资源 DLL 复制到 `FractionateEverything/bin/Debug/`，发布工具从该目录打包和同步 R2。

丰碑帆以游戏内导出的原版 `monument-sail.png` 为底图。启动时由 `MonumentIcons` 按来源矩阵主色染色，并在右下叠加该矩阵图标，适用于原版和外部矩阵；生成纹理统一为 80×80 ARGB32，物品、配方与图集共享同一 Sprite。

分馏塔等既有物品 PNG 源自 `DSP_FEAssets/Assets/fe`；本目录是后续维护的源文件位置，不再从外部 Unity 项目覆盖。

文明资源图标可运行 `python tools/generate_item_icons.py` 重绘：残片为冷灰断片，源点为蓝色球形核心，实体元数据为紫色层叠晶片，丰碑结晶为金色晶簇；四者同时以轮廓和颜色区分。同一脚本生成丰碑建设火箭的金色载荷、紫色双助推器图标，不再复用原版小型运载火箭。
