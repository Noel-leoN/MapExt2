// Copyright (c) 2024 Noel2(Noel-leoN)
// Licensed under the MIT License.
// See LICENSE in the project root for full license information.
// When using this part of the code, please clearly credit MapExt2 and the author.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Game;
using Game.Pathfind;
using Game.Serialization;
using HarmonyLib;
using MapExtPDX.EcoShared;
using MapExtPDX.MapExt.ReBurstSystem.Core;
using Unity.Entities;

namespace MapExtPDX.MapExt.Core
{
    /// <summary>
    /// 声明式替换注册表：同一份声明驱动系统注册（<see cref="Apply"/>）、读档时重新禁用原版（<see cref="ReDisable"/>）
    /// 与诊断（<see cref="Diagnose"/>）。
    ///
    /// <para><b>为什么</b>：原先注册、禁用原版、重新禁用和诊断各写一份清单，靠人工保持一致。
    /// CellOnly 路径曾因注册处漏了禁用原版，导致原版找房／租金系统与替换系统同时运行。
    /// 现在每条声明自带它取代的原版系统，四处共用同一份清单。</para>
    ///
    /// <para><b>锚定与更新次序</b>：经 <see cref="Replace{TMod, TVanilla}"/> 声明的替换系统按 <c>Vanilla[0]</c> 在原版
    /// <c>SystemOrder</c> 中的原位排序（零反射 <c>UpdateAfter&lt;TMod, TVanilla&gt;</c>）并自动继承同 interval 原版的
    /// <c>m_Offset</c>；声明顺序仅决定同锚点或无锚点声明的相对次序。</para>
    ///
    /// <para>只登记本会话实际启用的声明：启用条件写在各 Declare 函数里，与原先的 if 结构一一对应。</para>
    /// </summary>
    public sealed class ReplacementRegistrar
    {
        private const string Tag = nameof(ReplacementRegistrar);

        // === Constants ===

        #region Constants

        /// <summary>
        /// CellMap 替换（含 CellOnly 路径）：随地图尺寸决定，不受经济开关约束。
        /// 本组声明失败一律按关键处理，让本会话进入降级状态（见 <see cref="MapExtHealth"/>）。
        /// </summary>
        public const string GroupCellMap = "CellMap";

        /// <summary>只受经济总开关约束、不属于任何分组的声明（如 NetUpkeep 禁用、污染写入修复）。</summary>
        public const string GroupEconomy = "Economy";

        #endregion

        // === Fields ===

        #region Fields

        private static readonly Type s_SystemDataType = AccessTools.Inner(typeof(UpdateSystem), "SystemData");
        private static readonly FieldInfo s_UpdatesField = AccessTools.Field(typeof(UpdateSystem), "m_Updates");
        private static readonly FieldInfo s_IsDirtyField = AccessTools.Field(typeof(UpdateSystem), "m_IsDirty");
        private static readonly FieldInfo s_DataPhaseField = s_SystemDataType == null ? null : AccessTools.Field(s_SystemDataType, "m_Phase");
        private static readonly FieldInfo s_DataSystemField = s_SystemDataType == null ? null : AccessTools.Field(s_SystemDataType, "m_System");

        private readonly List<Declaration> m_Declarations = new List<Declaration>();
        private readonly List<string> m_Failures = new List<string>();
        private readonly List<string> m_MissingFromUpdates = new List<string>();
        private readonly HashSet<Type> m_ReDisabledSinceLastDiag = new HashSet<Type>();
        private bool m_DispatcherBootstrapped;

        /// <summary>已登记的声明数。</summary>
        public int Count => m_Declarations.Count;

        /// <summary>本会话登记的全部替换声明（供运行期冲突归因与状态轮询读取）。</summary>
        public IReadOnlyList<Declaration> Declarations => m_Declarations;

        /// <summary>Apply 中执行失败的声明（"分组/名称: 原因"），供诊断与注册表导出显示；CellMap 组的失败另记入健康状态。</summary>
        public IReadOnlyList<string> Failures => m_Failures;

        /// <summary>最近一次 <see cref="VerifyScheduledPresence"/> 检出在 <c>UpdateSystem.m_Updates</c> 中缺失的相位登记。</summary>
        public IReadOnlyList<string> MissingFromUpdates => m_MissingFromUpdates;

