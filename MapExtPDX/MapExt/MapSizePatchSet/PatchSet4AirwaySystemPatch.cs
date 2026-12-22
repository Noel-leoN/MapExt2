// Copyright (c) 2024 Noel2(Noel-leoN)
// Licensed under the MIT License.
// See LICENSE in the project root for full license information.
// When using this part of the code, please clearly credit MapExt2 and the author.

using Colossal.Serialization.Entities;
using Game.Net;
using Game.Serialization;
using Game.Simulation;
using HarmonyLib;
using MapExtPDX.MapExt.Core;
using System;
using System.Reflection;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace MapExtPDX.MapExt.MapSizePatchSet
{
    [HarmonyPatch]
    [HarmonyPatch(typeof(AirwaySystem))]
    public static class AirwaySystem_OnUpdate_Patch
    {
        private const string Tag = nameof(AirwaySystem_OnUpdate_Patch);

        #region Reflection Fields

        // AirwaySystem 实例字段
        private static readonly FieldInfo m_AirwayDataField = AccessTools.Field(typeof(AirwaySystem), "m_AirwayData");
        private static readonly FieldInfo m_LoadGameSystemField = AccessTools.Field(typeof(AirwaySystem), "m_LoadGameSystem");
        private static readonly FieldInfo m_TerrainSystemField = AccessTools.Field(typeof(AirwaySystem), "m_TerrainSystem");
        private static readonly FieldInfo m_WaterSystemField = AccessTools.Field(typeof(AirwaySystem), "m_WaterSystem");
        private static readonly FieldInfo m_OldConnectionQueryField = AccessTools.Field(typeof(AirwaySystem), "m_OldConnectionQuery");

        // AirwayData 属性（helicopterMap/airplaneMap 均为 { get; private set; }）
        private static readonly PropertyInfo m_HelicopterMapProperty = AccessTools.Property(typeof(AirwayHelpers.AirwayData), "helicopterMap");
        private static readonly PropertyInfo m_AirplaneMapProperty = AccessTools.Property(typeof(AirwayHelpers.AirwayData), "airplaneMap");

        // AirwayMap 唯一需要修改的字段
        private static readonly FieldInfo m_CellSizeField = AccessTools.Field(typeof(AirwayHelpers.AirwayMap), "m_CellSize");

        // SystemBase.Dependency 属性
        private static readonly PropertyInfo DependencyProperty = AccessTools.Property(typeof(SystemBase), "Dependency");

        #endregion

        // AirwaySystem 只登记在 Deserialize 阶段，每次加载恰好更新一次，因此不需要"本会话已执行"之类的锁。
        // 读档只恢复航路实体：DeserializeJob 拿到的是 AirwayMap 的副本，存档里的格距不会写回系统，
        // 所以格距已经正确不代表曲线正确（转换存档的曲线仍按旧尺寸），每次读档都要重算。

        // === Prefix: 原版逻辑运行前改好格距，原版新建航路时直接用扩展尺寸 ===
        [HarmonyPatch(typeof(AirwaySystem), "OnUpdate")]
        [HarmonyPrefix]
        public static void Prefix(AirwaySystem __instance, out bool __state)
        {
            // __state：Postfix 是否需要重算曲线。这里出错则保持 false，避免拿原版格距重算、改坏存档里正确的曲线
            __state = false;
            try
            {
                var loadGameSystem = (LoadGameSystem)m_LoadGameSystemField.GetValue(__instance);
                var purpose = loadGameSystem.context.purpose;

                // 仅在实际游戏/地图编辑器会话中修改航路
                if (purpose != Purpose.NewGame && purpose != Purpose.LoadGame &&
                    purpose != Purpose.NewMap && purpose != Purpose.LoadMap)
                    return;

                ApplyCellSize(__instance);

                // 与原版 OnUpdate 的条件一致：开新城且没有旧航路时由原版新建，曲线已按扩展尺寸生成
                bool vanillaCreates = purpose == Purpose.NewGame && m_OldConnectionQueryField != null &&
                                      ((EntityQuery)m_OldConnectionQueryField.GetValue(__instance)).IsEmptyIgnoreFilter;

                // 新建地图没有航路，不必重算
                __state = purpose != Purpose.NewMap && !vanillaCreates;
                if (vanillaCreates)
                    ModLog.Ok(Tag, $"新建航路：由原版按直升机格距 {TargetHeliCellSize:F2}、飞机格距 {TargetHeliCellSize * 2f:F2} 生成");
            }
            catch (Exception e)
            {
                ModLog.Error(Tag, e, "Error in AirwaySystem OnUpdate Prefix!");
            }
        }

        // === Postfix: 按扩展尺寸重算已有航路的 Curve ===
        [HarmonyPatch(typeof(AirwaySystem), "OnUpdate")]
        [HarmonyPostfix]
        public static void Postfix(AirwaySystem __instance, bool __state)
        {
            if (!__state) return;

            try
            {
                var terrainSystem = (TerrainSystem)m_TerrainSystemField.GetValue(__instance);
                var waterSystem = (WaterSystem)m_WaterSystemField.GetValue(__instance);

                // 取到的是修改格距后的 map（NativeArray 引用共享同一块内存）
                AirwayHelpers.AirwayData airwayData = __instance.GetAirwayData();

                var updateCurvesJob = new UpdateAirwayCurvesJob
                {
                    m_HelicopterMap = airwayData.helicopterMap,
                    m_AirplaneMap = airwayData.airplaneMap,
                    m_TerrainHeightData = terrainSystem.GetHeightData(true),
                    m_WaterSurfaceData = waterSystem.GetSurfaceData(out var waterDep),
                    m_CurveData = __instance.GetComponentLookup<Curve>(false)
                };

                // 组合依赖 → 调度 → 注册 reader → 设置系统 Dependency
                JobHandle currentDep = (JobHandle)DependencyProperty.GetValue(__instance);
                JobHandle jobHandle = updateCurvesJob.Schedule(JobHandle.CombineDependencies(currentDep, waterDep));

                terrainSystem.AddCPUHeightReader(jobHandle);
                waterSystem.AddSurfaceReader(jobHandle);
                DependencyProperty.SetValue(__instance, jobHandle);

                ModLog.Swap(Tag, $"已按直升机格距 {TargetHeliCellSize:F2}、飞机格距 {TargetHeliCellSize * 2f:F2} 重算航路曲线（Curves job scheduled）");
            }
            catch (Exception e)
            {
                ModLog.Error(Tag, e, "Critical error in AirwaySystem OnUpdate Postfix!");
            }
        }

        /// <summary>本模式的直升机航路格距；飞机航路是它的两倍。</summary>
        private static float TargetHeliCellSize => 14336f * PatchManager.CurrentCoreValue / 29f;

        /// <summary>把两张航路网格的格距原地改成扩展尺寸，已经一致则不动。</summary>
        private static void ApplyCellSize(AirwaySystem airwaySystem)
        {
            // AirwayMap 是 struct，通过 boxed object 修改后写回
            object airwayDataBox = m_AirwayDataField.GetValue(airwaySystem);
            object heliMapBox = m_HelicopterMapProperty.GetValue(airwayDataBox);
            if (Mathf.Approximately((float)m_CellSizeField.GetValue(heliMapBox), TargetHeliCellSize)) return;

            m_CellSizeField.SetValue(heliMapBox, TargetHeliCellSize);
            m_HelicopterMapProperty.SetValue(airwayDataBox, heliMapBox);

            object airplaneMapBox = m_AirplaneMapProperty.GetValue(airwayDataBox);
            m_CellSizeField.SetValue(airplaneMapBox, TargetHeliCellSize * 2f);
            m_AirplaneMapProperty.SetValue(airwayDataBox, airplaneMapBox);

            m_AirwayDataField.SetValue(airwaySystem, airwayDataBox);
        }

        // A lightweight job that ONLY updates the Curve component of existing entities.
        [BurstCompile]
        private struct UpdateAirwayCurvesJob : IJob
        {
            [ReadOnly] public AirwayHelpers.AirwayMap m_HelicopterMap;
            [ReadOnly] public AirwayHelpers.AirwayMap m_AirplaneMap;
            [ReadOnly] public TerrainHeightData m_TerrainHeightData;
            [ReadOnly] public WaterSurfaceData<SurfaceWater> m_WaterSurfaceData;

            [NativeDisableParallelForRestriction] public ComponentLookup<Curve> m_CurveData;

            public void Execute()
            {
                // Update all helicopter lanes
                for (int i = 0; i < m_HelicopterMap.entities.Length; i++)
                {
                    UpdateLane(i, m_HelicopterMap);
                }

                // Update all airplane lanes
                for (int i = 0; i < m_AirplaneMap.entities.Length; i++)
                {
                    UpdateLane(i, m_AirplaneMap);
                }
            }

            private void UpdateLane(int entityIndex, AirwayHelpers.AirwayMap map)
            {
                Entity entity = map.entities[entityIndex];
                if (entity == Entity.Null || !m_CurveData.HasComponent(entity))
                {
                    return;
                }

                AirwayHelpers.LaneDirection direction;
                int2 cellIndex = map.GetCellIndex(entityIndex, out direction);

                int2 startNode, endNode;
                switch (direction)
                {
                    case AirwayHelpers.LaneDirection.HorizontalZ:
                        startNode = cellIndex;
                        endNode = new int2(cellIndex.x, cellIndex.y + 1);
                        break;
                    case AirwayHelpers.LaneDirection.HorizontalX:
                        startNode = cellIndex;
                        endNode = new int2(cellIndex.x + 1, cellIndex.y);
                        break;
                    case AirwayHelpers.LaneDirection.Diagonal:
                        startNode = cellIndex;
                        endNode = cellIndex + 1;
                        break;
                    case AirwayHelpers.LaneDirection.DiagonalCross:
                        startNode = new int2(cellIndex.x + 1, cellIndex.y);
                        endNode = new int2(cellIndex.x, cellIndex.y + 1);
                        break;
                    default:
                        return; // Should not happen
                }

                float3 nodePosition = map.GetNodePosition(startNode);
                float3 nodePosition2 = map.GetNodePosition(endNode);
                nodePosition.y +=
                    WaterUtils.SampleHeight(ref m_WaterSurfaceData, ref m_TerrainHeightData, nodePosition);
                nodePosition2.y +=
                    WaterUtils.SampleHeight(ref m_WaterSurfaceData, ref m_TerrainHeightData, nodePosition2);

                Curve value2 = default(Curve);
                value2.m_Bezier = NetUtils.StraightCurve(nodePosition, nodePosition2);
                value2.m_Length = math.distance(value2.m_Bezier.a, value2.m_Bezier.d);

                m_CurveData[entity] = value2;
            }
        }
    }
}
