// Copyright (c) 2024 Noel2(Noel-leoN)
// Licensed under the MIT License.
// See LICENSE in the project root for full license information.
// When using this part of the code, please clearly credit MapExt2 and the author.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using Colossal.Logging;
using Game;
using HarmonyLib;
using MapExtPDX.MapExt.Core;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Jobs.LowLevel.Unsafe;
using UnityEngine;

namespace MapExtPDX.MapExt.Tools.CrashRecording
{
    /// <summary>
    /// 闪退记录器，由“开发者选项”页的开关控制，默认关。关着时不挂补丁、每帧系统停用，没有开销。
    ///
    /// <para><b>查什么</b>：正式版游戏去掉了命令缓冲的安全检查，往不存在的实体、或实体上没有的组件里写数据（下称“踩空”）
    /// 不会报错，而是写坏内存，当场或稍后闪退，日志里没有任何线索。</para>
    ///
    /// <para><b>怎么查</b>：给命令缓冲回放的唯一入口 <c>EntityCommandBuffer.PlaybackInternal</c> 挂前后置补丁。
    /// 前置先把来源系统、阶段、帧写进循环记录（<see cref="PlaybackTrail"/>，闪退后仍在），
    /// 再由 <see cref="EcbScanner"/> 把这批命令预演一遍，把踩空的命令连同目标写进文本日志。只读不拦截，不改任何命令。</para>
    ///
    /// <para><b>扫描范围</b>：修改阶段与工具阶段逐条推演；其余阶段命令多，先快速检查，有疑点才推演，每帧限时，超时就按比例抽样。</para>
    ///
    /// <para><b>局限</b>：只能直接指出踩空的系统。别的闪退（Job 越界、显卡驱动、内存耗尽等）只能看到闪退前最后一次回放和当时的工具。</para>
    ///
    /// <para><b>文件</b>：<c>Logs/MapExtCrashRecorder-时间.log</c> 与同名 <c>.bin</c>，只留最近 10 份。
    /// 上一份没有正常收尾时，下次开始记录会写明闪退前最后一次回放。</para>
    ///
    /// <para><b>与自检的关系</b>：用独立的 Harmony ID，会话补丁快照只收 modes／global 两个 ID，不会把它当成问题。
    /// 游戏更新后若内存布局变了，<see cref="EcbLayoutCheck"/> 会发现，此时只记录回放、不读命令。</para>
    /// </summary>
    internal static unsafe class CrashRecorder
    {
        private const string Tag = nameof(CrashRecorder);

        // === Constants ===

        #region Constants

        /// <summary>记录器专用 Harmony ID，撤补丁时只按它撤下。</summary>
        internal const string HarmonyId = MapExtPDX.Mod.ModName + "_crashrecorder";

        private const string kFilePrefix = "MapExtCrashRecorder-";
        private const string kStampFormat = "yyyyMMdd-HHmmss";

        /// <summary>保留最近几份记录（含正在写的这一份）。</summary>
        private const int kKeptSessions = 10;

        /// <summary>汇总间隔（秒）。</summary>
        private const double kSummarySeconds = 300;

        /// <summary>快速检查每帧的时间预算（毫秒），超出就降低抽样率。</summary>
        private const double kQuickBudgetMs = 2;

        private const double kMinQuickRate = 1 / 32.0;

        /// <summary>快速检查报疑点后，同一来源前若干次都做完整推演，之后隔几次才做一次。</summary>
        private const int kFreeFullScans = 300;

        private const int kFullScanStride = 64;

        /// <summary>同一类踩空写几次明细，以及一次会话的明细总上限；次数照常累计。</summary>
        private const int kDetailsPerKind = 10;

        private const int kMaxDetails = 2000;

        private const int kMaxTableRows = 120;

        /// <summary>记录器自身出错到这个次数就不再扫描，只记录回放。</summary>
        private const int kMaxFailures = 3;

        #endregion

        // === Fields ===

        #region Fields

        /// <summary>踩空按“来源、阶段、命令、组件、原因”归类统计。</summary>
        private struct FaultKey : IEquatable<FaultKey>
        {
            public string Source;
            public SystemUpdatePhase Phase;
            public EcbCommand Command;
            public int TypeIndex;
            public EcbFault Fault;

