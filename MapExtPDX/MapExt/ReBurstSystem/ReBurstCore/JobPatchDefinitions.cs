// Copyright (c) 2024 Noel2(Noel-leoN)
// Licensed under the MIT License.

using System.Collections.Generic;
using MapExtPDX.MapExt.Core;

namespace MapExtPDX.MapExt.ReBurstSystem.Core
{
    /// <summary>
    /// 定义单个替换目标的数据结构
    /// </summary>
    public class JobPatchTarget
    {
        public string TargetAssemblyName { get; set; }
        public string TargetTypeName { get; set; }
        public string TargetMethodName { get; set; }
        public string OriginalJobFullName { get; set; }
        public string ReplacementJobFullName { get; set; }
        public string[] MethodParamTypes { get; set; } // 支持重载

        public JobPatchTarget(
            string targetType,
            string targetMethod,
            string[] methodParams,
            string originalJob,
            string replacementJobBaseName,
            string replacementNamespacePattern,
            int currentCoreValueForMode,
            string modeIdentifier,
            string targetAsmHint = null)
        {
            TargetAssemblyName = targetAsmHint;
            TargetTypeName = targetType;
            TargetMethodName = targetMethod;
            MethodParamTypes = methodParams;

            // 自动将 '/' 替换为 '+' 以适应嵌套类反射语法
            OriginalJobFullName = originalJob.Replace('/', '+');

            // 格式化替换目标的命名空间
            string finalReplacementNamespace = replacementNamespacePattern
                .Replace("{MODE_PLACEHOLDER}", modeIdentifier)
                .Replace("{CORE_VALUE_PLACEHOLDER}", currentCoreValueForMode.ToString());

            ReplacementJobFullName = $"{finalReplacementNamespace}.{replacementJobBaseName}".Replace('/', '+');
        }
    }

    /// <summary>
    /// 静态定义所有需要替换的Job列表
    /// </summary>
    public static class JobPatchDefinitions
    {
        // Name Patterns
        private const string PatternCellSystem = "MapExtPDX.Mode{MODE_PLACEHOLDER}";

        // 需求 Job 与污染写入 Job 都与地图尺寸无关，各模式共用 EcoSystems/Shared 中的同一份
        private const string PatternEcoSystem = "MapExtPDX.EcoShared";

        private class BaseJobTargetInfo
        {
            public string TargetType { get; }
            public string TargetMethod { get; }
            public string OriginalJob { get; }
            public string ReplacementJobBaseName { get; }
            public string[] MethodParamTypes { get; }

            public BaseJobTargetInfo(
                string targetType,
                string targetMethod,
                string originalJob,
                string replacementJobBaseName,
                string[] methodParams = null)
            {
                TargetType = targetType;
                TargetMethod = targetMethod;
                OriginalJob = originalJob;
                ReplacementJobBaseName = replacementJobBaseName;
                MethodParamTypes = methodParams;
            }
        }

