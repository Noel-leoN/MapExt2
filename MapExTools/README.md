# MapExTools — Companion Desktop Utility for MapExt (Cities: Skylines II)

**English** | **[简体中文](#-mapextools--mapext都市天际线-2桌面配套工具)**

`MapExTools` is a standalone Windows desktop app (`WPF`, `.NET 11`) distributed exclusively via GitHub Releases (not bundled inside the Paradox Mods package). It combines six tools for **Map Extended (MapExt)** players and map creators:

1. **Launch & setup:** Switch MapExt's map size mode (`57km` / `43km` / `28km` / `114km` / vanilla `14km`), toggle the 10 quick switches (economy master switch, 6 economy system groups, and 3 save conversion / load check / world backdrop options), and launch `Cities2.exe` straight to the Main Menu while skipping the Paradox Launcher — no Steam `%command%` setup required.
2. **MapEx settings:** Edit all 65 persistent MapExt OptionUI settings offline before starting the game (Core & conversion, Performance & tools, Pathfinding limits, Economy behavior, Land value & rent, UI & developer), with search by label or key, per-item/per-group/full reset, and safe atomic writes to `MapExtPDX.coc` (saved changes apply the next time the game starts).
3. **Mod Manager (conflict check, mod list, and mod anomaly check):** Preview any local playset (active or inactive) together with the local `Mods\` folder, switch the game's active playset or enable/disable mods inside any local playset while the game is closed (batch check-and-apply in Mod list plus one-click disable on conflict cards, with `.bak` backup, SDK lock/version checks, and high-risk dependency/MapExt confirmations; edits to your own playsets advance `modifiedAt` so the game syncs them to your Paradox account on the next online launch, while subscribed playsets and `local`-source entries stay local only; local `Mods\` folders are excluded), browse a full virtualized mod list (with status/source filtering and one-click Markdown export), and run static conflict checks against MapExt's replaced systems, patch targets, and lifecycle rules (dynamically re-evaluated for the selected map mode and economy toggles, with one-click toggles for avoidable economy groups and pre-launch hard-conflict confirmation). Also includes a separate, manual-only **Mod anomaly check (experimental)** sub-view (zero startup or routine conflict-check overhead) that inspects enabled mod DLLs in the selected playset and local `Mods\` folder (read-only, within the user data folder) for obfuscation or packing, damaged structure, misused game or Harmony file names, unofficial `0Harmony 2.2.2`, low-level native memory APIs, or runtime code loading, and exports a Markdown report. *Experimental: results are based on static traits and may include false positives or misses. For reference only.*
4. **Log diagnostics:** One-screen run summary (`MapExtPDX.log` settings in effect / CoreValue, Burst compiler state, runtime conflicts and diagnostics, auto-disabled groups, last load check results, `SceneFlow.log` command line, and `Player.log` errors/exit state), auto-scroll viewer, and one-click Markdown diagnostic report copy.
5. **Saves & maps (`.cok`):** Scan local `.cok` saves and maps with ZSTD preview rendering, unescaped save names, localized map titles and description summaries, mode compatibility status (`Match` / `Convertible` / `Stretched` / `Mismatch`), and one-click mode switching before starting the game. While the game is closed, also supports safe local save renaming (outer `.cok` and paired `.cok.cid`, automatic `%XX` escaping, one-click `[XXkm]` mode tag) and offline local map `.loc` title/description editing with a single automatic `.bak` backup.
6. **Heightmaps:** Inspect 16-bit unsigned grayscale/RGBA `.png` and `.tif`/`.tiff` heightmaps before importing into the Map Editor — validating native `4096x4096` files as well as non-`4096` sizes up to `8192x8192` that MapExt automatically bilinearly resamples (noting possible detail softening) — with raw grayscale, 0.5%–99.5% auto-stretched contrast, sea-level layered hypsometric tinting, zoom/pan, and per-pixel elevation readout.

> **Compatible Mod Version:** MapExTools v1.2 is built for **MapExt v4.12.0 and later** (sharing its startup keys, OptionUI schema, save conversion rules, conflict target catalog, and Burst status log line). Features introduced in v4.12.0 require MapExt v4.12.0+.

---

## 📦 Choosing a Download Package

Download from [GitHub Releases](https://github.com/Noel-leoN/MapExt2/releases) (look for tags prefixed with `mapextools-v*`):

| Package | Who Should Pick It | Requirements |
|:---|:---|:---|
| **`MapExTools-v1.2.0-win-x64-portable.zip` (Recommended)** | Most players — works out of the box with zero runtime installation | Windows 10 / 11 (64-bit) |
| **`MapExTools-v1.2.0-win-x64-lite.zip`** | Smaller download if you already have the .NET 11 Desktop Runtime installed | Windows 10 / 11 (64-bit) + [.NET 11 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/11.0) |

Both archives contain a **single `MapExTools.exe` file** — no installer, no registry entries, no background services, and no administrator privileges required. On first launch the portable package unpacks its bundled runtime to `%TEMP%\.net\MapExTools\` (about 120 MB); the lite package does not.

---

## 🚀 Getting Started in 3 Steps

1. **Extract to a dedicated folder** (for example, `D:\Tools\MapExTools\`).
   * **Do NOT place `MapExTools.exe` or its `.zip` archive inside `{UserData}\Mods\`** (`%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\Mods`). The game scans `Mods\` for `.dll`, `.zip`, and `.json` assets; if launched from `Mods\`, MapExTools will prompt you to move it out.
2. **First launch (Windows SmartScreen):** Because the executable is not code-signed, Windows Defender SmartScreen may show *"Windows protected your PC"* on first run. Click **More info** -> **Run anyway**.
3. **Configure and launch to Main Menu:**
   * Keep **Steam running in the background**, pick your desired MapExt mode and launch options, and click **Launch game**.
   * **Direct launch (`Cities2.exe`, default)** skips the Paradox Launcher without needing `%command%` in Steam, and lands on the game's Main Menu so MapExt's menu save gate checks every load safely.
   * **Note:** When using Direct launch, **launch options configured inside the Steam client do not apply** — select your desired flags (`--developerMode`, `--noSplash`, etc.) directly inside MapExTools. Two fallback channels (`Steam -applaunch` and `runOnce.txt`) are also available.

### Non-Steam Builds (Xbox / Microsoft Store / Game Pass)

If the game cannot be located automatically via Steam, click **Choose Cities2.exe…** on the Launch card and select your game executable manually (for example, `C:\XboxGames\Cities Skylines II\Content\Cities2.exe`). Non-Steam builds use the **Direct launch** channel only. Even without a game executable configured, `.coc` settings editing, conflict check, log diagnostics, `.cok` save/map inspection, and heightmap viewing all work normally.

---

## 📌 What "Pin Locally" Does

If you double-click `MapExTools.exe` directly inside a `.zip` viewer (`%TEMP%`) or run it from your `Downloads` folder, a banner appears at the top offering **Pin locally and create a desktop shortcut**.

* **User-initiated only:** Nothing is copied or created unless you click the button and confirm. It never runs silently, never hides its window, and never adds startup entries.
* **Exact actions when clicked:**
  1. Copies the single-file `MapExTools.exe` to `%LOCALAPPDATA%\Programs\MapExTools\MapExTools.exe` (standard user folder, no admin prompt);
  2. Creates `MapExTools.lnk` on your Desktop pointing to that path;
  3. Relaunches `MapExTools.exe` from the new folder and closes the temporary instance.

### Updating and Uninstalling

* **Updating:** Tool preferences (language, theme, font, game path, launch flags) are stored separately at `%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\ModsData\MapExt2\MapExTools.json`. Every edit to `MapExtPDX.coc` writes a `MapExtPDX.coc.bak` backup first, and switching the active playset or enabling/disabling playset mods writes a `playset_config.json.bak` backup under `.cache\Mods\` first (close the game and other mod management tools before editing playsets; enabling/disabling `pdx_mods` entries in your own playsets also updates `modifiedAt` so Paradox Mods syncs the change to your account on the next online launch — if the cloud copy also changed, or after back-to-back offline edits without an unmodified online launch in between due to PDX SDK timestamp lag, the game shows a sync conflict prompt; choose to keep local to upload safely). Overwriting `MapExTools.exe` (or clicking **Pin locally and create a desktop shortcut** from a newer download) preserves all settings.
* **Uninstalling:** Delete the folder containing `MapExTools.exe` (e.g., `%LOCALAPPDATA%\Programs\MapExTools\`), delete `MapExTools.lnk` on your Desktop, and optionally delete `%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\ModsData\MapExt2\MapExTools.json`. If you used the portable package, also delete `%TEMP%\.net\MapExTools\` (the unpacked runtime, one subfolder of about 120 MB per version).

---

## 🗂️ Renaming Saves & Editing Local Map Text

On the **Saves & maps** page, MapExTools can edit **local** `.cok` files under `{UserData}\Saves\` and `{UserData}\Maps\` **only while the game is closed** (editing is disabled if `Cities2.exe` is running; built-in game assets and subscribed Paradox Mods packages are not modified).

* **Save renaming (`Rename…` / `Add mode tag`):**
  * Renames only the outer `.cok` file and its paired `.cok.cid` (if present); it does **not** alter internal save data or the city name, and auto-escapes reserved filename characters (`%XX`) to match the game's display rules.
  * Rejects empty names, control characters, names over 85 characters (or escaped `.cok.cid` longer than 255 characters), leading `~`, Windows reserved device names (`CON`, `PRN`, `AUX`, `NUL`, `COM0`–`COM9`, `LPT0`–`LPT9`, `COM¹`–`COM³`, `LPT¹`–`LPT³`), and collisions with an existing `.cok` or orphan `.cok.cid`. Case-only renames (e.g., `city` -> `City`) are supported directly.
  * **Add mode tag** prepends or replaces the `[14km]` / `[28km]` / `[43km]` / `[57km]` / `[114km]` prefix based on the save's detected MapExt mode.
  * **Autosave boundary:** Renaming an autosave does **not** clear its internal `autoSave` flag. The game still rotates and may overwrite it during subsequent autosaves across cities (a warning is shown before applying).
* **Local map title & description editing (`Edit text…`):**
  * Updates `Maps.MAP_TITLE[<displayName>]` and `Maps.MAP_DESCRIPTION[<displayName>]` in embedded `.loc` assets (staging multi-locale edits in memory and writing once on save). Supports editing existing locales and creating any of the 12 official game locales; line breaks are normalized to LF; clearing a field removes its key so the game falls back to `en-US` or the internal `displayName` (*note: clearing the `en-US` title may disable the Save button in the Map Editor*).
  * Repacks entries uncompressed (`Stored`), verifies CRC32 and readability, replaces atomically via `File.Replace`, and preserves the file's `LastWriteTime`. Malformed or duplicate `.loc` entries are locked read-only.
  * **Duplicate map names:** The game indexes map titles and descriptions globally by internal `displayName`. Two maps with the same `displayName` share the same in-game text keys; MapExTools checks duplicates among **local `Maps\` files only** and shows a notice (subscribed maps are not checked).
* **Backup location & how to restore:**
  * Before replacing a local map `.cok`, MapExTools writes a single backup beside it named `.<originalFileName>.mapextools.bak` (overwriting the previous backup for that file). The leading `.` causes both the game and MapExTools to skip it without setting the Windows Hidden attribute. If an existing `.bak` is marked read-only, the edit is refused.
  * **To restore:** Close the game, delete or move the modified `.cok`, and rename `.<originalFileName>.mapextools.bak` back to `<originalFileName>`.

---

## ⌨️ Command-Line Usage and Exit Codes

`MapExTools.exe` can be driven from scripts or custom shortcuts without opening the GUI whenever a setting, `--launch`, `--show`, `--check-conflicts`, `--check-integrity`, `--list-playsets`, `--list-mods`, `--playset`, `--activate-playset`, `--enable-mod`, `--disable-mod`, `--rename-save`, `--prefix-save-mode`, `--edit-map`, or `--help` flag is passed. The options below are the output of `MapExTools.exe --help --lang en-US` (test-only options omitted):

```text
MapExt startup settings (written to MapExtPDX.coc; refused while the game is running):
  --mode <ModeA|ModeB|ModeC|ModeD|None>    Map Size Mode
  --economy-fix <on|off>                   Economy Logic and Perf. Optimization (Beta Master Switch)
  --demand <on|off>                        RCI Demand Systems
  --job-search <on|off>                    Job Search Systems
  --household-property <on|off>            Household, Property and Rent Systems
  --resource-buyer <on|off>                Consumer and Service Pathing Systems
  --resident-ai <on|off>                   Resident AI Pathing
  --downstream-ai <on|off>                 Vehicle AI and Pathfind Systems (Beta)
  --disable-load-game-validation <on|off>  Skip Map Size Check on Load
  --reset                                  Reset the settings above to their defaults first, then apply the other options given

Other:
  --launch                                 After saving, launch the game with the launch method and options set in the window
  --show                                   Show the settings, the configuration in effect at the latest launch, and where the game is
  --check-conflicts                        Read-only scan of the target or active playset and local Mods folder for conflicts
  --check-integrity                        Read-only check of enabled mod DLLs for anomalies (experimental, for reference only)
  --list-playsets                          List all local playsets found in playset_config.json (read-only)
  --list-mods                              List all mods in the target or active playset and local Mods folder
  --playset <id|name>                      Target local playset for inspection or --enable-mod/--disable-mod (does not change the active playset)
  --activate-playset <id|name>             Set the game's active local playset (refused while the game is running)
  --enable-mod <id>[,<id>…]                Enable PDX mod(s) in the target or active playset (game must be closed)
  --disable-mod <id>[,<id>…]               Disable PDX mod(s) in the target or active playset (game must be closed)
  --lang <en-US|zh-HANS|zh-HANT>           Language for this run (not saved)
  --help                                   Show this help

Save & map files (standalone; cannot combine with other actions; a relative <file> path starts from the user data folder):
  --rename-save <file>                     Rename a local save file (requires --new-name; game must be closed)
  --new-name <name>                        New display name for --rename-save (auto-escapes reserved chars)
  --prefix-save-mode <file>                Add or update the [XXkm] mode tag on a local save (game must be closed)
  --edit-map <file>                        Edit title or description in a local map file (keeps .bak backup; game must be closed)
  --map-locale <locale>                    Locale ID for --edit-map (default: current CLI language; 12 official IDs for new)
  --map-title <text>                       Map title for --edit-map (pass empty string to remove key)
  --map-desc <text>                        Map description for --edit-map (pass empty string to remove key)
```

`--launch` uses the launch method and options last set in the window, which are saved in `MapExTools.json`. When `--show`, `--check-conflicts`, `--check-integrity`, `--list-playsets`, or `--list-mods` is combined with `--launch`, the diagnostics are printed before launching (if diagnostics fail, the game still launches and the exit code is `1`, unless the game is already running in which case it exits `2` without launching).

`--enable-mod` and `--disable-mod` accept positive integer PDX mod IDs (repeatable and comma-separated; `local`-source mods can be toggled in the GUI). Use `--playset` to target an inactive playset (omitting it targets the active playset). They cannot be combined with `--activate-playset` or with save/map file options, but can be combined with startup settings, diagnostics, and `--launch` (all prechecks run before any file is written; dependency and MapExt warnings are written to `stderr`).

`--rename-save`, `--prefix-save-mode`, and `--edit-map` run standalone (mutually exclusive with each other and with all settings, diagnostic, playset, and `--launch` flags; they do not read or write `MapExtPDX.coc`). A relative `<file>` path resolves from the game's user data folder (or the folder specified by `--user-data`), e.g. `Saves\MyCity.cok`. Values starting with `--` must use `=`, e.g. `--new-name=--foo`. For `--edit-map`, omitting `--map-locale` defaults to the active CLI language (printed to stdout), warnings are written to stderr, and the created `.bak` path is printed to stdout.

**Exit codes:** `0` = success · `1` = invalid arguments, malformed `.coc`, diagnostic failure, playset activation or mod toggle failure, save/map edit failure, or launch failure · `2` = game is currently running (no changes made).

> **Important for PowerShell and `cmd`:** Because `MapExTools.exe` is a Windows GUI executable (`WinExe`), an interactive shell returns immediately without waiting for it to finish, so `$LASTEXITCODE` / `%ERRORLEVEL%` will not reflect its exit code unless you wait explicitly:
>
> ```powershell
> # PowerShell — wait for MapExTools itself, then read its exit code:
> $p = Start-Process -FilePath .\MapExTools.exe -ArgumentList '--mode', 'ModeA', '--launch' -PassThru
> $p.WaitForExit()
> $p.ExitCode
>
> # Without --launch, piping the output also waits for MapExTools to exit:
> .\MapExTools.exe --show --lang en-US | Out-String
> ```
>
> ```cmd
> :: Command Prompt (cmd.exe):
> start /wait "" MapExTools.exe --mode ModeA --launch
> echo %ERRORLEVEL%
> ```
>
> With `--launch`, do not use `Start-Process -Wait` or a pipe: both keep waiting until the game itself exits.

---

## 🔒 Source Code, Building from Source, and SHA-256

* **Source directory:** [`MapExTools/`](https://github.com/Noel-leoN/MapExt2/tree/mapextools-v1.2.0/MapExTools) in the [Noel-leoN/MapExt2](https://github.com/Noel-leoN/MapExt2) repository (tag `mapextools-v1.2.0`).
* **Verify SHA-256:** Compare your downloaded `.zip` against `MapExTools-v1.2.0-SHA256SUMS.txt` attached to the GitHub Release:
  ```powershell
  Get-FileHash .\MapExTools-v1.2.0-win-x64-portable.zip -Algorithm SHA256
  ```
* **Build from source** (requires .NET 11 SDK on Windows):
  ```powershell
  pwsh -NoProfile -File MapExTools/build/Publish-MapExTools.ps1
  ```

---

## 🏆 Credits

* Thanks to [Skyve](https://mods.paradoxplaza.com/mods/75804/Windows): its launch panel and source code were a helpful reference while designing the game launch options. MapExTools is an independent implementation.

---

# 🧰 MapExTools — MapExt（都市：天际线 2）桌面配套工具

`MapExTools` 是在 GitHub Releases 单独发布的 Windows 桌面配套程序（`WPF` + `.NET 11`，不随 Paradox Mods 模组包分发），集成了 **MapExt** 常用的六项外部能力：

1. **启动与设置**：在游戏关闭时修改 `MapExtPDX.coc` 的常用设置（5 个地图尺寸模式选项 + 10 个快捷开关：经济总开关、6 个经济子系统分组，以及地图扩展转换、禁用背景世界地图与读档检查开关），并可**跳过 Paradox 启动器直接启动 `Cities2.exe` 进入游戏主菜单**（无需在 Steam 中配置 `%command%`）。
2. **MapEx 设置中心**：游戏外一站式编辑 MapExt 全部 65 项持久化 OptionUI 设置（核心模式与转换、性能、画面与工具、寻路成本上限、经济行为、地价与租金管控、面板外观与开发），支持按名称或键名实时搜索、单项/分组/全量重置，以及带备份的安全原子写入；保存后下次启动游戏生效。
3. **模组管理（冲突预检、模组列表与异常模组检查）**：支持在本地只读预览任意非当前播放集或当前播放集与本地 `Mods\` 目录，并可在游戏关闭时安全切换当前播放集，或在任意本地播放集中启用/禁用模组（在“模组列表”中批量勾选后一次应用，亦可在冲突卡片快捷禁用；写前生成 `.bak` 备份、执行 SDK 锁/版本校验与高风险依赖/MapExt 确认；自有播放集改动会推后 `modifiedAt`，下次联网启动游戏时由游戏自动同步到 Paradox 账号，订阅播放集与 `local` 来源条目仅保存在本机；本地 `Mods\` 目录不纳入启停）；提供完整虚拟化模组列表（支持按启用/来源筛选与一键导出 Markdown 列表）及代码模组静态冲突预检（随所选地图模式与经济分组开关动态重算，对可规避的经济分组提供一键关闭入口，并在当前播放集检测到硬冲突时于启动前提示确认）；另内置完全独立的按需**“异常模组检查（实验性）”**子视图（手动触发，不影响游戏启动和冲突预检），只读检查用户数据目录中所选播放集已启用模组与本地 `Mods\` 目录的 DLL，列出混淆或加壳、结构损坏、冒用游戏或 Harmony 文件名、非官方 `0Harmony 2.2.2`、底层原生内存接口与运行时加载代码等特征，并支持一键复制 Markdown 报告。*实验性功能：结果基于静态特征，可能误报或漏报，仅供参考。*
4. **日志诊断**：单屏汇总上次运行摘要（`MapExtPDX.log` 生效设置与 CoreValue、本次运行 Burst 编译状态、运行期冲突与诊断、自动停用分组、最近一次读档检查，`SceneFlow.log` 启动参数，`Player.log` 异常与退出状态），支持自动滚到最新、按级别/关键词过滤及一键复制脱敏 Markdown 诊断摘要。
5. **存档与地图（`.cok`）**：扫描本地存档与地图文件，解码 ZSTD 预览图、反转义存档显示名与多语言 `.loc` 地图标题及描述摘要，显示与当前设置模式的关系（`匹配` / `可转换` / `开启转换后可转换` / `会拉伸` / `不符`），支持一键将设置切到对应模式后再进游戏主菜单载入；在游戏关闭时，还支持本地存档安全改名（外层 `.cok` 与伴随 `.cok.cid`、自动 `%XX` 转义、一键 `[XXkm]` 模式前缀）与本地地图 `.loc` 标题/描述离线编辑（自动保留单份 `.bak` 备份）。
6. **高度图**：在导入地图编辑器前检视 16 位无符号灰度 / RGBA `.png`、`.tif`/`.tiff` 高度图，按三档规则校验导入条件（原生 `4096x4096` 直接可导入、`1..8192` 非 `4096` 尺寸由 MapExt 自动双线性重采样并提示可能损失细节、超过 `8192x8192` 不可导入），提供原始灰度、0.5%–99.5% 分位自动拉伸对比度、按海平面分层着色（含海岸线描边与图例）三种视图，支持缩放平移与悬停坐标/海拔读数。

> **配套的模组版本**：MapExTools v1.2 按 **MapExt v4.12.0** 的全量设置键、冲突目标清单与存档判定规则编写，请配合 **MapExt v4.12.0 及以上版本**使用。

---

## 📦 两个压缩包怎么选

请前往仓库的 [GitHub Releases](https://github.com/Noel-leoN/MapExt2/releases) 页面下载（认准 `mapextools-v*` 标签）：

| 发布包 | 适用场景 | 运行环境要求 |
|:---|:---|:---|
| **`MapExTools-v1.2.0-win-x64-portable.zip`（推荐）** | 开箱即用，自带运行时，无需额外安装任何组件 | Windows 10 / 11（64 位） |
| **`MapExTools-v1.2.0-win-x64-lite.zip`** | 体积更小，适合本机已安装 .NET 11 桌面运行时的玩家 | Windows 10 / 11（64 位）+ [.NET 11 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/11.0) |

两个压缩包解压后都**只有一个 `MapExTools.exe` 单文件**——绿色免安装、不写注册表、不装后台服务、不需要管理员权限。portable 包首次运行时会把自带的运行时解压到 `%TEMP%\.net\MapExTools\`（约 120 MB）；lite 包不会。

---

## 🚀 三步上手

1. **解压到独立的常规目录**（例如 `D:\Tools\MapExTools\`）。
   * **请勿放入游戏的 `Mods\` 目录**（`%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\Mods`）。游戏启动时会把 `Mods\` 下的 `.dll`、`.zip`、`.json` 当作模组或资产扫描；若在 `Mods\` 下运行，工具会弹窗要求移出。
2. **首次打开遇到 SmartScreen 提示**：因程序未购买商业代码签名证书，Windows SmartScreen 首次可能弹出“Windows 已保护你的电脑”，点击 **“更多信息” -> “仍要运行”** 即可。
3. **改好设置并直启进主菜单**：
   * 保持 **Steam 在后台运行**，在“启动与设置”页选好模式与参数后点击 **“启动游戏”**。
   * 默认的**直接启动 `Cities2.exe`** 通道会自动跳过 Paradox 启动器直达游戏主菜单，**不必在 Steam 里设置 `%command%`**；进入主菜单后再读档或点“继续”，可完整经过 MapExt 的读档检查。
   * **注意**：直启时，**您在 Steam 客户端“启动选项”里填写的参数不会生效**，请直接在工具的“启动游戏”卡片中勾选所需选项（同时提供经 Steam `-applaunch` 与经 `runOnce.txt` 两条备用通道）。

### 非 Steam 版本（Xbox / Microsoft Store / Game Pass）

若工具未能通过 Steam 自动找到游戏，请在“启动游戏”卡片点击 **“选择 Cities2.exe…”** 手动指定游戏程序路径（例如 `C:\XboxGames\Cities Skylines II\Content\Cities2.exe`）；非 Steam 版仅支持“直接启动 Cities2.exe”通道。即使未指定游戏路径，MapExt 设置修改、冲突预检、日志诊断、存档与地图、高度图等模块仍可照常使用。

---

## 📌 “固定到本地”具体做了什么

如果您在压缩软件里直接双击打开（位于 `%TEMP%` 临时目录），或直接在系统的“下载”目录（`Downloads`）里运行，窗口顶部会显示提示横幅，提供 **“固定到本地并创建桌面快捷方式”** 按钮。

* **仅在您点击后执行**：不会自动执行、不会隐藏窗口、不会写注册表或添加开机自启。
* **点击确认后的具体操作**：
  1. 将当前单文件 `MapExTools.exe` 复制到 `%LOCALAPPDATA%\Programs\MapExTools\MapExTools.exe`（当前用户目录，免管理员权限）；
  2. 在桌面创建指向该路径的快捷方式 `MapExTools.lnk`；
  3. 从新位置启动 `MapExTools.exe`，并关闭当前临时窗口。

### 覆盖升级与卸载

* **覆盖升级不丢配置**：工具配置文件保存在 `%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\ModsData\MapExt2\MapExTools.json`（与 `exe` 位置无关）。每次修改 `MapExtPDX.coc` 前都会自动备份 `MapExtPDX.coc.bak`，切换当前播放集或启用/禁用播放集内模组前也会自动备份 `.cache\Mods\playset_config.json.bak`（修改播放集前请先关闭游戏和其他模组管理工具；修改自有播放集的 `pdx_mods` 启用状态会同步更新 `modifiedAt`，下次联网启动游戏时将同步至 Paradox 账号；若云端也有改动，或因 PDX SDK 时间戳滞后而在连续两轮启动之间反复离线修改、中间未经一次未修改的联网启动，游戏会弹出同步冲突提示，选择保留本地文件即可安全上传）。升级时直接用新版 `MapExTools.exe` 覆盖旧文件（或在新包里再次点“固定到本地”）不会丢失已有设置与配置。
* **干净卸载**：删除存放 `MapExTools.exe` 的目录（如 `%LOCALAPPDATA%\Programs\MapExTools\`）、桌面快捷方式 `MapExTools.lnk`，以及工具配置文件 `%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\ModsData\MapExt2\MapExTools.json` 即可。用过 portable 包的话，再删除 `%TEMP%\.net\MapExTools\`（解压出来的运行时，每个版本一个子目录，约 120 MB）。

---

## 🗂️ 存档改名与本地地图文案编辑

在 **存档与地图** 页面，MapExTools 支持**仅在游戏关闭时**修改用户数据目录 `{UserData}\Saves\` 与 `{UserData}\Maps\` 下的**本地** `.cok` 文件（检测到 `Cities2.exe` 运行时自动禁用；不会修改游戏内置文件或 Paradox Mods 订阅文件）。

* **存档改名（`重命名…` / `标记模式前缀`）：**
  * 仅重命名外层 `.cok` 及其伴随的 `.cok.cid`（若存在），**不改**存档内部数据与城市名；保留字符会自动按游戏规则做 `%XX` 转义。
  * 拦截空名、控制字符、超过 85 字符（或转义后 `.cok.cid` 超过 255 字符）、`~` 开头、Windows 保留设备名（`CON`、`PRN`、`AUX`、`NUL`、`COM0`–`COM9`、`LPT0`–`LPT9`、`COM¹`–`COM³`、`LPT¹`–`LPT³`），以及与已有 `.cok` 或孤立 `.cok.cid` 同名的目标。支持仅大小写改名（如 `city` -> `City`）。
  * **标记模式前缀**会根据存档识别到的 MapExt 模式，在显示名前添加或原地替换 `[14km]` / `[28km]` / `[43km]` / `[57km]` / `[114km]` 前缀。
  * **自动存档边界**：给自动存档改名**不会**清除其内部的 `autoSave` 标记，游戏仍会按该标记进行跨城市自动存档轮转，后续自动保存时可能覆盖该文件（操作前会弹出警示）。
* **本地地图标题与描述编辑（`编辑文案…`）：**
  * 修改 `.cok` 内嵌 `.loc` 中的 `Maps.MAP_TITLE[<displayName>]` 与 `Maps.MAP_DESCRIPTION[<displayName>]`（弹窗内可切换多语言暂存草稿，点保存一次性重写）。支持编辑包内已有语言或新建 12 种官方游戏语言；换行符自动统一为 LF；清空字段会删除对应键，让游戏回退到 `en-US` 或内部 `displayName`（*注意：清空 `en-US` 标题可能导致游戏内地图编辑器的保存按钮不可用*）。
  * 写出时全部条目保持无压缩（`Stored`），完成 CRC32 与可读性校验后通过 `File.Replace` 替换，并保留原文件修改时间；损坏或重复语言代码的 `.loc` 会锁定为只读。
  * **同名地图共享文案键**：游戏按地图内部名称（`displayName`）全局索引标题与描述。两张内部名称相同的地图在游戏里会共享同一套文本；工具**仅检查本地 `Maps\` 目录**中的同名副本并提示（不检查订阅地图）。
* **备份位置与还原方法：**
  * 每次改写本地地图前，都会在**同目录**生成单份备份 `.<原文件名>.mapextools.bak`（覆盖该地图上一次的备份）。文件名以 `.` 开头，游戏与 MapExTools 列表都会自动跳过，不额外设置 Windows 隐藏属性；若已有同名 `.bak` 被设为只读，工具会直接拒绝写入。
  * **还原方法**：先关闭游戏，删除或移走改写后的 `.cok`，再将同目录的 `.<原文件名>.mapextools.bak` 重命名为 `<原文件名>` 即可。

---

## ⌨️ 命令行用法与退出码

传入任意设置项、`--launch`、`--show`、`--check-conflicts`、`--check-integrity`、`--list-playsets`、`--list-mods`、`--playset`、`--activate-playset`、`--enable-mod`、`--disable-mod`、`--rename-save`、`--prefix-save-mode`、`--edit-map` 或 `--help` 时，工具会在命令行中执行完毕并退出，不打开图形窗口。以下选项取自 `MapExTools.exe --help --lang zh-HANS` 的输出（略去测试用选项）：

```text
MapExt 启动设置（写入 MapExtPDX.coc；游戏运行时拒绝）：
  --mode <ModeA|ModeB|ModeC|ModeD|None>    地图尺寸模式
  --economy-fix <on|off>                   经济系统修复与性能优化（Beta 总开关）
  --demand <on|off>                        RCI 需求调节系统组
  --job-search <on|off>                    找工作系统组
  --household-property <on|off>            找房与租金系统组
  --resource-buyer <on|off>                消费采购与服务覆盖寻路系统组
  --resident-ai <on|off>                   居民 AI 寻路优化
  --downstream-ai <on|off>                 载具 AI 与寻路系统组（Beta）
  --disable-load-game-validation <on|off>  关闭读档尺寸检查
  --reset                                  先把以上各项恢复默认，再套用同时给出的选项

其他：
  --launch                                 保存后按窗口里设置的启动方式与参数启动游戏
  --show                                   显示当前设置、最近一次启动时生效的设置与游戏位置
  --check-conflicts                        只读扫描指定或当前播放集与本地 Mods 目录的模组冲突
  --check-integrity                        只读检查已启用模组的 DLL 有无异常特征（实验性，仅供参考）
  --list-playsets                          列出本地 playset_config.json 中的全部播放集（只读）
  --list-mods                              列出指定或当前播放集与本地 Mods 目录的模组列表
  --playset <编号|名称>                    指定要读取或修改启用状态的本地播放集（不切换当前播放集）
  --activate-playset <编号|名称>           把指定的本地播放集设为游戏的当前播放集（游戏运行时拒绝）
  --enable-mod <编号>[,<编号>…]            在指定或当前播放集中启用 PDX 模组（需先退出游戏）
  --disable-mod <编号>[,<编号>…]           在指定或当前播放集中禁用 PDX 模组（需先退出游戏）
  --lang <en-US|zh-HANS|zh-HANT>           本次使用的语言（不保存）
  --help                                   显示本说明

存档与地图文件（单独使用，不能与其他操作同用；<文件> 写相对路径时从用户数据目录算起）：
  --rename-save <文件>                     重命名本地存档文件（需配 --new-name；需先退出游戏）
  --new-name <名称>                        配合 --rename-save 指定新显示名（自动转义保留字符）
  --prefix-save-mode <文件>                为本地存档添加或更新 [XXkm] 模式前缀（需先退出游戏）
  --edit-map <文件>                        修改本地地图的标题或描述（自动保留 .bak 备份；需先退出游戏）
  --map-locale <语言代码>                  配合 --edit-map 指定语言代码（默认当前语言；新建限 12 种官方语言）
  --map-title <文本>                       配合 --edit-map 设置地图标题（传空字符串则删除该键）
  --map-desc <文本>                        配合 --edit-map 设置地图描述（传空字符串则删除该键）
```

`--launch` 用的是窗口里最近一次设置的启动方式与参数，保存在 `MapExTools.json` 里。同时传入 `--show`、`--check-conflicts`、`--check-integrity`、`--list-playsets` 或 `--list-mods` 与 `--launch` 时，会先输出诊断结果再启动游戏（诊断失败时仍会启动游戏并返回退出码 `1`；若游戏已在运行则不启动并返回 `2`）。

`--enable-mod` 与 `--disable-mod` 只接受正整数 PDX 模组编号（可重复或用逗号分隔；`local` 来源模组请在界面中修改）。可用 `--playset` 指定非当前播放集（省略时修改当前播放集）。两者不能与 `--activate-playset` 或存档/地图文件操作同用，但可与启动设置、诊断及 `--launch` 组合（所有预检均在写入任何文件前完成；依赖与 MapExt 停用警示写入 `stderr`）。

`--rename-save`、`--prefix-save-mode` 与 `--edit-map` 只能单独使用（彼此互斥，也不能与启动设置、诊断、播放集或 `--launch` 同用；不读写 `MapExtPDX.coc`）。`<文件>` 写相对路径时从游戏用户数据目录（或 `--user-data` 指定的目录）算起，例如 `Saves\MyCity.cok`。以 `--` 开头的取值须用等号连接，例如 `--new-name=--foo`。`--edit-map` 省略 `--map-locale` 时默认使用当前命令行语言（并在标准输出打印）；警示信息写入 `stderr`，生成的 `.bak` 备份路径写入 `stdout`。

**退出码**：`0` = 成功 · `1` = 参数有误、`.coc` 格式错误、诊断失败、切换播放集或模组启停失败、存档/地图编辑失败或启动失败 · `2` = 游戏正在运行（未做任何改动）。

> **获取退出码说明**：`MapExTools.exe` 是窗口程序（`WinExe`），在交互式 PowerShell 或 `cmd` 中直接输入命令时，外壳不会等待窗口程序结束，因此直接读 `$LASTEXITCODE` 或 `%ERRORLEVEL%` 拿不到退出码。脚本调用请照下面的写法等它结束：
>
> ```powershell
> # PowerShell：等 MapExTools 自己结束，再读退出码
> $p = Start-Process -FilePath .\MapExTools.exe -ArgumentList '--mode', 'ModeA', '--launch' -PassThru
> $p.WaitForExit()
> $p.ExitCode
>
> # 不带 --launch 时也可以用管道接住输出（管道会等 MapExTools 结束）：
> .\MapExTools.exe --show --lang zh-HANS | Out-String
> ```
>
> ```cmd
> :: cmd 命令提示符：
> start /wait "" MapExTools.exe --mode ModeA --launch
> echo %ERRORLEVEL%
> ```
>
> 带 `--launch` 时不要用 `Start-Process -Wait` 或管道：它们会一直等到游戏退出才返回。

---

## 🔒 源码位置、从源码构建与 SHA-256 校验

* **源码目录**：位于公开仓库 [Noel-leoN/MapExt2](https://github.com/Noel-leoN/MapExt2) 的 [`MapExTools/`](https://github.com/Noel-leoN/MapExt2/tree/mapextools-v1.2.0/MapExTools) 目录（标签 `mapextools-v1.2.0`）。
* **核对 SHA-256**：下载后可与 Release 附件中的 `MapExTools-v1.2.0-SHA256SUMS.txt` 比对哈希：
  ```powershell
  Get-FileHash .\MapExTools-v1.2.0-win-x64-portable.zip -Algorithm SHA256
  ```
* **从源码构建发布包**（需 Windows 与 .NET 11 SDK）：
  ```powershell
  pwsh -NoProfile -File MapExTools/build/Publish-MapExTools.ps1
  ```

---

## 🏆 致谢

* 感谢 [Skyve](https://mods.paradoxplaza.com/mods/75804/Windows)：设计游戏启动选项时参考了它的启动面板与源码。MapExTools 为独立实现。
