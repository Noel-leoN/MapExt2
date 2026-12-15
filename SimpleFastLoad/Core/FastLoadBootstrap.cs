using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using Colossal.IO.AssetDatabase;
using Colossal.Localization;
using Game.SceneFlow;
using HarmonyLib;
using ICSharpCode.SharpZipLib.Zip;
using SimpleFastLoad.Instrumentation;
using PdxMod = Colossal.PSI.Common.Mod;

namespace SimpleFastLoad.Core
{
    /// <summary>
    /// SimpleFastLoad 进程级幂等引导入口。
    /// 全部补丁收敛到 <see cref="Install(string)"/>，以进程级 <see cref="AppDomain"/> 标记防重复安装，
    /// 并以程序集私有标记保护 <see cref="Uninstall"/>，为 Phase 2 Preloader 预留兼容边界。
    /// </summary>
    public static class FastLoadBootstrap
    {
        #region Constants

        public const string HarmonyId = "SimpleFastLoad.Patch";

        private const string InstalledAppDomainKey = "SimpleFastLoad.Bootstrap.Installed.v1";
        private static readonly object ProcessLock = string.Intern("SimpleFastLoad.Bootstrap.Lock.v1");

        #endregion

        #region Fields

        private static bool s_InstalledByThisAssembly;
        private static Harmony s_Harmony;
        private static FastLoadConfig s_Config;
        private static readonly List<(string Name, Action Teardown)> s_Teardowns = new List<(string Name, Action Teardown)>();

        /// <summary>
        /// 当前生效的启动期只读配置快照。
        /// </summary>
        public static FastLoadConfig Config => s_Config;

        /// <summary>
        /// 是否由当前程序集副本完成了安装。
        /// </summary>
        public static bool IsInstalledByThisAssembly => s_InstalledByThisAssembly;

        #endregion

        #region Lifecycle

        /// <summary>
        /// 进程级幂等安装入口。
        /// </summary>
        /// <param name="caller">调用方标识（如 <c>Builtin:IMod</c> 或未来 <c>BepInEx:Preloader</c>）。</param>
        /// <returns>若本次调用实际完成了安装返回 <c>true</c>；若进程内已安装过则返回 <c>false</c>。</returns>
        public static bool Install(string caller)
        {
            string normalizedCaller = string.IsNullOrEmpty(caller) ? "unknown" : caller;

            lock (ProcessLock)
            {
                object existing = AppDomain.CurrentDomain.GetData(InstalledAppDomainKey);
                if (existing != null)
                {
                    Mod.Logger.Info($"跳过重复安装（caller={normalizedCaller}）：进程内已由 '{existing}' 完成安装。");
                    return false;
                }

                s_Config = FastLoadConfig.LoadOrCreate(Mod.Logger);
                s_Teardowns.Clear();

                // 在挂载任何补丁前记录基线 IL 指纹与 M1 状态机解析结果
                LogPhase1TargetDiagnostics();

                s_Harmony = new Harmony(HarmonyId);

                // 逐模块显式注册（禁止 PatchAll）；单模块失败仅停用自身并记 WARN
                RegisterModule(
                    "M0:LoadTimingProbe",
                    s_Config.EnableProbe,
                    (h, cfg) => LoadTimingProbe.Install(h, cfg));

                // Phase 1 模块将在通过 M0 实测门槛后按 D7 顺序（M3→M1→M4→M2c→M2→M2b→Cache）接入

                AppDomain.CurrentDomain.SetData(InstalledAppDomainKey, normalizedCaller);
                s_InstalledByThisAssembly = true;

                Mod.Logger.Info(
                    $"FastLoadBootstrap 安装完成（caller={normalizedCaller}, version={ModAssemblyInfo.Version}, "
                    + $"harmonyId={HarmonyId}, activeModules={s_Teardowns.Count}）。");
                return true;
            }
        }

        /// <summary>
        /// 卸载本程序集安装的补丁与事件订阅。
        /// 仅当由当前程序集完成安装时执行，防止 Phase 2 Builtin 副本误卸 Preloader 补丁。
        /// </summary>
        public static void Uninstall()
        {
            lock (ProcessLock)
            {
                if (!s_InstalledByThisAssembly)
                {
                    Mod.Logger.Info("跳过 FastLoadBootstrap.Uninstall：当前程序集副本未持有安装所有权。");
                    return;
                }

                // 逆序执行各模块清理回调（先输出最终报告并退订事件，再卸载 Harmony 补丁）
                for (int i = s_Teardowns.Count - 1; i >= 0; i--)
                {
                    (string name, Action teardown) = s_Teardowns[i];
                    if (teardown == null)
                    {
                        continue;
                    }

                    try
                    {
                        teardown();
                    }
                    catch (Exception ex)
                    {
                        Mod.Logger.Warn($"模块 '{name}' 卸载清理异常: {ex.Message}");
                    }
                }
                s_Teardowns.Clear();

                if (s_Harmony != null)
                {
                    try
                    {
                        // 红线 8：必须传自身 HarmonyId，严禁无参调用 UnpatchAll()
                        s_Harmony.UnpatchAll(HarmonyId);
                    }
                    catch (Exception ex)
                    {
                        Mod.Logger.Warn($"Harmony.UnpatchAll({HarmonyId}) 异常: {ex.Message}");
                    }
                    s_Harmony = null;
                }

                s_InstalledByThisAssembly = false;
                AppDomain.CurrentDomain.SetData(InstalledAppDomainKey, null);
                Mod.Logger.Info($"FastLoadBootstrap 已完成卸载并清理进程级标记（harmonyId={HarmonyId}）。");
            }
        }

