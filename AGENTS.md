# AGENTS.md - MLJ_DSPmods Development Guide

This document provides essential information for AI agents working on this Dyson Sphere Program mod repository branch.

## Project Overview

Multiple DSP mods/tools in one solution:
- **FractionateEverything** (`FE` namespace) — Main mod
- **GetDspData** — Dev tool for DSP data export
- **AfterBuildEvent** — Build automation and post-build packaging/publicizing

## Build Commands

**Build tool rule:** All compilation must use the local Windows environment. From WSL, run `/mnt/c/Program Files/Microsoft Visual Studio/18/Enterprise/MSBuild/Current/Bin/MSBuild.exe` from this repository at `D:\project\dsp\MLJ_DSPmods`. Do not compile from Linux-home worktrees or launch generated EXEs there.

**Output path rule:** Debug build output is fixed to `bin\Debug`. Do not introduce OS-specific output folders, and do not allow target-framework suffixes in the output path.

**Build scope rule:** Build scope depends on the project that changed:
- If any file under `FractionateEverything/` or `GetDspData/` changes, build the full solution `MLJ_DSPmods.sln`.
- If shared build infrastructure changes, including `AfterBuildEvent/`, `Directory.Build.props`, `DefaultPath.props*`, or `MLJ_DSPmods.sln`, also build the full solution `MLJ_DSPmods.sln`.

**Worktree build rule:** Code changes may be edited, tested with non-Windows structural checks, and committed inside a Codex worktree, but Windows compilation and all EXE launches must wait until the worktree branch is merged back into the target branch in the main Windows-mounted checkout. Do not start `AfterBuildEvent.exe` from a worktree.

