using System;
using System.IO;
using System.Text;
using Colossal.Json;
using Colossal.Logging;
using Colossal.PSI.Environment;

namespace SimpleFastLoad.Core
{
    /// <summary>
    /// SimpleFastLoad 启动期只读配置快照。
    /// 从 <c>EnvPath.kUserDataPath/ModsData/SimpleFastLoad/SimpleFastLoad.json</c> 读取，
    /// 缺失或损坏时回退默认值并写出默认文件。
    /// </summary>
    public sealed class FastLoadConfig
    {
        #region Constants

        public const int CurrentConfigVersion = 1;
        public const string ConfigFileName = "SimpleFastLoad.json";

        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        #endregion

        #region Fields

        public int ConfigVersion { get; }

        // --- Phase 0: M0 测量探针与影子校验 ---
        public bool EnableProbe { get; }
        public bool ShadowValidation { get; }

        // --- Phase 1: 模块开关（Phase 0 默认全部关闭，按门槛逐一启用） ---
        public bool EnableM3ExistsIndex { get; }
        public bool EnableM1FrameBudget { get; }
        public bool EnableM4LoadingScreen { get; }
        public bool EnableM2cLocalizationBatch { get; }
        public bool EnableM2CokPreparse { get; }
        public bool EnableM2IsPersistentShortCircuit { get; }
        public bool EnableM2bPlaysetEntryCollect { get; }
        public bool EnablePersistentCache { get; }

        // --- Phase 1: 参数配置 ---
        public int FrameBudgetMsLoading { get; }
        public int FrameBudgetMsMenu { get; }

        // M4：启动与主菜单的加载画面在调用方开始等待后再留的帧数（0–30，原版固定 30 帧），以及这两种加载画面的进度轮询间隔
        public int LoadingScreenTailFrames { get; }
        public int LoadingScreenPollIntervalMs { get; }

        // M2：后台预解析的并发线程数；回放线程等待解析中的包时，后台连续这么久没有进展就交回原版
        public int PreparseMaxConcurrency { get; }
        public int PreparseWaitTimeoutMs { get; }

        #endregion

        #region Lifecycle

        private FastLoadConfig(ConfigDto dto)
        {
            ConfigVersion = dto.ConfigVersion > 0 ? dto.ConfigVersion : CurrentConfigVersion;
            EnableProbe = dto.EnableProbe;
            ShadowValidation = dto.ShadowValidation;

            EnableM3ExistsIndex = dto.EnableM3ExistsIndex;
            EnableM1FrameBudget = dto.EnableM1FrameBudget;
            EnableM4LoadingScreen = dto.EnableM4LoadingScreen;
            EnableM2cLocalizationBatch = dto.EnableM2cLocalizationBatch;
            EnableM2CokPreparse = dto.EnableM2CokPreparse;
            EnableM2IsPersistentShortCircuit = dto.EnableM2IsPersistentShortCircuit;
            EnableM2bPlaysetEntryCollect = dto.EnableM2bPlaysetEntryCollect;
            EnablePersistentCache = dto.EnablePersistentCache;

            FrameBudgetMsLoading = Clamp(dto.FrameBudgetMsLoading, 1, 5000);
            FrameBudgetMsMenu = Clamp(dto.FrameBudgetMsMenu, 1, 5000);
            LoadingScreenTailFrames = Clamp(dto.LoadingScreenTailFrames, 0, 30);
            LoadingScreenPollIntervalMs = Clamp(dto.LoadingScreenPollIntervalMs, 1, 1000);
            PreparseMaxConcurrency = Clamp(dto.PreparseMaxConcurrency, 1, 16);
            PreparseWaitTimeoutMs = Clamp(dto.PreparseWaitTimeoutMs, 100, 120000);
        }

        #endregion

        #region Helpers

        /// <summary>
        /// 获取 SimpleFastLoad 的用户数据目录（<c>ModsData/SimpleFastLoad</c>）。
        /// 严禁写入 <c>.cache/Mods/pdx_mods/</c>。
        /// </summary>
        public static string GetDataDirectory()
        {
            return Path.Combine(EnvPath.kUserDataPath, "ModsData", Mod.ModName);
        }

        /// <summary>
        /// 获取默认配置文件完整路径。
        /// </summary>
        public static string GetDefaultConfigPath()
        {
            return Path.Combine(GetDataDirectory(), ConfigFileName);
        }

        /// <summary>
        /// 创建默认配置快照（不触盘）。
        /// </summary>
        public static FastLoadConfig CreateDefault()
        {
            return new FastLoadConfig(new ConfigDto());
        }

        /// <summary>
        /// 从默认路径读取配置快照；缺失或损坏时使用默认值、记录 INFO 并写出默认文件。
        /// </summary>
        public static FastLoadConfig LoadOrCreate(ILog logger)
        {
            string configPath;
            try
            {
                configPath = GetDefaultConfigPath();
            }
            catch (Exception ex)
            {
                logger?.Info($"无法解析配置目录路径，使用内存默认配置: {ex.Message}");
                return CreateDefault();
            }

            return LoadOrCreateFromPath(configPath, logger);
        }

