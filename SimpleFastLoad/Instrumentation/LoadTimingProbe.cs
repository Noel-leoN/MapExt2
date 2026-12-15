using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Colossal;
using Colossal.Core;
using Colossal.IO.AssetDatabase;
using Colossal.Localization;
using Colossal.Reflection;
using Game;
using Game.Modding;
using Game.Prefabs;
using Game.SceneFlow;
using HarmonyLib;
using ICSharpCode.SharpZipLib.Zip;
using SimpleFastLoad.Core;
using Unity.Entities;
using UnityEngine;
using PdxMod = Colossal.PSI.Common.Mod;

namespace SimpleFastLoad.Instrumentation
{
    /// <summary>
    /// M0 分段测量探针与影子校验器（Phase 0 严禁改变任何游戏行为）。
    /// <para>
    /// 全部计时基于 <see cref="Stopwatch"/>，禁止在非主线程访问任何 Unity 主线程限定 API；
    /// 影子校验受独立开关 <see cref="FastLoadConfig.ShadowValidation"/> 门控，避免污染常规基线轮。
    /// </para>
    /// </summary>
    public static class LoadTimingProbe
    {
        #region Constants

        private const BindingFlags InstanceNonPublic = BindingFlags.Instance | BindingFlags.NonPublic;
        private const BindingFlags InstancePublic = BindingFlags.Instance | BindingFlags.Public;
        private const BindingFlags StaticNonPublic = BindingFlags.Static | BindingFlags.NonPublic;
        private const BindingFlags StaticPublic = BindingFlags.Static | BindingFlags.Public;
        private const int MaxFrameSamples = 4096;
        private const int MaxLoadingTransitions = 16;
        private const double IdleFrameOutlierMs = 100.0;

        private static readonly double TicksToMs = 1000.0 / Stopwatch.Frequency;
        private static readonly Assembly SelfAssembly = typeof(LoadTimingProbe).Assembly;
        private static readonly FileSystemDataSource.PathEscapePolicy PathEscapePolicy = new FileSystemDataSource.PathEscapePolicy();

        #endregion

        #region Fields

        // --- 运行期状态与配置 ---
        private static FastLoadConfig s_Config;
        private static volatile bool s_Active;
        private static bool s_ShadowValidation;
        private static long s_InstallTimestamp;
        private static string s_BootPath = "Unknown";
        private static string s_ColdWarmAnnotation = "Unknown";
        private static string s_PopulateThreadInfo = "N/A";
        private static string s_PackageThreadInfo = "N/A";
        private static int s_PackageThreadLogged;
        private static int s_WaitXFramesSampleLogged;
        private static int s_SelfTestExecuted;
        private static string s_SelfTestSummary = "NotRun";
        private static long s_SelfTestFailures;
        private static int s_ReportSequence;

        // --- 目标反射缓存 ---
        private static FieldInfo s_FsGuidMapField;
        private static FieldInfo s_EntryInfoSizeField;
        private static FieldInfo s_PdxActiveModsField;
        private static FieldInfo s_LmFallbackDictField;
        private static FieldInfo s_LmLocaleInfosField;
        private static FieldInfo s_LocaleInfoSourcesField;
        private static FieldInfo s_PrefabSystemPrefabsField;
        private static FieldInfo s_PrefabSystemIndicesField;
        private static MethodInfo s_PdxUpdateEntryMethod;
        private static MethodInfo s_WaitXFramesMethod;
        private static Type s_LoadPrefabsStateMachineType;
        private static Type s_ActivatePlaysetStateMachineType;

        // --- ParadoxModsDataSource 事件订阅管理（ConditionalWeakTable 防重复 + 卸载期退订） ---
        private static readonly object s_SubscriptionLock = new object();
        private static readonly ConditionalWeakTable<ParadoxModsDataSource, Action> s_AfterPlaysetHandlers
            = new ConditionalWeakTable<ParadoxModsDataSource, Action>();
        private static readonly List<WeakReference<ParadoxModsDataSource>> s_SubscribedDataSources
            = new List<WeakReference<ParadoxModsDataSource>>();

        // --- 补丁命中计数（确认目标未被内联且实际生效） ---
        private static readonly ConcurrentDictionary<string, long> s_HookHits = new ConcurrentDictionary<string, long>(StringComparer.Ordinal);

        // --- 分段耗时与次数统计 ---
        private static readonly TimingBucket s_PopulateStat = new TimingBucket();
        private static readonly TimingBucket s_PopulateDirPdxStat = new TimingBucket();
        private static readonly TimingBucket s_PopulateDirOtherStat = new TimingBucket();
        private static readonly TimingBucket s_PopulatePkgTotalStat = new TimingBucket();
        private static readonly TimingBucket s_PopulatePkgChildAddEntryStat = new TimingBucket();
        private static readonly TimingBucket s_PopulatePkgPureIoZipStat = new TimingBucket();
        private static readonly TimingBucket s_AddEntry13Stat = new TimingBucket();
        private static readonly TimingBucket s_PdxUpdateEntryStat = new TimingBucket();
        private static readonly TimingBucket s_DeleteEntry3PdxStat = new TimingBucket();
        private static readonly TimingBucket s_DeleteEntry3OtherStat = new TimingBucket();

        // 本地化链路统计
        private static readonly TimingBucket s_LocUpdateSourceStat = new TimingBucket();
        private static readonly TimingBucket s_LocAddSourceTotalStat = new TimingBucket();
        private static readonly TimingBucket s_LocAddSourceActiveStat = new TimingBucket();
        private static readonly TimingBucket s_LocAddSourceFallbackStat = new TimingBucket();
        private static readonly TimingBucket s_LocAddSourceOtherStat = new TimingBucket();
        private static readonly TimingBucket s_LocMergeFromStat = new TimingBucket();
        private static readonly TimingBucket s_LocNotifyActiveChangedStat = new TimingBucket();
        private static readonly TimingBucket s_LocRemoveSourceStat = new TimingBucket();
        private static readonly TimingBucket s_LocaleReadHeaderStat = new TimingBucket();
        private static readonly TimingBucket s_LocalePostCreateStat = new TimingBucket();

        // 现有资产 UpdateEntry 分支 PostCreate / ReadHeader 计数（用于反射自检与断言）
        private static long s_ExistingLocaleUpdateEntryHits;
        private static long s_ExistingLocalePostCreateHits;
        private static long s_ExistingLocaleReadHeaderHits;
        private static long s_ExistingLocalePostCreateSkipped;

        // IsPersistent 统计（按调用方及包作用域拆分）
        private static readonly TimingBucket s_IsPersistentPdxTotalStat = new TimingBucket();
        private static readonly TimingBucket s_IsPersistentPdxInPkgStat = new TimingBucket();
        private static readonly TimingBucket s_IsPersistentPdxAddOrUpdateUriStat = new TimingBucket();
        private static readonly TimingBucket s_IsPersistentPdxLocaleTransientStat = new TimingBucket();
        private static readonly TimingBucket s_IsPersistentPdxOtherStat = new TimingBucket();
        private static readonly TimingBucket s_IsPersistentOtherDsStat = new TimingBucket();

        // 预制体与 Mod 注册统计
        private static readonly TimingBucket s_PrefabLoad1pStat = new TimingBucket();
        private static readonly TimingBucket s_PrefabLoad2pStat = new TimingBucket();
        private static readonly TimingBucket s_PrefabAddStat = new TimingBucket();
        private static readonly TimingBucket s_LoadPrefabsAsyncStat = new TimingBucket();
        private static readonly TimingBucket s_ExistsExecTotalStat = new TimingBucket();
        private static readonly TimingBucket s_ExistsOtherStat = new TimingBucket();
        private static readonly TimingBucket s_RegisterModsTotalStat = new TimingBucket();
        private static readonly object s_RegisterModsLock = new object();
        private static readonly List<RegisterModsCallRecord> s_RegisterModsCalls = new List<RegisterModsCallRecord>();

        // 按包汇总统计
        private static readonly ConcurrentQueue<PackageRecord> s_PackageRecords = new ConcurrentQueue<PackageRecord>();

        // WaitXFrames 与帧耗时统计
        private static readonly ConcurrentDictionary<string, WaitCallerStat> s_WaitCallerStats
            = new ConcurrentDictionary<string, WaitCallerStat>(StringComparer.Ordinal);
        private static long s_WaitNonMainThreadCount;
        private static readonly object s_FrameStatsLock = new object();
        private static long s_LastFrameTs;
        private static int s_LastFrameCount = -1;
        private static FramePhase s_LastFramePhase = FramePhase.None;
        private static volatile int s_LastWorkFrameCount = -1;
        private static int s_ObservedVSync = -1;
        private static int s_ObservedTargetFps = -1;
        private static int s_BootingVSync = -1;
        private static int s_BootingTargetFps = -1;
        private static int s_LoadingVSync = -1;
        private static int s_LoadingTargetFps = -1;
        private static readonly FrameDurationTracker s_BootingIdleFrames = new FrameDurationTracker();
        private static readonly FrameDurationTracker s_BootingBusyFrames = new FrameDurationTracker();
        private static readonly FrameDurationTracker s_LoadingFrames = new FrameDurationTracker();
        private static readonly FrameDurationTracker s_MenuIdleFrames = new FrameDurationTracker();
        private static readonly FrameDurationTracker s_MenuBusyFrames = new FrameDurationTracker();

        // 按次过渡（State.Loading）分别计帧，仅保留前 MaxLoadingTransitions 次明细（汇总行仍含全部过渡）
        private static GameMode s_LastGameMode = GameMode.Other;
        private static int s_LoadingTransitionCount;
        private static LoadingTransitionRecord s_CurrentLoadingTransition;
        private static readonly List<LoadingTransitionRecord> s_LoadingTransitions = new List<LoadingTransitionRecord>();

        // DoD 注册顺序条目跟踪（ParadoxModsDataSource：LinkedList + Dictionary 实现 O(1) 增删）
        private static readonly object s_RegOrderLock = new object();
        private static readonly LinkedList<Colossal.Hash128> s_PdxRegistrationOrder = new LinkedList<Colossal.Hash128>();
        private static readonly Dictionary<Colossal.Hash128, LinkedListNode<Colossal.Hash128>> s_PdxRegisteredNodes
            = new Dictionary<Colossal.Hash128, LinkedListNode<Colossal.Hash128>>();

        // --- 影子校验统计 ---
        // M3
        private static readonly ConditionalWeakTable<FileSystemDataSource, ExistsWriteState> s_ExistsWriteStates
            = new ConditionalWeakTable<FileSystemDataSource, ExistsWriteState>();
        private static long s_ShadowM3Checked;
        private static long s_ShadowM3InFlightSkips;
        private static long s_ShadowM3Mismatches;

        // M2c
        private static long s_ShadowM2cChecked;
        private static long s_ShadowM2cMismatches;

        // M2
        private static long s_ShadowM2MatchedPackages;
        private static long s_ShadowM2FallbackPackages;
        private static long s_ShadowM2MismatchCount;
        private static readonly ConcurrentDictionary<string, int> s_ShadowM2FallbackReasons
            = new ConcurrentDictionary<string, int>(StringComparer.Ordinal);

        // M2b
        private static readonly TimingBucket s_ShadowM2bFullScanStat = new TimingBucket();
        private static long s_ShadowM2bChecked;
        private static long s_ShadowM2bTaintedSkips;
        private static long s_ShadowM2bMismatches;

        // --- 线程局部状态（严禁 AsyncLocal 跨异步流串数据） ---
        [ThreadStatic]
        private static List<PackageScope> t_PackageStack;

        [ThreadStatic]
        private static int t_AddOrUpdateUriDepth;

        [ThreadStatic]
        private static int t_LocaleTransientDepth;

        [ThreadStatic]
        private static int t_RegisterModsDepth;

        [ThreadStatic]
        private static long t_RegisterModsExistsCount;

        [ThreadStatic]
        private static long t_RegisterModsExistsTicks;

        [ThreadStatic]
        private static LocaleAsset t_ExistingLocaleUpdateTarget;

        [ThreadStatic]
        private static int t_ExistingLocalePostCreateDepth;

        [ThreadStatic]
        private static int t_ExistingLocalePostCreateRan;

        [ThreadStatic]
        private static M2bShadowCollector t_M2bCollector;

        [ThreadStatic]
        private static int t_SuppressProbeMergeFrom;

        [ThreadStatic]
        private static LocalizationDictionary t_ShadowM2cFallbackDict;

        [ThreadStatic]
        private static LocalizationDictionary t_ShadowM2cActiveDict;

        [ThreadStatic]
        private static HashSet<string> t_ShadowM2cPredictedKeys;

        #endregion

        #region Lifecycle

