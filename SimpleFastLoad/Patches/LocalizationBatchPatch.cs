using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Colossal;
using Colossal.Core;
using Colossal.IO.AssetDatabase;
using Colossal.Localization;
using HarmonyLib;
using SimpleFastLoad.Core;

namespace SimpleFastLoad.Patches
{
    /// <summary>
    /// M2c：PDX Mod 语言文件登记与移除加速（计划 §4 1.4、1.4b，红线 9、D9 ①）。
    /// 新增与启动场景不改变词典内容；移除场景的词典与"按最终语言源重新构建"一致。
    /// <para>
    /// ① 回退语言源增量合并：界面语言不是回退语言（en-US）时，原版每登记一个回退语言源，都把整个回退词典 <c>MergeFrom</c>
    /// 进活跃词典（<c>TryAdd</c>，已有的键不覆盖），9 个地区包约 2,100 次、每次遍历十余万个键。回退词典原有的键此前都已合并进活跃词典，
    /// 能新增的只有这个源刚写入的键，因此改为只把这些键里活跃词典还没有的补进去，结果与原版逐键相同。
    /// 回退词典被整体重建（<c>RemoveSource</c> 回退分支等）、活跃词典换了对象或条目变少时，下一次改走原版整表合并。
    /// </para>
    /// <para>
    /// ② 活跃词典变更通知合并：在 <c>ParadoxModsDataSource</c> 的 <c>PopulateFromDirectory</c>（同步方法）里，
    /// 活跃语言源登记后的通知先记下，与移除后的重建通知一起在下一帧补发 1 次；订阅方（界面绑定、PDX 模组界面语言等）只看到最终状态。
    /// </para>
    /// <para>
    /// ③ 新建语言资产跳过重复读头：工厂新建资产时先 <c>AddAsset</c>（通知链里取 <c>localeId</c> 已读过一次表头），
    /// 紧接着 <c>PostCreate</c> 又无条件重读。只在同一次 PDX 13 参 <c>AddEntry</c> 内、首次读头成功后紧跟的那次 <c>PostCreate</c> 跳过。
    /// </para>
    /// <para>
    /// ④ 移除语言源延迟重建（1.4b）：停用地区包时原版每移除一个活跃或回退语言源，都清空并重建整本词典（活跃分支还发通知），
    /// 切回轻播放集约 2,600 次、二三十秒。改为在 PDX 删除条目（3 参 <c>DeleteEntry</c>，<c>Deleted</c>、不删盘）的作用域里
    /// 只把源移出列表并记下哪本词典脏了，到下一帧，或在登记新源、扫描目录、启用条目、切换或重载语言、作用域外移除之前，
    /// 统一按"先回退词典、后活跃词典"重建 1 次并补发 1 次通知。
    /// </para>
    /// <para>
    /// 实现：转译 <c>AddSourceInternal</c>，只换掉回退分支的 <c>LoadLocaleSource</c>、<c>AddMissingEntriesFromFallback</c>
    /// 与活跃分支的 <c>NotifyActiveDictionaryChanged</c> 三处调用，其余照原版执行；回退源写入的键由 <c>LocalizationDictionary.Add</c>
    /// 后缀记下。移除由 <c>RemoveSource</c> 前缀在删除作用域内接管，重建调用原版 <c>LoadLocale</c>。
    /// </para>
    /// </summary>
    public static class LocalizationBatchPatch
    {
        #region Constants

        /// <summary>
        /// 模块注册名。
        /// </summary>
        public const string ModuleName = "M2c:LocalizationBatch";

        // 1.7.0f 基线：0.3 起每局启动诊断一致（SimpleFastLoad.log 的 [IlFingerprint] M2c 行）
        private const string ExpectedAddSourceInternalSha256 = "c837aa5fd1195ecc57885f855c312bc96b29a83f1d2dd81b37befc47dbbba51a";
        private const string ExpectedPostCreateSha256 = "19d3223849bcd13defbb8d8b7c82076404cb3e8070784c7bbddd0df003d21b4b";

        // 1.4b：删除作用域内由前缀接管 RemoveSource 的移除与分支判断，原方法有改动即停用（基线同为 0.3 起的 [IlFingerprint] 行）
        private const string ExpectedRemoveSourceSha256 = "fc327f4ab0ca1e97f80f5de5ab9faab93727fc41daba76022c6c5d38459787f5";

        private const BindingFlags InstancePublic = BindingFlags.Instance | BindingFlags.Public;
        private const BindingFlags InstanceNonPublic = BindingFlags.Instance | BindingFlags.NonPublic;

        private static readonly double TicksToMs = 1000.0 / Stopwatch.Frequency;

        #endregion

        #region Fields

        // --- 运行期状态 ---
        private static volatile bool s_Active;
        private static volatile bool s_Installed;
        private static volatile bool s_InstallingTranspiler;
        private static int s_Disabled;

        // --- 安装时解析的原版成员 ---
        private static FieldInfo s_FallbackField;
        private static FieldInfo s_SuppressEventsField;
        private static MethodInfo s_LoadLocaleSourceMethod;
        private static MethodInfo s_AddMissingMethod;
        private static MethodInfo s_NotifyMethod;
        private static Action<LocalizationManager, IDictionarySource, LocalizationDictionary> s_LoadLocaleSource;
        private static Action<LocalizationManager, LocalizationDictionary> s_AddMissingEntriesFromFallback;
        private static Action<LocalizationManager> s_NotifyActiveDictionaryChanged;
        private static FieldInfo s_LocaleInfosField;
        private static FieldInfo s_LocaleInfoSourcesField;
        private static MethodInfo s_LoadLocaleMethod;

        // --- 增量合并的前提：回退词典的键都已在活跃词典里（锁内读写；原版本身同一时刻只在一个线程上改词典） ---
        private static readonly object s_SyncLock = new object();
        private static LocalizationDictionary s_SyncedActive;
        private static int s_SyncedActiveCount;
        private static bool s_FallbackRebuilt;

        // 正在记录回退源写入键的调用数：为 0 时 Add 后缀直接返回，不读线程静态字段
        private static int s_RecordingDepth;

        [ThreadStatic] private static LocalizationDictionary t_RecordTarget;
        [ThreadStatic] private static List<string> t_RecordKeys;
        [ThreadStatic] private static LocalizationDictionary t_PendingMergeFallback;
        [ThreadStatic] private static List<string> t_PendingMergeKeys;

        // 通知合并：本线程上 PDX PopulateFromDirectory 的嵌套深度；各线程合计（下一帧重建据此避开别的线程正在登记的词典）
        [ThreadStatic] private static int t_NotifyScopeDepth;
        private static int s_PdxScopesActive;

        // 启动早期在线程池里跑的整轮 PDX 扫描。两个 Mod 的目录之间 s_PdxScopesActive 会归零，只靠它挡不住下一帧回调
        private static Task s_OffThreadPopulate;

        // 下一帧统一补发：待补发通知的管理器、下一帧回调登记锁与句柄
        private static LocalizationManager s_PendingNotify;
        private static readonly object s_NextFrameLock = new object();
        private static int s_NextFrameScheduled;
        private static Guid s_NextFrameGuid;
        private static readonly Func<bool> s_NextFrameUpdater = OnNextFrame;

        // 移除延迟重建（1.4b）：本线程上 PDX 删除作用域的嵌套深度；脏标志锁内读写，s_DirtyFlag 供无锁快速判断
        [ThreadStatic] private static int t_DeleteScopeDepth;
        private static readonly object s_DirtyLock = new object();
        private static LocalizationManager s_DirtyManager;
        private static bool s_FallbackDirty;
        private static bool s_ActiveDirty;
        private static int s_DirtyFlag;

        // 读头去重：本线程上 PDX 13 参 AddEntry 的嵌套深度，以及首次读头成功、等待紧跟的 PostCreate 的资产
        [ThreadStatic] private static int t_PdxAddEntryDepth;
        [ThreadStatic] private static LocaleAsset t_HeaderSlot;

