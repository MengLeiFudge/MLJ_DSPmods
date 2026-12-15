# MLJ_DSPmods

![Github](https://img.shields.io/badge/Author-MengLei-blue)
![GitHub](https://img.shields.io/github/license/MengLeiFudge/MLJ_DSPmods)
![GitHub repo size](https://img.shields.io/github/repo-size/MengLeiFudge/MLJ_DSPmods)
![GitHub release (latest SemVer)](https://img.shields.io/github/v/release/MengLeiFudge/MLJ_DSPmods)
![GitHub last commit](https://img.shields.io/github/last-commit/MengLeiFudge/MLJ_DSPmods)

> 欢迎来到这里！这是由萌泪制作的戴森球计划MOD合集。
>
> Welcome to this place! This is a collection of Dyson Sphere Program mods made by MengLei.

# 反馈问题与建议 Issue or Idea Feedback

你可以在[thunderstore网站](https://thunderstore.io/c/dyson-sphere-program/p/MengLei/)
下载我的MOD，推荐使用[R2](https://thunderstore.io/c/dyson-sphere-program/p/ebkr/r2modman/)安装模组。

如果有任何bug或建议，点击[这里](https://github.com/MengLeiFudge/MLJ_DSPmods/issues/new)反馈，万分感谢。

You can download my mods in [thunderstore website](https://thunderstore.io/c/dyson-sphere-program/p/MengLei/),
recommended using [R2](https://thunderstore.io/c/dyson-sphere-program/p/ebkr/r2modman/) to install mods.

If there are any bugs or suggestions, click [here](https://github.com/MengLeiFudge/MLJ_DSPmods/issues/new) to give
feedback. I would be appreciated.

# 模组列表

## [Get Dsp Data 获取游戏数据](https://github.com/MengLeiFudge/MLJ_DSPmods/tree/master/GetDspData)

仅供MOD开发者使用，可以将游戏内物品、配方、模型、科技等信息导出至指定文件。

For mod developers only, you can export in-game items, recipes, models, technology and other information to a specified
file.

## [Fractionate Everything 万物分馏](https://github.com/MengLeiFudge/MLJ_DSPmods/tree/master/FractionateEverything)

包含7种分馏塔，2种物流交互站，以及接近1000个分馏配方。尽情享受分馏的乐趣吧！

Includes 7 fractionators, 2 logistics station and almost 1000 fractionation recipes. Have fun with fractionation!

## [Beacon 插件塔](https://github.com/MengLeiFudge/MLJ_DSPmods/tree/master/Beacon)

包含2种插件塔和12种插件。使用它们可以大幅提升产能。

Includes 7 fractionators, 2 logistics station and almost 1000 fractionation recipes. Have fun with fractionation!

## [Quality System 品质系统](https://github.com/MengLeiFudge/MLJ_DSPmods/tree/master/QualitySystem)

哇，传说！

Wow, Legendary!

## QQ 群文件夹

模式 `1` 处理本地 R2 更新、打包和 QQ 群文件交付；内容未变化时去重跳过。通过本机 `DefaultPath.props` 的 `QqFolderId` 选择已有 QQ 群文件夹，省略、空白或 `/` 表示群文件最外层。

```xml
<QqFolderId>实际的群文件夹ID</QqFolderId>
```

ID 从目标群的 NapCat `get_group_root_files` 响应 `folders[].folder_id` 取得，不能填写文件夹显示名称。qqbot 会核对目录，失败时不回退最外层。上传、同名文件替换、回执及内容缓存都区分目标群和目录；只有群、目录、包名和内容哈希全部得到确认，客户端才保存成功缓存。

模式 `1` 的自动模式按最新提交筛选 QQ 候选；仅更换目录或需要定向交付时，使用 `AfterBuildEvent.exe 1 <项目名>`。

## Thunderstore 发布

本地交付使用 `AfterBuildEvent.exe 1`：关闭游戏、更新本地 r2modman 模组、打包、修正 Doorstop，并向配置的 QQ 群发送文件。Thunderstore 是独立流程，须明确授权具体包及版本；本地交付和 QQ 推送不会触发商店上传。

先用 Windows MSBuild 完成全解决方案 Debug 构建，再在 `AfterBuildEvent/bin/Debug` 执行模式 `1` 生成当前 ZIP。支持的商店目标为 `FractionateEverything`、`GetDspData`，每次指定一个项目。FE 2.2 使用分支内的 `FractionateEverything/Assets/fe` 图标包；打包、计算器部署和商店校验都保留此资源。

准备阶段不读取密钥、不上传、不改本地模组：

```powershell
./AfterBuildEvent.exe 7 prepare FractionateEverything
```

工具逐文件核对 ZIP 与当前 DLL、manifest、README、图标及其他素材，并核对项目、DLL 产品版本、BepInEx 插件和 manifest 版本；存在 CHANGELOG 时，首个版本条目也须一致。随后查询远端版本唯一性及 DSP 社区分类，在 `.codex/publish/thunderstore/` 生成清单与 TOML，输出版本、分类、ZIP 路径和 SHA256。

分类优先沿用当前 Thunderstore 页面；没有现有分类时，FE 默认使用 `cheats`、`game-breaking`、`quality-of-life`，GetDspData 使用 `info`，均向社区分类接口核对。

首次发布前，在仓库根目录安装固定版本 CLI：

```powershell
dotnet tool install tcli --version 0.2.4 --tool-path .codex/tools/tcli
```

认证沿用 Windows User 范围的 `THUNDERSTORE_TOKEN_MengLei`，为空时查 Machine 范围；工具只向上传子进程映射 `TCLI_AUTH_TOKEN`，不把密钥写入文件、日志或命令参数。

明确批准包、版本及文件后，执行准备结果打印的命令：

```powershell
./AfterBuildEvent.exe 7 publish FractionateEverything <版本> --approve '<准备结果中的SHA256>'
```

`--approve` 声明本次发布授权，不能由日常本地交付自动补上。上传前重新核对清单、哈希、分类和远端版本；五分钟超时后停止 CLI 进程树，不自动重传或增版。

从 WSL 启动 Windows 上传工具且本机网络需要代理时，先核对 Windows 子进程实际收到的代理配置，不能只看 WSL 中的环境变量。需要显式传入现有代理时，仅对本次进程设置 `HTTP_PROXY`、`HTTPS_PROXY` 和适用的 `NO_PROXY`，并通过 `WSLENV` 的 `/w` 标志传递；不因此修改系统代理。SSL 上传失败后先确认回执和远端版本，只有网络输入已修正且确认该版本尚未创建时才重试；CLI 已返回发布成功时只补做远端只读确认，不再次上传。

完成后查询精确版本的激活状态、DSP 社区及分类，并单独报告社区 `review_status`；脱敏回执保存在清单目录的 `receipt-*.json`。失败或超时先查回执和远端：

```text
https://thunderstore.io/api/experimental/package/MengLei/<包名>/<版本>/
https://thunderstore.io/api/experimental/package/MengLei/<包名>/
```
