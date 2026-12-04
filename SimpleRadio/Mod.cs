using System;
using Colossal.IO.AssetDatabase;
using Colossal.Logging;
using Game;
using Game.Modding;
using Game.SceneFlow;
using HarmonyLib;
using SimpleRadio.Core;
using SimpleRadio.Patches;
using SimpleRadio.Settings;

namespace SimpleRadio
{
    /// <summary>
    /// SimpleRadio Mod 入口。
    /// 极简自定义音乐播放器：将 OGG / MP3 / WAV 音频文件放入 ModsData/SimpleRadio/电台名/ 即可播放。
    /// </summary>
    public class Mod : IMod
    {
        // === Constants ===
        public const string ModName = "SimpleRadio";
        public const string HarmonyId = "SimpleRadio.Patch";

        // === Logger ===
        public static readonly ILog Logger = LogManager.GetLogger(ModName).SetShowsErrorsInUI(false);

        // === Singleton ===
        public static Mod Instance { get; private set; }

        // === Settings ===
        public SimpleRadioSettings Settings { get; private set; }

        // === Harmony ===
        private Harmony _harmony;

        #region IMod 接口

        public void OnLoad(UpdateSystem updateSystem)
        {
            // 退出窗口守卫：GameManager.TerminateGame 销毁 World 后若 playset 变化触发重新初始化，
            // updateSystem.World 已为 null，继续运行会在 UpdateAt 抛 NRE
            if (updateSystem?.World == null)
            {
                Logger.Warn($"跳过 {ModName} OnLoad：updateSystem 或其 World 为空（可能处于游戏退出阶段）");
                return;
            }

            Instance = this;
            Logger.Info($"Loading {ModName} v{ModAssemblyInfo.Version}...");

            try
            {
                // 1. 初始化设置面板
                Settings = new SimpleRadioSettings(this);
                Settings.RegisterInOptionsUI();
                GameManager.instance.localizationManager.AddSource("en-US", new LocaleEN(Settings));
                GameManager.instance.localizationManager.AddSource("zh-HANS", new LocaleHANS(Settings));
                GameManager.instance.localizationManager.AddSource("zh-HANT", new LocaleHANT(Settings));
                AssetDatabase.global.LoadSettings(ModName, Settings, new SimpleRadioSettings(this));
                StationSelection.Initialize(Settings);
                updateSystem.UpdateAt<SimpleRadioUISystem>(SystemUpdatePhase.UIUpdate);

                // 2. 解析 Mod 部署目录（通过游戏官方 API，适配本地和 PDX 订阅环境）
                string modDir = null;
                if (GameManager.instance.modManager.TryGetExecutableAsset(this, out var asset))
                {
                    modDir = new System.IO.FileInfo(asset.path).Directory?.FullName;
                    Logger.Info($"Mod 部署目录: {modDir}");
                }
                else
                {
                    Logger.Warn("无法通过 TryGetExecutableAsset 获取部署路径，图标可能不可用。");
                }

                // 3. 注册 COUI 图标资源
                IconManager.Register(modDir);

                // 4. 註冊額外音訊格式（MP3/WAV），無條件執行（見 AudioFormatHelper 說明）
                AudioFormatHelper.RegisterExtensions();

                // 5. 註冊 Harmony 補丁
                _harmony = new Harmony(HarmonyId);
                _harmony.CreateClassProcessor(typeof(RadioLoadPatch)).Patch();       // 載入保護、注入及恢復電台
                _harmony.CreateClassProcessor(typeof(RadioChannelPatch)).Patch();    // 切台排队曲补播、记录电台选择并通知歌单界面
                _harmony.CreateClassProcessor(typeof(PlaylistClipsPatch)).Patch();   // Prefix: 攔截執行期 clip 刷新

                // 无条件注册 AudioLoadPatch（多格式解码器选择）。
                // 其 Prefix 只拦截 SimpleRadio 自身的资产，其他资产一律放行，不依赖其他 Mod 是否存在。
                _harmony.CreateClassProcessor(typeof(AudioLoadPatch)).Patch();
                Logger.Info("已註冊 AudioLoadPatch（多格式解碼支援，獨立自主）。");

                Logger.Info($"{ModName} v{ModAssemblyInfo.Version} loaded successfully.");
            }
            catch (Exception e)
            {
                Logger.Error(e, $"Failed to load {ModName}");
            }
        }

        public void OnDispose()
        {
            Logger.Info($"Disposing {ModName}...");

            StationSelection.Dispose();
            StationLoader.ClearRadioInstance();

            if (Settings != null)
            {
                Settings.UnregisterInOptionsUI();
                Settings = null;
            }

            IconManager.Unregister();

            if (_harmony != null)
            {
                _harmony.UnpatchAll(HarmonyId);
                _harmony = null;
            }

            Instance = null;
        }

        #endregion
    }
}
