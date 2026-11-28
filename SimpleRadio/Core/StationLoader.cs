using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Colossal.IO.AssetDatabase;
using Colossal.PSI.Environment;
using Game.Audio.Radio;
using HarmonyLib;
using SimpleRadio.Patches;
using static Game.Audio.Radio.Radio;

namespace SimpleRadio.Core
{
    /// <summary>
    /// 核心电台加载器：扫描 ModsData/SimpleRadio/ 目录，构建并注入自定义电台。
    /// 
    /// 目录结构:
    ///   ModsData/SimpleRadio/
    ///   ├── 我的摇滚电台/
    ///   │   ├── song1.ogg
    ///   │   ├── song2.ogg
    ///   │   ├── playlist.m3u8     ← 可选，顺序模式的播放顺序（见 StationSequence）
    ///   │   └── icon.svg          ← 可选电台图标
    ///   └── Chill Vibes/
    ///       ├── lofi_1.ogg
    ///       └── lofi_2.ogg
    /// </summary>
    public static class StationLoader
    {
        // === Constants ===
        private const string DataFolder = "SimpleRadio";
        internal const string NetworkKey = "SimpleRadio_CustomNetwork";
        private const int MaxLoggedIgnoredNames = 5;
        private const int MaxSubDirDepth = 3;

        // 所有本 Mod 认识的音频扩展名（用于在设置关闭时区分“已关闭格式”与“不支持的音频格式”）
        private static readonly HashSet<string> s_knownSupportedExtensions =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                ".ogg",
                ".mp3",
                ".wav"
            };