        /// <summary>
        /// 安装 M0 测量探针与影子校验补丁，返回卸载清理委托。
        /// </summary>
        public static Action Install(Harmony harmony, FastLoadConfig config)
        {
            s_Config = config ?? FastLoadConfig.CreateDefault();
            s_ShadowValidation = s_Config.ShadowValidation;
            s_InstallTimestamp = Stopwatch.GetTimestamp();
            s_Active = true;

            try
            {
                ResetSessionState();
                CacheReflectionMembers();
                DetectInitialBootPathAndColdWarm();

                int patched = 0;
                int failed = 0;

                // 1. ParadoxModsDataSource.Populate()（async Task，由 Postfix 挂接 ContinueWith 计完整异步耗时）
                PatchTarget(
                    harmony,
                    "ParadoxModsDataSource.Populate",
                    typeof(ParadoxModsDataSource).GetMethod("Populate", InstancePublic, null, Type.EmptyTypes, null),
                    ref patched,
                    ref failed,
                    prefix: nameof(Populate_Prefix),
                    postfix: nameof(Populate_Postfix),
                    finalizer: nameof(Populate_Finalizer));

                // 2. FileSystemDataSource.PopulateFromPackage(6p)
                PatchTarget(
                    harmony,
                    "FileSystemDataSource.PopulateFromPackage",
                    typeof(FileSystemDataSource).GetMethod(
                        "PopulateFromPackage",
                        InstanceNonPublic,
                        null,
                        new[] { typeof(bool), typeof(bool), typeof(Colossal.Hash128), typeof(long), typeof(List<(Type, Identifier)>), typeof(int) },
                        null),
                    ref patched,
                    ref failed,
                    prefix: nameof(PopulateFromPackage_Prefix),
                    finalizer: nameof(PopulateFromPackage_Finalizer));

                // 3. FileSystemDataSource.AddEntry(13p 显式绑定，避开 3 参重载)
                PatchTarget(
                    harmony,
                    "FileSystemDataSource.AddEntry(13p)",
                    typeof(FileSystemDataSource).GetMethod(
                        "AddEntry",
                        InstanceNonPublic,
                        null,
                        new[]
                        {
                            typeof(DataSourceModification), typeof(bool), typeof(string), typeof(Type),
                            typeof(long), typeof(long), typeof(bool), typeof(Colossal.Hash128),
                            typeof(Colossal.Hash128), typeof(string), typeof(bool),
                            typeof(List<(Type, Identifier)>), typeof(int)
                        },
                        null),
                    ref patched,
                    ref failed,
                    prefix: nameof(AddEntry13_Prefix),
                    postfix: nameof(AddEntry13_Postfix),
                    finalizer: nameof(AddEntry13_Finalizer));

                // 4. FileSystemDataSource.PopulateFromDirectory(5p)
                PatchTarget(
                    harmony,
                    "FileSystemDataSource.PopulateFromDirectory",
                    typeof(FileSystemDataSource).GetMethod(
                        "PopulateFromDirectory",
                        InstanceNonPublic,
                        null,
                        new[] { typeof(string), typeof(bool), typeof(CancellationToken), typeof(List<(Type, Identifier)>), typeof(int) },
                        null),
                    ref patched,
                    ref failed,
                    prefix: nameof(PopulateFromDirectory_Prefix),
                    postfix: nameof(PopulateFromDirectory_Postfix),
                    finalizer: nameof(PopulateFromDirectory_Finalizer));

                // 5. FileSystemDataSource.Exists(3p)
                PatchTarget(
                    harmony,
                    "FileSystemDataSource.Exists",
                    typeof(FileSystemDataSource).GetMethod(
                        "Exists",
                        InstancePublic,
                        null,
                        new[] { typeof(AssetDataPath), typeof(Type), typeof(Colossal.Hash128).MakeByRefType() },
                        null),
                    ref patched,
                    ref failed,
                    prefix: nameof(Exists_Prefix),
                    postfix: nameof(Exists_Postfix),
                    finalizer: nameof(Exists_Finalizer));

                // 6. FileSystemDataSource.Delete(4p private)
                PatchTarget(
                    harmony,
                    "FileSystemDataSource.Delete(4p)",
                    typeof(FileSystemDataSource).GetMethod(
                        "Delete",
                        InstanceNonPublic,
                        null,
                        new[] { typeof(DataSourceModification), typeof(Colossal.Hash128), typeof(FileSystemDataSource.EntryInfo), typeof(bool) },
                        null),
                    ref patched,
                    ref failed,
                    prefix: nameof(Delete4_Prefix),
                    finalizer: nameof(Delete4_Finalizer));

                // 7. FileSystemDataSource.DeleteCache()
                PatchTarget(
                    harmony,
                    "FileSystemDataSource.DeleteCache",
                    typeof(FileSystemDataSource).GetMethod("DeleteCache", InstancePublic, null, Type.EmptyTypes, null),
                    ref patched,
                    ref failed,
                    prefix: nameof(DeleteCache_Prefix),
                    finalizer: nameof(DeleteCache_Finalizer));

                // 8. FileSystemDataSource.Dispose()
                PatchTarget(
                    harmony,
                    "FileSystemDataSource.Dispose",
                    typeof(FileSystemDataSource).GetMethod("Dispose", InstancePublic, null, Type.EmptyTypes, null),
                    ref patched,
                    ref failed,
                    prefix: nameof(DisposeDs_Prefix),
                    finalizer: nameof(DisposeDs_Finalizer));

                // 9. FileSystemDataSource.DeleteEntry(3p protected，M2c 移除作用域目标命中确认)
                PatchTarget(
                    harmony,
                    "FileSystemDataSource.DeleteEntry(3p)",
                    typeof(FileSystemDataSource).GetMethod(
                        "DeleteEntry",
                        InstanceNonPublic,
                        null,
                        new[] { typeof(DataSourceModification), typeof(Colossal.Hash128), typeof(bool) },
                        null),
                    ref patched,
                    ref failed,
                    prefix: nameof(DeleteEntry3_Prefix),
                    finalizer: nameof(DeleteEntry3_Finalizer));

                // 10. FileSystemDataSource.IsPersistent(Hash128)
                PatchTarget(
                    harmony,
                    "FileSystemDataSource.IsPersistent",
                    typeof(FileSystemDataSource).GetMethod("IsPersistent", InstancePublic, null, new[] { typeof(Colossal.Hash128) }, null),
                    ref patched,
                    ref failed,
                    prefix: nameof(IsPersistent_Prefix),
                    finalizer: nameof(IsPersistent_Finalizer));

                // 11. AssetDatabase<ParadoxMods>.UpdateEntry(3p)
                PatchTarget(
                    harmony,
                    "AssetDatabase<ParadoxMods>.UpdateEntry",
                    s_PdxUpdateEntryMethod,
                    ref patched,
                    ref failed,
                    prefix: nameof(PdxUpdateEntry_Prefix),
                    finalizer: nameof(PdxUpdateEntry_Finalizer));

                // 12. AssetDatabase<ParadoxMods>.AddOrUpdateUri(2p，IsPersistent 调用方拆分)
                PatchTarget(
                    harmony,
                    "AssetDatabase<ParadoxMods>.AddOrUpdateUri",
                    typeof(AssetDatabase<ParadoxMods>).GetMethod(
                        "AddOrUpdateUri",
                        InstanceNonPublic,
                        null,
                        new[] { typeof(Identifier), typeof(IAssetData) },
                        null),
                    ref patched,
                    ref failed,
                    prefix: nameof(PdxAddOrUpdateUri_Prefix),
                    finalizer: nameof(PdxAddOrUpdateUri_Finalizer));

                // 13. LocaleAsset.get_transient()（IL=41B，IsPersistent 调用方拆分）
                PatchTarget(
                    harmony,
                    "LocaleAsset.get_transient",
                    typeof(LocaleAsset).GetProperty("transient", InstancePublic)?.GetGetMethod(nonPublic: false),
                    ref patched,
                    ref failed,
                    prefix: nameof(LocaleTransient_Prefix),
                    finalizer: nameof(LocaleTransient_Finalizer));

                // 14. LocaleAsset.ReadHeader()
                PatchTarget(
                    harmony,
                    "LocaleAsset.ReadHeader",
                    typeof(LocaleAsset).GetMethod("ReadHeader", InstanceNonPublic, null, Type.EmptyTypes, null),
                    ref patched,
                    ref failed,
                    prefix: nameof(LocaleReadHeader_Prefix),
                    finalizer: nameof(LocaleReadHeader_Finalizer));

                // 15. LocaleAsset.PostCreate()（含 Postfix __runOriginal 精确判定是否被 Prefix 跳过）
                PatchTarget(
                    harmony,
                    "LocaleAsset.PostCreate",
                    typeof(LocaleAsset).GetMethod("PostCreate", InstancePublic, null, Type.EmptyTypes, null),
                    ref patched,
                    ref failed,
                    prefix: nameof(LocalePostCreate_Prefix),
                    postfix: nameof(LocalePostCreate_Postfix),
                    finalizer: nameof(LocalePostCreate_Finalizer));

                // 16. LocalizationManager.UpdateSource(AssetChangedEventArgs)
                PatchTarget(
                    harmony,
                    "LocalizationManager.UpdateSource",
                    typeof(LocalizationManager).GetMethod("UpdateSource", InstanceNonPublic, null, new[] { typeof(AssetChangedEventArgs) }, null),
                    ref patched,
                    ref failed,
                    prefix: nameof(LocUpdateSource_Prefix),
                    finalizer: nameof(LocUpdateSource_Finalizer));

                // 17. LocalizationManager.AddSourceInternal(string, IDictionarySource)
                PatchTarget(
                    harmony,
                    "LocalizationManager.AddSourceInternal",
                    typeof(LocalizationManager).GetMethod("AddSourceInternal", InstanceNonPublic, null, new[] { typeof(string), typeof(IDictionarySource) }, null),
                    ref patched,
                    ref failed,
                    prefix: nameof(LocAddSourceInternal_Prefix),
                    postfix: nameof(LocAddSourceInternal_Postfix),
                    finalizer: nameof(LocAddSourceInternal_Finalizer));

                // 18. LocalizationDictionary.MergeFrom(LocalizationDictionary, bool)
                PatchTarget(
                    harmony,
                    "LocalizationDictionary.MergeFrom",
                    typeof(LocalizationDictionary).GetMethod("MergeFrom", InstancePublic, null, new[] { typeof(LocalizationDictionary), typeof(bool) }, null),
                    ref patched,
                    ref failed,
                    prefix: nameof(LocMergeFrom_Prefix),
                    finalizer: nameof(LocMergeFrom_Finalizer));

                // 18b. 仅 ShadowValidation 开启时挂接 LocalizationDictionary.Add，零二次 ReadEntries 捕获回退新增键
                if (s_ShadowValidation)
                {
                    PatchTarget(
                        harmony,
                        "LocalizationDictionary.Add(Shadow)",
                        typeof(LocalizationDictionary).GetMethod("Add", InstancePublic, null, new[] { typeof(string), typeof(string), typeof(bool) }, null),
                        ref patched,
                        ref failed,
                        postfix: nameof(LocDictAdd_Postfix));
                }

                // 19. LocalizationManager.NotifyActiveDictionaryChanged()
                PatchTarget(
                    harmony,
                    "LocalizationManager.NotifyActiveDictionaryChanged",
                    typeof(LocalizationManager).GetMethod("NotifyActiveDictionaryChanged", InstanceNonPublic, null, Type.EmptyTypes, null),
                    ref patched,
                    ref failed,
                    prefix: nameof(LocNotifyActiveChanged_Prefix),
                    finalizer: nameof(LocNotifyActiveChanged_Finalizer));

                // 20. LocalizationManager.RemoveSource(string, IDictionarySource)
                PatchTarget(
                    harmony,
                    "LocalizationManager.RemoveSource",
                    typeof(LocalizationManager).GetMethod("RemoveSource", InstancePublic, null, new[] { typeof(string), typeof(IDictionarySource) }, null),
                    ref patched,
                    ref failed,
                    prefix: nameof(LocRemoveSource_Prefix),
                    finalizer: nameof(LocRemoveSource_Finalizer));

                // 21. PrefabAsset.Load(params IAssetDatabase[])（排除 18B 非虚泛型重载 Load<T>）
                MethodInfo prefabLoad1p = FindNonGenericPrefabLoad1p();
                PatchTarget(
                    harmony,
                    "PrefabAsset.Load(1p)",
                    prefabLoad1p,
                    ref patched,
                    ref failed,
                    prefix: nameof(PrefabLoad1p_Prefix),
                    finalizer: nameof(PrefabLoad1p_Finalizer));

                // 22. PrefabAsset.Load(HashSet<PrefabAsset>, IAssetDatabase[])（私有 2 参反序列化核心）
                PatchTarget(
                    harmony,
                    "PrefabAsset.Load(2p)",
                    typeof(PrefabAsset).GetMethod(
                        "Load",
                        InstanceNonPublic,
                        null,
                        new[] { typeof(HashSet<PrefabAsset>), typeof(IAssetDatabase[]) },
                        null),
                    ref patched,
                    ref failed,
                    prefix: nameof(PrefabLoad2p_Prefix),
                    finalizer: nameof(PrefabLoad2p_Finalizer));

                // 23. PrefabSystem.AddPrefab(4p)
                PatchTarget(
                    harmony,
                    "PrefabSystem.AddPrefab",
                    typeof(PrefabSystem).GetMethod(
                        "AddPrefab",
                        InstancePublic,
                        null,
                        new[] { typeof(PrefabBase), typeof(string), typeof(PrefabBase), typeof(ComponentBase) },
                        null),
                    ref patched,
                    ref failed,
                    prefix: nameof(PrefabAdd_Prefix),
                    finalizer: nameof(PrefabAdd_Finalizer));

                // 24. MainThreadDispatcher.WaitXFrames(int)
                PatchTarget(
                    harmony,
                    "MainThreadDispatcher.WaitXFrames",
                    s_WaitXFramesMethod,
                    ref patched,
                    ref failed,
                    prefix: nameof(WaitXFrames_Prefix),
                    postfix: nameof(WaitXFrames_Postfix));

                // 25. MainThreadDispatcher.UpdateWaitFrameCount()
                PatchTarget(
                    harmony,
                    "MainThreadDispatcher.UpdateWaitFrameCount",
                    typeof(MainThreadDispatcher).GetMethod("UpdateWaitFrameCount", StaticNonPublic, null, Type.EmptyTypes, null),
                    ref patched,
                    ref failed,
                    prefix: nameof(UpdateWaitFrameCount_Prefix));

                // 26. ModManager.RegisterMods()
                PatchTarget(
                    harmony,
                    "ModManager.RegisterMods",
                    typeof(ModManager).GetMethod("RegisterMods", InstanceNonPublic, null, Type.EmptyTypes, null),
                    ref patched,
                    ref failed,
                    prefix: nameof(RegisterMods_Prefix),
                    finalizer: nameof(RegisterMods_Finalizer));

                // 27. GameManager.LoadPrefabs(IAssetDatabase)
                PatchTarget(
                    harmony,
                    "GameManager.LoadPrefabs",
                    typeof(GameManager).GetMethod("LoadPrefabs", InstancePublic, null, new[] { typeof(IAssetDatabase) }, null),
                    ref patched,
                    ref failed,
                    prefix: nameof(LoadPrefabs_Prefix),
                    postfix: nameof(LoadPrefabs_Postfix));

                Mod.Logger.Info(
                    $"[M0] 探针安装完成：hooks={patched}（failed={failed}）, shadowValidation={s_ShadowValidation}, "
                    + $"initialPath={s_BootPath}, boot={s_ColdWarmAnnotation}");

                return Uninstall;
            }
            catch
            {
                s_Active = false;
                UnsubscribeAllPlaysetEvents();
                throw;
            }
        }

        /// <summary>
        /// 卸载清理：输出最终累计报告并退订所有 <see cref="ParadoxModsDataSource.onAfterActivePlaysetOrModStatusChanged"/> 事件。
        /// </summary>
        public static void Uninstall()
        {
            if (!s_Active)
            {
                return;
            }

            try
            {
                DumpSummaryReport("Uninstall", null);
            }
            catch (Exception ex)
            {
                Mod.Logger.Warn($"[M0] 卸载期输出汇总报告异常: {ex.Message}");
            }

            // 必须先置 s_Active = false 再进锁退订，防止后台线程并发 EnsureSubscribed 在退订后漏网重订阅
            s_Active = false;
            UnsubscribeAllPlaysetEvents();
        }

        #endregion

        #region Helpers

        // === 初始化与反射缓存 ===

        private static void ResetSessionState()
        {
            s_BootPath = "Unknown";
            s_PopulateThreadInfo = "N/A";
            s_PackageThreadInfo = "N/A";
            s_PackageThreadLogged = 0;
            s_WaitXFramesSampleLogged = 0;
            s_SelfTestExecuted = 0;
            s_SelfTestSummary = "NotRun";
            s_SelfTestFailures = 0;
            s_ReportSequence = 0;

            s_HookHits.Clear();
            s_PopulateStat.Reset();
            s_PopulateDirPdxStat.Reset();
            s_PopulateDirOtherStat.Reset();
            s_PopulatePkgTotalStat.Reset();
            s_PopulatePkgChildAddEntryStat.Reset();
            s_PopulatePkgPureIoZipStat.Reset();
            s_AddEntry13Stat.Reset();
            s_PdxUpdateEntryStat.Reset();
            s_DeleteEntry3PdxStat.Reset();
            s_DeleteEntry3OtherStat.Reset();

            s_LocUpdateSourceStat.Reset();
            s_LocAddSourceTotalStat.Reset();
            s_LocAddSourceActiveStat.Reset();
            s_LocAddSourceFallbackStat.Reset();
            s_LocAddSourceOtherStat.Reset();
            s_LocMergeFromStat.Reset();
            s_LocNotifyActiveChangedStat.Reset();
            s_LocRemoveSourceStat.Reset();
            s_LocaleReadHeaderStat.Reset();
            s_LocalePostCreateStat.Reset();

            s_ExistingLocaleUpdateEntryHits = 0;
            s_ExistingLocalePostCreateHits = 0;
            s_ExistingLocaleReadHeaderHits = 0;
            s_ExistingLocalePostCreateSkipped = 0;

            s_IsPersistentPdxTotalStat.Reset();
            s_IsPersistentPdxInPkgStat.Reset();
            s_IsPersistentPdxAddOrUpdateUriStat.Reset();
            s_IsPersistentPdxLocaleTransientStat.Reset();
            s_IsPersistentPdxOtherStat.Reset();
            s_IsPersistentOtherDsStat.Reset();

            s_PrefabLoad1pStat.Reset();
            s_PrefabLoad2pStat.Reset();
            s_PrefabAddStat.Reset();
            s_LoadPrefabsAsyncStat.Reset();
            s_ExistsExecTotalStat.Reset();
            s_ExistsOtherStat.Reset();
            s_RegisterModsTotalStat.Reset();
            lock (s_RegisterModsLock)
            {
                s_RegisterModsCalls.Clear();
            }

            while (s_PackageRecords.TryDequeue(out _))
            {
            }

            s_WaitCallerStats.Clear();
            s_WaitNonMainThreadCount = 0;
            lock (s_FrameStatsLock)
            {
                s_LastFrameTs = 0;
                s_LastFrameCount = -1;
                s_LastFramePhase = FramePhase.None;
                s_LastWorkFrameCount = -1;
                s_ObservedVSync = -1;
                s_ObservedTargetFps = -1;
                s_BootingVSync = -1;
                s_BootingTargetFps = -1;
                s_LoadingVSync = -1;
                s_LoadingTargetFps = -1;
                s_BootingIdleFrames.Reset();
                s_BootingBusyFrames.Reset();
                s_LoadingFrames.Reset();
                s_MenuIdleFrames.Reset();
                s_MenuBusyFrames.Reset();
                s_LastGameMode = GameMode.Other;
                s_LoadingTransitionCount = 0;
                s_CurrentLoadingTransition = null;
                s_LoadingTransitions.Clear();
            }

            lock (s_RegOrderLock)
            {
                s_PdxRegistrationOrder.Clear();
                s_PdxRegisteredNodes.Clear();
            }

            s_ShadowM3Checked = 0;
            s_ShadowM3InFlightSkips = 0;
            s_ShadowM3Mismatches = 0;
            s_ShadowM2cChecked = 0;
            s_ShadowM2cMismatches = 0;
            s_ShadowM2MatchedPackages = 0;
            s_ShadowM2FallbackPackages = 0;
            s_ShadowM2MismatchCount = 0;
            s_ShadowM2FallbackReasons.Clear();
            s_ShadowM2bFullScanStat.Reset();
            s_ShadowM2bChecked = 0;
            s_ShadowM2bTaintedSkips = 0;
            s_ShadowM2bMismatches = 0;
        }

        private static void CacheReflectionMembers()
        {
            s_FsGuidMapField = typeof(FileSystemDataSource).GetField("m_GuidToPhysicalData", InstanceNonPublic);
            s_EntryInfoSizeField = typeof(FileSystemDataSource.EntryInfo).GetField("m_Size", InstanceNonPublic);
            s_PdxActiveModsField = typeof(ParadoxModsDataSource).GetField("m_ActiveMods", InstanceNonPublic);
            s_LmFallbackDictField = typeof(LocalizationManager).GetField("m_FallbackDictionary", InstanceNonPublic);
            s_LmLocaleInfosField = typeof(LocalizationManager).GetField("m_LocaleInfos", InstanceNonPublic);

            Type localeInfoType = typeof(LocalizationManager).GetNestedType("LocaleInfo", BindingFlags.NonPublic);
            s_LocaleInfoSourcesField = localeInfoType?.GetField("m_Sources", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

            s_PrefabSystemPrefabsField = typeof(PrefabSystem).GetField("m_Prefabs", InstanceNonPublic);
            s_PrefabSystemIndicesField = typeof(PrefabSystem).GetField("m_PrefabIndices", InstanceNonPublic);

            s_PdxUpdateEntryMethod = typeof(AssetDatabase<ParadoxMods>).GetMethod(
                "UpdateEntry",
                InstanceNonPublic,
                null,
                new[] { typeof(Type), typeof(Identifier), typeof(DataSourceModification) },
                null);

            s_WaitXFramesMethod = typeof(MainThreadDispatcher).GetMethod(
                "WaitXFrames",
                StaticPublic,
                null,
                new[] { typeof(int) },
                null);

            MethodInfo loadPrefabs = typeof(GameManager).GetMethod("LoadPrefabs", InstancePublic, null, new[] { typeof(IAssetDatabase) }, null);
            s_LoadPrefabsStateMachineType = IlFingerprint.ResolveAsyncStateMachineType(loadPrefabs);
            s_ActivatePlaysetStateMachineType = IlFingerprint.FindUniqueNestedAsyncStateMachine(
                typeof(GameManager),
                "OnEntryIsInActivePlaysetChanged",
                out _);
        }

        private static MethodInfo FindNonGenericPrefabLoad1p()
        {
            MethodInfo[] methods = typeof(PrefabAsset).GetMethods(InstancePublic);
            for (int i = 0; i < methods.Length; i++)
            {
                MethodInfo m = methods[i];
                if (m.Name != "Load" || m.IsGenericMethod || m.IsGenericMethodDefinition)
                {
                    continue;
                }

                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length == 1 && ps[0].ParameterType == typeof(IAssetDatabase[]))
                {
                    return m;
                }
            }
            return null;
        }

        private static void PatchTarget(
            Harmony harmony,
            string label,
            MethodBase target,
            ref int patched,
            ref int failed,
            string prefix = null,
            string postfix = null,
            string finalizer = null)
        {
            if (target == null)
            {
                failed++;
                Mod.Logger.Warn($"[M0] 未找到探针目标方法，跳过: {label}");
                return;
            }

            try
            {
                HarmonyMethod pre = prefix != null ? new HarmonyMethod(typeof(LoadTimingProbe), prefix) : null;
                HarmonyMethod post = postfix != null ? new HarmonyMethod(typeof(LoadTimingProbe), postfix) : null;
                HarmonyMethod fin = finalizer != null ? new HarmonyMethod(typeof(LoadTimingProbe), finalizer) : null;
                harmony.Patch(target, prefix: pre, postfix: post, finalizer: fin);
                s_HookHits.TryAdd(label, 0);
                patched++;
            }
            catch (Exception ex)
            {
                failed++;
                Mod.Logger.Warn($"[M0] 挂载探针失败（{label}）: {ex.Message}");
            }
        }

        /// <summary>
        /// 无副作用遍历 <see cref="AssetDatabase.global"/> 的 <c>databases</c> 判定 EarlyPreload，
        /// 严禁访问 <c>AssetDatabase&lt;ParadoxMods&gt;.instance</c>；同时基于系统开机时长与上次运行间隔标注冷／热启动。
        /// </summary>
        private static void DetectInitialBootPathAndColdWarm()
        {
            try
            {
                AssetDatabase<ParadoxMods> pdxDb = TryFindRegisteredParadoxModsDatabase();
                if (pdxDb != null)
                {
                    if (pdxDb.cacheState == DataSourceCacheState.Full)
                    {
                        s_BootPath = "EarlyPreload";
                    }

                    if (pdxDb.dataSource is ParadoxModsDataSource pdxDs)
                    {
                        EnsureSubscribed(pdxDs);
                    }
                }
            }
            catch (Exception ex)
            {
                Mod.Logger.Warn($"[M0] 检测初始启动路径异常: {ex.Message}");
            }

            s_ColdWarmAnnotation = ComputeColdWarmAnnotation();
        }

        /// <summary>
        /// 无副作用查找已注册的 <see cref="AssetDatabase{ParadoxMods}"/>（绝不调用 <c>.instance</c> 惰性构造）。
        /// </summary>
        private static AssetDatabase<ParadoxMods> TryFindRegisteredParadoxModsDatabase()
        {
            IReadOnlyCollection<IAssetDatabase> dbs = AssetDatabase.global?.databases;
            if (dbs == null)
            {
                return null;
            }

            foreach (IAssetDatabase db in dbs)
            {
                if (db is AssetDatabase<ParadoxMods> pdxDb)
                {
                    return pdxDb;
                }
            }

            return null;
        }

        /// <summary>
        /// 计算冷／热启动标注：以 <c>Player-prev.log</c> 的最后写入时间作为上一局结束时间
        /// （Unity 每次启动都会把上一局的 <c>Player.log</c> 轮转成它，与上一局是否开启探针无关）。
        /// 上一局结束后系统重启过记为冷启动，否则记为热启动并注明距上一局结束的时长。
        /// 文件缓存在大内存机器上可保留数小时，因此不再按间隔时长判冷；
        /// Windows 快速启动下"关机再开机"不会清零开机时长，冷启动轮次须用"重启"。
        /// </summary>
        private static string ComputeColdWarmAnnotation()
        {
            DateTime nowUtc = DateTime.UtcNow;
            double osUptimeSec = GetOsUptimeSeconds();
            DateTime estimatedOsBootUtc = nowUtc - TimeSpan.FromSeconds(osUptimeSec);
            DateTime? prevSessionEndUtc = TryGetPreviousSessionEndUtc();

            string label;
            string sinceText = "N/A";
            if (!prevSessionEndUtc.HasValue)
            {
                label = "Cold(NoPrevSession)";
            }
            else
            {
                double sinceSec = (nowUtc - prevSessionEndUtc.Value).TotalSeconds;
                sinceText = sinceSec.ToString("F1", CultureInfo.InvariantCulture) + "s";
                label = estimatedOsBootUtc > prevSessionEndUtc.Value ? "Cold(RebootedSincePrevExit)" : "Warm";
            }

            return $"{label} (osUptime={osUptimeSec.ToString("F1", CultureInfo.InvariantCulture)}s, sincePrevExit={sinceText})";
        }

