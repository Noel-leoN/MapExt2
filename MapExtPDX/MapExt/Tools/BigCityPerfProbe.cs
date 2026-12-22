// Copyright (c) 2024 Noel2(Noel-leoN)
// Licensed under the MIT License.
// See LICENSE in the project root for full license information.
// When using this part of the code, please clearly credit MapExt2 and the author.

#if DEBUG
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using Colossal.PSI.Environment;
using Game;
using Game.Notifications;
using Game.Simulation;
using HarmonyLib;
using MapExtPDX.MapExt.Core;
using Unity.Jobs;
using static System.FormattableString;

namespace MapExtPDX.MapExt.Tools
{
    /// <summary>
    /// BigCity 计划 0.0／0.5b 的主线程计时探针，整个文件只在 Debug 编译。
    ///
    /// <para><b>挂什么</b>：用独立的 Harmony ID（<see cref="HarmonyId"/>）给下列方法挂 Prefix／Postfix，
    /// 只用 <see cref="Stopwatch"/> 计时，不读写模拟数据；耗时含方法内 <c>Complete()</c> 的等待。
    /// 0.0：水管网、电网、电网状态、图标指令、<c>EndFrameBarrier</c>、服务覆盖、寻路设置的 <c>OnUpdate</c>；
    /// 0.5b：工业找址、休闲区更新、地价、找房的 <c>OnUpdate</c>，以及 <c>DistrictUpkeepSystem.GetTotalDistrictUpkeep</c>。
    /// 被替换的系统（服务覆盖、地价、找房）按本会话的替换声明解析到实际生效的类型再挂。</para>
    ///
    /// <para><b>事件归因</b>：水管网 step 62 应用（W）、电网 step 126 应用（E）、电网状态 step 127（S）在各自的 Prefix 里置位，
    /// 紧随其后的首次 <c>IconCommandSystem.OnUpdate</c> 与 <c>EndFrameBarrier.OnUpdate</c> 按置位组合分组后清零。
    /// 高倍速下一个渲染帧会推进多个模拟步，不能按当时的 <c>frameIndex % 128</c> 分桶。
    /// step 62／126 另记 <c>m_DataDependency</c> 是否仍未完成：只读 <c>IsCompleted</c>，不强制同步。</para>
    ///
    /// <para><b>何时记录</b>：<see cref="BigCityPerfProbeSystem"/> 读档就绪后、且模拟未暂停时才记录；
    /// 分窗、汇总与输出都由该系统负责。开关文件见 <see cref="LoadConfig"/>。</para>
    ///
    /// <para><b>与自检的关系</b>：在 <c>ModAttributionHelper.CaptureAndVerifySessionPatches</c> 之后挂载。
    /// 补丁快照只收 modes／global 两个 Harmony ID，层 2 重叠检测跳过本程序集的补丁方法，
    /// <c>Check-HarmonyRegistration.ps1</c> 只核对类级 <c>[HarmonyPatch]</c>，三者都不会把探针当成问题。</para>
    /// </summary>
    public static class BigCityPerfProbe
    {
        private const string Tag = nameof(BigCityPerfProbe);

        // === Constants ===

        #region Constants

        /// <summary>探针专用 Harmony ID，卸载时只按它撤下。</summary>
        internal const string HarmonyId = MapExtPDX.Mod.ModName + "_debugprobe";

        /// <summary>事件位：水管网 step 62 应用。</summary>
        internal const int EventWaterApply = 1;

        /// <summary>事件位：电网 step 126 应用。</summary>
        internal const int EventElecApply = 2;

        /// <summary>事件位：电网状态 step 127。</summary>
        internal const int EventElecStatus = 4;

        /// <summary>事件组合数（3 个事件位）。</summary>
        internal const int EventCombos = 8;

        /// <summary>读档后保留前几次 W 事件的单次耗时，用来对比首个周期与稳态。</summary>
        internal const int FirstCycleSamples = 4;

        /// <summary>每天的窗口数：窗口长 16384 帧，一天 262144 帧。</summary>
        internal const int WindowsPerDay = 16;

        /// <summary>水管网、电网的应用相位（原版私有枚举 Phase.Apply）。</summary>
        private const int kApplyPhase = 2;