        // --- 统计 ---
        private static long s_FallbackLoads;
        private static long s_IncrementalMerges;
        private static long s_FullMerges;
        private static long s_KeysRecorded;
        private static long s_KeysAdded;
        private static long s_MergeTicks;
        private static long s_FallbackRebuilds;
        private static long s_NotifyDeferred;
        private static long s_NotifyEmitted;
        private static long s_NotifyDirect;
        private static long s_NotifyVanillaSuppressed;
        private static long s_NotifyErrors;
        private static long s_HeaderSlots;
        private static long s_PostCreateSkipped;
        private static long s_RemoveDeferredActive;
        private static long s_RemoveDeferredFallback;
        private static long s_Flushes;
        private static long s_FlushRebuildsFallback;
        private static long s_FlushRebuildsActive;
        private static long s_FlushTicks;
        private static long s_FlushPostponed;
        private static long s_NextFrameRuns;
        private static long s_DirtyClearedByReload;
        private static long s_Errors;
        private static readonly ConcurrentDictionary<string, long> s_FullMergeReasons
            = new ConcurrentDictionary<string, long>(StringComparer.Ordinal);
        private static readonly ConcurrentDictionary<string, long> s_FlushReasons
            = new ConcurrentDictionary<string, long>(StringComparer.Ordinal);

        /// <summary>
        /// 本会话是否已安装 M2c（卸载后仍为 <c>true</c>，供退出报告读取统计）。
        /// </summary>
        public static bool IsInstalled => s_Installed;

        #endregion

        #region Lifecycle