        /// <summary>
        /// 读取上一局日志 <c>Player-prev.log</c> 的最后写入时间（UTC）；文件不存在或读取失败时返回 null。
        /// </summary>
        private static DateTime? TryGetPreviousSessionEndUtc()
        {
            try
            {
                string currentLog = Colossal.PSI.Environment.EnvPath.kConsoleLogPath;
                if (string.IsNullOrEmpty(currentLog))
                {
                    return null;
                }

                string prevLog = Path.Combine(
                    Path.GetDirectoryName(currentLog) ?? string.Empty,
                    Path.GetFileNameWithoutExtension(currentLog) + "-prev" + Path.GetExtension(currentLog));
                return File.Exists(prevLog) ? File.GetLastWriteTimeUtc(prevLog) : (DateTime?)null;
            }
            catch
            {
                return null;
            }
        }

        [DllImport("kernel32.dll")]
        private static extern ulong GetTickCount64();

        private static double GetOsUptimeSeconds()
        {
            try
            {
                return GetTickCount64() / 1000.0;
            }
            catch
            {
                return ((uint)Environment.TickCount) / 1000.0;
            }
        }

        // === ConditionalWeakTable 事件订阅管理（保证每实例只订阅一次并在 Uninstall 退订） ===

        private static void EnsureSubscribed(ParadoxModsDataSource ds)
        {
            if (ds == null || !s_Active)
            {
                return;
            }

            lock (s_SubscriptionLock)
            {
                if (!s_Active)
                {
                    return;
                }

                if (s_AfterPlaysetHandlers.TryGetValue(ds, out _))
                {
                    return;
                }

                // 顺手回收已 GC 的弱引用槽位，防止长会话列表无限增长
                for (int i = s_SubscribedDataSources.Count - 1; i >= 0; i--)
                {
                    if (!s_SubscribedDataSources[i].TryGetTarget(out _))
                    {
                        s_SubscribedDataSources.RemoveAt(i);
                    }
                }

                WeakReference<ParadoxModsDataSource> weakRef = new WeakReference<ParadoxModsDataSource>(ds);
                Action handler = () =>
                {
                    if (weakRef.TryGetTarget(out ParadoxModsDataSource target))
                    {
                        OnAfterActivePlaysetOrModStatusChanged(target);
                    }
                };

                ds.onAfterActivePlaysetOrModStatusChanged += handler;
                s_AfterPlaysetHandlers.Add(ds, handler);
                s_SubscribedDataSources.Add(weakRef);
            }
        }

        private static void UnsubscribeAllPlaysetEvents()
        {
            lock (s_SubscriptionLock)
            {
                for (int i = 0; i < s_SubscribedDataSources.Count; i++)
                {
                    if (s_SubscribedDataSources[i].TryGetTarget(out ParadoxModsDataSource ds)
                        && s_AfterPlaysetHandlers.TryGetValue(ds, out Action handler))
                    {
                        try
                        {
                            ds.onAfterActivePlaysetOrModStatusChanged -= handler;
                        }
                        catch
                        {
                            // 忽略卸载期数据源已释放引发的异常
                        }
                        s_AfterPlaysetHandlers.Remove(ds);
                    }
                }
                s_SubscribedDataSources.Clear();
            }
        }

        private static void OnAfterActivePlaysetOrModStatusChanged(ParadoxModsDataSource ds)
        {
            // 推迟至下一主线程帧执行：避免在 OnActivePlaysetChanged 的 PerformanceCounter 与 HidePleaseWait 之前
            // 同步遍历/哈希 4.4 万条目与词典而污染耗时，同时确保 LatePreload 下自检在主线程先于报告完成
            ScheduleDeferredSelfTestAndReport("AfterPlaysetOrModStatusChanged", ds);
        }

        private static void ScheduleDeferredSelfTestAndReport(string trigger, ParadoxModsDataSource ds)
        {
            if (!s_Active)
            {
                return;
            }

            WeakReference<ParadoxModsDataSource> weakDs = ds != null ? new WeakReference<ParadoxModsDataSource>(ds) : null;
            MainThreadDispatcher.RegisterUpdater(() =>
            {
                try
                {
                    if (!s_Active)
                    {
                        return true;
                    }

                    // 报告与反射自检在主线程执行大量遍历与 SHA-256，标记为忙碌帧防污染 MainMenu/Booting Idle 基线
                    MarkActiveWorkFrame();
                    TryTriggerExistingLocaleSelfTest();

                    ParadoxModsDataSource targetDs = null;
                    if (weakDs != null)
                    {
                        weakDs.TryGetTarget(out targetDs);
                    }
                    DumpSummaryReport(trigger, targetDs);
                }
                catch (Exception ex)
                {
                    Mod.Logger.Warn($"[M0] 延迟报告（trigger={trigger}）执行异常: {ex.Message}");
                }
                return true;
            });
        }

        private static void TryTriggerExistingLocaleSelfTest()
        {
            if (!s_ShadowValidation || Interlocked.CompareExchange(ref s_SelfTestExecuted, 1, 0) != 0)
            {
                return;
            }

            if (MainThreadDispatcher.isMainThread)
            {
                RunExistingLocaleUpdateSelfTest();
            }
            else
            {
                // LatePreload 线程池回调：推迟到主线程执行，遵守 mod-traps §2.7（try/catch + return true）
                MainThreadDispatcher.RegisterUpdater(() =>
                {
                    try
                    {
                        if (!s_Active)
                        {
                            return true;
                        }
                        MarkActiveWorkFrame();
                        RunExistingLocaleUpdateSelfTest();
                    }
                    catch (Exception ex)
                    {
                        Interlocked.Increment(ref s_SelfTestFailures);
                        s_SelfTestSummary = "FAIL:Exception:" + ex.Message;
                        Mod.Logger.Warn($"[M0][SelfTest] 反射自检异常: {ex}");
                    }
                    return true;
                });
            }
        }

        /// <summary>
        /// 0.2 反射调试自检（仅 <c>ShadowValidation</c> 开启时执行一次）：
        /// 挑选一个既非活跃也非回退语言、且 <c>!asset.transient</c> 的已存在 <see cref="LocaleAsset"/>，
        /// 通过反射直接调用私有 <c>AssetDatabase&lt;ParadoxMods&gt;.UpdateEntry(typeof(LocaleAsset), asset.id, Modified)</c>，
        /// 断言进入 L1866-L1871 分支、<c>PostCreate()</c> 未被跳过且实际进入了 <c>ReadHeader()</c>。
        /// </summary>
        private static void RunExistingLocaleUpdateSelfTest()
        {
            try
            {
                AssetDatabase<ParadoxMods> pdxDb = TryFindRegisteredParadoxModsDatabase();
                LocalizationManager lm = GameManager.instance?.localizationManager;
                if (pdxDb == null || lm == null || s_PdxUpdateEntryMethod == null)
                {
                    s_SelfTestSummary = "Skipped(MissingDbOrLocalizationManager)";
                    Mod.Logger.Info($"[M0][SelfTest] 跳过已存在 LocaleAsset 反射自检: {s_SelfTestSummary}");
                    Interlocked.Exchange(ref s_SelfTestExecuted, 0);
                    return;
                }

                string activeLocale = lm.activeLocaleId;
                string fallbackLocale = lm.fallbackLocaleId;

                LocaleAsset candidate = null;
                foreach (LocaleAsset asset in pdxDb.GetAssets(default(SearchFilter<LocaleAsset>)))
                {
                    if (asset == null)
                    {
                        continue;
                    }

                    try
                    {
                        // 关键细节 2：必须同时校验 !asset.transient，确保 PostCreate() 实际进入 ReadHeader()
                        if (asset.transient)
                        {
                            continue;
                        }

                        string locId = asset.localeId;
                        if (string.IsNullOrEmpty(locId))
                        {
                            continue;
                        }

                        if (string.Equals(locId, activeLocale, StringComparison.Ordinal)
                            || string.Equals(locId, fallbackLocale, StringComparison.Ordinal))
                        {
                            continue;
                        }

                        candidate = asset;
                        break;
                    }
                    catch
                    {
                        // 单个损坏或截断的 .loc 不应中断候选遍历，跳过尝试下一项
                        continue;
                    }
                }

                if (candidate == null)
                {
                    s_SelfTestSummary = $"Skipped(NoQualifyingLocaleAsset active={activeLocale}, fallback={fallbackLocale})";
                    Mod.Logger.Info($"[M0][SelfTest] 未找到满足条件的非活跃/非回退且 !transient 的 LocaleAsset，暂缓反射自检（后续切换播放集后重试）。");
                    Interlocked.Exchange(ref s_SelfTestExecuted, 0);
                    return;
                }

                long beforeUpdateEntry = Interlocked.Read(ref s_ExistingLocaleUpdateEntryHits);
                long beforePostCreate = Interlocked.Read(ref s_ExistingLocalePostCreateHits);
                long beforeReadHeader = Interlocked.Read(ref s_ExistingLocaleReadHeaderHits);
                long beforeSkipped = Interlocked.Read(ref s_ExistingLocalePostCreateSkipped);

                s_PdxUpdateEntryMethod.Invoke(
                    pdxDb,
                    new object[] { typeof(LocaleAsset), candidate.id, DataSourceModification.Modified });

                long deltaUpdateEntry = Interlocked.Read(ref s_ExistingLocaleUpdateEntryHits) - beforeUpdateEntry;
                long deltaPostCreate = Interlocked.Read(ref s_ExistingLocalePostCreateHits) - beforePostCreate;
                long deltaReadHeader = Interlocked.Read(ref s_ExistingLocaleReadHeaderHits) - beforeReadHeader;
                long deltaSkipped = Interlocked.Read(ref s_ExistingLocalePostCreateSkipped) - beforeSkipped;

                bool pass = deltaUpdateEntry == 1 && deltaPostCreate == 1 && deltaReadHeader == 1 && deltaSkipped == 0;
                if (pass)
                {
                    s_SelfTestSummary = $"PASS(locale={candidate.localeId}, guid={candidate.id.guid}, updateEntry=+1, postCreate=+1, readHeader=+1, skipped=0)";
                    Mod.Logger.Info($"[M0][SelfTest] 已存在 LocaleAsset UpdateEntry 反射自检通过: {s_SelfTestSummary}");
                }
                else
                {
                    Interlocked.Increment(ref s_SelfTestFailures);
                    s_SelfTestSummary = $"FAIL(locale={candidate.localeId}, guid={candidate.id.guid}, updateEntry=+{deltaUpdateEntry}, postCreate=+{deltaPostCreate}, readHeader=+{deltaReadHeader}, skipped=+{deltaSkipped})";
                    Mod.Logger.Warn($"[M0][SelfTest] 已存在 LocaleAsset UpdateEntry 反射自检失败: {s_SelfTestSummary}");
                }
            }
            catch (Exception ex)
            {
                Interlocked.Increment(ref s_SelfTestFailures);
                s_SelfTestSummary = "FAIL:Exception:" + ex.Message;
                Mod.Logger.Warn($"[M0][SelfTest] 已存在 LocaleAsset UpdateEntry 反射自检异常: {ex}");
            }
        }

        private static void Hit(string key)
        {
            s_HookHits.AddOrUpdate(key, 1, (_, oldVal) => oldVal + 1);
        }

        private static void MarkActiveWorkFrame()
        {
            if (MainThreadDispatcher.isMainThread)
            {
                s_LastWorkFrameCount = Time.frameCount;
            }
        }

        private static ConcurrentDictionary<Colossal.Hash128, FileSystemDataSource.EntryInfo> GetGuidMap(FileSystemDataSource ds)
        {
            if (ds == null || s_FsGuidMapField == null)
            {
                return null;
            }
            return s_FsGuidMapField.GetValue(ds) as ConcurrentDictionary<Colossal.Hash128, FileSystemDataSource.EntryInfo>;
        }

        // === M3 影子索引求解（严格遵循红线 5 遍历顺序与并发写计数） ===

        private static void VerifyExistsShadow(
            FileSystemDataSource ds,
            AssetDataPath path,
            Type type,
            bool vanillaFound,
            Colossal.Hash128 vanillaGuid,
            long expectedVersion)
        {
            if (ds == null || type != typeof(ExecutableAsset))
            {
                return;
            }

            if (!ds.assetFactory.GetAssetExtensions(type, out IReadOnlyList<string> outExtensions)
                || outExtensions == null
                || outExtensions.Count == 0)
            {
                return;
            }

            ExistsWriteState writeState = s_ExistsWriteStates.GetOrCreateValue(ds);
            if (Volatile.Read(ref writeState.InFlightWrites) > 0
                || Volatile.Read(ref writeState.Version) != expectedVersion)
            {
                Interlocked.Increment(ref s_ShadowM3InFlightSkips);
                return;
            }

            string ext = outExtensions[0];
            ExistsIndexSnapshot snapshot = GetOrRebuildExistsSnapshot(ds, writeState, ext);
            if (snapshot == null
                || snapshot.Version != expectedVersion
                || Volatile.Read(ref writeState.InFlightWrites) > 0
                || Volatile.Read(ref writeState.Version) != expectedVersion)
            {
                Interlocked.Increment(ref s_ShadowM3InFlightSkips);
                return;
            }

            string basePath = path.ToPath(PathEscapePolicy);
            string looseKey = basePath + ext;
            string pkgPathKey = basePath + ".cok";
            string pkgFileKey = path.ToFilename(PathEscapePolicy) + ext;

            bool foundLoose = snapshot.LooseMap.TryGetValue(looseKey, out ExistsEntry looseHit);
            bool foundPkg = snapshot.PackagedMap.TryGetValue(new PackagedEntryKey(pkgPathKey, pkgFileKey), out ExistsEntry pkgHit);

            bool shadowFound;
            Colossal.Hash128 shadowGuid;
            if (foundLoose && foundPkg)
            {
                shadowFound = true;
                shadowGuid = looseHit.Ordinal < pkgHit.Ordinal ? looseHit.Guid : pkgHit.Guid;
            }
            else if (foundLoose)
            {
                shadowFound = true;
                shadowGuid = looseHit.Guid;
            }
            else if (foundPkg)
            {
                shadowFound = true;
                shadowGuid = pkgHit.Guid;
            }
            else
            {
                shadowFound = false;
                shadowGuid = default(Colossal.Hash128);
            }

            Interlocked.Increment(ref s_ShadowM3Checked);

            if (shadowFound != vanillaFound || (shadowFound && shadowGuid != vanillaGuid))
            {
                Interlocked.Increment(ref s_ShadowM3Mismatches);
                Mod.Logger.Warn(
                    $"[M0][Shadow:M3] Exists 不一致! ds={ds.GetType().Name}, looseKey='{looseKey}', pkgKey=('{pkgPathKey}','{pkgFileKey}'), "
                    + $"vanilla=({vanillaFound},{vanillaGuid}), shadow=({shadowFound},{shadowGuid})");
            }
        }

