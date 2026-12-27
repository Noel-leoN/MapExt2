using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Threading;
using Colossal.Core;
using Colossal.IO.AssetDatabase;
using Colossal.Localization;
using Game.SceneFlow;
using HarmonyLib;
using ICSharpCode.SharpZipLib.Zip;
using SimpleFastLoad.Instrumentation;
using SimpleFastLoad.Patches;
using PdxMod = Colossal.PSI.Common.Mod;

namespace SimpleFastLoad.Core
{
    /// <summary>
    /// SimpleFastLoad 进程级幂等引导入口。
    /// 全部补丁收敛到 <see cref="Install(string)"/>，以进程级 <see cref="AppDomain"/> 标记防重复安装，
    /// 并以程序集私有标记保护 <see cref="Uninstall"/>：提前挂载过的进程里，游戏稍后按普通 Mod 调用时会跳过。
    /// </summary>
    public static class FastLoadBootstrap
    {
        #region Constants

        public const string HarmonyId = "SimpleFastLoad.Patch";

        /// <summary>
        /// 调用方标识：游戏按普通 Mod 加载。
        /// </summary>
        public const string BuiltinCaller = "Builtin:IMod";

        /// <summary>
        /// 调用方标识：经 Doorstop 提前挂载（<see cref="EarlyMountGate"/>）。
        /// </summary>
        public const string EarlyMountCaller = "MET:Doorstop";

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

        /// <summary>
        /// 本次安装的调用方标识。各模块的安装委托执行前就已设好。
        /// </summary>
        public static string InstallCaller { get; private set; } = string.Empty;

        #endregion

        #region Lifecycle

        /// <summary>
        /// 进程级幂等安装入口。
        /// </summary>
        /// <param name="caller">调用方标识：<see cref="BuiltinCaller"/> 或 <see cref="EarlyMountCaller"/>。</param>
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

                InstallCaller = normalizedCaller;
                s_Config = FastLoadConfig.LoadOrCreate(Mod.Logger);
                s_Teardowns.Clear();

                // 仅在启用探针时记录 15 项全量基线 IL 指纹与状态机诊断；生产态由各模块 Install() 自行核验所需指纹，避免重复反汇编开销
                if (s_Config.EnableProbe)
                {
                    LogPhase1TargetDiagnostics();
                }

                s_Harmony = new Harmony(HarmonyId);

                // 逐模块显式注册（禁止 PatchAll）；单模块失败仅停用自身并记 WARN
                RegisterModule(
                    "M0:LoadTimingProbe",
                    s_Config.EnableProbe,
                    (h, cfg) => LoadTimingProbe.Install(h, cfg));

                // Phase 1 模块按 D7 顺序（M3→M1→M4→M2c→M2→M2b→Cache）逐个接入
                RegisterModule(
                    ExistsIndexPatch.ModuleName,
                    s_Config.EnableM3ExistsIndex,
                    (h, cfg) => ExistsIndexPatch.Install(h, cfg));

                RegisterModule(
                    FrameBudgetPatch.ModuleName,
                    s_Config.EnableM1FrameBudget,
                    (h, cfg) => FrameBudgetPatch.Install(h, cfg));

                RegisterModule(
                    LoadingScreenPatch.ModuleName,
                    s_Config.EnableM4LoadingScreen,
                    (h, cfg) => LoadingScreenPatch.Install(h, cfg));

                RegisterModule(
                    LocalizationBatchPatch.ModuleName,
                    s_Config.EnableM2cLocalizationBatch,
                    (h, cfg) => LocalizationBatchPatch.Install(h, cfg));

                // M2 的预解析回放与 IsPersistent 短路同属一个模块，任一开启即注册
                RegisterModule(
                    CokPreparsePatch.ModuleName,
                    s_Config.EnableM2CokPreparse || s_Config.EnableM2IsPersistentShortCircuit,
                    (h, cfg) => CokPreparsePatch.Install(h, cfg));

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
        /// 仅当由当前程序集完成安装时执行，免得游戏另外载入的一份误卸提前挂载的补丁。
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

        // === 模块注册与失败回滚 ===

        /// <summary>
        /// 注册单个模块：安装委托挂载补丁并返回卸载清理回调。
        /// <para>
        /// 约定：Phase 1 模块任一补丁挂载失败即抛出异常（不得吞掉后继续），抛出前自行撤销事件订阅等非 Harmony 副作用；
        /// 本方法在安装前拍下本 <see cref="HarmonyId"/> 已挂补丁的快照，失败时只撤下该模块新挂的补丁，再停用该模块。
        /// 预期内的停用（IL 指纹不符、目标缺失）抛 <see cref="ModuleGuardException"/>，只记一行 WARN、不打印调用栈（红线 7）。
        /// M0 探针按钩子逐个容错（单钩子失败只计数、不抛出），是此约定的例外。
        /// </para>
        /// </summary>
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

