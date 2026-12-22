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
using System.Text;
using Colossal.Mathematics;
using Colossal.PSI.Environment;
using Colossal.Serialization.Entities;
using Colossal.UI.Binding;
using Game;
using Game.City;
using Game.Economy;
using Game.Pathfind;
using Game.Simulation;
using HarmonyLib;
using MapExtPDX.MapExt.Core;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using static System.FormattableString;

namespace MapExtPDX.MapExt.Tools
{
    /// <summary>
    /// BigCity 0.0／0.5b 与经济计划 3.1 的实测采样系统（只在 Debug 编译，注册在 MainLoop）。
    ///
    /// <para><b>分段</b>：以读档完成时的模拟帧为基准，每 16384 帧（1/16 天，约 1.5 游戏小时）一个窗口；
    /// 窗口按 PerfProbe.txt 的 WarmupDays／SampleDays 归入预热段、采样段与之后的追加段，
    /// 采样段结束时自动暂停一次（AutoPause=0 可关）。窗口与商业采样按模拟帧推进；运行时间与寻路状态
    /// 在未暂停的每个画面帧都计，寻路状态按时间计权，模拟被寻路卡住的时间因此也算在内。暂停期间不计。</para>
    ///
    /// <para><b>每个窗口输出</b>：<see cref="BigCityPerfProbe"/> 各目标的耗时与事件归因、step 62／126 未完成率、
    /// 寻路待处理数与帧余量、购物计数差值、商业税收与商业需求；第 1 个窗口另附读档后前几次 W 事件耗时与地价统计。
    /// 每段结束另出汇总：同样各项的段内合计，加寻路逐时曲线、居民寻路失败来源、失败资源前几名与地价统计。</para>
    ///
    /// <para><b>购物计数</b>：读本会话生效的购物系统（E3 或原版 <c>ResourceBuyerSystem</c>）的 DebugWatch 计数。
    /// 计数从系统创建起累加，按差值输出；读前等写入依赖完成，最多等 120 次更新后强制完成。</para>
    ///
    /// <para><b>地价统计</b>：已购地块内全部格子的平均（与信息视图同口径：格心落在已购地块边界内，含边界），
    /// 和有建筑格子的平均（按建筑中心落格）。两者之比用来判断扩展地图平均地价偏低是否来自空地稀释。</para>
    ///
    /// <para><b>输出</b>：MapExtPDX.log，并按每次读档另存到 {UserData}/ModsData/MapExt2/PerfProbe。</para>
    /// </summary>
    public partial class BigCityPerfProbeSystem : GameSystemBase
    {
        private const string Tag = nameof(BigCityPerfProbeSystem);

        // === Constants ===

        #region Constants

        /// <summary>窗口长度（模拟帧）：1/16 天，约 1.5 游戏小时。</summary>
        private const uint kWindowFrames = 16384;

        /// <summary>商业税收与需求的采样间隔（模拟帧）。</summary>
        private const uint kEconomySampleFrames = 512;

        /// <summary>等购物计数写入依赖完成的最多更新次数，超过则强制完成。</summary>
        private const int kMaxCounterWaitUpdates = 120;

        /// <summary>原版地图边长（米）。本程序集读 kMapSize 仍是原版值，按 CurrentCoreValue 换算。</summary>
        private const int kVanillaMapSize = 14336;

        /// <summary>帧余量低于该值时原版开始放慢模拟（开发者菜单 Simulation frame margin 的 Slowing down）。</summary>
        private const long kSlowdownMargin = 48;

        /// <summary>另存目录名，位于 {UserData}/ModsData/MapExt2 下。</summary>
        private const string kReportFolder = "PerfProbe";

        /// <summary>汇总段列出的失败资源条数。</summary>
        private const int kTopFailedResources = 5;

        /// <summary>居民寻路失败来源名称，顺序与原版 1.7.0f ResourceBuyerSystem.FailedShoppingOrigin 相同。</summary>
        private static readonly string[] kOriginNames =
            { "NoHome", "NoCurrentBuilding", "AtHome", "AtWorkplace", "AtOutsideConnection", "AtOther" };

        #endregion

        // === Fields ===

        #region Fields

        private SimulationSystem m_SimulationSystem;
        private TimeSystem m_TimeSystem;
        private CitySystem m_CitySystem;
        private PathfindResultSystem m_PathfindResultSystem;
        private CityServiceBudgetSystem m_CityServiceBudgetSystem;
        private CommercialDemandSystem m_CommercialDemandSystem;

        /// <summary>本会话生效的家庭行为系统（C2 或原版），用来读需求倍率。</summary>
        private ComponentSystemBase m_HouseholdBehaviorSystem;

        /// <summary>本会话生效的地价系统（各模式的 LandValueSystemMod）。</summary>
        private ComponentSystemBase m_LandValueSystem;

        private CounterReader m_Counters;
        private PerfProbeConfig m_Config;

        private bool m_Armed;
        private bool m_PauseIssued;
        private uint m_BaseFrame;
        private uint m_LastFrame;
        private uint m_LastEconomySlot;
        private long m_LastUpdateTicks;

        /// <summary>上次更新时的寻路状态，按到本次更新为止的时间计权。</summary>
        private PathfindSample m_LastSample;

        private int m_CompletedWindows;
        private int m_PeriodFirstWindow;
        private string m_FilePath;

        private readonly RunStats m_WindowRun = new RunStats();
        private readonly RunStats m_PeriodRun = new RunStats();
        private readonly PathfindStats m_WindowPathfind = new PathfindStats();
        private readonly PathfindStats m_PeriodPathfind = new PathfindStats();
        private readonly PathfindStats[] m_PeriodHourly = CreateHourly();
        private readonly EconomyStats m_WindowEconomy = new EconomyStats();
        private readonly EconomyStats m_PeriodEconomy = new EconomyStats();