        /// <summary>开关文件名，位于 {UserData}/ModsData/MapExt2 下。</summary>
        private const string kConfigFile = "PerfProbe.txt";

        #endregion

        // === Fields ===

        #region Fields

        private static Harmony s_Harmony;

        /// <summary>读档就绪后为 true；为 false 时各补丁只取时间戳、不记录。</summary>
        private static bool s_Armed;

        private static SimulationSystem s_Simulation;

        /// <summary>按原方法句柄查计时目标（通用 Postfix 经 __originalMethod 取句柄）。</summary>
        private static readonly Dictionary<IntPtr, PerfProbeSlot> s_SlotsByMethod = new Dictionary<IntPtr, PerfProbeSlot>();

        private static PerfProbeSlot s_IconSlot;
        private static PerfProbeSlot s_EndFrameSlot;

        /// <summary>尚未被下一次 IconCommandSystem.OnUpdate 消费的事件位。</summary>
        private static int s_IconPendingMask;

        /// <summary>尚未被下一次 EndFrameBarrier.OnUpdate 消费的事件位。</summary>
        private static int s_EndFramePendingMask;

        private static FieldInfo s_WaterNextPhase;
        private static FieldInfo s_ElecNextPhase;
        private static AccessTools.FieldRef<WaterPipeFlowSystem, JobHandle> s_WaterDataDependency;
        private static AccessTools.FieldRef<ElectricityFlowSystem, JobHandle> s_ElecDataDependency;

        /// <summary>已挂上的计时目标，按挂载顺序。</summary>
        internal static readonly List<PerfProbeSlot> Slots = new List<PerfProbeSlot>();

        /// <summary>挂载明细（已挂与跳过），供挂载报告与就绪报告引用。</summary>
        internal static readonly List<string> InstallNotes = new List<string>();

        internal static readonly PerfProbeEventStats IconByEvent = new PerfProbeEventStats();
        internal static readonly PerfProbeEventStats EndFrameByEvent = new PerfProbeEventStats();
        internal static readonly PerfProbeStepCounter WaterApplySteps = new PerfProbeStepCounter();
        internal static readonly PerfProbeStepCounter ElecApplySteps = new PerfProbeStepCounter();
        internal static readonly List<double> FirstWaterIconMs = new List<double>(FirstCycleSamples);
        internal static readonly List<double> FirstWaterEndFrameMs = new List<double>(FirstCycleSamples);

        /// <summary>补丁是否已挂上。</summary>
        internal static bool IsInstalled => s_Harmony != null;

        /// <summary>读档就绪且模拟未暂停：暂停期间 MainLoop／Modification 阶段的系统照常运行，不计入。</summary>
        private static bool IsRecording => s_Armed && s_Simulation != null && s_Simulation.selectedSpeed > 0f;

        #endregion

        // === Lifecycle ===

        #region Lifecycle