        private static ExistsIndexSnapshot GetOrRebuildExistsSnapshot(
            FileSystemDataSource ds,
            ExistsWriteState writeState,
            string ext)
        {
            // 与写入端顺序（InFlight++ → 改表 → Version++ → InFlight--）配对：
            // 读端必须先读 InFlightWrites 再读 Version，避免写端在 W3→W4 之间造成脏快照漏检
            if (Volatile.Read(ref writeState.InFlightWrites) > 0)
            {
                return null;
            }

            long versionBefore = Volatile.Read(ref writeState.Version);
            ExistsIndexSnapshot cached = Volatile.Read(ref writeState.Snapshot);
            if (cached != null
                && cached.Version == versionBefore
                && string.Equals(cached.Extension, ext, StringComparison.OrdinalIgnoreCase))
            {
                return cached;
            }

            ConcurrentDictionary<Colossal.Hash128, FileSystemDataSource.EntryInfo> map = GetGuidMap(ds);
            if (map == null)
            {
                return null;
            }

            Dictionary<string, ExistsEntry> looseMap = new Dictionary<string, ExistsEntry>(StringComparer.OrdinalIgnoreCase);
            Dictionary<PackagedEntryKey, ExistsEntry> pkgMap = new Dictionary<PackagedEntryKey, ExistsEntry>();

            int ordinal = 0;
            foreach (KeyValuePair<Colossal.Hash128, FileSystemDataSource.EntryInfo> kvp in map)
            {
                FileSystemDataSource.EntryInfo info = kvp.Value;
                if (info == null)
                {
                    ordinal++;
                    continue;
                }

                string relPath = info.relativePath;
                if (relPath != null)
                {
                    if (relPath.EndsWith(".cok", StringComparison.OrdinalIgnoreCase))
                    {
                        string fwe = info.fileNameWithExtension;
                        if (fwe != null && fwe.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                        {
                            PackagedEntryKey pk = new PackagedEntryKey(relPath, fwe);
                            if (!pkgMap.ContainsKey(pk))
                            {
                                pkgMap.Add(pk, new ExistsEntry(kvp.Key, ordinal));
                            }
                        }
                    }
                    else if (relPath.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                    {
                        if (!looseMap.ContainsKey(relPath))
                        {
                            looseMap.Add(relPath, new ExistsEntry(kvp.Key, ordinal));
                        }
                    }
                }

                ordinal++;
            }

            // 严格先读 InFlightWrites、再读 Version（与写端 Version++ 先于 InFlight-- 形成无窗口屏障）：
            // 若 InFlightWrites == 0，则要么在 W1 之前（表未改），要么在 W4 之后（此时 W3 已可见，Version != versionBefore）
            if (Volatile.Read(ref writeState.InFlightWrites) > 0
                || Volatile.Read(ref writeState.Version) != versionBefore)
            {
                // 写窗口发生并发修改：绝不发布可能脏读的快照
                return null;
            }

            ExistsIndexSnapshot rebuilt = new ExistsIndexSnapshot(versionBefore, ext, looseMap, pkgMap);
            while (true)
            {
                ExistsIndexSnapshot current = Volatile.Read(ref writeState.Snapshot);
                if (current != null && current.Version > rebuilt.Version)
                {
                    break;
                }
                if (current != null
                    && current.Version == rebuilt.Version
                    && string.Equals(current.Extension, rebuilt.Extension, StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }
                if (Interlocked.CompareExchange(ref writeState.Snapshot, rebuilt, current) == current)
                {
                    break;
                }
            }
            return rebuilt;
        }

        // === M2 影子校验（严格遵循红线 4 纯 IO 预解析 + 回放参数比对） ===

        private static void RunShadowM2Validation(
            FileSystemDataSource ds,
            PackageScope scope,
            PackageRecord record)
        {
            if (string.IsNullOrEmpty(scope.PackagePath) || !LongFile.Exists(scope.PackagePath))
            {
                return;
            }

            try
            {
                List<RawZipRecord> rawEntries = new List<RawZipRecord>();
                Dictionary<string, ZipEntry> cidEntries = new Dictionary<string, ZipEntry>(StringComparer.OrdinalIgnoreCase);
                HashSet<string> seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                Dictionary<string, int> compressionCounts = new Dictionary<string, int>(StringComparer.Ordinal);
                Dictionary<string, int> allExtCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                bool hasDuplicateName = false;
                string duplicateNameSample = null;

                using (FileStream fs = LongFile.Open(
                    scope.PackagePath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete,
                    null))
                using (ZipFile zipFile = new ZipFile(fs))
                {
                    int centralDirOrder = 0;
                    foreach (ZipEntry entry in zipFile)
                    {
                        if (!seenNames.Add(entry.Name))
                        {
                            hasDuplicateName = true;
                            duplicateNameSample = entry.Name;
                        }

                        string compKey = entry.IsDirectory ? "Directory" : entry.CompressionMethod.ToString();
                        compressionCounts[compKey] = compressionCounts.TryGetValue(compKey, out int cc) ? cc + 1 : 1;

                        string ext = entry.IsDirectory ? "<dir>" : Path.GetExtension(entry.Name);
                        if (string.IsNullOrEmpty(ext))
                        {
                            ext = "<none>";
                        }
                        allExtCounts[ext] = allExtCounts.TryGetValue(ext, out int ec) ? ec + 1 : 1;

                        if (!entry.IsDirectory && entry.Name.EndsWith(".cid", StringComparison.OrdinalIgnoreCase))
                        {
                            if (!cidEntries.ContainsKey(entry.Name))
                            {
                                cidEntries.Add(entry.Name, entry);
                            }
                        }

                        rawEntries.Add(new RawZipRecord
                        {
                            CentralOrder = centralDirOrder++,
                            Entry = entry,
                            Name = entry.Name,
                            IsDirectory = entry.IsDirectory,
                            CompressionMethod = entry.CompressionMethod,
                            CompressedSize = entry.CompressedSize,
                            ZipHeaderOffset = entry.Offset
                        });
                    }

                    record.RawZipEntryCount = rawEntries.Count;
                    record.CompressionSummary = FormatTopMap(compressionCounts, 4);
                    record.ZipExtensionSummary = FormatTopMap(allExtCounts, 6);

                    if (hasDuplicateName)
                    {
                        RecordShadowM2Fallback("DuplicateZipEntryName:" + duplicateNameSample);
                        return;
                    }

                    // 按红线 4：仅对 !IsDirectory && Stored && !*.cid 调 LocateEntry，并与 .cid 读取合并为按 ZipEntry.Offset 物理升序单遍读取
                    List<RawZipRecord> ioPass = new List<RawZipRecord>(rawEntries.Count);
                    for (int i = 0; i < rawEntries.Count; i++)
                    {
                        RawZipRecord r = rawEntries[i];
                        if (r.IsDirectory)
                        {
                            continue;
                        }

                        if (r.Name.EndsWith(".cid", StringComparison.OrdinalIgnoreCase))
                        {
                            if (cidEntries.TryGetValue(r.Name, out ZipEntry firstCid) && object.ReferenceEquals(firstCid, r.Entry))
                            {
                                r.IsCidEntry = true;
                                ioPass.Add(r);
                            }
                        }
                        else if (r.CompressionMethod == CompressionMethod.Stored)
                        {
                            ioPass.Add(r);
                        }
                    }

                    ioPass.Sort((a, b) => a.ZipHeaderOffset.CompareTo(b.ZipHeaderOffset));
                    Dictionary<string, Colossal.Hash128> parsedCids = new Dictionary<string, Colossal.Hash128>(cidEntries.Count, StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < ioPass.Count; i++)
                    {
                        RawZipRecord r = ioPass[i];
                        if (r.IsCidEntry)
                        {
                            using (StreamReader sr = new StreamReader(zipFile.GetInputStream(r.Entry)))
                            {
                                if (Colossal.Hash128.TryParse(sr.ReadToEnd(), out Colossal.Hash128 parsed))
                                {
                                    parsedCids[r.Name] = parsed;
                                }
                            }
                        }
                        else
                        {
                            r.LocatedOffset = zipFile.LocateEntry(r.Entry);
                            r.HasLocatedOffset = true;
                        }
                    }

                    // 在原线程用当前 assetFactory 完成扩展名过滤、预检与等价稳定排序
                    IAssetFactory factory = ds.assetFactory;
                    IReadOnlyCollection<string> supportedExtensions = factory.GetSupportedExtensions();

                    // 等价于 DataSourceCommon.SortEntries（稳定排序，按中央目录原序打破平局）
                    List<RawZipRecord> sortedRecords = rawEntries
                        .OrderBy(r =>
                        {
                            string ext = Path.GetExtension(r.Name);
                            return factory.GetAssetType(ext, out Type t) ? GetSortOrderForType(t) : int.MaxValue;
                        })
                        .ToList();

                    List<CapturedAddEntryCall> predicted = new List<CapturedAddEntryCall>(sortedRecords.Count);
                    for (int i = 0; i < sortedRecords.Count; i++)
                    {
                        RawZipRecord r = sortedRecords[i];
                        string ext = Path.GetExtension(r.Name);
                        if (!supportedExtensions.Contains(ext))
                        {
                            // L531 静默跳过（如 .cid、目录等），不触发预检回退
                            continue;
                        }

                        if (r.CompressionMethod != CompressionMethod.Stored)
                        {
                            // 会触发原版 L557 告警 → 整包放行原版
                            RecordShadowM2Fallback("NonStoredSupportedEntry:" + r.CompressionMethod);
                            return;
                        }

                        if (!factory.GetAssetType(ext, out Type assetType))
                        {
                            // 通过 L531 但 GetAssetType 为 false，会触发原版 L552 告警 → 整包放行原版
                            RecordShadowM2Fallback("SupportedExtNoAssetType:" + ext);
                            return;
                        }

                        if (!r.HasLocatedOffset)
                        {
                            RecordShadowM2Fallback("MissingLocatedOffset");
                            return;
                        }

                        Colossal.Hash128 cidHash = default(Colossal.Hash128);
                        if (parsedCids.TryGetValue(r.Name + ".cid", out Colossal.Hash128 foundHash))
                        {
                            cidHash = foundHash;
                        }

                        predicted.Add(new CapturedAddEntryCall
                        {
                            Modification = DataSourceModification.Added,
                            WarnCollision = scope.WarnCollision,
                            Path = scope.PackagePath,
                            Type = assetType,
                            Size = r.CompressedSize,
                            Offset = scope.BaseOffset + r.LocatedOffset,
                            PriorityData = scope.PriorityData,
                            Guid = cidHash,
                            Package = scope.PackageGuid,
                            PackageEntryName = r.Name,
                            FromCache = false,
                            RelativePathStartOverride = scope.RelativePathStartOverride
                        });
                    }

                    // 逐条比对推导实参序列与原版实参序列
                    List<CapturedAddEntryCall> actual = scope.RecordedCalls;
                    if (predicted.Count != actual.Count)
                    {
                        Interlocked.Increment(ref s_ShadowM2MismatchCount);
                        Mod.Logger.Warn(
                            $"[M0][Shadow:M2] 条目数不一致! pkg='{scope.PackagePath}', predicted={predicted.Count}, actual={actual.Count}");
                        return;
                    }

                    for (int i = 0; i < predicted.Count; i++)
                    {
                        if (!predicted[i].EqualsExact(actual[i]))
                        {
                            Interlocked.Increment(ref s_ShadowM2MismatchCount);
                            Mod.Logger.Warn(
                                $"[M0][Shadow:M2] 第 {i} 条实参不一致! pkg='{scope.PackagePath}'\n"
                                + $"  predicted: {predicted[i]}\n"
                                + $"  actual:    {actual[i]}");
                            return;
                        }
                    }

                    Interlocked.Increment(ref s_ShadowM2MatchedPackages);
                }
            }
            catch (Exception ex)
            {
                RecordShadowM2Fallback("Exception:" + ex.GetType().Name);
                Mod.Logger.Info($"[M0][Shadow:M2] 影子预解析遇到异常并按红线 4 计为回退原版（pkg='{scope.PackagePath}'）: {ex.Message}");
            }
        }

        private static void RecordShadowM2Fallback(string reason)
        {
            Interlocked.Increment(ref s_ShadowM2FallbackPackages);
            s_ShadowM2FallbackReasons.AddOrUpdate(reason, 1, (_, oldVal) => oldVal + 1);
        }

        private static int GetSortOrderForType(Type type)
        {
            if (typeof(TextureAsset).IsAssignableFrom(type))
            {
                return int.MaxValue;
            }
            if (type.IsSubclassOfRawGeneric(typeof(Metadata<>)))
            {
                return int.MaxValue;
            }
            return 0;
        }

        // === DoD 等价性摘要计算 ===

        private static string ComputeParadoxModsEntryDigest(ParadoxModsDataSource ds, out int entryCount, out string orderMode)
        {
            entryCount = 0;
            orderMode = "unavailable";

            if (ds == null)
            {
                AssetDatabase<ParadoxMods> pdxDb = TryFindRegisteredParadoxModsDatabase();
                ds = pdxDb?.dataSource as ParadoxModsDataSource;
            }

            ConcurrentDictionary<Colossal.Hash128, FileSystemDataSource.EntryInfo> map = GetGuidMap(ds);
            if (map == null)
            {
                return "N/A";
            }

            entryCount = map.Count;
            List<Colossal.Hash128> orderedKeys;

            lock (s_RegOrderLock)
            {
                if (s_PdxRegistrationOrder.Count == entryCount && entryCount > 0)
                {
                    orderedKeys = new List<Colossal.Hash128>(s_PdxRegistrationOrder);
                    orderMode = "registration";
                }
                else
                {
                    orderedKeys = map.Keys.ToList();
                    orderedKeys.Sort((a, b) => string.CompareOrdinal(a.ToString(), b.ToString()));
                    orderMode = s_PdxRegistrationOrder.Count > 0
                        ? $"sorted-guid(tracked={s_PdxRegistrationOrder.Count},map={entryCount})"
                        : "sorted-guid(EarlyPreloadOrEmpty)";
                }
            }

            StringBuilder sb = new StringBuilder(entryCount * 64);
            for (int i = 0; i < orderedKeys.Count; i++)
            {
                Colossal.Hash128 key = orderedKeys[i];
                if (!map.TryGetValue(key, out FileSystemDataSource.EntryInfo info) || info == null)
                {
                    continue;
                }

                long rawSize = GetRawEntrySize(info);
                sb.Append(key.ToString())
                  .Append('|')
                  .Append(info.type != null ? info.type.FullName : "<null>")
                  .Append('|')
                  .Append(info.path ?? string.Empty)
                  .Append('|')
                  .Append(info.fileNameWithExtension ?? string.Empty)
                  .Append('|')
                  .Append(info.offset.ToString(CultureInfo.InvariantCulture))
                  .Append('|')
                  .Append(rawSize.ToString(CultureInfo.InvariantCulture))
                  .Append('\n');
            }

            return ComputeStringSha256(sb.ToString());
        }

        /// <summary>
        /// 条目摘要用的大小：包内条目（<c>isPackaged</c>）无副作用读取原始 <c>m_Size</c>（登记时即由 ZIP 条目写入）；
        /// 散装条目一律记 -1——其大小登记时为 -1，游戏首次读取 <c>size</c> 时才惰性写回，同一局内会使摘要漂移。
        /// 不调用 <c>EntryInfo.size</c> getter，避免触发 <c>CalculateSize()</c> 磁盘 stat 与字段回写。
        /// </summary>
        private static long GetRawEntrySize(FileSystemDataSource.EntryInfo info)
        {
            if (info == null || !info.isPackaged || s_EntryInfoSizeField == null)
            {
                return -1L;
            }

            return s_EntryInfoSizeField.GetValue(info) is long size ? size : -1L;
        }

        private static void RecordPdxRegistrationOrder(Colossal.Hash128 guid)
        {
            if (!guid.isValid)
            {
                return;
            }

            lock (s_RegOrderLock)
            {
                if (!s_PdxRegisteredNodes.ContainsKey(guid))
                {
                    LinkedListNode<Colossal.Hash128> node = s_PdxRegistrationOrder.AddLast(guid);
                    s_PdxRegisteredNodes.Add(guid, node);
                }
            }
        }

        private static string ComputePerModGuidDigest(ParadoxModsDataSource ds, out int modCount, out int totalModGuids)
        {
            modCount = 0;
            totalModGuids = 0;

            if (ds == null)
            {
                AssetDatabase<ParadoxMods> pdxDb = TryFindRegisteredParadoxModsDatabase();
                ds = pdxDb?.dataSource as ParadoxModsDataSource;
            }

            if (ds == null || s_PdxActiveModsField == null)
            {
                return "N/A";
            }

            Dictionary<PdxMod, HashSet<Colossal.Hash128>> activeMods =
                s_PdxActiveModsField.GetValue(ds) as Dictionary<PdxMod, HashSet<Colossal.Hash128>>;
            if (activeMods == null)
            {
                return "N/A";
            }

            List<KeyValuePair<PdxMod, HashSet<Colossal.Hash128>>> sortedMods = activeMods
                .OrderBy(kv => kv.Key.id)
                .ThenBy(kv => kv.Key.path ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .ToList();

            modCount = sortedMods.Count;
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < sortedMods.Count; i++)
            {
                PdxMod mod = sortedMods[i].Key;
                HashSet<Colossal.Hash128> guids = sortedMods[i].Value;
                List<string> sortedGuids = guids != null
                    ? guids.Select(g => g.ToString()).OrderBy(s => s, StringComparer.Ordinal).ToList()
                    : new List<string>();

                totalModGuids += sortedGuids.Count;
                sb.Append("MOD|")
                  .Append(mod.id.ToString(CultureInfo.InvariantCulture))
                  .Append('|')
                  .Append(mod.path ?? string.Empty)
                  .Append('|')
                  .Append(sortedGuids.Count.ToString(CultureInfo.InvariantCulture))
                  .Append('\n');

                for (int j = 0; j < sortedGuids.Count; j++)
                {
                    sb.Append(sortedGuids[j]).Append('\n');
                }
            }

            return ComputeStringSha256(sb.ToString());
        }

        private static string ComputeLocalizationDigest(LocalizationDictionary dict, out string localeId, out int count)
        {
            localeId = "<null>";
            count = 0;
            if (dict == null)
            {
                return "N/A";
            }

            localeId = dict.localeID ?? "<null>";
            List<KeyValuePair<string, string>> entries = dict.entries.ToList();
            entries.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
            count = entries.Count;

            StringBuilder sb = new StringBuilder(count * 48);
            for (int i = 0; i < entries.Count; i++)
            {
                sb.Append(entries[i].Key)
                  .Append('\t')
                  .Append(entries[i].Value ?? string.Empty)
                  .Append('\n');
            }

            return ComputeStringSha256(sb.ToString());
        }

        private static int TryGetPrefabSystemCount()
        {
            if (!MainThreadDispatcher.isMainThread)
            {
                return -1;
            }

            try
            {
                PrefabSystem prefabSystem = World.DefaultGameObjectInjectionWorld?.GetExistingSystemManaged<PrefabSystem>();
                if (prefabSystem == null || s_PrefabSystemPrefabsField == null)
                {
                    return -1;
                }

                List<PrefabBase> list = s_PrefabSystemPrefabsField.GetValue(prefabSystem) as List<PrefabBase>;
                return list != null ? list.Count : -1;
            }
            catch
            {
                return -1;
            }
        }

        /// <summary>
        /// PDX 资产预制体摘要（DoD 判据）：统计 <c>PrefabSystem.m_Prefabs</c> 中 <see cref="PrefabBase.isSubscribedMod"/> 为真
        /// （<c>asset?.database is AssetDatabase&lt;ParadoxMods&gt;</c>）的预制体数；摘要取 <c>m_PrefabIndices</c> 中指向这些预制体的全部
        /// <see cref="PrefabID"/>（含旧版与废弃别名）文本，按序数排序后算 SHA-256，与加载顺序无关。代码 Mod 自建的预制体 <c>asset</c> 为空，不计入。
        /// 直接读游戏登记时算好的键，不逐个调用 <c>GetPrefabID()</c>（其 <c>GetMeta</c> 每次都对文件做一次存在性检查），也不调用 Unity API；
        /// 两个集合只在主线程增删，故仅限主线程读取。
        /// </summary>
        /// <param name="prefabCount">PDX 资产预制体数；不可用时为 -1，此时返回值为原因说明。</param>
        /// <param name="idCount">计入摘要的 <see cref="PrefabID"/> 数。</param>
        private static string ComputeSubscribedPrefabDigest(out int prefabCount, out int idCount)
        {
            prefabCount = -1;
            idCount = -1;
            if (!MainThreadDispatcher.isMainThread)
            {
                return "N/A(non-main-thread)";
            }

            PrefabSystem prefabSystem = World.DefaultGameObjectInjectionWorld?.GetExistingSystemManaged<PrefabSystem>();
            if (prefabSystem == null || s_PrefabSystemPrefabsField == null || s_PrefabSystemIndicesField == null)
            {
                return "N/A(unavailable)";
            }

            List<PrefabBase> prefabs = s_PrefabSystemPrefabsField.GetValue(prefabSystem) as List<PrefabBase>;
            Dictionary<PrefabID, int> indices = s_PrefabSystemIndicesField.GetValue(prefabSystem) as Dictionary<PrefabID, int>;
            if (prefabs == null || indices == null)
            {
                return "N/A(unavailable)";
            }

            int subscribed = 0;
            for (int i = 0; i < prefabs.Count; i++)
            {
                PrefabBase prefab = prefabs[i];
                if (!object.ReferenceEquals(prefab, null) && prefab.isSubscribedMod)
                {
                    subscribed++;
                }
            }

            List<string> keys = new List<string>(subscribed + 64);
            foreach (KeyValuePair<PrefabID, int> kv in indices)
            {
                int index = kv.Value;
                if (index < 0 || index >= prefabs.Count)
                {
                    continue;
                }

                PrefabBase prefab = prefabs[index];
                if (object.ReferenceEquals(prefab, null) || !prefab.isSubscribedMod)
                {
                    continue;
                }

                keys.Add(kv.Key.ToString());
            }

            keys.Sort(string.CompareOrdinal);
            prefabCount = subscribed;
            idCount = keys.Count;

            StringBuilder sb = new StringBuilder(keys.Count * 64);
            for (int i = 0; i < keys.Count; i++)
            {
                sb.Append(keys[i]).Append('\n');
            }

            return ComputeStringSha256(sb.ToString());
        }

        private static string ComputeStringSha256(string text)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(bytes);
                const string hex = "0123456789abcdef";
                char[] chars = new char[hash.Length * 2];
                for (int i = 0; i < hash.Length; i++)
                {
                    byte b = hash[i];
                    chars[i * 2] = hex[b >> 4];
                    chars[i * 2 + 1] = hex[b & 0x0F];
                }
                return new string(chars);
            }
        }

        // === 结构化汇总报告输出 ===

        /// <summary>
        /// 向 <c>SimpleFastLoad.log</c> 输出当前 M0 分段计时、命中计数、影子校验与 DoD 等价摘要报告。
        /// </summary>
        public static void DumpSummaryReport(string trigger, ParadoxModsDataSource pdxDs)
        {
            int seq = Interlocked.Increment(ref s_ReportSequence);
            double uptimeFromInstallMs = (Stopwatch.GetTimestamp() - s_InstallTimestamp) * TicksToMs;
            bool isMain = MainThreadDispatcher.isMainThread;

            GameManager gmInstance = GameManager.instance;
            LocalizationManager lm = !object.ReferenceEquals(gmInstance, null) ? gmInstance.localizationManager : null;
            LocalizationDictionary activeDict = lm?.activeDictionary;
            LocalizationDictionary fallbackDict = lm != null && s_LmFallbackDictField != null
                ? s_LmFallbackDictField.GetValue(lm) as LocalizationDictionary
                : null;

            string activeLocale = activeDict?.localeID ?? "<null>";
            string fallbackLocale = fallbackDict?.localeID ?? "<null>";

            int vsync;
            int targetFps;
            int bootingVSync;
            int bootingTargetFps;
            int loadingVSync;
            int loadingTargetFps;
            string bootingIdleStr;
            string bootingBusyStr;
            string loadingFramesStr;
            string menuIdleStr;
            string menuBusyStr;
            int loadingTransitionTotal;
            List<string> loadingTransitionLines = new List<string>(MaxLoadingTransitions);
            lock (s_FrameStatsLock)
            {
                vsync = s_ObservedVSync;
                targetFps = s_ObservedTargetFps;
                bootingVSync = s_BootingVSync;
                bootingTargetFps = s_BootingTargetFps;
                loadingVSync = s_LoadingVSync;
                loadingTargetFps = s_LoadingTargetFps;
                bootingIdleStr = s_BootingIdleFrames.Format();
                bootingBusyStr = s_BootingBusyFrames.Format();
                loadingFramesStr = s_LoadingFrames.Format();
                menuIdleStr = s_MenuIdleFrames.Format();
                menuBusyStr = s_MenuBusyFrames.Format();

                loadingTransitionTotal = s_LoadingTransitionCount;
                long snapshotTicks = Stopwatch.GetTimestamp();
                for (int i = 0; i < s_LoadingTransitions.Count; i++)
                {
                    LoadingTransitionRecord record = s_LoadingTransitions[i];
                    loadingTransitionLines.Add($"    |- {record.FormatLabel(),-31}: {record.FormatStats(snapshotTicks)}");
                }
            }

            string gmState = "<unknown>";
            string gmMode = "<unknown>";
            if (!object.ReferenceEquals(gmInstance, null))
            {
                gmState = gmInstance.state.ToString();
                gmMode = gmInstance.gameMode.ToString();
            }
            if (isMain)
            {
                try
                {
                    vsync = QualitySettings.vSyncCount;
                    targetFps = Application.targetFrameRate;
                }
                catch
                {
                    // 忽略退出期 Unity API 异常
                }
            }

            StringBuilder sb = new StringBuilder(4096);
            sb.AppendLine($"================ [M0 Summary #{seq} | trigger={trigger}] ================");
            sb.AppendLine(
                $"Env: path={s_BootPath}, boot={s_ColdWarmAnnotation}, locale={activeLocale} (fallback={fallbackLocale}), "
                + $"gmState={gmState}, gmMode={gmMode}, vSyncCount={vsync} (booting={bootingVSync}, loading={loadingVSync}), "
                + $"targetFrameRate={targetFps} (booting={bootingTargetFps}, loading={loadingTargetFps}), "
                + $"isMainThread={isMain}, culture={CultureInfo.CurrentCulture.Name}, sinceInstall={FormatMs(uptimeFromInstallMs)}");
            sb.AppendLine($"Threads: Populate=[{s_PopulateThreadInfo}], PopulateFromPackage=[{s_PackageThreadInfo}]");
            sb.AppendLine($"Config: {s_Config?.FormatSummary()}");

            // 1. 扫描与包解析拆分
            sb.AppendLine("--- 1. Scan & Package Breakdown ---");
            sb.AppendLine($"  ParadoxModsDataSource.Populate      : {s_PopulateStat.Format()}");
            sb.AppendLine($"  PopulateFromDirectory (ParadoxMods) : {s_PopulateDirPdxStat.Format()}");
            sb.AppendLine($"  PopulateFromDirectory (Other)       : {s_PopulateDirOtherStat.Format()}");
            sb.AppendLine($"  PopulateFromPackage Total           : {s_PopulatePkgTotalStat.Format()}");
            sb.AppendLine($"    |- Child AddEntry(13p)            : {s_PopulatePkgChildAddEntryStat.Format()}");
            sb.AppendLine($"    |- Pure IO + ZIP Parse (M2 门槛≥3s): {s_PopulatePkgPureIoZipStat.Format()}");
            sb.AppendLine($"  AddEntry(13p) All                   : {s_AddEntry13Stat.Format()}");
            sb.AppendLine($"  AssetDatabase<Pdx>.UpdateEntry      : {s_PdxUpdateEntryStat.Format()}");
            sb.AppendLine($"  DeleteEntry(3p) Pdx / Other         : {s_DeleteEntry3PdxStat.Format()} | {s_DeleteEntry3OtherStat.Format()}");

            // 2. 本地化链路探针
            sb.AppendLine("--- 2. Localization Pipeline (M2c 门槛≥1.5s) ---");
            sb.AppendLine($"  LocalizationManager.UpdateSource    : {s_LocUpdateSourceStat.Format()}");
            sb.AppendLine($"  AddSourceInternal Total             : {s_LocAddSourceTotalStat.Format()}");
            sb.AppendLine($"    |- activeLocale                   : {s_LocAddSourceActiveStat.Format()}");
            sb.AppendLine($"    |- fallbackLocale                 : {s_LocAddSourceFallbackStat.Format()}");
            sb.AppendLine($"    |- otherLocale                    : {s_LocAddSourceOtherStat.Format()}");
            sb.AppendLine($"  LocalizationDictionary.MergeFrom    : {s_LocMergeFromStat.Format()}");
            sb.AppendLine($"  NotifyActiveDictionaryChanged       : {s_LocNotifyActiveChangedStat.Format()}");
            sb.AppendLine($"  LocalizationManager.RemoveSource    : {s_LocRemoveSourceStat.Format()}");
            sb.AppendLine($"  LocaleAsset.ReadHeader              : {s_LocaleReadHeaderStat.Format()}");
            sb.AppendLine($"  LocaleAsset.PostCreate              : {s_LocalePostCreateStat.Format()}");
            sb.AppendLine(
                $"  ExistingLocale UpdateEntry Branch   : hits={Interlocked.Read(ref s_ExistingLocaleUpdateEntryHits)}, "
                + $"postCreate={Interlocked.Read(ref s_ExistingLocalePostCreateHits)}, "
                + $"readHeader={Interlocked.Read(ref s_ExistingLocaleReadHeaderHits)}, "
                + $"skipped={Interlocked.Read(ref s_ExistingLocalePostCreateSkipped)}");

            // 3. IsPersistent 探针
            sb.AppendLine("--- 3. FileSystemDataSource.IsPersistent (包短路门槛≥0.5s) ---");
            sb.AppendLine($"  ParadoxMods Total                   : {s_IsPersistentPdxTotalStat.Format()}");
            sb.AppendLine($"    |- InPopulateFromPackage          : {s_IsPersistentPdxInPkgStat.Format()}");
            sb.AppendLine($"    |- Caller: AddOrUpdateUri         : {s_IsPersistentPdxAddOrUpdateUriStat.Format()}");
            sb.AppendLine($"    |- Caller: LocaleAsset.transient  : {s_IsPersistentPdxLocaleTransientStat.Format()}");
            sb.AppendLine($"    |- Caller: Other                  : {s_IsPersistentPdxOtherStat.Format()}");
            sb.AppendLine($"  Other DataSources                   : {s_IsPersistentOtherDsStat.Format()}");

            // 4. RegisterMods & Exists<ExecutableAsset> (M3)
            sb.AppendLine("--- 4. RegisterMods & Exists<ExecutableAsset> (M3 门槛≥1s) ---");
            sb.AppendLine($"  ModManager.RegisterMods Total       : {s_RegisterModsTotalStat.Format()}");
            sb.AppendLine($"  Exists<ExecutableAsset> Total       : {s_ExistsExecTotalStat.Format()}");
            sb.AppendLine($"  Exists<Other> Total                 : {s_ExistsOtherStat.Format()}");
            lock (s_RegisterModsLock)
            {
                for (int i = 0; i < s_RegisterModsCalls.Count; i++)
                {
                    RegisterModsCallRecord r = s_RegisterModsCalls[i];
                    sb.AppendLine(
                        $"    RegisterMods #{i + 1}: total={FormatMs(r.TotalTicks * TicksToMs)}, "
                        + $"Exists<Exec>={r.ExistsExecCount} calls / {FormatMs(r.ExistsExecTicks * TicksToMs)}");
                }
            }

            // 5. Prefab 加载与 WaitXFrames (M1)
            sb.AppendLine("--- 5. Prefab Loading & WaitXFrames (M1 门槛≥2s) ---");
            sb.AppendLine($"  GameManager.LoadPrefabs (async)     : {s_LoadPrefabsAsyncStat.Format()}");
            sb.AppendLine($"  PrefabAsset.Load(1p outer)          : {s_PrefabLoad1pStat.Format()}");
            sb.AppendLine($"  PrefabAsset.Load(2p inner)          : {s_PrefabLoad2pStat.Format()}");
            sb.AppendLine($"  PrefabSystem.AddPrefab              : {s_PrefabAddStat.Format()}");
            sb.AppendLine($"  FrameDuration Booting (Idle)        : {bootingIdleStr}");
            sb.AppendLine($"  FrameDuration Booting (Busy)        : {bootingBusyStr}");
            sb.AppendLine($"  FrameDuration Loading (Transition)  : {loadingFramesStr}");
            for (int i = 0; i < loadingTransitionLines.Count; i++)
            {
                sb.AppendLine(loadingTransitionLines[i]);
            }
            if (loadingTransitionTotal > loadingTransitionLines.Count)
            {
                sb.AppendLine(
                    $"    |- (仅列前 {loadingTransitionLines.Count} 次，共 {loadingTransitionTotal} 次过渡；汇总行含全部)");
            }
            sb.AppendLine($"  FrameDuration MainMenu (Idle)       : {menuIdleStr}");
            sb.AppendLine($"  FrameDuration MainMenu (Busy)       : {menuBusyStr}");
            sb.AppendLine($"  WaitXFrames NonMainThread Calls     : {Interlocked.Read(ref s_WaitNonMainThreadCount)}");
            foreach (KeyValuePair<string, WaitCallerStat> kvp in s_WaitCallerStats.OrderByDescending(k => k.Value.CompletedTicks))
            {
                sb.AppendLine($"    WaitXFrames [{kvp.Key}]: {kvp.Value.Format()}");
            }

            // 6. Top 慢包明细
            List<PackageRecord> pkgList = s_PackageRecords.ToList();
            if (pkgList.Count > 0)
            {
                sb.AppendLine($"--- 6. Top Slowest Packages (total packages={pkgList.Count}) ---");
                foreach (PackageRecord p in pkgList.OrderByDescending(x => x.PureIoZipTicks).Take(12))
                {
                    string extra = p.RawZipEntryCount > 0
                        ? $" | zipEntries={p.RawZipEntryCount}, comp=[{p.CompressionSummary}], zipExts=[{p.ZipExtensionSummary}]"
                        : string.Empty;
                    sb.AppendLine(
                        $"  {Path.GetFileName(p.PackagePath)} | total={FormatMs(p.TotalTicks * TicksToMs)}, "
                        + $"addEntry={FormatMs(p.ChildAddEntryTicks * TicksToMs)}, pureIoZip={FormatMs(p.PureIoZipTicks * TicksToMs)}, "
                        + $"added={p.AddedEntryCount}, addedExts=[{p.AddedExtensionSummary}]{extra}");
                }
            }

            // 7. 影子校验结果
            sb.AppendLine($"--- 7. Shadow Validation (enabled={s_ShadowValidation}) ---");
            sb.AppendLine(
                $"  M3  (Exists)     : checked={Interlocked.Read(ref s_ShadowM3Checked)}, "
                + $"inFlightSkips={Interlocked.Read(ref s_ShadowM3InFlightSkips)}, mismatches={Interlocked.Read(ref s_ShadowM3Mismatches)}");
            sb.AppendLine(
                $"  M2c (LocMerge)   : checked={Interlocked.Read(ref s_ShadowM2cChecked)}, "
                + $"mismatches={Interlocked.Read(ref s_ShadowM2cMismatches)}");
            sb.AppendLine(
                $"  M2  (CokPreparse): matchedPkgs={Interlocked.Read(ref s_ShadowM2MatchedPackages)}, "
                + $"fallbackPkgs={Interlocked.Read(ref s_ShadowM2FallbackPackages)}, mismatches={Interlocked.Read(ref s_ShadowM2MismatchCount)}");
            if (s_ShadowM2FallbackReasons.Count > 0)
            {
                sb.AppendLine($"    M2 Fallback Reasons: {FormatTopMap(s_ShadowM2FallbackReasons, 8)}");
            }
            sb.AppendLine(
                $"  M2b (EntryCollect): checked={Interlocked.Read(ref s_ShadowM2bChecked)}, "
                + $"taintedSkips={Interlocked.Read(ref s_ShadowM2bTaintedSkips)}, mismatches={Interlocked.Read(ref s_ShadowM2bMismatches)}, "
                + $"shadowFullStartsWith={s_ShadowM2bFullScanStat.Format()}");
            sb.AppendLine(
                $"  SelfTest (ExistingLocale UpdateEntry): {s_SelfTestSummary} (failures={Interlocked.Read(ref s_SelfTestFailures)})");

            // 8. DoD 等价性摘要
            sb.AppendLine("--- 8. DoD Equivalence Digests ---");
            try
            {
                string entrySha = ComputeParadoxModsEntryDigest(pdxDs, out int entryCount, out string orderMode);
                sb.AppendLine($"  ParadoxMods Entries : count={entryCount}, order={orderMode}, sha256={entrySha}");
            }
            catch (Exception ex)
            {
                sb.AppendLine($"  ParadoxMods Entries : ERROR({ex.Message})");
            }

            try
            {
                string modSha = ComputePerModGuidDigest(pdxDs, out int modCount, out int totalModGuids);
                sb.AppendLine($"  ActiveMods GUID Sets: mods={modCount}, totalGuids={totalModGuids}, sha256={modSha}");
            }
            catch (Exception ex)
            {
                sb.AppendLine($"  ActiveMods GUID Sets: ERROR({ex.Message})");
            }

            int prefabCount = TryGetPrefabSystemCount();
            sb.AppendLine($"  PrefabSystem Count  : {(prefabCount >= 0 ? prefabCount.ToString(CultureInfo.InvariantCulture) : "N/A(non-main-thread or unavailable)")}");

            try
            {
                long digestStart = Stopwatch.GetTimestamp();
                string pdxPrefabSha = ComputeSubscribedPrefabDigest(out int pdxPrefabCount, out int pdxPrefabIdCount);
                double digestMs = (Stopwatch.GetTimestamp() - digestStart) * TicksToMs;
                sb.AppendLine(
                    pdxPrefabCount >= 0
                        ? $"  PDX Asset Prefabs   : prefabs={pdxPrefabCount}, ids={pdxPrefabIdCount}, sha256={pdxPrefabSha}, took={FormatMs(digestMs)}"
                        : $"  PDX Asset Prefabs   : {pdxPrefabSha}");
            }
            catch (Exception ex)
            {
                sb.AppendLine($"  PDX Asset Prefabs   : ERROR({ex.Message})");
            }

            try
            {
                string activeSha = ComputeLocalizationDigest(activeDict, out string aLoc, out int aCnt);
                string fallbackSha = ComputeLocalizationDigest(fallbackDict, out string fLoc, out int fCnt);
                sb.AppendLine($"  Localization Active  : locale={aLoc}, entries={aCnt}, sha256={activeSha}");
                sb.AppendLine($"  Localization Fallback: locale={fLoc}, entries={fCnt}, sha256={fallbackSha}");
            }
            catch (Exception ex)
            {
                sb.AppendLine($"  Localization Digests : ERROR({ex.Message})");
            }

            // 9. 补丁命中计数确认（防内联静默失效）
            sb.AppendLine("--- 9. Hook Hit Counts ---");
            foreach (KeyValuePair<string, long> kvp in s_HookHits.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                sb.AppendLine($"  {kvp.Key,-46}: {kvp.Value}");
            }

            sb.Append("==================================================================");
            Mod.Logger.Info(sb.ToString());
        }

        private static string FormatMs(double ms)
        {
            return ms.ToString("F2", CultureInfo.InvariantCulture) + " ms";
        }

        private static string FormatTopMap(IEnumerable<KeyValuePair<string, int>> map, int limit)
        {
            return string.Join(
                ", ",
                map.OrderByDescending(kv => kv.Value)
                   .ThenBy(kv => kv.Key, StringComparer.Ordinal)
                   .Take(limit)
                   .Select(kv => kv.Key + "=" + kv.Value.ToString(CultureInfo.InvariantCulture)));
        }

        #endregion

        #region HarmonyPatches

        // --- 1. ParadoxModsDataSource.Populate ---

        private static void Populate_Prefix(ParadoxModsDataSource __instance, out long __state)
        {
            Hit("ParadoxModsDataSource.Populate");
            EnsureSubscribed(__instance);

            GameManager gm = GameManager.instance;
            if (s_BootPath == "Unknown")
            {
                bool isEarly = !object.ReferenceEquals(gm, null) && gm.state < GameManager.State.BootingPrefabs;
                s_BootPath = isEarly ? "LatePreload" : "Defer";
            }

            string stateStr = !object.ReferenceEquals(gm, null) ? gm.state.ToString() : "<null>";
            s_PopulateThreadInfo = $"isMain={MainThreadDispatcher.isMainThread}, culture={CultureInfo.CurrentCulture.Name}, state={stateStr}";
            Mod.Logger.Info($"[M0] ParadoxModsDataSource.Populate 入口: path={s_BootPath}, {s_PopulateThreadInfo}");
            __state = Stopwatch.GetTimestamp();
        }

        private static void Populate_Postfix(Task __result, long __state)
        {
            if (__state == 0)
            {
                return;
            }

            if (__result == null || __result.IsCompleted)
            {
                s_PopulateStat.Add(Math.Max(0, Stopwatch.GetTimestamp() - __state));
                return;
            }

            long startTs = __state;
            __result.ContinueWith(
                _ => s_PopulateStat.Add(Math.Max(0, Stopwatch.GetTimestamp() - startTs)),
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }

        private static Exception Populate_Finalizer(long __state, Exception __exception)
        {
            // 仅在同步抛出异常（未进入 Postfix）时补记耗时；正常异步返回由 Populate_Postfix 的 ContinueWith 记录完整时长
            if (__exception != null && __state != 0)
            {
                s_PopulateStat.Add(Math.Max(0, Stopwatch.GetTimestamp() - __state));
            }
            return __exception;
        }

        // --- 2. FileSystemDataSource.PopulateFromPackage ---

        private static void PopulateFromPackage_Prefix(
            FileSystemDataSource __instance,
            bool warnCollision,
            bool priorityData,
            Colossal.Hash128 packageGuid,
            long offset,
            List<(Type, Identifier)> newData,
            int relativePathStartOverride,
            out PackageScope __state)
        {
            Hit("FileSystemDataSource.PopulateFromPackage");
            MarkActiveWorkFrame();

            if (Interlocked.CompareExchange(ref s_PackageThreadLogged, 1, 0) == 0)
            {
                s_PackageThreadInfo = $"isMain={MainThreadDispatcher.isMainThread}, culture={CultureInfo.CurrentCulture.Name}";
                Mod.Logger.Info($"[M0] PopulateFromPackage 首次进入: {s_PackageThreadInfo}");
            }

            string pkgPath = null;
            ConcurrentDictionary<Colossal.Hash128, FileSystemDataSource.EntryInfo> map = GetGuidMap(__instance);
            if (map != null && map.TryGetValue(packageGuid, out FileSystemDataSource.EntryInfo fi))
            {
                pkgPath = fi?.path;
                if (__instance is ParadoxModsDataSource)
                {
                    // 包条目已于 AddEntry L873 先于子条目入库：在此登记既保证包先于子条目的真实注册序，
                    // 又避免 PopulateFromPackage 抛 CorruptedCokException 时 AddEntry13_Postfix 不执行导致漏记
                    RecordPdxRegistrationOrder(packageGuid);
                }
            }

            bool isTopLevelPdx = __instance is ParadoxModsDataSource && offset == 0 && newData == null;
            PackageScope scope = new PackageScope
            {
                StartTimestamp = Stopwatch.GetTimestamp(),
                PackageGuid = packageGuid,
                PackagePath = pkgPath,
                WarnCollision = warnCollision,
                PriorityData = priorityData,
                BaseOffset = offset,
                RelativePathStartOverride = relativePathStartOverride,
                IsTopLevelParadoxMods = isTopLevelPdx,
                RecordedCalls = (s_ShadowValidation && isTopLevelPdx) ? new List<CapturedAddEntryCall>() : null
            };

            if (t_PackageStack == null)
            {
                t_PackageStack = new List<PackageScope>(4);
            }
            t_PackageStack.Add(scope);
            __state = scope;
        }

        private static Exception PopulateFromPackage_Finalizer(
            FileSystemDataSource __instance,
            PackageScope __state,
            Exception __exception)
        {
            long now = Stopwatch.GetTimestamp();
            if (__state != null)
            {
                if (t_PackageStack != null && t_PackageStack.Count > 0 && object.ReferenceEquals(t_PackageStack[t_PackageStack.Count - 1], __state))
                {
                    t_PackageStack.RemoveAt(t_PackageStack.Count - 1);
                }

                long totalTicks = Math.Max(0, now - __state.StartTimestamp);
                long childAddTicks = __state.ChildAddEntryTicks;
                long pureIoZipTicks = Math.Max(0, totalTicks - childAddTicks);

                s_PopulatePkgTotalStat.Add(totalTicks);
                s_PopulatePkgChildAddEntryStat.Add(childAddTicks);
                s_PopulatePkgPureIoZipStat.Add(pureIoZipTicks);

                PackageRecord record = new PackageRecord
                {
                    PackagePath = __state.PackagePath ?? __state.PackageGuid.ToString(),
                    TotalTicks = totalTicks,
                    ChildAddEntryTicks = childAddTicks,
                    PureIoZipTicks = pureIoZipTicks,
                    AddedEntryCount = __state.AddedEntryCount,
                    AddedExtensionSummary = FormatTopMap(__state.AddedExtensions, 6)
                };

                if (s_ShadowValidation && __exception == null && __state.IsTopLevelParadoxMods)
                {
                    RunShadowM2Validation(__instance, __state, record);
                }

                s_PackageRecords.Enqueue(record);
            }

            return __exception;
        }

        // --- 3. FileSystemDataSource.AddEntry (13p) ---

        private static void AddEntry13_Prefix(
            FileSystemDataSource __instance,
            DataSourceModification modification,
            bool warnCollision,
            string path,
            Type type,
            long size,
            long offset,
            bool priorityData,
            Colossal.Hash128 guid,
            Colossal.Hash128 package,
            string packageEntryName,
            bool fromCache,
            List<(Type, Identifier)> newData,
            int relativePathStartOverride,
            out AddEntryState __state)
        {
            Hit("FileSystemDataSource.AddEntry(13p)");

            ExistsWriteState writeState = null;
            if (s_ShadowValidation && __instance != null)
            {
                writeState = s_ExistsWriteStates.GetOrCreateValue(__instance);
                Interlocked.Increment(ref writeState.InFlightWrites);
            }

            PackageScope parentPkg = (t_PackageStack != null && t_PackageStack.Count > 0) ? t_PackageStack[t_PackageStack.Count - 1] : null;
            bool isDirectChild = false;
            if (parentPkg != null)
            {
                parentPkg.ActiveAddEntryDepth++;
                if (parentPkg.ActiveAddEntryDepth == 1)
                {
                    isDirectChild = true;
                    parentPkg.AddedEntryCount++;
                    string ext = packageEntryName != null ? Path.GetExtension(packageEntryName) : Path.GetExtension(path);
                    if (string.IsNullOrEmpty(ext))
                    {
                        ext = "<none>";
                    }
                    parentPkg.AddedExtensions[ext] = parentPkg.AddedExtensions.TryGetValue(ext, out int cnt) ? cnt + 1 : 1;

                    if (parentPkg.RecordedCalls != null)
                    {
                        parentPkg.RecordedCalls.Add(new CapturedAddEntryCall
                        {
                            Modification = modification,
                            WarnCollision = warnCollision,
                            Path = path,
                            Type = type,
                            Size = size,
                            Offset = offset,
                            PriorityData = priorityData,
                            Guid = guid,
                            Package = package,
                            PackageEntryName = packageEntryName,
                            FromCache = fromCache,
                            RelativePathStartOverride = relativePathStartOverride
                        });
                    }
                }
            }

            __state = new AddEntryState
            {
                StartTimestamp = Stopwatch.GetTimestamp(),
                ParentPackage = parentPkg,
                IsDirectPackageChild = isDirectChild,
                WriteState = writeState,
                InputGuid = guid
            };
        }

        private static void AddEntry13_Postfix(
            FileSystemDataSource __instance,
            Identifier __result)
        {
            if (__instance is ParadoxModsDataSource pdxDs)
            {
                Colossal.Hash128 registeredGuid = __result.guid;
                if (registeredGuid.isValid)
                {
                    RecordPdxRegistrationOrder(registeredGuid);

                    if (s_ShadowValidation)
                    {
                        M2bShadowCollector collector = t_M2bCollector;
                        if (collector != null && !collector.Tainted && object.ReferenceEquals(collector.DataSource, pdxDs))
                        {
                            collector.CollectedGuids.Add(registeredGuid);
                        }
                    }
                }
            }
        }

        private static Exception AddEntry13_Finalizer(
            FileSystemDataSource __instance,
            AddEntryState __state,
            Exception __exception)
        {
            if (__state.StartTimestamp != 0)
            {
                long elapsed = Math.Max(0, Stopwatch.GetTimestamp() - __state.StartTimestamp);
                s_AddEntry13Stat.Add(elapsed);

                if (__state.ParentPackage != null)
                {
                    if (__state.IsDirectPackageChild)
                    {
                        __state.ParentPackage.ChildAddEntryTicks += elapsed;
                    }
                    __state.ParentPackage.ActiveAddEntryDepth--;
                }
            }

            if (__state.WriteState != null)
            {
                Interlocked.Increment(ref __state.WriteState.Version);
                Interlocked.Decrement(ref __state.WriteState.InFlightWrites);
            }

            if (__exception != null && __instance is ParadoxModsDataSource pdxDs)
            {
                // 若 AddEntry 已完成 L873 入库但后续 onModified 抛异常，确保注册序仍与 m_GuidToPhysicalData 保持同步
                if (__state.InputGuid.isValid)
                {
                    ConcurrentDictionary<Colossal.Hash128, FileSystemDataSource.EntryInfo> map = GetGuidMap(pdxDs);
                    if (map != null && map.ContainsKey(__state.InputGuid))
                    {
                        RecordPdxRegistrationOrder(__state.InputGuid);
                    }
                }

                if (s_ShadowValidation)
                {
                    M2bShadowCollector collector = t_M2bCollector;
                    if (collector != null && object.ReferenceEquals(collector.DataSource, pdxDs))
                    {
                        collector.Tainted = true;
                    }
                }
            }

            return __exception;
        }

        // --- 4. FileSystemDataSource.PopulateFromDirectory ---

        private static void PopulateFromDirectory_Prefix(
            FileSystemDataSource __instance,
            string root,
            bool priorityData,
            out long __state)
        {
            Hit("FileSystemDataSource.PopulateFromDirectory");
            MarkActiveWorkFrame();

            if (__instance is ParadoxModsDataSource pdxDs)
            {
                EnsureSubscribed(pdxDs);

                if (s_ShadowValidation)
                {
                    if (priorityData)
                    {
                        M2bShadowCollector collector = t_M2bCollector;
                        if (collector == null)
                        {
                            collector = new M2bShadowCollector();
                            t_M2bCollector = collector;
                        }
                        collector.Reset(pdxDs, root);
                    }
                    else
                    {
                        M2bShadowCollector collector = t_M2bCollector;
                        if (collector == null
                            || !object.ReferenceEquals(collector.DataSource, pdxDs)
                            || !string.Equals(collector.RootPath, root, StringComparison.Ordinal))
                        {
                            if (collector != null)
                            {
                                collector.Tainted = true;
                            }
                        }
                    }
                }
            }

            __state = Stopwatch.GetTimestamp();
        }

        private static void PopulateFromDirectory_Postfix(
            FileSystemDataSource __instance,
            string root,
            bool priorityData)
        {
            if (!s_ShadowValidation || priorityData || !(__instance is ParadoxModsDataSource pdxDs))
            {
                return;
            }

            ConcurrentDictionary<Colossal.Hash128, FileSystemDataSource.EntryInfo> map = GetGuidMap(pdxDs);
            if (map == null || string.IsNullOrEmpty(root))
            {
                return;
            }

            string prefix = root + "/";
            long scanStart = Stopwatch.GetTimestamp();
            HashSet<Colossal.Hash128> vanillaMatched = new HashSet<Colossal.Hash128>();
            foreach (KeyValuePair<Colossal.Hash128, FileSystemDataSource.EntryInfo> entry in map)
            {
                if (entry.Value != null && entry.Value.path != null && entry.Value.path.StartsWith(prefix))
                {
                    vanillaMatched.Add(entry.Key);
                }
            }
            s_ShadowM2bFullScanStat.Add(Stopwatch.GetTimestamp() - scanStart);

            M2bShadowCollector collector = t_M2bCollector;
            if (collector == null
                || collector.Tainted
                || !object.ReferenceEquals(collector.DataSource, pdxDs)
                || !string.Equals(collector.RootPath, root, StringComparison.Ordinal))
            {
                Interlocked.Increment(ref s_ShadowM2bTaintedSkips);
                collector?.Clear();
                return;
            }

            HashSet<Colossal.Hash128> shadowMatched = new HashSet<Colossal.Hash128>();
            foreach (Colossal.Hash128 guid in collector.CollectedGuids)
            {
                if (map.TryGetValue(guid, out FileSystemDataSource.EntryInfo info)
                    && info != null
                    && info.path != null
                    && info.path.StartsWith(prefix))
                {
                    shadowMatched.Add(guid);
                }
            }

            Interlocked.Increment(ref s_ShadowM2bChecked);
            if (!vanillaMatched.SetEquals(shadowMatched))
            {
                Interlocked.Increment(ref s_ShadowM2bMismatches);
                Mod.Logger.Warn(
                    $"[M0][Shadow:M2b] 条目收集集合不一致! root='{root}', vanilla={vanillaMatched.Count}, shadow={shadowMatched.Count}");
            }

            collector.Clear();
        }

        private static Exception PopulateFromDirectory_Finalizer(
            FileSystemDataSource __instance,
            long __state,
            Exception __exception)
        {
            if (__state != 0)
            {
                long elapsed = Math.Max(0, Stopwatch.GetTimestamp() - __state);
                if (__instance is ParadoxModsDataSource)
                {
                    s_PopulateDirPdxStat.Add(elapsed);
                }
                else
                {
                    s_PopulateDirOtherStat.Add(elapsed);
                }
            }

            if (__exception != null && s_ShadowValidation && __instance is ParadoxModsDataSource pdxDs)
            {
                M2bShadowCollector collector = t_M2bCollector;
                if (collector != null && object.ReferenceEquals(collector.DataSource, pdxDs))
                {
                    collector.Tainted = true;
                }
            }

            return __exception;
        }

        // --- 5. FileSystemDataSource.Exists ---

        private static void Exists_Prefix(
            FileSystemDataSource __instance,
            Type type,
            out ExistsCallState __state)
        {
            Hit("FileSystemDataSource.Exists");
            ExistsWriteState writeState = null;
            long versionBefore = 0;
            bool hadInFlight = false;
            if (s_ShadowValidation && __instance != null && type == typeof(ExecutableAsset))
            {
                writeState = s_ExistsWriteStates.GetOrCreateValue(__instance);
                hadInFlight = Volatile.Read(ref writeState.InFlightWrites) > 0;
                versionBefore = Volatile.Read(ref writeState.Version);
            }

            __state = new ExistsCallState
            {
                StartTimestamp = Stopwatch.GetTimestamp(),
                WriteState = writeState,
                VersionBefore = versionBefore,
                HadInFlightBefore = hadInFlight
            };
        }

        private static void Exists_Postfix(
            FileSystemDataSource __instance,
            AssetDataPath path,
            Type type,
            ref Colossal.Hash128 guid,
            bool __result,
            ExistsCallState __state)
        {
            if (s_ShadowValidation && type == typeof(ExecutableAsset))
            {
                if (__state.WriteState == null)
                {
                    return;
                }

                if (__state.HadInFlightBefore
                    || Volatile.Read(ref __state.WriteState.InFlightWrites) > 0
                    || Volatile.Read(ref __state.WriteState.Version) != __state.VersionBefore)
                {
                    // 原版 Exists 执行期间发生并发写：跳过本轮影子比对防误报
                    Interlocked.Increment(ref s_ShadowM3InFlightSkips);
                    return;
                }

                VerifyExistsShadow(__instance, path, type, __result, guid, __state.VersionBefore);
            }
        }

        private static Exception Exists_Finalizer(Type type, ExistsCallState __state, Exception __exception)
        {
            if (__state.StartTimestamp != 0)
            {
                long elapsed = Math.Max(0, Stopwatch.GetTimestamp() - __state.StartTimestamp);
                if (type == typeof(ExecutableAsset))
                {
                    s_ExistsExecTotalStat.Add(elapsed);
                    if (t_RegisterModsDepth > 0)
                    {
                        t_RegisterModsExistsCount++;
                        t_RegisterModsExistsTicks += elapsed;
                    }
                }
                else
                {
                    s_ExistsOtherStat.Add(elapsed);
                }
            }
            return __exception;
        }

        // --- 6–8. FileSystemDataSource 写入失效点（Delete / DeleteCache / Dispose） ---

        private static void Delete4_Prefix(FileSystemDataSource __instance, Colossal.Hash128 guid, out ExistsWriteState __state)
        {
            Hit("FileSystemDataSource.Delete(4p)");
            __state = null;
            if (s_ShadowValidation && __instance != null)
            {
                __state = s_ExistsWriteStates.GetOrCreateValue(__instance);
                Interlocked.Increment(ref __state.InFlightWrites);
            }

            if (__instance is ParadoxModsDataSource)
            {
                lock (s_RegOrderLock)
                {
                    if (s_PdxRegisteredNodes.TryGetValue(guid, out LinkedListNode<Colossal.Hash128> node))
                    {
                        s_PdxRegistrationOrder.Remove(node);
                        s_PdxRegisteredNodes.Remove(guid);
                    }
                }
            }
        }

        private static Exception Delete4_Finalizer(ExistsWriteState __state, Exception __exception)
        {
            if (__state != null)
            {
                Interlocked.Increment(ref __state.Version);
                Interlocked.Decrement(ref __state.InFlightWrites);
            }
            return __exception;
        }

        private static void DeleteCache_Prefix(FileSystemDataSource __instance, out ExistsWriteState __state)
        {
            Hit("FileSystemDataSource.DeleteCache");
            __state = null;
            if (s_ShadowValidation && __instance != null)
            {
                __state = s_ExistsWriteStates.GetOrCreateValue(__instance);
                Interlocked.Increment(ref __state.InFlightWrites);
            }

            if (__instance is ParadoxModsDataSource)
            {
                lock (s_RegOrderLock)
                {
                    s_PdxRegisteredNodes.Clear();
                    s_PdxRegistrationOrder.Clear();
                }
            }
        }

        private static Exception DeleteCache_Finalizer(ExistsWriteState __state, Exception __exception)
        {
            if (__state != null)
            {
                Interlocked.Increment(ref __state.Version);
                Interlocked.Decrement(ref __state.InFlightWrites);
            }
            return __exception;
        }

        private static void DisposeDs_Prefix(FileSystemDataSource __instance, out ExistsWriteState __state)
        {
            Hit("FileSystemDataSource.Dispose");
            __state = null;
            if (s_ShadowValidation && __instance != null)
            {
                __state = s_ExistsWriteStates.GetOrCreateValue(__instance);
                Interlocked.Increment(ref __state.InFlightWrites);
            }

            if (__instance is ParadoxModsDataSource)
            {
                lock (s_RegOrderLock)
                {
                    s_PdxRegisteredNodes.Clear();
                    s_PdxRegistrationOrder.Clear();
                }
            }
        }

        private static Exception DisposeDs_Finalizer(ExistsWriteState __state, Exception __exception)
        {
            if (__state != null)
            {
                Interlocked.Increment(ref __state.Version);
                Interlocked.Decrement(ref __state.InFlightWrites);
            }
            return __exception;
        }

        // --- 9. FileSystemDataSource.DeleteEntry (3p) ---

        private static void DeleteEntry3_Prefix(FileSystemDataSource __instance, out long __state)
        {
            Hit("FileSystemDataSource.DeleteEntry(3p)");
            if (__instance is ParadoxModsDataSource)
            {
                MarkActiveWorkFrame();
            }
            __state = Stopwatch.GetTimestamp();
        }

        private static Exception DeleteEntry3_Finalizer(FileSystemDataSource __instance, long __state, Exception __exception)
        {
            if (__state != 0)
            {
                long elapsed = Math.Max(0, Stopwatch.GetTimestamp() - __state);
                if (__instance is ParadoxModsDataSource)
                {
                    s_DeleteEntry3PdxStat.Add(elapsed);
                }
                else
                {
                    s_DeleteEntry3OtherStat.Add(elapsed);
                }
            }
            return __exception;
        }

        // --- 10, 12, 13. FileSystemDataSource.IsPersistent + 调用方范围计数 ---

        private static void IsPersistent_Prefix(out long __state)
        {
            Hit("FileSystemDataSource.IsPersistent");
            __state = Stopwatch.GetTimestamp();
        }

        private static Exception IsPersistent_Finalizer(FileSystemDataSource __instance, long __state, Exception __exception)
        {
            if (__state != 0)
            {
                long elapsed = Math.Max(0, Stopwatch.GetTimestamp() - __state);
                if (__instance is ParadoxModsDataSource)
                {
                    s_IsPersistentPdxTotalStat.Add(elapsed);

                    if (t_PackageStack != null && t_PackageStack.Count > 0)
                    {
                        s_IsPersistentPdxInPkgStat.Add(elapsed);
                    }

                    if (t_LocaleTransientDepth > 0)
                    {
                        s_IsPersistentPdxLocaleTransientStat.Add(elapsed);
                    }
                    else if (t_AddOrUpdateUriDepth > 0)
                    {
                        s_IsPersistentPdxAddOrUpdateUriStat.Add(elapsed);
                    }
                    else
                    {
                        s_IsPersistentPdxOtherStat.Add(elapsed);
                    }
                }
                else
                {
                    s_IsPersistentOtherDsStat.Add(elapsed);
                }
            }

            return __exception;
        }

        private static void PdxAddOrUpdateUri_Prefix()
        {
            Hit("AssetDatabase<ParadoxMods>.AddOrUpdateUri");
            t_AddOrUpdateUriDepth++;
        }

        private static Exception PdxAddOrUpdateUri_Finalizer(Exception __exception)
        {
            if (t_AddOrUpdateUriDepth > 0)
            {
                t_AddOrUpdateUriDepth--;
            }
            return __exception;
        }

        private static void LocaleTransient_Prefix()
        {
            Hit("LocaleAsset.get_transient");
            t_LocaleTransientDepth++;
        }

        private static Exception LocaleTransient_Finalizer(Exception __exception)
        {
            if (t_LocaleTransientDepth > 0)
            {
                t_LocaleTransientDepth--;
            }
            return __exception;
        }

        // --- 11, 14, 15. AssetDatabase<ParadoxMods>.UpdateEntry + LocaleAsset.ReadHeader / PostCreate ---

        private static void PdxUpdateEntry_Prefix(
            AssetDatabase<ParadoxMods> __instance,
            Type type,
            Identifier id,
            DataSourceModification modification,
            out PdxUpdateEntryState __state)
        {
            Hit("AssetDatabase<ParadoxMods>.UpdateEntry");

            LocaleAsset existingLocale = null;
            if (__instance != null
                && (modification == DataSourceModification.Added
                    || modification == DataSourceModification.Modified
                    || (modification == DataSourceModification.ModifiedFromDatabase && type != typeof(SettingAsset))))
            {
                if (__instance.TryGetAsset(id.guid, out IAssetData existingAsset) && existingAsset is LocaleAsset localeAsset)
                {
                    existingLocale = localeAsset;
                    Interlocked.Increment(ref s_ExistingLocaleUpdateEntryHits);
                }
            }

            LocaleAsset prevTarget = t_ExistingLocaleUpdateTarget;
            int prevRan = t_ExistingLocalePostCreateRan;
            if (existingLocale != null)
            {
                t_ExistingLocaleUpdateTarget = existingLocale;
                t_ExistingLocalePostCreateRan = 0;
            }

            __state = new PdxUpdateEntryState
            {
                StartTimestamp = Stopwatch.GetTimestamp(),
                TrackedLocale = existingLocale,
                PreviousTrackedLocale = prevTarget,
                PreviousPostCreateRan = prevRan
            };
        }

        private static Exception PdxUpdateEntry_Finalizer(PdxUpdateEntryState __state, Exception __exception)
        {
            if (__state.StartTimestamp != 0)
            {
                s_PdxUpdateEntryStat.Add(Math.Max(0, Stopwatch.GetTimestamp() - __state.StartTimestamp));
            }

            if (__state.TrackedLocale != null)
            {
                int ran = t_ExistingLocalePostCreateRan;
                t_ExistingLocaleUpdateTarget = __state.PreviousTrackedLocale;
                t_ExistingLocalePostCreateRan = __state.PreviousPostCreateRan;

                if (__exception == null && ran == 0)
                {
                    Interlocked.Increment(ref s_ExistingLocalePostCreateSkipped);
                    Mod.Logger.Warn(
                        $"[M0] 断言失败：AssetDatabase<ParadoxMods>.UpdateEntry 已存在 LocaleAsset 分支未执行 PostCreate()! guid={__state.TrackedLocale.id.guid}");
                }
            }

            return __exception;
        }

        private static void LocalePostCreate_Prefix(LocaleAsset __instance, out LocalePostCreateState __state)
        {
            Hit("LocaleAsset.PostCreate");
            bool isExistingBranch = t_ExistingLocaleUpdateTarget != null
                && object.ReferenceEquals(__instance, t_ExistingLocaleUpdateTarget);

            if (isExistingBranch)
            {
                t_ExistingLocalePostCreateDepth++;
            }

            __state = new LocalePostCreateState
            {
                StartTimestamp = Stopwatch.GetTimestamp(),
                IsExistingBranch = isExistingBranch
            };
        }

        private static void LocalePostCreate_Postfix(LocaleAsset __instance, bool __runOriginal)
        {
            // 无论其他 Prefix（如 Phase 1 M2c）排在本探针之前还是之后，只要 __runOriginal 为 false 即被跳过，
            // 严禁在 Prefix 中提前递增命中计数导致漏报跳过
            if (__runOriginal
                && t_ExistingLocaleUpdateTarget != null
                && object.ReferenceEquals(__instance, t_ExistingLocaleUpdateTarget))
            {
                Interlocked.Increment(ref s_ExistingLocalePostCreateHits);
                t_ExistingLocalePostCreateRan++;
            }
        }

        private static Exception LocalePostCreate_Finalizer(LocaleAsset __instance, LocalePostCreateState __state, Exception __exception)
        {
            if (__state.StartTimestamp != 0)
            {
                s_LocalePostCreateStat.Add(Math.Max(0, Stopwatch.GetTimestamp() - __state.StartTimestamp));
            }

            if (__state.IsExistingBranch && t_ExistingLocalePostCreateDepth > 0)
            {
                t_ExistingLocalePostCreateDepth--;
            }

            // 若原方法已进入但内部抛出异常（未到 Postfix），不误判为被 Prefix 跳过
            if (__exception != null
                && __state.IsExistingBranch
                && t_ExistingLocaleUpdateTarget != null
                && object.ReferenceEquals(__instance, t_ExistingLocaleUpdateTarget))
            {
                t_ExistingLocalePostCreateRan++;
            }

            return __exception;
        }

        private static void LocaleReadHeader_Prefix(LocaleAsset __instance, out long __state)
        {
            Hit("LocaleAsset.ReadHeader");
            if (t_ExistingLocalePostCreateDepth > 0
                && t_ExistingLocaleUpdateTarget != null
                && object.ReferenceEquals(__instance, t_ExistingLocaleUpdateTarget))
            {
                Interlocked.Increment(ref s_ExistingLocaleReadHeaderHits);
            }
            __state = Stopwatch.GetTimestamp();
        }

        private static Exception LocaleReadHeader_Finalizer(long __state, Exception __exception)
        {
            if (__state != 0)
            {
                s_LocaleReadHeaderStat.Add(Math.Max(0, Stopwatch.GetTimestamp() - __state));
            }
            return __exception;
        }

        // --- 16–20. 本地化链路探针与 M2c 影子校验 ---

        private static void LocUpdateSource_Prefix(out long __state)
        {
            Hit("LocalizationManager.UpdateSource");
            __state = Stopwatch.GetTimestamp();
        }

        private static Exception LocUpdateSource_Finalizer(long __state, Exception __exception)
        {
            if (__state != 0)
            {
                s_LocUpdateSourceStat.Add(Math.Max(0, Stopwatch.GetTimestamp() - __state));
            }
            return __exception;
        }

        private static void LocAddSourceInternal_Prefix(
            LocalizationManager __instance,
            string localeId,
            IDictionarySource source,
            out AddSourceState __state)
        {
            Hit("LocalizationManager.AddSourceInternal");

            int category = 2; // 0=active, 1=fallback, 2=other
            int beforeActiveCount = 0;
            bool armedShadow = false;
            LocalizationDictionary prevFallback = null;
            LocalizationDictionary prevActive = null;
            HashSet<string> prevKeys = null;
            HashSet<string> predictedKeys = null;

            if (__instance != null && localeId != null)
            {
                LocalizationDictionary activeDict = __instance.activeDictionary;
                LocalizationDictionary fallbackDict = s_LmFallbackDictField?.GetValue(__instance) as LocalizationDictionary;

                if (activeDict != null && localeId == activeDict.localeID)
                {
                    category = 0;
                }
                else if (fallbackDict != null && localeId == fallbackDict.localeID)
                {
                    category = 1;

                    // M2c 影子校验：通过 LocalizationDictionary.Add Postfix 监听本次 LoadLocaleSource 实际写入回退词典的键，
                    // 绝不在 Prefix 中二次调用 source.ReadEntries（防双重 IO、防污染计时、防破坏非幂等源）
                    if (s_ShadowValidation
                        && source != null
                        && activeDict != null
                        && !object.ReferenceEquals(activeDict, fallbackDict)
                        && IsNewLocaleSource(__instance, localeId, source))
                    {
                        beforeActiveCount = activeDict.entryCount;
                        prevFallback = t_ShadowM2cFallbackDict;
                        prevActive = t_ShadowM2cActiveDict;
                        prevKeys = t_ShadowM2cPredictedKeys;

                        predictedKeys = new HashSet<string>(StringComparer.Ordinal);
                        t_ShadowM2cFallbackDict = fallbackDict;
                        t_ShadowM2cActiveDict = activeDict;
                        t_ShadowM2cPredictedKeys = predictedKeys;
                        armedShadow = true;
                    }
                }
            }

            __state = new AddSourceState
            {
                StartTimestamp = Stopwatch.GetTimestamp(),
                Category = category,
                BeforeActiveCount = beforeActiveCount,
                ArmedShadow = armedShadow,
                PredictedNewKeys = predictedKeys,
                PrevShadowFallbackDict = prevFallback,
                PrevShadowActiveDict = prevActive,
                PrevShadowPredictedKeys = prevKeys
            };
        }

        private static void LocDictAdd_Postfix(LocalizationDictionary __instance, string entryID)
        {
            // 仅在 ShadowValidation 武装且写入目标正是当前回退词典时记录：此时处于 LoadLocaleSource 阶段，
            // activeDict 尚未执行 MergeFrom，故 ContainsID 精确反映合并前状态
            if (t_ShadowM2cFallbackDict != null
                && object.ReferenceEquals(__instance, t_ShadowM2cFallbackDict)
                && t_ShadowM2cActiveDict != null
                && t_ShadowM2cPredictedKeys != null)
            {
                Hit("LocalizationDictionary.Add(Shadow)");
                if (!t_ShadowM2cActiveDict.ContainsID(entryID))
                {
                    t_ShadowM2cPredictedKeys.Add(entryID);
                }
            }
        }

        private static void LocAddSourceInternal_Postfix(
            LocalizationManager __instance,
            string localeId,
            ref AddSourceState __state)
        {
            if (!__state.ArmedShadow || __state.PredictedNewKeys == null || __instance == null)
            {
                return;
            }

            // 在运行额外影子 MergeFrom 之前截取原方法结束时间戳，避免影子开销污染 AddSourceInternal 计时
            __state.EndTimestamp = Stopwatch.GetTimestamp();

            // 立即恢复线程静态捕获槽（避免后续或重入被误捕获）
            RestoreM2cShadowState(ref __state);

            LocalizationDictionary activeDict = __instance.activeDictionary;
            LocalizationDictionary fallbackDict = s_LmFallbackDictField?.GetValue(__instance) as LocalizationDictionary;
            if (activeDict == null || fallbackDict == null)
            {
                return;
            }

            Interlocked.Increment(ref s_ShadowM2cChecked);

            int actualDelta = activeDict.entryCount - __state.BeforeActiveCount;
            bool ok = actualDelta == __state.PredictedNewKeys.Count;
            string detail = null;

            if (!ok)
            {
                detail = $"deltaMismatch(actual={actualDelta}, predicted={__state.PredictedNewKeys.Count})";
            }
            else
            {
                foreach (string key in __state.PredictedNewKeys)
                {
                    if (!activeDict.TryGetValue(key, out string activeVal)
                        || !fallbackDict.TryGetValue(key, out string fallbackVal)
                        || !string.Equals(activeVal, fallbackVal, StringComparison.Ordinal))
                    {
                        ok = false;
                        detail = $"valueMismatch(key='{key}')";
                        break;
                    }
                }
            }

            // 按 0.2 要求：再在真实活跃词典上执行一次原版 MergeFrom(F, fallback: true) 并验证 entryCount 增量恒为 0
            // 抑制自身 MergeFrom 计时探针，避免双计 MergeFrom 次数与耗时
            int preExtraMerge = activeDict.entryCount;
            t_SuppressProbeMergeFrom++;
            try
            {
                activeDict.MergeFrom(fallbackDict, fallback: true);
            }
            finally
            {
                t_SuppressProbeMergeFrom--;
            }
            int extraMergeDelta = activeDict.entryCount - preExtraMerge;
            if (extraMergeDelta != 0)
            {
                ok = false;
                detail = (detail != null ? detail + "; " : string.Empty) + $"extraMergeDelta={extraMergeDelta}";
            }

            if (!ok)
            {
                Interlocked.Increment(ref s_ShadowM2cMismatches);
                Mod.Logger.Warn($"[M0][Shadow:M2c] 增量回退合并影子校验不一致! locale={localeId}, {detail}");
            }
        }

        private static Exception LocAddSourceInternal_Finalizer(ref AddSourceState __state, Exception __exception)
        {
            if (__state.ArmedShadow)
            {
                RestoreM2cShadowState(ref __state);
            }

            if (__state.StartTimestamp != 0)
            {
                long endTs = __state.EndTimestamp != 0 ? __state.EndTimestamp : Stopwatch.GetTimestamp();
                long elapsed = Math.Max(0, endTs - __state.StartTimestamp);
                s_LocAddSourceTotalStat.Add(elapsed);
                switch (__state.Category)
                {
                    case 0:
                        s_LocAddSourceActiveStat.Add(elapsed);
                        break;
                    case 1:
                        s_LocAddSourceFallbackStat.Add(elapsed);
                        break;
                    default:
                        s_LocAddSourceOtherStat.Add(elapsed);
                        break;
                }
            }
            return __exception;
        }

        private static void RestoreM2cShadowState(ref AddSourceState state)
        {
            t_ShadowM2cFallbackDict = state.PrevShadowFallbackDict;
            t_ShadowM2cActiveDict = state.PrevShadowActiveDict;
            t_ShadowM2cPredictedKeys = state.PrevShadowPredictedKeys;
            state.ArmedShadow = false;
        }

        private static bool IsNewLocaleSource(LocalizationManager lm, string localeId, IDictionarySource source)
        {
            if (s_LmLocaleInfosField == null || s_LocaleInfoSourcesField == null)
            {
                return false;
            }

            IDictionary dict = s_LmLocaleInfosField.GetValue(lm) as IDictionary;
            if (dict == null || !dict.Contains(localeId))
            {
                return false;
            }

            object info = dict[localeId];
            if (info == null)
            {
                return false;
            }

            List<IDictionarySource> sources = s_LocaleInfoSourcesField.GetValue(info) as List<IDictionarySource>;
            return sources != null && !sources.Contains(source);
        }

        private static void LocMergeFrom_Prefix(out long __state)
        {
            if (t_SuppressProbeMergeFrom > 0)
            {
                __state = 0;
                return;
            }
            Hit("LocalizationDictionary.MergeFrom");
            __state = Stopwatch.GetTimestamp();
        }

        private static Exception LocMergeFrom_Finalizer(long __state, Exception __exception)
        {
            if (__state != 0)
            {
                s_LocMergeFromStat.Add(Math.Max(0, Stopwatch.GetTimestamp() - __state));
            }
            return __exception;
        }

        private static void LocNotifyActiveChanged_Prefix(out long __state)
        {
            Hit("LocalizationManager.NotifyActiveDictionaryChanged");
            __state = Stopwatch.GetTimestamp();
        }

        private static Exception LocNotifyActiveChanged_Finalizer(long __state, Exception __exception)
        {
            if (__state != 0)
            {
                s_LocNotifyActiveChangedStat.Add(Math.Max(0, Stopwatch.GetTimestamp() - __state));
            }
            return __exception;
        }

        private static void LocRemoveSource_Prefix(out long __state)
        {
            Hit("LocalizationManager.RemoveSource");
            __state = Stopwatch.GetTimestamp();
        }

        private static Exception LocRemoveSource_Finalizer(long __state, Exception __exception)
        {
            if (__state != 0)
            {
                s_LocRemoveSourceStat.Add(Math.Max(0, Stopwatch.GetTimestamp() - __state));
            }
            return __exception;
        }

        // --- 21–23. PrefabAsset.Load & PrefabSystem.AddPrefab ---

        private static void PrefabLoad1p_Prefix(out long __state)
        {
            Hit("PrefabAsset.Load(1p)");
            MarkActiveWorkFrame();
            __state = Stopwatch.GetTimestamp();
        }

        private static Exception PrefabLoad1p_Finalizer(long __state, Exception __exception)
        {
            if (__state != 0)
            {
                s_PrefabLoad1pStat.Add(Math.Max(0, Stopwatch.GetTimestamp() - __state));
            }
            return __exception;
        }

        private static void PrefabLoad2p_Prefix(out long __state)
        {
            Hit("PrefabAsset.Load(2p)");
            MarkActiveWorkFrame();
            __state = Stopwatch.GetTimestamp();
        }

        private static Exception PrefabLoad2p_Finalizer(long __state, Exception __exception)
        {
            if (__state != 0)
            {
                s_PrefabLoad2pStat.Add(Math.Max(0, Stopwatch.GetTimestamp() - __state));
            }
            return __exception;
        }

        private static void PrefabAdd_Prefix(out long __state)
        {
            Hit("PrefabSystem.AddPrefab");
            MarkActiveWorkFrame();
            __state = Stopwatch.GetTimestamp();
        }

        private static Exception PrefabAdd_Finalizer(long __state, Exception __exception)
        {
            if (__state != 0)
            {
                s_PrefabAddStat.Add(Math.Max(0, Stopwatch.GetTimestamp() - __state));
            }
            return __exception;
        }

        // --- 24–25. MainThreadDispatcher.WaitXFrames & UpdateWaitFrameCount ---

        private static void WaitXFrames_Prefix(int frames, out WaitXFramesState __state)
        {
            Hit("MainThreadDispatcher.WaitXFrames");

            // 红线 1 / 6：入口首行必须判 MainThreadDispatcher.isMainThread，严禁非主线程访问 Unity API
            bool isMain = MainThreadDispatcher.isMainThread;
            StackTrace st = new StackTrace(skipFrames: 0, fNeedFileInfo: false);

            // 首跑额外打印 1 次前 6 帧样本，逐帧同时列出原始 GetMethod() 与 Harmony 还原结果
            if (Interlocked.CompareExchange(ref s_WaitXFramesSampleLogged, 1, 0) == 0)
            {
                LogWaitXFramesStackSample(st, frames, isMain);
            }

            MethodBase callerMethod = IlFingerprint.FindFirstBusinessCaller(
                st,
                s_WaitXFramesMethod,
                typeof(MainThreadDispatcher),
                SelfAssembly);

            string callerTag = ClassifyWaitCaller(callerMethod, isMain);

            if (!isMain)
            {
                Interlocked.Increment(ref s_WaitNonMainThreadCount);
                WaitCallerStat stat = s_WaitCallerStats.GetOrAdd(callerTag, _ => new WaitCallerStat());
                stat.RecordIssued(frames);
                __state = default(WaitXFramesState);
                return;
            }

            int startFrame = Time.frameCount;
            int curVSync = QualitySettings.vSyncCount;
            int curTargetFps = Application.targetFrameRate;
            lock (s_FrameStatsLock)
            {
                s_ObservedVSync = curVSync;
                s_ObservedTargetFps = curTargetFps;
            }

            WaitCallerStat mainStat = s_WaitCallerStats.GetOrAdd(callerTag, _ => new WaitCallerStat());
            mainStat.RecordIssued(frames);

            __state = new WaitXFramesState
            {
                TrackCompletion = true,
                CallerTag = callerTag,
                RequestedFrames = frames,
                StartFrame = startFrame,
                StartTimestamp = Stopwatch.GetTimestamp()
            };
        }

        private static void WaitXFrames_Postfix(Task __result, WaitXFramesState __state)
        {
            if (!__state.TrackCompletion || __result == null)
            {
                return;
            }

            WaitXFramesState captured = __state;
            __result.ContinueWith(
                _ =>
                {
                    long elapsedTicks = Math.Max(0, Stopwatch.GetTimestamp() - captured.StartTimestamp);
                    int elapsedFrames = MainThreadDispatcher.isMainThread
                        ? Math.Max(0, Time.frameCount - captured.StartFrame)
                        : captured.RequestedFrames;

                    if (s_WaitCallerStats.TryGetValue(captured.CallerTag, out WaitCallerStat stat))
                    {
                        stat.RecordCompleted(elapsedFrames, elapsedTicks);
                    }
                },
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }

        private static void LogWaitXFramesStackSample(StackTrace st, int frames, bool isMain)
        {
            try
            {
                int limit = Math.Min(6, st.FrameCount);
                StringBuilder sb = new StringBuilder();
                sb.AppendLine($"[M0] WaitXFrames 首次调用栈样本 (frames={frames}, isMainThread={isMain}, totalFrames={st.FrameCount}):");
                for (int i = 0; i < limit; i++)
                {
                    StackFrame f = st.GetFrame(i);
                    MethodBase raw = null;
                    try
                    {
                        raw = f?.GetMethod();
                    }
                    catch
                    {
                        raw = null;
                    }

                    MethodBase restored = IlFingerprint.TryGetOriginalMethodFromStackframe(f);
                    sb.AppendLine($"  #{i}: raw={IlFingerprint.FormatMethod(raw)} | harmonyRestored={IlFingerprint.FormatMethod(restored)}");
                }
                Mod.Logger.Info(sb.ToString().TrimEnd());
            }
            catch (Exception ex)
            {
                Mod.Logger.Warn($"[M0] 输出 WaitXFrames 栈样本异常: {ex.Message}");
            }
        }

        private static string ClassifyWaitCaller(MethodBase callerMethod, bool isMain)
        {
            string prefix = isMain ? string.Empty : "[NonMainThread] ";
            if (callerMethod == null)
            {
                return prefix + "<unknown>";
            }

            Type decl = callerMethod.DeclaringType;
            if (decl != null)
            {
                if (s_LoadPrefabsStateMachineType != null && decl == s_LoadPrefabsStateMachineType)
                {
                    return prefix + "[M1-Whitelist] GameManager.LoadPrefabs";
                }
                if (s_ActivatePlaysetStateMachineType != null && decl == s_ActivatePlaysetStateMachineType)
                {
                    return prefix + "[M1-Whitelist] GameManager.OnEntryIsInActivePlaysetChanged";
                }
            }

            return prefix + IlFingerprint.FormatMethod(callerMethod);
        }

        private static void UpdateWaitFrameCount_Prefix()
        {
            Hit("MainThreadDispatcher.UpdateWaitFrameCount");
            if (!MainThreadDispatcher.isMainThread)
            {
                return;
            }

            int frame = Time.frameCount;
            long now = Stopwatch.GetTimestamp();
            int curVSync = QualitySettings.vSyncCount;
            int curTargetFps = Application.targetFrameRate;

            GameManager gm = GameManager.instance;
            bool hasGameManager = !object.ReferenceEquals(gm, null);
            GameManager.State state = hasGameManager ? gm.state : default(GameManager.State);
            GameMode mode = hasGameManager ? gm.gameMode : GameMode.Other;

            RecordFrameTick(frame, now, curVSync, curTargetFps, hasGameManager, state, mode);
        }

        /// <summary>
        /// 判定是否处于启动加载阶段（<c>state &lt; WorldReady</c>，排除退出终态 <c>Terminated</c> 与 <c>WorldDisposed</c>）。
        /// </summary>
        private static bool IsBootingState(GameManager.State state)
        {
            return state < GameManager.State.WorldReady
                && state != GameManager.State.Terminated
                && state != GameManager.State.WorldDisposed;
        }

        private static FramePhase ClassifyFramePhase(bool hasGameManager, GameManager.State state, GameMode gameMode)
        {
            if (!hasGameManager)
            {
                return FramePhase.Other;
            }
            if (IsBootingState(state))
            {
                return FramePhase.Booting;
            }
            if (state == GameManager.State.Loading)
            {
                return FramePhase.Loading;
            }
            if (state == GameManager.State.WorldReady && gameMode == GameMode.MainMenu)
            {
                return FramePhase.MainMenu;
            }
            return FramePhase.Other;
        }

        /// <summary>
        /// 记录单帧耗时与阶段性 <c>vSyncCount</c>/<c>targetFrameRate</c>：
        /// 将启动阶段（<c>Booting</c>，拆 Idle/Busy）与过渡阶段（<c>State.Loading</c>）彻底隔离，
        /// 避免进入主菜单时 <c>GameManager.Load</c> L1178 设置 <c>targetFrameRate = 120</c> 覆盖 <c>BootingPrefabs</c> 真实值；
        /// 仅统计连续单帧间隔（<c>frame - s_LastFrameCount == 1</c>），且将跨相位过渡边界帧归入 <c>Loading</c> 而不污染 <c>Idle</c> 统计。
        /// </summary>
        private static void RecordFrameTick(
            int frame,
            long nowTicks,
            int curVSync,
            int curTargetFps,
            bool hasGameManager,
            GameManager.State state,
            GameMode gameMode)
        {
            lock (s_FrameStatsLock)
            {
                if (s_LastFrameCount >= 0 && frame <= s_LastFrameCount)
                {
                    return;
                }

                s_ObservedVSync = curVSync;
                s_ObservedTargetFps = curTargetFps;

                FramePhase currentPhase = ClassifyFramePhase(hasGameManager, state, gameMode);
                if (currentPhase == FramePhase.Booting)
                {
                    s_BootingVSync = curVSync;
                    s_BootingTargetFps = curTargetFps;
                }
                else if (currentPhase == FramePhase.Loading)
                {
                    s_LoadingVSync = curVSync;
                    s_LoadingTargetFps = curTargetFps;
                }

                // 进入过渡：开启新的按次记录（GameManager.Load L1104-L1105 先写 gameMode 再置 State.Loading，此刻 gameMode 即目标模式）
                if (currentPhase == FramePhase.Loading && s_LastFramePhase != FramePhase.Loading)
                {
                    BeginLoadingTransition(frame, nowTicks, gameMode);
                }

                if (s_LastFrameCount >= 0 && frame - s_LastFrameCount == 1)
                {
                    double deltaMs = (nowTicks - s_LastFrameTs) * TicksToMs;
                    if (s_LastFramePhase == FramePhase.Booting && currentPhase == FramePhase.Booting)
                    {
                        bool wasWorkFrame = s_LastWorkFrameCount >= s_LastFrameCount || deltaMs > IdleFrameOutlierMs;
                        if (wasWorkFrame)
                        {
                            s_BootingBusyFrames.Add(deltaMs);
                        }
                        else
                        {
                            s_BootingIdleFrames.Add(deltaMs);
                        }
                    }
                    else if (s_LastFramePhase == FramePhase.Loading || currentPhase == FramePhase.Loading)
                    {
                        s_LoadingFrames.Add(deltaMs);
                        s_CurrentLoadingTransition?.Frames.Add(deltaMs);
                    }
                    else if (s_LastFramePhase == FramePhase.MainMenu && currentPhase == FramePhase.MainMenu)
                    {
                        bool wasWorkFrame = s_LastWorkFrameCount >= s_LastFrameCount || deltaMs > IdleFrameOutlierMs;
                        if (wasWorkFrame)
                        {
                            s_MenuBusyFrames.Add(deltaMs);
                        }
                        else
                        {
                            s_MenuIdleFrames.Add(deltaMs);
                        }
                    }
                }

                // 若本帧在 Tick 前已发生工作（s_LastWorkFrameCount == frame），其耗时已归入上一间隔 [s_LastFrameCount, frame]，
                // 清空防止下一间隔 [frame, frame+1] 被误判为 Busy；Tick 后（WaitXFrames 续体等）触发的工作会重新写入 frame。
                if (s_LastWorkFrameCount <= frame)
                {
                    s_LastWorkFrameCount = -1;
                }

                // 离开过渡：关闭当前按次记录（离开后的首个间隔已按汇总口径计入上方 Loading）
                if (currentPhase != FramePhase.Loading && s_LastFramePhase == FramePhase.Loading)
                {
                    s_CurrentLoadingTransition?.Close(frame, nowTicks, gameMode);
                    s_CurrentLoadingTransition = null;
                }

                s_LastFrameCount = frame;
                s_LastFrameTs = nowTicks;
                s_LastFramePhase = currentPhase;
                s_LastGameMode = gameMode;
            }
        }

        /// <summary>
        /// 开启一次过渡的按次帧统计（须在 <c>s_FrameStatsLock</c> 内调用）。
        /// 起点取进入前最后一次 Tick，使按次帧数与耗时和汇总行的边界口径一致；
        /// 来源为 <c>GameMode.Other</c>（首次 <c>Load</c> 之前）时记为 <c>Boot</c>，与原版 L1190 判定启动过渡的条件一致。
        /// </summary>
        private static void BeginLoadingTransition(int frame, long nowTicks, GameMode targetMode)
        {
            s_LoadingTransitionCount++;
            s_CurrentLoadingTransition = null;
            if (s_LoadingTransitions.Count >= MaxLoadingTransitions)
            {
                return;
            }

            bool hasPreviousTick = s_LastFrameCount >= 0;
            LoadingTransitionRecord record = new LoadingTransitionRecord(
                s_LoadingTransitionCount,
                s_LastGameMode == GameMode.Other ? "Boot" : s_LastGameMode.ToString(),
                targetMode,
                hasPreviousTick ? s_LastFrameCount : frame,
                hasPreviousTick ? s_LastFrameTs : nowTicks);
            s_LoadingTransitions.Add(record);
            s_CurrentLoadingTransition = record;
        }

        // --- 26. ModManager.RegisterMods ---

        private static void RegisterMods_Prefix(out long __state)
        {
            Hit("ModManager.RegisterMods");
            MarkActiveWorkFrame();
            t_RegisterModsDepth++;
            if (t_RegisterModsDepth == 1)
            {
                t_RegisterModsExistsCount = 0;
                t_RegisterModsExistsTicks = 0;
            }
            __state = Stopwatch.GetTimestamp();
        }

        private static Exception RegisterMods_Finalizer(long __state, Exception __exception)
        {
            if (__state != 0)
            {
                long elapsed = Math.Max(0, Stopwatch.GetTimestamp() - __state);
                s_RegisterModsTotalStat.Add(elapsed);

                if (t_RegisterModsDepth == 1)
                {
                    RegisterModsCallRecord rec = new RegisterModsCallRecord
                    {
                        TotalTicks = elapsed,
                        ExistsExecCount = t_RegisterModsExistsCount,
                        ExistsExecTicks = t_RegisterModsExistsTicks
                    };
                    lock (s_RegisterModsLock)
                    {
                        s_RegisterModsCalls.Add(rec);
                    }
                }

                if (t_RegisterModsDepth > 0)
                {
                    t_RegisterModsDepth--;
                }
            }

            return __exception;
        }

        // --- 27. GameManager.LoadPrefabs ---

        private static void LoadPrefabs_Prefix(out long __state)
        {
            Hit("GameManager.LoadPrefabs");
            __state = Stopwatch.GetTimestamp();
        }

        private static void LoadPrefabs_Postfix(Task __result, long __state)
        {
            if (__result == null || __state == 0)
            {
                return;
            }

            long startTs = __state;
            __result.ContinueWith(
                _ =>
                {
                    try
                    {
                        s_LoadPrefabsAsyncStat.Add(Math.Max(0, Stopwatch.GetTimestamp() - startTs));
                        ScheduleDeferredSelfTestAndReport("LoadPrefabsCompleted", null);
                    }
                    catch (Exception ex)
                    {
                        Mod.Logger.Warn($"[M0] LoadPrefabs 汇总报告调度异常: {ex.Message}");
                    }
                },
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }

        #endregion

        #region Nested Types

        private enum FramePhase
        {
            None = 0,
            Booting = 1,
            Loading = 2,
            MainMenu = 3,
            Other = 4
        }

        private sealed class TimingBucket
        {
            private long _count;
            private long _ticks;

            public long Count => Interlocked.Read(ref _count);
            public long Ticks => Interlocked.Read(ref _ticks);

            public void Add(long elapsedTicks)
            {
                Interlocked.Increment(ref _count);
                if (elapsedTicks > 0)
                {
                    Interlocked.Add(ref _ticks, elapsedTicks);
                }
            }

            public void Reset()
            {
                Interlocked.Exchange(ref _count, 0);
                Interlocked.Exchange(ref _ticks, 0);
            }

            public string Format()
            {
                long c = Count;
                double ms = Ticks * TicksToMs;
                double avg = c > 0 ? ms / c : 0.0;
                return $"{c} calls, {ms.ToString("F2", CultureInfo.InvariantCulture)} ms (avg {avg.ToString("F3", CultureInfo.InvariantCulture)} ms)";
            }
        }

        private sealed class PackageScope
        {
            public long StartTimestamp;
            public long ChildAddEntryTicks;
            public int ActiveAddEntryDepth;
            public Colossal.Hash128 PackageGuid;
            public string PackagePath;
            public bool WarnCollision;
            public bool PriorityData;
            public long BaseOffset;
            public int RelativePathStartOverride;
            public bool IsTopLevelParadoxMods;
            public int AddedEntryCount;
            public readonly Dictionary<string, int> AddedExtensions = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            public List<CapturedAddEntryCall> RecordedCalls;
        }

        private struct AddEntryState
        {
            public long StartTimestamp;
            public PackageScope ParentPackage;
            public bool IsDirectPackageChild;
            public ExistsWriteState WriteState;
            public Colossal.Hash128 InputGuid;
        }

        private struct ExistsCallState
        {
            public long StartTimestamp;
            public ExistsWriteState WriteState;
            public long VersionBefore;
            public bool HadInFlightBefore;
        }

        private struct PdxUpdateEntryState
        {
            public long StartTimestamp;
            public LocaleAsset TrackedLocale;
            public LocaleAsset PreviousTrackedLocale;
            public int PreviousPostCreateRan;
        }

        private struct LocalePostCreateState
        {
            public long StartTimestamp;
            public bool IsExistingBranch;
        }

        private struct AddSourceState
        {
            public long StartTimestamp;
            public long EndTimestamp;
            public int Category;
            public int BeforeActiveCount;
            public bool ArmedShadow;
            public HashSet<string> PredictedNewKeys;
            public LocalizationDictionary PrevShadowFallbackDict;
            public LocalizationDictionary PrevShadowActiveDict;
            public HashSet<string> PrevShadowPredictedKeys;
        }

        private struct WaitXFramesState
        {
            public bool TrackCompletion;
            public string CallerTag;
            public int RequestedFrames;
            public int StartFrame;
            public long StartTimestamp;
        }

        private sealed class PackageRecord
        {
            public string PackagePath;
            public long TotalTicks;
            public long ChildAddEntryTicks;
            public long PureIoZipTicks;
            public int AddedEntryCount;
            public string AddedExtensionSummary;
            public int RawZipEntryCount;
            public string CompressionSummary;
            public string ZipExtensionSummary;
        }

        private struct RegisterModsCallRecord
        {
            public long TotalTicks;
            public long ExistsExecCount;
            public long ExistsExecTicks;
        }

        private sealed class WaitCallerStat
        {
            private long _calls;
            private long _requestedFrames;
            private long _completedCalls;
            private long _elapsedFrames;
            private long _completedTicks;

            public long CompletedTicks => Interlocked.Read(ref _completedTicks);

            public void RecordIssued(int frames)
            {
                Interlocked.Increment(ref _calls);
                if (frames > 0)
                {
                    Interlocked.Add(ref _requestedFrames, frames);
                }
            }

            public void RecordCompleted(int elapsedFrames, long elapsedTicks)
            {
                Interlocked.Increment(ref _completedCalls);
                if (elapsedFrames > 0)
                {
                    Interlocked.Add(ref _elapsedFrames, elapsedFrames);
                }
                if (elapsedTicks > 0)
                {
                    Interlocked.Add(ref _completedTicks, elapsedTicks);
                }
            }

            public string Format()
            {
                long calls = Interlocked.Read(ref _calls);
                long req = Interlocked.Read(ref _requestedFrames);
                long done = Interlocked.Read(ref _completedCalls);
                long ef = Interlocked.Read(ref _elapsedFrames);
                double ms = Interlocked.Read(ref _completedTicks) * TicksToMs;
                double msPerFrame = ef > 0 ? ms / ef : 0.0;
                return $"calls={calls} (done={done}), reqFrames={req}, elapsedFrames={ef}, wall={ms.ToString("F2", CultureInfo.InvariantCulture)} ms ({msPerFrame.ToString("F2", CultureInfo.InvariantCulture)} ms/frame)";
            }
        }

        private sealed class FrameDurationTracker
        {
            private long _count;
            private double _sumMs;
            private double _maxMs;
            private readonly List<double> _samples = new List<double>(512);

            public double SumMs => _sumMs;
            public double MaxMs => _maxMs;

            public void Add(double ms)
            {
                if (ms < 0.0 || double.IsNaN(ms) || double.IsInfinity(ms))
                {
                    return;
                }

                _count++;
                _sumMs += ms;
                if (ms > _maxMs)
                {
                    _maxMs = ms;
                }
                if (_samples.Count < MaxFrameSamples)
                {
                    _samples.Add(ms);
                }
            }

            public void Reset()
            {
                _count = 0;
                _sumMs = 0.0;
                _maxMs = 0.0;
                _samples.Clear();
            }

            public string Format()
            {
                if (_count == 0)
                {
                    return "0 frames";
                }

                double mean = _sumMs / _count;
                double p50 = 0.0;
                if (_samples.Count > 0)
                {
                    List<double> copy = new List<double>(_samples);
                    copy.Sort();
                    p50 = copy[copy.Count / 2];
                }

                return $"{_count} frames, mean={mean.ToString("F2", CultureInfo.InvariantCulture)} ms, p50={p50.ToString("F2", CultureInfo.InvariantCulture)} ms";
            }
        }

        /// <summary>
        /// 单次过渡（<c>State.Loading</c>）的帧统计：进入 Loading 的首个 Tick 开启、离开后的首个 Tick 关闭；
        /// 起点取进入前最后一次 Tick，边界间隔与汇总行 <c>FrameDuration Loading (Transition)</c> 同口径计入。
        /// 只在 <c>s_FrameStatsLock</c> 内读写。
        /// </summary>
        private sealed class LoadingTransitionRecord
        {
            public readonly FrameDurationTracker Frames = new FrameDurationTracker();

            private readonly int _sequence;
            private readonly string _from;
            private readonly GameMode _targetMode;
            private readonly int _startFrame;
            private readonly long _startTicks;
            private int _endFrame = -1;
            private long _endTicks;
            private GameMode _endMode;

            public LoadingTransitionRecord(int sequence, string from, GameMode targetMode, int startFrame, long startTicks)
            {
                _sequence = sequence;
                _from = from;
                _targetMode = targetMode;
                _startFrame = startFrame;
                _startTicks = startTicks;
            }

            private bool IsClosed => _endFrame >= 0;

            public void Close(int endFrame, long endTicks, GameMode endMode)
            {
                _endFrame = endFrame;
                _endTicks = endTicks;
                _endMode = endMode;
            }

            /// <summary>
            /// 形如 <c>#2 MainMenu-&gt;Game</c>；落地模式与目标不符时追加 <c>landed=</c>，尚未结束时追加 <c>(open)</c>。
            /// </summary>
            public string FormatLabel()
            {
                string label = $"#{_sequence} {_from}->{_targetMode}";
                if (!IsClosed)
                {
                    return label + " (open)";
                }
                return _endMode != _targetMode ? $"{label} (landed={_endMode})" : label;
            }

            /// <summary>
            /// 帧数、均值、中位数、最大帧、帧耗时合计、墙钟跨度与帧号区间；未结束的过渡以快照时刻为终点。
            /// </summary>
            public string FormatStats(long snapshotTicks)
            {
                long endTicks = IsClosed ? _endTicks : snapshotTicks;
                double spanMs = Math.Max(0L, endTicks - _startTicks) * TicksToMs;
                string endFrame = IsClosed ? _endFrame.ToString(CultureInfo.InvariantCulture) : "?";
                return $"{Frames.Format()}, max={FormatMs(Frames.MaxMs)}, sum={FormatMs(Frames.SumMs)}, "
                    + $"span={FormatMs(spanMs)}, frames {_startFrame.ToString(CultureInfo.InvariantCulture)}->{endFrame}";
            }
        }

        private sealed class ExistsWriteState
        {
            public int InFlightWrites;
            public long Version;
            public ExistsIndexSnapshot Snapshot;
        }

        private sealed class ExistsIndexSnapshot
        {
            public readonly long Version;
            public readonly string Extension;
            public readonly Dictionary<string, ExistsEntry> LooseMap;
            public readonly Dictionary<PackagedEntryKey, ExistsEntry> PackagedMap;

            public ExistsIndexSnapshot(
                long version,
                string extension,
                Dictionary<string, ExistsEntry> looseMap,
                Dictionary<PackagedEntryKey, ExistsEntry> packagedMap)
            {
                Version = version;
                Extension = extension;
                LooseMap = looseMap;
                PackagedMap = packagedMap;
            }
        }

        private readonly struct ExistsEntry
        {
            public readonly Colossal.Hash128 Guid;
            public readonly int Ordinal;

            public ExistsEntry(Colossal.Hash128 guid, int ordinal)
            {
                Guid = guid;
                Ordinal = ordinal;
            }
        }

        private readonly struct PackagedEntryKey : IEquatable<PackagedEntryKey>
        {
            public readonly string RelativePath;
            public readonly string FileNameWithExtension;

            public PackagedEntryKey(string relativePath, string fileNameWithExtension)
            {
                RelativePath = relativePath ?? string.Empty;
                FileNameWithExtension = fileNameWithExtension ?? string.Empty;
            }

            public bool Equals(PackagedEntryKey other)
            {
                return string.Equals(RelativePath, other.RelativePath, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(FileNameWithExtension, other.FileNameWithExtension, StringComparison.OrdinalIgnoreCase);
            }

            public override bool Equals(object obj)
            {
                return obj is PackagedEntryKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    int h1 = StringComparer.OrdinalIgnoreCase.GetHashCode(RelativePath);
                    int h2 = StringComparer.OrdinalIgnoreCase.GetHashCode(FileNameWithExtension);
                    return (h1 * 397) ^ h2;
                }
            }
        }

        private sealed class RawZipRecord
        {
            public int CentralOrder;
            public ZipEntry Entry;
            public string Name;
            public bool IsDirectory;
            public bool IsCidEntry;
            public CompressionMethod CompressionMethod;
            public long CompressedSize;
            public long ZipHeaderOffset;
            public long LocatedOffset;
            public bool HasLocatedOffset;
        }

        private sealed class CapturedAddEntryCall
        {
            public DataSourceModification Modification;
            public bool WarnCollision;
            public string Path;
            public Type Type;
            public long Size;
            public long Offset;
            public bool PriorityData;
            public Colossal.Hash128 Guid;
            public Colossal.Hash128 Package;
            public string PackageEntryName;
            public bool FromCache;
            public int RelativePathStartOverride;

            public bool EqualsExact(CapturedAddEntryCall other)
            {
                return Modification == other.Modification
                    && WarnCollision == other.WarnCollision
                    && string.Equals(Path, other.Path, StringComparison.Ordinal)
                    && Type == other.Type
                    && Size == other.Size
                    && Offset == other.Offset
                    && PriorityData == other.PriorityData
                    && Guid == other.Guid
                    && Package == other.Package
                    && string.Equals(PackageEntryName, other.PackageEntryName, StringComparison.Ordinal)
                    && FromCache == other.FromCache
                    && RelativePathStartOverride == other.RelativePathStartOverride;
            }

            public override string ToString()
            {
                return $"mod={Modification}, warn={WarnCollision}, path='{Path}', type={Type?.Name}, size={Size}, offset={Offset}, "
                    + $"prio={PriorityData}, guid={Guid}, pkg={Package}, entry='{PackageEntryName}', fromCache={FromCache}, relStart={RelativePathStartOverride}";
            }
        }

        private sealed class M2bShadowCollector
        {
            public ParadoxModsDataSource DataSource;
            public string RootPath;
            public bool Tainted;
            public readonly HashSet<Colossal.Hash128> CollectedGuids = new HashSet<Colossal.Hash128>();

            public void Reset(ParadoxModsDataSource ds, string rootPath)
            {
                DataSource = ds;
                RootPath = rootPath;
                Tainted = false;
                CollectedGuids.Clear();
            }

            public void Clear()
            {
                DataSource = null;
                RootPath = null;
                Tainted = false;
                CollectedGuids.Clear();
            }
        }

        #endregion
    }
}
