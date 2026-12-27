# MapExTools ChangeLog

Download packages and SHA-256 checksums are attached to each release on [GitHub Releases](https://github.com/Noel-leoN/MapExt2/releases) (`mapextools-v*` tags). See [README.md](README.md) for usage and CLI documentation.

下载包与 SHA-256 校验文件请前往 [GitHub Releases](https://github.com/Noel-leoN/MapExt2/releases)（`mapextools-v*` 标签）；完整用法与命令行说明见 [README.md](README.md)。

---

## v1.3.0 (Unreleased) - MapExt v4.16.0 Sync

Works with **MapExt v4.12.0+** (synced with **v4.16.0**).

### What's New

#### New

* **Crash Recorder:** Added this new **MapExt v4.16.0** setting under **UI & developer** (65 managed settings total). It has no effect with older MapExt versions.
* **Settings backup:** MapExTools now backs up the settings files (`.coc`) of the game and your mods when you open it and before it launches the game. If nothing has changed, no new backup is made; the latest 20 are kept. If a settings file is empty or cut off, it offers to restore that file before launching. **Restore from backup…** on the **Launch & setup** page takes you back to any earlier backup.

### 主要更新

适用于 **MapExt v4.12.0+**（已同步至 **v4.16.0**）。

#### 新增

* **闪退记录器：** 加入 **MapExt v4.16.0** 的这项新设置，位于 **面板外观与开发**（当前共管理 65 项设置）。搭配旧版 MapExt 时不起作用。
* **设置备份：** 打开 MapExTools 时和从它启动游戏前，会自动备份游戏和模组的设置文件（`.coc`），没有变化就不重复存，保留最近 20 份。设置文件变空或残缺时，启动前会提示恢复。也可以在 **启动与设置** 页点 **从备份恢复…**，恢复到任意一份较早的备份。

---

## v1.2.2 (2026-12-24) - MapExt v4.15.0 Sync

Works with **MapExt v4.12.0+** (synced with **v4.15.0**).

### What's New

#### Improved

* **Rent factors:** The inactive-setting notice now appears in all map size modes whenever **Household, Property and Rent Systems** is off.
* **Conflict check:** When the economy master switch is on in vanilla 14km mode, mods that modify building or road pollution are now reported as well.

#### Changed

* **Synced defaults:** Matched **MapExt v4.15.0** — **Consumer and Service Pathing Systems**, **Resident AI Pathing** and **Vehicle AI and Pathfind Systems** now default to on, and **Max Hospital/Crime Pathfind Cost** defaults to 17000 (up to 200000). With older MapExt versions, those three groups stay off in game unless you enabled them explicitly.
* **Setting descriptions:** Updated several tooltips to match **MapExt v4.15.0**.

#### Removed

* **Skip Object Collision (Editor):** Removed to match **MapExt v4.15.0** (64 managed settings total).

### 主要更新

适用于 **MapExt v4.12.0+**（已同步至 **v4.15.0**）。

#### 改进

* **租金系数：** 关闭 **找房与租金系统组** 后，“不生效”提示现会在所有地图尺寸模式下显示。
* **冲突预检：** 原版 14km 模式下开启经济修复总开关时，修改建筑或道路污染的模组现也会纳入冲突提示。

#### 改动

* **同步默认值：** 与 **MapExt v4.15.0** 保持一致，**消费采购与服务覆盖寻路系统组**、**居民 AI 寻路优化**、**载具 AI 与寻路系统组** 改为默认开启，**就医/犯罪最高寻路成本** 默认 17000（上限 200000）。若搭配旧版 MapExt，这三组如未手动开启，在游戏内仍保持关闭。
* **设置说明：** 已同步更新多项设置提示，与 **MapExt v4.15.0** 一致。

#### 移除

* **跳过碰撞检测（编辑器）：** 随 **MapExt v4.15.0** 移除该选项（当前共管理 64 项设置）。

---

## v1.2.1 (2026-12-13) - Direct Launch Fix and Editor Description Sync

Works with **MapExt v4.12.0+** (synced with **v4.14.0**).

* **Direct Launch Fix:** Direct launch (`Cities2.exe`) no longer falls back to `Steam -applaunch` when Steam is not running, preventing accidental Paradox Launcher popups. Added a one-click **Open Steam** prompt/link with sign-in status detection in the GUI; CLI `--launch` now exits cleanly instead of falling back.
* **Editor Description Sync:** Updated the **Skip Object Collision (Editor)** tooltip to match **MapExt v4.14.0** ("Trees only" applies to single-tree placement; the tree brush keeps vanilla avoidance).

### 主要更新

适用于 **MapExt v4.12.0+**（已同步至 **v4.14.0**）。

* **修复直启回退 Steam 启动器：** Steam 未运行时，直接启动（`Cities2.exe`）不再回退至 `Steam -applaunch`，避免误开 Paradox 启动器；界面新增 **打开 Steam** 入口与登录状态检测，命令行 `--launch` 改为直接提示并退出。
* **同步编辑器说明：** 同步 **MapExt v4.14.0** 的 **跳过碰撞检测（编辑器）** 说明，明确“仅跳过树木”只对单棵放置生效、树木笔刷保持原版避让。

---

## v1.2.0 (2026-12-09) - Mod Anomaly Check, Offline Playset Toggle and Save/Map Editing

Works with **MapExt v4.12.0+** (setting names and CS2 `1.7.0f` conflict rules synced with **v4.13.0**).

* **Mod Anomaly Check (Experimental):** Manual-only sub-view under **Mod Manager** (and `--check-integrity`) that read-only scans DLLs from enabled mods in the selected playset and local `Mods\` folder for static anomaly traits (obfuscation/packing, spoofed game or Harmony names, unofficial `0Harmony 2.2.2`, native memory API declarations, runtime code-loading calls, etc.), with Markdown copy and zero startup overhead. *Experimental: results are based on static traits and may include false positives or misses. For reference only.*
* **Offline Playset Mod Toggle:** Enable or disable mods in any local playset while the game is closed (batch selection in **Mod list**, quick-disable on conflict cards, or `--enable-mod` / `--disable-mod`), with `.bak` backup and lock/dependency/MapExt checks. Own playsets sync on the next online launch (if consecutive offline edits trigger a sync prompt, keep local); subscribed playsets and `local` entries stay local.
* **Mod Manager Layout:** Reordered sub-views to **Mod list | Conflict check | Mod anomaly check**, defaulting to **Mod list**, with the summary card anchored below the sub-view bar.
* **Save Renaming and Local Map Text:** While the game is closed, rename local saves (`.cok` + `.cok.cid`, auto-escaping reserved chars), add or update `[XXkm]` mode tags, and edit localized titles/descriptions in local map `.cok` files with a single dot-prefixed `.bak` backup beside the file (without setting the Windows Hidden attribute; GUI and CLI). Reading now unescapes save names, shows map descriptions, and shares MapExt's compatibility rules.
* **CS2 `1.7.0f` Sync:** Updated extended-map conflict rules, revised `Time2Work` guidance (no longer predicts disabling downstream AI), and noted settings paused or inactive in `1.7.0f`.
* **Settings and Copy Polish:** Matched all 65 setting names verbatim with **MapExt v4.13.0** in all three languages, renamed Tab 3 to **Mod Manager**, removed per-card top-right apply-timing badges on **MapEx settings** (now in the status line and descriptions), and hid duplicate units on two sliders.
* **UI and Window Memory:** Raised default window size to `1200×820` with multi-monitor geometry memory and off-screen recovery, refreshed top tabs to outlined pills, and pinned the **Saves & maps** action bar to the bottom.

### 主要更新

适用于 **MapExt v4.12.0+**（设置名与 CS2 `1.7.0f` 冲突规则已同步至 **v4.13.0**）。

* **异常模组检查（实验性）：** 在 **模组管理** 新增仅手动触发的子视图（另支持 `--check-integrity`），启动零开销。只读扫描所选播放集已启用模组与本地 `Mods\` 目录内的 DLL，列出混淆加壳、冒用文件名、非官方 `0Harmony 2.2.2`、底层原生内存接口声明、运行时代码加载调用等静态特征，支持复制 Markdown 报告。*实验性功能：结果基于静态特征，可能误报或漏报，仅供参考。*
* **播放集模组离线启停：** 游戏关闭时可启停任意本地播放集中的模组（**模组列表** 批量勾选、冲突卡快捷禁用或 `--enable-mod` / `--disable-mod`），写前生成 `.bak` 备份并校验锁／依赖／MapExt。自有播放集下次联网启动自动同步（连续两轮离线修改若弹同步冲突，选保留本地即可）；订阅播放集与 `local` 条目仅留本机。
* **模组管理页布局：** 子视图调整为 **模组列表 | 冲突预检 | 异常模组检查**，默认打开 **模组列表**，摘要卡移至切换栏下方防跳动。
* **存档改名与本地地图文案：** 游戏关闭时可安全重命名本地存档（成对更新 `.cok` 与 `.cok.cid`，自动转义保留字符）、一键添加或更新 `[XXkm]` 模式前缀，并离线编辑本地地图 `.cok` 多语言标题与描述（同目录留单份以 `.` 开头的 `.bak` 备份，不设 Windows 隐藏属性；GUI／CLI 均支持）。读取侧同步反转义存档名、展示地图描述并共用 MapExt 兼容性规则。
* **CS2 `1.7.0f` 同步：** 更新扩展地图冲突规则，调整 `Time2Work` 提示（不再预计自动停用下游 AI），标注 `1.7.0f` 暂不生效的设置项。
* **设置与文案对齐：** 65 项设置三语名称与 **MapExt v4.13.0** 逐字一致，第 3 页签更名为 **模组管理**，**MapEx 设置** 取消卡片右上角生效时机徽章（改见状态行与说明），隐藏 2 项滑块重复单位。
* **界面与窗口记忆：** 默认窗口增至 `1200×820` 并支持多屏位置记忆与离屏拉回，一级页签改为轻描边胶囊，固定 **存档与地图** 底部操作栏。

---

## v1.1.0 (2026-11-25) - Initial Public Release

Built for **MapExt v4.12.0 and later**.

* **Launch and Startup Settings:** Edit MapExt's map size mode (`57km` / `43km` / `28km` / `114km` / vanilla `14km`) and 6 economy system groups offline, then launch `Cities2.exe` directly to the Main Menu while skipping the Paradox Launcher (no Steam `%command%` setup required). Includes fallback Steam `-applaunch` and `runOnce.txt` channels plus scriptable CLI flags (`--mode`, `--show`, `--check-conflicts`, `--list-playsets`, `--list-mods`, `--playset`, `--activate-playset`, `--launch`).
* **MapEx Settings Center:** Edit all 65 persistent MapExt OptionUI settings offline across 6 sections, with live search by label or `.coc` key, per-item/group/full reset, and atomic writes with automatic `.bak` backups.
* **Mod List and Conflict Pre-check:** Preview any local playset (active or inactive) alongside local `Mods\`, switch the active playset safely offline (with `.bak` backup and SDK lock/version checks), browse a virtualized full mod list with Markdown export, and run static metadata and IL bytecode conflict pre-checks dynamically synced with your selected map mode and economy toggles.
* **Log Diagnostics:** One-screen session summary (`MapExtPDX.log`, Burst state, runtime conflicts, auto-disabled groups, save entry gate results, `SceneFlow.log`, and `Player.log`), live tailing viewer, and one-click sanitized Markdown report copy.
* **Saves and Maps Inspector (`.cok`):** Read-only scan of local saves and maps with ZSTD preview decoding, localized map titles, mode compatibility badges (`Match` / `Convertible` / `Stretched` / `Mismatch`), and one-click mode switching.
* **16-bit Heightmap Viewer:** Inspect 16-bit `.png` / `.tif` / `.tiff` heightmaps up to `8192x8192` with 3-tier import validation, raw / auto-stretched / sea-level hypsometric views, zoom/pan, and per-pixel elevation readout.
* **Localization and Packaging:** English, Simplified Chinese and Traditional Chinese UI with customizable fonts; single-file portable and lite archives with SHA-256 verification.

### 主要功能

适用于 **MapExt v4.12.0 及以上版本**。

* **启动与设置：** 游戏关闭时修改 MapExt 地图尺寸模式（`57km` / `43km` / `28km` / `114km` / 原版 `14km`）与 6 个经济系统分组，默认直启 `Cities2.exe` 跳过 Paradox 启动器直达主菜单（无需在 Steam 中配置 `%command%`）；另提供 Steam `-applaunch` / `runOnce.txt` 备用通道与完整命令行接口（`--mode`、`--show`、`--check-conflicts`、`--list-playsets`、`--list-mods`、`--playset`、`--activate-playset`、`--launch`）。
* **MapEx 设置中心：** 离线编辑 MapExt 全部 65 项持久化 OptionUI 设置（共 6 个分节），支持按名称或 `.coc` 键名搜索、单项/分组/全量重置，以及带 `.bak` 自动备份的安全原子写入。
* **模组列表与冲突预检：** 支持只读预览任意本地播放集与 `Mods\` 目录，游戏关闭时安全切换当前播放集（带 `.bak` 备份与 SDK 锁/版本校验）；提供虚拟化完整模组列表与 Markdown 导出，以及随模式与经济开关动态重算的元数据/IL 字节码冲突预检。
* **日志诊断：** 单屏汇总上次运行摘要（`MapExtPDX.log` 生效配置、Burst 状态、运行期冲突、自动停用分组、存档闸门判定、`SceneFlow.log` 与 `Player.log`），支持实时跟随浏览与一键复制脱敏 Markdown 报告。
* **存档与地图检视（`.cok`）：** 只读扫描本地存档与地图包，支持 ZSTD 预览图解码、多语言标题、模式兼容性标注与一键切至目标模式。
* **16 位高度图查看：** 检视最大 `8192x8192` 的 16 位 `.png` / `.tif` / `.tiff` 高度图，三档导入校验，原始灰度 / 自动拉伸 / 海平面分层着色三视图，支持缩放平移与像素海拔读数。
* **多语言与打包：** 内置英/简/繁三语界面与自定义字体；提供单文件便携版与轻量版，附带 SHA-256 校验文件。