        /// <summary>已收齐其他内容、等购物计数可读后再输出的报告。</summary>
        private readonly List<PendingReport> m_Pending = new List<PendingReport>();

        private int m_PendingWaitUpdates;

        // --- 反射：C2 倍率、地价图、信息视图平均地价 ---
        private static readonly FieldInfo s_C2LastMultiplier =
            AccessTools.Field(typeof(EcoShared.HouseholdBehaviorSystemMod), "m_LastAppliedMultiplier");

        private static readonly FieldInfo s_C2HasLogged =
            AccessTools.Field(typeof(EcoShared.HouseholdBehaviorSystemMod), "m_HasLoggedMultiplier");

        private static readonly FieldInfo s_C2ModeOverride =
            AccessTools.Field(typeof(EcoShared.HouseholdBehaviorSystemMod), "m_ModeOverrideEnabled");

        private static readonly FieldInfo s_LandValueMap =
            AccessTools.Field(typeof(CellMapSystem<LandValueCell>), "m_Map");

        private static readonly FieldInfo s_LandValueWriteDeps =
            AccessTools.Field(typeof(CellMapSystem<LandValueCell>), "m_WriteDependencies");

        private static readonly FieldInfo s_InfoviewAverage =
            AccessTools.Field(typeof(Game.UI.InGame.LandValueInfoviewUISystem), "m_AverageLandValue");

        #endregion

        // === Lifecycle ===

        #region Lifecycle

        protected override void OnCreate()
        {
            base.OnCreate();
            ModLog.Ok(Tag, "已注册到 MainLoop（DEBUG），读档完成后开始采样");
        }

        protected override void OnDestroy()
        {
            StopSampling(null);
            base.OnDestroy();
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            StopSampling("新的加载开始");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            try
            {
                StopSampling(null);
                if (mode == GameMode.Game && BigCityPerfProbe.IsInstalled) StartSampling(purpose);
            }
            catch (Exception ex)
            {
                StopSampling(null);
                ModLog.Error(Tag, ex, "探针就绪失败，本次读档不采样");
            }
        }

        protected override void OnUpdate()
        {
            if (!m_Armed) return;

            try
            {
                long now = Stopwatch.GetTimestamp();
                long elapsed = now - m_LastUpdateTicks;
                m_LastUpdateTicks = now;

                uint frame = m_SimulationSystem.frameIndex;
                uint advanced = unchecked(frame - m_LastFrame);
                m_LastFrame = frame;

                // 不能只在模拟帧前进时计：寻路卡住时画面照常刷新、模拟帧不动，会漏掉这段时间并高估实际倍速
                if (m_LastSample.Running || advanced != 0)
                {
                    m_WindowRun.Advance(advanced, elapsed);
                    m_PeriodRun.Advance(advanced, elapsed);
                    AddPathfind(m_LastSample, elapsed);
                }

                m_LastSample = TakePathfindSample(frame);

                if (advanced != 0)
                {
                    uint relative = unchecked(frame - m_BaseFrame);
                    uint economySlot = relative / kEconomySampleFrames;
                    if (economySlot != m_LastEconomySlot)
                    {
                        m_LastEconomySlot = economySlot;
                        SampleEconomy();
                    }

                    int windows = (int)(relative / kWindowFrames);
                    if (windows > m_CompletedWindows) CloseWindows(frame, relative, windows);
                }

                // 暂停时也要处理：采样段末自动暂停后，计数写入依赖在后续几帧内完成
                if (m_Pending.Count > 0) TryEmitPending();
            }
            catch (Exception ex)
            {
                StopSampling(null);
                ModLog.Error(Tag, ex, "探针采样异常，本次读档停止采样");
            }
        }

        #endregion

        // === Sampling ===

        #region Sampling