        /// <summary>
        /// 安装 M2c 补丁并返回卸载清理委托。
        /// 补丁目标或私有成员缺失、<c>AddSourceInternal</c>／<c>RemoveSource</c>／<c>LocaleAsset.PostCreate</c> 的 IL 指纹不符、
        /// 转译点布局与 1.7.0f 不同时抛出 <see cref="ModuleGuardException"/>（引导器只记一行 WARN 并停用本模块）；
        /// 其余挂载失败照常抛出，由引导器撤下已挂上的补丁。
        /// </summary>
        public static Action Install(Harmony harmony, FastLoadConfig config)
        {
            if (harmony == null)
            {
                throw new ArgumentNullException(nameof(harmony));
            }

            // === 目标解析（逐个显式绑定参数类型，防重载歧义） ===
            MethodInfo addSourceInternal = typeof(LocalizationManager).GetMethod(
                "AddSourceInternal", InstanceNonPublic, null, new[] { typeof(string), typeof(IDictionarySource) }, null);
            MethodInfo loadLocaleSource = typeof(LocalizationManager).GetMethod(
                "LoadLocaleSource", InstanceNonPublic, null, new[] { typeof(IDictionarySource), typeof(LocalizationDictionary) }, null);
            MethodInfo addMissing = typeof(LocalizationManager).GetMethod(
                "AddMissingEntriesFromFallback", InstanceNonPublic, null, new[] { typeof(LocalizationDictionary) }, null);
            MethodInfo notify = typeof(LocalizationManager).GetMethod(
                "NotifyActiveDictionaryChanged", InstanceNonPublic, null, Type.EmptyTypes, null);
            MethodInfo loadLocale = FindLoadLocale();
            MethodInfo dictionaryAdd = typeof(LocalizationDictionary).GetMethod(
                "Add", InstancePublic, null, new[] { typeof(string), typeof(string), typeof(bool) }, null);
            MethodInfo populateFromDirectory = typeof(FileSystemDataSource).GetMethod(
                "PopulateFromDirectory",
                InstanceNonPublic,
                null,
                new[] { typeof(string), typeof(bool), typeof(CancellationToken), typeof(List<(Type, Identifier)>), typeof(int) },
                null);
            MethodInfo populate = typeof(ParadoxModsDataSource).GetMethod("Populate", InstancePublic, null, Type.EmptyTypes, null);
            MethodInfo addEntry = typeof(FileSystemDataSource).GetMethod(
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
            MethodInfo readHeader = typeof(LocaleAsset).GetMethod("ReadHeader", InstanceNonPublic, null, Type.EmptyTypes, null);
            MethodInfo postCreate = typeof(LocaleAsset).GetMethod("PostCreate", InstancePublic, null, Type.EmptyTypes, null);
            FieldInfo fallbackField = typeof(LocalizationManager).GetField("m_FallbackDictionary", InstanceNonPublic);
            FieldInfo suppressField = typeof(LocalizationManager).GetField("m_SuppressEvents", InstanceNonPublic);

            // 1.4b 移除延迟重建：删除作用域（3 参 DeleteEntry，避开 1 参重载与 IL 很短的 RemoveEntry）、接管点与各刷新点
            MethodInfo deleteEntry = typeof(FileSystemDataSource).GetMethod(
                "DeleteEntry",
                InstanceNonPublic,
                null,
                new[] { typeof(DataSourceModification), typeof(Colossal.Hash128), typeof(bool) },
                null);
            MethodInfo removeSource = typeof(LocalizationManager).GetMethod(
                "RemoveSource", InstancePublic, null, new[] { typeof(string), typeof(IDictionarySource) }, null);
            MethodInfo clear = typeof(LocalizationManager).GetMethod("Clear", InstanceNonPublic, null, Type.EmptyTypes, null);
            MethodInfo setActiveLocale = typeof(LocalizationManager).GetMethod(
                "SetActiveLocale", InstancePublic, null, new[] { typeof(string) }, null);
            MethodInfo reloadActiveLocale = typeof(LocalizationManager).GetMethod(
                "ReloadActiveLocale", InstancePublic, null, Type.EmptyTypes, null);
            MethodInfo removeLocale = typeof(LocalizationManager).GetMethod(
                "RemoveLocale", InstancePublic, null, new[] { typeof(string) }, null);
            MethodInfo activateEntries = typeof(ParadoxModsDataSource).GetMethod(
                "InvokeOnEntryIsInActivePlaysetChanged",
                InstancePublic,
                null,
                new[] { typeof(IReadOnlyCollection<Colossal.Hash128>), typeof(bool) },
                null);
            FieldInfo localeInfosField = typeof(LocalizationManager).GetField("m_LocaleInfos", InstanceNonPublic);

            RequireTarget(addSourceInternal, "LocalizationManager.AddSourceInternal(string, IDictionarySource)");
            RequireTarget(loadLocaleSource, "LocalizationManager.LoadLocaleSource(IDictionarySource, LocalizationDictionary)");
            RequireTarget(addMissing, "LocalizationManager.AddMissingEntriesFromFallback(LocalizationDictionary)");
            RequireTarget(notify, "LocalizationManager.NotifyActiveDictionaryChanged()");
            RequireTarget(loadLocale, "LocalizationManager.LoadLocale(LocaleInfo, LocalizationDictionary)（须唯一）");
            RequireTarget(dictionaryAdd, "LocalizationDictionary.Add(string, string, bool)");
            RequireTarget(populateFromDirectory, "FileSystemDataSource.PopulateFromDirectory(5p)");
            RequireTarget(populate, "ParadoxModsDataSource.Populate()");
            if (populate.ReturnType != typeof(Task))
            {
                throw new ModuleGuardException("ParadoxModsDataSource.Populate 不再返回 Task，M2c 不启用");
            }

            RequireTarget(addEntry, "FileSystemDataSource.AddEntry(13p)");
            RequireTarget(readHeader, "LocaleAsset.ReadHeader()");
            RequireTarget(postCreate, "LocaleAsset.PostCreate()");
            RequireTarget(deleteEntry, "FileSystemDataSource.DeleteEntry(DataSourceModification, Hash128, bool)");
            RequireTarget(removeSource, "LocalizationManager.RemoveSource(string, IDictionarySource)");
            RequireTarget(clear, "LocalizationManager.Clear()");
            RequireTarget(setActiveLocale, "LocalizationManager.SetActiveLocale(string)");
            RequireTarget(reloadActiveLocale, "LocalizationManager.ReloadActiveLocale()");
            RequireTarget(removeLocale, "LocalizationManager.RemoveLocale(string)");
            RequireTarget(activateEntries, "ParadoxModsDataSource.InvokeOnEntryIsInActivePlaysetChanged(IReadOnlyCollection<Hash128>, bool)");
            if (postCreate.DeclaringType != typeof(LocaleAsset))
            {
                throw new ModuleGuardException("LocaleAsset 不再重写 PostCreate，M2c 不启用");
            }

            if (fallbackField == null || fallbackField.FieldType != typeof(LocalizationDictionary))
            {
                throw new ModuleGuardException("私有字段 LocalizationManager.m_FallbackDictionary 缺失或类型不符，M2c 不启用");
            }

            if (suppressField == null || suppressField.FieldType != typeof(bool))
            {
                throw new ModuleGuardException("私有字段 LocalizationManager.m_SuppressEvents 缺失或类型不符，M2c 不启用");
            }

            // LocaleInfo 是私有嵌套类型：以 LoadLocale 的第一个参数为准，m_LocaleInfos 与 m_Sources 的类型都要对得上
            Type localeInfoType = loadLocale.GetParameters()[0].ParameterType;
            FieldInfo sourcesField = localeInfoType.GetField("m_Sources", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (localeInfosField == null
                || localeInfosField.FieldType != typeof(Dictionary<,>).MakeGenericType(typeof(string), localeInfoType))
            {
                throw new ModuleGuardException("私有字段 LocalizationManager.m_LocaleInfos 缺失或类型不符，M2c 不启用");
            }

            if (sourcesField == null || sourcesField.FieldType != typeof(List<IDictionarySource>))
            {
                throw new ModuleGuardException("LocaleInfo.m_Sources 缺失或类型不符，M2c 不启用");
            }

            // === IL 指纹（D12）：AddSourceInternal 被转译、PostCreate 会被跳过、RemoveSource 在删除作用域内被接管，原方法有改动即停用 ===
            RequireFingerprint(addSourceInternal, ExpectedAddSourceInternalSha256, "LocalizationManager.AddSourceInternal");
            RequireFingerprint(postCreate, ExpectedPostCreateSha256, "LocaleAsset.PostCreate");
            RequireFingerprint(removeSource, ExpectedRemoveSourceSha256, "LocalizationManager.RemoveSource");

            // === 转译点：活跃分支载入、通知，回退分支载入、合并，依次各一处 ===
            List<CodeInstruction> original;
            try
            {
                original = PatchProcessor.GetOriginalInstructions(addSourceInternal);
            }
            catch (Exception ex)
            {
                throw new ModuleGuardException($"读取 LocalizationManager.AddSourceInternal 的 IL 失败（{ex.GetType().Name}: {ex.Message}），M2c 不启用");
            }

            string layoutError = DescribeLayoutError(original, loadLocaleSource, notify, addMissing, out _, out _, out _);
            if (layoutError != null)
            {
                throw new ModuleGuardException(layoutError + "，M2c 不启用");
            }

            // === 原版私有方法的委托（别的 Mod 给它们打的补丁照常生效） ===
            Action<LocalizationManager, IDictionarySource, LocalizationDictionary> loadLocaleSourceCall =
                (Action<LocalizationManager, IDictionarySource, LocalizationDictionary>)Delegate.CreateDelegate(
                    typeof(Action<LocalizationManager, IDictionarySource, LocalizationDictionary>), loadLocaleSource);
            Action<LocalizationManager, LocalizationDictionary> addMissingCall =
                (Action<LocalizationManager, LocalizationDictionary>)Delegate.CreateDelegate(
                    typeof(Action<LocalizationManager, LocalizationDictionary>), addMissing);
            Action<LocalizationManager> notifyCall =
                (Action<LocalizationManager>)Delegate.CreateDelegate(typeof(Action<LocalizationManager>), notify);

            ResetSessionState();
            s_FallbackField = fallbackField;
            s_SuppressEventsField = suppressField;
            s_LoadLocaleSourceMethod = loadLocaleSource;
            s_AddMissingMethod = addMissing;
            s_NotifyMethod = notify;
            s_LoadLocaleSource = loadLocaleSourceCall;
            s_AddMissingEntriesFromFallback = addMissingCall;
            s_NotifyActiveDictionaryChanged = notifyCall;
            s_LocaleInfosField = localeInfosField;
            s_LocaleInfoSourcesField = sourcesField;
            s_LoadLocaleMethod = loadLocale;

            // === 挂载：先挂只观察或没有脏标志时不动作的补丁，最后挂改变行为的 PostCreate 前缀、AddSourceInternal 转译与 RemoveSource 接管 ===
            harmony.Patch(
                dictionaryAdd,
                postfix: new HarmonyMethod(typeof(LocalizationBatchPatch), nameof(DictionaryAdd_Postfix)));
            harmony.Patch(
                loadLocale,
                prefix: new HarmonyMethod(typeof(LocalizationBatchPatch), nameof(LoadLocale_Prefix)),
                postfix: new HarmonyMethod(typeof(LocalizationBatchPatch), nameof(LoadLocale_Postfix)));
            harmony.Patch(
                populateFromDirectory,
                prefix: new HarmonyMethod(typeof(LocalizationBatchPatch), nameof(PopulateFromDirectory_Prefix)),
                finalizer: new HarmonyMethod(typeof(LocalizationBatchPatch), nameof(PopulateFromDirectory_Finalizer)));
            harmony.Patch(
                populate,
                postfix: new HarmonyMethod(typeof(LocalizationBatchPatch), nameof(Populate_Postfix)));
            harmony.Patch(
                addEntry,
                prefix: new HarmonyMethod(typeof(LocalizationBatchPatch), nameof(AddEntry_Prefix)),
                finalizer: new HarmonyMethod(typeof(LocalizationBatchPatch), nameof(AddEntry_Finalizer)));
            harmony.Patch(
                readHeader,
                prefix: new HarmonyMethod(typeof(LocalizationBatchPatch), nameof(ReadHeader_Prefix)),
                postfix: new HarmonyMethod(typeof(LocalizationBatchPatch), nameof(ReadHeader_Postfix)));
            harmony.Patch(
                deleteEntry,
                prefix: new HarmonyMethod(typeof(LocalizationBatchPatch), nameof(DeleteEntry_Prefix)),
                finalizer: new HarmonyMethod(typeof(LocalizationBatchPatch), nameof(DeleteEntry_Finalizer)));
            harmony.Patch(
                clear,
                prefix: new HarmonyMethod(typeof(LocalizationBatchPatch), nameof(Clear_Prefix)));

            // 刷新点：优先级最高，后面的前缀（含探针的影子校验）看到的已是重建后的词典
            harmony.Patch(
                setActiveLocale,
                prefix: new HarmonyMethod(typeof(LocalizationBatchPatch), nameof(SetActiveLocale_Prefix)) { priority = Priority.First });
            harmony.Patch(
                reloadActiveLocale,
                prefix: new HarmonyMethod(typeof(LocalizationBatchPatch), nameof(ReloadActiveLocale_Prefix)) { priority = Priority.First });
            harmony.Patch(
                removeLocale,
                prefix: new HarmonyMethod(typeof(LocalizationBatchPatch), nameof(RemoveLocale_Prefix)) { priority = Priority.First });
            harmony.Patch(
                activateEntries,
                prefix: new HarmonyMethod(typeof(LocalizationBatchPatch), nameof(ActivateEntries_Prefix)) { priority = Priority.First });

            // 优先级最低：探针的计时前缀先执行；别的前缀若已决定跳过原方法，本前缀也随之不执行（Harmony 2.2.2 PrefixAffectsOriginal）
            harmony.Patch(
                postCreate,
                prefix: new HarmonyMethod(typeof(LocalizationBatchPatch), nameof(PostCreate_Prefix)) { priority = Priority.Last },
                finalizer: new HarmonyMethod(typeof(LocalizationBatchPatch), nameof(PostCreate_Finalizer)));

            // 刷新点前缀与转译同一次挂载，免得重新转译一遍
            s_InstallingTranspiler = true;
            try
            {
                harmony.Patch(
                    addSourceInternal,
                    prefix: new HarmonyMethod(typeof(LocalizationBatchPatch), nameof(AddSourceInternal_Prefix)) { priority = Priority.First },
                    transpiler: new HarmonyMethod(typeof(LocalizationBatchPatch), nameof(AddSourceInternal_Transpiler)));
            }
            finally
            {
                s_InstallingTranspiler = false;
            }

            // 接管放在最后、优先级最低：别的 Mod 的前缀先执行，它们若已跳过原方法，本前缀也不执行
            harmony.Patch(
                removeSource,
                prefix: new HarmonyMethod(typeof(LocalizationBatchPatch), nameof(RemoveSource_Prefix)) { priority = Priority.Last });

            s_Active = true;
            s_Installed = true;

            Mod.Logger.Info(
                "[M2c] 已安装：回退语言源改为增量合并、PDX 目录扫描内的活跃词典变更通知并到下一帧补发、"
                + "新建语言资产跳过 PostCreate 的重复读头、PDX 删除条目时移除的语言源推迟到下一帧统一重建 1 次");

            return () =>
            {
                s_Active = false;
                CancelScheduledNextFrame();
                Interlocked.Exchange(ref s_PendingNotify, null);
                Volatile.Write(ref s_OffThreadPopulate, null);
                lock (s_DirtyLock)
                {
                    s_DirtyManager = null;
                    s_FallbackDirty = false;
                    s_ActiveDirty = false;
                    Volatile.Write(ref s_DirtyFlag, 0);
                }
                Mod.Logger.Info($"[M2c] 会话汇总：{FormatSummary()}");
            };
        }

        #endregion

        #region Helpers

        // === 报告输出（供 M0 报告第 2 节与卸载汇总） ===

        /// <summary>
        /// 一行统计摘要：回退源登记与两种合并的次数、记录与补入的键数、合并耗时、通知的推迟／补发／直发次数、跳过的读头次数、
        /// 推迟的移除（按活跃／回退分支）、统一重建的次数与触发点、重建耗时、下一帧回调与异常。
        /// </summary>
        public static string FormatSummary()
        {
            if (!s_Installed)
            {
                return "未安装";
            }

            double mergeMs = Interlocked.Read(ref s_MergeTicks) * TicksToMs;
            double flushMs = Interlocked.Read(ref s_FlushTicks) * TicksToMs;
            string pendingDirty = Volatile.Read(ref s_DirtyFlag) != 0 ? ", pendingDirty=True" : string.Empty;
            return $"fallbackLoads={Interlocked.Read(ref s_FallbackLoads)}, "
                + $"merges={Interlocked.Read(ref s_IncrementalMerges)}/{Interlocked.Read(ref s_FullMerges)}{FormatReasons(s_FullMergeReasons)}, "
                + $"keys={Interlocked.Read(ref s_KeysRecorded)}/{Interlocked.Read(ref s_KeysAdded)}, "
                + $"mergeMs={mergeMs.ToString("F2", CultureInfo.InvariantCulture)}, "
                + $"notify=deferred {Interlocked.Read(ref s_NotifyDeferred)}/emitted {Interlocked.Read(ref s_NotifyEmitted)}/direct {Interlocked.Read(ref s_NotifyDirect)}"
                + $" (vanillaSuppressed={Interlocked.Read(ref s_NotifyVanillaSuppressed)}, errors={Interlocked.Read(ref s_NotifyErrors)}), "
                + $"postCreateSkipped={Interlocked.Read(ref s_PostCreateSkipped)}/{Interlocked.Read(ref s_HeaderSlots)}, "
                + $"fallbackRebuilds={Interlocked.Read(ref s_FallbackRebuilds)}, "
                + $"removeDeferred=active {Interlocked.Read(ref s_RemoveDeferredActive)}/fallback {Interlocked.Read(ref s_RemoveDeferredFallback)}, "
                + $"flushes={Interlocked.Read(ref s_Flushes)}{FormatReasons(s_FlushReasons)}"
                + $" (rebuilds F {Interlocked.Read(ref s_FlushRebuildsFallback)}/active {Interlocked.Read(ref s_FlushRebuildsActive)}, "
                + $"flushMs={flushMs.ToString("F2", CultureInfo.InvariantCulture)}), "
                + $"nextFrame={Interlocked.Read(ref s_NextFrameRuns)} (postponed={Interlocked.Read(ref s_FlushPostponed)}), "
                + $"reloadCleared={Interlocked.Read(ref s_DirtyClearedByReload)}{pendingDirty}, "
                + $"errors={Interlocked.Read(ref s_Errors)}, disabled={Volatile.Read(ref s_Disabled) != 0}";
        }

        private static string FormatReasons(ConcurrentDictionary<string, long> reasons)
        {
            if (reasons.IsEmpty)
            {
                return string.Empty;
            }

            StringBuilder sb = new StringBuilder(64);
            foreach (KeyValuePair<string, long> kvp in reasons
                .OrderByDescending(k => k.Value)
                .ThenBy(k => k.Key, StringComparer.Ordinal))
            {
                sb.Append(sb.Length == 0 ? " [" : ", ");
                sb.Append(kvp.Key).Append('=').Append(kvp.Value.ToString(CultureInfo.InvariantCulture));
            }

            return sb.Append(']').ToString();
        }

        // === 安装守卫 ===

        private static void RequireTarget(MemberInfo member, string label)
        {
            if (member == null)
            {
                throw new ModuleGuardException($"补丁目标缺失：{label}，M2c 不启用");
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
                throw new ModuleGuardException($"{label} IL 指纹不符（期望 {expectedSha256}，实际 {actualSha}），M2c 不启用");
            }
        }

        /// <summary>
        /// 找实例方法 <c>LoadLocale(LocaleInfo, LocalizationDictionary)</c>（<c>LocaleInfo</c> 是私有嵌套类型；同名的静态重载不算）。
        /// 不唯一时返回 <c>null</c>。
        /// </summary>
        private static MethodInfo FindLoadLocale()
        {
            MethodInfo found = null;
            foreach (MethodInfo method in typeof(LocalizationManager).GetMethods(InstanceNonPublic))
            {
                if (method.Name != "LoadLocale")
                {
                    continue;
                }

                ParameterInfo[] parameters = method.GetParameters();
                if (parameters.Length != 2 || parameters[1].ParameterType != typeof(LocalizationDictionary))
                {
                    continue;
                }

                if (found != null)
                {
                    return null;
                }

                found = method;
            }

            return found;
        }

        /// <summary>
        /// 核对 <c>AddSourceInternal</c> 的转译点：<c>LoadLocaleSource</c> 2 处、<c>NotifyActiveDictionaryChanged</c> 1 处、
        /// <c>AddMissingEntriesFromFallback</c> 1 处，先后依次为活跃分支载入、通知、回退分支载入、合并。
        /// 不符时返回说明，符合时返回 <c>null</c> 并给出后三处的下标。
        /// </summary>
        private static string DescribeLayoutError(
            List<CodeInstruction> codes,
            MethodInfo loadLocaleSource,
            MethodInfo notify,
            MethodInfo addMissing,
            out int notifyIndex,
            out int fallbackLoadIndex,
            out int mergeIndex)
        {
            notifyIndex = -1;
            fallbackLoadIndex = -1;
            mergeIndex = -1;

            List<int> loads = new List<int>(2);
            List<int> notifies = new List<int>(1);
            List<int> merges = new List<int>(1);
            for (int i = 0; i < codes.Count; i++)
            {
                if (IsCallTo(codes[i], loadLocaleSource))
                {
                    loads.Add(i);
                }
                else if (IsCallTo(codes[i], notify))
                {
                    notifies.Add(i);
                }
                else if (IsCallTo(codes[i], addMissing))
                {
                    merges.Add(i);
                }
            }

            if (loads.Count != 2 || notifies.Count != 1 || merges.Count != 1)
            {
                return $"AddSourceInternal 中 LoadLocaleSource 有 {loads.Count} 处、NotifyActiveDictionaryChanged 有 {notifies.Count} 处、"
                    + $"AddMissingEntriesFromFallback 有 {merges.Count} 处（1.7.0f 依次为 2、1、1 处）";
            }

            if (!(loads[0] < notifies[0] && notifies[0] < loads[1] && loads[1] < merges[0]))
            {
                return "AddSourceInternal 中四处调用的先后与 1.7.0f 不同（应为活跃分支载入、通知、回退分支载入、合并）";
            }

            notifyIndex = notifies[0];
            fallbackLoadIndex = loads[1];
            mergeIndex = merges[0];
            return null;
        }

        private static bool IsCallTo(CodeInstruction instruction, MethodInfo target)
        {
            if ((instruction.opcode != OpCodes.Call && instruction.opcode != OpCodes.Callvirt)
                || !(instruction.operand is MethodInfo method))
            {
                return false;
            }

            if (method == target)
            {
                return true;
            }

            if (method.DeclaringType != target.DeclaringType || method.Name != target.Name)
            {
                return false;
            }

            ParameterInfo[] left = method.GetParameters();
            ParameterInfo[] right = target.GetParameters();
            if (left.Length != right.Length)
            {
                return false;
            }

            for (int i = 0; i < left.Length; i++)
            {
                if (left[i].ParameterType != right[i].ParameterType)
                {
                    return false;
                }
            }

            return true;
        }

        // === 运行期 ===

        private static bool IsEnabled()
        {
            return s_Active && Volatile.Read(ref s_Disabled) == 0;
        }

        /// <summary>
        /// 增量合并的前提不成立、本次须走原版整表合并时返回原因，否则返回 <c>null</c>。
        /// </summary>
        private static string GetFullMergeReason(
            LocalizationDictionary active,
            LocalizationDictionary fallback,
            LocalizationDictionary recordedFallback,
            List<string> keys)
        {
            if (keys == null || !object.ReferenceEquals(recordedFallback, fallback))
            {
                return "NoRecord";
            }

            lock (s_SyncLock)
            {
                if (s_SyncedActive == null)
                {
                    return "First";
                }

                if (s_FallbackRebuilt)
                {
                    return "FallbackRebuilt";
                }

                if (!object.ReferenceEquals(active, s_SyncedActive))
                {
                    return "ActiveChanged";
                }

                if (active.entryCount < s_SyncedActiveCount)
                {
                    return "ActiveShrunk";
                }
            }

            return null;
        }

        /// <summary>
        /// 活跃词典刚与回退词典整表合并过（或增量补齐过）：记下它与当前条目数，前提重新成立。
        /// </summary>
        private static void MarkSynced(LocalizationDictionary active)
        {
            lock (s_SyncLock)
            {
                s_SyncedActive = active;
                s_SyncedActiveCount = active.entryCount;
                s_FallbackRebuilt = false;
            }
        }

        private static void DisableForSession(Exception ex)
        {
            // 反射调用 LoadLocale 的异常包在 TargetInvocationException 里
            Exception root = ex is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;
            Interlocked.Increment(ref s_Errors);
            if (Interlocked.CompareExchange(ref s_Disabled, 1, 0) == 0)
            {
                Mod.Logger.Warn($"[M2c] 运行期异常，本会话停用 M2c、交回原版：{root.GetType().Name}: {root.Message}");
            }
        }

        // === 移除延迟重建与下一帧统一补发（1.4b） ===

        /// <summary>
        /// 立即做掉推迟的重建（重建后的通知仍在下一帧补发）。探针出报告、算词典摘要前调用，免得与下一帧回调的先后不定。
        /// </summary>
        public static void FlushPendingNow(string reason)
        {
            FlushIfDirty(reason);
        }

        private static bool HasDirty()
        {
            return Volatile.Read(ref s_DirtyFlag) != 0;
        }

        /// <summary>
        /// 刷新点：有推迟的移除时按最终语言源重建 1 次，通知留到下一帧补发。不论本模块是否已停用都要做（脏标志只会由本模块产生）。
        /// </summary>
        private static void FlushIfDirty(string reason)
        {
            if (!HasDirty())
            {
                return;
            }

            LocalizationManager rebuilt = FlushCore(reason);
            if (rebuilt != null)
            {
                RequestNotify(rebuilt);
            }
        }

        /// <summary>
        /// 取走并清除脏标志后重建：回退词典脏时先重建回退词典，活跃词典另有对象时连带重建（只重建回退词典会让活跃词典
        /// 残留被删源的回退词条，不符移除基准）；只有活跃词典脏时只重建活跃词典（英文界面二者同一对象，也只重建 1 次）。
        /// 先清标志再重建：订阅方在通知回调里同步调用 <c>RemoveSource</c>／<c>AddSource</c> 时不会重入同一次刷新。
        /// 重建调用原版 <c>LoadLocale</c>，增量合并的前提随其前后缀更新。返回重建过词典的管理器，没有可做的返回 <c>null</c>。
        /// </summary>
        private static LocalizationManager FlushCore(string reason)
        {
            LocalizationManager manager;
            bool fallbackDirty;
            bool activeDirty;
            lock (s_DirtyLock)
            {
                manager = s_DirtyManager;
                fallbackDirty = s_FallbackDirty;
                activeDirty = s_ActiveDirty;
                s_DirtyManager = null;
                s_FallbackDirty = false;
                s_ActiveDirty = false;
                Volatile.Write(ref s_DirtyFlag, 0);
            }

            if (manager == null || (!fallbackDirty && !activeDirty))
            {
                return null;
            }

            long start = Stopwatch.GetTimestamp();
            try
            {
                LocalizationDictionary fallback = (LocalizationDictionary)s_FallbackField.GetValue(manager);
                LocalizationDictionary active = manager.activeDictionary;
                bool activeIsFallback = object.ReferenceEquals(active, fallback);
                IDictionary infos = (IDictionary)s_LocaleInfosField.GetValue(manager);

                if ((fallbackDirty || activeIsFallback) && Rebuild(manager, infos, fallback))
                {
                    Interlocked.Increment(ref s_FlushRebuildsFallback);
                }

                if (!activeIsFallback && Rebuild(manager, infos, active))
                {
                    Interlocked.Increment(ref s_FlushRebuildsActive);
                }

                Interlocked.Increment(ref s_Flushes);
                s_FlushReasons.AddOrUpdate(reason, 1, (_, count) => count + 1);
            }
            catch (Exception ex)
            {
                // 重建中途出错：后续移除交回原版；词典可能只重建了一部分，照样补发通知让订阅方重读
                DisableForSession(ex);
            }
            finally
            {
                Interlocked.Add(ref s_FlushTicks, Stopwatch.GetTimestamp() - start);
            }

            return manager;
        }

        /// <summary>
        /// 照原版 <c>RemoveSource</c> 的做法整本重建：<c>Clear()</c> 后 <c>LoadLocale(info, target)</c>。该语言已不在列表中时不动。
        /// </summary>
        private static bool Rebuild(LocalizationManager manager, IDictionary infos, LocalizationDictionary target)
        {
            // Dictionary<string, LocaleInfo> 的非泛型索引器缺键时返回 null
            object info = target != null ? infos[target.localeID] : null;
            if (info == null)
            {
                return false;
            }

            target.Clear();
            s_LoadLocaleMethod.Invoke(manager, new object[] { info, target });
            return true;
        }

        /// <summary>
        /// 删除作用域内接管的移除：记下哪本词典脏了，登记下一帧回调。
        /// </summary>
        private static void MarkDirty(LocalizationManager manager, bool fallbackBranch)
        {
            LocalizationManager other = Volatile.Read(ref s_DirtyManager);
            if (other != null && !object.ReferenceEquals(other, manager))
            {
                // 另一个管理器的先做掉（实际只有 GameManager 的一个）
                FlushIfDirty("OtherManager");
            }

            lock (s_DirtyLock)
            {
                s_DirtyManager = manager;
                if (fallbackBranch)
                {
                    s_FallbackDirty = true;
                }
                else
                {
                    s_ActiveDirty = true;
                }

                Volatile.Write(ref s_DirtyFlag, 1);
            }

            ScheduleNextFrame();
        }

        /// <summary>
        /// 记下待补发的通知并登记下一帧回调。原版批量重载中（<c>m_SuppressEvents</c>）照原版不发也不记，返回 <c>false</c>。
        /// </summary>
        private static bool RequestNotify(LocalizationManager manager)
        {
            if ((bool)s_SuppressEventsField.GetValue(manager))
            {
                Interlocked.Increment(ref s_NotifyVanillaSuppressed);
                return false;
            }

            LocalizationManager previous = Interlocked.Exchange(ref s_PendingNotify, manager);
            if (previous != null && !object.ReferenceEquals(previous, manager))
            {
                // 不同的管理器各自补发（实际只有 GameManager 的一个）
                EmitNotify(previous);
            }

            ScheduleNextFrame();
            return true;
        }

        private static void ScheduleNextFrame()
        {
            if (!s_Active)
            {
                return;
            }

            lock (s_NextFrameLock)
            {
                if (!s_Active || s_NextFrameScheduled != 0)
                {
                    return;
                }

                s_NextFrameScheduled = 1;
                try
                {
                    // RunOnMainThread 在主线程上同步执行，等于逐条重建，只能用 RegisterUpdater（ConcurrentDictionary，任意线程可登记）
                    s_NextFrameGuid = MainThreadDispatcher.RegisterUpdater(s_NextFrameUpdater);
                }
                catch (Exception ex)
                {
                    // 登记失败：脏标志与待补发通知留给下一个刷新点
                    s_NextFrameScheduled = 0;
                    s_NextFrameGuid = Guid.Empty;
                    DisableForSession(ex);
                }
            }
        }

        /// <summary>
        /// 卸载时主动注销已登记的下一帧回调，避免退出流程中 <c>GameManager.TerminateGame</c> 在
        /// <c>m_ModManager.Dispose()</c> 与 <c>DestroyWorld()</c> 之后跨帧等待期间再次触发重建与通知。
        /// </summary>
        private static void CancelScheduledNextFrame()
        {
            Guid guid;
            lock (s_NextFrameLock)
            {
                guid = s_NextFrameGuid;
                s_NextFrameGuid = Guid.Empty;
                s_NextFrameScheduled = 0;
            }

            if (guid != Guid.Empty)
            {
                try
                {
                    // 原版 UnregisterUpdater 未命中时对 DebugFormat 漏传参数，故兜住异常
                    MainThreadDispatcher.UnregisterUpdater(guid);
                }
                catch
                {
                    // 忽略：卸载后 OnNextFrame 首行 s_Active 守卫亦会直接返回 true 注销
                }
            }
        }

        /// <summary>
        /// 下一帧回调（主线程，<c>GameManager.Update</c> 末尾的 <c>UpdateUpdaters</c>）：重建推迟的移除并补发 1 次通知。
        /// 别的线程正在扫描 PDX 目录、登记语言源时（无论是否有移除脏标志）本帧不动词典也不发通知，留着下一帧再试；
        /// 整轮扫描都在线程池里跑时，要等整轮结束。
        /// 不向外抛异常（<c>UpdateUpdaters</c> 遇异常会中断本帧其余回调），返回 <c>true</c> 即注销。
        /// </summary>
        private static bool OnNextFrame()
        {
            if (!s_Active)
            {
                return true;
            }

            try
            {
                Interlocked.Increment(ref s_NextFrameRuns);
                if (Volatile.Read(ref s_PdxScopesActive) > 0 || IsOffThreadPopulateRunning())
                {
                    Interlocked.Increment(ref s_FlushPostponed);
                    return false;
                }

                // 先清登记标志：重建与补发途中新来的请求另行登记，不会漏
                lock (s_NextFrameLock)
                {
                    if (!s_Active)
                    {
                        return true;
                    }
                    s_NextFrameScheduled = 0;
                    s_NextFrameGuid = Guid.Empty;
                }

                EmitPendingNotify(FlushCore("NextFrame"));
            }
            catch (Exception ex)
            {
                lock (s_NextFrameLock)
                {
                    s_NextFrameScheduled = 0;
                    s_NextFrameGuid = Guid.Empty;
                }
                DisableForSession(ex);
            }

            return true;
        }

        private static bool IsOffThreadPopulateRunning()
        {
            Task populate = Volatile.Read(ref s_OffThreadPopulate);
            if (populate == null)
            {
                return false;
            }

            if (!populate.IsCompleted)
            {
                return true;
            }

            Interlocked.CompareExchange(ref s_OffThreadPopulate, null, populate);
            return false;
        }

        /// <summary>
        /// 补发待补发的通知；<paramref name="rebuilt"/> 为本回调刚重建过词典的管理器，与待补发的是同一个时只发 1 次。
        /// </summary>
        private static void EmitPendingNotify(LocalizationManager rebuilt)
        {
            LocalizationManager pending = Interlocked.Exchange(ref s_PendingNotify, null);
            if (rebuilt != null && !object.ReferenceEquals(rebuilt, pending))
            {
                EmitNotify(rebuilt);
            }

            if (pending != null)
            {
                EmitNotify(pending);
            }
        }

        private static void EmitNotify(LocalizationManager manager)
        {
            try
            {
                if ((bool)s_SuppressEventsField.GetValue(manager))
                {
                    // 原版批量重载中：重载结束时原版自己会发
                    Interlocked.Increment(ref s_NotifyVanillaSuppressed);
                    return;
                }

                s_NotifyActiveDictionaryChanged(manager);
                Interlocked.Increment(ref s_NotifyEmitted);
            }
            catch (Exception ex)
            {
                // 订阅方的异常只记录，不影响别的回调
                Interlocked.Increment(ref s_NotifyErrors);
                Mod.Logger.Warn($"[M2c] 补发活跃词典变更通知时订阅方出错：{ex}");
            }
        }

        private static void ResetSessionState()
        {
            Interlocked.Exchange(ref s_FallbackLoads, 0);
            Interlocked.Exchange(ref s_IncrementalMerges, 0);
            Interlocked.Exchange(ref s_FullMerges, 0);
            Interlocked.Exchange(ref s_KeysRecorded, 0);
            Interlocked.Exchange(ref s_KeysAdded, 0);
            Interlocked.Exchange(ref s_MergeTicks, 0);
            Interlocked.Exchange(ref s_FallbackRebuilds, 0);
            Interlocked.Exchange(ref s_NotifyDeferred, 0);
            Interlocked.Exchange(ref s_NotifyEmitted, 0);
            Interlocked.Exchange(ref s_NotifyDirect, 0);
            Interlocked.Exchange(ref s_NotifyVanillaSuppressed, 0);
            Interlocked.Exchange(ref s_NotifyErrors, 0);
            Interlocked.Exchange(ref s_HeaderSlots, 0);
            Interlocked.Exchange(ref s_PostCreateSkipped, 0);
            Interlocked.Exchange(ref s_RemoveDeferredActive, 0);
            Interlocked.Exchange(ref s_RemoveDeferredFallback, 0);
            Interlocked.Exchange(ref s_Flushes, 0);
            Interlocked.Exchange(ref s_FlushRebuildsFallback, 0);
            Interlocked.Exchange(ref s_FlushRebuildsActive, 0);
            Interlocked.Exchange(ref s_FlushTicks, 0);
            Interlocked.Exchange(ref s_FlushPostponed, 0);
            Interlocked.Exchange(ref s_NextFrameRuns, 0);
            Interlocked.Exchange(ref s_DirtyClearedByReload, 0);
            Interlocked.Exchange(ref s_Errors, 0);
            Interlocked.Exchange(ref s_Disabled, 0);
            Interlocked.Exchange(ref s_RecordingDepth, 0);
            Interlocked.Exchange(ref s_PdxScopesActive, 0);
            lock (s_NextFrameLock)
            {
                s_NextFrameScheduled = 0;
                s_NextFrameGuid = Guid.Empty;
            }
            Interlocked.Exchange(ref s_PendingNotify, null);
            Volatile.Write(ref s_OffThreadPopulate, null);
            s_FullMergeReasons.Clear();
            s_FlushReasons.Clear();

            lock (s_SyncLock)
            {
                s_SyncedActive = null;
                s_SyncedActiveCount = 0;
                s_FallbackRebuilt = false;
            }

            lock (s_DirtyLock)
            {
                s_DirtyManager = null;
                s_FallbackDirty = false;
                s_ActiveDirty = false;
                Volatile.Write(ref s_DirtyFlag, 0);
            }
        }

        #endregion

        #region HarmonyPatches

        // --- LocalizationManager.AddSourceInternal：转译三处调用 ---

        /// <summary>
        /// 活跃分支的 <c>NotifyActiveDictionaryChanged</c> 换成 <see cref="NotifyActiveOrDefer"/>，
        /// 回退分支的 <c>LoadLocaleSource</c>、<c>AddMissingEntriesFromFallback</c> 换成 <see cref="LoadFallbackSource"/>、<see cref="MergeFallback"/>。
        /// 三处都是对私有实例方法的调用，栈上依次为 [this, 参数…]，与静态替身的参数表一致；原指令上的标签与异常块保留。
        /// </summary>
        private static IEnumerable<CodeInstruction> AddSourceInternal_Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> codes = new List<CodeInstruction>(instructions);
            string layoutError = DescribeLayoutError(
                codes,
                s_LoadLocaleSourceMethod,
                s_NotifyMethod,
                s_AddMissingMethod,
                out int notifyIndex,
                out int fallbackLoadIndex,
                out int mergeIndex);
            if (layoutError != null)
            {
                if (s_InstallingTranspiler)
                {
                    // 安装时已按原始 IL 核对；到这里仍不符只可能是别的转译先改过，交给引导器回滚本模块
                    throw new InvalidOperationException("M2c 转译时 IL 布局不符：" + layoutError);
                }

                // 别的 Mod 之后给 AddSourceInternal 打补丁、Harmony 重新转译时不抛异常（免得连累对方的补丁），本会话停用 M2c、保持原版
                DisableForSession(new InvalidOperationException("重新转译时 IL 布局不符：" + layoutError));
                return codes;
            }

            Retarget(codes[notifyIndex], nameof(NotifyActiveOrDefer));
            Retarget(codes[fallbackLoadIndex], nameof(LoadFallbackSource));
            Retarget(codes[mergeIndex], nameof(MergeFallback));
            return codes;
        }

        private static void Retarget(CodeInstruction instruction, string helperName)
        {
            instruction.opcode = OpCodes.Call;
            instruction.operand = AccessTools.Method(typeof(LocalizationBatchPatch), helperName);
        }

        /// <summary>
        /// 替代回退分支的 <c>LoadLocaleSource(source, m_FallbackDictionary)</c>：照常调用原版方法，同时记下本源写入回退词典的键，
        /// 交给紧随其后的 <see cref="MergeFallback"/>。由补丁后的 IL 直接调用，须为 public。
        /// </summary>
        public static void LoadFallbackSource(LocalizationManager manager, IDictionarySource source, LocalizationDictionary fallback)
        {
            if (!IsEnabled())
            {
                s_LoadLocaleSource(manager, source, fallback);
                return;
            }

            List<string> keys = new List<string>();
            LocalizationDictionary previousTarget = t_RecordTarget;
            List<string> previousKeys = t_RecordKeys;
            t_RecordTarget = fallback;
            t_RecordKeys = keys;
            Interlocked.Increment(ref s_RecordingDepth);
            try
            {
                s_LoadLocaleSource(manager, source, fallback);
            }
            finally
            {
                Interlocked.Decrement(ref s_RecordingDepth);
                t_RecordTarget = previousTarget;
                t_RecordKeys = previousKeys;
            }

            t_PendingMergeFallback = fallback;
            t_PendingMergeKeys = keys;
            Interlocked.Increment(ref s_FallbackLoads);
            Interlocked.Add(ref s_KeysRecorded, keys.Count);
        }

        /// <summary>
        /// 替代回退分支的 <c>AddMissingEntriesFromFallback(activeDictionary)</c>：前提成立时只把本源写入、活跃词典还没有的键补进去
        /// （取回退词典里的最终值、标为回退词条，与原版 <c>MergeFrom</c> 的 <c>TryAdd</c> 逐键相同），否则调用原版整表合并。
        /// 由补丁后的 IL 直接调用，须为 public。
        /// </summary>
        public static void MergeFallback(LocalizationManager manager, LocalizationDictionary target)
        {
            List<string> keys = t_PendingMergeKeys;
            LocalizationDictionary recordedFallback = t_PendingMergeFallback;
            t_PendingMergeKeys = null;
            t_PendingMergeFallback = null;

            if (!IsEnabled())
            {
                s_AddMissingEntriesFromFallback(manager, target);
                return;
            }

            long start = Stopwatch.GetTimestamp();
            try
            {
                LocalizationDictionary fallback = s_FallbackField.GetValue(manager) as LocalizationDictionary;
                if (target == null || fallback == null || object.ReferenceEquals(target, fallback))
                {
                    // 不是回退分支的常规情形，照原版处理（原版对回退词典本身不合并、对 null 照样抛出）
                    s_AddMissingEntriesFromFallback(manager, target);
                    return;
                }

                string fullReason = GetFullMergeReason(target, fallback, recordedFallback, keys);
                if (fullReason != null)
                {
                    s_AddMissingEntriesFromFallback(manager, target);
                    Interlocked.Increment(ref s_FullMerges);
                    s_FullMergeReasons.AddOrUpdate(fullReason, 1, (_, count) => count + 1);
                }
                else
                {
                    int added = 0;
                    for (int i = 0; i < keys.Count; i++)
                    {
                        string key = keys[i];
                        if (!target.ContainsID(key) && fallback.TryGetValue(key, out string value))
                        {
                            target.Add(key, value, fallback: true);
                            added++;
                        }
                    }

                    Interlocked.Increment(ref s_IncrementalMerges);
                    Interlocked.Add(ref s_KeysAdded, added);
                }

                MarkSynced(target);
            }
            catch (Exception ex)
            {
                DisableForSession(ex);

                // 交回原版整表合并：TryAdd 不覆盖已有键，补做一次后结果仍与原版相同
                s_AddMissingEntriesFromFallback(manager, target);
            }
            finally
            {
                Interlocked.Add(ref s_MergeTicks, Stopwatch.GetTimestamp() - start);
            }
        }

        /// <summary>
        /// 替代活跃分支的 <c>NotifyActiveDictionaryChanged()</c>：在 PDX <c>PopulateFromDirectory</c> 内只记下、在下一帧补发 1 次
        /// （原版批量重载期间照原版不发也不记），其余情形照原版立即调用。由补丁后的 IL 直接调用，须为 public。
        /// </summary>
        public static void NotifyActiveOrDefer(LocalizationManager manager)
        {
            if (!IsEnabled() || t_NotifyScopeDepth <= 0)
            {
                if (IsEnabled())
                {
                    Interlocked.Increment(ref s_NotifyDirect);
                }

                s_NotifyActiveDictionaryChanged(manager);
                return;
            }

            try
            {
                if (RequestNotify(manager))
                {
                    Interlocked.Increment(ref s_NotifyDeferred);
                }
            }
            catch (Exception ex)
            {
                DisableForSession(ex);
                s_NotifyActiveDictionaryChanged(manager);
            }
        }

        // --- LocalizationDictionary.Add：记下回退源写入的键 ---

        private static void DictionaryAdd_Postfix(LocalizationDictionary __instance, string entryID)
        {
            if (Volatile.Read(ref s_RecordingDepth) == 0)
            {
                return;
            }

            LocalizationDictionary target = t_RecordTarget;
            if (target != null && object.ReferenceEquals(__instance, target))
            {
                t_RecordKeys.Add(entryID);
            }
        }

        // --- LocalizationManager.LoadLocale：词典整体重建 ---

        private static void LoadLocale_Prefix(LocalizationManager __instance, LocalizationDictionary target)
        {
            if (!s_Active)
            {
                return;
            }

            try
            {
                if (target != null && object.ReferenceEquals(target, s_FallbackField.GetValue(__instance)))
                {
                    // 回退词典整体重建（先标记，重建中途抛异常也不会漏）：键集合可能与活跃词典脱节，下一次回退源登记走原版整表合并
                    lock (s_SyncLock)
                    {
                        s_FallbackRebuilt = true;
                    }

                    Interlocked.Increment(ref s_FallbackRebuilds);
                }
            }
            catch (Exception ex)
            {
                DisableForSession(ex);
            }
        }

        private static void LoadLocale_Postfix(LocalizationManager __instance, LocalizationDictionary target)
        {
            if (!s_Active)
            {
                return;
            }

            try
            {
                // 活跃词典整体重建：原版 LoadLocale 末尾已把回退词典整表合并进来，前提重新成立
                if (target != null
                    && !object.ReferenceEquals(target, s_FallbackField.GetValue(__instance))
                    && object.ReferenceEquals(target, __instance.activeDictionary))
                {
                    MarkSynced(target);
                }
            }
            catch (Exception ex)
            {
                DisableForSession(ex);
            }
        }

        // --- FileSystemDataSource.PopulateFromDirectory：通知合并作用域，兼作刷新点 ---

        private static void PopulateFromDirectory_Prefix(FileSystemDataSource __instance, out bool __state)
        {
            __state = false;
            if (!s_Active || !(__instance is ParadoxModsDataSource))
            {
                return;
            }

            t_NotifyScopeDepth++;
            Interlocked.Increment(ref s_PdxScopesActive);
            __state = true;

            // 先进作用域再刷新（红线 9）：切播放集先删后加，重建的通知与本次扫描的通知一起在下一帧补发
            FlushIfDirty("PopulateFromDirectory");
        }

        private static Exception PopulateFromDirectory_Finalizer(bool __state, Exception __exception)
        {
            // 推迟的通知已交给下一帧回调（本 Mod 停用后照样补发），这里只退出作用域
            if (__state)
            {
                t_NotifyScopeDepth--;
                Interlocked.Decrement(ref s_PdxScopesActive);
            }

            return __exception;
        }

        // --- ParadoxModsDataSource.Populate：整轮扫描在线程池里跑（启动早期，只有提前挂载赶得上）时记下它的任务 ---

        private static void Populate_Postfix(Task __result)
        {
            // Populate 是 async，返回时扫描还没开始；主线程上的扫描（启动后期、游戏内）与下一帧回调不会同时跑，不用记
            if (s_Active && __result != null && !MainThreadDispatcher.isMainThread)
            {
                Volatile.Write(ref s_OffThreadPopulate, __result);
            }
        }

        // --- FileSystemDataSource.DeleteEntry(3p)：PDX 删除作用域（1.4b） ---

        private static void DeleteEntry_Prefix(
            FileSystemDataSource __instance,
            DataSourceModification modification,
            bool removeFromDisk,
            out bool __state)
        {
            // 只认 RemoveEntry 的转调（Deleted、不删盘）。DeleteAsset 会在通知 RemoveSource 之前同步重入
            // DeleteEntry(DeletedFromDatabase, guid, true)，那一层不计入，深度只随本层命中增减，内层退出不会提前清零
            __state = false;
            if (s_Active
                && modification == DataSourceModification.Deleted
                && !removeFromDisk
                && __instance is ParadoxModsDataSource)
            {
                t_DeleteScopeDepth++;
                __state = true;
            }
        }

        private static Exception DeleteEntry_Finalizer(bool __state, Exception __exception)
        {
            if (__state)
            {
                t_DeleteScopeDepth--;
            }

            return __exception;
        }

        // --- LocalizationManager.RemoveSource：删除作用域内只移出列表并标脏（1.4b） ---

        private static bool RemoveSource_Prefix(LocalizationManager __instance, string localeId, IDictionarySource source)
        {
            if (t_DeleteScopeDepth <= 0 || !IsEnabled() || __instance == null || localeId == null || source == null)
            {
                // 作用域外照原版；先做掉推迟的重建，免得原版拿陈旧的回退词典重建活跃词典
                FlushIfDirty("RemoveSource");
                return true;
            }

            try
            {
                // 与原版同样先判活跃分支、再判回退分支（英文界面二者同名，只走活跃分支）
                bool activeBranch = localeId == __instance.activeDictionary.localeID;
                bool fallbackBranch = !activeBranch
                    && localeId == ((LocalizationDictionary)s_FallbackField.GetValue(__instance)).localeID;
                if (!activeBranch && !fallbackBranch)
                {
                    // 其他语言：原版只从列表移除、不重建
                    return true;
                }

                object info = ((IDictionary)s_LocaleInfosField.GetValue(__instance))[localeId];
                if (info == null)
                {
                    // 原版同样什么也不做
                    return true;
                }

                if (!((List<IDictionarySource>)s_LocaleInfoSourcesField.GetValue(info)).Remove(source))
                {
                    // 不在列表中：原版同样什么也不做，省一次列表扫描
                    return false;
                }

                MarkDirty(__instance, fallbackBranch);
                if (fallbackBranch)
                {
                    Interlocked.Increment(ref s_RemoveDeferredFallback);
                }
                else
                {
                    Interlocked.Increment(ref s_RemoveDeferredActive);
                }

                return false;
            }
            catch (Exception ex)
            {
                DisableForSession(ex);
                FlushIfDirty("RemoveSource");
                return true;
            }
        }

        // --- LocalizationManager.Clear：批量重载先清空一切，推迟的重建随之作废（1.4b） ---

        private static void Clear_Prefix(LocalizationManager __instance)
        {
            if (!HasDirty())
            {
                return;
            }

            lock (s_DirtyLock)
            {
                if (s_DirtyManager == null || !object.ReferenceEquals(s_DirtyManager, __instance))
                {
                    return;
                }

                s_DirtyManager = null;
                s_FallbackDirty = false;
                s_ActiveDirty = false;
                Volatile.Write(ref s_DirtyFlag, 0);
            }

            Interlocked.Increment(ref s_DirtyClearedByReload);
        }

        // --- 刷新点：登记新源、切换／重载／移除语言、启用条目之前做掉推迟的重建（1.4b） ---

        private static void AddSourceInternal_Prefix()
        {
            FlushIfDirty("AddSourceInternal");
        }

        private static void SetActiveLocale_Prefix()
        {
            FlushIfDirty("SetActiveLocale");
        }

        private static void ReloadActiveLocale_Prefix()
        {
            FlushIfDirty("ReloadActiveLocale");
        }

        private static void RemoveLocale_Prefix()
        {
            FlushIfDirty("RemoveLocale");
        }

        private static void ActivateEntries_Prefix(bool isActive)
        {
            if (isActive)
            {
                FlushIfDirty("ActivateEntries");
            }
        }

        // --- FileSystemDataSource.AddEntry(13p) / LocaleAsset.ReadHeader / LocaleAsset.PostCreate：读头去重 ---

        private static void AddEntry_Prefix(FileSystemDataSource __instance, out bool __state)
        {
            // 每次进入都清槽：槽里的资产只能来自本次 AddEntry 内的首次读头
            t_HeaderSlot = null;
            __state = false;
            if (s_Active && __instance is ParadoxModsDataSource)
            {
                t_PdxAddEntryDepth++;
                __state = true;
            }
        }

        private static Exception AddEntry_Finalizer(bool __state, Exception __exception)
        {
            t_HeaderSlot = null;
            if (__state)
            {
                t_PdxAddEntryDepth--;
            }

            return __exception;
        }

        private static void ReadHeader_Prefix(LocaleAsset __instance, out bool __state)
        {
            // 读头前是否已有标签：新建资产首次读头时为空
            __state = __instance == null || __instance.tags != null;
        }

        private static void ReadHeader_Postfix(LocaleAsset __instance, bool __state)
        {
            // 后缀只在读头成功时执行
            if (__state || !IsEnabled() || t_PdxAddEntryDepth <= 0)
            {
                return;
            }

            t_HeaderSlot = __instance;
            Interlocked.Increment(ref s_HeaderSlots);
        }

        private static bool PostCreate_Prefix(LocaleAsset __instance)
        {
            LocaleAsset slot = t_HeaderSlot;
            t_HeaderSlot = null;

            // 必须按引用比较：AssetData 重载了 ==，按 GUID 判等
            if (slot == null || !object.ReferenceEquals(slot, __instance) || !IsEnabled())
            {
                return true;
            }

            Interlocked.Increment(ref s_PostCreateSkipped);
            return false;
        }

        private static Exception PostCreate_Finalizer(Exception __exception)
        {
            t_HeaderSlot = null;
            return __exception;
        }

        #endregion
    }
}
