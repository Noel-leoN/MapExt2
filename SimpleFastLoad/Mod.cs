using System;
using Colossal.Logging;
using Game;
using Game.Modding;
using SimpleFastLoad.Core;

namespace SimpleFastLoad
{
    /// <summary>
    /// SimpleFastLoad Mod 入口（纯官方 Builtin 形态）。
    /// 仅负责退出窗口守卫、异常兜底与调用进程级幂等入口 <see cref="FastLoadBootstrap"/>。
    /// </summary>
    public class Mod : IMod
    {
        #region Constants

        public const string ModName = "SimpleFastLoad";

        #endregion

        #region Fields

        /// <summary>
        /// 独立日志器（红线 8：不引用 MapExtPDX.MapExt.Core.ModLog）。
        /// </summary>
        public static readonly ILog Logger = LogManager.GetLogger(ModName).SetShowsErrorsInUI(false);

        /// <summary>
        /// 当前 Mod 实例引用。
        /// </summary>
        public static Mod Instance { get; private set; }

        /// <summary>
        /// <see cref="OnLoad"/> 是否发生过未预期中断。
        /// </summary>
        public static bool InitializationFailed { get; private set; }

        #endregion

        #region Lifecycle

        public void OnLoad(UpdateSystem updateSystem)
        {
            // 红线 8 / mod-traps §2.11：退出窗口内 GameManager.TerminateGame 销毁 World 后若 playset 变化重触发，
            // updateSystem.World 已为 null，必须在入口首行早退
            if (updateSystem?.World == null)
            {
                Logger.Warn($"跳过 {ModName} OnLoad：updateSystem 或其 World 为空（可能处于游戏退出阶段）");
                return;
            }

            try
            {
                InitializationFailed = false;
                Instance = this;
                Logger.Info($"Loading {ModName} v{ModAssemblyInfo.Version}...");

                FastLoadBootstrap.Install(FastLoadBootstrap.BuiltinCaller);

                Logger.Info($"{ModName} v{ModAssemblyInfo.Version} loaded.");
            }
            catch (Exception ex)
            {
                InitializationFailed = true;
                Logger.Error(ex, $"{ModName} OnLoad 中断，本次会话未生效");
            }
        }

        public void OnDispose()
        {
            Logger.Info($"Disposing {ModName}...");

            try
            {
                FastLoadBootstrap.Uninstall();
            }
            catch (Exception ex)
            {
                Logger.Error(ex, $"{ModName} OnDispose 清理异常");
            }
            finally
            {
                Instance = null;
            }

            Logger.Info($"Disposed {ModName}.");
        }

        #endregion
    }
}
