using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using Colossal.IO.AssetDatabase;
using HarmonyLib;
using SimpleFastLoad.Core;

namespace SimpleFastLoad.Patches
{
    /// <summary>
    /// M3：为 <see cref="FileSystemDataSource"/> 的 <c>Exists</c> 建立 <see cref="ExecutableAsset"/> 路径索引（计划 §4 1.1、红线 5、D10）。
    /// <para>
    /// 原版每次调用都按 <c>m_GuidToPhysicalData</c> 的枚举顺序遍历全表，并对每个条目取两次 <c>relativePath</c>（各做一次 <c>Substring</c>），
    /// 返回第一个命中。本模块按同一枚举顺序给条目编号，散装文件与"同名 .cok + 包内文件"分表记录各键的首个命中，
    /// 查询时取序号较小者，结果与原版逐次一致。<c>ResolveModAssets</c> 与加载程序集时的 <c>_win_x86_64</c> 查询都经此方法，一并覆盖。
    /// </para>
    /// <para>
    /// 失效：四个写入点（13 参 <c>AddEntry</c>、4 参 <c>Delete</c>、<c>DeleteCache</c>、<c>Dispose</c>）的前缀递增进行中写入数，
    /// 收尾先递增版本号再递减写入数；有写入进行中或前后版本号不一致时一律交回原版。另核对条目数：
    /// 版本号未变而条目数变了，说明有修改绕过了这四个写入点，本会话停用索引。
    /// </para>
    /// <para>
    /// <see cref="FastLoadConfig.ShadowValidation"/> 开启时为影子模式：前缀只算出索引的答案，原版照常执行，后缀逐次比对，不改变游戏行为。
    /// </para>
    /// </summary>
    public static class ExistsIndexPatch
    {
        #region Constants

        /// <summary>
        /// 模块注册名。
        /// </summary>
        public const string ModuleName = "M3:ExistsIndex";

        // 1.7.0f 基线：0.3 两局 Preload 实测一致（SimpleFastLoad.log 的 [IlFingerprint] M3 行）
        private const string ExpectedExistsSha256 = "78593f50fc1f16ff91223a3c79a2054401535fcff42e9e1c2a73bbb1e7f67cc0";

        // 原版 Exists 包内分支拼接的包扩展名（FileSystemDataSource.cs L338）
        private const string PackageExtension = ".cok";

        private const int MaxMismatchLogs = 20;

        private const BindingFlags InstancePublic = BindingFlags.Instance | BindingFlags.Public;
        private const BindingFlags InstanceNonPublic = BindingFlags.Instance | BindingFlags.NonPublic;

        private static readonly double TicksToMs = 1000.0 / Stopwatch.Frequency;

        // PathEscapePolicy 无状态，新建实例与原版 internal 的 kPathEscapePolicy 结果相同
        private static readonly FileSystemDataSource.PathEscapePolicy PathEscapePolicy = new FileSystemDataSource.PathEscapePolicy();

        #endregion

        #region Fields

        // --- 运行期状态 ---
        private static volatile bool s_Active;
        private static volatile bool s_Installed;
        private static bool s_ShadowMode;
        private static bool s_FingerprintMatched;
        private static int s_IndexDisabled;
        private static int s_RebuildAnomalyLogged;
        private static FieldInfo s_GuidMapField;

        // 每个数据源一份：进行中写入数、版本号与索引快照
        private static readonly ConditionalWeakTable<FileSystemDataSource, IndexState> s_States
            = new ConditionalWeakTable<FileSystemDataSource, IndexState>();

        // --- 统计 ---
        private static long s_Queries;
        private static long s_IndexAnswers;
        private static long s_Rebuilds;
        private static long s_RebuildTicks;
        private static long s_UntrackedWrites;
        private static long s_ShadowChecked;
        private static long s_ShadowSkipped;
        private static long s_ShadowMismatches;
        private static readonly ConcurrentDictionary<string, long> s_FallbackReasons
            = new ConcurrentDictionary<string, long>(StringComparer.Ordinal);

        /// <summary>
        /// 本会话是否已安装 M3（卸载后仍为 <c>true</c>，供退出报告读取统计）。
        /// </summary>
        public static bool IsInstalled => s_Installed;

        #endregion

        #region Lifecycle