        /// <summary>读档完成：解析系统、记基准帧与计数基线、建另存文件，然后开始记录。</summary>
        private void StartSampling(Purpose purpose)
        {
            m_Config = BigCityPerfProbe.LoadConfig();
            if (!m_Config.Enabled)
            {
                ModLog.Info(Tag, "PerfProbe.txt 设为 Enabled=0，本次读档不采样");
                return;
            }

            m_SimulationSystem = World.GetExistingSystemManaged<SimulationSystem>();
            m_TimeSystem = World.GetExistingSystemManaged<TimeSystem>();
            m_CitySystem = World.GetExistingSystemManaged<CitySystem>();
            m_PathfindResultSystem = World.GetExistingSystemManaged<PathfindResultSystem>();
            m_CityServiceBudgetSystem = World.GetExistingSystemManaged<CityServiceBudgetSystem>();
            m_CommercialDemandSystem = World.GetExistingSystemManaged<CommercialDemandSystem>();
            if (m_SimulationSystem == null || m_TimeSystem == null || m_CitySystem == null || m_PathfindResultSystem == null)
                throw new InvalidOperationException("缺少 SimulationSystem／TimeSystem／CitySystem／PathfindResultSystem");

            m_HouseholdBehaviorSystem = World.GetExistingSystemManaged(BigCityPerfProbe.ResolveActiveType(typeof(HouseholdBehaviorSystem)));
            m_LandValueSystem = World.GetExistingSystemManaged(BigCityPerfProbe.ResolveActiveType(typeof(LandValueSystem)));
            ComponentSystemBase buyer = World.GetExistingSystemManaged(BigCityPerfProbe.ResolveActiveType(typeof(ResourceBuyerSystem)));
            m_Counters = CounterReader.TryCreate(buyer);
            m_Counters?.TakeBaseline();

            m_BaseFrame = m_SimulationSystem.frameIndex;
            m_LastFrame = m_BaseFrame;
            m_LastUpdateTicks = Stopwatch.GetTimestamp();
            m_LastSample = TakePathfindSample(m_BaseFrame);
            m_LastEconomySlot = 0;
            m_CompletedWindows = 0;
            m_PeriodFirstWindow = 1;
            m_PauseIssued = false;
            m_Pending.Clear();
            m_PendingWaitUpdates = 0;

            string time = GameTime();
            int population = ReadPopulation();
            m_WindowRun.Begin(m_BaseFrame, time, population);
            m_PeriodRun.Begin(m_BaseFrame, time, population);
            m_WindowPathfind.Reset();
            m_PeriodPathfind.Reset();
            foreach (PathfindStats hour in m_PeriodHourly) hour.Reset();
            m_WindowEconomy.Reset();
            m_PeriodEconomy.Reset();

            m_FilePath = CreateReportFile();
            BigCityPerfProbe.Arm(m_SimulationSystem);
            m_Armed = true;

            const int perDay = BigCityPerfProbe.WindowsPerDay;
            var lines = new List<string>
            {
                Invariant($"模式: {PatchManager.CurrentMode}（CV={PatchManager.CurrentCoreValue}）｜读档用途: {purpose}｜基准帧 {m_BaseFrame}｜游戏时间 {time}｜人口 {FormatPopulation(population)}"),
                Invariant($"分段: 预热 {(double)m_Config.WarmupWindows / perDay:0.###} 天（{m_Config.WarmupWindows} 窗）＋采样 {(double)m_Config.SampleWindows / perDay:0.###} 天（{m_Config.SampleWindows} 窗），之后每 {m_Config.SampleWindows} 窗一个追加段｜") +
                (m_Config.AutoPause ? "采样段结束自动暂停" : "不自动暂停") + $"｜开关: {m_Config.Source}",
                "事件代号: W=水管网 step 62 应用，E=电网 step 126 应用，S=电网状态 step 127；耗时格式 n/均值/p95≈/峰值，单位 ms",
                $"购物计数来源: {m_Counters?.Label ?? "不可用（未找到计数字段）"}",
                $"家庭行为系统: {m_HouseholdBehaviorSystem?.GetType().FullName ?? "未找到"}；需求倍率 {DescribeMultiplier()}",
                $"地价系统: {m_LandValueSystem?.GetType().FullName ?? "未找到"}",
                $"另存: {m_FilePath ?? "创建失败，只写日志"}",
            };
            foreach (PerfProbeSlot slot in BigCityPerfProbe.Slots)
                lines.Add($"计时目标 [{slot.Group}] {slot.Label} → {slot.TypeName}");
            Emit("BigCity 探针就绪", lines);
        }

        /// <summary>停止采样；<paramref name="reason"/> 非空且此前在采样时记一行说明。</summary>
        private void StopSampling(string reason)
        {
            bool wasArmed = m_Armed;
            m_Armed = false;
            BigCityPerfProbe.Disarm();
            m_Pending.Clear();
            m_PendingWaitUpdates = 0;
            m_Counters = null;
            if (wasArmed && reason != null)
                ModLog.Info(Tag, $"探针已停止（{reason}），未结束的窗口不输出");
        }

        /// <summary>
        /// 寻路待处理数与帧余量，口径同开发者菜单（Pending queries、Simulation frame margin）。
        /// 本系统在 MainLoop，早于同一画面帧 LateUpdate 的 SimulationSystem，读到的就是它决定步数时用的状态。
        /// </summary>
        private PathfindSample TakePathfindSample(uint frame)
        {
            uint pendingFrame = m_PathfindResultSystem.pendingSimulationFrame;
            bool infinite = pendingFrame == uint.MaxValue;
            return new PathfindSample
            {
                Running = m_SimulationSystem.selectedSpeed > 0f,
                Pending = m_PathfindResultSystem.pendingRequestCount,
                Infinite = infinite,
                Margin = infinite ? long.MaxValue : (long)pendingFrame - frame - 1,
                Hour = math.clamp((int)(24f * m_TimeSystem.normalizedTime), 0, 23),
            };
        }

        private void AddPathfind(in PathfindSample sample, long ticks)
        {
            m_WindowPathfind.Add(sample, ticks);
            m_PeriodPathfind.Add(sample, ticks);
            m_PeriodHourly[sample.Hour].Add(sample, ticks);
        }

        /// <summary>商业税收（CityServiceBudgetSystem 的日估算值）与商业需求。</summary>
        private void SampleEconomy()
        {
            if (m_CityServiceBudgetSystem == null || m_CommercialDemandSystem == null) return;

            int tax = m_CityServiceBudgetSystem.GetIncome(IncomeSource.TaxCommercial);
            int company = m_CommercialDemandSystem.companyDemand;
            int building = m_CommercialDemandSystem.buildingDemand;
            m_WindowEconomy.Add(tax, company, building);
            m_PeriodEconomy.Add(tax, company, building);
        }

