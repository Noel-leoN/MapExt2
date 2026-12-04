// Game.UI.Tooltip.AreaToolTooltipSystem.OnUpdate -> LeisureDistrictUpkeepJob (命名区分防与 DistrictUpkeepSystemRe 撞名)

using Game.Areas;
using Game.Simulation;
using Game.Tools;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;

namespace MapExtPDX.ModeA
{
    [BurstCompile]
    public struct AreaToolLeisureDistrictUpkeepJob : IJob
    {
        [ReadOnly]
        public NativeArray<Entity> m_Entities;

        [ReadOnly]
        public ComponentLookup<LeisureDistrict> m_LeisureDistrictData;

        [ReadOnly]
        public ComponentLookup<Geometry> m_GeometryData;

        [ReadOnly]
        public BufferLookup<Node> m_Nodes;

        [ReadOnly]
        public BufferLookup<Triangle> m_Triangles;

        [ReadOnly]
        public ComponentLookup<Temp> m_TempData;

        [ReadOnly]
        public BufferLookup<DistrictModifier> m_DistrictModifiers;

        [ReadOnly]
        public NativeArray<LandValueCell> m_LandValueMap;

        public float m_UpkeepRate;

        public float m_ReferenceArea;

        public NativeReference<int> m_Upkeep;

        public NativeReference<bool> m_ShowUpkeep;

        public void Execute()
        {
            int num = 0;
            bool value = false;
            for (int i = 0; i < m_Entities.Length; i++)
            {
                Entity entity = m_Entities[i];
                if (m_LeisureDistrictData.HasComponent(entity)
                    && m_GeometryData.TryGetComponent(entity, out var componentData)
                    && m_Nodes.TryGetBuffer(entity, out var bufferData)
                    && m_Triangles.TryGetBuffer(entity, out var bufferData2))
                {
                    Entity entity2 = (m_TempData.TryGetComponent(entity, out var componentData2) && componentData2.m_Original != Entity.Null)
                        ? componentData2.m_Original
                        : entity;
                    num += m_DistrictModifiers.TryGetBuffer(entity2, out var bufferData3)
                        ? XCellMapSystemRe.DistrictUpkeepCalculateLandValueUpkeep(
                            componentData, bufferData, bufferData2, bufferData3,
                            m_LandValueMap, m_UpkeepRate, m_ReferenceArea, out _)
                        : XCellMapSystemRe.DistrictUpkeepCalculateLandValueUpkeep(
                            componentData, bufferData, bufferData2,
                            m_LandValueMap, m_UpkeepRate, m_ReferenceArea, out _);
                    value = true;
                }
            }
            m_Upkeep.Value = num;
            m_ShowUpkeep.Value = value;
        }
    }
}