        // =========================================================================================
        // LIST A: CellMapSystem 相关
        // =========================================================================================
        private static readonly List<BaseJobTargetInfo> CellSystemTargets = new List<BaseJobTargetInfo>
        {
            // ===== CellMapClosed2 =====
            new BaseJobTargetInfo("Game.Simulation.TelecomCoverageSystem", "OnUpdate",
                "Game.Simulation.TelecomCoverageSystem/TelecomCoverageJob", "TelecomCoverageJob"),
            new BaseJobTargetInfo("Game.Tools.TelecomPreviewSystem", "OnUpdate",
                "Game.Simulation.TelecomCoverageSystem/TelecomCoverageJob", "TelecomCoverageJob"),
            new BaseJobTargetInfo("Game.Simulation.WindSystem", "OnUpdate", "Game.Simulation.WindSystem/WindCopyJob",
                "WindCopyJob"),
            new BaseJobTargetInfo("Game.Simulation.WindSimulationSystem", "OnUpdate",
                "Game.Simulation.WindSimulationSystem/UpdateWindVelocityJob", "UpdateWindVelocityJob"),
            new BaseJobTargetInfo("Game.Simulation.WindSimulationSystem", "OnUpdate",
                "Game.Simulation.WindSimulationSystem/UpdatePressureJob", "UpdatePressureJob"),

            // ===== CellMapRef =====
            new BaseJobTargetInfo("Game.UI.Tooltip.AreaToolTooltipSystem", "OnUpdate",
                "Game.UI.Tooltip.AreaToolTooltipSystem/LeisureDistrictUpkeepJob", "AreaToolLeisureDistrictUpkeepJob"),
            new BaseJobTargetInfo("Game.Simulation.AttractionSystem", "OnUpdate",
                "Game.Simulation.AttractionSystem/AttractivenessJob", "AttractivenessJob"),
            new BaseJobTargetInfo("Game.Audio.AudioGroupingSystem", "OnUpdate",
                "Game.Audio.AudioGroupingSystem/AudioGroupingJob", "AudioGroupingJob"),
            new BaseJobTargetInfo("Game.Simulation.CarNavigationSystem+Actions", "OnUpdate",
                "Game.Simulation.CarNavigationSystem/ApplyTrafficAmbienceJob", "ApplyTrafficAmbienceJob"),
            new BaseJobTargetInfo("Game.Simulation.DistrictUpkeepSystem", "OnUpdate",
                "Game.Simulation.DistrictUpkeepSystem/LeisureDistrictUpkeepJob", "LeisureDistrictUpkeepJob"),
            new BaseJobTargetInfo("Game.Simulation.GroundWaterPollutionSystem", "OnUpdate",
                "Game.Simulation.GroundWaterPollutionSystem/PolluteGroundWaterJob", "PolluteGroundWaterJob"),
            new BaseJobTargetInfo("Game.UI.Tooltip.LandValueTooltipSystem", "OnUpdate",
                "Game.UI.Tooltip.LandValueTooltipSystem/LandValueTooltipJob", "LandValueTooltipJob"),
            new BaseJobTargetInfo("Game.Simulation.ObjectPolluteSystem", "OnUpdate",
                "Game.Simulation.ObjectPolluteSystem/ObjectPolluteJob", "ObjectPolluteJob"),
            new BaseJobTargetInfo("Game.Simulation.SpawnableAmbienceSystem", "OnUpdate",
                "Game.Simulation.SpawnableAmbienceSystem/SpawnableAmbienceJob", "SpawnableAmbienceJob"),
            new BaseJobTargetInfo("Game.Simulation.SpawnableAmbienceSystem", "OnUpdate",
                "Game.Simulation.SpawnableAmbienceSystem/EmitterAmbienceJob", "EmitterAmbienceJob"),
            new BaseJobTargetInfo("Game.Simulation.ZoneSpawnSystem", "OnUpdate",
                "Game.Simulation.ZoneSpawnSystem/EvaluateSpawnAreas", "EvaluateSpawnAreas"),

            // ===== CellMapRef2 (CitizenHappiness / 污染与地价 UI / 触发器) =====
            new BaseJobTargetInfo("Game.Simulation.CitizenHappinessSystem", "OnUpdate",
                "Game.Simulation.CitizenHappinessSystem/CitizenHappinessJob", "CitizenHappinessJob"),
            new BaseJobTargetInfo("Game.UI.InGame.AverageHappinessSection", "OnUpdate",
                "Game.UI.InGame.AverageHappinessSection/CountHappinessJob", "CountHappinessJob"),
            new BaseJobTargetInfo("Game.UI.InGame.AverageHappinessSection", "OnUpdate",
                "Game.UI.InGame.AverageHappinessSection/CountDistrictHappinessJob", "CountDistrictHappinessJob"),
            new BaseJobTargetInfo("Game.UI.InGame.LandValueInfoviewUISystem", "UpdateLandValue",
                "Game.UI.InGame.LandValueInfoviewUISystem/CalculateAverageLandValueJob",
                "CalculateAverageLandValueJob"),
            new BaseJobTargetInfo("Game.UI.InGame.PollutionInfoviewUISystem", "PerformUpdate",
                "Game.UI.InGame.PollutionInfoviewUISystem/CalculateAveragePollutionJob",
                "CalculateAveragePollutionJob"),
            new BaseJobTargetInfo("Game.Simulation.PollutionSensitivitySystem", "OnUpdate",
                "Game.Simulation.PollutionSensitivitySystem/PollutionSensitivityJob", "PollutionSensitivityJob"),
            new BaseJobTargetInfo("Game.Simulation.PollutionTriggerSystem", "OnUpdate",
                "Game.Simulation.PollutionTriggerSystem/CalculateAverageAirPollutionJob",
                "CalculateAverageAirPollutionJob"),

            // ===== CellMapSub =====
            new BaseJobTargetInfo("Game.Rendering.NetColorSystem", "OnUpdate",
                "Game.Rendering.NetColorSystem/UpdateEdgeColorsJob", "UpdateEdgeColorsJob"),
            new BaseJobTargetInfo("Game.Tools.ValidationSystem", "OnUpdate",
                "Game.Tools.ValidationSystem/ValidationJob", "ValidationJob"),
            new BaseJobTargetInfo("Game.Simulation.PowerPlantAISystem", "OnUpdate",
                "Game.Simulation.PowerPlantAISystem/PowerPlantTickJob", "PowerPlantTickJob"),
            new BaseJobTargetInfo("Game.Simulation.WaterPumpingStationAISystem", "OnUpdate",
                "Game.Simulation.WaterPumpingStationAISystem/PumpTickJob", "PumpTickJob"),
            new BaseJobTargetInfo("Game.UI.Tooltip.TempWaterPumpingTooltipSystem", "OnUpdate",
                "Game.UI.Tooltip.TempWaterPumpingTooltipSystem/TempJob", "TempJob"),
            new BaseJobTargetInfo("Game.UI.Tooltip.TempWaterPumpingTooltipSystem", "OnUpdate",
                "Game.UI.Tooltip.TempWaterPumpingTooltipSystem/GroundWaterPumpJob", "GroundWaterPumpJob"),
            new BaseJobTargetInfo("Game.UI.Tooltip.TempWaterPumpingTooltipSystem", "OnUpdate",
                "Game.UI.Tooltip.TempWaterPumpingTooltipSystem/GroundWaterReservoirJob", "GroundWaterReservoirJob"),

            // ===== MapTile =====
            new BaseJobTargetInfo("Game.Tools.AreaToolSystem", "UpdateDefinitions",
                "Game.Tools.AreaToolSystem/CreateDefinitionsJob", "CreateDefinitionsJob"),
            new BaseJobTargetInfo("Game.Areas.MapTileSystem", "LegacyGenerateMapTiles",
                "Game.Areas.MapTileSystem/GenerateMapTilesJob", "GenerateMapTilesJob"),

            // ===== WaterRef =====
            new BaseJobTargetInfo("Game.Simulation.FloodCheckSystem", "OnUpdate",
                "Game.Simulation.FloodCheckSystem/FloodCheckJob", "FloodCheckJob"),
            new BaseJobTargetInfo("Game.Simulation.WaterDangerSystem", "OnUpdate",
                "Game.Simulation.WaterDangerSystem/WaterDangerJob", "WaterDangerJob"),
            new BaseJobTargetInfo("Game.Simulation.WaterLevelChangeSystem", "OnUpdate",
                "Game.Simulation.WaterLevelChangeSystem/WaterLevelChangeJob", "WaterLevelChangeJob"),
            new BaseJobTargetInfo("Game.Audio.WeatherAudioSystem", "OnUpdate",
                "Game.Audio.WeatherAudioSystem/WeatherAudioJob", "WeatherAudioJob"),
        };

