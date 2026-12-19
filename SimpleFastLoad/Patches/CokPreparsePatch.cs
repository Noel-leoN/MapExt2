using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Colossal.IO.AssetDatabase;
using Colossal.Logging;
using Colossal.PSI.PdxSdk;
using Game.SceneFlow;
using HarmonyLib;
using ICSharpCode.SharpZipLib.Zip;
using SimpleFastLoad.Core;
using PdxMod = Colossal.PSI.Common.Mod;

namespace SimpleFastLoad.Patches
{
    /// <summary>
    /// M2：PDX 资产包后台预解析 + 原线程原序回放（计划 §4 1.5、红线 1／2／4、D9②），附带包作用域内的 <c>IsPersistent</c> 短路。
    /// <para>
    /// ① 触发：<c>PdxSdkPlatform.GetModsInActivePlayset()</c> 后缀确认调用方是 <c>OnActivePlaysetChanged</c> 状态机后只保存返回的 <c>Task</c>；
    /// <c>ParadoxModsDataSource</c> 首次进入 <c>PopulateFromDirectory</c>（优先资产那一遍）时再确认一次调用方，
    /// 用与原版 L221 相同的 <c>Except(m_ActiveMods.Keys)</c> 算出待加入的 Mod（此时移除循环已完成、新 Mod 尚未加入），
    /// 且首个待加入 Mod 的目录须等于本次扫描的根目录，才开启一轮预解析。
    /// </para>
    /// <para>
    /// ② 后台：规划线程按待加入顺序复刻原版目录遍历，登记 <c>.cok</c>／<c>.cop</c>／<c>.zip</c>；若干工作线程按登记顺序逐包只读解析
    /// （<c>FileShare.ReadWrite | Delete</c>，不挡 PDX SDK 更新），只记中央目录原始事实、各 <c>.cid</c> 的解析结果与存储条目的数据偏移，
    /// 按本地头偏移升序单遍读取；不碰数据源与 <c>assetFactory</c>，不回主线程。
    /// </para>
    /// <para>
    /// ③ 回放：<c>PopulateFromPackage</c> 前缀（仅 PDX 顶层包）取到已解析结果时，在原线程用当前 <c>assetFactory</c> 按与
    /// <c>DataSourceCommon.SortEntries</c> 相同的稳定排序与过滤，以与原版 L548 完全相同的实参逐条调用 13 参 <c>AddEntry</c>，
    /// 逐条包在与原版相同的 <c>try/catch</c> 与错误日志里，并持有与原版同样的只读句柄。会触发原版告警的条目、同名条目、
    /// 解析失败、文件已变化、未登记或尚未开始解析的包，一律整包交回原版；解析中的包在后台仍有进展时一直等，长时间无进展才交回原版。
    /// </para>
    /// <para>
    /// ④ <c>IsPersistent</c> 短路：原版 <c>PopulateFromPackage</c> 与回放期间都持有该包的 <c>FileShare.Read</c> 句柄，文件不可能被删除，
    /// 对路径等于该包的条目直接返回 <c>true</c>，省去逐条的文件存在检查。
    /// </para>
    /// </summary>
    public static class CokPreparsePatch
    {
        #region Constants

        /// <summary>
        /// 模块注册名。
        /// </summary>
        public const string ModuleName = "M2:CokPreparse";

        // 1.7.0f 基线：0.3 起各局一致（SimpleFastLoad.log 的 [IlFingerprint] M2／M2b 行）
        private const string ExpectedPopulateFromPackageSha256 = "eb3a5174987e3a148e5cc9382c8f4029721e44ab2596045e9fb4d0fdeda85d6d";
        private const string ExpectedIsPersistentSha256 = "7e51c1ac7e471a5d052a8c43c40bebfb58a3118fdff1493843ed6907c9ebb3e7";
        private const string ExpectedSortEntriesSha256 = "483a98b9d5bfa68a1a49ee0f7a42fbd516370b701941d97e7e378e1ff83883d9";
        private const string ExpectedSortKeyLambdaSha256 = "e47824c114d937937d317e902d40b3852837095d89dc36eb75de567c3a090b0e";
        private const string ExpectedGetOrderForTypeSha256 = "e767098dca1e523f7e2dc9eee57640f17cc37049c0e61e24341cf557d5379088";
        private const string ExpectedOnActivePlaysetChangedMoveNextSha256 = "8091bac91211ca479903f23358ba26bc5048b2c68dad1858e9d222882a1590c6";

        // DataSourceCommon.SortEntries 的编译器生成方法：排序键 lambda 与本地函数 GetOrderForType
        private const string SortKeyLambdaName = "<SortEntries>b__1";
        private const string GetOrderForTypeName = "<SortEntries>g__GetOrderForType|0_0";

        private const int StatePending = 0;
        private const int StateParsing = 1;
        private const int StateReady = 2;
        private const int StateFailed = 3;
        private const int StateClaimed = 4;
        private const int StateConsumed = 5;

        // 等待解析中的包时每次阻塞的时长（期间顺带检查游戏是否正在退出）
        private const int WaitSliceMs = 100;

        // 解析循环每隔多少条检查一次取消
        private const int CancelCheckInterval = 64;

        private const BindingFlags InstancePublic = BindingFlags.Instance | BindingFlags.Public;
        private const BindingFlags InstanceNonPublic = BindingFlags.Instance | BindingFlags.NonPublic;
        private const BindingFlags AllInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags StaticNonPublic = BindingFlags.Static | BindingFlags.NonPublic;

        private static readonly double TicksToMs = 1000.0 / Stopwatch.Frequency;

        #endregion

        #region Fields

        // --- 安装与开关 ---
        private static volatile bool s_Active;
        private static volatile bool s_Installed;
        private static bool s_PreparseEnabled;
        private static bool s_ShortCircuitEnabled;
        private static int s_Disabled;
        private static int s_MaxConcurrency;
        private static int s_WaitTimeoutMs;

        // --- 反射缓存 ---
        private delegate Identifier AddEntryInvoker(
            FileSystemDataSource dataSource,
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
            int relativePathStartOverride);

        private static AddEntryInvoker s_AddEntry;
        private static AccessTools.FieldRef<FileSystemDataSource, ConcurrentDictionary<Colossal.Hash128, FileSystemDataSource.EntryInfo>> s_GuidMapRef;
        private static AccessTools.FieldRef<ParadoxModsDataSource, Dictionary<PdxMod, HashSet<Colossal.Hash128>>> s_ActiveModsRef;
        private static Func<Type, int> s_GetOrderForType;
        private static ILog s_FsLog;
        private static MethodBase s_GetModsInActivePlaysetMethod;
        private static MethodBase s_PopulateFromDirectoryMethod;
        private static Type s_OnActivePlaysetChangedStateMachine;

        // --- 触发与会话 ---
        private static Task<HashSet<PdxMod>> s_PendingPlaysetTask;
        private static PreparseSession s_Session;
        private static int s_SessionSeq;
        private static ParadoxModsDataSource s_SubscribedSource;

        // --- IsPersistent 短路作用域（本线程上正持有只读句柄的包；回放内可能嵌套原版解析的子包） ---
        [ThreadStatic]
        private static List<KeyValuePair<FileSystemDataSource, string>> t_Scopes;