        /// <summary>
        /// 安装 M3 补丁并返回卸载清理委托。
        /// 补丁目标或私有字段缺失、索引模式下 IL 指纹不符时抛出 <see cref="ModuleGuardException"/>（引导器只记一行 WARN 并停用本模块）；
        /// 其余挂载失败照常抛出，由引导器撤下已挂上的补丁。
        /// </summary>
        public static Action Install(Harmony harmony, FastLoadConfig config)
        {
            if (harmony == null)
            {
                throw new ArgumentNullException(nameof(harmony));
            }

            bool shadowMode = (config ?? FastLoadConfig.CreateDefault()).ShadowValidation;

            // === 目标解析（逐个显式绑定参数类型，防重载歧义） ===
            MethodInfo exists = typeof(FileSystemDataSource).GetMethod(
                "Exists",
                InstancePublic,
                null,
                new[] { typeof(AssetDataPath), typeof(Type), typeof(Colossal.Hash128).MakeByRefType() },
                null);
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
            MethodInfo delete = typeof(FileSystemDataSource).GetMethod(
                "Delete",
                InstanceNonPublic,
                null,
                new[] { typeof(DataSourceModification), typeof(Colossal.Hash128), typeof(FileSystemDataSource.EntryInfo), typeof(bool) },
                null);
            MethodInfo deleteCache = typeof(FileSystemDataSource).GetMethod("DeleteCache", InstancePublic, null, Type.EmptyTypes, null);
            MethodInfo dispose = typeof(FileSystemDataSource).GetMethod("Dispose", InstancePublic, null, Type.EmptyTypes, null);
            FieldInfo guidMap = typeof(FileSystemDataSource).GetField("m_GuidToPhysicalData", InstanceNonPublic);

            RequireTarget(exists, "FileSystemDataSource.Exists(3p)");
            RequireTarget(addEntry, "FileSystemDataSource.AddEntry(13p)");
            RequireTarget(delete, "FileSystemDataSource.Delete(4p)");
            RequireTarget(deleteCache, "FileSystemDataSource.DeleteCache");
            RequireTarget(dispose, "FileSystemDataSource.Dispose");
            if (guidMap == null
                || guidMap.FieldType != typeof(ConcurrentDictionary<Colossal.Hash128, FileSystemDataSource.EntryInfo>))
            {
                throw new ModuleGuardException("私有字段 FileSystemDataSource.m_GuidToPhysicalData 缺失或类型不符，M3 不启用");
            }

            // === IL 指纹（D12）：索引模式不符即停用；影子模式不改变行为，照常比对以便升级后重定基线 ===
            string actualSha;
            try
            {
                actualSha = IlFingerprint.ComputeSha256(exists);
            }
            catch (Exception ex)
            {
                actualSha = "计算失败(" + ex.GetType().Name + ")";
            }

            bool matched = string.Equals(actualSha, ExpectedExistsSha256, StringComparison.OrdinalIgnoreCase);
            if (!matched && !shadowMode)
            {
                throw new ModuleGuardException(
                    $"FileSystemDataSource.Exists IL 指纹不符（期望 {ExpectedExistsSha256}，实际 {actualSha}），索引不启用");
            }

            ResetSessionState();
            s_GuidMapField = guidMap;
            s_ShadowMode = shadowMode;
            s_FingerprintMatched = matched;

            // === 挂载：先挂写入点再挂 Exists，保证首次建索引时写入计数已经生效 ===
            HarmonyMethod writePrefix = new HarmonyMethod(typeof(ExistsIndexPatch), nameof(WritePoint_Prefix));
            HarmonyMethod writeFinalizer = new HarmonyMethod(typeof(ExistsIndexPatch), nameof(WritePoint_Finalizer));
            harmony.Patch(addEntry, prefix: writePrefix, finalizer: writeFinalizer);
            harmony.Patch(delete, prefix: writePrefix, finalizer: writeFinalizer);
            harmony.Patch(deleteCache, prefix: writePrefix, finalizer: writeFinalizer);
            harmony.Patch(dispose, prefix: writePrefix, finalizer: writeFinalizer);

            // 优先级最低：其他前缀先执行；它们若已决定跳过原方法，本前缀也随之不执行（Harmony 2.2.2 PrefixAffectsOriginal）
            HarmonyMethod existsPrefix = new HarmonyMethod(
                typeof(ExistsIndexPatch),
                shadowMode ? nameof(Exists_ShadowPrefix) : nameof(Exists_Prefix))
            {
                priority = Priority.Last
            };
            HarmonyMethod existsPostfix = shadowMode
                ? new HarmonyMethod(typeof(ExistsIndexPatch), nameof(Exists_ShadowPostfix))
                : null;
            harmony.Patch(exists, prefix: existsPrefix, postfix: existsPostfix);

            s_Active = true;
            s_Installed = true;

            if (!matched)
            {
                Mod.Logger.Warn(
                    $"[M3] FileSystemDataSource.Exists IL 指纹不符（期望 {ExpectedExistsSha256}，实际 {actualSha}）；"
                    + "影子模式不改变行为，照常比对以便重定基线");
            }

            Mod.Logger.Info(
                $"[M3] 已安装：mode={(shadowMode ? "Shadow（只比对、不接管）" : "Index")}, "
                + $"fingerprint={(matched ? "OK" : "MISMATCH")}, 写入点 4 个 + Exists 1 个");

            return () =>
            {
                s_Active = false;
                Mod.Logger.Info($"[M3] 会话汇总：{FormatSummary()}");
                if (s_ShadowMode)
                {
                    Mod.Logger.Info($"[M3] 影子比对汇总：{FormatShadowSummary()}");
                }
            };
        }

