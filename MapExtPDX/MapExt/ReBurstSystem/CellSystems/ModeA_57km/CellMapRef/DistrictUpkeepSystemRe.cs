// Game.Simulation.DistrictUpkeepSystem.OnUpdate -> LeisureDistrictUpkeepJob

using Game.Areas;
using Game.Simulation;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;

namespace MapExtPDX.ModeA
{
    [BurstCompile]
    public struct LeisureDistrictUpkeepJob : IJobChunk
    {
        [ReadOnly]
        public ComponentTypeHandle<Geometry> m_GeometryType;

        [ReadOnly]
        public BufferTypeHandle<Node> m_NodeType;

        [ReadOnly]
        public BufferTypeHandle<Triangle> m_TriangleType;

        [ReadOnly]
        public BufferTypeHandle<DistrictModifier> m_DistrictModifierType;

        [ReadOnly]
        public NativeArray<LandValueCell> m_LandValueMap;

        public float m_UpkeepRate;

        public float m_ReferenceArea;

        public ComponentTypeHandle<LeisureDistrictEconomy> m_EconomyType;

        public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
        {
            NativeArray<Geometry> nativeArray = chunk.GetNativeArray(ref m_GeometryType);
            BufferAccessor<Node> bufferAccessor = chunk.GetBufferAccessor(ref m_NodeType);
            BufferAccessor<Triangle> bufferAccessor2 = chunk.GetBufferAccessor(ref m_TriangleType);
            BufferAccessor<DistrictModifier> bufferAccessor3 = chunk.GetBufferAccessor(ref m_DistrictModifierType);
            NativeArray<LeisureDistrictEconomy> nativeArray2 = chunk.GetNativeArray(ref m_EconomyType);
            for (int i = 0; i < chunk.Count; i++)
            {
                LeisureDistrictEconomy value = nativeArray2[i];
                value.m_LandValueUpkeep = XCellMapSystemRe.DistrictUpkeepCalculateLandValueUpkeep(
                    nativeArray[i],
                    bufferAccessor[i],
                    bufferAccessor2[i],
                    bufferAccessor3[i],
                    m_LandValueMap,
                    m_UpkeepRate,
                    m_ReferenceArea,
                    out _);
                nativeArray2[i] = value;
            }
        }
    }
}
