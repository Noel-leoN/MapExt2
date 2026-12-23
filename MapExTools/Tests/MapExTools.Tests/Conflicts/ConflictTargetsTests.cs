using MapExtPDX.MapExt.Core;

namespace MapExTools.Tests.Conflicts;

/// <summary>共用清单里启动期自动停用经济分组的判定；游戏内 ModConflictDetector 调用的是同一个函数。</summary>
public sealed class ConflictTargetsTests
{
    private static readonly string[] s_allEconomyGroups =
    [
        ConflictTargets.GroupDemand,
        ConflictTargets.GroupJobSearch,
        ConflictTargets.GroupHouseholdProperty,
        ConflictTargets.GroupResourceBuyer,
        ConflictTargets.GroupResidentAI,
        ConflictTargets.GroupDownstreamAI,
    ];

    private static List<(string Group, string TargetId)> Plan(string[] detected, params string[] enabledGroups)
    {
        var enabled = new HashSet<string>(enabledGroups, StringComparer.Ordinal);
        return ConflictTargets.PlanRuntimeAutoDisable(detected, enabled.Contains)
            .Select(d => (d.Group, d.Target.TargetId))
            .ToList();
    }

    [Fact]
    public void AllTargetsDetected_FollowTableOrderAndDisableEachGroupOnce()
    {
        List<(string Group, string TargetId)> plan =
            Plan(["RWH", "RealisticParking", "Time2Work", "RealisticPathFinding"], s_allEconomyGroups);

        // 顺序按清单而非命中顺序；Time2Work 已随 1.7.0f 移出自动停用表，DownstreamAI 由 RealisticParking 接管
        (string, string)[] expected =
        [
            (ConflictTargets.GroupResidentAI, "RealisticPathFinding"),
            (ConflictTargets.GroupResourceBuyer, "RealisticPathFinding"),
            (ConflictTargets.GroupDownstreamAI, "RealisticParking"),
            (ConflictTargets.GroupHouseholdProperty, "RWH"),
        ];
        Assert.Equal(expected, plan);
    }

    [Fact]
    public void DownstreamAiGroup_AutoDisablesForRealisticParking_AndNotForTime2Work()
    {
        Assert.Null(ConflictTargets.FindProtectedSystem("Game.Simulation.LeisureSystem"));
        Assert.Null(ConflictTargets.MatchRuntimeAutoDisableTarget("77171", "Time2Work"));
        Assert.Null(ConflictTargets.MatchRuntimeAutoDisableTarget(null, "NightShift"));
        Assert.Empty(ConflictTargets.PlanRuntimeAutoDisable(["Time2Work"], _ => true));

        List<RuntimeAutoDisableDecision> plan = ConflictTargets.PlanRuntimeAutoDisable(["RealisticParking"], _ => true);

        RuntimeAutoDisableDecision only = Assert.Single(plan);
        Assert.Equal(ConflictTargets.GroupDownstreamAI, only.Group);
        Assert.Equal("RealisticParking", only.Target.TargetId);
        Assert.Equal("PersonalCarAI", only.Target.OverlapNote);
    }

    [Fact]
    public void GroupsOffInSettings_AreLeftAlone()
    {
        List<(string Group, string TargetId)> plan =
            Plan(["RealisticPathFinding", "RWH"], ConflictTargets.GroupResidentAI);

        (string, string)[] expected = [(ConflictTargets.GroupResidentAI, "RealisticPathFinding")];
        Assert.Equal(expected, plan);
    }

    [Fact]
    public void RuleIdsWithoutAutoDisableTarget_AreIgnored()
    {
        Assert.Empty(ConflictTargets.PlanRuntimeAutoDisable(["RoadBuilderDualInstall", "Unknown"], _ => true));
    }

    // RWH 只剩按名规则（字节码测不出交集）：找房与租金系统组开着为可一键关组的条件冲突，关着为已规避，与地图模式无关
    [Theory]
    [InlineData("ModeA")]
    [InlineData("None")]
    public void RwhRule_WarnsWithHouseholdPropertyKey_OrIsMitigatedWhenGroupOff(string mode)
    {
        KnownModConflictRule rule = Assert.Single(ConflictTargets.KnownModRules, r => r.RuleId == "RWH");

        var groupOn = new ConflictEvalSettings(mode, true, true, true, householdProperty: true, false, false, false);
        Assert.Equal(ConflictSeverity.Warning, ConflictTargets.EvaluateKnownRule(rule, groupOn, out string[] keys));
        Assert.Equal([ConflictTargets.KeyHouseholdProperty], keys);

        var groupOff = new ConflictEvalSettings(mode, true, true, true, householdProperty: false, false, false, false);
        Assert.Equal(ConflictSeverity.Mitigated, ConflictTargets.EvaluateKnownRule(rule, groupOff, out string[] offKeys));
        Assert.Empty(offKeys);
    }

