using Game.Simulation;
// Keep the current native attraction algorithm; only map sampling is redirected.
using System.Runtime.CompilerServices;
using Game.Areas;
using Game.Buildings;
using Game.Citizens;
using Game.Common;
using Game.Objects;
using Game.Prefabs;
using Game.Tools;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using Unity.Entities.Internal;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Scripting;
using MapExtPDX.MapExt.Core;

namespace MapExtPDX.ModeA
{
    [BurstCompile]
    public struct AttractivenessJob : IJobChunk
    {
        public ComponentTypeHandle<AttractivenessProvider> m_AttractivenessType;

        [ReadOnly]
        public EntityTypeHandle m_EntityType;

        [ReadOnly]
        public SharedComponentTypeHandle<UpdateFrame> m_UpdateFrameType;

        [ReadOnly]
        public ComponentTypeHandle<PrefabRef> m_PrefabType;

        [ReadOnly]
        public BufferTypeHandle<Efficiency> m_EfficiencyType;

        [ReadOnly]
        public ComponentTypeHandle<PlaceableZoned> m_PlaceableZonedType;

        [ReadOnly]
        public BufferTypeHandle<InstalledUpgrade> m_InstalledUpgradeType;

        [ReadOnly]
        public ComponentTypeHandle<Game.Objects.Transform> m_TransformType;

        [ReadOnly]
        public ComponentLookup<AttractionData> m_AttractionDatas;

        [ReadOnly]
        public ComponentLookup<PrefabRef> m_PrefabRefData;

        public OverlayDistrictContext m_OverlayDistrictContext;

        [ReadOnly]
        public ComponentLookup<LeisureProviderData> m_LeisureProviderDatas;

        [ReadOnly]
        public ComponentLookup<LeisureProfileData> m_LeisureProfileDatas;

        [ReadOnly]
        public CellMapData<TerrainAttractiveness> m_TerrainMap;

        [ReadOnly]
        public TerrainHeightData m_HeightData;

        public AttractivenessParameterData m_Parameters;

        public LeisureConfigData m_LeisureConfig;

        public uint m_UpdateFrameIndex;

        public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
        {
            if (chunk.GetSharedComponent(m_UpdateFrameType).m_Index != m_UpdateFrameIndex)
            {
                return;
            }
            NativeArray<Entity> nativeArray = chunk.GetNativeArray(m_EntityType);
            NativeArray<PrefabRef> nativeArray2 = chunk.GetNativeArray(ref m_PrefabType);
            NativeArray<AttractivenessProvider> nativeArray3 = chunk.GetNativeArray(ref m_AttractivenessType);
            BufferAccessor<Efficiency> bufferAccessor = chunk.GetBufferAccessor(ref m_EfficiencyType);
            NativeArray<Game.Objects.Transform> nativeArray4 = chunk.GetNativeArray(ref m_TransformType);
            BufferAccessor<InstalledUpgrade> bufferAccessor2 = chunk.GetBufferAccessor(ref m_InstalledUpgradeType);
            bool flag = chunk.Has(ref m_PlaceableZonedType);
            for (int i = 0; i < chunk.Count; i++)
            {
                Entity prefab = nativeArray2[i].m_Prefab;
                AttractionData data = default(AttractionData);
                if (m_AttractionDatas.HasComponent(prefab))
                {
                    data = m_AttractionDatas[prefab];
                }
                if (bufferAccessor2.Length != 0)
                {
                    UpgradeUtils.CombineStats(ref data, bufferAccessor2[i], ref m_PrefabRefData, ref m_AttractionDatas);
                }
                DynamicBuffer<InstalledUpgrade> installedUpgrades = ((bufferAccessor2.Length != 0) ? bufferAccessor2[i] : default(DynamicBuffer<InstalledUpgrade>));
                float num = AttractionSystem.GetTransferredAttractiveness(nativeArray[i], prefab, data.m_Attractiveness, installedUpgrades, in m_OverlayDistrictContext, ref m_PrefabRefData, ref m_LeisureProviderDatas, ref m_LeisureProfileDatas, in m_LeisureConfig);
                if (!flag)
                {
                    num *= BuildingUtils.GetEfficiency(bufferAccessor, i);
                }
                if (chunk.Has(ref m_TransformType))
                {
                    float3 position = nativeArray4[i].m_Position;
                    num *= 1f + 0.01f * XCellMapSystemRe.TerrainAttractivenessSystemEvaluateAttractiveness(position, m_TerrainMap, m_HeightData, m_Parameters, default(NativeArray<int>));
                }
                float value = 1f;
                OverlayDistrictUtils.ApplyModifier(ref value, nativeArray[i], DistrictModifierType.TouristAttractiveness, in m_OverlayDistrictContext);
                num *= value;
                AttractivenessProvider value2 = new AttractivenessProvider
                {
                    m_Attractiveness = Mathf.RoundToInt(num)
                };
                nativeArray3[i] = value2;
            }
        }

        void IJobChunk.Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
        {
            Execute(in chunk, unfilteredChunkIndex, useEnabledMask, in chunkEnabledMask);
        }
    }
}