        // --- 统计（会话累计） ---
        private static long s_TasksCaptured;
        private static long s_Sessions;
        private static long s_ModsQueued;
        private static long s_PackagesQueued;
        private static long s_PackagesParsed;
        private static long s_ParseTicks;
        private static long s_Replayed;
        private static long s_ReplayedEntries;
        private static long s_ReplayOverheadTicks;
        private static long s_Waits;
        private static long s_WaitTicks;
        private static long s_MaxWaitTicks;
        private static long s_ShortCircuitHits;
        private static long s_Errors;
        private static readonly ConcurrentDictionary<string, long> s_FallbackReasons
            = new ConcurrentDictionary<string, long>(StringComparer.Ordinal);
        private static readonly ConcurrentDictionary<string, long> s_TriggerSkips
            = new ConcurrentDictionary<string, long>(StringComparer.Ordinal);
        private static readonly ConcurrentDictionary<string, long> s_ParseFailures
            = new ConcurrentDictionary<string, long>(StringComparer.Ordinal);

        /// <summary>
        /// 本会话是否已安装 M2（卸载后仍为 <c>true</c>，供退出报告读取统计）。
        /// </summary>
        public static bool IsInstalled => s_Installed;

        #endregion

        #region Lifecycle

        /// <summary>
        /// 安装 M2 补丁并返回卸载清理委托。
        /// 补丁目标、私有字段缺失或 IL 指纹不符时抛出 <see cref="ModuleGuardException"/>（引导器只记一行 WARN 并停用本模块）；
        /// 其余挂载失败照常抛出，由引导器撤下已挂上的补丁。
        /// </summary>
        public static Action Install(Harmony harmony, FastLoadConfig config)
        {
            if (harmony == null)
            {
                throw new ArgumentNullException(nameof(harmony));
            }

            FastLoadConfig cfg = config ?? FastLoadConfig.CreateDefault();
            bool preparse = cfg.EnableM2CokPreparse;
            bool shortCircuit = cfg.EnableM2IsPersistentShortCircuit;
            if (!preparse && !shortCircuit)
            {
                throw new ModuleGuardException("预解析与 IsPersistent 短路均未开启");
            }

            // === 目标解析（逐个显式绑定参数类型，防重载歧义） ===
            MethodInfo populateFromPackage = typeof(FileSystemDataSource).GetMethod(
                "PopulateFromPackage",
                InstanceNonPublic,
                null,
                new[] { typeof(bool), typeof(bool), typeof(Colossal.Hash128), typeof(long), typeof(List<(Type, Identifier)>), typeof(int) },
                null);
            MethodInfo isPersistent = typeof(FileSystemDataSource).GetMethod(
                "IsPersistent", InstancePublic, null, new[] { typeof(Colossal.Hash128) }, null);
            FieldInfo guidMap = typeof(FileSystemDataSource).GetField("m_GuidToPhysicalData", InstanceNonPublic);

            RequireTarget(populateFromPackage, "FileSystemDataSource.PopulateFromPackage(6p)");
            RequireTarget(isPersistent, "FileSystemDataSource.IsPersistent(Hash128)");
            if (guidMap == null
                || guidMap.FieldType != typeof(ConcurrentDictionary<Colossal.Hash128, FileSystemDataSource.EntryInfo>))
            {
                throw new ModuleGuardException("私有字段 FileSystemDataSource.m_GuidToPhysicalData 缺失或类型不符，M2 不启用");
            }

            // 两项功能都依赖原版 PopulateFromPackage 的流程（L524 持只读句柄至循环结束、L548 的实参）
            RequireFingerprint(populateFromPackage, ExpectedPopulateFromPackageSha256, "FileSystemDataSource.PopulateFromPackage");
            if (shortCircuit)
            {
                RequireFingerprint(isPersistent, ExpectedIsPersistentSha256, "FileSystemDataSource.IsPersistent");
            }

            MethodInfo addEntry = null;
            MethodInfo populateFromDirectory = null;
            MethodInfo getMods = null;
            Type onActivePlaysetChangedSm = null;
            FieldInfo activeMods = null;
            FieldInfo fsLog = null;
            MethodInfo getOrderForType = null;
            if (preparse)
            {
                addEntry = typeof(FileSystemDataSource).GetMethod(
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
                    null);
                populateFromDirectory = typeof(FileSystemDataSource).GetMethod(
                    "PopulateFromDirectory",
                    InstanceNonPublic,
                    null,
                    new[] { typeof(string), typeof(bool), typeof(CancellationToken), typeof(List<(Type, Identifier)>), typeof(int) },
                    null);
                getMods = typeof(PdxSdkPlatform).GetMethod("GetModsInActivePlayset", InstancePublic, null, Type.EmptyTypes, null);
                MethodInfo onActivePlaysetChanged = typeof(ParadoxModsDataSource).GetMethod(
                    "OnActivePlaysetChanged", AllInstance, null, Type.EmptyTypes, null);
                onActivePlaysetChangedSm = IlFingerprint.ResolveAsyncStateMachineType(onActivePlaysetChanged);
                MethodInfo moveNext = IlFingerprint.ResolveAsyncMoveNext(onActivePlaysetChanged);
                activeMods = typeof(ParadoxModsDataSource).GetField("m_ActiveMods", InstanceNonPublic);
                fsLog = typeof(FileSystemDataSource).GetField("log", StaticNonPublic);
                MethodInfo sortEntries = typeof(DataSourceCommon).GetMethod(
                    "SortEntries",
                    BindingFlags.Static | BindingFlags.Public,
                    null,
                    new[] { typeof(IAssetFactory), typeof(ZipFile) },
                    null);
                List<MethodInfo> generated = IlFingerprint.FindCompilerGeneratedMethods(typeof(DataSourceCommon), "<SortEntries>");
                MethodInfo sortKeyLambda = generated.FirstOrDefault(m => m.Name == SortKeyLambdaName);
                getOrderForType = generated.FirstOrDefault(m => m.Name == GetOrderForTypeName);

                RequireTarget(addEntry, "FileSystemDataSource.AddEntry(13p)");
                RequireTarget(populateFromDirectory, "FileSystemDataSource.PopulateFromDirectory(5p)");
                RequireTarget(getMods, "PdxSdkPlatform.GetModsInActivePlayset()");
                RequireTarget(moveNext, "ParadoxModsDataSource.OnActivePlaysetChanged 状态机 MoveNext");
                RequireTarget(sortEntries, "DataSourceCommon.SortEntries(IAssetFactory, ZipFile)");
                RequireTarget(sortKeyLambda, "DataSourceCommon." + SortKeyLambdaName);
                RequireTarget(getOrderForType, "DataSourceCommon." + GetOrderForTypeName);
                if (getMods.ReturnType != typeof(Task<HashSet<PdxMod>>))
                {
                    throw new ModuleGuardException("PdxSdkPlatform.GetModsInActivePlayset 返回类型不符，M2 不启用");
                }
                if (activeMods == null || activeMods.FieldType != typeof(Dictionary<PdxMod, HashSet<Colossal.Hash128>>))
                {
                    throw new ModuleGuardException("私有字段 ParadoxModsDataSource.m_ActiveMods 缺失或类型不符，M2 不启用");
                }
                if (fsLog == null || !typeof(ILog).IsAssignableFrom(fsLog.FieldType))
                {
                    throw new ModuleGuardException("静态字段 FileSystemDataSource.log 缺失或类型不符，M2 不启用");
                }
                if (!getOrderForType.IsStatic
                    || getOrderForType.ReturnType != typeof(int)
                    || getOrderForType.GetParameters().Length != 1
                    || getOrderForType.GetParameters()[0].ParameterType != typeof(Type))
                {
                    throw new ModuleGuardException("DataSourceCommon." + GetOrderForTypeName + " 签名不符，M2 不启用");
                }

                RequireFingerprint(sortEntries, ExpectedSortEntriesSha256, "DataSourceCommon.SortEntries");
                RequireFingerprint(sortKeyLambda, ExpectedSortKeyLambdaSha256, "DataSourceCommon." + SortKeyLambdaName);
                RequireFingerprint(getOrderForType, ExpectedGetOrderForTypeSha256, "DataSourceCommon." + GetOrderForTypeName);
                RequireFingerprint(moveNext, ExpectedOnActivePlaysetChangedMoveNextSha256, "ParadoxModsDataSource.OnActivePlaysetChanged.MoveNext");
            }

            ResetSessionState();
            s_PreparseEnabled = preparse;
            s_ShortCircuitEnabled = shortCircuit;
            s_MaxConcurrency = cfg.PreparseMaxConcurrency;
            s_WaitTimeoutMs = cfg.PreparseWaitTimeoutMs;
            s_GuidMapRef = AccessTools.FieldRefAccess<FileSystemDataSource, ConcurrentDictionary<Colossal.Hash128, FileSystemDataSource.EntryInfo>>(guidMap);
            if (preparse)
            {
                s_AddEntry = (AddEntryInvoker)Delegate.CreateDelegate(typeof(AddEntryInvoker), null, addEntry);
                s_ActiveModsRef = AccessTools.FieldRefAccess<ParadoxModsDataSource, Dictionary<PdxMod, HashSet<Colossal.Hash128>>>(activeMods);
                s_GetOrderForType = (Func<Type, int>)Delegate.CreateDelegate(typeof(Func<Type, int>), getOrderForType);
                s_FsLog = (ILog)fsLog.GetValue(null) ?? LogManager.FileSystem;
                s_GetModsInActivePlaysetMethod = getMods;
                s_PopulateFromDirectoryMethod = populateFromDirectory;
                s_OnActivePlaysetChangedStateMachine = onActivePlaysetChangedSm;
            }

            // === 挂载 ===
            // 优先级最低：M0 探针的前缀先登记包作用域与计时，回放的子条目才会计入；别的前缀已决定跳过原方法时本前缀也不执行
            harmony.Patch(
                populateFromPackage,
                prefix: new HarmonyMethod(typeof(CokPreparsePatch), nameof(PopulateFromPackage_Prefix)) { priority = Priority.Last },
                finalizer: new HarmonyMethod(typeof(CokPreparsePatch), nameof(PopulateFromPackage_Finalizer)));

            if (shortCircuit)
            {
                harmony.Patch(
                    isPersistent,
                    prefix: new HarmonyMethod(typeof(CokPreparsePatch), nameof(IsPersistent_Prefix)) { priority = Priority.Last });
            }

            if (preparse)
            {
                harmony.Patch(
                    getMods,
                    postfix: new HarmonyMethod(typeof(CokPreparsePatch), nameof(GetModsInActivePlayset_Postfix)));
                harmony.Patch(
                    populateFromDirectory,
                    prefix: new HarmonyMethod(typeof(CokPreparsePatch), nameof(PopulateFromDirectory_Prefix)));
            }

            s_Active = true;
            s_Installed = true;

            Mod.Logger.Info(
                $"[M2] 已安装：预解析={(preparse ? $"开（并发 {s_MaxConcurrency}，无进展等待上限 {s_WaitTimeoutMs} ms）" : "关")}，"
                + $"IsPersistent 短路={(shortCircuit ? "开" : "关")}；指纹 {(preparse ? 5 : 1) + (shortCircuit ? 1 : 0)} 项一致");

            return () =>
            {
                s_Active = false;
                EndSession("Uninstall");
                ParadoxModsDataSource subscribed = Interlocked.Exchange(ref s_SubscribedSource, null);
                if (subscribed != null)
                {
                    subscribed.onAfterActivePlaysetOrModStatusChanged -= OnAfterPlaysetOrModStatusChanged;
                }
                Interlocked.Exchange(ref s_PendingPlaysetTask, null);
                Mod.Logger.Info($"[M2] 会话汇总：{FormatSummary()}");
            };
        }