        #endregion

        // === Declaration API ===

        #region Declaration API

        /// <summary>
        /// 声明替换系统 <typeparamref name="TMod"/> 并以零反射锚定到原版 <typeparamref name="TVanilla"/> 之后：
        /// <c>typeof(TVanilla)</c> 自动置于 <c>Vanilla[0]</c>，后续 <c>.At(phase)</c> 执行
        /// <c>UpdateAfter&lt;TMod, TVanilla&gt;(phase)</c> 以保持原版槽位并继承同 interval 下的 <c>m_Offset</c>。
        /// 若同时取代其他原版系统（如 <c>Actions</c> 子系统），经 <paramref name="extraVanilla"/> 追加。
        /// </summary>
        public Declaration<TMod> Replace<TMod, TVanilla>(string group, params Type[] extraVanilla)
            where TMod : ComponentSystemBase
            where TVanilla : ComponentSystemBase
        {
            Type primaryVanilla = typeof(TVanilla);
            var vanillaList = new List<Type>(1 + (extraVanilla?.Length ?? 0)) { primaryVanilla };
            if (extraVanilla != null)
            {
                foreach (Type extra in extraVanilla)
                {
                    if (extra != null && !vanillaList.Contains(extra))
                        vanillaList.Add(extra);
                }
            }

            var declaration = new Declaration<TMod>(
                group,
                vanillaList.ToArray(),
                anchorType: primaryVanilla,
                atRegister: (u, phase) => u.UpdateAfter<TMod, TVanilla>(phase));
            m_Declarations.Add(declaration);
            return declaration;
        }

        /// <summary>
        /// 声明无锚点系统 <typeparamref name="TMod"/>（<c>Vanilla.Count == 0</c> 时 <c>.At(phase)</c> 执行 <c>UpdateAt&lt;TMod&gt;(phase)</c>）。
        /// 取代原版系统时请使用 <see cref="Replace{TMod, TVanilla}"/> 以锚定原位并继承 <c>m_Offset</c>。
        /// </summary>
        public Declaration<TMod> Replace<TMod>(string group, params Type[] vanilla) where TMod : ComponentSystemBase
        {
            Type[] sanitized = SanitizeVanillaTypes(vanilla);
            var declaration = new Declaration<TMod>(group, sanitized);
            m_Declarations.Add(declaration);
            return declaration;
        }

        /// <summary>只禁用原版系统、不注册替换（功能已由其他原版系统接手的残骸系统）。</summary>
        public void DisableOnly(string group, params Type[] vanilla)
        {
            m_Declarations.Add(new Declaration(group, ShortName(vanilla[0]), vanilla, null));
        }

        /// <summary>
        /// 需求 Job 置换：委托给 <see cref="JobPatchHelper"/>。原版需求系统保持启用，作为 Transpiler 宿主。
        /// 挂载不完整时 JobPatchHelper 汇总抛出，记为本声明失败（Demand 组，不降级）。
        /// </summary>
        public void DemandJobs(IEnumerable<JobPatchTarget> targets) =>
            AddJobReplacement(AppliedConfig.GroupDemand, "DemandJobs", targets);

        /// <summary>
        /// 污染写入 Job 置换：修复原版单格写入量转 short 溢出。做法与 <see cref="DemandJobs"/> 相同，
        /// 原版系统保持启用；失败时原版 Job 照常运行，记为本声明失败（Economy 组，不降级）。
        /// </summary>
        public void PollutionJobs(IEnumerable<JobPatchTarget> targets) =>
            AddJobReplacement(GroupEconomy, "PollutionJobs", targets);

        private void AddJobReplacement(string group, string name, IEnumerable<JobPatchTarget> targets)
        {
            var declaration = new Declaration(group, name, Array.Empty<Type>(), null);
            declaration.AddStep((u, h) => JobPatchHelper.Apply(h, targets));
            m_Declarations.Add(declaration);
        }

