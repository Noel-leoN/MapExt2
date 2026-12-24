## v4.15.0 - Economy, Trip Range, Noise and Editor Fixes

### New

* **HUD dashboard:** Sliders inactive under current settings are now grayed out with a hint on which option to enable.

### Improved

* **Traffic and pets:** "No Through-Traffic", "NoDogs: Disable OnStreet" and "NoDogs: Prevent New Generation" now reapply on every city load instead of only at startup.
* **Startup check:** Expanded detection for core patches broken by game updates, with a main menu warning.
* **Editor tree painting (base game issue):** The editor rebuilt and sorted its full object list on every change even while collapsed, causing severe lag on forested maps. MapExt now skips hidden rows and defers large-list refreshes (~0.5 s after stopping, or every 10 s while painting). On a 1.8M-tree map, normal brush painting rose from ~1 FPS to 70+ FPS (very large brushes gain less).

### Changed

* **On by default:** "Consumer and Service Pathing Systems", "Resident AI Pathing" and "Vehicle AI and Pathfind Systems" now default to on. Any previously disabled groups stay off.
* **Hospital and crime trips:** "Max Hospital/Crime Pathfind Cost" now defaults to 17000 (was 6000; max 200000). Custom values are kept.
* **Commuting:** Work commutes now follow "Max Find Job Pathfind Cost" instead of the home search limit.
* **Rent sliders:** Now apply only while "Household, Property and Rent Systems" is on (previously still changed rents on extended maps when off).

### Fixed

* **Business purchases:** Company buying trips used the lower household shopping limit and missed distant suppliers. They now use "Company Max Delivery Pathfind Cost".
* **Supplier selection:** Distance was over-weighted when choosing suppliers. Stock and price now carry vanilla weight.
* **Park districts:** Visits on extended maps were capped by the lower leisure limit; residents can now travel farther to reach them.
* **Homeless job search:** Homeless residents sheltering in a building are no longer skipped when looking for work.
* **Household shopping:** Households not buying a car no longer skip regular vehicle-shop goods (matching base game). "Household Purchase Amount Multiplier" changes now apply immediately.
* **Land value map:** Roads above 150 m elevation are no longer ignored (with ~512 m sea level, nearly all roads were excluded). "Environment Effect on Land Value" now covers roadless areas too (affects the land value view and park upkeep, not rents).
* **Noise overflow (base game bug):** Noise near loud sources no longer wraps negative or boosts happiness; normal noise penalties and warnings apply across all map sizes.
* **Fish on 43km maps:** Fish now sample the full water surface; existing 43km saves realign automatically on load.
* **Air routes:** Airplane and helicopter routes now recalculate on every load instead of keeping the wrong map size across same-session loads or conversions.

### Removed

* **"Skip Object Collision (Editor)":** Removed since it did not fix tree-painting lag (actual cause fixed above). Editor placement returns to base game rules.

### Note

* Update MapExTools to v1.2.2 as well; older versions reset "Max Hospital/Crime Pathfind Cost" values above 17000 back to 17000 on save.

---

### 新增

* **HUD 仪表盘：** 当前设置下不生效的滑块会显示为灰色，并提示需开启的对应选项。

### 改进

* **过境交通与宠物：** “禁止过境交通”“NoDogs：禁止外出”“NoDogs：阻止新生成”现改为每次读档自动应用，不再仅在启动时生效一次。
* **启动检查：** 扩展了核心补丁在游戏更新后失效的检测范围，发现异常时会在主菜单提示。
* **编辑器铺树卡顿（原版问题）：** 原版编辑器在任意物件变动时都会重建并排序全图列表（收起时也照做），树越多越卡。现跳过未展开的物件行，列表较大时延迟刷新（停笔约 0.5 秒更新，连续涂抹每 10 秒左右更新）。180 万棵树实测：普通笔刷从约 1 FPS 提至 70+ FPS（超大笔刷提升较小）。

### 改动

* **默认开启：** “消费采购与服务覆盖寻路系统组”“居民 AI 寻路优化”“载具 AI 与寻路系统组”现默认开启；此前手动关闭的保持不变。
* **就医与犯罪出行：** “就医/犯罪最高寻路成本”默认值由 6000 提至 17000，上限提至 200000；自定义值保留。
* **上班通勤：** 上班通勤上限改由“找工作最高寻路成本”控制，不再受找房上限限制。
* **租金滑块：** 现仅在开启“找房与租金系统组”时生效（此前扩展地图关闭该组时仍会影响租金）。

### 修复

* **企业采购：** 企业采购出行此前误用较低的居民购物上限、无法前往较远供应商，现改用“公司货运最高寻路成本”。
* **挑选供应商：** 修复采购时距离权重过高的问题，库存与价格权重恢复与原版一致。
* **公园区：** 修复扩展地图上居民受限于较低休闲上限、难以前往较远公园区的问题。
* **无家可归者求职：** 修复滞留在建筑内的无家可归者找工作时被跳过的问题。
* **家庭购物：** 修复无需购车的家庭跳过汽车商店日常消费的问题，恢复与原版一致；调整“家庭单次购物量倍率”立即生效。
* **地价图：** 修复海拔高于 150 m 的道路被忽略的问题（默认海平面约 512 m，此前多数地图几乎漏算全部道路）。“环境对地价的影响”现对无道路区域同样生效。以上仅影响地价视图与公园区维护费，不影响租金。
* **噪音溢出（原版问题）：** 紧邻强噪音源的区域此前可能因噪音变负反而加幸福度，现已在所有地图尺寸下恢复正常噪音惩罚与警告。
* **43km 地图鱼类分布：** 修复鱼类分布此前仅采样部分水面的问题；读取已有 43km 存档后自动重新对齐全图水面。
* **飞机与直升机航线：** 修复同一游戏会话内再次读档或转换存档时航线沿用错误地图尺寸的问题，现每次读档重新计算。

### 移除

* **“跳过碰撞检测（编辑器）”：** 未能减轻铺树卡顿，真正原因已由本版“编辑器铺树卡顿”优化解决，现予移除；编辑器放置恢复原版规则。

### 提醒

* 使用配套工具 MapExTools 请同步更新至 v1.2.2；旧版保存设置时会将超过 17000 的“就医/犯罪最高寻路成本”重置回 17000。