            public bool Equals(FaultKey other)
                => Phase == other.Phase && Command == other.Command && TypeIndex == other.TypeIndex && Fault == other.Fault
                    && string.Equals(Source, other.Source, StringComparison.Ordinal);

            public override bool Equals(object obj) => obj is FaultKey other && Equals(other);

            public override int GetHashCode()
                => ((((Source.GetHashCode() * 397) ^ TypeIndex) * 397 ^ (int)Command) * 31 ^ (int)Phase) * 31 ^ (int)Fault;
        }

        private sealed class FaultCount
        {
            public int Count;
            public int LastFrame;
        }

        private static readonly EcbScanner s_Scanner = new EcbScanner();
        private static readonly StringBuilder s_Text = new StringBuilder(4096);
        private static readonly Dictionary<FaultKey, FaultCount> s_Faults = new Dictionary<FaultKey, FaultCount>();
        private static readonly Dictionary<SystemHandle, string> s_SystemNames = new Dictionary<SystemHandle, string>();
        private static readonly Dictionary<SystemHandle, string> s_SelfMadeNames = new Dictionary<SystemHandle, string>();
        private static readonly Dictionary<string, int> s_FullScans = new Dictionary<string, int>();

        // OnLoad 登记后有值，卸载时清空
        private static UpdateSystem s_UpdateSystem;
        private static World s_World;
        private static CrashRecorderSystem s_System;

        // 记录期间有值
        private static Harmony s_Harmony;
        private static MethodInfo s_Target;
        private static StreamWriter s_Log;
        private static PropertyInfo s_ExecutingSystem;
        private static int s_OffsetSystemId;
        private static int s_OffsetOrigin;
        private static int s_Thread;
        private static int s_Failures;
        private static int s_Details;

        /// <summary>补丁已挂上，正在记录。</summary>
        private static bool s_Recording;

        /// <summary>内存布局核对一致，可以按写死的偏移读命令缓冲。</summary>
        private static bool s_LayoutOk;

        /// <summary>布局与自检都通过，可以扫描命令。</summary>
        private static bool s_Scan;

        private static bool s_InPlayback;

        // 自上次汇总以来的统计
        private static long s_LastSummary;
        private static long s_FrameTicks;
        private static long s_TotalTicks;
        private static long s_MaxTicks;
        private static long s_FullCommands;
        private static long s_QuickCommands;
        private static int s_Frames;
        private static int s_Playbacks;
        private static int s_Oversized;

        // 快速检查的限时与抽样
        private static long s_QuickTicks;
        private static double s_QuickRate = 1;

        /// <summary>把实体写成文字用；没有在记录时为 null。</summary>
        internal static EcbWorldView View { get; private set; }

        #endregion

        // === Lifecycle ===

        #region Lifecycle

        /// <summary>
        /// <c>OnLoad</c> 读完设置后调用一次：登记每帧系统；开关已打开时立即开始记录。
        /// 失败只写警告，不影响 Mod 的其余部分。
        /// </summary>
        public static void Initialize(UpdateSystem updateSystem, bool enabled)
        {
            try
            {
                // 不论开关一律登记，关着时停用：登记会让 UpdateSystem 重新排序，不宜等玩家打开开关时再做
                updateSystem.UpdateBefore<CrashRecorderSystem>(SystemUpdatePhase.Modification1);
                s_System = updateSystem.World.GetOrCreateSystemManaged<CrashRecorderSystem>();
                s_System.Enabled = false;
                s_World = updateSystem.World;
                s_UpdateSystem = updateSystem;
            }
            catch (Exception e)
            {
                ModLog.Warn(Tag, $"登记失败，本次不可用: {e}");
                return;
            }

            if (enabled)
                Start();
        }

        /// <summary>“开发者选项”页的开关，立即生效。</summary>
        public static void SetEnabled(bool enabled)
        {
            if (s_UpdateSystem == null || enabled == s_Recording)
                return;
            if (enabled)
                Start();
            else
                Stop("已在设置中关闭");
        }