        #endregion

        #region Helpers

        // === 报告输出（供 M0 报告第 1 节与卸载汇总） ===

        /// <summary>
        /// 一行统计摘要：开关、预解析轮次与包数、回放包数与条目数、主线程开销与等待、交回原版的原因、短路次数。
        /// </summary>
        public static string FormatSummary()
        {
            if (!s_Installed)
            {
                return "未安装";
            }

            StringBuilder sb = new StringBuilder(256);
            sb.Append("preparse=").Append(s_PreparseEnabled ? "on" : "off")
                .Append(", shortCircuit=").Append(s_ShortCircuitEnabled ? "on" : "off");
            if (s_PreparseEnabled)
            {
                sb.Append(", sessions=").Append(Interlocked.Read(ref s_Sessions).ToString(CultureInfo.InvariantCulture))
                    .Append(" (tasks=").Append(Interlocked.Read(ref s_TasksCaptured).ToString(CultureInfo.InvariantCulture))
                    .Append(", mods=").Append(Interlocked.Read(ref s_ModsQueued).ToString(CultureInfo.InvariantCulture))
                    .Append(", skips=").Append(FormatReasons(s_TriggerSkips)).Append(')')
                    .Append(", packages queued=").Append(Interlocked.Read(ref s_PackagesQueued).ToString(CultureInfo.InvariantCulture))
                    .Append(" parsed=").Append(Interlocked.Read(ref s_PackagesParsed).ToString(CultureInfo.InvariantCulture))
                    .Append(" failed=").Append(FormatReasons(s_ParseFailures))
                    .Append(" (worker ").Append(FormatMs(Interlocked.Read(ref s_ParseTicks))).Append(')')
                    .Append(", replayed=").Append(Interlocked.Read(ref s_Replayed).ToString(CultureInfo.InvariantCulture))
                    .Append(" pkgs / ").Append(Interlocked.Read(ref s_ReplayedEntries).ToString(CultureInfo.InvariantCulture))
                    .Append(" entries (overhead ").Append(FormatMs(Interlocked.Read(ref s_ReplayOverheadTicks)))
                    .Append(", waits=").Append(Interlocked.Read(ref s_Waits).ToString(CultureInfo.InvariantCulture))
                    .Append(" / ").Append(FormatMs(Interlocked.Read(ref s_WaitTicks)))
                    .Append(" max ").Append(FormatMs(Interlocked.Read(ref s_MaxWaitTicks))).Append(')')
                    .Append(", fallbacks=").Append(FormatReasons(s_FallbackReasons));
            }
            if (s_ShortCircuitEnabled)
            {
                sb.Append(", isPersistentShortCircuit=").Append(Interlocked.Read(ref s_ShortCircuitHits).ToString(CultureInfo.InvariantCulture));
            }
            sb.Append(", errors=").Append(Interlocked.Read(ref s_Errors).ToString(CultureInfo.InvariantCulture))
                .Append(", disabled=").Append(Volatile.Read(ref s_Disabled) != 0);
            return sb.ToString();
        }

        private static string FormatReasons(ConcurrentDictionary<string, long> reasons)
        {
            if (reasons.IsEmpty)
            {
                return "0";
            }

            long total = 0;
            StringBuilder sb = new StringBuilder(96);
            foreach (KeyValuePair<string, long> kvp in reasons
                .OrderByDescending(k => k.Value)
                .ThenBy(k => k.Key, StringComparer.Ordinal))
            {
                total += kvp.Value;
                if (sb.Length > 0)
                {
                    sb.Append(", ");
                }
                sb.Append(kvp.Key).Append('=').Append(kvp.Value.ToString(CultureInfo.InvariantCulture));
            }

            return total.ToString(CultureInfo.InvariantCulture) + " [" + sb + "]";
        }