        /// <summary>
        /// 在 <c>Mod.OnLoad</c> 末尾调用（替换声明已执行、补丁快照已录制）。开关文件写 Enabled=0 时不挂。
        /// 单个目标挂不上只记入明细并跳过；意外异常或一个都没挂上时撤下全部探针补丁。
        /// </summary>
        /// <returns>是否已挂上；挂上了才需要注册 <see cref="BigCityPerfProbeSystem"/>。</returns>
        internal static bool Install()
        {
            if (s_Harmony != null) return true;

            PerfProbeConfig config = LoadConfig();
            if (!config.Enabled)
            {
                ModLog.Info(Tag, $"{kConfigFile} 设为 Enabled=0，计时探针未挂载");
                return false;
            }

            try
            {
                s_Harmony = new Harmony(HarmonyId);
                ResolvePhaseAccessors();

                // --- 0.0：水电、图标、帧末回放、服务覆盖、寻路设置 ---
                const string g00 = PerfProbeSlot.Group00;
                AddTarget(g00, typeof(WaterPipeFlowSystem), "OnUpdate", nameof(PrefixWaterPipe), nameof(PostfixTiming));
                AddTarget(g00, typeof(ElectricityFlowSystem), "OnUpdate", nameof(PrefixElecFlow), nameof(PostfixTiming));
                AddTarget(g00, typeof(ElectricityStatusSystem), "OnUpdate", nameof(PrefixElecStatus), nameof(PostfixTiming));
                s_IconSlot = AddTarget(g00, typeof(IconCommandSystem), "OnUpdate", nameof(PrefixTiming), nameof(PostfixIconCommand));
                s_EndFrameSlot = AddTarget(g00, typeof(EndFrameBarrier), "OnUpdate", nameof(PrefixTiming), nameof(PostfixEndFrame));
                AddTarget(g00, ResolveActiveType(typeof(ServiceCoverageSystem)), "OnUpdate", nameof(PrefixTiming), nameof(PostfixTiming));
                AddTarget(g00, typeof(PathfindSetupSystem), "OnUpdate", nameof(PrefixTiming), nameof(PostfixTiming));

                // --- 0.5b：五项经济热点 ---
                const string g05b = PerfProbeSlot.Group05b;
                AddTarget(g05b, typeof(IndustrialFindPropertySystem), "OnUpdate", nameof(PrefixTiming), nameof(PostfixTiming));
                AddTarget(g05b, typeof(LeisureDistrictUpdateSystem), "OnUpdate", nameof(PrefixTiming), nameof(PostfixTiming));
                AddTarget(g05b, ResolveActiveType(typeof(LandValueSystem)), "OnUpdate", nameof(PrefixTiming), nameof(PostfixTiming));
                AddTarget(g05b, typeof(DistrictUpkeepSystem), nameof(DistrictUpkeepSystem.GetTotalDistrictUpkeep),
                    nameof(PrefixTiming), nameof(PostfixTiming));
                AddTarget(g05b, ResolveActiveType(typeof(HouseholdFindPropertySystem)), "OnUpdate", nameof(PrefixTiming), nameof(PostfixTiming));
            }
            catch (Exception ex)
            {
                ModLog.Error(Tag, ex, "计时探针挂载异常，已撤下全部探针补丁");
                Uninstall();
                return false;
            }

            if (Slots.Count == 0)
            {
                ModLog.Warn(Tag, $"计时探针一个目标都没挂上，已撤下：{string.Join("；", InstallNotes)}");
                Uninstall();
                return false;
            }

            ModLog.Report(Tag, "BigCity 计时探针已挂载（DEBUG）", rb =>
            {
                rb.Add($"Harmony ID: {HarmonyId}；开关: {config.Source}");
                foreach (string note in InstallNotes) rb.Add(note);
            });
            return true;
        }

        /// <summary>撤下全部探针补丁（只按 <see cref="HarmonyId"/>），在 <c>Mod.OnDispose</c> 与挂载失败时调用。</summary>
        internal static void Uninstall()
        {
            Disarm();
            if (s_Harmony == null) return;

            try
            {
                s_Harmony.UnpatchAll(HarmonyId);
            }
            catch (Exception ex)
            {
                ModLog.Warn(Tag, $"撤下探针补丁失败：{ex.Message}");
            }

            s_Harmony = null;
            s_SlotsByMethod.Clear();
            Slots.Clear();
            InstallNotes.Clear();
            s_IconSlot = null;
            s_EndFrameSlot = null;
        }

        /// <summary>读档就绪：清空全部统计后开始记录。</summary>
        internal static void Arm(SimulationSystem simulation)
        {
            ResetWindow();
            ResetPeriod();
            FirstWaterIconMs.Clear();
            FirstWaterEndFrameMs.Clear();
            s_IconPendingMask = 0;
            s_EndFramePendingMask = 0;
            s_Simulation = simulation;
            s_Armed = simulation != null;
        }

        /// <summary>停止记录（新的加载开始、采样异常、卸载）。</summary>
        internal static void Disarm()
        {
            s_Armed = false;
            s_Simulation = null;
            s_IconPendingMask = 0;
            s_EndFramePendingMask = 0;
        }

        /// <summary>清空窗口级统计（窗口结束输出后调用）。</summary>
        internal static void ResetWindow()
        {
            foreach (PerfProbeSlot slot in Slots) slot.Window.Reset();
            IconByEvent.ResetWindow();
            EndFrameByEvent.ResetWindow();
            WaterApplySteps.ResetWindow();
            ElecApplySteps.ResetWindow();
        }

