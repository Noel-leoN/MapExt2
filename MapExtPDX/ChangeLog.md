## v4.14.0 - Stability, Faster Startup and Settings UI

* **[Startup Performance]:** Optimized patch target lookup during initialization to reduce MapExt startup load time.
* **[Stability]:** Fixed a scheduling order and component-write issue in pet teleportation that could cause crashes when the Job Search group is disabled.
* **[Stability]:** Added a missing-component guard when updating residential building pollution notifications, preventing possible crashes on saves with malformed custom building assets.
* **[Logging]:** Switched MapExt log output to direct file writes so log write failures no longer trigger in-game error popups.
* **[Road and Network Tools]:** Fixed an issue on extended maps where the single-point placement cursor far from the map center could deform into a vertical bar or disappear due to floating-point precision.
* **[Settings UI]:** Tightened row and group spacing on the MapExt options page so more settings fit on screen without extra scrolling.
* **[Settings Description]:** Clarified "Skip Object Collision (Editor)" so "Trees Only" notes that it applies only to single-tree placement while the tree brush still uses vanilla obstacle avoidance.

---

### 主要变动

* **[启动性能]：** 改进初始化阶段的补丁目标查找方式，缩短 MapExt 启动加载时间。
* **[稳定性]：** 修复宠物传送相关的系统调度顺序与组件写入问题，避免关闭找工作系统组时可能发生的闪退。
* **[稳定性]：** 为住宅区建筑污染通知更新补充组件存在性检查，防止存档中存在配置异常的自定义建筑资产时可能触发的崩溃。
* **[日志稳定性]：** MapExt 日志改用文件直写，避免日志写入异常触发游戏内报错弹窗。
* **[道路与管线工具]：** 修复扩展地图外围区域使用道路、管线等网络工具时，单点放置光标因浮点精度变形为竖条或消失的问题。
* **[设置页布局]：** 收紧 MapExt 设置页的行高与分组间距，同屏可显示更多设置项。
* **[设置说明]：** 更正“跳过碰撞检测（编辑器）”说明，明确“仅跳过树木”只对单棵放置的树木生效，树木笔刷仍按原版自动避让。