        #endregion

        #region Helpers

        private static void RegisterModule(
            string moduleName,
            bool enabled,
            Func<Harmony, FastLoadConfig, Action> installAction)
        {
            if (!enabled)
            {
                Mod.Logger.Info($"模块 [{moduleName}] 配置为关闭，跳过注册。");
                return;
            }

            try
            {
                Action teardown = installAction(s_Harmony, s_Config);
                s_Teardowns.Add((moduleName, teardown));
                Mod.Logger.Info($"模块 [{moduleName}] 注册完成。");
            }
            catch (Exception ex)
            {
                Mod.Logger.Warn($"模块 [{moduleName}] 注册失败并已自动停用（其余模块不受影响）: {ex}");
            }
        }

        /// <summary>
        /// 计算并输出 Phase 1 待转译／接管目标的基线 IL 指纹及 M1 白名单状态机唯一性核验结果。
        /// </summary>
        private static void LogPhase1TargetDiagnostics()
        {
            const BindingFlags AllInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            const BindingFlags AllStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

            try
            {
                LogMethodFingerprint(
                    "M4:LoadingScreen.Execute.MoveNext",
                    IlFingerprint.ResolveAsyncMoveNext(typeof(LoadingScreen).GetMethod(
                        "Execute",
                        AllInstance,
                        null,
                        new[] { typeof(GameManager), typeof(CancellationToken) },
                        null)));

                LogMethodFingerprint(
                    "M2b:ParadoxModsDataSource.OnActivePlaysetChanged.MoveNext",
                    IlFingerprint.ResolveAsyncMoveNext(typeof(ParadoxModsDataSource).GetMethod(
                        "OnActivePlaysetChanged",
                        AllInstance,
                        null,
                        Type.EmptyTypes,
                        null)));

                LogMethodFingerprint(
                    "M2b:ParadoxModsDataSource.OnModStatusChanged.MoveNext",
                    IlFingerprint.ResolveAsyncMoveNext(typeof(ParadoxModsDataSource).GetMethod(
                        "OnModStatusChanged",
                        AllInstance,
                        null,
                        new[] { typeof(PdxMod), typeof(bool) },
                        null)));

                LogMethodFingerprint(
                    "M2c:LocalizationManager.AddSourceInternal",
                    typeof(LocalizationManager).GetMethod(
                        "AddSourceInternal",
                        AllInstance,
                        null,
                        new[] { typeof(string), typeof(Colossal.IDictionarySource) },
                        null));

                LogMethodFingerprint(
                    "M2:DataSourceCommon.SortEntries",
                    typeof(DataSourceCommon).GetMethod(
                        "SortEntries",
                        AllStatic,
                        null,
                        new[] { typeof(IAssetFactory), typeof(ZipFile) },
                        null));

                // M1 白名单状态机类型唯一性核验（递归扫描 GameManager 嵌套类型）
                MethodInfo loadPrefabs = typeof(GameManager).GetMethod("LoadPrefabs", AllInstance, null, new[] { typeof(IAssetDatabase) }, null);
                Type loadPrefabsSm = IlFingerprint.ResolveAsyncStateMachineType(loadPrefabs);
                Type activateSm = IlFingerprint.FindUniqueNestedAsyncStateMachine(
                    typeof(GameManager),
                    "OnEntryIsInActivePlaysetChanged",
                    out int activateMatches);

                Mod.Logger.Info(
                    $"[Diagnostics] M1 白名单状态机解析: LoadPrefabs={IlFingerprint.FormatType(loadPrefabsSm)}, "
                    + $"OnEntryIsInActivePlaysetChanged={IlFingerprint.FormatType(activateSm)} (matches={activateMatches})");
            }
            catch (Exception ex)
            {
                Mod.Logger.Warn($"[Diagnostics] 基线 IL 指纹诊断异常: {ex.Message}");
            }
        }

        private static void LogMethodFingerprint(string label, MethodBase method)
        {
            if (method == null)
            {
                Mod.Logger.Warn($"[IlFingerprint] 未找到目标方法: {label}");
                return;
            }

            try
            {
                string sha = IlFingerprint.ComputeSha256(method);
                Mod.Logger.Info($"[IlFingerprint] {label} ({IlFingerprint.FormatMethod(method)}) => {sha}");
            }
            catch (Exception ex)
            {
                Mod.Logger.Warn($"[IlFingerprint] 计算失败 {label}: {ex.Message}");
            }
        }

        #endregion
    }
}