        /// <summary>
        /// 在 <c>PathfindSetupSystem.FindTargets</c> 的统一 dispatcher 上登记一个 handler。
        /// 第一个 handler 执行时自动 Clear 并挂载 dispatcher：新增 handler 不必再同步维护引导条件。
        /// </summary>
        public void FindTargetsHandler(string group, SetupTargetType type, IFindTargetsHandler handler)
        {
            var declaration = new Declaration(group, $"{type}Handler", Array.Empty<Type>(), null);
            declaration.AddStep((u, h) =>
            {
                if (!m_DispatcherBootstrapped)
                {
                    PathfindSetupDispatcher.Clear();
                    h.CreateClassProcessor(typeof(PathfindSetupDispatcher)).Patch();
                    m_DispatcherBootstrapped = true;
                }

                PathfindSetupDispatcher.Register(type, handler);
            });
            m_Declarations.Add(declaration);
        }

        #endregion

        // === Execution ===

        #region Execution

        /// <summary>
        /// 按声明顺序执行：先禁用该声明取代的原版系统，再按顺序执行它的注册步骤。
        /// 单条声明失败只记录并继续，结果见 <see cref="Failures"/>；CellMap 组的失败让本会话进入降级状态。
        /// </summary>
        public void Apply(UpdateSystem updateSystem, Harmony harmony)
        {
            World world = updateSystem.World;
            var seenPhaseRegistrations = new HashSet<(Type SystemType, SystemUpdatePhase Phase)>();
            int applied = 0;
            foreach (Declaration declaration in m_Declarations)
            {
                string component = $"{declaration.Group}/{declaration.Name}";
                declaration.AppliedSuccessfully = false;
                try
                {
                    // UpdateSystem.Register 不去重：同一系统在同一 phase 登记多次会在每个更新周期重复 Update。
                    // 先在本地集合内完成声明内与跨声明重复校验，避免 DEBUG 抛出时污染跨声明已登记集合。
                    var declEntries = new HashSet<(Type SystemType, SystemUpdatePhase Phase)>();
                    foreach (ScheduledEntry entry in declaration.ScheduledEntries)
                    {
                        var key = (entry.SystemType, entry.Phase);
                        if (!declEntries.Add(key) || seenPhaseRegistrations.Contains(key))
                        {
                            string dupMsg = $"重复相位登记：{ShortName(entry.SystemType)} 在 {entry.Phase} 被登记了多次（UpdateSystem 不去重，同一周期会重复更新）";
                            ModLog.Warn(Tag, dupMsg);
#if DEBUG
                            throw new InvalidOperationException(dupMsg);
#endif
                        }
                    }

                    seenPhaseRegistrations.UnionWith(declEntries);

                    foreach (Type vanilla in declaration.Vanilla)
                        world.GetOrCreateSystemManaged(vanilla).Enabled = false;
                    foreach (var step in declaration.Steps)
                        step(updateSystem, harmony);
#if DEBUG
                    // 故障注入：步骤照常执行完再抛出，只验证降级信号
                    if (MapExtHealth.IsFaultInjected(component))
                        throw new InvalidOperationException("Fault injected (DEBUG self-test)");
#endif
                    declaration.AppliedSuccessfully = true;
                    applied++;
                }
                catch (Exception ex)
                {
                    m_Failures.Add($"{component}: {ex.Message}");
                    ModLog.Error(Tag, ex, $"替换声明执行失败：{component}");

                    // 原版系统在步骤之前已禁用：步骤失败时替换系统可能没注册或缺补丁，
                    // 对应的 CellMap 数据既没有原版也没有替换系统在正确维护
                    if (declaration.Group == GroupCellMap)
                        MapExtHealth.MarkDegraded(component, ex.Message);
                }
            }

            if (m_Failures.Count == 0)
                ModLog.Ok(Tag, $"已按顺序执行 {applied} 条替换声明");
            else
                ModLog.Error(Tag, $"替换声明 {m_Failures.Count} 条失败、{applied} 条成功：{string.Join("; ", m_Failures)}");
        }

