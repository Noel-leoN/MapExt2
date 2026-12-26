# Map Extended Mod (28/43/57 km + vanilla) — Economy Rework, In-Game Tools and Performance

> **🧰 Recommended Companion App — MapExTools (Optional):** A free, open-source Windows app. Change all 65 MapExt settings without starting the game, switch map sizes and playsets, turn playset mods on or off, check for mod conflicts and anomalies, start the game without the Paradox Launcher, read logs, manage local saves and maps, and view heightmaps. It is a separate download: get it from [GitHub Releases](https://github.com/Noel-leoN/MapExt2/releases) or via the GitHub icon on this page.

* **Extended Maps:** 57km (default), 28km, an experimental 43km mode, and a 114km mode (not recommended), alongside the vanilla 14km size.
* **Economy and Performance:** Reworked demand, job search, home search and shopping that ease the pathfinding load in large cities. Most of it can be adjusted in game.
* **In-Game Tools:** HUD dashboard (city statistics, rent and pathfinding sliders, water tools), through-traffic and pet controls, and heightmap export.
* **Safeguards:** Colored size badges in the Load, Save and New Game menus, a check that stops maps and saves of the wrong size before they load, and warnings about conflicting mods.
* **Map Extension Conversion (Optional):** Move a vanilla 14km city or map to 28km or 57km, or a 28km city to 57km.

---

## 🚀 Getting Started

The normal way to play is to start a new city on a map built for your chosen size.

**Staying on 57km (the default):** nothing to configure. Just load a 57km map and start building.

**Switching to another size** (28km, 43km, 114km, or vanilla 14km):

1. In the **Main Menu**, open Options -> 🅼 MapExt -> **MapSize** tab, and pick the size under **"► Map Size Mode"**.
2. Click **"► Apply Changes"**.
3. **Completely restart the game.** The map size is only applied at startup. Until you restart, the game keeps running in the current mode and cannot load saves made for the new one.
4. After restarting, load a map built for that size and start your city.

Maps for each size can be made yourself (see "Making a 1:1 Map" below) or subscribed from other players.

> **⚠️ Sizes must match:** Terrain is distorted when a map is loaded in the wrong mode, so MapExt stops mismatched maps and saves before they load. If one still opens because the game loaded its mods late, MapExt warns you, pauses the game and blocks saving until you return to the main menu.

---

## 🗺️ Map Extension Conversion (Optional)

Expands a city or vanilla map to 28km or 57km (43km and 114km are not supported). The original area stays in the center at its real size. The heightmap is always `4096x4096`, so terrain detail (DEM) gets coarser. The new outer area is built from the existing background terrain (worldmap) and blended at the seams; the separate background layer is then removed:

* **14km → 28km:** The original area takes up the middle half of the width, **DEM 3.5m → 7m**. The rest comes from the **center 28km** of the vanilla 57km worldmap.
* **14km → 57km:** The original area takes up the middle quarter, **DEM 3.5m → 14m**. The rest uses the **full 57km worldmap**.
* **28km save → 57km:** The original area takes up the middle half, **DEM 7m → 14m**. The rest comes from the **center 57km** of the worldmap; if there is none or it is too small, the outer area is flat with straight channels to the sea.

Converted saves have all 529 tiles unlocked. New cities on converted vanilla maps start with the central 9 tiles; the map author's starting tiles are not kept. Your original file is never changed; the result is saved as `{Name}_MapExt{Mode}`.

### 🛠️ Steps

1. In the **Main Menu**, open Options -> 🅼 MapExt -> **MapSize**, choose 28km or 57km, click **"► Apply Changes"**, and **restart**.
2. Enable **"⚠ Map Extension Conversion (Experimental)"** in **MapSize**.
3. **Load** the save or start a new city on a vanilla map.
4. Click **"Extend and Load"** (**"Extend and Start"** for a new city). MapExt builds the new terrain (flat around the edges if a vanilla map has no worldmap), keeps natural resources and groundwater in the center (28km saves also keep pollution and soil water), removes vehicles and residents from saves, resets water to sea level, and saves a copy.
5. **Restart the game** before playing the new save, so that water and map borders start up correctly.
6. After restarting:
   * **Outside Connections** stay at the old border, so trade and immigration continue. To add connections at the new edge, use developer mode (`--developerMode`, press Home in game to place objects) or a suitable mod. Do not remove every old connection: with none left, the game crashes when companies export goods.
   * **Water Sources and Sea Level:** Existing water sources are kept. Old-style river, lake and sea sources are converted, and old constant sea sources are replaced by the sea level. If a source had to be removed, the completion message says so. To adjust the sea level later, see **Water Tools** below.

> **Without conversion:** If the option is off or you choose "Continue Anyway", a new city on a vanilla map is stretched to the selected size — slopes become flatter and natural resources are randomly generated.

---

## ⚠️ Important: Read Before Use

* **Use at Your Own Risk:** This mod changes many of the game's core simulation systems.
* **Mod Compatibility:** Other mods that rework the economy or pathfinding may change the same systems. When MapExt recognizes one at startup, it turns off its own overlapping features for that session. It also reports other overlaps after loading and while you play.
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
* **Map Tiles:** Always the vanilla 529 tiles. On bigger maps each tile is bigger; there are not more of them.
* **Terrain Detail:** DEM is the distance between two terrain height points. The bigger the map, the coarser the terrain; coastlines look visibly jagged on the larger sizes.

### 💡 Economy and Simulation
* **Demand Rework:** Residential, commercial and industrial demand scales with the size of your city instead of using fixed numbers, so it keeps working in large cities. How households judge whether they can afford their rent is adjusted as well.
* **Travel Limits:** Set the maximum pathfinding cost (how far a trip may go) for shopping, company deliveries, leisure, job search, home search, hospital/crime and four school levels. You can also limit how many homes or suppliers are compared, and how many job, home and pathfinding requests are handled at a time.
* **NoDogs 2.0:** Keep pets off the streets (`Disable OnStreet`), stop new ones from appearing (`Prevent New Generation`) or remove all existing ones (`Purge All Existing`), then press **► Apply NoDogs Settings**. **Refresh Pet Count** shows how many pets there are.
* **No Through-Traffic:** Stops through traffic from spawning, which reduces congestion and pathfinding.

### 🛠️ In-Game Tools and Performance
* **HUD Dashboard:** Click **MAP/EXT** on the in-game HUD for city statistics, rent control, pathfinding sliders and water tools. Statistics are only collected while the panel is open.
* **Heightmap Export:** Save the current city's terrain from the Debug tab as a 16-bit grayscale PNG that the Map Editor can import directly at 1:1. Pick an orientation (Native, flip vertical, flip horizontal, rotate 180, or all four at once) and save a RAW file as well if you need it.
* **Water Tools:** Adjust the sea level in steps as small as 0.1m or type a value, apply or lock it, change the water speed, and reset the water simulation. To place new water sources or fill water quickly, use the **Water Features** mod.
* **Disable World Backdrop Map:** Loads saves without the terrain beyond the map border, which saves GPU time and VRAM. Main Menu only, and not together with Map Extension Conversion. **If you save while it is on, that background terrain is permanently lost from the save.**
* **Terrain and Water Performance:** Options to update distant terrain and water less often, freeze water while the game is paused, and skip snow simulation when there is no snow.

---

## 🛠️ Usage

### 🗺️ Making a 1:1 Map

Import heightmaps and worldmaps corresponding to your chosen mode in the Map Editor:

* **28km:** Heightmap 28,672m / Worldmap 114,688m
* **43km:** Heightmap 43,008m / Worldmap 172,032m
* **57km:** Heightmap 57,344m / Worldmap 229,376m
* **114km:** Heightmap 114,688m / Worldmap 458,752m

* **Format:** 16-bit grayscale or RGBA PNG/TIFF, ideally `4096x4096`. Other sizes up to `8192x8192` are resized to `4096x4096` automatically.
* **Tip:** Importing a worldmap is not recommended: it is only visual and costs extra rendering time and VRAM. The mod asks you to confirm before importing one.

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

* **Large Populations:** Pathfinding grows sharply above roughly 200k-500k residents. MapExt eases the lag, but your hardware still sets the limit.
* **Map Edges:** Very far from the map center, rounding errors can cause terrain glitches and inaccurate simulation. Keep the main city near the center.
* **Unexplained Crashes:** Turn on **Crash Recorder** in the Debug tab. After the next crash, attach that session's two `MapExtCrashRecorder-*` files (in the `Logs` folder) to your report.
* **Clear Mod Cache:** After a crash, open **Skyve** and click "Clear Mod Cache" to prevent potential save issues on next load.

---

## 🏆 Credits

* [CS Modding Discord](https://discord.gg/s6BcrFKepF) | [Cities 2 Modding Discord](https://discord.gg/ABrJqdZJNE)
* [CS2 Modding Instructions](https://github.com/rcav8tr/CS2-Modding-Instructions) by rcav8tr
* [BepInEx](https://github.com/BepInEx/BepInEx) | [Harmony](https://github.com/pardeike/Harmony)
* Special thanks to the following community members for their invaluable feedback, testing, and suggestions: Rebeccat, HideoKuze2501, Nulos, Jack the Stripper, Bbublegum/Blax, Sulley, krzychu124, and everyone else who helped!

---

# 地图尺寸扩展模组（28/43/57 km 及原版尺寸）— 经济改良、游戏内工具与性能优化

> **🧰 推荐配套工具 — MapExTools（可选）**：免费开源的 Windows 程序。不进游戏就能修改全部 65 项 MapExt 设置、切换地图尺寸和播放集、开关播放集里的模组、检查模组冲突与异常、跳过 Paradox 启动器进游戏、查看日志、管理本地存档与地图、查看高度图。需要单独下载：前往 [GitHub Releases](https://github.com/Noel-leoN/MapExt2/releases)，或点击本页右侧的 GitHub 图标。

* **更大的地图**：57km（默认）、28km、43km（实验性）和 114km（不推荐）；也可以保留原版 14km 尺寸，只用其他功能。
* **经济与性能**：重做了需求、求职、找房与购物，减轻大城市的寻路负担，多数参数可以在游戏里调整。
* **游戏内工具**：HUD 仪表盘（城市统计、租金与寻路滑块、水体工具）、过境交通与宠物控制、高度图导出。
* **防止读错尺寸**：读档、存档和开新城界面用颜色标出地图尺寸，尺寸不符的地图和存档会在载入前拦下，遇到冲突的模组会提醒你。
* **地图扩展转换（可选）**：把原版 14km 城市或地图扩展至 28km / 57km，或把 28km 城市扩展至 57km。

---

## 🚀 开始使用

最常见的玩法是**在大地图上从头建一座新城**：选一张对应尺寸的地图就能开始。

**使用 57km（默认）**：不用改任何设置，直接载入 57km 地图开始建城。

**改用其他尺寸**（28km / 43km / 114km / 原版 14km）：

1. 在**主菜单**打开 选项 -> 🅜 大地图 -> **地图尺寸** 标签页，用 **“► 地图尺寸模式”** 选择目标尺寸。
2. 点击 **“► 应用设置”** 应用。
3. **完全退出并重启游戏。** 地图尺寸只在启动时应用。重启之前，游戏仍按当前尺寸运行，也读不了新尺寸的存档。
4. 重启后载入一张**与所选尺寸相符**的地图，即可开始建城。

各尺寸的地图可以自己制作（见下方“制作 1:1 地图”），也可以订阅其他玩家发布的对应尺寸地图。

> **⚠️ 尺寸必须匹配**：用错尺寸时地形会变形，所以 MapExt 会在载入前拦下尺寸不符的地图和存档。如果因为游戏推迟加载模组而先进了城，MapExt 会弹窗提醒、暂停游戏，并在你回到主菜单前禁止保存。

---

## 🗺️ 地图扩展转换（可选）

把已有城市或原版地图扩展到 28km 或 57km（不支持 43km 和 114km）。原来的区域按真实大小放在正中央。高度图始终是 `4096x4096`，所以地图变大后，地形精度（DEM）会降低。新增的外围用原有的背景世界地图（Worldmap）补齐并平滑接缝，之后移除单独的背景层：

* **14km 原版存档／地图 → 28km**：原区域占中央一半边长，**DEM 3.5m → 7m**；外围取自原版 57km 背景的**中心 28km**。
* **14km 原版存档／地图 → 57km**：原区域占中央四分之一边长，**DEM 3.5m → 14m**；外围使用**整张 57km 背景**。
* **28km 存档 → 57km**：原区域占中央一半边长，**DEM 7m → 14m**；外围取自背景的**中心 57km**，没有背景或背景不够大时为平地，并开出通往外海的直水道。

转换后的存档会解锁全部 529 块地图分块；用原版地图开的新城只解锁中央 9 块，不保留地图作者设定的起始分块。原文件不会改动，结果另存为 `{名称}_MapExt{模式}`。

### 🛠️ 操作步骤

1. 在**主菜单**打开 选项 -> 🅜 大地图 -> **地图尺寸** 标签页，选择目标模式（28km 或 57km），点击 **“► 应用设置”**，然后**完全重启游戏**。
2. 在“地图尺寸”标签页开启 **“⚠ 地图扩展转换（实验性）”**。
3. **加载**存档，或用原版地图开新城。
4. 点击 **“扩展并加载”**（开新城为 **“扩展并开始”**）。MapExt 会按上面的规则生成地形（原版地图没有背景世界地图时，外围用平地补齐），保留中央的自然资源和地下水（28km 存档还会保留污染和土壤水），清除存档里的车辆与居民，把水位重置到海平面，然后另存一份。
5. **再次完全重启游戏**后再玩新存档，让水体和地图边界正常初始化。
6. 重启后：
   * **外部连接**保留在原边界，贸易与迁入照常。若想让车流从新边缘进出，可用开发者模式（`--developerMode`，游戏内按 Home 键摆放物件）或相关模组添加。请勿删光旧的外部连接：一个都不剩时，公司出口货物会导致闪退。
   * **水源与海平面**：原有水源会保留。旧版的河、湖、海水水源会自动换算，旧版恒定海源改由海平面代替；如果有水源不得不删除，完成提示里会说明。之后想调整海平面，见下方 **水体工具**。

> **不转换时**：选项关闭或选择“仍要继续”时，用原版地图开的新城会按所选尺寸拉伸——坡度变缓，自然资源随机生成。

---

## ⚠️ 必读注意事项

* **风险自负**：本模组改动了游戏的许多核心模拟系统。
* **模组兼容性**：其他改动经济或寻路的模组可能与 MapExt 改到同一个系统。启动时识别出这类模组，MapExt 会在本次游戏中关闭自己重叠的功能；进城后和游戏过程中发现其他重叠，也会提示你。
* **勤备份存档**：多用“另存为”保留副本。模组没有正常加载或已经卸载时，千万不要覆盖 MapExt 存档。
* **硬件要求**：扩展地图建议显存 10GB 以上。若加载时遇到显存不足，请精简自定义资产。

---

## 💎 功能特性与工具

### 📏 地图尺寸模式
* **57km（默认）**：4x4 原版尺寸（DEM-14m）
* **43km（实验性）**：3x3（DEM-10.5m）
* **28km**：2x2（DEM-7m）
* **114km（不推荐）**：8x8（DEM-28m）
* **14km**：原版 1x1（DEM-3.5m）
* **地图分块**：始终是原版的 529 块。地图越大，每块越大，数量不变。
* **地形精度**：DEM 是相邻两个高度点的间距。地图越大，地形越粗，大尺寸地图的海岸线会有明显锯齿。

### 💡 经济与模拟
* **需求重做**：住宅、商业和工业需求随城市规模按比例计算，不再用固定数值，大城市里也能正常起作用；家庭判断租金是否付得起的方式也做了调整。
* **出行距离上限**：分别设置购物、企业采购、休闲、求职、找房、就医/犯罪和四级学校的最高寻路成本（也就是最远能走多远）；还可以限制找房和企业采购时比较多少个候选，以及每轮处理多少求职、找房和寻路请求。
* **NoDogs 2.0**：三个独立选项：`禁止外出`、`阻止新生成`、`清除所有存量`，点击 **► 应用 NoDogs 设置** 生效；**刷新宠物统计** 可以查看当前有多少宠物。
* **过境交通控制**：不再生成过境车辆，减少拥堵和寻路计算。

### 🛠️ 游戏内工具与性能
* **HUD 仪表盘**：点击游戏内 HUD 的 **MAP/EXT** 按钮打开，包含城市统计、租金调控、寻路滑块和水体工具。统计数据只在面板打开时收集。
* **高度图导出**：在 **开发者选项** 里把当前城市的地形导出为 16 位灰度 PNG，可以按 1:1 直接导入地图编辑器。方位可选 Native、垂直翻转、水平翻转、旋转 180 或四种一次导出，需要时还能另存 RAW。
* **水体工具**：调节海平面（最小步进 0.1m，也可以直接输入数值）、应用或锁定海平面、调节流速、重置水体。要放置新水源或快速注水，请搭配 **Water Features**。
* **禁用背景世界地图**：读档时不加载地图边界外的背景地形，节省 GPU 和显存。只能在主菜单设置，且不能与“地图扩展转换”同时开启。**开启后保存，背景地形会从该存档中永久丢失。**
* **地形与水体性能**：可以降低远景地形和水体的更新频率、在暂停时冻结水体，以及在没有雪时跳过雪的模拟。

---

## 🛠️ 用法

### 🗺️ 制作 1:1 地图

在地图编辑器中导入对应尺寸的高度图与背景世界地图：

* **28km**：高度图 28,672m / 背景世界地图 114,688m
* **43km**：高度图 43,008m / 背景世界地图 172,032m
* **57km**：高度图 57,344m / 背景世界地图 229,376m
* **114km**：高度图 114,688m / 背景世界地图 458,752m

* **格式**：16 位灰度或 RGBA 图片（PNG/TIFF），推荐 `4096x4096`；其他不超过 `8192x8192` 的尺寸会自动缩放到 `4096x4096`。
* **提示**：不建议导入背景世界地图。它只影响远景外观，却会占用更多渲染时间和显存；导入前模组会弹窗请你确认。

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
* **529 Tiles** — 解锁全部 529 块地图分块（原版最多 441 块），并提供其他分块功能。
* **Anarchy** — 解除放置限制。

### 🔗 作者的其他模组

* **[SimpleRadio](https://mods.paradoxplaza.com/mods/145663/Windows)：** 将音乐文件放入文件夹即可成为游戏内电台，无需任何配置。
* **[SimpleBrush](https://mods.paradoxplaza.com/mods/145932/Windows)：** 解锁游戏内置的自然资源笔刷，并可一键恢复已耗尽的资源。

> **关于 EconomyEX**：独立版 [EconomyEX](https://mods.paradoxplaza.com/mods/137149/Windows) 已暂停更新，其全部经济与性能优化功能均已整合至 **MapExt**（含原版 14km 地图模式），无需单独安装。作者的 Paradox Mods 页面还有示例地图和存档可供参考。

---

## 🔍 已知问题与技巧

* **大人口城市**：人口超过大约 20 万至 50 万后，寻路计算量会急剧增加。MapExt 可以减轻卡顿，但上限仍取决于硬件。
* **地图边缘**：离地图中心非常远的地方，计算误差可能造成地形瑕疵和模拟不准。核心城区尽量建在中央附近。
* **不明闪退**：在 **开发者选项** 里打开 **闪退记录器**，下次闪退后，反馈时附上 `Logs` 文件夹里那一次的两个 `MapExtCrashRecorder-*` 文件。
* **清理模组缓存**：游戏崩溃后，建议在 **Skyve** 里点一次“清理模组缓存”，避免下次读档出问题。

---

## 🏆 致谢

* [CS Modding Discord](https://discord.gg/s6BcrFKepF) | [Cities 2 Modding Discord](https://discord.gg/ABrJqdZJNE)
* [CS2 Modding Instructions](https://github.com/rcav8tr/CS2-Modding-Instructions) by rcav8tr
* [BepInEx](https://github.com/BepInEx/BepInEx) | [Harmony](https://github.com/pardeike/Harmony)
* 感谢社区成员提供的测试、建议与反馈：Rebeccat, HideoKuze2501, Nulos, Jack the Stripper, Bbublegum/Blax, Sulley, krzychu124 以及所有提供帮助的玩家。