        /// <summary>清空汇总段统计（段末输出后调用）。</summary>
        internal static void ResetPeriod()
        {
            foreach (PerfProbeSlot slot in Slots) slot.Period.Reset();
            IconByEvent.ResetPeriod();
            EndFrameByEvent.ResetPeriod();
            WaterApplySteps.ResetPeriod();
            ElecApplySteps.ResetPeriod();
        }

        #endregion

        // === Patches ===

        #region Patches

        private static void PrefixTiming(out long __state)
        {
            __state = Stopwatch.GetTimestamp();
        }

        /// <summary>通用计时：按原方法句柄找到计时目标。</summary>
        private static void PostfixTiming(long __state, MethodBase __originalMethod)
        {
            long end = Stopwatch.GetTimestamp();
            if (!IsRecording) return;
            if (s_SlotsByMethod.TryGetValue(__originalMethod.MethodHandle.Value, out PerfProbeSlot slot))
                slot.Record(TicksToMs(end - __state));
        }

        /// <summary>水管网：step 62 且处于应用相位时记一次 Flow 链是否未完成，并置 W 事件位。时间戳最后取，不计入本系统耗时。</summary>
        private static void PrefixWaterPipe(WaterPipeFlowSystem __instance, out long __state)
        {
            if (s_Armed && s_Simulation != null && s_Simulation.frameIndex % 128 == 62
                && IsApplyPhase(s_WaterNextPhase, __instance))
            {
                if (s_WaterDataDependency != null)
                    WaterApplySteps.Record(!s_WaterDataDependency(__instance).IsCompleted);
                s_IconPendingMask |= EventWaterApply;
                s_EndFramePendingMask |= EventWaterApply;
            }

            __state = Stopwatch.GetTimestamp();
        }

        /// <summary>电网：step 126 且处于应用相位时记一次 Flow 链是否未完成，并置 E 事件位。</summary>
        private static void PrefixElecFlow(ElectricityFlowSystem __instance, out long __state)
        {
            if (s_Armed && s_Simulation != null && s_Simulation.frameIndex % 128 == 126
                && IsApplyPhase(s_ElecNextPhase, __instance))
            {
                if (s_ElecDataDependency != null)
                    ElecApplySteps.Record(!s_ElecDataDependency(__instance).IsCompleted);
                s_IconPendingMask |= EventElecApply;
                s_EndFramePendingMask |= EventElecApply;
            }

            __state = Stopwatch.GetTimestamp();
        }

        /// <summary>电网状态：间隔 128、偏移 127，被调用即是 step 127，置 S 事件位。</summary>
        private static void PrefixElecStatus(out long __state)
        {
            if (s_Armed)
            {
                s_IconPendingMask |= EventElecStatus;
                s_EndFramePendingMask |= EventElecStatus;
            }

            __state = Stopwatch.GetTimestamp();
        }

        /// <summary>图标指令：总耗时之外，按累积的事件位组合归因后清零。</summary>
        private static void PostfixIconCommand(long __state)
        {
            long end = Stopwatch.GetTimestamp();
            int mask = s_IconPendingMask;
            s_IconPendingMask = 0;
            if (!IsRecording || s_IconSlot == null) return;

            double ms = TicksToMs(end - __state);
            s_IconSlot.Record(ms);
            IconByEvent.Record(mask, ms);
            if ((mask & EventWaterApply) != 0 && FirstWaterIconMs.Count < FirstCycleSamples) FirstWaterIconMs.Add(ms);
        }

        /// <summary>帧末回放：同 <see cref="PostfixIconCommand"/>，用自己的事件位。</summary>
        private static void PostfixEndFrame(long __state)
        {
            long end = Stopwatch.GetTimestamp();
            int mask = s_EndFramePendingMask;
            s_EndFramePendingMask = 0;
            if (!IsRecording || s_EndFrameSlot == null) return;

            double ms = TicksToMs(end - __state);
            s_EndFrameSlot.Record(ms);
            EndFrameByEvent.Record(mask, ms);
            if ((mask & EventWaterApply) != 0 && FirstWaterEndFrameMs.Count < FirstCycleSamples) FirstWaterEndFrameMs.Add(ms);
        }