        /// <summary>
        /// 窗口结束：先把除购物计数外的内容写好、清空窗口统计，再看是否到段末；
        /// 报告进待输出队列，购物计数可读时一起输出。一次跨过多个窗口时合并成一份（正常运行不会发生）。
        /// </summary>
        private void CloseWindows(uint frame, uint relative, int windows)
        {
            int firstWindow = m_CompletedWindows + 1;
            m_CompletedWindows = windows;
            string time = GameTime();
            int population = ReadPopulation();

            // --- 窗口报告 ---
            string windowTitle = windows == firstWindow
                ? Invariant($"探针窗口 {windows}（{PeriodLabel(windows)}）")
                : Invariant($"探针窗口 {firstWindow}–{windows}（{PeriodLabel(windows)}）");
            var window = new PendingReport(windowTitle, CounterScope.Window);
            window.Lines.Add(RunLine(m_WindowRun, frame, relative, time, population));
            AppendTiming(window.Lines, period: false);
            window.Lines.Add(PathfindLine(m_WindowPathfind));
            window.Lines.Add(EconomyLine(m_WindowEconomy));

            // --- 段末判断：只取跨过的最后一个段末 ---
            string periodLabel = null;
            bool sampleEnd = false;
            for (int k = firstWindow; k <= windows; k++)
            {
                if (!TryGetPeriodEnd(k, out string label, out bool isSample)) continue;
                periodLabel = label;
                sampleEnd |= isSample;
            }

            if (firstWindow == 1)
            {
                window.Lines.Add(FirstCycleLine());
                if (periodLabel == null) AppendLandValue(window.Lines);
            }

            m_Pending.Add(window);
            BigCityPerfProbe.ResetWindow();
            m_WindowRun.Begin(frame, time, population);
            m_WindowPathfind.Reset();
            m_WindowEconomy.Reset();

            if (periodLabel == null) return;

            // --- 段末汇总 ---
            var summary = new PendingReport(
                Invariant($"探针{periodLabel}汇总（窗口 {m_PeriodFirstWindow}–{windows}）"), CounterScope.Period);
            summary.Lines.Add(RunLine(m_PeriodRun, frame, relative, time, population));
            AppendTiming(summary.Lines, period: true);
            summary.Lines.Add(PathfindLine(m_PeriodPathfind));
            AppendHourly(summary.Lines);
            summary.Lines.Add(EconomyLine(m_PeriodEconomy));
            AppendLandValue(summary.Lines);

            if (sampleEnd && m_Config.AutoPause && !m_PauseIssued)
            {
                m_PauseIssued = true;
                m_SimulationSystem.selectedSpeed = 0f;
                summary.Lines.Add("采样段已结束，已自动暂停（PerfProbe.txt 写 AutoPause=0 可关）");
            }

            m_Pending.Add(summary);
            BigCityPerfProbe.ResetPeriod();
            m_PeriodRun.Begin(frame, time, population);
            m_PeriodPathfind.Reset();
            foreach (PathfindStats hour in m_PeriodHourly) hour.Reset();
            m_PeriodEconomy.Reset();
            m_PeriodFirstWindow = windows + 1;
        }

        /// <summary>计数写入依赖完成（或等满上限强制完成）后，补上购物计数并输出全部待输出报告。</summary>
        private void TryEmitPending()
        {
            int[] outcomes = null;
            int[] origins = null;
            int[] resources = null;
            if (m_Counters != null)
            {
                bool force = ++m_PendingWaitUpdates > kMaxCounterWaitUpdates;
                if (!force && !m_Counters.IsReady()) return;
                m_Counters.Read(out outcomes, out origins, out resources);
            }

            bool hasPeriod = false;
            foreach (PendingReport report in m_Pending)
            {
                if (outcomes != null) AppendCounters(report, outcomes, origins, resources);
                else report.Lines.Add("购物计数: 不可用（未找到计数字段）");
                hasPeriod |= report.Scope == CounterScope.Period;
                Emit(report.Title, report.Lines);
            }

            if (outcomes != null)
            {
                m_Counters.SetWindowBase(outcomes, origins, resources);
                if (hasPeriod) m_Counters.SetPeriodBase(outcomes, origins, resources);
            }

            m_Pending.Clear();
            m_PendingWaitUpdates = 0;
        }

        #endregion

        // === Report Lines ===

        #region Report Lines

        private string RunLine(RunStats run, uint frame, uint relative, string time, int population)
        {
            return Invariant($"帧 {run.StartFrame}–{frame}（读档后 +{relative}）｜游戏时间 {run.StartTime}–{time}｜运行 {run.RunSeconds:F0} s，实际 {run.ActualSpeed:F2}×（当前所选 {m_SimulationSystem.selectedSpeed:0.##}×）｜人口 {FormatPopulation(run.StartPopulation)}→{FormatPopulation(population)}｜需求倍率 {DescribeMultiplier()}");
        }

        private static void AppendTiming(List<string> lines, bool period)
        {
            foreach (string group in new[] { PerfProbeSlot.Group00, PerfProbeSlot.Group05b })
            {
                lines.Add($"[{group}] 主线程耗时:");
                foreach (PerfProbeSlot slot in BigCityPerfProbe.Slots)
                    if (slot.Group == group)
                        lines.Add($"  {slot.Label}: {FormatStats(period ? slot.Period : slot.Window)}");

                if (group != PerfProbeSlot.Group00) continue;

                AppendEvents(lines, "IconCommandSystem.OnUpdate", BigCityPerfProbe.IconByEvent, period);
                AppendEvents(lines, "EndFrameBarrier.OnUpdate", BigCityPerfProbe.EndFrameByEvent, period);
                lines.Add(StepLine(period));
            }
        }

        private static void AppendEvents(List<string> lines, string label, PerfProbeEventStats stats, bool period)
        {
            lines.Add($"  {label} 按事件归因:");
            for (int mask = 0; mask < BigCityPerfProbe.EventCombos; mask++)
            {
                PerfProbeDurationStats s = period ? stats.Period[mask] : stats.Window[mask];
                if (s.Count > 0) lines.Add($"    {ComboLabel(mask)}: {FormatStats(s)}");
            }
        }

        private static string StepLine(bool period)
        {
            PerfProbeStepCounter water = BigCityPerfProbe.WaterApplySteps;
            PerfProbeStepCounter elec = BigCityPerfProbe.ElecApplySteps;
            int ws = period ? water.PeriodSteps : water.WindowSteps;
            int wp = period ? water.PeriodPending : water.WindowPending;
            int es = period ? elec.PeriodSteps : elec.WindowSteps;
            int ep = period ? elec.PeriodPending : elec.WindowPending;
            return Invariant($"  应用时 Flow 链未完成: step 62 {wp}/{ws}（{Percent(wp, ws)}）｜step 126 {ep}/{es}（{Percent(ep, es)}）");
        }