        private static string FormatMs(long ticks)
        {
            return (ticks * TicksToMs).ToString("F1", CultureInfo.InvariantCulture) + " ms";
        }

        // === 安装守卫与会话状态 ===

        private static void RequireTarget(MemberInfo member, string label)
        {
            if (member == null)
            {
                throw new ModuleGuardException($"补丁目标缺失：{label}，M2 不启用");
            }
        }

        private static void RequireFingerprint(MethodBase method, string expectedSha256, string label)
        {
            string actualSha;
            try
            {
                actualSha = IlFingerprint.ComputeSha256(method);
            }
            catch (Exception ex)
            {
                actualSha = "计算失败(" + ex.GetType().Name + ")";
            }

            if (!string.Equals(actualSha, expectedSha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new ModuleGuardException($"{label} IL 指纹不符（期望 {expectedSha256}，实际 {actualSha}），M2 不启用");
            }
        }

        private static void ResetSessionState()
        {
            s_Active = false;
            Volatile.Write(ref s_Disabled, 0);
            s_PendingPlaysetTask = null;
            s_Session = null;
            s_SessionSeq = 0;
            s_SubscribedSource = null;
            s_TasksCaptured = 0;
            s_Sessions = 0;
            s_ModsQueued = 0;
            s_PackagesQueued = 0;
            s_PackagesParsed = 0;
            s_ParseTicks = 0;
            s_Replayed = 0;
            s_ReplayedEntries = 0;
            s_ReplayOverheadTicks = 0;
            s_Waits = 0;
            s_WaitTicks = 0;
            s_MaxWaitTicks = 0;
            s_ShortCircuitHits = 0;
            s_Errors = 0;
            s_FallbackReasons.Clear();
            s_TriggerSkips.Clear();
            s_ParseFailures.Clear();
        }

        private static void DisableForSession(Exception ex)
        {
            Interlocked.Increment(ref s_Errors);
            if (Interlocked.CompareExchange(ref s_Disabled, 1, 0) == 0)
            {
                EndSession("Disabled");
                Mod.Logger.Warn($"[M2] 运行期异常，本会话停用 M2、交回原版：{ex.GetType().Name}: {ex.Message}");
            }
        }

        private static void RecordFallback(PreparseSession session, string reason)
        {
            s_FallbackReasons.AddOrUpdate(reason, 1, (_, v) => v + 1);
            if (session != null)
            {
                session.FallbackReasons.AddOrUpdate(reason, 1, (_, v) => v + 1);
            }
        }

        private static void RecordTriggerSkip(string reason)
        {
            s_TriggerSkips.AddOrUpdate(reason, 1, (_, v) => v + 1);
        }

        private static void UpdateMax(ref long target, long value)
        {
            long current = Interlocked.Read(ref target);
            while (value > current)
            {
                long seen = Interlocked.CompareExchange(ref target, value, current);
                if (seen == current)
                {
                    return;
                }
                current = seen;
            }
        }

        // === 触发：保存播放集 Task，在首个新 Mod 的扫描入口开启预解析 ===

        /// <summary>
        /// 调用栈上首个业务帧（经 Harmony 替身帧还原，红线 6）是否为 <c>OnActivePlaysetChanged</c> 状态机。
        /// 被补丁方法所在类型一并跳过，免得还原出的方法对象与安装时的不是同一实例而被当成调用方。
        /// </summary>
        private static bool IsCalledFromOnActivePlaysetChanged(MethodBase patchedMethod, Type patchedDeclaringType)
        {
            StackTrace stackTrace = new StackTrace(1, false);
            MethodBase caller = IlFingerprint.FindFirstBusinessCaller(
                stackTrace, patchedMethod, patchedDeclaringType, typeof(CokPreparsePatch).Assembly);
            return caller != null && caller.DeclaringType == s_OnActivePlaysetChangedStateMachine;
        }

        private static void GetModsInActivePlayset_Postfix(Task<HashSet<PdxMod>> __result)
        {
            if (!s_Active || __result == null || Volatile.Read(ref s_Disabled) != 0)
            {
                return;
            }

            try
            {
                // ModManager、MenuUISystem 也会调用：只收 OnActivePlaysetChanged 的，免得在线程池续体里碰 m_ActiveMods
                if (!IsCalledFromOnActivePlaysetChanged(s_GetModsInActivePlaysetMethod, typeof(PdxSdkPlatform)))
                {
                    return;
                }

                Interlocked.Exchange(ref s_PendingPlaysetTask, __result);
                Interlocked.Increment(ref s_TasksCaptured);
            }
            catch (Exception ex)
            {
                DisableForSession(ex);
            }
        }

        private static void PopulateFromDirectory_Prefix(FileSystemDataSource __instance, string root, bool priorityData)
        {
            if (!s_Active || !priorityData || Volatile.Read(ref s_Disabled) != 0 || !(__instance is ParadoxModsDataSource pdx))
            {
                return;
            }

            try
            {
                EnsureSubscribed(pdx);

                Task<HashSet<PdxMod>> task = Interlocked.Exchange(ref s_PendingPlaysetTask, null);
                if (task == null)
                {
                    return;
                }

                if (task.Status != TaskStatus.RanToCompletion || task.Result == null)
                {
                    RecordTriggerSkip("TaskNotCompleted");
                    return;
                }

                // 与 OnActivePlaysetChanged 同线程：只删不加的播放集会把 Task 留下，防止被之后单个 Mod 启停的扫描误用
                if (!IsCalledFromOnActivePlaysetChanged(s_PopulateFromDirectoryMethod, typeof(FileSystemDataSource)))
                {
                    RecordTriggerSkip("CallerMismatch");
                    return;
                }

                Dictionary<PdxMod, HashSet<Colossal.Hash128>> activeMods = s_ActiveModsRef(pdx);
                if (activeMods == null)
                {
                    RecordTriggerSkip("NoActiveMods");
                    return;
                }

                // 移除循环已完成、新 Mod 尚未加入：结果与原版 L221 的 toAddMods 相同（同一 HashSet、同一比较器、同一顺序）
                PdxMod[] toAdd = task.Result.Except(activeMods.Keys).ToArray();
                if (toAdd.Length == 0 || !string.Equals(toAdd[0].path, root, StringComparison.Ordinal))
                {
                    RecordTriggerSkip("RootMismatch");
                    return;
                }

                StartSession(toAdd);
            }
            catch (Exception ex)
            {
                DisableForSession(ex);
            }
        }

        private static void EnsureSubscribed(ParadoxModsDataSource pdx)
        {
            ParadoxModsDataSource current = Volatile.Read(ref s_SubscribedSource);
            if (object.ReferenceEquals(current, pdx))
            {
                return;
            }

            // 事件挂在数据源实例上；严禁为此访问 AssetDatabase<ParadoxMods>.instance（红线 4）
            if (Interlocked.CompareExchange(ref s_SubscribedSource, pdx, current) == current)
            {
                if (current != null)
                {
                    current.onAfterActivePlaysetOrModStatusChanged -= OnAfterPlaysetOrModStatusChanged;
                }
                pdx.onAfterActivePlaysetOrModStatusChanged += OnAfterPlaysetOrModStatusChanged;
            }
        }

        private static void OnAfterPlaysetOrModStatusChanged()
        {
            // 红线 4：兜底清理未消费的播放集 Task（如仅删不加的切换）与预解析会话
            Interlocked.Exchange(ref s_PendingPlaysetTask, null);
            EndSession("AfterPlaysetOrModStatusChanged");
        }

        // === 会话：规划线程 + 工作线程 ===

        private static void StartSession(PdxMod[] toAdd)
        {
            EndSession("Superseded");

            CancellationToken termination = CancellationToken.None;
            try
            {
                GameManager gm = GameManager.instance;
                if (gm != null)
                {
                    termination = gm.terminationToken;
                }
            }
            catch
            {
                // 取不到退出令牌时只靠会话取消
            }

            string[] roots = new string[toAdd.Length];
            for (int i = 0; i < toAdd.Length; i++)
            {
                roots[i] = toAdd[i].path;
            }

            PreparseSession session = new PreparseSession(Interlocked.Increment(ref s_SessionSeq), roots, termination);
            Volatile.Write(ref s_Session, session);
            Interlocked.Increment(ref s_Sessions);
            Interlocked.Add(ref s_ModsQueued, toAdd.Length);

            int workers = Math.Max(1, s_MaxConcurrency);
            StartSessionThread(session, "SimpleFastLoad.M2.Plan", () => PlanPackages(session));
            for (int i = 0; i < workers; i++)
            {
                StartSessionThread(session, "SimpleFastLoad.M2.Parse" + i.ToString(CultureInfo.InvariantCulture), () => WorkerLoop(session));
            }

            Mod.Logger.Info(
                $"[M2] 预解析会话 #{session.Id} 开始：待加入 Mod {toAdd.Length} 个（首个 {Path.GetFileName(roots[0])}），并发 {workers}");
        }

        private static void StartSessionThread(PreparseSession session, string name, Action body)
        {
            if (!session.TryAddRef())
            {
                return;
            }

            Thread thread = new Thread(() =>
            {
                try
                {
                    body();
                }
                finally
                {
                    session.Release();
                }
            })
            {
                IsBackground = true,
                Name = name
            };

            try
            {
                thread.Start();
            }
            catch
            {
                session.Release();
                throw;
            }
        }

        private static void EndSession(string reason)
        {
            PreparseSession session = Interlocked.Exchange(ref s_Session, null);
            if (session == null)
            {
                return;
            }

            try
            {
                session.Cts.Cancel();
            }
            catch
            {
                // 取消回调异常不影响结束会话
            }

            int replayed = Volatile.Read(ref session.Replayed);
            double wallMs = (Stopwatch.GetTimestamp() - session.StartTimestamp) * TicksToMs;
            Mod.Logger.Info(
                $"[M2] 预解析会话 #{session.Id} 结束（{reason}）：Mod {session.Roots.Length} 个，"
                + $"登记包 {Volatile.Read(ref session.Queued)} 个，解析成功 {Volatile.Read(ref session.Parsed)} / 失败 {Volatile.Read(ref session.Failed)}"
                + $"（后台合计 {FormatMs(Interlocked.Read(ref session.ParseTicks))}），"
                + $"回放 {replayed} 个包 {Interlocked.Read(ref session.ReplayedEntries)} 条，"
                + $"等待 {Volatile.Read(ref session.Waits)} 次 {FormatMs(Interlocked.Read(ref session.WaitTicks))}，"
                + $"交回原版 {FormatReasons(session.FallbackReasons)}，历时 {wallMs.ToString("F0", CultureInfo.InvariantCulture)} ms");

            // 立即释放已解析但未消费的包载荷；同步原语（Cts／Queue／Done）随引用归零自动 Dispose，避免与退出中的工作线程竞争
            foreach (KeyValuePair<string, PackageJob> kv in session.Jobs)
            {
                PackageJob job = kv.Value;
                if (Interlocked.CompareExchange(ref job.State, StateConsumed, StateReady) == StateReady)
                {
                    job.Result = null;
                }
            }

            session.Release();
        }

        /// <summary>
        /// 按待加入顺序复刻原版 <c>PopulateFromDirectory</c> 的遍历（栈、跳过 <c>~</c>／<c>.</c> 开头与 <c>.packages</c>），登记包文件并入队。
        /// 文件监视、<c>.priority</c> 与扩展名是否受支持都留给原版判断：多登记的包只是白读一遍，回放时以原线程实参为准。
        /// </summary>
        private static void PlanPackages(PreparseSession session)
        {
            try
            {
                for (int m = 0; m < session.Roots.Length; m++)
                {
                    if (session.IsCanceled)
                    {
                        return;
                    }

                    string root = session.Roots[m];
                    if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
                    {
                        continue;
                    }

                    // 后进先出，与原版的 Stack<string> 遍历次序相同（本工程引用里 Stack<T> 有重名冲突，改用 List）
                    List<string> stack = new List<string>(40) { root };
                    while (stack.Count > 0)
                    {
                        string dir = stack[stack.Count - 1];
                        stack.RemoveAt(stack.Count - 1);
                        string[] directories;
                        IEnumerable<string> files;
                        try
                        {
                            directories = Directory.GetDirectories(dir);
                            files = Directory.EnumerateFiles(dir);
                        }
                        catch (UnauthorizedAccessException)
                        {
                            continue;
                        }
                        catch (DirectoryNotFoundException)
                        {
                            continue;
                        }

                        try
                        {
                            foreach (string file in files)
                            {
                                string filePath = file.Replace('\\', '/');
                                string fileName = Path.GetFileName(filePath);
                                if (fileName.Length == 0 || fileName[0] == '~' || fileName[0] == '.')
                                {
                                    continue;
                                }

                                // 扩展名与原版 DefaultAssetFactory 一样区分大小写
                                if (Array.IndexOf(PackageAsset.kExtensions, Path.GetExtension(filePath)) < 0)
                                {
                                    continue;
                                }

                                PackageJob job = new PackageJob(filePath, StatePending);
                                if (session.Jobs.TryAdd(filePath, job))
                                {
                                    Interlocked.Increment(ref session.Queued);
                                    Interlocked.Increment(ref s_PackagesQueued);
                                    session.Queue.Add(job);
                                }
                                else
                                {
                                    job.Done.Dispose();
                                }
                            }
                        }
                        catch (Exception ex) when (ex is UnauthorizedAccessException || ex is DirectoryNotFoundException || ex is IOException)
                        {
                            // 与原版一样跳过读不了的目录
                        }

                        for (int i = 0; i < directories.Length; i++)
                        {
                            string name = Path.GetFileName(directories[i]);
                            if (name.Length > 0 && name[0] != '~' && name[0] != '.' && !name.Equals(".packages", StringComparison.Ordinal))
                            {
                                stack.Add(directories[i]);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                // 规划失败只影响预解析覆盖面，未登记的包回放时走原版
                Interlocked.Increment(ref s_Errors);
                Mod.Logger.Info($"[M2] 会话 #{session.Id} 规划包列表异常（未登记的包交回原版）：{ex.GetType().Name}: {ex.Message}");
            }
            finally
            {
                try
                {
                    session.Queue.CompleteAdding();
                }
                catch
                {
                    // 忽略
                }
            }
        }

        private static void WorkerLoop(PreparseSession session)
        {
            try
            {
                foreach (PackageJob job in session.Queue.GetConsumingEnumerable(session.Cts.Token))
                {
                    if (Interlocked.CompareExchange(ref job.State, StateParsing, StatePending) != StatePending)
                    {
                        // 回放线程已认领（直走原版）
                        continue;
                    }

                    long start = Stopwatch.GetTimestamp();
                    try
                    {
                        job.Result = ParsePackage(job, session);
                        Volatile.Write(ref job.State, StateReady);
                        Interlocked.Increment(ref session.Parsed);
                        Interlocked.Increment(ref s_PackagesParsed);
                    }
                    catch (Exception ex)
                    {
                        string reason = ex is OperationCanceledException ? "Canceled" : ex.GetType().Name;
                        job.FailReason = reason;
                        Volatile.Write(ref job.State, StateFailed);
                        Interlocked.Increment(ref session.Failed);
                        s_ParseFailures.AddOrUpdate(reason, 1, (_, v) => v + 1);
                    }
                    finally
                    {
                        long elapsed = Stopwatch.GetTimestamp() - start;
                        Interlocked.Add(ref session.ParseTicks, elapsed);
                        Interlocked.Add(ref s_ParseTicks, elapsed);
                        job.Done.Set();
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // 会话结束
            }
            catch (Exception ex)
            {
                Interlocked.Increment(ref s_Errors);
                Mod.Logger.Info($"[M2] 会话 #{session.Id} 工作线程异常退出（其余包交回原版）：{ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>
        /// 后台纯 IO 解析单个包（红线 4）：中央目录原序记录条目；同名 <c>.cid</c> 读出 GUID；
        /// 仅对 <c>!IsDirectory &amp;&amp; Stored &amp;&amp; !*.cid</c> 调 <c>LocateEntry</c>；两类读取按本地头偏移升序单遍进行。
        /// 任何异常都让该包交回原版，由原版照原样处理。
        /// </summary>
        private static ParsedPackage ParsePackage(PackageJob job, PreparseSession session)
        {
            string path = job.Path;
            using (FileStream fs = LongFile.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, null))
            {
                ParsedPackage parsed = new ParsedPackage
                {
                    Length = fs.Length,
                    LastWriteTicks = LongFile.GetLastWriteTimeUtc(path).Ticks
                };

                // 与原版 L524 同一重载（Stream）：空文件得到空条目表而不是异常
                using (ZipFile zipFile = new ZipFile((Stream)fs))
                {
                    List<RawEntry> entries = new List<RawEntry>();
                    List<ZipEntry> zipEntries = new List<ZipEntry>();
                    HashSet<string> seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (ZipEntry entry in zipFile)
                    {
                        string name = entry.Name;
                        if (parsed.DuplicateName == null && !seenNames.Add(name))
                        {
                            // 原版 ToDictionary 会抛异常：整包交回原版
                            parsed.DuplicateName = name;
                        }

                        // CompressedSize 取中央目录值，与原版求实参时先读 CompressedSize 再调 LocateEntry 的次序一致
                        entries.Add(new RawEntry
                        {
                            Name = name,
                            IsDirectory = entry.IsDirectory,
                            Method = entry.CompressionMethod,
                            CompressedSize = entry.CompressedSize,
                            DataOffset = -1L
                        });
                        zipEntries.Add(entry);
                    }

                    parsed.Entries = entries.ToArray();
                    Interlocked.Increment(ref job.Progress);
                    if (parsed.DuplicateName != null)
                    {
                        return parsed;
                    }

                    List<int> ioPass = new List<int>(zipEntries.Count);
                    for (int i = 0; i < zipEntries.Count; i++)
                    {
                        RawEntry e = parsed.Entries[i];
                        if (e.IsDirectory)
                        {
                            continue;
                        }
                        if (e.Name.EndsWith(".cid", StringComparison.OrdinalIgnoreCase) || e.Method == CompressionMethod.Stored)
                        {
                            ioPass.Add(i);
                        }
                    }

                    // 按本地头偏移升序单遍读取，偏移相同时按中央目录序
                    ioPass.Sort((a, b) =>
                    {
                        int c = zipEntries[a].Offset.CompareTo(zipEntries[b].Offset);
                        return c != 0 ? c : a.CompareTo(b);
                    });

                    Dictionary<string, Colossal.Hash128> cidHashes = new Dictionary<string, Colossal.Hash128>(StringComparer.OrdinalIgnoreCase);
                    for (int k = 0; k < ioPass.Count; k++)
                    {
                        if (k % CancelCheckInterval == 0 && session.IsCanceled)
                        {
                            throw new OperationCanceledException();
                        }

                        Interlocked.Increment(ref job.Progress);
                        int index = ioPass[k];
                        ZipEntry entry = zipEntries[index];
                        if (parsed.Entries[index].Name.EndsWith(".cid", StringComparison.OrdinalIgnoreCase))
                        {
                            // 与原版 L540-L544 相同的读法：解析失败不记，回放时按默认 GUID 交给 AddEntry
                            using (StreamReader reader = new StreamReader(zipFile.GetInputStream(entry)))
                            {
                                if (Colossal.Hash128.TryParse(reader.ReadToEnd(), out Colossal.Hash128 hash))
                                {
                                    cidHashes[parsed.Entries[index].Name] = hash;
                                }
                            }
                        }
                        else
                        {
                            parsed.Entries[index].DataOffset = zipFile.LocateEntry(entry);
                        }
                    }

                    parsed.CidHashes = cidHashes;
                    return parsed;
                }
            }
        }

        // === 回放：PopulateFromPackage 前缀 ===

        private static bool PopulateFromPackage_Prefix(
            FileSystemDataSource __instance,
            bool warnCollision,
            bool priorityData,
            Colossal.Hash128 packageGuid,
            long offset,
            List<(Type, Identifier)> newData,
            int relativePathStartOverride,
            out bool __state)
        {
            __state = false;
            if (!s_Active || Volatile.Read(ref s_Disabled) != 0)
            {
                return true;
            }

            // 只接管 PDX 顶层包；嵌套子包（offset != 0）与带 newData 的调用照原版，短路作用域沿用外层
            if (offset != 0L || newData != null || !(__instance is ParadoxModsDataSource))
            {
                return true;
            }

            FileSystemDataSource.EntryInfo fi;
            try
            {
                ConcurrentDictionary<Colossal.Hash128, FileSystemDataSource.EntryInfo> map = s_GuidMapRef(__instance);
                if (map == null || !map.TryGetValue(packageGuid, out fi) || fi == null || fi.isPackaged)
                {
                    // 包条目缺失时由原版照原样提前返回
                    return true;
                }
            }
            catch (Exception ex)
            {
                DisableForSession(ex);
                return true;
            }

            if (s_PreparseEnabled)
            {
                bool replayStarted = false;
                try
                {
                    if (TryReplay(__instance, fi, warnCollision, priorityData, packageGuid, offset, newData, relativePathStartOverride, ref replayStarted))
                    {
                        return false;
                    }
                }
                catch (Exception ex)
                {
                    DisableForSession(ex);
                    if (replayStarted)
                    {
                        // 已经开始登记，不能再让原版重复登记
                        return false;
                    }
                    return true;
                }
            }

            if (s_ShortCircuitEnabled)
            {
                PushScope(__instance, fi.path);
                __state = true;
            }
            return true;
        }

        private static Exception PopulateFromPackage_Finalizer(bool __state, Exception __exception)
        {
            if (__state)
            {
                PopScope();
            }
            return __exception;
        }

        /// <summary>
        /// 取得已解析结果并按原版顺序回放。返回 <c>false</c> 表示交回原版（原因已计数）；
        /// 一旦开始调用 <c>AddEntry</c> 就把 <paramref name="replayStarted"/> 置真，之后不得再交回原版。
        /// </summary>
        private static bool TryReplay(
            FileSystemDataSource ds,
            FileSystemDataSource.EntryInfo fi,
            bool warnCollision,
            bool priorityData,
            Colossal.Hash128 packageGuid,
            long offset,
            List<(Type, Identifier)> newData,
            int relativePathStartOverride,
            ref bool replayStarted)
        {
            PreparseSession session = Volatile.Read(ref s_Session);
            if (session == null || !session.TryAddRef())
            {
                return false;
            }

            try
            {
                return TryReplayWithSession(
                    session, ds, fi, warnCollision, priorityData, packageGuid, offset, newData, relativePathStartOverride, ref replayStarted);
            }
            finally
            {
                session.Release();
            }
        }

        private static bool TryReplayWithSession(
            PreparseSession session,
            FileSystemDataSource ds,
            FileSystemDataSource.EntryInfo fi,
            bool warnCollision,
            bool priorityData,
            Colossal.Hash128 packageGuid,
            long offset,
            List<(Type, Identifier)> newData,
            int relativePathStartOverride,
            ref bool replayStarted)
        {
            long start = Stopwatch.GetTimestamp();
            string path = fi.path;

            // 未登记的包占位为"已认领"，规划线程稍后见到同一路径就不再入队
            PackageJob placeholder = new PackageJob(path, StateClaimed);
            PackageJob job = session.Jobs.GetOrAdd(path, placeholder);
            if (object.ReferenceEquals(job, placeholder))
            {
                RecordFallback(session, "NotQueued");
                return false;
            }
            placeholder.Done.Dispose();

            if (!AcquireResult(session, job, out ParsedPackage parsed))
            {
                return false;
            }

            if (parsed == null)
            {
                RecordFallback(session, "NoResult");
                return false;
            }

            if (parsed.DuplicateName != null)
            {
                RecordFallback(session, "DuplicateEntryName");
                return false;
            }

            // 在原线程用当前 assetFactory 完成排序、过滤与预检；会触发原版告警的包整包交回原版
            List<ReplayItem> items;
            string planFailure;
            try
            {
                items = BuildReplayPlan(ds.assetFactory, parsed, out planFailure);
            }
            catch (Exception ex)
            {
                // 例如条目名含非法路径字符：原版在 SortEntries 里同样会抛，交回原版照原样处理
                RecordFallback(session, "Plan:" + ex.GetType().Name);
                return false;
            }

            if (items == null)
            {
                RecordFallback(session, planFailure);
                return false;
            }

            // 与原版 L524 相同的句柄（LongFile.OpenRead = FileShare.Read）：回放期间文件不可删改，IsPersistent 短路据此成立
            FileStream handle;
            try
            {
                handle = LongFile.OpenRead(path);
            }
            catch (Exception ex)
            {
                RecordFallback(session, "Open:" + ex.GetType().Name);
                return false;
            }

            try
            {
                bool unchanged;
                try
                {
                    unchanged = handle.Length == parsed.Length && LongFile.GetLastWriteTimeUtc(path).Ticks == parsed.LastWriteTicks;
                }
                catch (Exception ex)
                {
                    RecordFallback(session, "Identity:" + ex.GetType().Name);
                    return false;
                }

                if (!unchanged)
                {
                    RecordFallback(session, "FileChanged");
                    return false;
                }

                string dataSourceTypeName = ds.GetType().Name;
                long overhead = Stopwatch.GetTimestamp() - start;
                Interlocked.Add(ref s_ReplayOverheadTicks, overhead);

                bool pushed = false;
                if (s_ShortCircuitEnabled)
                {
                    PushScope(ds, path);
                    pushed = true;
                }

                replayStarted = true;
                try
                {
                    for (int i = 0; i < items.Count; i++)
                    {
                        ReplayItem item = items[i];
                        try
                        {
                            // 与原版 L548 完全相同的实参
                            s_AddEntry(
                                ds,
                                DataSourceModification.Added,
                                warnCollision,
                                path,
                                item.Type,
                                item.Size,
                                offset + item.DataOffset,
                                priorityData,
                                item.Guid,
                                packageGuid,
                                item.Name,
                                false,
                                newData,
                                relativePathStartOverride);
                        }
                        catch (Exception exception)
                        {
                            // 与原版 L560-L563 相同的错误日志
                            s_FsLog.Error(exception, "Failed to add '" + item.Name + "' to '" + dataSourceTypeName + "' data source");
                        }
                    }
                }
                finally
                {
                    if (pushed)
                    {
                        PopScope();
                    }
                }

                Interlocked.Increment(ref session.Replayed);
                Interlocked.Increment(ref s_Replayed);
                Interlocked.Add(ref session.ReplayedEntries, items.Count);
                Interlocked.Add(ref s_ReplayedEntries, items.Count);
                return true;
            }
            finally
            {
                handle.Dispose();
            }
        }

        /// <summary>
        /// 按任务状态取得解析结果：未开始的由回放线程认领并交回原版，解析中的限时等待，失败或已被认领的交回原版。
        /// </summary>
        private static bool AcquireResult(PreparseSession session, PackageJob job, out ParsedPackage parsed)
        {
            parsed = null;
            bool waited = false;
            while (true)
            {
                int state = Volatile.Read(ref job.State);
                switch (state)
                {
                    case StatePending:
                        if (Interlocked.CompareExchange(ref job.State, StateClaimed, StatePending) == StatePending)
                        {
                            RecordFallback(session, "NotStarted");
                            return false;
                        }
                        continue;

                    case StateParsing:
                        if (waited || !WaitForJob(session, job))
                        {
                            // 后台长时间没有进展，或会话已结束、游戏正在退出
                            RecordFallback(session, session.IsCanceled ? "WaitCanceled" : "WaitStalled");
                            return false;
                        }
                        waited = true;
                        continue;

                    case StateReady:
                        if (Interlocked.CompareExchange(ref job.State, StateConsumed, StateReady) != StateReady)
                        {
                            continue;
                        }
                        parsed = job.Result;
                        job.Result = null;
                        return true;

                    case StateFailed:
                        RecordFallback(session, "ParseFailed:" + (job.FailReason ?? "?"));
                        return false;

                    case StateConsumed:
                        RecordFallback(session, "AlreadyConsumed");
                        return false;

                    default:
                        RecordFallback(session, "Claimed");
                        return false;
                }
            }
        }

        /// <summary>
        /// 等待解析中的包：后台仍在推进就一直等（交回原版要从头再读一遍，冷启动下只会更慢）；
        /// 连续 <see cref="FastLoadConfig.PreparseWaitTimeoutMs"/> 没有进展、会话结束或游戏退出时放弃。
        /// </summary>
        private static bool WaitForJob(PreparseSession session, PackageJob job)
        {
            long start = Stopwatch.GetTimestamp();
            long stallLimitTicks = (long)(s_WaitTimeoutMs / TicksToMs);
            int lastProgress = Volatile.Read(ref job.Progress);
            long lastProgressAt = start;
            bool done = false;
            try
            {
                while (!done)
                {
                    done = job.Done.Wait(WaitSliceMs);
                    if (done || session.IsCanceled)
                    {
                        break;
                    }

                    long now = Stopwatch.GetTimestamp();
                    int progress = Volatile.Read(ref job.Progress);
                    if (progress != lastProgress)
                    {
                        lastProgress = progress;
                        lastProgressAt = now;
                    }
                    else if (now - lastProgressAt >= stallLimitTicks)
                    {
                        break;
                    }
                }
            }
            finally
            {
                long elapsed = Stopwatch.GetTimestamp() - start;
                Interlocked.Increment(ref session.Waits);
                Interlocked.Add(ref session.WaitTicks, elapsed);
                Interlocked.Increment(ref s_Waits);
                Interlocked.Add(ref s_WaitTicks, elapsed);
                UpdateMax(ref s_MaxWaitTicks, elapsed);
            }
            return done;
        }

        /// <summary>
        /// 等价于原版 <c>DataSourceCommon.SortEntries</c> 的稳定排序（LINQ <c>OrderBy</c>，键 = 能解析类型时取 <c>GetOrderForType</c>，否则 <c>int.MaxValue</c>）
        /// 与 L530-L558 的逐条过滤。出现原版会告警的条目（受支持扩展名却非 Stored、受支持扩展名却解析不出类型）或缺数据偏移时返回 <c>null</c>。
        /// </summary>
        private static List<ReplayItem> BuildReplayPlan(IAssetFactory factory, ParsedPackage parsed, out string failure)
        {
            failure = null;
            RawEntry[] entries = parsed.Entries;
            IReadOnlyCollection<string> supportedExtensions = factory.GetSupportedExtensions();
            IEnumerable<int> sorted = Enumerable.Range(0, entries.Length)
                .OrderBy(i => factory.GetAssetType(Path.GetExtension(entries[i].Name), out Type t) ? s_GetOrderForType(t) : int.MaxValue);

            List<ReplayItem> items = new List<ReplayItem>(entries.Length);
            foreach (int index in sorted)
            {
                RawEntry entry = entries[index];
                string extension = Path.GetExtension(entry.Name);
                if (!supportedExtensions.Contains(extension))
                {
                    // L531 静默跳过（.cid、目录等）
                    continue;
                }

                if (entry.Method != CompressionMethod.Stored)
                {
                    failure = "Precheck:NonStored";
                    return null;
                }

                if (!factory.GetAssetType(extension, out Type type))
                {
                    failure = "Precheck:NoAssetType";
                    return null;
                }

                if (entry.DataOffset < 0L)
                {
                    failure = "Precheck:NoOffset";
                    return null;
                }

                Colossal.Hash128 guid = default(Colossal.Hash128);
                if (parsed.CidHashes != null && parsed.CidHashes.TryGetValue(entry.Name + ".cid", out Colossal.Hash128 found))
                {
                    guid = found;
                }

                items.Add(new ReplayItem
                {
                    Name = entry.Name,
                    Type = type,
                    Size = entry.CompressedSize,
                    DataOffset = entry.DataOffset,
                    Guid = guid
                });
            }

            return items;
        }

        // === IsPersistent 短路 ===

        private static void PushScope(FileSystemDataSource source, string path)
        {
            List<KeyValuePair<FileSystemDataSource, string>> scopes = t_Scopes;
            if (scopes == null)
            {
                scopes = new List<KeyValuePair<FileSystemDataSource, string>>(2);
                t_Scopes = scopes;
            }
            scopes.Add(new KeyValuePair<FileSystemDataSource, string>(source, path));
        }

        private static void PopScope()
        {
            List<KeyValuePair<FileSystemDataSource, string>> scopes = t_Scopes;
            if (scopes != null && scopes.Count > 0)
            {
                scopes.RemoveAt(scopes.Count - 1);
            }
        }

        private static bool IsPersistent_Prefix(FileSystemDataSource __instance, Colossal.Hash128 guid, ref bool __result)
        {
            List<KeyValuePair<FileSystemDataSource, string>> scopes = t_Scopes;
            if (!s_Active || scopes == null || scopes.Count == 0 || Volatile.Read(ref s_Disabled) != 0)
            {
                return true;
            }

            try
            {
                // 原版：guid 无效或查不到条目时返回 false，照原版走
                if (!guid.isValid)
                {
                    return true;
                }

                ConcurrentDictionary<Colossal.Hash128, FileSystemDataSource.EntryInfo> map = s_GuidMapRef(__instance);
                if (map == null || !map.TryGetValue(guid, out FileSystemDataSource.EntryInfo fi) || fi == null)
                {
                    return true;
                }

                string entryPath = fi.path;
                for (int i = scopes.Count - 1; i >= 0; i--)
                {
                    KeyValuePair<FileSystemDataSource, string> scope = scopes[i];
                    if (object.ReferenceEquals(scope.Key, __instance) && string.Equals(scope.Value, entryPath, StringComparison.Ordinal))
                    {
                        // 本线程正持有该包的 FileShare.Read 句柄，原版 LongFile.Exists 必为 true
                        __result = true;
                        Interlocked.Increment(ref s_ShortCircuitHits);
                        return false;
                    }
                }
            }
            catch (Exception ex)
            {
                DisableForSession(ex);
            }

            return true;
        }

        #endregion

        #region Nested Types

        // === 数据结构 ===

        private sealed class PreparseSession
        {
            public readonly int Id;
            public readonly string[] Roots;
            public readonly CancellationTokenSource Cts;
            public readonly CancellationToken Termination;
            public readonly long StartTimestamp = Stopwatch.GetTimestamp();
            public readonly ConcurrentDictionary<string, PackageJob> Jobs
                = new ConcurrentDictionary<string, PackageJob>(StringComparer.OrdinalIgnoreCase);
            public readonly BlockingCollection<PackageJob> Queue
                = new BlockingCollection<PackageJob>(new ConcurrentQueue<PackageJob>());
            public readonly ConcurrentDictionary<string, long> FallbackReasons
                = new ConcurrentDictionary<string, long>(StringComparer.Ordinal);

            private int m_RefCount = 1;

            public int Queued;
            public int Parsed;
            public int Failed;
            public int Replayed;
            public int Waits;
            public long ParseTicks;
            public long WaitTicks;
            public long ReplayedEntries;

            public PreparseSession(int id, string[] roots, CancellationToken termination)
            {
                Id = id;
                Roots = roots;
                Termination = termination;
                // 链接游戏退出令牌：WorkerLoop 阻塞读队列时退出游戏也会立刻解除阻塞
                Cts = termination.CanBeCanceled
                    ? CancellationTokenSource.CreateLinkedTokenSource(termination)
                    : new CancellationTokenSource();
            }

            public bool IsCanceled => Cts.IsCancellationRequested || Termination.IsCancellationRequested;

            public bool TryAddRef()
            {
                while (true)
                {
                    int current = Volatile.Read(ref m_RefCount);
                    if (current <= 0)
                    {
                        return false;
                    }
                    if (Interlocked.CompareExchange(ref m_RefCount, current + 1, current) == current)
                    {
                        return true;
                    }
                }
            }

            public void Release()
            {
                if (Interlocked.Decrement(ref m_RefCount) != 0)
                {
                    return;
                }

                foreach (KeyValuePair<string, PackageJob> kv in Jobs)
                {
                    kv.Value.Result = null;
                    try
                    {
                        kv.Value.Done.Dispose();
                    }
                    catch
                    {
                        // 忽略
                    }
                }
                Jobs.Clear();

                try
                {
                    Queue.Dispose();
                }
                catch
                {
                    // 忽略
                }

                try
                {
                    Cts.Dispose();
                }
                catch
                {
                    // 忽略
                }
            }
        }

        private sealed class PackageJob
        {
            public readonly string Path;
            public readonly ManualResetEventSlim Done = new ManualResetEventSlim(false);
            public int State;
            public int Progress;
            public ParsedPackage Result;
            public string FailReason;

            public PackageJob(string path, int state)
            {
                Path = path;
                State = state;
            }
        }

        private sealed class ParsedPackage
        {
            public long Length;
            public long LastWriteTicks;
            public RawEntry[] Entries;
            public Dictionary<string, Colossal.Hash128> CidHashes;
            public string DuplicateName;
        }

        private struct RawEntry
        {
            public string Name;
            public bool IsDirectory;
            public CompressionMethod Method;
            public long CompressedSize;
            public long DataOffset;
        }

        private struct ReplayItem
        {
            public string Name;
            public Type Type;
            public long Size;
            public long DataOffset;
            public Colossal.Hash128 Guid;
        }

        #endregion
    }
}