        #endregion

        // === Helpers ===

        #region Helpers

        /// <summary>
        /// 原版系统在本会话实际由谁运行：替换声明执行成功且带替换系统时返回替换类型，否则返回原版类型。
        /// </summary>
        internal static Type ResolveActiveType(Type vanilla)
        {
            ReplacementRegistrar registrar = SystemReplacer.Registrar;
            if (registrar == null) return vanilla;

            foreach (ReplacementRegistrar.Declaration declaration in registrar.Declarations)
            {
                if (declaration.ModType == null || !declaration.AppliedSuccessfully) continue;
                foreach (Type type in declaration.Vanilla)
                    if (type == vanilla) return declaration.ModType;
            }

            return vanilla;
        }

        /// <summary>
        /// 读开关文件 {UserData}/ModsData/MapExt2/PerfProbe.txt（key=value，# 开头为注释，没有文件就用默认值）：
        /// Enabled（0 关闭）、WarmupDays（预热天数，默认 1，可为 0）、SampleDays（采样天数，默认 1）、
        /// AutoPause（采样段结束时自动暂停，默认 1）。天数按 1/16 天取整。启动时读一次决定是否挂补丁，每次读档再读一次。
        /// </summary>
        internal static PerfProbeConfig LoadConfig()
        {
            var config = new PerfProbeConfig();
            string path = Path.Combine(EnvPath.kUserDataPath, "ModsData", "MapExt2", kConfigFile);
            try
            {
                if (!File.Exists(path)) return config;

                config.Source = path;
                foreach (string raw in File.ReadAllLines(path))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;

                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;

                    string key = line.Substring(0, eq).Trim();
                    string value = line.Substring(eq + 1).Trim();
                    if (key.Equals("Enabled", StringComparison.OrdinalIgnoreCase))
                        config.Enabled = ParseBool(value, config.Enabled);
                    else if (key.Equals("WarmupDays", StringComparison.OrdinalIgnoreCase) && TryParseWindows(value, out int warmup))
                        config.WarmupWindows = warmup;
                    else if (key.Equals("SampleDays", StringComparison.OrdinalIgnoreCase) && TryParseWindows(value, out int sample) && sample > 0)
                        config.SampleWindows = sample;
                    else if (key.Equals("AutoPause", StringComparison.OrdinalIgnoreCase))
                        config.AutoPause = ParseBool(value, config.AutoPause);
                }
            }
            catch (Exception ex)
            {
                ModLog.Warn(Tag, $"读取 {kConfigFile} 失败，按默认值：{ex.Message}");
            }

            return config;
        }

        /// <summary>挂一个计时目标；找不到方法或挂载失败时记入明细并返回 null。</summary>
        private static PerfProbeSlot AddTarget(string group, Type type, string methodName, string prefix, string postfix)
        {
            string label = $"{type.Name}.{methodName}";
            MethodInfo target = null;
            try
            {
                target = AccessTools.DeclaredMethod(type, methodName);
                if (target == null)
                {
                    InstallNotes.Add($"跳过 [{group}] {label}：{type.FullName} 没有声明该方法");
                    return null;
                }

                string others = DescribeOtherPatches(target);
                var slot = new PerfProbeSlot(label, group, type.FullName);
                s_SlotsByMethod[target.MethodHandle.Value] = slot;
                s_Harmony.Patch(target,
                    prefix: new HarmonyMethod(AccessTools.Method(typeof(BigCityPerfProbe), prefix)),
                    postfix: new HarmonyMethod(AccessTools.Method(typeof(BigCityPerfProbe), postfix)));
                Slots.Add(slot);
                InstallNotes.Add($"[{group}] {label} → {type.FullName}{others}");
                return slot;
            }
            catch (Exception ex)
            {
                if (target != null) s_SlotsByMethod.Remove(target.MethodHandle.Value);
                InstallNotes.Add($"跳过 [{group}] {label}：{ex.GetType().Name}: {ex.Message}");
                return null;
            }
        }