        private static string PathfindLine(PathfindStats s)
        {
            if (s.Ticks == 0) return "寻路: 无样本";
            return Invariant($"寻路（按时间计权）: 待处理均值 {s.PendingMean:F0}，峰值 {s.PendingMax}｜帧余量 <48 占 {Percent(s.LowTicks, s.Ticks)}（其中阻塞 {Percent(s.BlockingTicks, s.Ticks)}）｜无限 {Percent(s.InfiniteTicks, s.Ticks)}｜画面帧 {s.Samples}");
        }

        /// <summary>按游戏小时分组的寻路曲线，每行 8 小时，每项为 均值/峰值/余量&lt;48 占比。</summary>
        private void AppendHourly(List<string> lines)
        {
            for (int start = 0; start < 24; start += 8)
            {
                var sb = new StringBuilder(Invariant($"寻路逐时 {start:00}–{start + 7:00} 时（均值/峰值/余量<48）:"));
                for (int h = start; h < start + 8; h++)
                {
                    PathfindStats s = m_PeriodHourly[h];
                    sb.Append(s.Ticks == 0
                        ? Invariant($"｜{h:00} -")
                        : Invariant($"｜{h:00} {s.PendingMean:F0}/{s.PendingMax}/{Percent(s.LowTicks, s.Ticks)}"));
                }

                lines.Add(sb.ToString());
            }
        }

        private static string EconomyLine(EconomyStats s)
        {
            if (s.Samples == 0) return "商业: 无样本";
            return Invariant($"商业: 税收（日估算）均值 {s.TaxSum / s.Samples:N0}，末值 {s.LastTax:N0}｜需求 公司 {s.CompanyDemandSum / s.Samples:F1}，建筑 {s.BuildingDemandSum / s.Samples:F1}（样本 {s.Samples}）");
        }

        private static string FirstCycleLine()
        {
            return $"读档后前 {BigCityPerfProbe.FirstCycleSamples} 次 W 事件: IconCommand {JoinMs(BigCityPerfProbe.FirstWaterIconMs)} ms｜EndFrameBarrier {JoinMs(BigCityPerfProbe.FirstWaterEndFrameMs)} ms";
        }

        /// <summary>购物计数差值：窗口报告两行（居民、公司），汇总段另加失败来源与失败资源前几名。</summary>
        private void AppendCounters(PendingReport report, int[] outcomes, int[] origins, int[] resources)
        {
            bool period = report.Scope == CounterScope.Period;
            int[] d = Delta(outcomes, period ? m_Counters.PeriodOutcomes : m_Counters.WindowOutcomes);
            report.Lines.Add(Invariant($"购物计数（{m_Counters.Label}）居民: SearchStarted {At(d, 0)}｜Success {At(d, 1)}｜InsufficientStock {At(d, 2)}｜CantAfford {At(d, 3)}｜PathfindFailed {At(d, 4)}｜StaleDestination {At(d, 5)}｜AtOutsideConnection {At(d, 6)}"));
            report.Lines.Add(Invariant($"购物计数 公司: SearchStarted {At(d, 7)}｜Success {At(d, 8)}｜InsufficientStock {At(d, 9)}｜PathfindFailed {At(d, 10)}｜StaleDestination {At(d, 11)}｜InsufficientStock/SearchStarted 居民 {Percent(At(d, 2), At(d, 0))}，公司 {Percent(At(d, 9), At(d, 7))}"));
            if (!period) return;

            int[] o = Delta(origins, m_Counters.PeriodOrigins);
            var originParts = new List<string>(kOriginNames.Length);
            for (int i = 0; i < kOriginNames.Length; i++) originParts.Add(Invariant($"{kOriginNames[i]} {At(o, i)}"));
            report.Lines.Add("居民寻路失败来源: " + string.Join("｜", originParts));

            int[] r = Delta(resources, m_Counters.PeriodResources);
            var top = new List<KeyValuePair<int, int>>();
            for (int i = 0; i < r.Length; i++)
                if (r[i] > 0) top.Add(new KeyValuePair<int, int>(i, r[i]));
            top.Sort((a, b) => b.Value.CompareTo(a.Value));

            var resourceParts = new List<string>(kTopFailedResources);
            for (int i = 0; i < top.Count && i < kTopFailedResources; i++)
            {
                int index = top[i].Key;
                string name = index == 0 ? "NoResource" : EconomyUtils.GetResource(index - 1).ToString();
                resourceParts.Add(Invariant($"{name} {top[i].Value}"));
            }

            report.Lines.Add(resourceParts.Count == 0
                ? "居民寻路失败资源: 无"
                : $"居民寻路失败资源前 {kTopFailedResources}: " + string.Join("｜", resourceParts));
        }