        /// <summary>
        /// 核验所有已执行声明的相位登记（<c>.At</c>、<c>.Before</c>、<c>.WithActions</c>、<c>.WithPostDeserialize</c>）
        /// 确实出现在 <c>UpdateSystem.m_Updates</c> 对应 phase 中，防范因锚点缺席目标 phase 被引擎静默丢弃。
        /// <para><b>调用时机</b>：必须在首次 <c>UpdateSystem.Update</c> 触发 <c>Refresh()</c> 之后调用（如 <c>OnGameLoadingComplete</c>），
        /// 不可放在 <see cref="Apply"/> 内调用，因为 <c>Register</c> 仅置 <c>m_IsDirty</c> 而不立即重建 <c>m_Updates</c>。</para>
        /// </summary>
        /// <returns>在 <c>m_Updates</c> 中缺失的相位登记数量。</returns>
        public int VerifyScheduledPresence(UpdateSystem updateSystem, List<string> conflicts = null)
        {
            if (updateSystem == null) return 0;

            if (s_UpdatesField == null || s_DataPhaseField == null || s_DataSystemField == null)
            {
                ModLog.Warn(Tag, "UpdateSystem.m_Updates 或 SystemData 字段缺失，跳过替换系统相位存在性核验");
                return 0;
            }

            var presentCounts = new Dictionary<(Type SystemType, SystemUpdatePhase Phase), int>();
            try
            {
                if (s_IsDirtyField != null && s_IsDirtyField.GetValue(updateSystem) is bool isDirty && isDirty)
                {
                    ModLog.Warn(Tag, "UpdateSystem.m_IsDirty 为 true，m_Updates 尚未重建，跳过本次相位存在性核验");
                    return 0;
                }

                if (!(s_UpdatesField.GetValue(updateSystem) is IEnumerable updates))
                {
                    ModLog.Warn(Tag, "UpdateSystem.m_Updates 为空或不可枚举，跳过本次相位存在性核验");
                    return 0;
                }

                foreach (object item in updates)
                {
                    if (item == null) continue;
                    var phase = (SystemUpdatePhase)s_DataPhaseField.GetValue(item);
                    var system = (ComponentSystemBase)s_DataSystemField.GetValue(item);
                    if (system == null) continue;

                    var key = (system.GetType(), phase);
                    presentCounts.TryGetValue(key, out int count);
                    presentCounts[key] = count + 1;
                }
            }
            catch (Exception ex)
            {
                ModLog.Warn(Tag, $"读取 UpdateSystem.m_Updates 异常，跳过本次相位存在性核验：{ex.Message}");
                return 0;
            }

            m_MissingFromUpdates.Clear();
            int checkedEntries = 0;

            foreach (Declaration declaration in m_Declarations)
            {
                if (!declaration.AppliedSuccessfully) continue;

                foreach (ScheduledEntry entry in declaration.ScheduledEntries)
                {
                    checkedEntries++;
                    presentCounts.TryGetValue((entry.SystemType, entry.Phase), out int count);
                    if (count == 0)
                    {
                        string anchorDesc = entry.AnchorType == null ? "无锚点" : ShortName(entry.AnchorType);
                        string detail = $"{ShortName(entry.SystemType)}@{entry.Phase} (锚点: {anchorDesc}) [{declaration.Group}]";
                        m_MissingFromUpdates.Add(detail);
                        ModLog.Error(Tag, $"替换系统在 UpdateSystem.m_Updates 中缺失（疑似锚点未注册于目标相位而被静默丢弃）：{detail}");
                        conflicts?.Add($"{ShortName(entry.SystemType)} [Missing@{entry.Phase}]");
                    }
                    else if (count > 1)
                    {
                        ModLog.Warn(Tag, $"替换系统在 UpdateSystem.m_Updates 中出现 {count} 次（重复登记）：{ShortName(entry.SystemType)}@{entry.Phase} [{declaration.Group}]");
                    }
                }
            }

            if (m_MissingFromUpdates.Count == 0)
                ModLog.Debug(Tag, $"UpdateSystem.m_Updates 相位存在性核验通过（共核验 {checkedEntries} 项）");

            return m_MissingFromUpdates.Count;
        }

        /// <summary>
        /// 防御性重新禁用：已被启用的原版系统再禁用一次，返回本次重新禁用的数量。
        /// 同时将实际发生重禁用的原版系统暂存至待报集合，防止 <c>OnGamePreload</c>/<c>OnGameLoadingComplete</c> 先修复后诊断掩盖外部重开记录。
        /// </summary>
        public int ReDisable(World world)
        {
            int count = 0;
            foreach (Declaration declaration in m_Declarations)
            {
                foreach (Type vanilla in declaration.Vanilla)
                {
                    var system = world.GetExistingSystemManaged(vanilla);
                    if (system == null || !system.Enabled) continue;

                    system.Enabled = false;
                    m_ReDisabledSinceLastDiag.Add(vanilla);
                    ModLog.Info(Tag, $"  重新禁用: {ShortName(vanilla)}");
                    count++;
                }
            }

            return count;
        }