        /// <summary>取水管网与电网的私有相位字段和 m_DataDependency；取不到时只停用 step 未完成率，不影响计时。</summary>
        private static void ResolvePhaseAccessors()
        {
            s_WaterNextPhase = AccessTools.Field(typeof(WaterPipeFlowSystem), "m_NextPhase");
            s_ElecNextPhase = AccessTools.Field(typeof(ElectricityFlowSystem), "m_NextPhase");
            if (s_WaterNextPhase == null || s_ElecNextPhase == null)
                InstallNotes.Add("m_NextPhase 字段缺失：W／E 事件与 step 未完成率不可用");

            try
            {
                s_WaterDataDependency = AccessTools.FieldRefAccess<WaterPipeFlowSystem, JobHandle>("m_DataDependency");
                s_ElecDataDependency = AccessTools.FieldRefAccess<ElectricityFlowSystem, JobHandle>("m_DataDependency");
            }
            catch (Exception ex)
            {
                s_WaterDataDependency = null;
                s_ElecDataDependency = null;
                InstallNotes.Add($"m_DataDependency 不可读，step 未完成率不可用：{ex.Message}");
            }
        }

        /// <summary>目标方法上已有的其他补丁（按 owner 与种类计数），挂探针前调用；没有时返回空串。</summary>
        private static string DescribeOtherPatches(MethodBase target)
        {
            HarmonyLib.Patches info = Harmony.GetPatchInfo(target);
            if (info == null) return string.Empty;

            var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
            CountPatches(info.Prefixes, "前缀", counts);
            CountPatches(info.Postfixes, "后缀", counts);
            CountPatches(info.Transpilers, "转译", counts);
            CountPatches(info.Finalizers, "终结", counts);
            if (counts.Count == 0) return string.Empty;

            var parts = new List<string>(counts.Count);
            foreach (KeyValuePair<string, int> pair in counts) parts.Add(Invariant($"{pair.Key}×{pair.Value}"));
            return "（已有补丁：" + string.Join("、", parts) + "）";
        }

        private static void CountPatches(IEnumerable<Patch> patches, string kind, SortedDictionary<string, int> counts)
        {
            foreach (Patch patch in patches)
            {
                if (patch.owner == HarmonyId) continue;
                string key = $"{patch.owner} {kind}";
                counts[key] = counts.TryGetValue(key, out int n) ? n + 1 : 1;
            }
        }

        /// <summary>只在 step 62／126 读一次私有相位（装箱可接受）。</summary>
        private static bool IsApplyPhase(FieldInfo phaseField, object instance) =>
            phaseField != null && Convert.ToInt32(phaseField.GetValue(instance), CultureInfo.InvariantCulture) == kApplyPhase;

        private static double TicksToMs(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

        private static bool ParseBool(string value, bool fallback)
        {
            if (value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase)) return true;
            if (value == "0" || value.Equals("false", StringComparison.OrdinalIgnoreCase)) return false;
            return fallback;
        }

