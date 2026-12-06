// Game.UI.InGame.LandValueInfoviewUISystem.UpdateLandValue -> CalculateAverageLandValueJob

using Game.Simulation;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace MapExtPDX.ModeA
{
    [BurstCompile]
    public struct CalculateAverageLandValueJob : IJob
    {
        [ReadOnly]
        public NativeArray<LandValueCell> m_LandValueMap;

        [ReadOnly]
        public NativeArray<float4> m_OwnedTileBounds;

        // 保留原位以对齐原版 Job 布局；Game.UI.InGame 不在 PatchSet3 白名单内，原版传入值为 128，Execute 内直接使用当前模式常量
        public int m_TextureSize;

        public NativeArray<float> m_Results;

        public void Execute()
        {
            float num = 0f;
            int num2 = 0;
            for (int i = 0; i < m_LandValueMap.Length; i++)
            {
                float3 cellCenter = XCellMapSystemRe.GetCellCenter(i, XCellMapSystemRe.LandValueSystemkTextureSize);
                if (InOwnedTile(cellCenter.x, cellCenter.z))
                {
                    num += m_LandValueMap[i].m_LandValue;
                    num2++;
                }
            }
            m_Results[0] = num;
            m_Results[1] = num2;
        }

        private bool InOwnedTile(float x, float z)
        {
            for (int i = 0; i < m_OwnedTileBounds.Length; i++)
            {
                float4 float5 = m_OwnedTileBounds[i];
                if (x >= float5.x && x <= float5.z && z >= float5.y && z <= float5.w)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
