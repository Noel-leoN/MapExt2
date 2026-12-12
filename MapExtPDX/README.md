# Map Extended Mod (28/43/57 km + vanilla) — Economy Rework, In-Game Tools and Performance

> **🧰 Recommended Companion App — MapExTools (Optional):** A free, open-source Windows app to edit all 65 MapExt settings offline (MapEx settings), switch modes and local playsets, enable or disable playset mods, run conflict pre-checks and manual mod anomaly checks, skip the Paradox Launcher, read logs, inspect or rename local saves, edit local map text, and view heightmaps. Not bundled here — download from [GitHub Releases](https://github.com/Noel-leoN/MapExt2/releases) (or via the GitHub icon on this page).

* **Extended Maps:** 57km (default), 28km, an experimental 43km mode, and a 114km mode (not recommended), alongside the vanilla 14km size.
* **Economy and Performance:** Reworked demand, job and home search, and consumption to ease pathfinding load at large populations, adjustable in game.
* **In-Game Tools:** HUD dashboard (stats, rent/pathfinding sliders, and water tools), through-traffic and pet controls, editor collision skipping, and heightmap export.
* **Safeguards:** Color-coded size badges in Load, Save, and New Game menus plus a single-line status banner in Load and New Game details, mismatch load blocking (with deferred-load save-lock fallback), and startup/runtime conflict detection.
* **Map Extension Conversion (Optional):** Move a vanilla 14km city or map to 28km or 57km, or a 28km city to 57km.

---

## 🚀 Getting Started

The normal way to play is to start a new city on a map built for your chosen size.

**Staying on 57km (the default):** nothing to configure. Just load a 57km map and start building.

**Switching to another size** (28km, 43km, 114km, or vanilla 14km):

1. In the **Main Menu**, open Options -> 🅼 MapExt -> **MapSize** tab, and pick the size under **"► Map Size Mode"**.
2. Click **"► Apply Changes"**.
3. **Completely restart the game.** MapExt applies the map size only once, at startup — until you restart, this session keeps running in the current mode, and saves made for the new mode cannot be loaded.
4. After restarting, load a map built for that size and start your city.

Maps for each size can be made yourself (see "Making a 1:1 Map" below) or subscribed from other players.

> **⚠️ Sizes must match:** If a map does not match the active mode, terrain is sampled at the wrong scale. Normal loads check beforehand and block mismatches; if deferred mod loading enters a city first, MapExt warns, pauses, and blocks saving until you return to the main menu.

---

## 🗺️ Map Extension Conversion (Optional)

Expands a city or vanilla map to 28km or 57km (43km/114km unsupported). The original area stays centered 1:1 while DEM drops to fit the fixed `4096x4096` heightmap; the outer area reuses and edge-blends the existing worldmap (then removes the separate backdrop layer):

* **14km → 28km:** Center 1/2 width, **DEM 3.5m → 7m**; upsamples the **center 28km** (50% width) of the vanilla 57km worldmap.
* **14km → 57km:** Center 1/4 width, **DEM 3.5m → 14m**; reuses the **full 57km worldmap** (100%).
* **28km save → 57km:** Center 1/2 width, **DEM 7m → 14m**; upsamples the **center 57km** of the worldmap (50% width on a 114km backdrop), or uses flat land with straight sea channels if missing/too small.

Converted saves unlock all 529 tiles; converted vanilla maps start with the central 9 tiles (author starts not kept). Originals are untouched; output saves as `{Name}_MapExt{Mode}`.

### 🛠️ Steps

1. In the **Main Menu**, open Options -> 🅼 MapExt -> **MapSize**, choose 28km or 57km, click **"► Apply Changes"**, and **restart**.
2. Enable **"⚠ Map Extension Conversion (Experimental)"** in **MapSize**.
3. **Load** the save or start a new city on a vanilla map.
4. Click **"Extend and Load"** (**"Extend and Start"** for a new city). The mod builds the terrain above (flat periphery if a vanilla source lacks a worldmap), keeps central resources and groundwater (plus ground/air pollution and soil water for 28km saves), clears vehicles and residents from saves, resets water to sea level, and saves a copy.
5. **Restart the game** before playing the new save so the water simulation and map bounds initialize cleanly.
6. After restarting:
   * **Outside Connections** stay at the old border, so trade and immigration continue. Add edge connections via developer mode (`--developerMode`, press Home in game to place objects) or a compatible mod. Do not remove all old connections — leaving none crashes the game when companies export goods.
   * **Water Sources and Sea Level:** Existing water sources are kept (legacy river, lake, and sea sources are converted; legacy constant sea sources are replaced by the sea level), and the completion message notes any removed source. See **Water Tools** below if you need to tune sea level or add sources.

> **Without conversion:** If the option is off or you choose "Continue Anyway", a new city on a vanilla map is stretched to the selected size — slopes become flatter and natural resources are randomly generated.

---

## ⚠️ Important: Read Before Use

* **Use at Your Own Risk:** This mod makes deep modifications to core game simulation systems.
* **Mod Compatibility:** Mods that also rework the economy or pathfinding may change the same systems. MapExt detects known ones at startup and disables its overlapping feature groups for that session, and continues reporting overlapping systems or Harmony patches after loading and during play.
* **Backup Saves Frequently:** Always use "Save As" to keep backups. Never overwrite a MapExt save if the mod fails to load or is uninstalled.
* **Hardware Requirements:** 10GB+ VRAM recommended for extended maps. If you run out of memory during loading, reduce custom assets.

---

## 💎 Features and Tools

### 📏 Map Size Modes
* **57km (Default):** 4x4 vanilla size (DEM-14m)
* **43km (Experimental):** 3x3 (DEM-10.5m)
* **28km:** 2x2 (DEM-7m)
* **114km (Not Recommended):** 8x8 (DEM-28m)
* **14km:** Vanilla 1x1 (DEM-3.5m)
* **Map Tiles:** Fixed at the vanilla 529-tile grid — each tile scales up with the map size rather than the tile count multiplying.
* **Terrain Precision:** Terrain sampling resolution decreases as map size increases. Coastlines on larger sizes exhibit noticeable jagged edges.

### 💡 Economy and Simulation
* **Demand Algorithm Rework:** Converts vanilla RCI demand to percentage-based scaling, normalizes industrial labor metrics, and stabilizes household rent affordability evaluations.
* **Pathfinding Distance Control:** Configurable maximum pathfinding cost per travel purpose (shopping, company procurement, leisure, job search, home search, hospital/crime, and four school levels), candidate caps for home and company procurement searches, and per-cycle limits for job search, home search, and pathfinding requests.
* **NoDogs 2.0:** Three independent checkboxes (`Disable OnStreet`, `Prevent New Generation`, and `Purge All Existing`; press **► Apply NoDogs Settings** to apply), plus on-demand counting via **Refresh Pet Count**.
* **No Through-Traffic:** Disables through-traffic vehicle spawning to reduce transit routing pressure.

### 🛠️ In-Game Tools and Performance
* **HUD Dashboard:** Click **MAP/EXT** on the in-game HUD for city statistics, rent control, pathfinding sliders, and water tools. Stops collecting statistics when closed (near-zero overhead).
* **Heightmap Export:** Export the current city terrain from the Debug tab as a 16-bit grayscale PNG, mapped 1:1 for direct import into the Map Editor. Five orientations (Native, flip vertical, flip horizontal, rotate 180, or all four at once) plus optional raw output.
* **Water Tools:** Sea level adjustment (down to 0.1m slider step, with direct numeric input), apply and lock, flow speed control, and water simulation reset. Pair with **Water Features** to place new water sources or fill water quickly.
* **Skip Object Collision (Editor):** Bypass collision checks when placing objects in the Map Editor (`Off (Vanilla)` / `Trees Only` / `All Objects`).
* **Disable World Backdrop Map:** Main Menu only and mutually exclusive with Map Extension Conversion. Prevents loading the background world heightmap on saves to reduce GPU and VRAM overhead. **Saving while enabled permanently discards background worldmap data.**
* **Terrain-Water Optimization:** GPU buffer pre-allocation, distant terrain throttling, and water/snow simulation optimization.

---

## 🛠️ Usage

### 🗺️ Making a 1:1 Map

Import heightmaps and worldmaps corresponding to your chosen mode in the Map Editor:

* **28km:** Heightmap 28,672m / Worldmap 114,688m
* **43km:** Heightmap 43,008m / Worldmap 172,032m
* **57km:** Heightmap 57,344m / Worldmap 229,376m
* **114km:** Heightmap 114,688m / Worldmap 458,752m

* **Format:** Native `4096x4096` 16-bit grayscale or RGBA PNG/TIFF recommended; sizes up to `8192x8192` are automatically bilinearly resampled to `4096x4096`.
* **Tip:** Importing a Worldmap is not recommended — it is purely visual and adds extra rendering and VRAM overhead (the mod shows a confirmation warning on import).

### 📂 Useful Directory Paths

* **Heightmaps:** `%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\Heightmaps`
* **Overlays:** `%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\Overlays`
* **Logs:** `%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\Logs`
* **Local Mods:** `%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\Mods`

### 🔗 Recommended Companion Mods

* **Skyve** — Playset management and save backup.
* **Image Overlay** — Overlay real-world maps for 1:1 city recreation.
* **Free Range Camera** — Unlock camera distance.
* **Water Features** — Water source placement and fast water filling for large maps.
* **529 Tiles** — Unlock all 529 tiles (the base game only permits 441) plus extra tile features.
* **Anarchy** — Remove placement restrictions.

### 🔗 Other Mods by the Author

* **[SimpleRadio](https://mods.paradoxplaza.com/mods/145663/Windows):** Drop music files into a folder and they show up as an in-game radio station. No configuration needed.
* **[SimpleBrush](https://mods.paradoxplaza.com/mods/145932/Windows):** Unlocks the hidden natural resource brushes and restores depleted resources with one click.

> **Note on EconomyEX:** Updates to the standalone [EconomyEX](https://mods.paradoxplaza.com/mods/137149/Windows) mod are paused — all of its economy and performance features now live in **MapExt** (including vanilla 14km mode), so you do not need to install it separately. The author's Paradox Mods page also hosts sample maps and saves for reference.

---

## 🔍 Known Issues and Tips

* **Pathfinding Overhead at Large Populations:** Above 200k-500k population, pathfinding volume rises sharply. Mod optimizations help mitigate lag, but hardware limits still apply.
* **Map Edge Floating-Point Precision:** Near extreme map edges, floating-point precision limits may cause terrain artifacts and simulation inaccuracies. Keep core urban zones toward the center.
* **Clear Mod Cache:** After a crash, open **Skyve** and click "Clear Mod Cache" to prevent potential save issues on next load.

---

## 🏆 Credits

* [CS Modding Discord](https://discord.gg/s6BcrFKepF) | [Cities 2 Modding Discord](https://discord.gg/ABrJqdZJNE)
* [CS2 Modding Instructions](https://github.com/rcav8tr/CS2-Modding-Instructions) by rcav8tr
* [BepInEx](https://github.com/BepInEx/BepInEx) | [Harmony](https://github.com/pardeike/Harmony)
* Special thanks to the following community members for their invaluable feedback, testing, and suggestions: Rebeccat, HideoKuze2501, Nulos, Jack the Stripper, Bbublegum/Blax, Sulley, krzychu124, and everyone else who helped!

---

# 地图尺寸扩展模组（28/43/57 km 及原版尺寸）— 经济改良、游戏内工具与性能优化

> **🧰 推荐配套工具 — MapExTools（可选）**：免费开源的独立 Windows 程序——游戏关闭时可一站式编辑 65 项 MapExt 设置（MapEx 设置）、切换模式与本地播放集、启停播放集模组、执行冲突预检与手动异常模组检查、跳过启动器直启游戏、诊断日志、检视或重命名本地存档、编辑本地地图文案及查看高度图。不在本模组包内，请前往 [GitHub Releases](https://github.com/Noel-leoN/MapExt2/releases)（或点击本页右侧 GitHub 图标）下载。

* **更大的地图**：57km（默认）、28km、43km（实验性）与 114km（不推荐）模式，也可使用原版 14km 尺寸获得其他优化。
* **经济与性能**：改写需求、求职找房与消费逻辑，缓解大人口规模下的寻路负担，可在游戏内调整。
* **游戏内工具**：HUD 仪表盘（统计、租金与寻路滑块及水体工具）、过境交通与宠物控制、编辑器跳过碰撞检测与高度图导出。
* **防错与菜单提示**：在读档、存盘与开新城界面显示按结果着色的尺寸徽标，并在读档与开新城详情区显示单行状态横幅；载入前拦截尺寸不符项（推迟加载时暂停并锁存），支持启动与运行期冲突检测。
* **地图扩展转换（可选）**：把原版 14km 城市或地图扩展至 28km / 57km，或把 28km 城市扩展至 57km。

---

## 🚀 开始使用

本模组的主线用法是**在大地图上从零建城**：载入一张对应尺寸的地图即可开始。

**沿用 57km（默认模式）**：无需任何设置，直接载入 57km 地图开始建城。

**改用其他尺寸**（28km / 43km / 114km / 原版 14km）：

1. 在**主菜单**打开 选项 -> 🅜 大地图 -> **地图尺寸** 标签页，用 **“► 地图尺寸模式”** 选择目标尺寸。
2. 点击 **“► 应用设置”** 应用。
3. **完全重启游戏。** MapExt 只在启动时应用一次地图尺寸——重启之前，本次游戏仍按当前模式运行，为新模式制作的存档也无法加载。
4. 重启后载入一张**与所选尺寸相符**的地图，即可开始建城。

各尺寸的地图可以自己制作（见下方“制作 1:1 地图”），也可以订阅其他玩家发布的对应尺寸地图。

> **⚠️ 尺寸必须匹配**：地图与所选模式的尺寸不一致时，地形会按错误比例采样。常规读档、继续、开新城与快速读档均会在载入前拦下不符项；若推迟加载模组导致先进入城市，MapExt 会在载入后弹窗暂停并在返回主菜单前阻止保存。

---

## 🗺️ 地图扩展转换（可选）

将已有城市或原版地图扩展至 28km 或 57km（不支持 43km / 114km）。原区域 1:1 居中保留，因高度图固定 `4096x4096`，DEM 精度按目标尺寸降低；外围复用原有背景世界地图（Worldmap）校准高度并平滑边缘，转换后移除旧背景层：

* **14km 原版存档／地图 → 28km**：嵌入中心 1/2 边长，**DEM 3.5m → 7m**；裁取原 57km 背景**中心 28km（边长 50%）**上采样填充。
* **14km 原版存档／地图 → 57km**：嵌入中心 1/4 边长，**DEM 3.5m → 14m**；**完整复用整张 57km 背景（100%）**。
* **28km 存档 → 57km**：嵌入中心 1/2 边长，**DEM 7m → 14m**；裁取背景**中心 57km（标准 114km 背景的边长 50%）**上采样填充，缺失或覆盖不足时改用平地并开出直水道。

存档转换解锁全部 529 块瓦片，原版地图开新城仅解锁中央 9 块（不保留作者起始瓦片）。原文件不变，另存为 `{名称}_MapExt{模式}`。

### 🛠️ 操作步骤

1. 在**主菜单**打开 选项 -> 🅜 大地图 -> **地图尺寸** 标签页，选择目标模式（28km 或 57km），点击 **“► 应用设置”**，然后**完全重启游戏**。
2. 在“地图尺寸”标签页开启 **“⚠ 地图扩展转换（实验性）”**。
3. **加载**存档，或用原版地图开新城。
4. 点击 **“扩展并加载”**（开新城为 **“扩展并开始”**）。模组按上述规则合成扩展地形（原版来源若无背景世界地图则以平地填充），在中央保留自然资源与地下水（28km 存档另保留地面与空气污染及土壤水），清除存档中的车辆与居民，将水体重置到海平面，并另存新档。
5. **再次完全重启游戏**后再游玩新存档，以便水体模拟与地图边界重新初始化。
6. 重启后：
   * **外部连接**保留在原边界，贸易与迁入照常。若想让车流从新边缘进出，可用开发者模式（`--developerMode`，游戏内按 Home 键摆放物件）或相关模组添加。请勿删光旧的外部连接：一个都不剩时，公司出口货物会导致闪退。
   * **水源与海平面**：原有水源会保留（旧版河、湖、海水水源会换算，旧式恒定海源由海平面取代）；若有水源不得不删除，完成提示会说明。后续调整见下方 **水体工具**。

> **不转换时**：选项关闭或选择“仍要继续”时，用原版地图开的新城会按所选尺寸拉伸——坡度变缓，自然资源随机生成。

---

## ⚠️ 必读注意事项

* **风险自负**：本模组深度修改游戏底层模拟系统。
* **模组兼容性**：同样改动经济或寻路的模组可能替换相同系统。本模组启动时会识别已知冲突模组并停用重叠的功能分组，进城后与运行期间也会持续诊断并提示系统或 Harmony 重叠。
* **勤备份存档**：务必使用“另存为”保存副本。切勿在模组未生效或卸载后覆盖 MapExt 存档。
* **硬件要求**：扩展地图建议显存 10GB 以上。若加载时遇到显存不足，请精简自定义资产。

---

## 💎 功能特性与工具

### 📏 地图尺寸模式
* **57km（默认）**：4x4 原版尺寸（DEM-14m）
* **43km（实验性）**：3x3（DEM-10.5m）
* **28km**：2x2（DEM-7m）
* **114km（不推荐）**：8x8（DEM-28m）
* **14km**：原版 1x1（DEM-3.5m）
* **地图瓦片**：固定为原版 529 格地图网格——每块瓦片随地图尺寸等比放大，而非数量增殖。
* **地形精度**：地图尺寸越大，地形采样精度相对降低。大尺寸边缘海岸线存在较多锯齿。

### 💡 经济与模拟
* **需求算法调整**：将原版 RCI 需求改为百分比制，标准化工业劳动力指标，并调整家庭租金承受力评估机制。
* **寻路距离控制**：按出行目的（购物、企业采购、休闲、求职、找房、就医/犯罪及四级就学）配置最大寻路成本上限，支持限制找房与企业采购候选数量，以及每轮求职、找房与寻路请求处理上限。
* **NoDogs 2.0**：3 个独立复选框（`禁止外出`、`阻止新生成`、`清除所有存量`，点击 **► 应用 NoDogs 设置** 生效），另可通过 **刷新宠物统计** 手动统计当前逻辑宠物数。
* **过境交通控制**：禁止过境交通车辆生成，降低道路寻路计算量。

### 🛠️ 游戏内工具与性能
* **HUD 仪表盘**：点击游戏内 HUD 的 **MAP/EXT** 按钮展开面板，包含城市统计、租金调控、寻路滑块与水体工具；关闭统计面板时停止数据采集（几乎零开销）。
* **高度图导出**：在 **开发者选项** 中可将当前城市地形导出为 16-bit 灰度 PNG 高度图，像素与高度 1:1 映射，可直接导入地图编辑器。提供五种方位（Native、垂直翻转、水平翻转、旋转 180、一次输出全部四份），并可另存原始 RAW。
* **水体工具**：海平面调节（最低 0.1m 滑块步进，支持直接输入数值）、应用与锁定、流速调节及水体重置；如需放置新水源或快速注水，请配合 **Water Features**。
* **跳过碰撞检测（编辑器）**：在地图编辑器中跳过物体放置碰撞检查（游戏内下拉项显示为英文：`Off (Vanilla)` 关闭 / `Trees Only` 仅树木 / `All Objects` 所有物体）。
* **禁用背景世界地图**：仅主菜单可见，且与“地图扩展转换”互斥。读档时阻止加载背景世界地图以降低 GPU 与显存开销。**开启后保存存档会永久丢弃背景世界地图数据。**
* **地形-水体优化**：GPU 缓冲预分配、远景地形降频更新与水体/雪模拟优化。

---

## 🛠️ 用法

### 🗺️ 制作 1:1 地图

在地图编辑器中导入对应尺寸的高度图与背景世界地图：

* **28km**：高度图 28,672m / 背景世界地图 114,688m
* **43km**：高度图 43,008m / 背景世界地图 172,032m
* **57km**：高度图 57,344m / 背景世界地图 229,376m
* **114km**：高度图 114,688m / 背景世界地图 458,752m

* **格式**：推荐原生 `4096x4096` 的 16 位灰度或 RGBA 格式（PNG/TIFF）；不超过 `8192x8192` 的尺寸会自动双线性重采样至 `4096x4096`。
* **提示**：不建议导入背景世界地图，其仅为视觉装饰，会增加额外渲染与显存开销（导入时模组会弹窗警告确认）。

### 📂 常用路径

* **高度图**：`%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\Heightmaps`
* **覆盖层**：`%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\Overlays`
* **日志**：`%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\Logs`
* **本地模组**：`%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\Mods`

### 🔗 推荐搭配模组

* **Skyve** — 播放集管理与存档备份。
* **Image Overlay** — 叠加真实地图参考。
* **Free Range Camera** — 解除相机视角限制。
* **Water Features** — 大地图水源放置与快速注水。
* **529 Tiles** — 解锁全部 529 块瓦片（原版仅允许 441 块）并提供额外瓦片功能。
* **Anarchy** — 无碰撞建造。

### 🔗 作者的其他模组

* **[SimpleRadio](https://mods.paradoxplaza.com/mods/145663/Windows)：** 将音乐文件放入文件夹即可成为游戏内电台，无需任何配置。
* **[SimpleBrush](https://mods.paradoxplaza.com/mods/145932/Windows)：** 解锁游戏内置的自然资源笔刷，并可一键恢复已耗尽的资源。

> **关于 EconomyEX**：独立版 [EconomyEX](https://mods.paradoxplaza.com/mods/137149/Windows) 已暂停更新，其全部经济与性能优化功能均已整合至 **MapExt**（含原版 14km 地图模式），无需单独安装。

---

## 🔍 已知问题与技巧

* **大人口寻路开销**：人口超过 20 万至 50 万后，寻路计算量显著增加。模组优化可缓解卡顿，但仍受硬件性能约束。
* **地图边缘浮点精度**：在地图极大边缘区域，浮点精度可能引起地形伪影和模拟不准确，建议核心城区尽量偏向中心建设。
* **清理模组缓存**：若遇异常崩溃，可在 Skyve 中执行“清理模组缓存”。

---

## 🏆 致谢

* [CS Modding Discord](https://discord.gg/s6BcrFKepF) | [Cities 2 Modding Discord](https://discord.gg/ABrJqdZJNE)
* [CS2 Modding Instructions](https://github.com/rcav8tr/CS2-Modding-Instructions) by rcav8tr
* [BepInEx](https://github.com/BepInEx/BepInEx) | [Harmony](https://github.com/pardeike/Harmony)
* 感谢社区成员提供的测试、建议与反馈：Rebeccat, HideoKuze2501, Nulos, Jack the Stripper, Bbublegum/Blax, Sulley, krzychu124 以及所有提供帮助的玩家。