        /// <summary>
        /// 地价统计：已购全格平均与有建筑格平均。读前完成地价图写入依赖（与 CellMap 统计导出同法），
        /// 已购判定与信息视图相同：格心按 float 计算，落在已购地块边界内（含边界）。
        /// </summary>
        private void AppendLandValue(List<string> lines)
        {
            try
            {
                if (m_LandValueSystem == null || s_LandValueMap == null || s_LandValueWriteDeps == null
                    || CellMapChecksumExporter.FindCellType(m_LandValueSystem.GetType()) != typeof(LandValueCell))
                {
                    lines.Add("地价: 未找到生效的地价系统或字段");
                    return;
                }

                ((JobHandle)s_LandValueWriteDeps.GetValue(m_LandValueSystem)).Complete();
                var map = (NativeArray<LandValueCell>)s_LandValueMap.GetValue(m_LandValueSystem);
                if (!map.IsCreated || map.Length == 0)
                {
                    lines.Add("地价: 地价图未创建");
                    return;
                }

                int textureSize = (int)Math.Round(Math.Sqrt(map.Length));
                int mapSize = kVanillaMapSize * PatchManager.CurrentCoreValue;
                int cellSize = mapSize / textureSize;
                bool[] owned = BuildOwnedMask(textureSize, mapSize, cellSize);
                bool[] built = BuildBuiltMask(textureSize, mapSize, out int buildingCount);

                double ownedSum = 0;
                double builtSum = 0;
                int ownedCells = 0;
                int builtCells = 0;
                int builtOutside = 0;
                for (int i = 0; i < map.Length; i++)
                {
                    float value = map[i].m_LandValue;
                    if (owned[i])
                    {
                        ownedSum += value;
                        ownedCells++;
                    }

                    if (!built[i]) continue;
                    builtSum += value;
                    builtCells++;
                    if (!owned[i]) builtOutside++;
                }

                double ownedMean = ownedCells > 0 ? ownedSum / ownedCells : 0;
                double builtMean = builtCells > 0 ? builtSum / builtCells : 0;
                string ratio = ownedMean > 0 ? Invariant($"{builtMean / ownedMean:F3}") : "-";
                lines.Add(Invariant($"地价（{textureSize}² 格，格距 {cellSize} m，建筑 {buildingCount} 栋）: 已购全格平均 {ownedMean:F2}（{ownedCells} 格）｜有建筑格平均 {builtMean:F2}（{builtCells} 格，其中已购范围外 {builtOutside} 格）"));
                lines.Add($"  有建筑格平均 / 已购全格平均 = {ratio}｜有建筑格占已购格 {Percent(builtCells - builtOutside, ownedCells)}｜信息视图 averageLandValue = {ReadInfoviewAverage()}（打开过地价信息视图才会更新，取最后一次打开时的值）");
            }
            catch (Exception ex)
            {
                lines.Add($"地价: 统计失败（{ex.GetType().Name}: {ex.Message}）");
            }
        }

        #endregion

        // === Helpers ===

        #region Helpers

        /// <summary>预热段、采样段之后，每 SampleWindows 个窗口一个追加段。</summary>
        private string PeriodLabel(int window)
        {
            int warmup = m_Config.WarmupWindows;
            int sample = m_Config.SampleWindows;
            if (window <= warmup) return "预热段";
            if (window <= warmup + sample) return "采样段";
            return Invariant($"追加段 {(window - warmup - sample - 1) / sample + 1}");
        }

        /// <summary>第 <paramref name="window"/> 个窗口是否是某段的最后一个窗口。</summary>
        private bool TryGetPeriodEnd(int window, out string label, out bool isSampleEnd)
        {
            int warmup = m_Config.WarmupWindows;
            int sample = m_Config.SampleWindows;
            isSampleEnd = false;
            label = null;

            if (warmup > 0 && window == warmup)
                label = "预热段";
            else if (window == warmup + sample)
            {
                label = "采样段";
                isSampleEnd = true;
            }
            else if (window > warmup + sample && (window - warmup - sample) % sample == 0)
                label = Invariant($"追加段 {(window - warmup - sample) / sample}");

            return label != null;
        }

        /// <summary>已购地块掩码：先按坐标粗算每块覆盖的格子范围（各向外放一格），再逐格按信息视图的 float 比较精确判定。</summary>
        private bool[] BuildOwnedMask(int textureSize, int mapSize, int cellSize)
        {
            var mask = new bool[textureSize * textureSize];
            using EntityQuery query = EntityManager.CreateEntityQuery(
                ComponentType.ReadOnly<Game.Areas.MapTile>(),
                ComponentType.ReadOnly<Game.Areas.Geometry>(),
                ComponentType.Exclude<Game.Common.Native>());
            using NativeArray<Game.Areas.Geometry> tiles = query.ToComponentDataArray<Game.Areas.Geometry>(Allocator.TempJob);

            float origin = -0.5f * mapSize;
            for (int t = 0; t < tiles.Length; t++)
            {
                Bounds3 bounds = tiles[t].m_Bounds;
                int x0 = ClampCell((int)Math.Floor((bounds.min.x - origin) / cellSize) - 1, textureSize);
                int x1 = ClampCell((int)Math.Floor((bounds.max.x - origin) / cellSize) + 1, textureSize);
                int z0 = ClampCell((int)Math.Floor((bounds.min.z - origin) / cellSize) - 1, textureSize);
                int z1 = ClampCell((int)Math.Floor((bounds.max.z - origin) / cellSize) + 1, textureSize);
                for (int z = z0; z <= z1; z++)
                {
                    float cz = origin + (z + 0.5f) * cellSize;
                    if (cz < bounds.min.z || cz > bounds.max.z) continue;

                    for (int x = x0; x <= x1; x++)
                    {
                        float cx = origin + (x + 0.5f) * cellSize;
                        if (cx >= bounds.min.x && cx <= bounds.max.x) mask[z * textureSize + x] = true;
                    }
                }
            }

            return mask;
        }

