## v4.13.0 - Menu Size Badges and Settings Layout Alignment

* **[Save and Map Menu Hints]:** Load Game, Save Game, and New Game menus now display color-coded map size badges and a compact status banner showing whether each save or map matches the active MapExt mode, requires restarting after a mode change, can be converted, or would be blocked or stretched.
* **[Settings Names Alignment]:** Renamed and standardized option labels, punctuation, and descriptions across English, Simplified Chinese, and Traditional Chinese so every setting matches the companion MapExTools desktop app verbatim (existing setting keys and saved values are unchanged).
* **[Settings Page Layout]:** Added a MapExTools recommendation at the top of the MapSize home tab, moved conflict detection and system status onto the same tab without scrolling, split the five HUD dashboard default-open toggles into their own group without repeated prefixes, hid redundant group headers on the home tab, and removed an unsupported refresh icon glyph.
* **[Economy Tab Clarity]:** Marked the economy toggle group as requiring a game restart to take effect, updated localized tab names (Simplified/Traditional Chinese), and expanded system status descriptions to explain degraded and pending-restart states.
* **[Stability]:** Post-load prompts (save checks, conflict warnings and map conversion) now wait until the city has finished loading, and quitting the game after a playset change no longer reports a false initialization failure.

---

### 主要变动

* **[存档与选图菜单提示]：** 读档、存盘与开新城界面现会显示按判定结果着色的地图尺寸徽标与紧凑单行状态横幅，标明各项与当前 MapExt 模式是否匹配、待重启生效、可转换，或会被拦截／拉伸。
* **[设置名称对齐]：** 统一英／简／繁三语设置项名称、标点与说明措辞，与配套桌面工具 MapExTools 逐字一致（既有配置键名与已保存数值完全不变）。
* **[设置页布局整理]：** 在地图尺寸首页顶部新增 MapExTools 推荐提示，将冲突检测与系统状态迁至首页并精简为免滚动排布；将 5 项 HUD 仪表盘默认展开开关拆为独立分组并去掉重复前缀；隐藏首页冗余组名，移除游戏字体无法显示的刷新图标字形。
* **[经济页提示补充]：** 为经济系统开关组标注重启游戏后生效，更新简／繁中文页签名（经济修复与优化／經濟修復與最佳化），并在系统状态说明中补充降级与待重启状态的含义。
* **[稳定性]：** 读档后的提示框（存档检查、冲突警告与地图转换）改为等城市加载完成后再弹出；更换播放集后退出游戏不再误报初始化失败。