        #endregion

        #region Helpers

        // === 报告输出（供 M0 报告第 4、7 节与卸载汇总） ===

        /// <summary>
        /// 一行统计摘要：模式、指纹、查询与作答次数、交回原版的原因分布、重建次数与耗时、条目数核对结果。
        /// </summary>
        public static string FormatSummary()
        {
            if (!s_Installed)
            {
                return "未安装";
            }

            double rebuildMs = Interlocked.Read(ref s_RebuildTicks) * TicksToMs;
            return $"mode={(s_ShadowMode ? "Shadow" : "Index")}, fingerprint={(s_FingerprintMatched ? "OK" : "MISMATCH")}, "
                + $"queries={Interlocked.Read(ref s_Queries)}, indexAnswers={Interlocked.Read(ref s_IndexAnswers)}, "
                + $"fallbacks={FormatFallbacks()}, "
                + $"rebuilds={Interlocked.Read(ref s_Rebuilds)} / {rebuildMs.ToString("F2", CultureInfo.InvariantCulture)} ms, "
                + $"untrackedWrites={Interlocked.Read(ref s_UntrackedWrites)}, indexDisabled={Volatile.Read(ref s_IndexDisabled) != 0}";
        }

        /// <summary>
        /// 影子比对结果摘要；未安装或处于索引模式时给出说明。
        /// </summary>
        public static string FormatShadowSummary()
        {
            if (!s_Installed)
            {
                return "M3 未安装（影子比对随 M3 模块运行）";
            }

            if (!s_ShadowMode)
            {
                return "索引模式（ShadowValidation 关闭），未做比对";
            }

            return $"checked={Interlocked.Read(ref s_ShadowChecked)}, skipped={Interlocked.Read(ref s_ShadowSkipped)}, "
                + $"mismatches={Interlocked.Read(ref s_ShadowMismatches)}";
        }