        // =========================================================================================
        // LIST B: Economy System 相关
        // =========================================================================================
        private static readonly List<BaseJobTargetInfo> EcoSystemTargets = new List<BaseJobTargetInfo>
        {
            new BaseJobTargetInfo("Game.Simulation.ResidentialDemandSystem", "OnUpdate",
                "Game.Simulation.ResidentialDemandSystem/UpdateResidentialDemandJob", "UpdateResidentialDemandJob"),
            new BaseJobTargetInfo("Game.Simulation.IndustrialDemandSystem", "OnUpdate",
                "Game.Simulation.IndustrialDemandSystem/UpdateIndustrialDemandJob", "UpdateIndustrialDemandJob"),
            new BaseJobTargetInfo("Game.Simulation.CommercialDemandSystem", "OnUpdate",
                "Game.Simulation.CommercialDemandSystem/UpdateCommercialDemandJob", "UpdateCommercialDemandJob"),
        };

        // =========================================================================================
        // LIST C: 污染写入（修复原版单格写入量转 short 溢出，见 G1_PollutionWriteJobsRe.cs）
        // =========================================================================================
        // 原版建筑写入 Job 是泛型的，按封闭类型逐个列出，各对应一个非泛型替换体。
        // 封闭类型按反射的标准写法：`1 之后跟 [[类型实参全名, 程序集名]]。
        private static readonly List<BaseJobTargetInfo> PollutionTargets = new List<BaseJobTargetInfo>
        {
            new BaseJobTargetInfo("Game.Simulation.BuildingPollutionAddSystem", "OnUpdate",
                "Game.Simulation.BuildingPollutionAddSystem/ApplyBuildingPollutionJob`1[[Game.Simulation.GroundPollution, Game]]",
                "ApplyBuildingGroundPollutionJob"),
            new BaseJobTargetInfo("Game.Simulation.BuildingPollutionAddSystem", "OnUpdate",
                "Game.Simulation.BuildingPollutionAddSystem/ApplyBuildingPollutionJob`1[[Game.Simulation.AirPollution, Game]]",
                "ApplyBuildingAirPollutionJob"),
            new BaseJobTargetInfo("Game.Simulation.BuildingPollutionAddSystem", "OnUpdate",
                "Game.Simulation.BuildingPollutionAddSystem/ApplyBuildingPollutionJob`1[[Game.Simulation.NoisePollution, Game]]",
                "ApplyBuildingNoisePollutionJob"),
            new BaseJobTargetInfo("Game.Simulation.NetPollutionSystem", "OnUpdate",
                "Game.Simulation.NetPollutionSystem/UpdateNetPollutionJob", "UpdateNetPollutionJob"),
        };

