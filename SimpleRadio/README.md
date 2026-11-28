# SimpleRadio - Simple Custom Music Player

Drop your music files into a folder and they appear as a radio station in-game. Each folder is one station.

> **New in v1.1.0**: In-game playlist in the radio panel (click any track to play, switch Shuffle/Sequential in the header, auto-follow with one-click locate, and pagination for large stations), Sequential playback with optional `.m3u8` playlists, non-repeating Shuffle rounds, and loading diagnostics with recovery on Refresh Stations.

## Features

- **Zero Configuration**: Just create a folder and drop audio files
- **In-Game Playlist**: View every track of the current custom station directly in the radio panel, click any song to play immediately, auto-follow track changes with a locate button, and paginate stations with over 200 tracks
- **Multi-Format**: Supports OGG, MP3, and WAV; MP3 and WAV can each be turned off
- **Shuffle or Sequential**: Shuffle plays every song once per round; Sequential follows file names or your own `.m3u8` playlist, switchable in both the playlist header and mod settings
- **Auto Metadata**: Reads song title, artist, and duration from audio file tags
- **Remember Last Station**: Resumes your last used station across cities by default; optionally restore each city's saved station
- **Custom Icons**: Place `icon.svg` in any station folder, or use the built-in icon library
- **Hot Reload and Diagnostics**: Refresh stations without restarting; settings and `SimpleRadio.log` report ignored audio files, loading errors, and problematic path characters
- **Lightweight**: Event-driven updates with no per-frame work

## How to Use

1. Navigate to your game's user data folder:
   `%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\ModsData\SimpleRadio\`
2. Create a subfolder - the folder name becomes the station name
3. Place your audio files directly inside it (`.ogg`, `.mp3`, `.wav`); folders within a station are not scanned
4. Avoid `#`, `+`, or `%xx` (such as `%20`) in station folder or audio file names, as the game's audio loader cannot resolve them properly
5. Start the game, or click **Refresh Stations** in the settings if you are already in a city

> **Tip**: You can also click **"Open Data Folder"** in the settings panel to quickly navigate to the data directory.

### Example Structure