        /// <summary>Mod 卸载或游戏退出时调用：正常收尾，再撤下自己的补丁。</summary>
        public static void Shutdown()
        {
            if (s_Recording)
                Stop("游戏退出或 Mod 卸载");
            s_UpdateSystem = null;
            s_World = null;
            s_System = null;
        }

        /// <summary>每帧一次，由 <see cref="CrashRecorderSystem"/> 调用：结算开销、调整抽样率、定时写汇总。</summary>
        internal static void Tick()
        {
            if (!s_Recording)
                return;
            s_Thread = Thread.CurrentThread.ManagedThreadId; // 系统更新必在主线程，以此为准
            s_Frames++;
            s_TotalTicks += s_FrameTicks;
            s_MaxTicks = Math.Max(s_MaxTicks, s_FrameTicks);
            s_FrameTicks = 0;

            double quickMs = ToMilliseconds(s_QuickTicks);
            s_QuickTicks = 0;
            if (quickMs > kQuickBudgetMs)
                s_QuickRate = Math.Max(kMinQuickRate, s_QuickRate * kQuickBudgetMs / quickMs);
            else if (s_QuickRate < 1)
                s_QuickRate = Math.Min(1, s_QuickRate * 1.05);

            if (ToMilliseconds(Stopwatch.GetTimestamp() - s_LastSummary) >= kSummarySeconds * 1000)
                WriteSummary("每 5 分钟");
        }

        /// <summary>往文本日志写一行。每行都立即交给系统，闪退也不会丢；写不进去就不再写，不抛异常。</summary>
        internal static void WriteLine(string text)
        {
            if (s_Log == null)
                return;
            try
            {
                s_Log.Write("[" + DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + " 帧" + Time.frameCount + "] " + text + "\n");
            }
            catch (Exception e)
            {
                s_Log = null;
                ModLog.Warn(Tag, $"文本日志写不进去，此后只写循环记录: {e.Message}");
            }
        }

        /// <summary>记录器自身出错：记下来，次数多了就不再扫描。</summary>
        internal static void Fail(string where, Exception exception)
        {
            WriteLine("记录器自身出错（" + where + "）：" + exception);
            if (++s_Failures == kMaxFailures && s_Scan)
            {
                s_Scan = false;
                WriteLine("出错次数到上限，不再扫描，只记录回放");
            }
        }