            Dictionary<(IntPtr Original, IntPtr Patch), (MethodBase Original, MethodInfo Patch)> before;
            long snapshotStart = Stopwatch.GetTimestamp();
            try
            {
                before = SnapshotOwnPatches();
            }
            catch (Exception ex)
            {
                // 无快照就无法在失败时回滚，宁可不装
                Mod.Logger.Warn($"模块 [{moduleName}] 注册失败并已自动停用（安装前读取补丁快照异常，未挂任何补丁；其余模块不受影响）: {ex}");
                return;
            }

            // 快照要遍历进程内全部已打补丁的方法（含其他 Mod），记下耗时以评估启动开销
            double snapshotMs = (Stopwatch.GetTimestamp() - snapshotStart) * 1000.0 / Stopwatch.Frequency;

            try
            {
                Action teardown = installAction(s_Harmony, s_Config);
                s_Teardowns.Add((moduleName, teardown));
                Mod.Logger.Info($"模块 [{moduleName}] 注册完成（安装前补丁快照 {snapshotMs.ToString("F1", CultureInfo.InvariantCulture)} ms）。");
            }
            catch (Exception ex)
            {
                string rollback = RollbackNewPatches(before);
                if (ex is ModuleGuardException)
                {
                    Mod.Logger.Warn($"模块 [{moduleName}] 已停用：{ex.Message}（{rollback}；其余模块不受影响）");
                }
                else
                {
                    Mod.Logger.Warn($"模块 [{moduleName}] 注册失败并已自动停用（{rollback}；其余模块不受影响）: {ex}");
                }
            }
        }

        /// <summary>
        /// 拍下本 <see cref="HarmonyId"/> 当前已挂的全部（原方法，补丁方法）对。
        /// 以运行时方法句柄作键：Harmony 每次读取补丁信息都会重新反序列化并按令牌还原补丁方法，不依赖反射对象是否为同一实例。
        /// </summary>
        private static Dictionary<(IntPtr Original, IntPtr Patch), (MethodBase Original, MethodInfo Patch)> SnapshotOwnPatches()
        {
            Dictionary<(IntPtr Original, IntPtr Patch), (MethodBase Original, MethodInfo Patch)> result
                = new Dictionary<(IntPtr Original, IntPtr Patch), (MethodBase Original, MethodInfo Patch)>();
            if (s_Harmony == null)
            {
                return result;
            }

            // 直接遍历 GetAllPatchedMethods() 并只调一次 GetPatchInfo：
            // Harmony 2.2.2 的 instance.GetPatchedMethods() 内部同样遍历全表并调 GetPatchInfo，再调一次会造成双倍反序列化开销
            foreach (MethodBase original in Harmony.GetAllPatchedMethods())
            {
                // 写全名：SimpleFastLoad.Patches 命名空间会遮蔽 HarmonyLib.Patches 类型
                HarmonyLib.Patches info = Harmony.GetPatchInfo(original);
                if (info == null || info.Owners == null || !info.Owners.Contains(HarmonyId))
                {
                    continue;
                }

                AddOwnPatches(result, original, info.Prefixes);
                AddOwnPatches(result, original, info.Postfixes);
                AddOwnPatches(result, original, info.Transpilers);
                AddOwnPatches(result, original, info.Finalizers);
            }

            return result;
        }

        private static void AddOwnPatches(
            Dictionary<(IntPtr Original, IntPtr Patch), (MethodBase Original, MethodInfo Patch)> result,
            MethodBase original,
            IEnumerable<Patch> patches)
        {
            if (patches == null)
            {
                return;
            }

            foreach (Patch patch in patches)
            {
                if (patch == null || !string.Equals(patch.owner, HarmonyId, StringComparison.Ordinal))
                {
                    continue;
                }

                MethodInfo patchMethod = patch.PatchMethod;
                if (patchMethod == null)
                {
                    continue;
                }

                result[(original.MethodHandle.Value, patchMethod.MethodHandle.Value)] = (original, patchMethod);
            }
        }

        /// <summary>
        /// 撤下快照之后本 <see cref="HarmonyId"/> 新挂的补丁（即失败模块已挂上的部分），返回供失败日志使用的结果说明。
        /// </summary>
        private static string RollbackNewPatches(
            Dictionary<(IntPtr Original, IntPtr Patch), (MethodBase Original, MethodInfo Patch)> before)
        {
            Dictionary<(IntPtr Original, IntPtr Patch), (MethodBase Original, MethodInfo Patch)> after;
            try
            {
                after = SnapshotOwnPatches();
            }
            catch (Exception ex)
            {
                return $"回滚时读取补丁快照异常，已挂补丁未能撤下: {ex.Message}";
            }

            int removed = 0;
            int failed = 0;
            foreach (KeyValuePair<(IntPtr Original, IntPtr Patch), (MethodBase Original, MethodInfo Patch)> kv in after)
            {
                if (before.ContainsKey(kv.Key))
                {
                    continue;
                }

                try
                {
                    s_Harmony.Unpatch(kv.Value.Original, kv.Value.Patch);
                    removed++;
                }
                catch (Exception ex)
                {
                    failed++;
                    Mod.Logger.Warn(
                        $"撤下补丁失败: {IlFingerprint.FormatMethod(kv.Value.Original)} <- "
                        + $"{IlFingerprint.FormatMethod(kv.Value.Patch)}: {ex.Message}");
                }
            }

            return failed == 0
                ? $"已撤下该模块挂上的 {removed} 个补丁"
                : $"已撤下该模块挂上的 {removed} 个补丁，另有 {failed} 个撤下失败";
        }