        /// <summary>取出并清空自上次诊断以来在 <see cref="ReDisable"/> 阶段曾被外部重开的原版系统列表。</summary>
        public List<Type> ConsumeReDisabledVanillaSystems()
        {
            var list = new List<Type>(m_ReDisabledSinceLastDiag);
            m_ReDisabledSinceLastDiag.Clear();
            return list;
        }

        /// <summary>
        /// 逐条检查：取代的原版系统已禁用，替换系统仍启用（引擎会在读档回调抛异常时静默停用系统）。
        /// 找不到的系统视为通过，与 ConflictMonitoringSystem 原有的检查口径一致。
        /// </summary>
        public void Diagnose(World world, List<string> conflicts, ref int okCount, ref int totalChecked)
        {
            foreach (Declaration declaration in m_Declarations)
            {
                foreach (Type vanilla in declaration.Vanilla)
                {
                    totalChecked++;
                    var system = world.GetExistingSystemManaged(vanilla);
                    if (system != null && system.Enabled)
                        conflicts.Add($"{ShortName(vanilla)} [{declaration.Group}]");
                    else
                        okCount++;
                }

                if (declaration.ModType == null) continue;

                totalChecked++;
                var mod = world.GetExistingSystemManaged(declaration.ModType);
                if (mod != null && !mod.Enabled)
                    conflicts.Add($"{ShortName(declaration.ModType)} [{declaration.Group}]");
                else
                    okCount++;
            }
        }

        #endregion

        // === Helpers ===

        #region Helpers

        private static Type[] SanitizeVanillaTypes(Type[] types)
        {
            if (types == null || types.Length == 0) return Array.Empty<Type>();
            var list = new List<Type>(types.Length);
            foreach (Type t in types)
            {
                if (t != null && !list.Contains(t))
                    list.Add(t);
            }

            return list.Count == 0 ? Array.Empty<Type>() : list.ToArray();
        }

        /// <summary>嵌套类型带上外层类名，如 ResidentAISystem.Actions；封闭泛型展开参数短名，如 PostDeserialize&lt;SoilWaterSystemMod&gt;。</summary>
        private static string ShortName(Type type)
        {
            if (type.IsGenericType)
                return ModLog.ShortenTypeName(type.FullName ?? type.Name);
            return type.DeclaringType == null ? type.Name : $"{type.DeclaringType.Name}.{type.Name}";
        }

        #endregion

        // === Declarations ===

        #region Declarations

        /// <summary>单次相位登记记录：供防重复登记检查与 <see cref="VerifyScheduledPresence"/> 静默丢失自检共用。</summary>
        internal readonly struct ScheduledEntry
        {
            public readonly Type SystemType;
            public readonly SystemUpdatePhase Phase;
            public readonly Type AnchorType;

            public ScheduledEntry(Type systemType, SystemUpdatePhase phase, Type anchorType)
            {
                SystemType = systemType;
                Phase = phase;
                AnchorType = anchorType;
            }
        }

        /// <summary>一条声明：分组、取代的原版系统、替换系统类型，以及按调用顺序执行的注册步骤。</summary>
        public class Declaration
        {
            internal readonly List<Action<UpdateSystem, Harmony>> Steps = new List<Action<UpdateSystem, Harmony>>();
            internal readonly List<ScheduledEntry> ScheduledEntries = new List<ScheduledEntry>();
            internal bool AppliedSuccessfully;

            public string Group { get; }
            public string Name { get; }
            public IReadOnlyList<Type> Vanilla { get; }

            /// <summary>替换系统类型；只禁用或只挂补丁的声明为 null。</summary>
            public Type ModType { get; }

            internal Declaration(string group, string name, Type[] vanilla, Type modType)
            {
                Group = group;
                Name = name;
                Vanilla = vanilla ?? Array.Empty<Type>();
                ModType = modType;
            }

            internal void AddStep(Action<UpdateSystem, Harmony> step) => Steps.Add(step);

            internal void RecordScheduled(Type systemType, SystemUpdatePhase phase, Type anchorType) =>
                ScheduledEntries.Add(new ScheduledEntry(systemType, phase, anchorType));
        }