        private static string FormatFallbacks()
        {
            if (s_FallbackReasons.IsEmpty)
            {
                return "0";
            }

            long total = 0;
            StringBuilder sb = new StringBuilder(128);
            foreach (KeyValuePair<string, long> kvp in s_FallbackReasons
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

        // === 索引求解 ===

        /// <summary>
        /// 按索引求解一次 <c>Exists</c> 查询。返回 <c>false</c> 表示本次不可信、须交回原版（原因已计数）。
        /// </summary>
        private static bool TryAnswer(
            FileSystemDataSource ds,
            AssetDataPath path,
            Type type,
            out bool found,
            out Colossal.Hash128 guid,
            out IndexState state,
            out long version)
        {
            found = false;
            guid = default(Colossal.Hash128);
            state = null;
            version = 0;

            if (Volatile.Read(ref s_IndexDisabled) != 0)
            {
                RecordFallback("IndexDisabled");
                return false;
            }

            if (path == null)
            {
                // 交回原版，由原版照原样抛出异常
                RecordFallback("NullPath");
                return false;
            }

            try
            {
                state = s_States.GetOrCreateValue(ds);

                // 读端先读进行中写入数、再读版本号；写端先递增版本号、再递减写入数，两边配合不留窗口
                if (Volatile.Read(ref state.InFlightWrites) > 0)
                {
                    RecordFallback("InFlightWrite");
                    return false;
                }

                version = Volatile.Read(ref state.Version);

                if (!ds.assetFactory.GetAssetExtensions(type, out IReadOnlyList<string> extensions)
                    || extensions == null
                    || extensions.Count == 0)
                {
                    RecordFallback("NoExtension");
                    return false;
                }

                string ext = extensions[0];
                if (!IsIndexableExtension(ext))
                {
                    RecordFallback("UnsupportedExtension");
                    return false;
                }

                ConcurrentDictionary<Colossal.Hash128, FileSystemDataSource.EntryInfo> map = GetGuidMap(ds);
                if (map == null)
                {
                    RecordFallback("MapUnavailable");
                    return false;
                }

                IndexSnapshot snapshot = Volatile.Read(ref state.Snapshot);
                if (snapshot == null
                    || snapshot.Version != version
                    || !string.Equals(snapshot.Extension, ext, StringComparison.Ordinal))
                {
                    // 同一版本已重建失败过：不再重复整表遍历
                    if (Volatile.Read(ref state.FailedVersion) == version)
                    {
                        RecordFallback("RebuildFailed");
                        return false;
                    }

                    snapshot = Rebuild(map, ext, version);

                    // 重建期间有写入：快照可能脏，不发布、不作答
                    if (!IsStable(state, version))
                    {
                        RecordFallback("WriteDuringRebuild");
                        return false;
                    }

                    if (snapshot == null)
                    {
                        Volatile.Write(ref state.FailedVersion, version);
                        RecordFallback("RebuildFailed");
                        return false;
                    }

                    Publish(state, snapshot);
                }

                // 条目数核对：版本号未变而条目数变化，说明有修改绕过了已挂钩的写入点
                int count = map.Count;
                if (!IsStable(state, version))
                {
                    RecordFallback("WriteDuringQuery");
                    return false;
                }

                if (count != snapshot.EntryCount)
                {
                    DisableOnUntrackedWrite(ds, snapshot.EntryCount, count);
                    RecordFallback("UntrackedWrite");
                    return false;
                }

                // 与原版同一组键：散装 = 路径 + 扩展名；包内 = (路径 + ".cok", 文件名 + 扩展名)
                string basePath = path.ToPath(PathEscapePolicy);
                bool hasLoose = snapshot.Loose.TryGetValue(basePath + ext, out IndexHit looseHit);
                bool hasPackaged = snapshot.Packaged.TryGetValue(
                    new PackagedKey(basePath + PackageExtension, path.ToFilename(PathEscapePolicy) + ext),
                    out IndexHit packagedHit);

                if (!IsStable(state, version))
                {
                    RecordFallback("WriteDuringQuery");
                    return false;
                }

                if (hasLoose && hasPackaged)
                {
                    // 原版返回枚举顺序中的首个命中：取序号较小者
                    found = true;
                    guid = looseHit.Ordinal < packagedHit.Ordinal ? looseHit.Guid : packagedHit.Guid;
                }
                else if (hasLoose)
                {
                    found = true;
                    guid = looseHit.Guid;
                }
                else if (hasPackaged)
                {
                    found = true;
                    guid = packagedHit.Guid;
                }

                return true;
            }
            catch (Exception ex)
            {
                RecordFallback("Exception:" + ex.GetType().Name, ex.Message);
                return false;
            }
        }

        /// <summary>
        /// 按 <c>m_GuidToPhysicalData</c> 当前的枚举顺序重建索引快照。
        /// 遇到原版会抛异常的条目（条目或其路径为空等）返回 <c>null</c>，交回原版处理。
        /// </summary>
        private static IndexSnapshot Rebuild(
            ConcurrentDictionary<Colossal.Hash128, FileSystemDataSource.EntryInfo> map,
            string ext,
            long version)
        {
            long start = Stopwatch.GetTimestamp();
            Dictionary<string, IndexHit> loose = new Dictionary<string, IndexHit>(StringComparer.OrdinalIgnoreCase);
            Dictionary<PackagedKey, IndexHit> packaged = new Dictionary<PackagedKey, IndexHit>();
            int ordinal = 0;

            try
            {
                foreach (KeyValuePair<Colossal.Hash128, FileSystemDataSource.EntryInfo> kvp in map)
                {
                    int current = ordinal++;
                    FileSystemDataSource.EntryInfo info = kvp.Value;
                    string fullPath = info?.path;
                    if (fullPath == null)
                    {
                        LogRebuildAnomalyOnce("条目或其 path 为空");
                        return null;
                    }

                    // relativePath 是 path 的后缀：先用 path 做不分配内存的必要条件预筛，只对候选条目取 relativePath
                    if (fullPath.EndsWith(PackageExtension, StringComparison.OrdinalIgnoreCase))
                    {
                        // 包内分支要求 fileNameWithExtension 以扩展名结尾；extension 不短于扩展名时只看 extension，免去拼接
                        string entryExtension = info.extension ?? string.Empty;
                        if (entryExtension.Length >= ext.Length
                            && !entryExtension.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        string nameWithExtension = info.fileNameWithExtension;
                        if (!nameWithExtension.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        string relativePath = info.relativePath;
                        if (!relativePath.EndsWith(PackageExtension, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        PackagedKey key = new PackagedKey(relativePath, nameWithExtension);
                        if (!packaged.ContainsKey(key))
                        {
                            packaged.Add(key, new IndexHit(kvp.Key, current));
                        }
                    }
                    else if (fullPath.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                    {
                        string relativePath = info.relativePath;
                        if (relativePath.EndsWith(ext, StringComparison.OrdinalIgnoreCase) && !loose.ContainsKey(relativePath))
                        {
                            loose.Add(relativePath, new IndexHit(kvp.Key, current));
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                LogRebuildAnomalyOnce(ex.GetType().Name + ": " + ex.Message);
                return null;
            }
            finally
            {
                Interlocked.Increment(ref s_Rebuilds);
                Interlocked.Add(ref s_RebuildTicks, Math.Max(0, Stopwatch.GetTimestamp() - start));
            }

            return new IndexSnapshot(version, ext, ordinal, loose, packaged);
        }

        /// <summary>
        /// 发布快照；已有更新版本的快照时保留后者。
        /// </summary>
        private static void Publish(IndexState state, IndexSnapshot snapshot)
        {
            while (true)
            {
                IndexSnapshot current = Volatile.Read(ref state.Snapshot);
                if (current != null && current.Version > snapshot.Version)
                {
                    return;
                }

                if (Interlocked.CompareExchange(ref state.Snapshot, snapshot, current) == current)
                {
                    return;
                }
            }
        }

        /// <summary>
        /// 自读取 <paramref name="version"/> 以来没有写入进行中、也没有写入完成。
        /// 先读写入数再读版本号：写端是先递增版本号、再递减写入数。
        /// </summary>
        private static bool IsStable(IndexState state, long version)
        {
            return Volatile.Read(ref state.InFlightWrites) == 0
                && Volatile.Read(ref state.Version) == version;
        }

        /// <summary>
        /// 扩展名须以 "." 开头，且与 ".cok" 互不为后缀。这是原版两个分支互斥的前提，否则同一条目可能两边都满足，索引不代答。
        /// </summary>
        private static bool IsIndexableExtension(string ext)
        {
            return ext != null
                && ext.Length >= 2
                && ext[0] == '.'
                && !ext.EndsWith(PackageExtension, StringComparison.OrdinalIgnoreCase)
                && !PackageExtension.EndsWith(ext, StringComparison.OrdinalIgnoreCase);
        }

        private static ConcurrentDictionary<Colossal.Hash128, FileSystemDataSource.EntryInfo> GetGuidMap(FileSystemDataSource ds)
        {
            return s_GuidMapField?.GetValue(ds) as ConcurrentDictionary<Colossal.Hash128, FileSystemDataSource.EntryInfo>;
        }

        // === 交回原版与异常记录 ===

        /// <summary>
        /// 按原因计数；同一原因只在首次记一行 INFO，次数汇总进报告（红线 7）。
        /// </summary>
        private static void RecordFallback(string reason, string detail = null)
        {
            long count = s_FallbackReasons.AddOrUpdate(reason, 1, (_, old) => old + 1);
            if (count == 1)
            {
                Mod.Logger.Info(detail == null
                    ? $"[M3] 交回原版：{reason}（同一原因只记首次，次数见汇总）"
                    : $"[M3] 交回原版：{reason}（{detail}；同一原因只记首次，次数见汇总）");
            }
        }

        private static void DisableOnUntrackedWrite(FileSystemDataSource ds, int expected, int actual)
        {
            Interlocked.Increment(ref s_UntrackedWrites);
            if (Interlocked.CompareExchange(ref s_IndexDisabled, 1, 0) == 0)
            {
                Mod.Logger.Warn(
                    $"[M3] 检测到绕过已挂钩写入点的修改（{ds.GetType().Name}：快照条目 {expected}，当前 {actual}），本会话停用索引、交回原版");
            }
        }

        private static void LogRebuildAnomalyOnce(string detail)
        {
            if (Interlocked.CompareExchange(ref s_RebuildAnomalyLogged, 1, 0) == 0)
            {
                Mod.Logger.Warn($"[M3] 索引重建遇到无法按原版语义建表的条目（{detail}），该版本交回原版");
            }
        }

        private static void RequireTarget(MethodBase method, string label)
        {
            if (method == null)
            {
                throw new ModuleGuardException($"补丁目标缺失：{label}，M3 不启用");
            }
        }

        private static void ResetSessionState()
        {
            Interlocked.Exchange(ref s_Queries, 0);
            Interlocked.Exchange(ref s_IndexAnswers, 0);
            Interlocked.Exchange(ref s_Rebuilds, 0);
            Interlocked.Exchange(ref s_RebuildTicks, 0);
            Interlocked.Exchange(ref s_UntrackedWrites, 0);
            Interlocked.Exchange(ref s_ShadowChecked, 0);
            Interlocked.Exchange(ref s_ShadowSkipped, 0);
            Interlocked.Exchange(ref s_ShadowMismatches, 0);
            Interlocked.Exchange(ref s_IndexDisabled, 0);
            Interlocked.Exchange(ref s_RebuildAnomalyLogged, 0);
            s_FallbackReasons.Clear();
        }

        #endregion

        #region HarmonyPatches

        // --- FileSystemDataSource.Exists（索引模式） ---

        private static bool Exists_Prefix(
            FileSystemDataSource __instance,
            AssetDataPath path,
            Type type,
            ref Colossal.Hash128 guid,
            ref bool __result)
        {
            if (!s_Active || type != typeof(ExecutableAsset) || __instance == null)
            {
                return true;
            }

            Interlocked.Increment(ref s_Queries);
            if (!TryAnswer(__instance, path, type, out bool found, out Colossal.Hash128 hitGuid, out _, out _))
            {
                return true;
            }

            Interlocked.Increment(ref s_IndexAnswers);

            // 未命中时 hitGuid 为 default，与原版 L364 一致
            guid = hitGuid;
            __result = found;
            return false;
        }

        // --- FileSystemDataSource.Exists（影子模式：只比对、不接管） ---

        private static void Exists_ShadowPrefix(
            FileSystemDataSource __instance,
            AssetDataPath path,
            Type type,
            out ShadowState __state)
        {
            __state = default(ShadowState);
            if (!s_Active || type != typeof(ExecutableAsset) || __instance == null)
            {
                return;
            }

            Interlocked.Increment(ref s_Queries);
            if (TryAnswer(__instance, path, type, out bool found, out Colossal.Hash128 hitGuid, out IndexState state, out long version))
            {
                Interlocked.Increment(ref s_IndexAnswers);
                __state = new ShadowState(state, version, found, hitGuid);
            }
        }

        private static void Exists_ShadowPostfix(
            FileSystemDataSource __instance,
            AssetDataPath path,
            ref Colossal.Hash128 guid,
            bool __result,
            ShadowState __state)
        {
            IndexState state = __state.State;
            if (state == null)
            {
                return;
            }

            // 原版执行期间有写入：两边看到的不是同一份表，本次不比
            if (!IsStable(state, __state.Version))
            {
                Interlocked.Increment(ref s_ShadowSkipped);
                return;
            }

            Interlocked.Increment(ref s_ShadowChecked);
            if (__state.Found == __result && (!__result || __state.Guid == guid))
            {
                return;
            }

            long mismatches = Interlocked.Increment(ref s_ShadowMismatches);
            if (mismatches <= MaxMismatchLogs)
            {
                Mod.Logger.Warn(
                    $"[M3][Shadow] Exists 不一致! ds={__instance?.GetType().Name}, path='{path}', "
                    + $"vanilla=({__result},{guid}), index=({__state.Found},{__state.Guid})");
            }
        }

        // --- 四个写入点：AddEntry(13p) / Delete(4p) / DeleteCache / Dispose ---

        // 只取 __instance 与 __state：Harmony 不把它算作影响原方法的前缀，别的前缀跳过原方法时也照常执行，计数保持平衡
        private static void WritePoint_Prefix(FileSystemDataSource __instance, out IndexState __state)
        {
            __state = null;
            if (__instance == null)
            {
                return;
            }

            // 不看 s_Active：补丁在位期间一直计数，避免停用窗口内的写入漏记
            IndexState state = s_States.GetOrCreateValue(__instance);
            Interlocked.Increment(ref state.InFlightWrites);
            __state = state;
        }

        private static Exception WritePoint_Finalizer(IndexState __state, Exception __exception)
        {
            if (__state != null)
            {
                // 先递增版本号、再递减进行中写入数（与读端的读取顺序配合）
                Interlocked.Increment(ref __state.Version);
                Interlocked.Decrement(ref __state.InFlightWrites);
            }

            return __exception;
        }

        #endregion

        #region Nested Types

        /// <summary>
        /// 单个数据源的进行中写入数、版本号与索引快照。
        /// </summary>
        private sealed class IndexState
        {
            public int InFlightWrites;
            public long Version;
            public long FailedVersion = -1;
            public IndexSnapshot Snapshot;
        }

        /// <summary>
        /// 某一版本下的只读索引：散装表按 <c>relativePath</c>，包内表按（<c>relativePath</c>，<c>fileNameWithExtension</c>），各键只记首个命中。
        /// </summary>
        private sealed class IndexSnapshot
        {
            public readonly long Version;
            public readonly string Extension;
            public readonly int EntryCount;
            public readonly Dictionary<string, IndexHit> Loose;
            public readonly Dictionary<PackagedKey, IndexHit> Packaged;

            public IndexSnapshot(
                long version,
                string extension,
                int entryCount,
                Dictionary<string, IndexHit> loose,
                Dictionary<PackagedKey, IndexHit> packaged)
            {
                Version = version;
                Extension = extension;
                EntryCount = entryCount;
                Loose = loose;
                Packaged = packaged;
            }
        }

        private readonly struct IndexHit
        {
            public readonly Colossal.Hash128 Guid;
            public readonly int Ordinal;

            public IndexHit(Colossal.Hash128 guid, int ordinal)
            {
                Guid = guid;
                Ordinal = ordinal;
            }
        }

        private readonly struct PackagedKey : IEquatable<PackagedKey>
        {
            public readonly string RelativePath;
            public readonly string FileNameWithExtension;

            public PackagedKey(string relativePath, string fileNameWithExtension)
            {
                RelativePath = relativePath ?? string.Empty;
                FileNameWithExtension = fileNameWithExtension ?? string.Empty;
            }

            public bool Equals(PackagedKey other)
            {
                return string.Equals(RelativePath, other.RelativePath, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(FileNameWithExtension, other.FileNameWithExtension, StringComparison.OrdinalIgnoreCase);
            }

            public override bool Equals(object obj)
            {
                return obj is PackagedKey other && Equals(other);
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

        /// <summary>
        /// 影子模式前缀传给后缀的索引答案与所依据的版本。
        /// </summary>
        private readonly struct ShadowState
        {
            public readonly IndexState State;
            public readonly long Version;
            public readonly bool Found;
            public readonly Colossal.Hash128 Guid;

            public ShadowState(IndexState state, long version, bool found, Colossal.Hash128 guid)
            {
                State = state;
                Version = version;
                Found = found;
                Guid = guid;
            }
        }

        #endregion
    }
}