        // === 基线 IL 指纹诊断 ===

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

                // 排序键在编译器生成的 lambda 与本地函数 GetOrderForType 里，外壳方法的指纹覆盖不到
                List<MethodInfo> sortEntriesGenerated = IlFingerprint.FindCompilerGeneratedMethods(typeof(DataSourceCommon), "<SortEntries>");
                if (sortEntriesGenerated.Count == 0)
                {
                    Mod.Logger.Warn("[IlFingerprint] 未找到目标方法: M2:DataSourceCommon.SortEntries 的编译器生成方法（lambda／本地函数）");
                }
                else
                {
                    Mod.Logger.Info($"[IlFingerprint] M2:DataSourceCommon.SortEntries 编译器生成方法 {sortEntriesGenerated.Count} 个");
                    for (int i = 0; i < sortEntriesGenerated.Count; i++)
                    {
                        LogMethodFingerprint("M2:DataSourceCommon.SortEntries+" + sortEntriesGenerated[i].Name, sortEntriesGenerated[i]);
                    }
                }

                LogMethodFingerprint(
                    "M2:FileSystemDataSource.PopulateFromPackage",
                    typeof(FileSystemDataSource).GetMethod(
                        "PopulateFromPackage",
                        AllInstance,
                        null,
                        new[] { typeof(bool), typeof(bool), typeof(Colossal.Hash128), typeof(long), typeof(List<(Type, Identifier)>), typeof(int) },
                        null));

                LogMethodFingerprint(
                    "M2:FileSystemDataSource.IsPersistent",
                    typeof(FileSystemDataSource).GetMethod(
                        "IsPersistent",
                        AllInstance,
                        null,
                        new[] { typeof(Colossal.Hash128) },
                        null));

                LogMethodFingerprint(
                    "M3:FileSystemDataSource.Exists",
                    typeof(FileSystemDataSource).GetMethod(
                        "Exists",
                        AllInstance,
                        null,
                        new[] { typeof(AssetDataPath), typeof(Type), typeof(Colossal.Hash128).MakeByRefType() },
                        null));

                LogMethodFingerprint(
                    "M1:MainThreadDispatcher.WaitXFrames",
                    typeof(MainThreadDispatcher).GetMethod(
                        "WaitXFrames",
                        AllStatic,
                        null,
                        new[] { typeof(int) },
                        null));

                LogMethodFingerprint(
                    "M2c:LocaleAsset.PostCreate",
                    typeof(LocaleAsset).GetMethod(
                        "PostCreate",
                        AllInstance,
                        null,
                        Type.EmptyTypes,
                        null));

                LogMethodFingerprint(
                    "M2c:LocalizationManager.RemoveSource",
                    typeof(LocalizationManager).GetMethod(
                        "RemoveSource",
                        AllInstance,
                        null,
                        new[] { typeof(string), typeof(Colossal.IDictionarySource) },
                        null));

                // M1 白名单状态机类型唯一性核验（与 M1、M0 探针共用同一解析，递归扫描 GameManager 嵌套类型）
                FrameBudgetPatch.ResolveWhitelistTypes(out Type loadPrefabsSm, out Type activateSm, out int activateMatches);

                Mod.Logger.Info(
                    $"[Diagnostics] M1 白名单状态机解析: LoadPrefabs={IlFingerprint.FormatType(loadPrefabsSm)}, "
                    + $"OnEntryIsInActivePlaysetChanged={IlFingerprint.FormatType(activateSm)} (matches={activateMatches})");

                // M1 两个调用方的 MoveNext 指纹只记录、供升级时核对；M1 的守卫是其中 WaitXFrames 的位置数（见 FrameBudgetPatch）
                LogMethodFingerprint(
                    "M1:GameManager.LoadPrefabs.MoveNext",
                    loadPrefabsSm?.GetMethod("MoveNext", AllInstance, null, Type.EmptyTypes, null));
                LogMethodFingerprint(
                    "M1:GameManager.OnEntryIsInActivePlaysetChanged.MoveNext",
                    activateSm?.GetMethod("MoveNext", AllInstance, null, Type.EmptyTypes, null));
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
