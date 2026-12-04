// Game.Simulation.PollutionSensitivitySystem.OnUpdate -> PollutionSensitivityJob

using Game.Areas;
using Game.Buildings;
using Game.Objects;
using Game.Prefabs;
using Game.Simulation;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace MapExtPDX.ModeA
{
    [BurstCompile]
    public struct PollutionSensitivityJob : IJobChunk
    {
        [ReadOnly]
        public EntityTypeHandle m_EntityType;

        [ReadOnly]
        public ComponentTypeHandle<Transform> m_TransformType;

        [ReadOnly]
        public ComponentTypeHandle<PrefabRef> m_PrefabRefType;

        public BufferTypeHandle<Efficiency> m_EfficiencyType;

        [ReadOnly]
        public ComponentLookup<PollutionSensitivityData> m_PollutionSensitivityDatas;

        public OverlayDistrictContext m_OverlayDistrictContext;

        [ReadOnly]
        public NativeArray<NoisePollution> m_NoisePollutionMap;

        [ReadOnly]
        public NativeArray<AirPollution> m_AirPollutionMap;

        [ReadOnly]
        public NativeArray<GroundPollution> m_GroundPollutionMap;

        public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
        {
            NativeArray<Entity> nativeArray = chunk.GetNativeArray(m_EntityType);
            NativeArray<Transform> nativeArray2 = chunk.GetNativeArray(ref m_TransformType);
            NativeArray<PrefabRef> nativeArray3 = chunk.GetNativeArray(ref m_PrefabRefType);
            BufferAccessor<Efficiency> bufferAccessor = chunk.GetBufferAccessor(ref m_EfficiencyType);
            for (int i = 0; i < chunk.Count; i++)
            {
                Entity prefab = nativeArray3[i].m_Prefab;
                if (m_PollutionSensitivityDatas.TryGetComponent(prefab, out var componentData))
                {
                    float3 position = nativeArray2[i].m_Position;
                    DynamicBuffer<Efficiency> buffer = bufferAccessor[i];
                    float noiseThresholdScale = PollutionSensitivitySystem.GetNoiseThresholdScale(nativeArray[i], in m_OverlayDistrictContext);
                    float airThresholdScale = PollutionSensitivitySystem.GetAirThresholdScale(nativeArray[i], in m_OverlayDistrictContext);
                    float groundThresholdScale = PollutionSensitivitySystem.GetGroundThresholdScale(nativeArray[i], in m_OverlayDistrictContext);
                    BuildingUtils.SetEfficiencyFactor(
                        buffer,
                        EfficiencyFactor.NoisePollution,
                        componentData.m_NoisePollution.GetEfficiency(
                            XCellMapSystemRe.NoisePollutionSystemGetPollution(position, m_NoisePollutionMap).m_Pollution,
                            noiseThresholdScale));
                    BuildingUtils.SetEfficiencyFactor(
                        buffer,
                        EfficiencyFactor.AirPollution,
                        componentData.m_AirPollution.GetEfficiency(
                            XCellMapSystemRe.AirPollutionSystemGetPollution(position, m_AirPollutionMap).m_Pollution,
                            airThresholdScale));
                    BuildingUtils.SetEfficiencyFactor(
                        buffer,
                        EfficiencyFactor.GroundPollution,
                        componentData.m_GroundPollution.GetEfficiency(
                            XCellMapSystemRe.GroundPollutionSystemGetPollution(position, m_GroundPollutionMap).m_Pollution,
                            groundThresholdScale));
                }
            }
        }
    }
}
