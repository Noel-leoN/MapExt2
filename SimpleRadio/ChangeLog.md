## v1.1.0 - In-Game Playlist, Playback Modes and Diagnostics

* **[Playlist UI]:** Added a track list inside the in-game radio panel for custom stations: click any song to play immediately (auto-unpausing if paused) without interrupting emergency broadcasts or dropping remaining tracks in the current shuffle round.
* **[Playlist UI]:** Added a Shuffle/Sequential toggle in the playlist header synced with mod settings, auto-follow scrolling with a one-click locate button, and pagination (100 tracks per page) for stations with more than 200 tracks.
* **[Playback]:** Fixed shuffle repeating songs before a round ended, preserved queued tracks when switching stations and returning, and avoided repeating the last songs of the previous round at the start of a new one.
* **[Playback]:** Added Sequential playback order (Windows Explorer file name order) with optional `.m3u` / `.m3u8` playlist support in each station folder.
* **[Diagnostics]:** Added ignored audio file statistics in settings and `SimpleRadio.log` (covering disabled formats, unsupported or encrypted audio formats, and audio placed in subfolders), plus path warnings for `#`, `+`, and `%xx` characters.
* **[Fixes]:** Fixed a failed track being silently skipped for the rest of the session so repaired files recover after clicking Refresh Stations, and fixed edge cases with uppercase file extensions and Windows 8.3 wildcard matching.

---

### 主要变动

* **[歌单界面]：** 在游戏内电台面板右侧新增自定义电台歌单：点击任意曲目即可立即播放（暂停态自动恢复出声），不打断紧急广播，随机模式下保留本轮尚未播放的曲目。
* **[歌单界面]：** 歌单表头新增与设置页双向同步的随机/顺序切换按钮、切歌自动跟随滚动与一键定位按钮（`◎`），以及超过 200 首曲目时的自动分页（每页 100 首）。
* **[播放]：** 修复随机播放一轮未播完就中途重洗重复的问题；切走再切回时补播原本排队的曲目；新一轮开头避开上一轮末尾刚播过的几首。
* **[播放]：** 新增顺序循环播放模式（按资源管理器文件名排序），支持在电台文件夹放 `.m3u` 或 `.m3u8` 播放列表自定义顺序。
* **[加载诊断]：** 在设置页与 `SimpleRadio.log` 中汇总被忽略的音频文件（已关闭格式、不支持或加密音频格式、子文件夹内音频），并提示路径或文件名中的 `#`、`+`、`%xx` 特殊字符。
* **[修复]：** 修复曲目首次加载失败后整局被静默跳过的问题，修复文件后点击「刷新电台」即可恢复播放与时长显示；顺带修复大写扩展名热刷新重复注册与 Windows 8.3 短文件名通配符误匹配。