        // 顶层与子目录统一口径：仅统计常见音频与国内音乐 App 加密音频扩展名，
        // 封面图（cover.jpg）、歌词（.lrc）、说明文本、icon.svg、.m3u/.m3u8 及系统文件不计入“已忽略”
        private static readonly HashSet<string> s_audioExtensions =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                // 常规音频格式
                ".ogg", ".mp3", ".wav", ".flac", ".m4a", ".aac", ".wma", ".opus",
                ".ape", ".alac", ".aif", ".aiff", ".mka", ".weba", ".m4p", ".ac3", ".dts", ".amr",
                // 国内常见音乐 App 加密音频格式（.qmc* 变体另由 IsAudioExtension 前缀匹配）
                ".ncm", ".mflac", ".mflac0", ".mgg", ".mgg1", ".kgm", ".kgma", ".kwm", ".vpr",
                ".tm0", ".tm2", ".tm3", ".tm6"
            };

        // UnityWebRequest / new Uri("file://" + path) 会误解析的特殊字符：# 截断、+ 变空格、%xx 二次解码
        private static readonly Regex s_problematicUriPattern =
            new Regex(@"[#+]|%[0-9A-Fa-f]{2}", RegexOptions.Compiled);

        private readonly struct SubDirEntry
        {
            public readonly string Path;
            public readonly int Depth;

            public SubDirEntry(string path, int depth)
            {
                Path = path;
                Depth = depth;
            }
        }

        // === 统计数据（供设置面板展示） ===
        public static int LoadedStations { get; private set; }
        public static int LoadedSongs { get; private set; }
        public static int IgnoredFiles { get; private set; }

        /// <summary>
        /// 保存 Radio 实例引用，供热刷新使用。
        /// </summary>
        public static Radio RadioInstance { get; private set; }

        internal static void ClearRadioInstance()
        {
            RadioInstance = null;
        }

        /// <summary>
        /// 获取数据目录的完整路径（使用系统反斜杠，适配 explorer.exe）。
        /// </summary>
        public static string GetDataPath()
        {
            // EnvPath.kUserDataPath 来自 Application.persistentDataPath，使用正斜杠
            // 转换为系统原生路径分隔符并使用 Path.GetFullPath 确保 explorer.exe 在任何环境下都能正确解析
            string rawPath = Path.Combine(EnvPath.kUserDataPath, "ModsData", DataFolder);
            return Path.GetFullPath(rawPath);
        }

        /// <summary>
        /// 触发电台热刷新：调用 Radio.Reload() 重新加载所有电台。
        /// 我们的 Postfix 会在 LoadRadio 完成后自动再次执行。
        /// </summary>
        public static bool ReloadRadio()
        {
            if (!StationSelection.CanRefresh)
            {
                Mod.Logger.Warn("城市尚未就緒，無法刷新電台。");
                return false;
            }

            try
            {
                Mod.Logger.Info("正在热刷新电台...");

                bool completed = false;
                bool succeeded;
                StationSelection.BeginRefresh();
                try
                {
                    RadioInstance.Reload(true);
                    completed = true;
                }
                finally
                {
                    succeeded = StationSelection.EndRefresh(completed);
                }
                return succeeded;
            }
            catch (Exception e)
            {
                Mod.Logger.Error(e, "热刷新电台失败");
                return false;
            }
        }

        /// <summary>
        /// 在 Radio.LoadRadio Postfix 中调用，将自定义电台注入游戏。
        /// </summary>
        public static bool InjectCustomStations(Radio radio)
        {
            // 保存引用供热刷新使用，并重置本轮音频加载诊断去重集
            RadioInstance = radio;
            AudioLoadPatch.ResetDiagnostics();

            // === 1. 定位数据目录 ===
            string basePath = GetDataPath();
            WarnIfProblematicPath(
                basePath,
                "数据根目录路径",
                "Windows 用户名或数据路径包含会被 Unity 音频加载器误解析的字符，可能导致所有自定义歌曲加载失败。");
            if (!Directory.Exists(basePath))
            {
                try
                {
                    Directory.CreateDirectory(basePath);
                    Mod.Logger.Info($"数据目录已创建: {basePath}");
                    Mod.Logger.Info("请将音频文件（.ogg/.mp3/.wav）放入子文件夹中，然后点击\"刷新电台\"或重启游戏。");
                }
                catch (Exception e)
                {
                    Mod.Logger.Error(e, $"无法创建数据目录: {basePath}");
                    return false;
                }
            }

            // 目錄存在，但 Mod.OnLoad 執行時可能還不存在（首次安裝）→ 補一次
            IconManager.EnsureDataHost();

            // === 2. 获取 Radio 私有字典（一次性 Traverse） ===
            var traverse = Traverse.Create(radio);
            var networks = traverse.Field<Dictionary<string, RadioNetwork>>("m_Networks").Value;
            var channels = traverse.Field<Dictionary<string, RuntimeRadioChannel>>("m_RadioChannels").Value;

            if (networks == null || channels == null)
            {
                Mod.Logger.Error("无法访问 Radio 内部字典，跳过加载。");
                return false;
            }

            // === 3. 注册自定义网络 ===
            if (!networks.ContainsKey(NetworkKey))
            {
                networks[NetworkKey] = new RadioNetwork
                {
                    name = NetworkKey,
                    nameId = NetworkKey,
                    description = "SimpleRadio custom music stations",
                    icon = IconManager.NetworkIcon,
                    allowAds = false,
                    uiPriority = networks.Count
                };
            }

            // === 4. 扫描子目录并构建电台 ===
            LoadedStations = 0;
            LoadedSongs = 0;
            IgnoredFiles = 0;

            string[] stationDirs;
            try
            {
                stationDirs = Directory.GetDirectories(basePath);
            }
            catch (Exception e)
            {
                Mod.Logger.Error(e, $"无法读取数据目录: {basePath}");
                return false;
            }

            bool succeeded = true;
            foreach (var stationDir in stationDirs)
            {
                try
                {
                    succeeded &= LoadStation(stationDir, networks, channels);
                }
                catch (Exception e)
                {
                    Mod.Logger.Error(e, $"加载电台失败: {Path.GetFileName(stationDir)}");
                    succeeded = false;
                }
            }

            // === 5. 清除缓存让 UI 刷新 ===
            traverse.Field("m_CachedRadioChannelDescriptors").SetValue(null);

            Mod.Logger.Info(IgnoredFiles > 0
                ? $"[SimpleRadio] 加载完成: {LoadedStations} 个电台, {LoadedSongs} 首歌曲（另有 {IgnoredFiles} 个文件被忽略，详见上方日志）。"
                : $"[SimpleRadio] 加载完成: {LoadedStations} 个电台, {LoadedSongs} 首歌曲。");

            // 更新设置面板
            if (Mod.Instance?.Settings != null)
            {
                Mod.Instance.Settings.UpdateLoadInfo(LoadedStations, LoadedSongs, IgnoredFiles);
            }

            // 恢復由 RadioLoadPatch 的 Finalizer 執行，等完整 Postfix 鏈注入完成。
            return succeeded;
        }

        /// <summary>
        /// 加载单个电台目录。
        /// </summary>
        private static bool LoadStation(
            string stationDir,
            Dictionary<string, RadioNetwork> networks,
            Dictionary<string, RuntimeRadioChannel> channels)
        {
            string stationName = Path.GetFileName(stationDir);

            // channel.name = 字典 key（RadioUISystem 用 name 做字典查找，两者必须一致）
            string channelKey = stationName;

            if (channels.ContainsKey(channelKey))
            {
                Mod.Logger.Warn($"电台键名冲突，跳过: {channelKey}");
                return true;
            }

            // 检查电台文件夹名是否含 #/+/%xx 特殊字符（含 # 还会截断自定义 icon.svg 路径）
            WarnIfProblematicPath(
                stationName,
                $"电台文件夹名 '{stationName}'",
                "请重命名电台文件夹去除 #、+ 或 %xx（含 # 还会导致自定义 icon.svg 无法加载），然后点击「刷新电台」。");

            // --- 精确按扩展名扫描顶层文件（避免 Directory.GetFiles("*.ext") 的 Windows 8.3 短文件名误匹配） ---
            var enabledExts = new HashSet<string>(
                AudioFormatHelper.GetEnabledExtensions(),
                StringComparer.OrdinalIgnoreCase);

            var audioFiles = new List<string>();
            var disabledFormatFiles = new List<string>();
            var unsupportedAudioFiles = new List<string>();
            var problematicAudioFiles = new List<string>();
            var problematicTokens = new List<string>(3);

            foreach (var file in Directory.GetFiles(stationDir))
            {
                string fileName = Path.GetFileName(file);
                string ext = Path.GetExtension(file);

                if (enabledExts.Contains(ext))
                {
                    audioFiles.Add(file);
                    if (CollectProblematicTokens(fileName, problematicTokens))
                    {
                        problematicAudioFiles.Add(fileName);
                    }
                    continue;
                }

                if (s_knownSupportedExtensions.Contains(ext))
                {
                    disabledFormatFiles.Add(fileName);
                }
                else if (IsAudioExtension(ext))
                {
                    unsupportedAudioFiles.Add(fileName);
                }
            }

            if (problematicAudioFiles.Count > 0)
            {
                Mod.Logger.Warn(
                    $"路径诊断：电台 '{stationName}' 有 {problematicAudioFiles.Count} 个音频文件名含特殊字符 " +
                    $"{string.Join("、", problematicTokens)}（{FormatSampleNames(problematicAudioFiles)}）。" +
                    "请重命名文件去除 #、+ 或 %xx，否则播放时会被跳过，改完点击「刷新电台」。");
            }

            // 统计电台子文件夹内被忽略的音频文件（跳过链接目录、限制深度并隔离权限异常）
            int subDirAudioCount = CountSubDirAudioFiles(stationDir, stationName);
            int stationIgnored = disabledFormatFiles.Count + unsupportedAudioFiles.Count + subDirAudioCount;
            if (stationIgnored > 0)
            {
                IgnoredFiles += stationIgnored;
                LogStationIgnoredSummary(stationName, disabledFormatFiles, unsupportedAudioFiles, subDirAudioCount);
            }

            if (audioFiles.Count == 0)
            {
                Mod.Logger.Warn($"电台 '{stationName}' 没有支持的音频文件，跳过。");
                return true;
            }

            // 键是文件名，供播放列表匹配与排序
            var songs = new List<KeyValuePair<string, AudioAsset>>(audioFiles.Count);

            foreach (var audioFile in audioFiles)
            {
                var asset = AudioAssetHelper.LoadAndRegister(audioFile, stationName, NetworkKey);
                if (asset != null)
                {
                    songs.Add(new KeyValuePair<string, AudioAsset>(Path.GetFileName(audioFile), asset));
                }
            }

            if (songs.Count == 0)
            {
                Mod.Logger.Warn($"电台 '{stationName}' 没有成功加载的音频，跳过。");
                return false;
            }

            // --- 构建 Segment ---
            // clips 按顺序模式的播放顺序排列，并登记给 PlaylistOrder（原版建片段时会把它打乱）
            // tags 用于 PlaylistClipsPatch 识别 SimpleRadio segment（包含 NetworkKey）
            var clipsArray = StationSequence.Build(stationDir, stationName, songs);
            var segment = new Segment
            {
                type = SegmentType.Playlist,
                clips = clipsArray,
                tags = new[] { $"radio channel:{stationName}", $"radio station:{NetworkKey}" },
                clipsCap = clipsArray.Length
            };

            // --- 构建 Program（全天候 24 小时循环） ---
            var program = new Program
            {
                name = $"{stationName} Program",
                description = stationName,
                icon = null,
                startTime = "00:00",
                endTime = "00:00",
                loopProgram = true,
                pairIntroOutro = false,
                segments = new[] { segment }
            };

            // --- 构建 RadioChannel ---
            var channel = new RadioChannel
            {
                name = stationName,
                nameId = stationName,
                description = $"Custom station: {stationName}",
                icon = IconManager.GetStationIcon(stationName, stationDir),
                network = NetworkKey,
                uiPriority = channels.Count,
                programs = new[] { program }
            };

            // --- 注册到游戏 ---
            var runtimeChannel = channel.CreateRuntime(stationDir);
            channels[channelKey] = runtimeChannel;
            PlaylistOrder.Register(runtimeChannel, clipsArray);

            LoadedStations++;
            LoadedSongs += clipsArray.Length;

            Mod.Logger.Info($"  ✓ 电台 '{stationName}': {clipsArray.Length} 首歌曲");
            return songs.Count == audioFiles.Count;
        }

        /// <summary>
        /// 判断扩展名是否为已知音频或国内音乐 App 加密音频格式（顶层与子目录统一口径）。
        /// </summary>
        private static bool IsAudioExtension(string ext)
        {
            if (string.IsNullOrEmpty(ext)) return false;
            return s_audioExtensions.Contains(ext)
                || ext.StartsWith(".qmc", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsReparsePoint(string path)
        {
            try
            {
                return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
            }
            catch (Exception)
            {
                return true;
            }
        }

        /// <summary>
        /// 统计电台子目录中未被扫描的音频文件数；跳过联接点/符号链接，限制最大深度并隔离单目录访问异常。
        /// </summary>
        private static int CountSubDirAudioFiles(string stationDir, string stationName)
        {
            int count = 0;
            string[] topSubDirs;
            try
            {
                topSubDirs = Directory.GetDirectories(stationDir);
            }
            catch (Exception e)
            {
                Mod.Logger.Warn($"检查电台 '{stationName}' 子文件夹时无访问权限或失败: {e.Message}");
                return 0;
            }

            if (topSubDirs.Length == 0) return 0;

            var pendingDirs = new List<SubDirEntry>(topSubDirs.Length);
            foreach (var subDir in topSubDirs)
            {
                if (!IsReparsePoint(subDir))
                {
                    pendingDirs.Add(new SubDirEntry(subDir, 1));
                }
            }

            while (pendingDirs.Count > 0)
            {
                int last = pendingDirs.Count - 1;
                SubDirEntry entry = pendingDirs[last];
                pendingDirs.RemoveAt(last);
                try
                {
                    foreach (var file in Directory.GetFiles(entry.Path))
                    {
                        if (IsAudioExtension(Path.GetExtension(file)))
                        {
                            count++;
                        }
                    }

                    if (entry.Depth < MaxSubDirDepth)
                    {
                        foreach (var nested in Directory.GetDirectories(entry.Path))
                        {
                            if (!IsReparsePoint(nested))
                            {
                                pendingDirs.Add(new SubDirEntry(nested, entry.Depth + 1));
                            }
                        }
                    }
                }
                catch (Exception e)
                {
                    Mod.Logger.Warn($"扫描电台 '{stationName}' 子文件夹 '{Path.GetFileName(entry.Path)}' 时跳过: {e.Message}");
                }
            }

            return count;
        }

        private static void LogStationIgnoredSummary(
            string stationName,
            List<string> disabledFormatFiles,
            List<string> unsupportedAudioFiles,
            int subDirAudioCount)
        {
            var details = new List<string>(3);
            if (disabledFormatFiles.Count > 0)
            {
                details.Add($"设置页已关闭格式 {disabledFormatFiles.Count} 个（{FormatSampleNames(disabledFormatFiles)}，可在「格式」标签开启）");
            }
            if (unsupportedAudioFiles.Count > 0)
            {
                details.Add($"不支持的音频格式 {unsupportedAudioFiles.Count} 个（{FormatSampleNames(unsupportedAudioFiles)}，支持 .ogg/.mp3/.wav）");
            }
            if (subDirAudioCount > 0)
            {
                details.Add($"子文件夹内音频 {subDirAudioCount} 个（子文件夹不扫描，请直接放在电台文件夹内）");
            }

            Mod.Logger.Info($"  ! 电台 '{stationName}' 忽略了 {disabledFormatFiles.Count + unsupportedAudioFiles.Count + subDirAudioCount} 个音频文件：{string.Join("；", details)}");
        }

        private static string FormatSampleNames(List<string> names)
        {
            if (names.Count <= MaxLoggedIgnoredNames)
            {
                return string.Join(", ", names);
            }

            var sample = new string[MaxLoggedIgnoredNames];
            for (int i = 0; i < MaxLoggedIgnoredNames; i++)
            {
                sample[i] = names[i];
            }
            return $"{string.Join(", ", sample)} 等 {names.Count} 个";
        }

        private static void WarnIfProblematicPath(string text, string label, string suggestion)
        {
            var tokens = new List<string>(3);
            if (!CollectProblematicTokens(text, tokens)) return;

            Mod.Logger.Warn($"路径诊断：{label} 含特殊字符 {string.Join("、", tokens)}。{suggestion}");
        }

        private static bool CollectProblematicTokens(string text, List<string> tokens)
        {
            if (string.IsNullOrEmpty(text)) return false;

            MatchCollection matches = s_problematicUriPattern.Matches(text);
            if (matches.Count == 0) return false;

            foreach (Match m in matches)
            {
                string token = m.Value == "#"
                    ? "'#'"
                    : m.Value == "+"
                        ? "'+'"
                        : "'%xx'";
                if (!tokens.Contains(token))
                {
                    tokens.Add(token);
                }
            }
            return true;
        }
    }
}