**Packaging and publish rule:** `FractionateEverything` and `GetDspData` are packaging-dependent projects. After the verified worktree change is committed, accepted, merged back into the target branch, and the Debug solution build succeeds in the main Windows-mounted checkout, always run `AfterBuildEvent.exe 1` from `AfterBuildEvent\bin\Debug`. This is required for both manual/local work and qqbot/Codex automation work.
- The latest commit body is the publish message source. Follow the global `git-workflow` standard for concise change descriptions; do not add build logs or a separate release report.
- Completion requires R2 copies, ZIP packages under `ModZips`, local skipping of unchanged content, and complete qqbot confirmation for changed configured packages. Mode `1` accepts project names to restrict packaging, local copies and QQ delivery.
- `AfterBuildEvent` owns the publish target list. To publish another mod or group, edit the tool-side publish target configuration; do not add MLJ_DSPmods-specific rules to qqbot.
- If the user manually starts `AfterBuildEvent.exe` and selects option `1`, the tool must still notify qqbot and dispatch the configured zip files before any optional game launch prompt.
- A publish run with qqbot upload failure is not complete. Report the real qqbot/HTTP error and keep package paths visible for recovery. Automated failure must return a nonzero exit code.
- QQ folder selection, per-target content caches and complete receipt validation follow [README](README.md#qq-群文件夹). Preserve these when importing publishing changes.

**Thunderstore:** Mode `7` is independent of mode `1`. Follow [README](README.md#thunderstore-发布): prepare and verify the exact project, version, ZIP SHA256 and categories before an explicitly authorized publish. Do not automatically publish all mods, retry uploads or increment versions after failure. Authentication stays in Windows User/Machine `THUNDERSTORE_TOKEN_MengLei` and is injected only into the CLI child process.

**Publish launch rule:** Required packaging/publish verification uses the automated command form from WSL in the main Windows-mounted checkout: change to `AfterBuildEvent\bin\Debug`, and run `./AfterBuildEvent.exe 1`. Do not wrap the automated publish command in `powershell.exe`, do not wait for stdin, and do not use the old interactive no-argument launch for publish completion.

```bash
# Run these only after the worktree branch has been merged into the target branch
# in the main Windows-mounted checkout.

# FractionateEverything / GetDspData / shared infrastructure change:
# Debug build the full solution, then run the automated publish + qqbot zip delivery flow
"/mnt/c/Program Files/Microsoft Visual Studio/18/Enterprise/MSBuild/Current/Bin/MSBuild.exe" \
  MLJ_DSPmods.sln \
  /t:Build /p:Configuration=Debug
cd "/mnt/d/project/dsp/MLJ_DSPmods/AfterBuildEvent/bin/Debug"
./AfterBuildEvent.exe 1
```

**Verification entry points:** do not add or run project-level Python tests unless the user explicitly reinstates them. Use static review, the required Windows full-solution build, and packaging/publish verification.
- Expected build result: `Build succeeded. 0 Warning(s). 0 Error(s).`
- After verified code is committed in the Windows-mounted target branch, build `MLJ_DSPmods.sln` in Debug, then run `AfterBuildEvent.exe 1` with the appropriate project filter. Confirm R2 copies, ZIP creation and complete qqbot delivery or a local no-change skip. Final replies must include build and publish command/results, ZIP paths, R2 status, qqbot status, uploaded commit hash and the commit body used as the publish message.

## Key Files

| File | Purpose |
|---|---|
| `MLJ_DSPmods.sln` | Solution entry point |
| `Directory.Build.props` | Shared target framework, build output, and language settings |
| `FractionateEverything/FractionateEverything.csproj` | Main mod project |
| `GetDspData/GetDspData.csproj` | DSP data export tool; depends on `FractionateEverything` |
| `AfterBuildEvent/AfterBuildEvent.csproj` | Post-build automation EXE |
| `DefaultPath.props` / `DefaultPath.props.example` | Game library path config |
| `lib/` | Custom binaries kept in-repo |

**Build notes:**
- Target framework: `net472` (Unity/.NET Framework compatibility)
- `AllowUnsafeBlocks: true`, `LangVersion: latest`
- Game libraries are publicized for mod access

## Project Structure

```
FractionateEverything/src/
├── Compatibility/
├── Logic/
│   ├── Building/
│   ├── Manager/
│   ├── Patches/
│   └── Recipe/
├── UI/
│   ├── Components/
│   ├── Patches/
│   └── View/
└── Utils/
```

## Git Practices

- Commit messages use simplified Chinese conventional style, such as `功能：`, `修复：`, `重构：`, `杂项：`, `文档：`, `构建：`.
- Atomic commits are required.
- Do not push unless the user explicitly approves it.
- Git operations must be serialized; do not run concurrent `git add`, `git commit`, `git merge`, `git rebase`, `git stash`, or `git checkout`.

## Critical Pitfalls

1. **Never modify `BaseRecipe.GetOutputs` directly** — it is shared; subclass instead.
2. **Avoid new Harmony patches** when existing code paths suffice.
3. **Always verify build with the correct scope after merging back to the main Windows-mounted checkout** — `FractionateEverything` / `GetDspData` / shared infrastructure changes must build `MLJ_DSPmods.sln`, ensure `0 Error(s)`, then run `AfterBuildEvent.exe 1` and confirm qqbot zip delivery.

## FE 2.2 背包整理与上传

- 触发顺序和玩家说明见 [背包整理与上传](FractionateEverything/README.md#背包整理与上传-inventory-sorting-and-upload)。修改该行为时先读取此节。
- `Utils/PackageUtils.cs` 的 `StorageComponent.Sort` 后置补丁仅处理 `GameMain.mainPlayer.package`；先让原版整理并回填锁定格，再从 `GRID.filter == 0` 的非锁定格补物流。箱子等其他仓储不补玩家物流、不上传。
- 上传只在绑定玩家背包 `UIStorageGrid.OnSort` 的真实按钮鼠标点击完成后判定双击；`OnSort` 和底层 `Sort` 都会被 AutoSorter 直接调用，不能凭调用入口或间隔认定是手动点击。自动整理不更新手动点击时间。
- 上传仍使用 2.2 的 `AddItemToModData`、通信资格和价值限制，保留增产点及联机同步；不移植 3.0 的存档、玩法或资源结构。
- 与 Delivery Slots Tweaks 共存时，仅撤销其 `DeliveryPackagePatch.Sort_Prefix`；不能禁用整个模组或改写用户配置。静态自审须覆盖原版整理→物流补充→手动上传顺序、真实输入识别、锁定格和非玩家仓储边界。

## FE 2.2 发布资源与版本

- 本分支的 FE 资源仍为 `FractionateEverything/Assets/fe`；迁入 3.0 的 AfterBuildEvent 时，模式 1 打包、模式 3 计算器部署和模式 7 包校验均须保留它，不能清理或替换为 3.0 的资源 DLL。相关入口见 `Publishing/FeResourceDeployment.cs`、`CalcJson/CalcJsonExport.cs` 和 `Thunderstore/ThunderstorePackage.cs`。
- 面向 Thunderstore 的 FE 2.2 修复发布必须在已发布版本上增加补丁版本；同步 csproj、manifest 和 CHANGELOG 首条，并以模式 7 核对 DLL、插件与 ZIP 版本一致且远端不存在该版本，不能用同版本替换包作为商店可发布交付。文件/产品版本使用生成的 `PluginInfo.PLUGIN_VERSION`，程序集绑定版本保持原值。`Directory.Build.props` 保留 `IncludeSourceRevisionInInformationalVersion=false`，避免仅切换提交就改变无关包内容。
- 模式 6 从 `mods.yml` 和 R2 cache 生成本地 `ExternalModReferences.generated.props`，项目优先采用这些路径，profile 的 `.dll/.dll.old` 仅作回退；生成文件不得提交。