    [Fact]
    public void AutoDisableTargets_UseEconomyGroupsAndAgreeWithKnownRules()
    {
        RuntimeAutoDisableTarget[] targets = ConflictTargets.RuntimeAutoDisableTargets;
        Assert.Equal(targets.Length, targets.Select(t => t.TargetId).Distinct(StringComparer.Ordinal).Count());

        foreach (RuntimeAutoDisableTarget target in targets)
        {
            Assert.NotEmpty(target.AutoDisableGroups);
            Assert.All(target.AutoDisableGroups, g => Assert.Contains(g, s_allEconomyGroups));

            // 同一模组也在补充规则表里时，两边的识别信息必须一致
            KnownModConflictRule? rule = ConflictTargets.KnownModRules.FirstOrDefault(r => r.RuleId == target.TargetId);
            if (rule != null)
            {
                Assert.Equal(rule.PdxModId, target.PdxModId);
                Assert.Equal(rule.AssemblyNames, target.AssemblyNames);
            }
        }
    }

    [Fact]
    public void EvaluatePatchOverlap_NonBlockingPatch_IsInfoWhenActive_AndNoneWhenInactive()
    {
        PatchedMethodTarget demandPatch = ConflictTargets.FindPatchedMethod("Game.Simulation.ResidentialDemandSystem", "OnUpdate")!;

        var ecoOn = new ConflictEvalSettings("ModeA", economyFix: true, demand: true, true, true, true, true, true);
        var ecoOff = new ConflictEvalSettings("ModeA", economyFix: true, demand: false, true, true, true, true, true);

        // 活跃时：非阻断补丁为 Info，阻断/Transpiler 为 Warning
        Assert.Equal(ConflictSeverity.Info, ConflictTargets.EvaluatePatchOverlap(demandPatch, ecoOn, isTranspilerOrBlockingPrefix: false).Severity);
        Assert.Equal(ConflictSeverity.Warning, ConflictTargets.EvaluatePatchOverlap(demandPatch, ecoOn, isTranspilerOrBlockingPrefix: true).Severity);

        // 未挂载时：非阻断补丁直接为 None（不再误标 Mitigated），阻断/Transpiler 记为 Mitigated
        Assert.Equal(ConflictSeverity.None, ConflictTargets.EvaluatePatchOverlap(demandPatch, ecoOff, isTranspilerOrBlockingPrefix: false).Severity);
        Assert.Equal(ConflictSeverity.Mitigated, ConflictTargets.EvaluatePatchOverlap(demandPatch, ecoOff, isTranspilerOrBlockingPrefix: true).Severity);
    }

    [Theory]
    [InlineData("Game.Simulation.BuildingPollutionAddSystem")]
    [InlineData("Game.Simulation.NetPollutionSystem")]
    public void EvaluatePatchOverlap_PollutionWriters_FollowEconomyFixInVanillaMode(string typeName)
    {
        PatchedMethodTarget patch = ConflictTargets.FindPatchedMethod(typeName, "OnUpdate")!;
        Assert.Equal(PatchTargetScope.ExpandedModesOrEconomyFix, patch.Scope);

        // 扩展模式改写地图尺寸，与经济修复总开关无关
        var modeA = new ConflictEvalSettings("ModeA", economyFix: false, false, false, false, false, false, false);
        Assert.Equal(ConflictSeverity.Warning, ConflictTargets.EvaluatePatchOverlap(patch, modeA, isTranspilerOrBlockingPrefix: true).Severity);

        // 原版尺寸：只看总开关，与各经济分组无关，也不提供一键关闭
        var vanillaOn = new ConflictEvalSettings("None", economyFix: true, false, false, false, false, false, false);
        SystemConflictEvaluation on = ConflictTargets.EvaluatePatchOverlap(patch, vanillaOn, isTranspilerOrBlockingPrefix: true);
        Assert.Equal(ConflictSeverity.Warning, on.Severity);
        Assert.Null(on.MitigatingToggleKey);
        Assert.Equal(ConflictSeverity.Info, ConflictTargets.EvaluatePatchOverlap(patch, vanillaOn, isTranspilerOrBlockingPrefix: false).Severity);

        var vanillaOff = new ConflictEvalSettings("None", economyFix: false, true, true, true, true, true, true);
        Assert.Equal(ConflictSeverity.Mitigated, ConflictTargets.EvaluatePatchOverlap(patch, vanillaOff, isTranspilerOrBlockingPrefix: true).Severity);
        Assert.Equal(ConflictSeverity.None, ConflictTargets.EvaluatePatchOverlap(patch, vanillaOff, isTranspilerOrBlockingPrefix: false).Severity);
    }