        private static void Start()
        {
            try
            {
                ResetSession();
                View = new EcbWorldView(s_World);

                string folder = LogManager.kDefaultLogPath;
                Directory.CreateDirectory(folder);
                string previous = DescribeUncleanExit(folder, out bool diedWhileScanning);

                string path = Path.Combine(folder, kFilePrefix + DateTime.Now.ToString(kStampFormat, CultureInfo.InvariantCulture)).Replace('\\', '/');
                var stream = new FileStream(path + ".log", FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                s_Log = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
                WriteLine("MapExt " + MapExtPDX.Mod.ModVersion + "，游戏 " + Application.version
                    + "。下文“踩空”指往不存在的实体、或实体上没有的组件里写数据：游戏不报错，但可能写坏内存而闪退");
                if (previous != null)
                {
                    WriteLine(previous);
                    ModLog.Warn(Tag, previous);
                }

                if (!OpenTrail(path + ".bin"))
                    WriteLine("循环记录打不开，只写文本日志");
                s_Scan = PrepareScanner();
                if (s_Scan && diedWhileScanning)
                {
                    s_Scan = false;
                    WriteLine("上次停在记录器扫描途中，这一次只记录回放、不扫描，以便分清是不是记录器引起的");
                }

                Patch();
                s_Recording = true;
                s_System.Enabled = true;
                WriteLine(s_Scan ? "开始记录：修改阶段与工具阶段逐条推演，其余阶段快速检查" : "开始记录：只记录回放，不扫描命令");
                ModLog.Ok(Tag, $"已开始记录: {path}.log" + (s_Scan ? "" : "（只记录回放，不扫描命令）"));
                DeleteOldSessions(folder);
            }
            catch (Exception e)
            {
                ModLog.Warn(Tag, $"没有启动: {e}");
                Stop(null);
            }
        }

        /// <param name="reason">写进汇总的停止原因；启动失败时为 null，只做清理。</param>
        private static void Stop(string reason)
        {
            s_Recording = false;
            s_InPlayback = false;
            try
            {
                if (s_System != null)
                    s_System.Enabled = false;
                if (s_Target != null)
                    s_Harmony?.Unpatch(s_Target, HarmonyPatchType.All, HarmonyId);
            }
            catch (Exception e)
            {
                ModLog.Warn(Tag, $"撤下补丁时出错: {e.Message}");
            }

            s_Target = null;
            if (reason != null)
            {
                WriteSummary(reason);
                ModLog.Ok(Tag, $"已停止记录: {reason}");
            }

            PlaybackTrail.Close();
            try
            {
                s_Log?.Dispose();
            }
            catch (Exception)
            {
                // 关不上也不影响：每行都已交给系统
            }

            s_Log = null;
            ResetSession();
        }

        private static void ResetSession()
        {
            View = null;
            s_Faults.Clear();
            s_SystemNames.Clear();
            s_SelfMadeNames.Clear();
            s_FullScans.Clear();
            s_Failures = 0;
            s_Details = 0;
            s_Scan = false;
            s_LayoutOk = false;
            s_QuickTicks = 0;
            s_QuickRate = 1;
            s_FrameTicks = 0;
            s_Thread = Thread.CurrentThread.ManagedThreadId;
            ResetPeriod();
        }

        private static void ResetPeriod()
        {
            s_LastSummary = Stopwatch.GetTimestamp();
            s_TotalTicks = 0;
            s_MaxTicks = 0;
            s_FullCommands = 0;
            s_QuickCommands = 0;
            s_Frames = 0;
            s_Playbacks = 0;
            s_Oversized = 0;
        }

        #endregion

        // === Helpers ===

        #region Helpers

        // --- 补丁 ---

        /// <summary>挂在回放入口上的前后置补丁。不标 <c>[HarmonyPatch]</c>：由本类按开关挂上、撤下。</summary>
        internal static class Patches
        {
            public static void Prefix(ref EntityCommandBuffer __instance) => OnPlaybackBegin(ref __instance);

            public static void Postfix() => OnPlaybackEnd();
        }

        private static void Patch()
        {
            const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            s_OffsetSystemId = OffsetOf(typeof(EntityCommandBuffer).GetField("SystemID", any));
            s_OffsetOrigin = OffsetOf(typeof(EntityCommandBuffer).GetField("OriginSystemHandle", any));
            s_ExecutingSystem = typeof(WorldUnmanaged).GetProperty("ExecutingSystem", any);

            MethodInfo target = typeof(EntityCommandBuffer).GetMethod("PlaybackInternal", any);
            if (target == null)
                throw new MissingMethodException(nameof(EntityCommandBuffer), "PlaybackInternal");
            s_Harmony = s_Harmony ?? new Harmony(HarmonyId);
            s_Target = target;
            s_Harmony.Patch(target,
                prefix: new HarmonyMethod(typeof(Patches), nameof(Patches.Prefix)),
                postfix: new HarmonyMethod(typeof(Patches), nameof(Patches.Postfix)));
        }

        private static int OffsetOf(FieldInfo field) => field == null ? -1 : UnsafeUtility.GetFieldOffset(field);

        private static void OnPlaybackBegin(ref EntityCommandBuffer buffer)
        {
            if (!s_Recording || Thread.CurrentThread.ManagedThreadId != s_Thread)
                return;
            long start = Stopwatch.GetTimestamp();
            try
            {
                Examine(ref buffer);
            }
            catch (Exception e)
            {
                Fail("扫描命令", e);
                if (s_InPlayback)
                    PlaybackTrail.Scanned(PlaybackTrail.ScanFailed, 0);
            }

            s_FrameTicks += Stopwatch.GetTimestamp() - start;
        }

        private static void OnPlaybackEnd()
        {
            if (!s_InPlayback || Thread.CurrentThread.ManagedThreadId != s_Thread)
                return;
            s_InPlayback = false;
            PlaybackTrail.End();
        }

        // --- 记录与扫描 ---

        private static void Examine(ref EntityCommandBuffer buffer)
        {
            byte* self = (byte*)UnsafeUtility.AddressOf(ref buffer);
            byte* data = null;
            int chains = -1;
            if (s_LayoutOk)
            {
                data = *(byte**)(self + EcbLayout.BufferData);
                if (data == null || data[EcbLayout.DataShouldPlayback] == 0)
                    return;
                chains = *(int*)(data + EcbLayout.DataChainCount);
                if (chains <= 0)
                    return; // 空缓冲，回放什么也不做
            }

            // 系统自己 new 的缓冲不带来源，改记当前正在执行的系统
            int systemId = s_OffsetSystemId < 0 || s_OffsetOrigin < 0 ? 0 : *(int*)(self + s_OffsetSystemId);
            bool selfMade = systemId == 0;
            string source = selfMade
                ? SourceName(s_ExecutingSystem?.GetValue(s_World.Unmanaged) is SystemHandle executing ? executing : default, true)
                : SourceName(*(SystemHandle*)(self + s_OffsetOrigin), false);

            SystemUpdatePhase phase = s_UpdateSystem.currentPhase;
            bool full = s_Scan && IsFullyScanned(phase);
            bool quick = s_Scan && !full && IsSampled(systemId);
            s_InPlayback = true;
            s_Playbacks++;
            PlaybackTrail.Begin(full || quick ? PlaybackTrail.Scanning : PlaybackTrail.Playing, Time.frameCount, (int)phase, chains, systemId, source);
            if (!full && !quick)
                return;

            if (quick)
            {
                long start = Stopwatch.GetTimestamp();
                bool doubtful = s_Scanner.Quick(data, JobsUtility.ThreadIndexCount, View);
                s_QuickTicks += Stopwatch.GetTimestamp() - start;
                s_QuickCommands += s_Scanner.QuickCommands;
                if (!doubtful || !AllowFullScan(source))
                {
                    PlaybackTrail.Scanned(s_Scanner.QuickCommands, doubtful ? PlaybackTrail.Doubtful : 0);
                    return;
                }
            }

            s_Scanner.Scan(data, JobsUtility.ThreadIndexCount, View);
            s_FullCommands += s_Scanner.Commands;
            if (s_Scanner.Skipped)
                s_Oversized++;
            if (s_Scanner.Broken)
                WriteDetail("命令块读不通：来源 " + source + "，阶段 " + phase);
            if (s_Scanner.Findings.Count != 0)
                Report(source, phase, chains, selfMade);
            PlaybackTrail.Scanned(s_Scanner.Skipped ? PlaybackTrail.TooManyCommands : s_Scanner.Commands, s_Scanner.Findings.Count);
        }

        /// <summary>修改阶段与工具阶段最容易踩空、命令也不多，逐条推演；其余阶段（主要是帧末屏障）命令多，走快速检查。</summary>
        private static bool IsFullyScanned(SystemUpdatePhase phase)
        {
            switch (phase)
            {
                case SystemUpdatePhase.Modification1:
                case SystemUpdatePhase.Modification2:
                case SystemUpdatePhase.Modification2B:
                case SystemUpdatePhase.Modification3:
                case SystemUpdatePhase.Modification4:
                case SystemUpdatePhase.Modification4B:
                case SystemUpdatePhase.Modification5:
                case SystemUpdatePhase.ModificationEnd:
                case SystemUpdatePhase.PreTool:
                case SystemUpdatePhase.PostTool:
                case SystemUpdatePhase.ToolUpdate:
                case SystemUpdatePhase.ClearTool:
                case SystemUpdatePhase.ApplyTool:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>抽样率不足 100% 时，按帧号与来源打散后决定看不看。</summary>
        private static bool IsSampled(int systemId)
        {
            if (s_QuickRate >= 1)
                return true;
            uint mix = (uint)Time.frameCount * 2654435761u ^ (uint)systemId * 2246822519u;
            mix ^= mix >> 15;
            mix *= 3266489917u;
            return (mix >> 16) < s_QuickRate * 65536;
        }

        private static bool AllowFullScan(string source)
        {
            s_FullScans.TryGetValue(source, out int count);
            s_FullScans[source] = ++count;
            return count <= kFreeFullScans || count % kFullScanStride == 0;
        }

        private static string SourceName(SystemHandle handle, bool selfMade)
        {
            Dictionary<SystemHandle, string> names = selfMade ? s_SelfMadeNames : s_SystemNames;
            if (names.TryGetValue(handle, out string name))
                return name;
            name = handle == default ? "不在系统更新中" : "未知系统";
            foreach (ComponentSystemBase system in s_World.Systems)
            {
                if (system.SystemHandle == handle)
                {
                    name = system.GetType().FullName;
                    break;
                }
            }

            if (selfMade)
                name = "自建缓冲：" + name;
            names[handle] = name;
            return name;
        }

        // --- 踩空明细与汇总 ---

        private static void Report(string source, SystemUpdatePhase phase, int chains, bool selfMade)
        {
            foreach (EcbFinding finding in s_Scanner.Findings)
            {
                var key = new FaultKey
                {
                    Source = source,
                    Phase = phase,
                    Command = finding.Command,
                    TypeIndex = finding.TypeIndex,
                    Fault = finding.Fault,
                };
                if (!s_Faults.TryGetValue(key, out FaultCount fault))
                    s_Faults[key] = fault = new FaultCount();
                fault.Count++;
                fault.LastFrame = Time.frameCount;
                if (fault.Count > kDetailsPerKind || s_Details >= kMaxDetails)
                    continue;

                s_Text.Clear().Append(finding.Command == EcbCommand.AddMultipleComponents ? "【加到了别的实体】" : "【踩空】")
                    .Append(finding.Command).Append('<').Append(EcbWorldView.TypeName(finding.TypeIndex)).Append("> ").Append(Explain(finding.Fault))
                    .Append(s_Scanner.QueryOps ? "（同批有按查询批量增删的命令，可能误判）" : "")
                    .Append("\n      来源 ").Append(source).Append("，阶段 ").Append(phase).Append("，第 ").Append(finding.Order + 1).Append('/')
                    .Append(s_Scanner.Commands).Append(" 条命令，录制链 ").Append(chains).Append("，排序键 ").Append(finding.SortKey)
                    .Append("，同类第 ").Append(fault.Count).Append(" 次")
                    .Append("\n      目标 ").Append(finding.Index).Append(':').Append(finding.Version).Append("，");
                View.Describe(s_Text, finding.Index, finding.Version);
                View.DescribeArchetype(s_Text, finding.Archetype);
                if (selfMade)
                    s_Text.Append("\n      调用栈：").Append(Environment.StackTrace);
                WriteDetail(s_Text.ToString());
            }
        }

        private static void WriteDetail(string text)
        {
            if (s_Details >= kMaxDetails)
                return;
            WriteLine(text);
            if (++s_Details == kMaxDetails)
                WriteLine("明细已到上限，此后只累计次数");
        }

        private static string Explain(EcbFault fault)
        {
            switch (fault)
            {
                case EcbFault.Dead: return "目标已销毁";
                case EcbFault.Missing: return "目标没有这个组件";
                case EcbFault.DestroyedEarlier: return "同一缓冲里先销毁了目标";
                case EcbFault.RemovedEarlier: return "同一缓冲里先摘掉了这个组件";
                case EcbFault.ForeignDeferred: return "临时编号属于别的命令缓冲";
                case EcbFault.NotCreatedYet: return "临时编号对应的实体还没创建";
                default: return "新建实体的原型里没有这个组件";
            }
        }

        private static void WriteSummary(string title)
        {
            s_Text.Clear().Append("汇总（").Append(title).Append("）：").Append(s_Frames).Append(" 帧，回放 ").Append(s_Playbacks)
                .Append(" 次；逐条推演 ").Append(s_FullCommands).Append(" 条命令，过大跳过 ").Append(s_Oversized)
                .Append(" 个缓冲；快速检查 ").Append(s_QuickCommands).Append(" 条，抽样率 ").Append((s_QuickRate * 100).ToString("0", CultureInfo.InvariantCulture))
                .Append("%；记录器平均每帧 ").Append((ToMilliseconds(s_TotalTicks) / Math.Max(1, s_Frames)).ToString("0.000", CultureInfo.InvariantCulture))
                .Append(" ms，最多 ").Append(ToMilliseconds(s_MaxTicks).ToString("0.00", CultureInfo.InvariantCulture)).Append(" ms")
                .Append("；踩空").Append(s_Faults.Count == 0 ? "：没有" : "累计：");
            foreach (KeyValuePair<FaultKey, FaultCount> pair in s_Faults
                         .OrderBy(p => p.Key.Source, StringComparer.Ordinal).ThenByDescending(p => p.Value.Count).Take(kMaxTableRows))
            {
                s_Text.Append("\n      ").Append(pair.Key.Source).Append(" | ").Append(pair.Key.Phase).Append(" | ").Append(pair.Key.Command)
                    .Append('<').Append(EcbWorldView.TypeName(pair.Key.TypeIndex)).Append("> | ").Append(Explain(pair.Key.Fault)).Append(" | ")
                    .Append(pair.Value.Count).Append(" 次，最近帧 ").Append(pair.Value.LastFrame);
            }

            if (s_Faults.Count > kMaxTableRows)
                s_Text.Append("\n      …另有 ").Append(s_Faults.Count - kMaxTableRows).Append(" 类未列出");
            WriteLine(s_Text.ToString());
            ResetPeriod();
        }

        private static double ToMilliseconds(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

        // --- 记录文件 ---

        private static bool OpenTrail(string path)
        {
            try
            {
                return PlaybackTrail.Open(path);
            }
            catch (Exception e)
            {
                ModLog.Warn(Tag, $"循环记录打不开: {e.Message}");
                return false;
            }
        }

        /// <summary>
        /// 看最近一份循环记录有没有正常收尾，没有就写出闪退前最后一次回放；一切正常或没有旧记录时返回 null。
        /// </summary>
        private static string DescribeUncleanExit(string folder, out bool diedWhileScanning)
        {
            diedWhileScanning = false;
            try
            {
                string path = OwnFiles(folder).Where(f => f.EndsWith(".bin", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(Path.GetFileName, StringComparer.Ordinal).LastOrDefault();
                if (path == null || !PlaybackTrail.TryReadTail(path, out PlaybackTrail.Tail tail) || tail.ClosedNormally)
                    return null;

                string head = "上次没有正常退出（闪退、被强行结束或断电），记录在 " + Path.GetFileNameWithoutExtension(path) + "。";
                string time = tail.TimeUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
                if (tail.Sequence <= 0)
                    return head + "从 " + time + " 开始记录，还没有任何回放就结束了，多半停在启动加载途中";

                diedWhileScanning = tail.State == PlaybackTrail.Scanning;
                string state = tail.State == PlaybackTrail.Done ? "已放完，闪退多半不在命令缓冲回放里"
                    : tail.State == PlaybackTrail.Playing ? "停在回放途中，很可能就是这里闪退"
                    : "停在记录器扫描途中";
                string faults = tail.Findings > 0 ? "，踩空 " + tail.Findings + " 处" : tail.Findings < 0 ? "，有踩空疑点" : "";
                return head + "最后一次回放：" + tail.System + "，阶段 " + (SystemUpdatePhase)tail.Phase + "，帧 " + tail.Frame + faults + "，" + state
                    + "。时间 " + time + (string.IsNullOrEmpty(tail.Note) ? "" : "。当时的工具：" + tail.Note);
            }
            catch (Exception e)
            {
                ModLog.Info(Tag, $"上一份循环记录读不出来，略过: {e.Message}");
                return null;
            }
        }

        private static void DeleteOldSessions(string folder)
        {
            try
            {
                foreach (string path in OwnFiles(folder).GroupBy(Path.GetFileNameWithoutExtension)
                             .OrderByDescending(g => g.Key, StringComparer.Ordinal).Skip(kKeptSessions).SelectMany(g => g).ToList())
                    File.Delete(path);
            }
            catch (Exception e)
            {
                // 可能正被别的程序打开，留到下次再删
                ModLog.Info(Tag, $"旧记录没有清完: {e.Message}");
            }
        }

        /// <summary>只认名字完全符合“前缀＋时间”的 .log 与 .bin，不碰别的文件。</summary>
        private static IEnumerable<string> OwnFiles(string folder)
            => Directory.GetFiles(folder, kFilePrefix + "*").Where(path =>
            {
                string extension = Path.GetExtension(path);
                return (string.Equals(extension, ".log", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(extension, ".bin", StringComparison.OrdinalIgnoreCase))
                    && DateTime.TryParseExact(Path.GetFileNameWithoutExtension(path).Substring(kFilePrefix.Length), kStampFormat,
                        CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
            });

        // --- 布局核对与自检 ---

        /// <summary>核对内存布局并自检，都通过才扫描命令。</summary>
        private static bool PrepareScanner()
        {
            string mismatch = EcbLayoutCheck.Run();
            s_LayoutOk = mismatch == null;
            string failure = mismatch == null ? SelfTest() : null;
            if (mismatch == null && failure == null)
            {
                WriteLine("内存布局一致，自检通过");
                return true;
            }

            string problem = mismatch != null ? "内存布局与预期不一致（游戏可能更新了）：" + mismatch : "自检没有通过：" + failure;
            WriteLine(problem);
            ModLog.Warn(Tag, problem);
            return false;
        }

        /// <summary>用真实的命令缓冲录几条已知命令（不回放），看扫描结果是否符合预期。</summary>
        /// <returns>通过返回 null，否则返回差异。</returns>
        private static string SelfTest()
        {
            EntityArchetype archetype = s_World.EntityManager.CreateArchetype(
                ComponentType.ReadWrite<Game.Common.Event>(), ComponentType.ReadWrite<Game.Common.PseudoRandomSeed>());
            var dead = new Entity { Index = 1, Version = int.MaxValue };

            var single = new EntityCommandBuffer(Allocator.Persistent);
            try
            {
                Entity e = single.CreateEntity(archetype);
                single.SetComponent(e, default(Game.Common.PseudoRandomSeed));
                single.SetBuffer<Game.Objects.SubObject>(e);
                single.AddBuffer<Game.Net.SubLane>(e);
                single.SetBuffer<Game.Net.SubLane>(e);
                single.SetComponent(dead, default(Game.Common.PseudoRandomSeed));
                single.AddComponent(e, new ComponentTypeSet(ComponentType.ReadWrite<Game.Common.Created>(), ComponentType.ReadWrite<Game.Objects.SubObject>()));
                single.SetBuffer<Game.Objects.SubObject>(e);
                single.RemoveComponent<Game.Common.PseudoRandomSeed>(e);
                single.SetComponent(e, default(Game.Common.PseudoRandomSeed));
                string difference = Compare("主线程录制", ref single, "10/1 ArchetypeMissing@2 Dead@5 RemovedEarlier@9");
                if (difference != null)
                    return difference;
            }
            finally
            {
                single.Dispose();
            }

            var parallel = new EntityCommandBuffer(Allocator.Persistent);
            try
            {
                EntityCommandBuffer.ParallelWriter writer = parallel.AsParallelWriter();
                Entity a = writer.CreateEntity(5, archetype);
                writer.SetComponent(5, a, default(Game.Common.PseudoRandomSeed));
                Entity b = writer.CreateEntity(3, archetype);
                writer.SetBuffer<Game.Objects.SubObject>(3, b);
                writer.AddBuffer<Game.Net.SubLane>(9, b);
                return Compare("并行录制", ref parallel, "5/2 ArchetypeMissing@1");
            }
            finally
            {
                parallel.Dispose();
            }
        }

        /// <param name="expected">“命令数/录制链数”，后接每处踩空的“原因@次序”。</param>
        private static string Compare(string name, ref EntityCommandBuffer buffer, string expected)
        {
            s_Scanner.Scan(*(byte**)((byte*)UnsafeUtility.AddressOf(ref buffer) + EcbLayout.BufferData), JobsUtility.ThreadIndexCount, View);
            string actual = s_Scanner.Commands + "/" + s_Scanner.Chains + string.Concat(s_Scanner.Findings.Select(f => " " + f.Fault + "@" + f.Order))
                + (s_Scanner.Broken ? " 读不通" : "") + (s_Scanner.Skipped ? " 过大" : "");
            return actual == expected ? null : name + "应为 " + expected + "，实际 " + actual;
        }

        #endregion
    }
}
