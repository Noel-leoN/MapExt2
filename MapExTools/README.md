# MapExTools — Companion Desktop Utility for MapExt (Cities: Skylines II)

**English** | **[简体中文](#-mapextools--mapext都市天际线-2桌面配套工具)** | **[ChangeLog](ChangeLog.md)**

`MapExTools` is a free Windows app for **Map Extended (MapExt)** players and map creators. It is a separate download from GitHub Releases, not part of the Paradox Mods package. It has six pages:

1. **Launch & setup:** Pick the map size mode (`57km` / `43km` / `28km` / `114km` / vanilla `14km`), set the 10 most-used switches (the economy master switch and its 6 system groups, map extension conversion, world backdrop and load check), and start `Cities2.exe` straight to the Main Menu without the Paradox Launcher. No Steam `%command%` setup is needed.
2. **MapEx settings:** Change all 65 MapExt settings while the game is closed, grouped into 6 categories (`Core & conversion` / `Performance & tools` / `Pathfinding limits` / `Economy behavior` / `Land value & rent` / `UI & developer`). Search by name or key, and reset one setting, a group or everything. Changes are backed up, saved to `MapExtPDX.coc`, and apply the next time you start the game. Four settings are kept but have no effect in CS2 `1.7.0f`.
3. **Mod Manager** (opens on **Mod list**; the other two views are **Conflict check** and **Mod anomaly check**):
   * **Playsets:** Look through any local playset and the local `Mods\` folder. While the game is closed, you can switch the active playset and turn mods on or off: tick several in **Mod list** and apply them together, or disable one directly on a conflict card (see *Playset Edits, Backups & Sync* below).
   * **Mod list & conflict check:** Filter and search the mod list, and copy it as Markdown. The conflict check compares your mods with the game systems MapExt changes, based on the map size and economy groups you selected. Where a MapExt group can be turned off to avoid a conflict, one click does it. With a serious conflict, you are asked to confirm before the game starts.
   * **Mod anomaly check (experimental):** Runs only when you start it. It reads the DLL files of enabled mods in the selected playset and of the local `Mods\` folder without changing anything, and lists unusual traits: obfuscated or packed code, damaged structure, misused game or Harmony file names, unofficial `0Harmony 2.2.2`, native memory API declarations, calls that load code at runtime, and so on. The report can be copied as Markdown. *Experimental: results are based on static traits and may include false positives or misses. For reference only.*
4. **Log diagnostics:** A one-page summary of your last session: active settings, mod conflicts, groups that were turned off, the last load check, launch options, errors, and whether the game exited normally. You can also follow the logs live, filter them by level or keyword, and copy a report with your Windows user folder hidden.
5. **Saves & maps (`.cok`):** Browse local saves and maps with preview images, names, titles and descriptions. See whether each one fits the current mode (`Match` / `Convertible` / `Stretched` / `Mismatch`, etc.) and switch to the right mode with one click. While the game is closed, you can also rename saves, add or update `[XXkm]` mode tags, and edit the title and description of local maps (details below).
6. **Heightmaps:** Check 16-bit grayscale or RGBA `.png` and `.tif`/`.tiff` heightmaps before importing them into the Map Editor. The page tells you whether the size works (`4096x4096` is best; other sizes up to `8192x8192` are resized by MapExt and may lose some detail), offers raw, auto-stretched and sea-level color views with zoom and pan, and shows the elevation under the cursor.

> **Compatible MapExt versions:** MapExTools v1.2.2 works with **MapExt v4.12.0 and later**. Setting names, defaults and conflict rules match **MapExt v4.15.0**; a few defaults are different in older versions.

---

## 📦 Choosing a Download Package

Download from [GitHub Releases](https://github.com/Noel-leoN/MapExt2/releases) (look for tags prefixed with `mapextools-v*`):

| Package | Who Should Pick It | Requirements |
|:---|:---|:---|
| **`MapExTools-v1.2.2-win-x64-portable.zip` (Recommended)** | Most players — works out of the box with zero runtime installation | Windows 10 / 11 (64-bit) |
| **`MapExTools-v1.2.2-win-x64-lite.zip`** | Smaller download if you already have the .NET 11 Desktop Runtime installed | Windows 10 / 11 (64-bit) + [.NET 11 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/11.0) |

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

If the game cannot be located automatically via Steam, click **Choose Cities2.exe…** on the Launch card and select your game executable manually (for example, `C:\XboxGames\Cities Skylines II\Content\Cities2.exe`). Non-Steam builds use the **Direct launch** channel only. Everything else, such as changing settings, managing mods, reading logs, and working with saves, maps and heightmaps, works even if no game executable is set.

---

## 📌 What "Pin Locally" Does

If you double-click `MapExTools.exe` directly inside a `.zip` viewer (`%TEMP%`) or run it from your `Downloads` folder, a banner appears at the top offering **Pin locally and create a desktop shortcut**.

* **User-initiated only:** Nothing is copied or created unless you click the button and confirm. It never runs silently, never hides its window, and never adds startup entries.
* **Exact actions when clicked:**
  1. Copies the single-file `MapExTools.exe` to `%LOCALAPPDATA%\Programs\MapExTools\MapExTools.exe` (standard user folder, no admin prompt);
  2. Creates `MapExTools.lnk` on your Desktop pointing to that path;
  3. Relaunches `MapExTools.exe` from the new folder and closes the temporary instance.

### Updating and Uninstalling

* **Updating:** Tool preferences (language, theme, font, window size and position, game path, launch flags) are stored separately at `%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\ModsData\MapExt2\MapExTools.json`. Every edit to `MapExtPDX.coc` writes a `MapExtPDX.coc.bak` backup first (for playset backups, see below). Overwriting `MapExTools.exe` (or clicking **Pin locally and create a desktop shortcut** from a newer download) preserves all settings.
* **Uninstalling:** Delete the folder containing `MapExTools.exe` (e.g., `%LOCALAPPDATA%\Programs\MapExTools\`), delete `MapExTools.lnk` on your Desktop, and optionally delete `%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\ModsData\MapExt2\MapExTools.json` and `%LOCALAPPDATA%\MapExTools\` (your settings backups). If you used the portable package, also delete `%TEMP%\.net\MapExTools\` (the unpacked runtime, one subfolder of about 120 MB per version).

---

## 🛟 Settings Backup & Restore

* **What is backed up:** When you open MapExTools, and again before it launches the game, it packs the settings files (`.coc`) of the game and your mods into one ZIP file in `%LOCALAPPDATA%\MapExTools\SettingsBackups\`. If the game is already running, it waits until the game exits. If nothing has changed, no new backup is made. The latest 20 are kept; rename a backup to keep it for good. Settings that a mod stores in other file types are not included.
* **Damaged settings files:** If a settings file is empty or cut off (for example, because the game was closed while saving), MapExTools offers to restore it from the latest good backup before launching. The incomplete file is kept beside it as `.bad`.
* **Going back to an earlier backup:** Close the game, click **Restore from backup…** on the **Launch & setup** page, and pick a ZIP file. You see which files will change before you confirm, and your current settings are backed up first.
* **Your last save is not affected:** The save that **Continue** opens is never taken from a backup, so you cannot load an older city by accident.

---

## 🧩 Playset Edits, Backups & Sync

* **Before you start:** Close the game and any other mod manager. Every change first backs up the playset file to `.cache\Mods\playset_config.json.bak` and checks that no other program is using it. You are asked to confirm before turning off MapExt itself or a mod that other mods depend on.
* **What stays on this PC:** Changes to subscribed playsets and to `local` entries are not synced. Mods in the local `Mods\` folder cannot be turned on or off here.
* **Cloud sync for your own playsets:** Changes to Paradox Mods entries sync the next time you start the game online. If the cloud copy has changed too, or you edited offline twice in a row, the game may ask which copy to keep. If only your offline edits matter, keep the local one.

---

## 🗂️ Renaming Saves & Editing Local Map Text

On the **Saves & maps** page, MapExTools can edit **local** `.cok` files under `{UserData}\Saves\` and `{UserData}\Maps\` **only while the game is closed** (editing is disabled if `Cities2.exe` is running; built-in game assets and subscribed Paradox Mods packages are not modified).

* **Save renaming (`Rename…` / `Add mode tag`):**
  * Only the file name changes: the `.cok` file and its `.cok.cid`, if there is one. The save data and the city name stay the same. Characters that are not allowed in file names are stored as `%XX`, the same way the game does it.
  * Not allowed: empty names, names longer than 85 characters, names starting with `~`, control characters, names reserved by Windows (such as `CON`, `NUL`, `COM1` or `LPT1`), and names already in use. Names with many special characters may have to be shorter. Changing only upper and lower case (`city` -> `City`) works.
  * **Add mode tag** puts `[14km]` / `[28km]` / `[43km]` / `[57km]` / `[114km]` in front of the name, or replaces an existing tag, based on the save's map size mode.
  * **Autosaves:** A renamed autosave still counts as an autosave, so the game may overwrite or remove it when it makes new autosaves, even in another city. You are warned before renaming one.
* **Local map title & description editing (`Edit text…`):**
  * Edit the texts in any language the map already has, or add any of the game's 12 official languages. You can switch languages while editing; everything is written once when you save. If you clear a field, the game shows the `en-US` text or the map's internal name instead (*note: clearing the `en-US` title may disable the Save button in the Map Editor*).
  * The new file is verified before it replaces the old one, and its modified date is kept. Damaged or duplicate language entries are shown as read-only.
  * **Maps with the same internal name:** The game looks up titles and descriptions by a map's internal name (`displayName`), so two maps with the same internal name show the same text. MapExTools points out duplicates among your **local `Maps\` files only**; subscribed maps are not checked.
* **Backup location & how to restore:**
  * Before changing a local map, MapExTools saves one backup beside it, named `.<originalFileName>.mapextools.bak` (replacing the previous backup of that map). The game and MapExTools skip this file because its name starts with a dot. If the existing backup is read-only, the edit is refused.
  * **To restore:** Close the game, delete or move the modified `.cok`, and rename `.<originalFileName>.mapextools.bak` back to `<originalFileName>`.

---

## ⌨️ Command-Line Usage and Exit Codes

`MapExTools.exe` runs headlessly without opening the GUI whenever any command-line option other than `--lang` alone is passed. The options below are the output of `MapExTools.exe --help --lang en-US` (test-only options omitted):

```text
MapExt startup settings (written to MapExtPDX.coc; refused while the game is running):
  --mode <ModeA|ModeB|ModeC|ModeD|None>    Map Size Mode
  --economy-fix <on|off>                   Economy Logic and Perf. Optimization (Beta Master Switch)
  --demand <on|off>                        RCI Demand Systems
  --job-search <on|off>                    Job Search Systems
  --household-property <on|off>            Household, Property and Rent Systems
  --resource-buyer <on|off>                Consumer and Service Pathing Systems
  --resident-ai <on|off>                   Resident AI Pathing
  --downstream-ai <on|off>                 Vehicle AI and Pathfind Systems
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

* **Combining with `--launch`:** When paired with read-only diagnostic flags (`--show`, `--check-conflicts`, `--check-integrity`, `--list-playsets`, `--list-mods`), diagnostics print before launching. If diagnostics fail, the game still launches and exit code is `1` (if the game is already running, it exits `2` without launching). If a settings file is damaged and a good backup of it exists, the game is not launched and the exit code is `1`; open MapExTools to restore the file.
* **Playset mod flags:** `--enable-mod` and `--disable-mod` accept positive integer PDX mod IDs (repeatable and comma-separated; toggle `local`-source mods in the GUI). They cannot combine with `--activate-playset` or save/map flags, but can combine with startup settings, diagnostics, and `--launch`. All prechecks run before writing; dependency and MapExt warnings print to `stderr`.
* **Save & map flags:** Mutually exclusive with each other and do not read or write `MapExtPDX.coc`. Relative `<file>` paths resolve from the game's user data folder (e.g., `Saves\MyCity.cok`). Values starting with `--` must use `=` (e.g., `--new-name=--foo`). For `--edit-map`, the effective locale and created `.bak` path print to `stdout`, and warnings print to `stderr`.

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

* **Source directory:** [`MapExTools/`](https://github.com/Noel-leoN/MapExt2/tree/mapextools-v1.2.2/MapExTools) in the [Noel-leoN/MapExt2](https://github.com/Noel-leoN/MapExt2) repository (tag `mapextools-v1.2.2`).
* **Verify SHA-256:** Compare your downloaded `.zip` against `MapExTools-v1.2.2-SHA256SUMS.txt` attached to the GitHub Release:
  ```powershell
  Get-FileHash .\MapExTools-v1.2.2-win-x64-portable.zip -Algorithm SHA256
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

`MapExTools` 是给 **MapExt** 玩家和地图作者用的免费 Windows 程序，需要在 GitHub Releases 单独下载，不包含在 Paradox Mods 的模组包里。它有六个页面：

1. **启动与设置**：选择地图尺寸模式（`57km` / `43km` / `28km` / `114km` / 原版 `14km`），调整 10 个最常用的开关（经济总开关及其 6 个分组、地图扩展转换、禁用背景世界地图、读档检查），然后**跳过 Paradox 启动器，直接启动 `Cities2.exe` 进入主菜单**，不需要在 Steam 里设置 `%command%`。
2. **MapEx 设置**：在游戏关闭时修改全部 65 项 MapExt 设置，分为 6 类（核心模式与转换／性能、画面与工具／寻路成本上限／经济行为／地价与租金管控／面板外观与开发）。可以按名称或键名搜索，也可以单项、整组或全部重置。保存时先备份再写入 `MapExtPDX.coc`，下次启动游戏生效。其中 4 项在 CS2 `1.7.0f` 暂不生效，仅作保留。
3. **模组管理**（默认打开 **模组列表**，另有 **冲突预检** 和 **异常模组检查**）：
   * **播放集**：查看任意本地播放集和本地 `Mods\` 目录。游戏关闭时可以切换当前播放集，也可以启用或停用其中的模组：在 **模组列表** 里勾选多个一起应用，或者直接在冲突卡片上停用（备份与同步规则见下文 *播放集编辑、备份与云同步*）。
   * **模组列表与冲突预检**：模组列表可以按状态、类型、来源筛选和搜索，并一键复制为 Markdown。冲突预检对照 MapExt 改动的游戏系统检查你的模组，结果随所选的地图尺寸和经济分组变化；能靠关闭 MapExt 某个分组避开的冲突，点一下就能关闭；有严重冲突时，启动游戏前会先请你确认。
   * **异常模组检查（实验性）**：只在你手动点击时运行，不影响游戏启动和冲突预检。它只读取用户数据目录中所选播放集已启用的模组和本地 `Mods\` 目录里的 DLL，不做任何改动，列出混淆或加壳、结构损坏、冒用游戏或 Harmony 文件名、非官方 `0Harmony 2.2.2`、声明底层原生内存接口、运行时加载代码等特征，结果可以复制为 Markdown 报告。*实验性功能：结果基于静态特征，可能误报或漏报，仅供参考。*
4. **日志诊断**：一页看完上次运行的情况，包括生效的设置、模组冲突、自动停用的分组、最近一次读档检查、启动参数、报错以及是否正常退出。也可以实时跟随日志、按级别或关键词筛选，并一键复制诊断报告（自动隐去你的 Windows 用户目录）。
5. **存档与地图（`.cok`）**：浏览本地存档和地图的预览图、名称、标题与描述，查看它们与当前模式是否相符（`匹配` / `可转换` / `会拉伸` / `不符` 等），并一键切到对应模式。游戏关闭时还可以给存档改名、添加或更新 `[XXkm]` 模式前缀，以及编辑本地地图的标题和描述（规则见下文）。
6. **高度图**：导入地图编辑器之前，先检查 16 位灰度或 RGBA 的 `.png`、`.tif`/`.tiff` 高度图。它会告诉你尺寸能不能用（`4096x4096` 最合适；不超过 `8192x8192` 的其他尺寸由 MapExt 自动缩放，可能损失一些细节），提供原始灰度、自动拉伸和按海平面着色三种视图，可以缩放平移，悬停时显示坐标和海拔。

> **适用的 MapExt 版本**：MapExTools v1.2.2 适用于 **MapExt v4.12.0 及以上版本**。设置名称、默认值和冲突规则与 **MapExt v4.15.0** 一致；更早的版本有几项默认值不同。

---

## 📦 两个压缩包怎么选

请前往仓库的 [GitHub Releases](https://github.com/Noel-leoN/MapExt2/releases) 页面下载（认准 `mapextools-v*` 标签）：

| 发布包 | 适用场景 | 运行环境要求 |
|:---|:---|:---|
| **`MapExTools-v1.2.2-win-x64-portable.zip`（推荐）** | 开箱即用，自带运行时，无需额外安装任何组件 | Windows 10 / 11（64 位） |
| **`MapExTools-v1.2.2-win-x64-lite.zip`** | 体积更小，适合本机已安装 .NET 11 桌面运行时的玩家 | Windows 10 / 11（64 位）+ [.NET 11 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/11.0) |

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

若工具未能通过 Steam 自动找到游戏，请在“启动游戏”卡片点击 **“选择 Cities2.exe…”** 手动指定游戏程序路径（例如 `C:\XboxGames\Cities Skylines II\Content\Cities2.exe`）；非 Steam 版仅支持“直接启动 Cities2.exe”通道。没有指定游戏路径时，修改设置、管理模组、查看日志、存档、地图和高度图等功能仍可照常使用。

---

## 📌 “固定到本地”具体做了什么

如果您在压缩软件里直接双击打开（位于 `%TEMP%` 临时目录），或直接在系统的“下载”目录（`Downloads`）里运行，窗口顶部会显示提示横幅，提供 **“固定到本地并创建桌面快捷方式”** 按钮。

* **仅在您点击后执行**：不会自动执行、不会隐藏窗口、不会写注册表或添加开机自启。
* **点击确认后的具体操作**：
  1. 将当前单文件 `MapExTools.exe` 复制到 `%LOCALAPPDATA%\Programs\MapExTools\MapExTools.exe`（当前用户目录，免管理员权限）；
  2. 在桌面创建指向该路径的快捷方式 `MapExTools.lnk`；
  3. 从新位置启动 `MapExTools.exe`，并关闭当前临时窗口。

### 覆盖升级与卸载

* **覆盖升级不丢配置**：工具配置文件（语言、主题、字体、窗口大小与位置、游戏路径与启动参数）保存在 `%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\ModsData\MapExt2\MapExTools.json`（与 `exe` 位置无关）。每次修改 `MapExtPDX.coc` 前都会自动备份 `MapExtPDX.coc.bak`（播放集备份见下文）。升级时直接用新版 `MapExTools.exe` 覆盖旧文件（或在新包里再次点“固定到本地”）不会丢失已有设置与配置。
* **干净卸载**：删除存放 `MapExTools.exe` 的目录（如 `%LOCALAPPDATA%\Programs\MapExTools\`）、桌面快捷方式 `MapExTools.lnk`，以及工具配置文件 `%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\ModsData\MapExt2\MapExTools.json` 即可；不再需要设置备份时，把 `%LOCALAPPDATA%\MapExTools\` 也删掉。用过 portable 包的话，再删除 `%TEMP%\.net\MapExTools\`（解压出来的运行时，每个版本一个子目录，约 120 MB）。

---

## 🛟 设置备份与恢复

* **备份什么**：打开 MapExTools 时和从它启动游戏前，会把游戏和模组的设置文件（`.coc`）打包成一个 ZIP，存到 `%LOCALAPPDATA%\MapExTools\SettingsBackups\`；打开时游戏已在运行的，等游戏退出再备份。设置没有变化就不重复存，保留最近 20 份；想长期保留某一份，给它改个名字即可。模组用其他格式保存的设置不包括在内。
* **设置文件损坏时**：设置文件变空或残缺时（例如保存途中游戏被关闭），启动前会提示从最近的完好备份恢复。残缺的原文件会另存为同名的 `.bad`。
* **恢复到较早的备份**：先退出游戏，在 **启动与设置** 页点 **从备份恢复…**，选一个 ZIP。确认之前会列出要改动的文件，恢复前也会先备份当前设置。
* **不影响上次存档**：主菜单“继续”对应的存档不会从备份恢复，不会因此误读更早的城市。

---

## 🧩 播放集编辑、备份与云同步

* **开始之前**：先关闭游戏和其他模组管理工具。每次改动前都会先把播放集文件备份为 `.cache\Mods\playset_config.json.bak`，并确认没有其他程序正在使用它。停用 MapExt 自身或其他模组依赖的模组时，会先请你确认。
* **只留在本机的改动**：订阅的播放集和 `local` 来源的条目不会同步。本地 `Mods\` 目录里的模组不能在这里启用或停用。
* **自有播放集会同步到云端**：对 Paradox Mods 模组的启用或停用，会在下次联网启动游戏时自动同步。如果云端也有改动，或者连续两次离线修改（中间只联网同步过一次），游戏可能会问你保留哪一份；只需要本机的改动时，选保留本地即可。

---

## 🗂️ 存档改名与本地地图文案编辑

在 **存档与地图** 页面，MapExTools 支持**仅在游戏关闭时**修改用户数据目录 `{UserData}\Saves\` 与 `{UserData}\Maps\` 下的**本地** `.cok` 文件（检测到 `Cities2.exe` 运行时自动禁用；不会修改游戏内置文件或 Paradox Mods 订阅文件）。

* **存档改名（`重命名…` / `标记模式前缀`）：**
  * 只改文件名：`.cok` 文件以及同名的 `.cok.cid`（如果有）。存档内容和城市名都不变。文件名里不允许的字符会按游戏的规则写成 `%XX`。
  * 不能使用：空名称、超过 85 个字符的名称、以 `~` 开头的名称、控制字符、Windows 保留的名称（如 `CON`、`NUL`、`COM1`、`LPT1`），以及已被占用的名称。特殊字符较多时，允许的长度会更短。只改大小写（如 `city` -> `City`）没有问题。
  * **标记模式前缀**会按存档的地图尺寸模式，在名称前加上 `[14km]` / `[28km]` / `[43km]` / `[57km]` / `[114km]`，已有前缀时直接替换。
  * **自动存档**：改名后的自动存档仍然是自动存档，游戏之后自动保存时（即使在别的城市）可能会覆盖或清理它。改名前会有提醒。
* **本地地图标题与描述编辑（`编辑文案…`）：**
  * 可以编辑地图已有语言的文案，也可以新增游戏的 12 种官方语言。编辑时可以来回切换语言，点保存时一次写入。清空某一项后，游戏会改为显示 `en-US` 文案或地图的内部名称（*注意：清空 `en-US` 标题可能导致游戏内地图编辑器的保存按钮不可用*）。
  * 新文件通过校验后才会替换旧文件，并保留原来的修改时间。损坏或重复的语言条目只能查看，不能编辑。
  * **内部名称相同的地图**：游戏按地图的内部名称（`displayName`）查找标题和描述，所以两张内部名称相同的地图会显示同一套文案。工具**只检查本地 `Maps\` 目录**里的重名并提示，不检查订阅的地图。
* **备份位置与还原方法：**
  * 每次修改本地地图前，都会在**同一目录**保存一份备份 `.<原文件名>.mapextools.bak`（覆盖这张地图的上一份备份）。文件名以 `.` 开头，游戏和 MapExTools 都会跳过它。如果已有的备份被设为只读，工具会拒绝修改。
  * **还原方法**：先关闭游戏，删除或移走改写后的 `.cok`，再将同目录的 `.<原文件名>.mapextools.bak` 重命名为 `<原文件名>` 即可。

---

## ⌨️ 命令行用法与退出码

传入除单独 `--lang` 外的任意命令行选项时，工具会在命令行中执行完毕并退出，不打开图形窗口。以下选项取自 `MapExTools.exe --help --lang zh-HANS` 的输出（略去测试用选项）：

```text
MapExt 启动设置（写入 MapExtPDX.coc；游戏运行时拒绝）：
  --mode <ModeA|ModeB|ModeC|ModeD|None>    地图尺寸模式
  --economy-fix <on|off>                   经济系统修复与性能优化（Beta 总开关）
  --demand <on|off>                        RCI 需求调节系统组
  --job-search <on|off>                    找工作系统组
  --household-property <on|off>            找房与租金系统组
  --resource-buyer <on|off>                消费采购与服务覆盖寻路系统组
  --resident-ai <on|off>                   居民 AI 寻路优化
  --downstream-ai <on|off>                 载具 AI 与寻路系统组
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

* **与 `--launch` 联用**：同时传入只读诊断选项（`--show`、`--check-conflicts`、`--check-integrity`、`--list-playsets`、`--list-mods`）时，先输出结果再启动游戏；诊断失败仍会启动并返回退出码 `1`（若游戏已在运行则不启动并返回 `2`）。有设置文件已损坏、而备份里有完好内容时，不启动游戏并返回 `1`，请打开 MapExTools 恢复。
* **播放集模组选项**：`--enable-mod` 与 `--disable-mod` 只接受正整数 PDX 模组编号（可重复或用逗号分隔；`local` 来源模组请在界面中修改）。两者不能与 `--activate-playset` 或存档/地图选项同用，但可与启动设置、诊断及 `--launch` 组合；所有预检均在写入前完成，依赖与 MapExt 停用警示写入 `stderr`。
* **存档与地图选项**：彼此互斥，且不读写 `MapExtPDX.coc`。`<文件>` 写相对路径时从游戏用户数据目录算起（例如 `Saves\MyCity.cok`）。以 `--` 开头的取值须用等号连接（例如 `--new-name=--foo`）。`--edit-map` 的生效语言代码与生成的 `.bak` 路径输出到 `stdout`，警示输出到 `stderr`。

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

* **源码目录**：位于公开仓库 [Noel-leoN/MapExt2](https://github.com/Noel-leoN/MapExt2) 的 [`MapExTools/`](https://github.com/Noel-leoN/MapExt2/tree/mapextools-v1.2.2/MapExTools) 目录（标签 `mapextools-v1.2.2`）。
* **核对 SHA-256**：下载后可与 Release 附件中的 `MapExTools-v1.2.2-SHA256SUMS.txt` 比对哈希：
  ```powershell
  Get-FileHash .\MapExTools-v1.2.2-win-x64-portable.zip -Algorithm SHA256
  ```
* **从源码构建发布包**（需 Windows 与 .NET 11 SDK）：
  ```powershell
  pwsh -NoProfile -File MapExTools/build/Publish-MapExTools.ps1
  ```

---

## 🏆 致谢

* 感谢 [Skyve](https://mods.paradoxplaza.com/mods/75804/Windows)：设计游戏启动选项时参考了它的启动面板与源码。MapExTools 为独立实现。
