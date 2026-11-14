# AfterBuildEvent/src — Build Automation Tool

Console app. Run from IDE as post-build event or standalone. The tool is now split between the legacy
`AfterBuildEvent.cs` entry/large workflows and focused subfolders such as `DspCalcQuickUpdate/`.

## Files

| File | Lines | Role |
|---|---|---|
| `AfterBuildEvent.cs` | large legacy workflow file | `Main` entry, packaging, DLL update, calculator JSON/icon workflows |
| `Utils.cs` | 195 | Mod management helpers (combination math, r2 enable/disable) |
| `CmdProcess.cs` | 75 | Persistent cmd.exe process wrapper |
| `PathConfig.cs` | path config | All path constants, auto-detects latest nuget version, reads external mod source paths |
| `DspCalcQuickUpdate/` | calculator quick update | Mode 5: source-version audit, `gameData.ts` update, raw JSON filename copy |

## Modes

| Option | Method | What it does |
|---|---|---|
| `1 [项目名]` | `UpdateModsThenStart()` | Kill DSP → copy selected DLLs to R2 → zip packages → validate qqbot delivery; game launch prompt only in interactive mode |
| `2` | `UpdateLibDll()` | Publicize + decompile game DLLs → scan/decompile R2 mod DLLs |
| `3` | `GetAllCalcJson()` | Enumerate all mod combos → launch game per combo → collect JSON export |
| `4` | `ExportCalcIcons()` | Rebuild calculator icons from current raw data |
| `5` | `CalcQuickUpdateRunner.Run()` | Check all configured calculator mods and quick-update versions/raw JSON filenames when source audit passes |

Mode `5` intentionally waits for Enter before returning so the user can read the audit result and copied
file list. It processes all configured calculator mods by default; an optional second argv may narrow the
run to one mod for debugging. Git network sync in mode `5` uses each mod's configured pull remote and pull
branch explicitly, instead of relying on the source repository's current branch upstream. This matters for
forked dependencies such as OrbitalRing, where the calculator version source is upstream rather than the
local fork. The sync still uses a short timeout; after the first remote timeout in a run, the remaining mods
skip remote sync and continue with local source inspection. This keeps offline quick-update checks from
spending tens of seconds per mod waiting for GitHub. Modes `1`, `3`, and `4` keep their existing completion
behavior.

Interactive usage reads the mode from stdin. An empty stdin is treated as option `1`. When a user manually chooses option `1`, the tool must still call the local qqbot admin API and dispatch the configured zip files before asking whether to launch Dyson Sphere Program.

Required publish usage passes mode `1` as argv. The latest commit body is the publish message source. Follow the global `git-workflow` standard for concise change descriptions; do not add build logs or a separate release report to the commit body. This automated publish flow applies to manual/local agent work and qqbot/Codex automation work; do not use the old no-argument interactive mode as publish completion.

```bash
./AfterBuildEvent.exe 1
./AfterBuildEvent.exe 1 FractionateEverything
```

Agent publish order is mandatory:
1. implement the change
2. run the required verification commands
3. commit the verified code
4. after the worktree is accepted and merged back into the Windows-mounted target branch, build the solution
5. run `AfterBuildEvent.exe 1`; the tool reads the current branch, HEAD, commit subject, and commit body from the merged checkout

Do not run `AfterBuildEvent.exe 1` before the commit. The qqbot publish message reads the latest git commit from the repository; running before commit will publish the previous commit title even if the built DLL already contains local changes.