**ModsData/SimpleRadio/**

- **My Rock Station/** — track01.ogg, track02.mp3, playlist.m3u8 (optional play order), icon.svg (optional custom icon)
- **Chill Vibes/** — lofi_beat_1.ogg, lofi_beat_2.wav

## In-Game Playlist and Playback Order

When a SimpleRadio station is selected in the in-game radio panel, the right-hand detail view shows its full track list:

- **Click to Play**: Clicking any song plays it immediately (and unpauses the radio if paused) without interrupting active emergency broadcasts. In Shuffle mode, remaining unplayed songs in the current round are preserved.
- **Auto-Follow and Locate**: Track changes automatically jump to the active page and scroll the playing track into view; click the locate button (`◎`) in the header at any time to jump back.
- **Large Stations**: Stations with more than 200 tracks are paginated (100 tracks per page) to keep the panel responsive.
- **Shuffle or Sequential**: Switch globally from the playlist header or **Options > SimpleRadio > Info > Playback > Playback Order** (both stay synced):
  - **Shuffle** (default): every song plays once per round in random order, and a new round does not open with the songs that just played.
  - **Sequential**: songs play in file name order, the same as Windows Explorer (2 comes before 10), then loop.

**Set your own order**: in Sequential mode, put an `.m3u8` (or `.m3u`) playlist in the station folder with one file name per line. Listed songs play in that order and the rest follow by file name; lines starting with `#` are ignored. Save the playlist as UTF-8 (the Notepad default), then click **Refresh Stations**.

When you switch modes, the current song and the one already queued finish first.

## Supported Formats

- ✅ **OGG Vorbis** (.ogg) — Always enabled. Native game format, recommended (note: `.ogg` files encoded with Opus are not supported by the game decoder).
- ✅ **MP3** (.mp3) — Enabled by default. Widely compatible.
- ✅ **WAV** (.wav) — Enabled by default. See warning below.

> **WAV Warning**: WAV files are uncompressed and typically **10x larger** than OGG/MP3 (~30-50 MB per song). This may significantly increase disk usage and cause brief stuttering on HDD when switching tracks. **Recommended: convert WAV to OGG or MP3** for better performance.

MP3 and WAV can each be enabled or disabled in **Options > SimpleRadio > Format**; OGG is always on.

## Icons

Stations are assigned icons in the following priority:

1. **Custom icon**: Place an `icon.svg` file in the station folder
2. **Built-in icon library**: If `Resources/StationIcons/station_XX.svg` files exist in the mod directory, one is picked at random on every load
3. **Default icon**: Falls back to the default SimpleRadio icon

## In-Game Settings

Open **Options > SimpleRadio** to access:

- Number of loaded stations, loaded songs, and ignored audio files (check `SimpleRadio.log` for details)
- Data folder path
- **Open Data Folder** - opens the data directory in Explorer
- **Refresh Stations** - hot reload without restarting (available after entering a city; repaired tracks recover immediately)
- **Restore Last Used Station** - enabled by default under Info > Playback; disable to restore each city's saved station the next time you enter a city
- **Playback Order** - Shuffle (default) or Sequential, synced with the playlist header
- **Format toggles** - enable/disable MP3 and WAV support (click **Refresh Stations** to apply)

## Compatibility

- No known conflicts.
- Each station needs a unique name: a folder with the same name as an existing station is skipped.

## Requirements

- No additional dependencies

## Acknowledgments

- Thanks to [ExtendedRadio](https://mods.paradoxplaza.com/mods/75862/Windows): its source code was a helpful reference while learning how the game's radio system works.

## Other Mods by the Author

- **[MapExt](https://mods.paradoxplaza.com/mods/107939/Windows)** — 28/43/57km map size expansion, plus economy and pathfinding rework for large cities.
- **[SimpleBrush](https://mods.paradoxplaza.com/mods/145932/Windows)** — Unlocks the hidden natural resource brushes and restores depleted resources with one click.

---

# 极简自定义音乐播放器

将音乐文件放入文件夹即可在游戏中显示为电台，一个文件夹就是一个电台，开箱即用。

> **v1.1.0 新增**：电台面板内歌单点播（点击即播、表头切换随机/顺序、切歌自动跟随与一键定位、大曲库分页）、顺序播放与 `.m3u8` 播放列表、每轮不重复洗牌，以及加载诊断与修复后热刷新恢复。

## 功能

- **零配置**：创建文件夹并放入音频文件即可
- **游戏内歌单点播**：在原版电台面板右侧直接查看当前自定义电台的全部曲目，点击立即播放；切歌自动跟随滚动并附带一键定位按钮；超过 200 首自动分页
- **多格式**：支持 OGG、MP3、WAV，其中 MP3 和 WAV 可分别关闭
- **随机或顺序**：随机模式每轮每首各播一次；顺序模式按文件名或 `.m3u8` 播放列表播放，歌单表头与设置页双向同步
- **自动元数据**：自动读取音频文件中的歌曲名、艺术家与时长信息
- **记住上次电台**：默认跨城市恢复上次使用的电台，也可改为恢复各城市存档记录的电台
- **自定义图标**：在电台文件夹中放置 `icon.svg` 自定义图标，或使用内置图标库
- **热刷新与加载诊断**：无需重启即可刷新电台；设置页与 `SimpleRadio.log` 汇总被忽略的音频文件、解码失败原因与路径特殊字符提示
- **轻量级**：事件驱动更新，不做每帧轮询

## 使用方法

1. 打开游戏用户数据目录：
   `%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\ModsData\SimpleRadio\`
2. 创建子文件夹——文件夹名即为电台名
3. 将音频文件（`.ogg`、`.mp3`、`.wav`）直接放入其中，电台文件夹里的子文件夹不会被扫描
4. 电台文件夹名和音频文件名请避免包含 `#`、`+` 或 `%xx`（如 `%20`），否则游戏音频加载器会解析失败
5. 启动游戏；若已在城市中，在设置面板点击**刷新电台**即可

> **提示**：也可以在设置面板中点击**"打开数据目录"**快速定位。

### 目录结构示例

**ModsData/SimpleRadio/**

- **流行音乐/** — 歌曲1.ogg, 歌曲2.mp3, playlist.m3u8（可选，播放顺序）, icon.svg（可选自定义图标）
- **轻音乐/** — lofi_1.ogg, lofi_2.wav

## 游戏内歌单与播放顺序

在游戏内电台面板选中 SimpleRadio 电台后，右侧会显示该电台的完整歌单：

- **点击即播**：点击任意曲目即可开始播放（暂停状态下自动恢复出声），不打断正在播放的紧急广播；随机模式下保留本轮尚未播出的曲目。
- **自动跟随与定位**：切歌时自动翻页并滚动高亮行至视野内，也可随时点击表头的定位按钮（`◎`）跳回当前播放曲目。
- **大曲库分页**：超过 200 首的电台自动按每页 100 首分页展示，保持面板流畅。
- **随机或顺序**：可在歌单表头或 **选项 > SimpleRadio > 信息 > 播放 > 播放顺序** 切换（两处双向同步并保存）：
  - **随机**（默认）：每轮每首歌各播一次，顺序随机；新一轮开头不会是刚播过的几首。
  - **顺序**：按文件名顺序播放，与资源管理器的排序一致（2 排在 10 前面），播完从头循环。

**自定义顺序**：顺序模式下，在电台文件夹放一个 `.m3u8`（或 `.m3u`）播放列表，每行写一个文件名。列出的歌按列表顺序播放，其余按文件名排在后面；`#` 开头的行会被忽略。播放列表用 UTF-8 编码保存（记事本默认即是），然后点击**刷新电台**。

切换模式时，正在播放和已排进队列的歌会先播完。

## 支持格式

- ✅ **OGG Vorbis** (.ogg) — 始终启用，游戏原生格式，推荐使用（注：游戏解码器不支持 Opus 编码的 `.ogg` 文件）。
- ✅ **MP3** (.mp3) — 默认启用，广泛兼容。
- ✅ **WAV** (.wav) — 默认启用，请注意下方提醒。

> **WAV 提醒**：WAV 是无压缩格式，文件体积通常是 OGG/MP3 的 **10 倍**（每首约 30-50 MB）。可能显著增加磁盘占用，且在机械硬盘上切歌时可能出现短暂卡顿。**建议：将 WAV 转换为 OGG 或 MP3** 以获得更好的性能。

MP3 和 WAV 可在 **选项 > SimpleRadio > 格式** 中分别启用或禁用；OGG 始终启用。

## 图标

电台图标按以下优先级分配：

1. **自定义图标**：在电台文件夹中放置 `icon.svg`
2. **内置图标库**：若 mod 目录中存在 `Resources/StationIcons/station_XX.svg` 预设图标，每次加载会随机抽取一张
3. **默认图标**：兜底使用默认 SimpleRadio 图标

## 游戏内设置

打开 **选项 > SimpleRadio** 可查看：

- 已加载的电台数、歌曲数与已忽略音频数（详细原因请查看 `SimpleRadio.log`）
- 数据目录路径
- **打开数据目录** - 在资源管理器中打开数据目录
- **刷新电台** - 热刷新电台，无需重启（进入城市后可用，修复损坏文件后刷新即可恢复）
- **恢复上次使用的电台** - 位于“信息 > 播放”，默认开启；关闭后，下次进入城市改用存档记录的电台
- **播放顺序** - 随机（默认）或顺序，与歌单表头双向同步
- **格式开关** - 启用/禁用 MP3 和 WAV 支持（点击**刷新电台**即可生效）

## 兼容性

- 无已知冲突。
- 电台名称不能重复：与已有电台同名的文件夹会被跳过。

## 系统要求

- 无额外依赖

## 致谢

- 感谢 [ExtendedRadio](https://mods.paradoxplaza.com/mods/75862/Windows)：开发时参考了它的源码来了解游戏的电台系统。

## 作者的其他模组

- **[MapExt](https://mods.paradoxplaza.com/mods/107939/Windows)** — 28/43/57km 地图尺寸扩展，附带面向大城市的经济与寻路改良。
- **[SimpleBrush](https://mods.paradoxplaza.com/mods/145932/Windows)** — 解锁游戏内置的自然资源笔刷，并可一键恢复已耗尽的资源。
