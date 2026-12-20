// Copyright (c) 2024 Noel2(Noel-leoN)
// Licensed under the MIT License.
// See LICENSE in the project root for full license information.
// When using this part of the code, please clearly credit MapExt2 and the author.

using Game;
using MapExtPDX.MapExt.Core;
using MapExtPDX.MapExt.ReBurstSystem.Core;

namespace MapExtPDX.ModeA
{
    /// <summary>
    /// 本扩展模式的替换声明：在 ModeA 编写，建置时由 ModeSources.Generate.ps1 生成到 B/C/D（类型名不加限定，在各模式命名空间内解析）。
    ///
    /// <para><b>锚定与更新次序</b>：锚定声明按 <c>Vanilla[0]</c> 在原版 <c>SystemOrder</c> 中的原位排序并自动继承同 interval
    /// 原版的 <c>m_Offset</c>；声明顺序仅决定同锚点或无锚点声明的相对次序。每条声明自带它取代的原版系统，
    /// 注册、读档重新禁用与诊断共用这份清单。</para>
    /// </summary>
    public static class ModeSystems
    {
        // === Public API ===

        #region Public API

        /// <summary>按本会话的生效配置登记本模式的替换声明。</summary>
        public static void Declare(ReplacementRegistrar r, AppliedConfig c)
        {
            const string cellMap = ReplacementRegistrar.GroupCellMap;
            const string household = AppliedConfig.GroupHouseholdProperty;
            const SystemUpdatePhase sim = SystemUpdatePhase.GameSimulation;

            // === CellMapSystem<T> 替换 ===
            r.Replace<AirPollutionSystemMod, Game.Simulation.AirPollutionSystem>(cellMap)
                .At(sim).WithPatches(typeof(AirPollutionSystemMod.Patches));
            r.Replace<AvailabilityInfoToGridSystemMod, Game.Simulation.AvailabilityInfoToGridSystem>(cellMap)
                .At(sim).WithPatches(typeof(AvailabilityInfoToGridSystemMod.Patches));
            r.Replace<GroundPollutionSystemMod, Game.Simulation.GroundPollutionSystem>(cellMap)
                .At(sim).WithPatches(typeof(GroundPollutionSystemMod.Patches));
            r.Replace<GroundWaterSystemMod, Game.Simulation.GroundWaterSystem>(cellMap)
                .At(sim).WithPatches(typeof(GroundWaterSystemMod.Patches));
            r.Replace<NaturalResourceSystemMod, Game.Simulation.NaturalResourceSystem>(cellMap)
                .At(sim).At(SystemUpdatePhase.EditorSimulation).WithPostDeserialize()
                .WithPatches(typeof(NaturalResourceSystemMod.Patches));
            r.Replace<NoisePollutionSystemMod, Game.Simulation.NoisePollutionSystem>(cellMap)
                .At(sim).WithPatches(typeof(NoisePollutionSystemMod.Patches));
            r.Replace<PopulationToGridSystemMod, Game.Simulation.PopulationToGridSystem>(cellMap)
                .At(sim).WithPatches(typeof(PopulationToGridSystemMod.Patches));
            // 原版未注册 GameSimulation（无下游消费者），只保留 Deserialize＋补丁以确保 CellMap 扩容
            r.Replace<SoilWaterSystemMod, Game.Simulation.SoilWaterSystem>(cellMap)
                .WithPostDeserialize().WithPatches(typeof(SoilWaterSystemMod.Patches));
            r.Replace<TerrainAttractivenessSystemMod, Game.Simulation.TerrainAttractivenessSystem>(cellMap)
                .At(sim).WithPatches(typeof(TerrainAttractivenessSystemMod.Patches));
            r.Replace<TrafficAmbienceSystemMod, Game.Simulation.TrafficAmbienceSystem>(cellMap)
                .At(sim).WithPatches(typeof(TrafficAmbienceSystemMod.Patches));
            r.Replace<ZoneAmbienceSystemMod, Game.Simulation.ZoneAmbienceSystem>(cellMap)
                .At(sim).WithPatches(typeof(ZoneAmbienceSystemMod.Patches));
            r.Replace<LandValueSystemMod, Game.Simulation.LandValueSystem>(cellMap)
                .At(sim).WithPatches(typeof(LandValueSystemMod.Patches));

            // === 找房与租金（C1/D1）===
            if (c.EconomyFix && c.HouseholdProperty)
            {
                // FindTargets 补丁先于两个系统注册，保持原有顺序
                r.Replace<HouseholdFindPropertySystemMod, Game.Simulation.HouseholdFindPropertySystem>(household)
                    .WithPatches(typeof(PathfindSetupSystem_FindTargets_Patch)).At(sim);
                r.Replace<RentAdjustSystemMod, Game.Simulation.RentAdjustSystem>(household)
                    .At(sim);
            }
            else
            {
                // CellOnly：经济总开关或找房组关闭时只修正 CellMap 尺寸。
                // 声明自带原版禁用，防止原版与 CellOnly 同时运行
                r.Replace<HouseholdFindPropertySystemMod_CellOnly, Game.Simulation.HouseholdFindPropertySystem>(cellMap)
                    .At(sim);
                r.Replace<RentAdjustSystemMod_CellOnly, Game.Simulation.RentAdjustSystem>(cellMap)
                    .At(sim);
                // 找房寻路 Setup：原版 SetupFindHomeJob 按原版尺寸采样污染图，改由尺寸正确的副本接管。
                // 完整版的 FindHome 由上面 C1 的 FindTargets 补丁接管，两者按配置二选一；本条不注册系统，不影响更新次序
                r.FindTargetsHandler(cellMap, Game.Pathfind.SetupTargetType.FindHome, new FindHomeHandler_CellOnly());
            }

            // === 需求 Job 置换 ===
            if (c.EconomyFix && c.Demand)
                r.DemandJobs(JobPatchDefinitions.GetEcoSystemTargets(c.Mode));
        }

        #endregion
    }
}