In automation mode, option `1` keeps the packaging/R2 sync behavior but changes the user-facing side effects:
- copy built mod files to the R2 profile
- create zip packages under `ModZips`
- before creating a package, delete only the current target zip path for the same project/version; do not clear other versions from `ModZips`
- build a JSON request in memory and post it to qqbot's localhost-only `/admin/api/artifacts/publish-local`
- include `timestamp`, `project_id`, current `branch`, current `commit_hash`, current `commit_subject`, current `commit_detail`, and a `files` array
- publish only zip files explicitly listed by `PublishTargets`; qqbot must not hard-code which MLJ_DSPmods packages are publishable
- each file entry includes path, upload name, SHA256, content SHA256, target QQ groups, and `folder_id`
- `DefaultPath.props` 中的 `QqFolderId` 指定已有 QQ 文件夹；省略、空白或 `/` 表示最外层，无效目录不得降级
- 客户端按包内容哈希跳过未变化内容；成功缓存按群集合、目录及包名隔离，原固定群根目录缓存保持兼容；qqbot 仍独立计算 ZIP 内容哈希
- HTTP 成功后必须核对回执中每个目标群、目录、包名和内容哈希，全部确认后才能写成功缓存；上传、删除和跳过计数不能代替确认
- qqbot deletes only bot-uploaded files with the exact same name in the target group and folder before uploading the new file
- if upload succeeds or content is unchanged, do not open Explorer
- if qqbot is unavailable or upload fails, open Explorer at `ModZips` so the package is still visible, return a nonzero exit code in automation mode, report the real failure, and do not claim the package was delivered
- do not ask whether to launch Dyson Sphere Program
- do not launch Dyson Sphere Program

Codex final replies for publish runs must include the `AfterBuildEvent.exe 1` command result, generated zip paths, R2 copy status, and whether local qqbot package publishing succeeded or fell back to opening `ModZips`.

## Option 2 — UpdateLibDll Detail

```
# Game DLLs (from game install → nuget → decompile)
PublizeDll(DSPACDll → NugetGameLibNet45Dir\Assembly-CSharp.dll)
    → DecompileDll(ilspycmd → gamedata/DecompiledSource/Assembly-CSharp/)
PublizeDll(DSPUIDll → NugetGameLibNet45Dir\UnityEngine.UI.dll)
    → DecompileDll(ilspycmd → gamedata/DecompiledSource/UnityEngine.UI/)

# Mod DLLs (from CheckPlugins soft dependencies → mods.yml → R2 plugins → decompile)
Parse `FractionateEverything/src/Compatibility/CheckPlugins.cs`
    → collect `[BepInDependency(..., SoftDependency)]`
Read `mods.yml`
    → confirm the user actually installed the package through R2
Inspect `BepInEx/plugins/<package>/`
    → find the primary mod DLL (`.dll` or `.dll.old`, skipping companion libs)
DecompileDll(ilspycmd → gamedata/DecompiledSource/<AssemblyName>/)
```

Requires `ilspycmd` globally installed: `dotnet tool install -g ilspycmd`

## CmdProcess — Async cmd.exe Wrapper

`Exec(string)` writes to a **shared persistent cmd.exe stdin** — it does NOT wait for completion.
Completion is detected by polling for expected output files:
```csharp
while (!File.Exists(expectedFile)) { Thread.Sleep(100); }
```
`Dispose()` sends `exit` and blocks until process exits — all queued commands complete.

## PathConfig — Key Properties

| Property | Value |
|---|---|
| `DSPGameDir` | From `DefaultPath.props` or hardcoded default |
| `NugetGameLibNet45Dir` | Auto-scanned: latest subdirectory of nuget gamelibs by `LastWriteTime` |
| `SolutionDir` | resolved by walking upward from `AppContext.BaseDirectory` until `MLJ_DSPmods.sln` is found |
| `PublicizerExe` | `lib\BepInEx.AssemblyPublicizer.Cli.exe` |

Path overrides live in `DefaultPath.props` (gitignored). Copy from `DefaultPath.props.example`.

## Project Output Layout

`Directory.Build.props` fixes project output to `bin\<Configuration>` without OS or target-framework suffixes.
AfterBuildEvent must use that layout when copying local project DLLs:

```
<ProjectName>\bin\Debug\<ProjectName>.dll
<ProjectName>\bin\Release\<ProjectName>.dll
```

Do not reintroduce `bin\win\<Configuration>` or `bin\<Configuration>\net472` in AfterBuildEvent paths.
`AfterBuildEvent.csproj` should keep `ProjectReference` entries with `ReferenceOutputAssembly="false"` for every
local mod/tool project it packages or uses for calculator export, and those referenced projects should remain
`OutputType=Library`.