        /// <summary>
        /// 从指定路径读取配置快照（便于离线测试）。
        /// </summary>
        public static FastLoadConfig LoadOrCreateFromPath(string configPath, ILog logger)
        {
            if (string.IsNullOrEmpty(configPath))
            {
                logger?.Info("配置路径为空，使用默认配置。");
                return CreateDefault();
            }

            if (!File.Exists(configPath))
            {
                ConfigDto defaults = new ConfigDto();
                logger?.Info($"配置文件不存在，使用默认值并写出默认文件: {configPath}");
                TryWriteDto(configPath, defaults, logger);
                return new FastLoadConfig(defaults);
            }

            try
            {
                string raw = File.ReadAllText(configPath, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(raw))
                {
                    throw new InvalidDataException("配置文件为空。");
                }

                Variant variant = JSON.Load(raw);
                if (!(variant is ProxyObject))
                {
                    throw new InvalidDataException("配置根节点不是 JSON 对象。");
                }

                ConfigDto dto = new ConfigDto();
                JSON.WriteInto(variant, dto);
                FastLoadConfig snapshot = new FastLoadConfig(dto);
                logger?.Info($"已加载配置快照: {configPath} | {snapshot.FormatSummary()}");
                return snapshot;
            }
            catch (Exception ex)
            {
                ConfigDto defaults = new ConfigDto();
                logger?.Info($"配置文件损坏或解析失败（{ex.Message}），回退默认值并重写默认文件: {configPath}");
                TryWriteDto(configPath, defaults, logger);
                return new FastLoadConfig(defaults);
            }
        }

        /// <summary>
        /// 生成单行配置摘要，供启动日志记录。
        /// </summary>
        public string FormatSummary()
        {
            return $"v{ConfigVersion} Probe={EnableProbe}, Shadow={ShadowValidation}, "
                + $"M3={EnableM3ExistsIndex}, M1={EnableM1FrameBudget}({FrameBudgetMsLoading}/{FrameBudgetMsMenu}ms), "
                + $"M4={EnableM4LoadingScreen}({LoadingScreenTailFrames}f/{LoadingScreenPollIntervalMs}ms), "
                + $"M2c={EnableM2cLocalizationBatch}, M2={EnableM2CokPreparse}(conc={PreparseMaxConcurrency},wait={PreparseWaitTimeoutMs}ms,isPersist={EnableM2IsPersistentShortCircuit}), "
                + $"M2b={EnableM2bPlaysetEntryCollect}, Cache={EnablePersistentCache}";
        }

        private static void TryWriteDto(string configPath, ConfigDto dto, ILog logger)
        {
            try
            {
                string dir = Path.GetDirectoryName(configPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                string json = JSON.Dump(dto, EncodeOptions.PreserveUnicode);
                string tempPath = configPath + ".tmp." + Guid.NewGuid().ToString("N");
                try
                {
                    File.WriteAllText(tempPath, json + "\n", Utf8NoBom);
                    if (File.Exists(configPath))
                    {
                        File.Replace(tempPath, configPath, destinationBackupFileName: null);
                    }
                    else
                    {
                        File.Move(tempPath, configPath);
                    }
                }
                finally
                {
                    if (File.Exists(tempPath))
                    {
                        try
                        {
                            File.Delete(tempPath);
                        }
                        catch
                        {
                            // 忽略临时文件清理异常
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                logger?.Info($"写出默认配置文件失败（不影响默认快照生效）: {ex.Message}");
            }
        }

        private static int Clamp(int value, int min, int max)
        {
            if (value < min)
            {
                return min;
            }
            if (value > max)
            {
                return max;
            }
            return value;
        }

        /// <summary>
        /// 可序列化配置 DTO（仅供 <see cref="Colossal.Json.JSON"/> 读写，运行期对外仅暴露只读快照）。
        /// </summary>
        private sealed class ConfigDto
        {
            public int ConfigVersion { get; set; } = CurrentConfigVersion;

            public bool EnableProbe { get; set; } = true;
            public bool ShadowValidation { get; set; } = false;

            public bool EnableM3ExistsIndex { get; set; } = false;
            public bool EnableM1FrameBudget { get; set; } = false;
            public bool EnableM4LoadingScreen { get; set; } = false;
            public bool EnableM2cLocalizationBatch { get; set; } = false;
            public bool EnableM2CokPreparse { get; set; } = false;
            public bool EnableM2IsPersistentShortCircuit { get; set; } = false;
            public bool EnableM2bPlaysetEntryCollect { get; set; } = false;
            public bool EnablePersistentCache { get; set; } = false;

            public int FrameBudgetMsLoading { get; set; } = 150;
            public int FrameBudgetMsMenu { get; set; } = 50;
            public int LoadingScreenTailFrames { get; set; } = 3;
            public int LoadingScreenPollIntervalMs { get; set; } = 33;
            public int PreparseMaxConcurrency { get; set; } = 4;
            public int PreparseWaitTimeoutMs { get; set; } = 10000;
        }

        #endregion
    }
}