        /// <summary>有建筑格掩码：按建筑 Transform 位置落格（不含已删除、临时与外部连接）。</summary>
        private bool[] BuildBuiltMask(int textureSize, int mapSize, out int buildingCount)
        {
            var mask = new bool[textureSize * textureSize];
            using EntityQuery query = EntityManager.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Game.Buildings.Building>(), ComponentType.ReadOnly<Game.Objects.Transform>() },
                None = new[]
                {
                    ComponentType.ReadOnly<Game.Common.Deleted>(),
                    ComponentType.ReadOnly<Game.Tools.Temp>(),
                    ComponentType.ReadOnly<Game.Objects.OutsideConnection>()
                }
            });
            using NativeArray<Game.Objects.Transform> transforms = query.ToComponentDataArray<Game.Objects.Transform>(Allocator.TempJob);

            buildingCount = transforms.Length;
            for (int i = 0; i < transforms.Length; i++)
            {
                float3 position = transforms[i].m_Position;
                int x = (int)Math.Floor((0.5 + position.x / mapSize) * textureSize);
                int z = (int)Math.Floor((0.5 + position.z / mapSize) * textureSize);
                if ((uint)x < (uint)textureSize && (uint)z < (uint)textureSize) mask[z * textureSize + x] = true;
            }

            return mask;
        }

        private string ReadInfoviewAverage()
        {
            var ui = World.GetExistingSystemManaged<Game.UI.InGame.LandValueInfoviewUISystem>();
            if (ui == null || s_InfoviewAverage == null) return "不可读";
            return s_InfoviewAverage.GetValue(ui) is ValueBinding<float> binding
                ? binding.value.ToString("F2", CultureInfo.InvariantCulture)
                : "不可读";
        }

        /// <summary>C2 当前生效的倍率与来源；C2 未启用时说明原版在运行。</summary>
        private string DescribeMultiplier()
        {
            if (!(m_HouseholdBehaviorSystem is EcoShared.HouseholdBehaviorSystemMod c2))
                return "原版 HouseholdBehaviorSystem（C2 未启用）";
            if (s_C2LastMultiplier == null || s_C2HasLogged == null || s_C2ModeOverride == null)
                return "C2 字段缺失";
            if (!(bool)s_C2HasLogged.GetValue(c2))
                return "尚未生效";

            float multiplier = (float)s_C2LastMultiplier.GetValue(c2);
            bool modeOverride = (bool)s_C2ModeOverride.GetValue(c2);
            return Invariant($"{multiplier:F2}×（{(modeOverride ? "ModeSettingData" : "设置值")}）");
        }

        private int ReadPopulation()
        {
            Entity city = m_CitySystem.City;
            if (city == Entity.Null || !EntityManager.HasComponent<Game.City.Population>(city)) return -1;
            return EntityManager.GetComponentData<Game.City.Population>(city).m_Population;
        }

        private string GameTime() => m_TimeSystem.GetCurrentDateTime().ToString("HH:mm", CultureInfo.InvariantCulture);

        /// <summary>写日志，并追加到本次读档的另存文件；写文件失败后只写日志。</summary>
        private void Emit(string title, List<string> lines)
        {
            ModLog.Report(Tag, title, rb =>
            {
                foreach (string line in lines) rb.Add(line);
            });

            if (m_FilePath == null) return;
            try
            {
                var block = new List<string>(lines.Count + 2) { $"=== {title} ===" };
                block.AddRange(lines);
                block.Add(string.Empty);
                File.AppendAllLines(m_FilePath, block, new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                ModLog.Warn(Tag, $"写入探针文件失败，此后只写日志：{ex.Message}");
                m_FilePath = null;
            }
        }

        /// <summary>
        /// 每次读档一个文件：{UserData}/ModsData/MapExt2/PerfProbe/probe-时间-模式.log。
        /// 游戏每次启动会覆盖 MapExtPDX.log，多局对照靠这份文件保留。
        /// </summary>
        private static string CreateReportFile()
        {
            try
            {
                string dir = Path.Combine(EnvPath.kUserDataPath, "ModsData", "MapExt2", kReportFolder);
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, Invariant($"probe-{DateTime.Now:yyyyMMdd-HHmmss}-{PatchManager.CurrentMode}.log"));
                File.WriteAllText(path, string.Empty, new UTF8Encoding(false));
                return path;
            }
            catch (Exception ex)
            {
                ModLog.Warn(Tag, $"创建探针文件失败，只写日志：{ex.Message}");
                return null;
            }
        }

        private static string FormatStats(PerfProbeDurationStats s)
        {
            return s.Count == 0
                ? "n=0"
                : Invariant($"{s.Count}/{s.MeanMs:F3}/{s.PercentileMs(0.95):F3}/{s.MaxMs:F3}");
        }

        private static string ComboLabel(int mask)
        {
            if (mask == 0) return "无事件";

            var parts = new List<string>(3);
            if ((mask & BigCityPerfProbe.EventWaterApply) != 0) parts.Add("W");
            if ((mask & BigCityPerfProbe.EventElecApply) != 0) parts.Add("E");
            if ((mask & BigCityPerfProbe.EventElecStatus) != 0) parts.Add("S");
            return string.Join("+", parts);
        }

        private static string JoinMs(List<double> values)
        {
            if (values.Count == 0) return "无";

            var parts = new List<string>(values.Count);
            foreach (double value in values) parts.Add(value.ToString("F3", CultureInfo.InvariantCulture));
            return string.Join(" / ", parts);
        }

        private static string Percent(long part, long total) =>
            total > 0 ? Invariant($"{100.0 * part / total:F1}%") : "-";

        private static string FormatPopulation(int population) =>
            population < 0 ? "?" : Invariant($"{population:N0}");

        private static int ClampCell(int cell, int textureSize) => math.clamp(cell, 0, textureSize - 1);

        private static int At(int[] values, int index) => index < values.Length ? values[index] : 0;

        private static int[] Delta(int[] current, int[] baseline)
        {
            var delta = new int[current.Length];
            for (int i = 0; i < current.Length; i++)
                delta[i] = current[i] - (baseline != null && i < baseline.Length ? baseline[i] : 0);
            return delta;
        }

        private static PathfindStats[] CreateHourly()
        {
            var hours = new PathfindStats[24];
            for (int i = 0; i < hours.Length; i++) hours[i] = new PathfindStats();
            return hours;
        }

        // --- 内部类型 ---

        private enum CounterScope
        {
            Window,
            Period
        }

        /// <summary>等购物计数可读后再输出的一份报告。</summary>
        private sealed class PendingReport
        {
            public readonly string Title;
            public readonly CounterScope Scope;
            public readonly List<string> Lines = new List<string>();

            public PendingReport(string title, CounterScope scope)
            {
                Title = title;
                Scope = scope;
            }
        }

        /// <summary>一段时间的起点（帧、游戏时间、人口）与模拟前进的帧数、对应的真实时间。</summary>
        private sealed class RunStats
        {
            public uint StartFrame;
            public string StartTime;
            public int StartPopulation;
            private long m_Frames;
            private long m_RunTicks;

            public double RunSeconds => m_RunTicks / (double)Stopwatch.Frequency;

            /// <summary>实际倍速：前进帧数 ÷（真实秒数 × 60）。暂停时不前进，也不计时间。</summary>
            public double ActualSpeed => m_RunTicks > 0 ? m_Frames / RunSeconds / 60.0 : 0;

            public void Begin(uint frame, string time, int population)
            {
                StartFrame = frame;
                StartTime = time;
                StartPopulation = population;
                m_Frames = 0;
                m_RunTicks = 0;
            }

            public void Advance(uint frames, long ticks)
            {
                m_Frames += frames;
                m_RunTicks += ticks;
            }
        }

        /// <summary>一次更新时的寻路状态。</summary>
        private struct PathfindSample
        {
            public bool Running;
            public int Pending;
            public bool Infinite;
            public long Margin;
            public int Hour;
        }

        /// <summary>寻路待处理数与帧余量的累计，按真实时间计权（只有峰值取单次最大）。</summary>
        private sealed class PathfindStats
        {
            public int Samples;
            public long Ticks;
            public int PendingMax;
            public long LowTicks;
            public long BlockingTicks;
            public long InfiniteTicks;
            private double m_PendingTicks;

            public double PendingMean => Ticks > 0 ? m_PendingTicks / Ticks : 0;

            public void Add(in PathfindSample sample, long ticks)
            {
                Samples++;
                Ticks += ticks;
                m_PendingTicks += (double)sample.Pending * ticks;
                if (sample.Pending > PendingMax) PendingMax = sample.Pending;
                if (sample.Infinite)
                {
                    InfiniteTicks += ticks;
                    return;
                }

                if (sample.Margin < kSlowdownMargin) LowTicks += ticks;
                if (sample.Margin <= 0) BlockingTicks += ticks;
            }

            public void Reset()
            {
                Samples = 0;
                Ticks = 0;
                PendingMax = 0;
                LowTicks = 0;
                BlockingTicks = 0;
                InfiniteTicks = 0;
                m_PendingTicks = 0;
            }
        }

        /// <summary>商业税收与商业需求的累计。</summary>
        private sealed class EconomyStats
        {
            public int Samples;
            public double TaxSum;
            public double CompanyDemandSum;
            public double BuildingDemandSum;
            public int LastTax;

            public void Add(int tax, int companyDemand, int buildingDemand)
            {
                Samples++;
                TaxSum += tax;
                CompanyDemandSum += companyDemand;
                BuildingDemandSum += buildingDemand;
                LastTax = tax;
            }

            public void Reset()
            {
                Samples = 0;
                TaxSum = 0;
                CompanyDemandSum = 0;
                BuildingDemandSum = 0;
                LastTax = 0;
            }
        }

        /// <summary>
        /// 读购物系统的 DebugWatch 计数（E3 的 DEBUG 字段与原版同名，同一套反射）。
        /// 读前确认写入依赖已完成；强制读取时调用 Complete() 等待。
        /// </summary>
        private sealed class CounterReader
        {
            public string Label;
            public int[] WindowOutcomes;
            public int[] WindowOrigins;
            public int[] WindowResources;
            public int[] PeriodOutcomes;
            public int[] PeriodOrigins;
            public int[] PeriodResources;

            private ComponentSystemBase m_System;
            private FieldInfo m_Outcomes;
            private FieldInfo m_Origins;
            private FieldInfo m_Resources;
            private FieldInfo m_WriteDeps;

            public static CounterReader TryCreate(ComponentSystemBase system)
            {
                if (system == null) return null;

                Type type = system.GetType();
                var reader = new CounterReader
                {
                    m_System = system,
                    m_Outcomes = AccessTools.Field(type, "m_BuyerOutcomes"),
                    m_Origins = AccessTools.Field(type, "m_FailedShoppingOrigins"),
                    m_Resources = AccessTools.Field(type, "m_FailedShoppingResources"),
                    m_WriteDeps = AccessTools.Field(type, "m_WriteDeps"),
                    Label = type == typeof(ResourceBuyerSystem) ? "原版 ResourceBuyerSystem" : $"E3 {type.Name}",
                };

                bool complete = reader.m_Outcomes != null && reader.m_Origins != null
                                && reader.m_Resources != null && reader.m_WriteDeps != null;
                return complete ? reader : null;
            }

            public bool IsReady() => ((JobHandle)m_WriteDeps.GetValue(m_System)).IsCompleted;

            public void Read(out int[] outcomes, out int[] origins, out int[] resources)
            {
                ((JobHandle)m_WriteDeps.GetValue(m_System)).Complete();
                outcomes = ReadArray(m_Outcomes);
                origins = ReadArray(m_Origins);
                resources = ReadArray(m_Resources);
            }

            public void TakeBaseline()
            {
                Read(out int[] outcomes, out int[] origins, out int[] resources);
                SetWindowBase(outcomes, origins, resources);
                SetPeriodBase(outcomes, origins, resources);
            }

            public void SetWindowBase(int[] outcomes, int[] origins, int[] resources)
            {
                WindowOutcomes = outcomes;
                WindowOrigins = origins;
                WindowResources = resources;
            }

            public void SetPeriodBase(int[] outcomes, int[] origins, int[] resources)
            {
                PeriodOutcomes = outcomes;
                PeriodOrigins = origins;
                PeriodResources = resources;
            }

            private int[] ReadArray(FieldInfo field)
            {
                var array = (NativeArray<int>)field.GetValue(m_System);
                return array.IsCreated ? array.ToArray() : Array.Empty<int>();
            }
        }

        #endregion
    }
}
#endif