        // =========================================================================================
        // PUBLIC API
        // =========================================================================================

        public static List<JobPatchTarget> GetCellSystemTargets(PatchModeSetting mode)
        {
            // 原版尺寸（ModeE / None）不替换任何 CellMap 相关 Job：CellMap 尺寸与原版一致，
            // 原版 Job 本身就是正确实现。
            //
            // 此守卫留在本方法内，不要改成在 GenerateConcreteTargets 里比较 pattern 字符串：
            // 两个 pattern 曾经字面值相同，按值比较会连带挡掉 ModeE 的需求 Job 替换，且没有任何日志。
            if (mode == PatchModeSetting.None)
                return new List<JobPatchTarget>();

            return GenerateConcreteTargets(CellSystemTargets, mode, PatternCellSystem);
        }

        public static List<JobPatchTarget> GetEcoSystemTargets(PatchModeSetting mode)
        {
            // PatternEcoSystem 不含占位符，mode 已不影响替换 Job 的全名；保留参数是为了不改调用方
            return GenerateConcreteTargets(EcoSystemTargets, mode, PatternEcoSystem);
        }

        /// <summary>污染写入 Job：各模式（含原版尺寸）都要替换，溢出是原版缺陷、与地图尺寸无关。</summary>
        public static List<JobPatchTarget> GetPollutionTargets(PatchModeSetting mode)
        {
            return GenerateConcreteTargets(PollutionTargets, mode, PatternEcoSystem);
        }

        private static List<JobPatchTarget> GenerateConcreteTargets(List<BaseJobTargetInfo> baseList,
            PatchModeSetting mode, string pattern)
        {
            var results = new List<JobPatchTarget>();

            int coreValue = PatchManager.CurrentCoreValue;
            string modeIdentifier = GetModeIdentifier(mode);

            // Mod.Info($"[Core] Generating targets for {mode} ({modeIdentifier}). Pattern: {pattern}");

            foreach (var baseInfo in baseList)
            {
                results.Add(new JobPatchTarget(
                    baseInfo.TargetType,
                    baseInfo.TargetMethod,
                    baseInfo.MethodParamTypes,
                    baseInfo.OriginalJob,
                    baseInfo.ReplacementJobBaseName,
                    pattern,
                    coreValue,
                    modeIdentifier
                ));
            }

            return results;
        }

        private static string GetModeIdentifier(PatchModeSetting mode)
        {
            switch (mode)
            {
                case PatchModeSetting.ModeA: return "A";
                case PatchModeSetting.ModeB: return "B";
                case PatchModeSetting.ModeC: return "C";
                case PatchModeSetting.ModeD: return "D";
                case PatchModeSetting.None: return "E"; // E for Eco-Only / None
                default: return "A";
            }
        }
    }
}