        /// <summary>替换系统 <typeparamref name="TMod"/> 的声明，链式追加注册步骤。</summary>
        public sealed class Declaration<TMod> : Declaration where TMod : ComponentSystemBase
        {
            private readonly Type m_AnchorType;
            private readonly Action<UpdateSystem, SystemUpdatePhase> m_AtRegister;

            internal Declaration(
                string group,
                Type[] vanilla,
                Type anchorType = null,
                Action<UpdateSystem, SystemUpdatePhase> atRegister = null)
                : base(group, typeof(TMod).Name, vanilla, typeof(TMod))
            {
                m_AnchorType = anchorType;
                m_AtRegister = atRegister ?? ((u, phase) => u.UpdateAt<TMod>(phase));
            }

            /// <summary>
            /// 注册 <typeparamref name="TMod"/> 到 <paramref name="phase"/>：
            /// 经 <see cref="Replace{TMod, TVanilla}"/> 声明时执行零反射 <c>UpdateAfter&lt;TMod, TVanilla&gt;(phase)</c>；
            /// 无锚点声明时执行 <c>UpdateAt&lt;TMod&gt;(phase)</c>。
            /// </summary>
            public Declaration<TMod> At(SystemUpdatePhase phase)
            {
                if (m_AnchorType == null && Vanilla.Count > 0)
                {
                    ModLog.Warn(Tag,
                        $"声明 {ShortName(typeof(TMod))} 取代 {ShortName(Vanilla[0])} 却经无锚点 Replace<TMod> 调用 .At({phase})，" +
                        "将退回 UpdateAt 末尾注册；请改用 Replace<TMod, TVanilla>");
                }

                RecordScheduled(typeof(TMod), phase, m_AnchorType);
                AddStep((u, h) => m_AtRegister(u, phase));
                return this;
            }

            /// <summary>
            /// <c>UpdateBefore&lt;TMod, TOther&gt;(phase)</c>：显式插入到目标系统之前；同 interval 且未显式指定 offset 时继承对方偏移。
            /// </summary>
            public Declaration<TMod> Before<TOther>(SystemUpdatePhase phase) where TOther : ComponentSystemBase
            {
                RecordScheduled(typeof(TMod), phase, typeof(TOther));
                AddStep((u, h) => u.UpdateBefore<TMod, TOther>(phase));
                return this;
            }

            /// <summary><c>UpdateAfter&lt;TActions, TMod&gt;(phase)</c>：Actions 子系统紧跟替换系统更新。</summary>
            public Declaration<TMod> WithActions<TActions>(SystemUpdatePhase phase) where TActions : ComponentSystemBase
            {
                RecordScheduled(typeof(TActions), phase, typeof(TMod));
                AddStep((u, h) => u.UpdateAfter<TActions, TMod>(phase));
                return this;
            }

            /// <summary>挂载伴随的 Harmony 补丁类（<c>CreateClassProcessor(...).Patch()</c>）。</summary>
            public Declaration<TMod> WithPatches(Type patchClass)
            {
                AddStep((u, h) => h.CreateClassProcessor(patchClass).Patch());
                return this;
            }
        }

        #endregion
    }

    /// <summary>需要额外泛型约束的声明步骤。</summary>
    public static class ReplacementDeclarationExtensions
    {
        /// <summary>
        /// <c>UpdateAfter&lt;PostDeserialize&lt;TMod&gt;&gt;(Deserialize)</c>：读档完成后由引擎调用 <c>TMod.PostDeserialize</c>。
        /// 约束放在扩展方法上，<typeparamref name="TMod"/> 不实现 <see cref="IPostDeserialize"/> 时编译期即报错。
        /// </summary>
        public static ReplacementRegistrar.Declaration<TMod> WithPostDeserialize<TMod>(
            this ReplacementRegistrar.Declaration<TMod> declaration)
            where TMod : ComponentSystemBase, IPostDeserialize
        {
            declaration.RecordScheduled(typeof(PostDeserialize<TMod>), SystemUpdatePhase.Deserialize, null);
            declaration.AddStep((u, h) => u.UpdateAfter<PostDeserialize<TMod>>(SystemUpdatePhase.Deserialize));
            return declaration;
        }
    }
}