        /// <summary>天数换算成窗口数（1/16 天取整），只接受 0–30 天。</summary>
        private static bool TryParseWindows(string value, out int windows)
        {
            windows = 0;
            if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double days)
                || days < 0 || days > 30) return false;

            windows = (int)Math.Round(days * WindowsPerDay, MidpointRounding.AwayFromZero);
            return true;
        }

        #endregion
    }

    /// <summary>探针开关，取值见 <see cref="BigCityPerfProbe.LoadConfig"/>。</summary>
    internal sealed class PerfProbeConfig
    {
        public bool Enabled = true;

        /// <summary>预热段窗口数，可为 0。</summary>
        public int WarmupWindows = BigCityPerfProbe.WindowsPerDay;

        /// <summary>采样段（及之后每个追加段）的窗口数，至少 1。</summary>
        public int SampleWindows = BigCityPerfProbe.WindowsPerDay;

        public bool AutoPause = true;

        /// <summary>配置来源：文件路径，或"默认值"。</summary>
        public string Source = "默认值";
    }

    /// <summary>
    /// 计时统计：对数直方图（每十倍 40 档，相邻档约差 5.9%，覆盖 1 µs–10 s），峰值与总和精确。
    /// 分位数取所在档的上沿、不超过峰值，输出时标作"p95≈"。
    /// </summary>
    internal sealed class PerfProbeDurationStats
    {
        private const int kBucketsPerDecade = 40;

        /// <summary>首档为 1 µs 以下，末档为 10 s 及以上，中间 7 个十倍各 40 档。</summary>
        private const int kBucketCount = kBucketsPerDecade * 7 + 2;

        private readonly int[] m_Buckets = new int[kBucketCount];

        public int Count { get; private set; }
        public double SumMs { get; private set; }
        public double MaxMs { get; private set; }
        public double MeanMs => Count > 0 ? SumMs / Count : 0;

        public void Record(double ms)
        {
            Count++;
            SumMs += ms;
            if (ms > MaxMs) MaxMs = ms;
            m_Buckets[BucketOf(ms)]++;
        }

        public double PercentileMs(double q)
        {
            if (Count == 0) return 0;

            long target = (long)Math.Ceiling(q * Count);
            long cumulative = 0;
            for (int b = 0; b < kBucketCount; b++)
            {
                cumulative += m_Buckets[b];
                if (cumulative >= target) return Math.Min(UpperEdgeMs(b), MaxMs);
            }

            return MaxMs;
        }

        public void Reset()
        {
            Array.Clear(m_Buckets, 0, m_Buckets.Length);
            Count = 0;
            SumMs = 0;
            MaxMs = 0;
        }

        /// <summary>第 b 档（b ≥ 1）覆盖 [10^((b−1)/40), 10^(b/40)) µs。</summary>
        private static int BucketOf(double ms)
        {
            double us = ms * 1000.0;
            if (us < 1.0) return 0;

            int b = 1 + (int)(kBucketsPerDecade * Math.Log10(us));
            return b < kBucketCount ? b : kBucketCount - 1;
        }

        private static double UpperEdgeMs(int bucket) =>
            bucket == 0 ? 0.001 : Math.Pow(10.0, (double)bucket / kBucketsPerDecade) / 1000.0;
    }

    /// <summary>一个计时目标：标签、计划条目，以及当前窗口与当前汇总段两份统计。</summary>
    internal sealed class PerfProbeSlot
    {
        internal const string Group00 = "0.0";
        internal const string Group05b = "0.5b";

        public readonly string Label;
        public readonly string Group;
        public readonly string TypeName;
        public readonly PerfProbeDurationStats Window = new PerfProbeDurationStats();
        public readonly PerfProbeDurationStats Period = new PerfProbeDurationStats();

        public PerfProbeSlot(string label, string group, string typeName)
        {
            Label = label;
            Group = group;
            TypeName = typeName;
        }

        public void Record(double ms)
        {
            Window.Record(ms);
            Period.Record(ms);
        }
    }

    /// <summary>按事件组合分组的计时，下标即事件位掩码（0 为无事件）。</summary>
    internal sealed class PerfProbeEventStats
    {
        public readonly PerfProbeDurationStats[] Window = Create();
        public readonly PerfProbeDurationStats[] Period = Create();

        public void Record(int mask, double ms)
        {
            Window[mask].Record(ms);
            Period[mask].Record(ms);
        }

        public void ResetWindow()
        {
            foreach (PerfProbeDurationStats stats in Window) stats.Reset();
        }

        public void ResetPeriod()
        {
            foreach (PerfProbeDurationStats stats in Period) stats.Reset();
        }

        private static PerfProbeDurationStats[] Create()
        {
            var array = new PerfProbeDurationStats[BigCityPerfProbe.EventCombos];
            for (int i = 0; i < array.Length; i++) array[i] = new PerfProbeDurationStats();
            return array;
        }
    }

    /// <summary>step 62／126 应用时 Flow 链仍未完成的次数（窗口与汇总段各一份）。</summary>
    internal sealed class PerfProbeStepCounter
    {
        public int WindowSteps;
        public int WindowPending;
        public int PeriodSteps;
        public int PeriodPending;

        public void Record(bool pending)
        {
            WindowSteps++;
            PeriodSteps++;
            if (!pending) return;

            WindowPending++;
            PeriodPending++;
        }

        public void ResetWindow()
        {
            WindowSteps = 0;
            WindowPending = 0;
        }

        public void ResetPeriod()
        {
            PeriodSteps = 0;
            PeriodPending = 0;
        }
    }
}
#endif
