## v4.15.0 - Economy, Trip Range, Noise and Editor Fixes

### New

* **HUD dashboard:** Sliders that have no effect under the current settings are now grayed out, with a hint showing which option to enable.

### Improved

* **Traffic and pets:** "No Through-Traffic", "NoDogs: Disable OnStreet" and "NoDogs: Prevent New Generation" are now reapplied on every city load instead of only once at startup.
* **Startup check:** Expanded detection for core patches broken by game updates, with a warning shown in the main menu.
* **Editor tree painting (base game issue):** The editor previously rebuilt and sorted its entire object list on every object change even while collapsed, causing severe lag on heavily forested maps. MapExt now skips hidden object rows and defers refreshes on very large lists (updating about 0.5 s after you stop, or every 10 s during continuous painting). In testing on a map with 1.8 million trees, normal brush painting rose from ~1 FPS to 70+ FPS (very large brushes see smaller gains).

### Changed

* **On by default:** "Consumer and Service Pathing Systems", "Resident AI Pathing" and "Vehicle AI and Pathfind Systems" are now enabled by default. Any groups you previously turned off remain off.
* **Hospital and crime trips:** "Max Hospital/Crime Pathfind Cost" now defaults to 17000 (previously 6000) with a maximum of 200000. Custom values are kept.
* **Commuting:** Work commutes now follow "Max Find Job Pathfind Cost" instead of the home search limit.
* **Rent sliders:** Rent sliders now apply only while "Household, Property and Rent Systems" is enabled. Previously, they still altered rents on extended maps even with that group turned off.

### Fixed

* **Business purchases:** Company buying trips previously used the much lower household shopping limit and could not reach distant suppliers. They now follow "Company Max Delivery Pathfind Cost".
* **Supplier selection:** Travel distance was weighted too heavily when businesses chose suppliers. Stock and price now carry the same weight as in the base game.
* **Park districts:** On extended maps, visits to park districts were restricted by the lower leisure limit. Residents can now travel farther to reach them.
* **Homeless job search:** Fixed an issue where homeless residents sheltering in a building were skipped when looking for work.
* **Household shopping:** Fixed an issue where households not buying a car skipped regular vehicle-shop goods, restoring base game behavior. Changes to "Household Purchase Amount Multiplier" now apply immediately.
* **Land value map:** Fixed roads above 150 m elevation being ignored (with default sea level around 512 m, this excluded nearly all roads on most maps). "Environment Effect on Land Value" now also applies to roadless areas. This affects the land value view and park district upkeep, not rents.
* **Noise overflow (base game bug):** Next to very loud sources, noise could wrap into negative values and unintentionally boost happiness. Affected spots now receive normal noise penalties and warnings across all map sizes.
* **Fish on 43km maps:** Fish distribution previously sampled only part of the water surface. Existing 43km saves automatically realign fish to the full water area on load.
* **Air routes:** Loading or converting another save in the same session could leave airplane and helicopter routes scaled to the wrong map size. Routes are now recalculated on every load.

### Removed

* **"Skip Object Collision (Editor)":** Removed because it did not resolve tree-painting lag; the actual cause is fixed above (see "Editor tree painting"). Editor placement rules return to base game behavior.

### Note

* If you use MapExTools, update it to v1.2.2 as well. Older versions reset "Max Hospital/Crime Pathfind Cost" values above 17000 back to 17000 when saving.

---

### 新增

* **HUD 仪表盘：** 当前设置下不生效的滑块会显示为灰色，并提示需要开启的对应选项。

### 改进

* **过境交通与宠物：** “禁止过境交通”“NoDogs：禁止外出”“NoDogs：阻止新生成”现改为每次读档时自动应用，不再仅在游戏启动时生效一次。
* **启动检查：** 扩展了核心补丁在游戏更新后失效的检测范围，发现异常时会在主菜单提示。
* **编辑器铺树卡顿（原版问题）：** 原版编辑器在任意物件变动时都会重建并排序全图物件列表（即便列表处于收起状态），导致树越多越卡。现改为跳过未展开的物件行，并在列表较大时延迟刷新（停笔约 0.5 秒后更新，连续涂抹时约每 10 秒更新一次）。在 180 万棵树的地图上实测，普通笔刷铺树从约 1 FPS 提升至 70+ FPS（超大笔刷提升相对较小）。

### 改动

* **默认开启：** “消费采购与服务覆盖寻路系统组”“居民 AI 寻路优化”“载具 AI 与寻路系统组”现改为默认开启；此前手动关闭的选项保持不变。
* **就医与犯罪出行：** “就医/犯罪最高寻路成本”默认值由 6000 提高至 17000，上限提高至 200000；已自定义的数值会保留。
* **上班通勤：** 上班通勤上限改由“找工作最高寻路成本”控制，不再受找房上限限制。
* **租金滑块：** 现仅在开启“找房与租金系统组”时生效。此前在扩展地图上关闭该分组时，滑块仍会影响租金。

### 修复

* **企业采购：** 企业采购出行此前误用了较低的居民购物上限，无法前往较远的供应商，现改为使用“公司货运最高寻路成本”。
* **挑选供应商：** 修复了企业采购时距离权重过高的问题，库存与价格的权重现已恢复与原版一致。
* **公园区：** 修复了扩展地图上居民受限于较低休闲上限、难以前往较远公园区的问题。
* **无家可归者求职：** 修复了滞留在建筑内的无家可归者在找工作时被跳过的问题。
* **家庭购物：** 修复了无需购车的家庭会跳过汽车商店日常消费的问题，现已恢复与原版一致；调整“家庭单次购物量倍率”现可立即生效。
* **地价图：** 修复了海拔高于 150 m 的道路被忽略的问题（原版默认海平面约 512 m，此前多数地图几乎漏算了全部道路）。“环境对地价的影响”现对无道路区域同样生效。以上仅影响地价视图与公园区维护费，不影响租金。
* **噪音溢出（原版问题）：** 紧邻强噪音源的区域此前可能因噪音值变为负数而反向增加幸福度，现已在所有地图尺寸下恢复正常的噪音惩罚与警告提示。
* **43km 地图鱼类分布：** 修复了鱼类分布此前仅采样部分水面的问题；读取已有 43km 存档后会自动重新对齐全图水面。
* **飞机与直升机航线：** 修复了同一次游戏会话内再次读档或转换存档时，航线可能沿用错误地图尺寸的问题，现改为每次读档重新计算。

### 移除

* **“跳过碰撞检测（编辑器）”：** 该选项未能减轻大量铺树时的卡顿，真正原因已由本版“编辑器铺树卡顿”优化解决，现予移除。编辑器放置规则恢复为原版默认。

### 提醒

* 使用配套工具 MapExTools 的玩家请同步更新至 v1.2.2。旧版在保存设置时，会将超过 17000 的“就医/犯罪最高寻路成本”重置回 17000。