    [Fact]
    public void FromDictionary_EmptyInput_DefaultsAllSixEconomyGroupsToTrue()
    {
        var settings = ConflictEvalSettings.FromDictionary(new Dictionary<string, object>());

        Assert.Equal("ModeA", settings.ModeName);
        Assert.True(settings.EconomyFix);
        Assert.True(settings.Demand);
        Assert.True(settings.JobSearch);
        Assert.True(settings.HouseholdProperty);
        Assert.True(settings.ResourceBuyer);
        Assert.True(settings.ResidentAI);
        Assert.True(settings.DownstreamAI);
    }

    [Fact]
    public void CellMapReBurstHosts_Include170fAdditions_WithoutDuplicates()
    {
        // 受保护系统与补丁目标均不允许出现重复项
        Assert.Equal(
            ConflictTargets.ProtectedSystems.Length,
            ConflictTargets.ProtectedSystems.Select(s => s.FullTypeName).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(
            ConflictTargets.PatchedMethods.Length,
            ConflictTargets.PatchedMethods
                .Select(m => (m.TargetTypeName, m.MethodName, m.GenericArgumentTypeName))
                .Distinct()
                .Count());

        // 1.7.0f 新增 2 个模拟核心宿主（18 → 20）+ 2 个工具／UI 辅助宿主（9 → 11）
        Assert.Equal(20, ConflictTargets.ProtectedSystems.Count(s => s.Role == ProtectedSystemRole.ExpandedOnlyCellMapCoreHost));
        Assert.Equal(11, ConflictTargets.ProtectedSystems.Count(s => s.Role == ProtectedSystemRole.ExpandedOnlyCellMapAuxHost));

        foreach (string coreHost in new[] { "Game.Simulation.DistrictUpkeepSystem", "Game.Simulation.PollutionSensitivitySystem" })
        {
            ProtectedSystemTarget? target = ConflictTargets.FindProtectedSystem(coreHost);
            Assert.NotNull(target);
            Assert.Equal(ProtectedSystemRole.ExpandedOnlyCellMapCoreHost, target.Role);
            Assert.True(target.CheckStaticEnabledWrite);
        }

        foreach (string auxHost in new[] { "Game.UI.Tooltip.AreaToolTooltipSystem", "Game.UI.InGame.LandValueInfoviewUISystem" })
        {
            ProtectedSystemTarget? target = ConflictTargets.FindProtectedSystem(auxHost);
            Assert.NotNull(target);
            Assert.Equal(ProtectedSystemRole.ExpandedOnlyCellMapAuxHost, target.Role);
            Assert.False(target.CheckStaticEnabledWrite);
        }

        (string TypeName, string MethodName)[] addedPatches =
        [
            ("Game.Simulation.DistrictUpkeepSystem", "OnUpdate"),
            ("Game.Simulation.PollutionSensitivitySystem", "OnUpdate"),
            ("Game.UI.Tooltip.AreaToolTooltipSystem", "OnUpdate"),
            ("Game.UI.InGame.LandValueInfoviewUISystem", "UpdateLandValue"),
        ];
        var modeA = new ConflictEvalSettings("ModeA", economyFix: false, false, false, false, false, false, false);
        var modeNone = new ConflictEvalSettings("None", economyFix: false, false, false, false, false, false, false);

        foreach (var (typeName, methodName) in addedPatches)
        {
            PatchedMethodTarget? patch = ConflictTargets.FindPatchedMethod(typeName, methodName);
            Assert.NotNull(patch);
            Assert.Equal(ConflictTargets.HarmonyOwnerModes, patch.HarmonyOwner);
            Assert.Equal(PatchTargetScope.ExpandedModesOnly, patch.Scope);
            Assert.Equal(ConflictSeverity.Warning, ConflictTargets.EvaluatePatchOverlap(patch, modeA, isTranspilerOrBlockingPrefix: true).Severity);
            Assert.Equal(ConflictSeverity.Info, ConflictTargets.EvaluatePatchOverlap(patch, modeA, isTranspilerOrBlockingPrefix: false).Severity);
            Assert.Equal(ConflictSeverity.None, ConflictTargets.EvaluatePatchOverlap(patch, modeNone, isTranspilerOrBlockingPrefix: true).Severity);
        }
    }
}
