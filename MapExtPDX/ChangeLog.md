## v4.15.0 - Economy, Trip Range and Noise Fixes

### New

* **HUD dashboard:** Sliders that currently have no effect are greyed out, with a hint on which option to turn on.

### Improved

* **Traffic and pets:** "No Through-Traffic", "NoDogs: Disable OnStreet" and "NoDogs: Prevent New Generation" are now applied every time you load a city, not just once at startup.
* **Startup check:** If a game update breaks a key part of MapExt, the main menu now shows a warning.
* **Painting trees in the editor (base game issue):** The editor rebuilds its entire object list whenever anything changes, even while the list is collapsed, so the more trees a map has, the slower it gets. MapExt now refreshes only what is shown. In our test with 1.8 million trees, painting went from about 1 FPS to over 70 FPS. When the list is very long, it updates about half a second after you stop.

### Changed

* **On by default:** "Consumer and Service Pathing Systems", "Resident AI Pathing" and "Vehicle AI and Pathfind Systems" are now on by default. Any you turned off yourself stay off.
* **Hospital and crime trips:** "Max Hospital/Crime Pathfind Cost" now defaults to 17000 (was 6000) and can go up to 200000. A value you set yourself is kept.
* **Commuting:** The trip to work now follows "Max Find Job Pathfind Cost" instead of the home search limit.
* **Rent sliders:** These now only work while "Household, Property and Rent Systems" is on. On extended maps they used to change rents even with that group off.

### Fixed

* **Business purchases:** Buying trips used the much lower household shopping limit and could not reach distant suppliers. They now follow "Company Max Delivery Pathfind Cost".
* **Choosing suppliers:** Businesses cared too much about distance. Stock and price now count as much as in the base game.
* **Park districts:** On extended maps, residents can now travel farther to visit them.
* **Homeless residents:** Those staying in a building were skipped when looking for jobs. They can now find work.
* **Household shopping:** Households that do not need a car now also buy other vehicle goods, as in the base game. Changes to "Household Purchase Amount Multiplier" now take effect right away.
* **Land value map:** Roads higher than 150 m were ignored, which on most maps meant every road. "Environment Effect on Land Value" now also works in areas without roads. This affects the land value view and park district upkeep, not rents.
* **Noise (base game bug):** Right next to very loud sources, noise became negative and made residents happier. These spots now get the normal noise penalty and warnings, on all map sizes.
* **Fish on 43km maps:** Fish were placed using only part of the water surface. In existing 43km saves they will move to the right spots.
* **Airplane and helicopter routes:** Saves loaded or converted later in the same session could keep routes laid out for the wrong map size. Routes are now recalculated on every load.

### Removed

* **"Skip Object Collision (Editor)":** It only hid placement errors and did not help with lag. The editor follows the base game's placement rules again.

### Note

* If you use MapExTools, please update it to v1.2.2 as well. Older versions change hospital/crime limits above 17000 back to 17000 when saving.

---

### 新增

* **HUD 仪表盘：** 当前不起作用的滑块会变灰，并提示要开启哪个选项。

### 改进

* **过境交通与宠物：** “禁止过境交通”“NoDogs：禁止外出”“NoDogs：阻止新生成”改为每次读档都会应用，不再只在启动时应用一次。
* **启动检查：** 如果游戏更新导致 MapExt 的关键部分失效，主菜单会给出提示。
* **编辑器铺树（原版问题）：** 原版编辑器里只要有物件变动，就会重建整个物件列表，列表收起时也一样，所以树越多越卡。现在只刷新看得到的部分。实测有 180 万棵树时，铺树从约 1 帧/秒提高到 70 帧/秒以上。列表很长时，停手约半秒后才会刷新。

### 改动

* **默认开启：** “消费采购与服务覆盖寻路系统组”“居民 AI 寻路优化”“载具 AI 与寻路系统组”现在默认开启。你自己关掉过的仍保持关闭。
* **就医与犯罪出行：** “就医/犯罪最高寻路成本”默认值从 6000 提高到 17000，最高可调到 200000。你改过的数值会保留。
* **上班通勤：** 上班能走多远，改由“找工作最高寻路成本”决定，不再跟着找房的上限走。
* **租金滑块：** 只在“找房与租金系统组”开启时起作用。以前在扩展地图上关掉这一组，滑块仍会影响租金。

### 修复

* **企业采购：** 采购出行误用了低得多的居民购物上限，去不了较远的供应商。现在按“公司货运最高寻路成本”计算。
* **挑选供应商：** 企业过于看重距离。现在库存和价格的影响与原版一致。
* **公园区：** 在扩展地图上，居民现在可以去更远的公园区游玩。
* **无家可归者：** 住在建筑里的无家可归者以前找工作时会被漏掉，现在恢复正常。
* **家庭购物：** 不需要买车的家庭现在也会购买其他汽车类商品，与原版一致。调整“家庭单次购物量倍率”后立即生效。
* **地价图：** 高于 150 m 的道路以前不计入，在多数地图上等于所有道路都没算。“环境对地价的影响”现在对没有道路的区域也有效。以上只影响地价视图和公园区维护费，不影响租金。
* **噪音（原版问题）：** 紧挨着强噪音源的地方，噪音会变成负数，反而让居民更幸福。现在这些地方会有正常的噪音影响和提示，所有地图尺寸都适用。
* **43km 地图的鱼类：** 鱼类分布以前只按一部分水面计算。读取已有的 43km 存档后，鱼群会移到正确的位置。
* **飞机与直升机航线：** 同一次游戏中再读取或转换其他存档时，航线可能仍按错误的地图尺寸分布。现在每次读档都会重新计算。

### 移除

* **“跳过碰撞检测（编辑器）”：** 它只是把放置错误藏起来，对卡顿没有帮助。编辑器恢复原版的放置规则。

### 提醒

* 使用 MapExTools 的玩家请同时更新到 v1.2.2。旧版在保存时，会把超过 17000 的“就医/犯罪最高寻路成本”改回 17000。
