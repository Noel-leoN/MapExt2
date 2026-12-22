// Copyright (c) 2024 Noel2(Noel-leoN)
// Licensed under the MIT License.

using Colossal.Collections;
using Colossal.Mathematics;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
#if DEBUG
using System.Collections.Generic;
using System.Threading;
#endif

namespace MapExtPDX.EcoShared
{
    // === 污染写入溢出修复 ===
    // 原版两处把单格写入量直接强转 short：
    //   建筑 BuildingPollutionAddSystem.ApplyBuildingPollutionJob<T>（地面、空气、噪音共用）；
    //   道路 NetPollutionSystem.UpdateNetPollutionJob（空气、噪音）。
    // 单次写入超过 32767 时绕成负数，把该格污染压成负值；负噪音在幸福度里变成加分，还会抬高地价
    // （1.7.0f 实测：None 与 ModeA 的噪音图都出现约 -5000）。
    //
    // 本文件照抄原版的写入 Job，只在落格前把写入量封顶为 32767。各污染格的 Add 累加后本来就封顶 32767，
    // 所以结果等于不溢出时应得的值；没有超过 32767 的写入与原版相同。
    // 两个原版系统照常运行：Job 由 JobPatchDefinitions.PollutionTargets 经 Transpiler 换入，
    // 各模式（含原版尺寸）共用，随经济修复总开关启用。
    // 游戏版本升级时逐字段、逐句对照原版；官方修好溢出后整个文件可以退役。

    // === 建筑写入 Job ===

    #region Jobs

    /// <summary>
    /// 建筑排放队列的一项，对应原版私有结构 <c>BuildingPollutionAddSystem.PollutionItem</c>。
    /// 队列由原版系统创建和填充，字段名、类型与顺序必须与原版一致。
    /// </summary>
    public struct BuildingPollutionItem
    {
        public int amount;
        public float2 position;
    }

    /// <summary>替换原版 <c>ApplyBuildingPollutionJob&lt;GroundPollution&gt;</c>。</summary>
    [BurstCompile]
    public struct ApplyBuildingGroundPollutionJob : IJob
    {
        // ⚠️ 字段布局约束（三个建筑写入 Job 相同）：原版 OnUpdate 填写字段、Transpiler 按字段名改写，
        // 字段的名称、类型、顺序与数量都必须和原版 ApplyBuildingPollutionJob<T> 逐一对齐，不可增删；
        // 错位时编译不报错，只在启动时报“注册失败”并退回原版 Job。游戏版本升级时须复核。
        public NativeArray<GroundPollution> m_PollutionMap;
        public NativeQueue<BuildingPollutionItem> m_PollutionQueue;
        public int m_MapSize;
        public int m_TextureSize;
        public float m_MaxRadiusSq;
        public float m_Radius;
        public float m_Multiplier;
        [ReadOnly] public NativeArray<float> m_DistanceWeightCache;
        public PollutionParameterData m_PollutionParameters;

        public void Execute()
        {
            BuildingPollutionWriter.Execute(m_PollutionMap, m_PollutionQueue, m_MapSize, m_TextureSize, m_MaxRadiusSq,
                m_Radius, m_Multiplier, m_DistanceWeightCache, PollutionWritePath.BuildingGround);
        }
    }

    /// <summary>替换原版 <c>ApplyBuildingPollutionJob&lt;AirPollution&gt;</c>。</summary>
    [BurstCompile]
    public struct ApplyBuildingAirPollutionJob : IJob
    {
        // ⚠️ 字段布局约束见 ApplyBuildingGroundPollutionJob
        public NativeArray<AirPollution> m_PollutionMap;
        public NativeQueue<BuildingPollutionItem> m_PollutionQueue;
        public int m_MapSize;
        public int m_TextureSize;
        public float m_MaxRadiusSq;
        public float m_Radius;
        public float m_Multiplier;
        [ReadOnly] public NativeArray<float> m_DistanceWeightCache;
        public PollutionParameterData m_PollutionParameters;

        public void Execute()
        {
            BuildingPollutionWriter.Execute(m_PollutionMap, m_PollutionQueue, m_MapSize, m_TextureSize, m_MaxRadiusSq,
                m_Radius, m_Multiplier, m_DistanceWeightCache, PollutionWritePath.BuildingAir);
        }
    }

    /// <summary>替换原版 <c>ApplyBuildingPollutionJob&lt;NoisePollution&gt;</c>。</summary>
    [BurstCompile]
    public struct ApplyBuildingNoisePollutionJob : IJob
    {
        // ⚠️ 字段布局约束见 ApplyBuildingGroundPollutionJob
        public NativeArray<NoisePollution> m_PollutionMap;
        public NativeQueue<BuildingPollutionItem> m_PollutionQueue;
        public int m_MapSize;
        public int m_TextureSize;
        public float m_MaxRadiusSq;
        public float m_Radius;
        public float m_Multiplier;
        [ReadOnly] public NativeArray<float> m_DistanceWeightCache;
        public PollutionParameterData m_PollutionParameters;

        public void Execute()
        {
            BuildingPollutionWriter.Execute(m_PollutionMap, m_PollutionQueue, m_MapSize, m_TextureSize, m_MaxRadiusSq,
                m_Radius, m_Multiplier, m_DistanceWeightCache, PollutionWritePath.BuildingNoise);
        }
    }

    // === 道路写入 Job ===

    /// <summary>
    /// 替换原版 <c>NetPollutionSystem.UpdateNetPollutionJob</c>：累计各路段与节点的车流污染，写入空气图与噪音图。
    /// 与原版的唯一差别：写入量全程用 int 传递，到 <see cref="AddAirPollution"/> 与 <see cref="AddNoiseSingle"/>
    /// 落格时才封顶转 short；原版在传递途中就转 short，超过 32767 会绕成负数。
    /// </summary>
    [BurstCompile]
    public struct UpdateNetPollutionJob : IJobChunk
    {
        // ⚠️ 字段布局约束：原版 OnUpdate 填写字段、Transpiler 按字段名改写，
        // 字段的名称、类型、顺序与数量都必须和原版 NetPollutionSystem.UpdateNetPollutionJob 逐一对齐，不可增删。
        // 错位时编译不报错，只在启动时报“注册失败”并退回原版 Job。游戏版本升级时须复核。
        [ReadOnly] public EntityTypeHandle m_EntityType;
        [ReadOnly] public ComponentTypeHandle<Node> m_NodeType;
        [ReadOnly] public ComponentTypeHandle<Curve> m_CurveType;
        [ReadOnly] public ComponentTypeHandle<Upgraded> m_UpgradedType;
        [ReadOnly] public ComponentTypeHandle<Elevation> m_ElevationType;
        [ReadOnly] public ComponentTypeHandle<Composition> m_CompositionType;
        [ReadOnly] public ComponentTypeHandle<PrefabRef> m_PrefabRefType;
        [ReadOnly] public BufferTypeHandle<ConnectedEdge> m_ConnectedEdgeType;
        public ComponentTypeHandle<Game.Net.Pollution> m_PollutionType;
        [ReadOnly] public ComponentLookup<Edge> m_EdgeData;
        [ReadOnly] public ComponentLookup<Upgraded> m_UpgradedData;
        [ReadOnly] public ComponentLookup<Composition> m_CompositionData;
        [ReadOnly] public ComponentLookup<NetPollutionData> m_NetPollutionData;
        [ReadOnly] public ComponentLookup<NetCompositionData> m_NetCompositionData;
        public int m_MapSize;
        public int m_AirPollutionTextureSize;
        public int m_NoisePollutionTextureSize;
        public NativeArray<AirPollution> m_AirPollutionMap;
        public NativeArray<NoisePollution> m_NoisePollutionMap;
        [ReadOnly] public PollutionParameterData m_PollutionParameters;

        public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
        {
#if DEBUG
            PollutionClampStats.CountExecution(PollutionWritePath.RoadAir);
            PollutionClampStats.CountExecution(PollutionWritePath.RoadNoise);
#endif
            PollutionParameterData pollutionParameters = m_PollutionParameters;
            float accumulationStep = 4f / NetPollutionSystem.kUpdatesPerDay;
            NativeArray<PrefabRef> prefabRefs = chunk.GetNativeArray(ref m_PrefabRefType);
            NativeArray<Node> nodes = chunk.GetNativeArray(ref m_NodeType);
            NativeArray<Game.Net.Pollution> pollutions = chunk.GetNativeArray(ref m_PollutionType);
            NativeArray<Elevation> elevations = chunk.GetNativeArray(ref m_ElevationType);

            // --- 节点 ---
            if (nodes.Length != 0)
            {
                NativeArray<Entity> entities = chunk.GetNativeArray(m_EntityType);
                BufferAccessor<ConnectedEdge> connectedEdgeAccessor = chunk.GetBufferAccessor(ref m_ConnectedEdgeType);
                for (int i = 0; i < nodes.Length; i++)
                {
                    PrefabRef prefabRef = prefabRefs[i];
                    ref Game.Net.Pollution pollution = ref pollutions.ElementAt(i);
                    pollution.m_Accumulation = math.lerp(pollution.m_Accumulation, pollution.m_Pollution, accumulationStep);
                    pollution.m_Pollution = default(float2);
                    if (!m_NetPollutionData.TryGetComponent(prefabRef.m_Prefab, out var netPollutionData))
                    {
                        continue;
                    }

                    Entity nodeEntity = entities[i];
                    Node node = nodes[i];
                    float2 emission = pollution.m_Accumulation * netPollutionData.m_Factors; // x 噪音，y 空气
                    float4 noiseSum = 0f; // xyz 为左、中、右噪音之和，w 为计入的路段数
                    float radius = pollutionParameters.m_NetNoiseRadius;
                    bool isTunnel = CollectionUtils.TryGet(elevations, i, out var elevation) && math.all(elevation.m_Elevation < 0f);
                    DynamicBuffer<ConnectedEdge> connectedEdges = connectedEdgeAccessor[i];
                    for (int j = 0; j < connectedEdges.Length; j++)
                    {
                        ConnectedEdge connectedEdge = connectedEdges[j];
                        Edge edge = m_EdgeData[connectedEdge.m_Edge];
                        bool2 isEndpoint = new bool2(edge.m_Start == nodeEntity, edge.m_End == nodeEntity);
                        if (!math.any(isEndpoint))
                        {
                            continue;
                        }

                        float3 edgeNoise = emission.x;
                        if (m_CompositionData.TryGetComponent(connectedEdge.m_Edge, out var composition))
                        {
                            NetCompositionData nodeCompositionData =
                                m_NetCompositionData[isEndpoint.x ? composition.m_StartNode : composition.m_EndNode];
                            radius = math.max(radius, nodeCompositionData.m_Width * 0.5f);
                            if (isTunnel)
                            {
                                isTunnel = (nodeCompositionData.m_Flags.m_General & CompositionFlags.General.Tunnel) != 0;
                            }
                        }

                        if (m_UpgradedData.TryGetComponent(connectedEdge.m_Edge, out var edgeUpgraded))
                        {
                            CheckUpgrades(ref edgeNoise, edgeUpgraded);
                        }

                        noiseSum += new float4(edgeNoise, 1f);
                    }

                    if (!isTunnel)
                    {
                        if (noiseSum.w != 0f)
                        {
                            noiseSum /= noiseSum.w;
                            noiseSum.x = (noiseSum.x + noiseSum.z) * 0.5f;
                        }

                        ApplyPollution(node.m_Position, radius, noiseSum.xy, emission.y, ref pollutionParameters);
                    }
                }

                return;
            }

            // --- 路段 ---
            NativeArray<Curve> curves = chunk.GetNativeArray(ref m_CurveType);
            NativeArray<Upgraded> upgradeds = chunk.GetNativeArray(ref m_UpgradedType);
            NativeArray<Composition> compositions = chunk.GetNativeArray(ref m_CompositionType);
            for (int i = 0; i < curves.Length; i++)
            {
                PrefabRef prefabRef = prefabRefs[i];
                ref Game.Net.Pollution pollution = ref pollutions.ElementAt(i);
                pollution.m_Accumulation = math.lerp(pollution.m_Accumulation, pollution.m_Pollution, accumulationStep);
                pollution.m_Pollution = default(float2);
                if (!m_NetPollutionData.TryGetComponent(prefabRef.m_Prefab, out var netPollutionData))
                {
                    continue;
                }

                float radius = pollutionParameters.m_NetNoiseRadius;
                if (CollectionUtils.TryGet(compositions, i, out var composition))
                {
                    NetCompositionData edgeCompositionData = m_NetCompositionData[composition.m_Edge];
                    radius = math.max(radius, edgeCompositionData.m_Width * 0.5f);
                    if (CollectionUtils.TryGet(elevations, i, out var elevation) && math.all(elevation.m_Elevation < 0f) &&
                        (edgeCompositionData.m_Flags.m_General & CompositionFlags.General.Tunnel) != 0)
                    {
                        continue;
                    }
                }

                Curve curve = curves[i];
                float2 emission = pollution.m_Accumulation * netPollutionData.m_Factors; // x 噪音，y 空气
                float3 noisePollution = emission.x;
                noisePollution.y *= 2f;
                if (CollectionUtils.TryGet(upgradeds, i, out var upgraded))
                {
                    CheckUpgrades(ref noisePollution, upgraded);
                }

                ApplyPollution(curve, radius, noisePollution, emission.y, ref pollutionParameters);
            }
        }

        /// <summary>隔音墙与绿化对左（x）、中（y）、右（z）噪音的折减，与原版相同。</summary>
        private void CheckUpgrades(ref float3 noisePollution, Upgraded upgraded)
        {
            if ((upgraded.m_Flags.m_Left & upgraded.m_Flags.m_Right & CompositionFlags.Side.SoundBarrier) != 0)
            {
                noisePollution *= new float3(0f, 0.5f, 0f);
            }
            else if ((upgraded.m_Flags.m_Left & CompositionFlags.Side.SoundBarrier) != 0)
            {
                noisePollution *= new float3(0f, 0.5f, 1.5f);
            }
            else if ((upgraded.m_Flags.m_Right & CompositionFlags.Side.SoundBarrier) != 0)
            {
                noisePollution *= new float3(1.5f, 0.5f, 0f);
            }

            if ((upgraded.m_Flags.m_Left & upgraded.m_Flags.m_Right & CompositionFlags.Side.PrimaryBeautification) != 0)
            {
                noisePollution *= new float3(0.5f, 0.5f, 0.5f);
            }
            else if ((upgraded.m_Flags.m_Left & CompositionFlags.Side.PrimaryBeautification) != 0)
            {
                noisePollution *= new float3(0.5f, 0.75f, 1f);
            }
            else if ((upgraded.m_Flags.m_Right & CompositionFlags.Side.PrimaryBeautification) != 0)
            {
                noisePollution *= new float3(1f, 0.75f, 0.5f);
            }

            if ((upgraded.m_Flags.m_Left & upgraded.m_Flags.m_Right & CompositionFlags.Side.SecondaryBeautification) != 0)
            {
                noisePollution *= new float3(0.5f, 0.5f, 0.5f);
            }
            else if ((upgraded.m_Flags.m_Left & CompositionFlags.Side.SecondaryBeautification) != 0)
            {
                noisePollution *= new float3(0.5f, 0.75f, 1f);
            }
            else if ((upgraded.m_Flags.m_Right & CompositionFlags.Side.SecondaryBeautification) != 0)
            {
                noisePollution *= new float3(1f, 0.75f, 0.5f);
            }

            if ((upgraded.m_Flags.m_General & CompositionFlags.General.PrimaryMiddleBeautification) != 0)
            {
                noisePollution *= new float3(0.875f, 0.5f, 0.875f);
            }

            if ((upgraded.m_Flags.m_General & CompositionFlags.General.SecondaryMiddleBeautification) != 0)
            {
                noisePollution *= new float3(0.875f, 0.5f, 0.875f);
            }
        }

        /// <summary>节点：空气写入所在格，噪音分到中心与四周。</summary>
        private void ApplyPollution(float3 position, float radius, float2 noisePollution, float airPollution,
            ref PollutionParameterData pollutionParameters)
        {
            if (airPollution != 0f)
            {
                int airAmount = (int)(pollutionParameters.m_NetAirMultiplier * airPollution);
                AddAirPollution(position, airAmount);
            }

            if (math.any(noisePollution != 0f))
            {
                int2 noiseAmount = (int2)(pollutionParameters.m_NetNoiseMultiplier * noisePollution / 8f);
                if (radius > pollutionParameters.m_NetNoiseRadius)
                {
                    AddNoise(position + new float3(radius * -0.33333f, 0f, radius * -0.33333f), noiseAmount.y);
                    AddNoise(position + new float3(radius * 0.33333f, 0f, radius * -0.33333f), noiseAmount.y);
                    AddNoise(position + new float3(radius * -0.33333f, 0f, radius * 0.33333f), noiseAmount.y);
                    AddNoise(position + new float3(radius * 0.33333f, 0f, radius * 0.33333f), noiseAmount.y);
                }
                else
                {
                    AddNoise(position, 4 * noiseAmount.y);
                }

                AddNoise(position + new float3(-radius, 0f, 0f), noiseAmount.x);
                AddNoise(position + new float3(radius, 0f, 0f), noiseAmount.x);
                AddNoise(position + new float3(0f, 0f, radius), noiseAmount.x);
                AddNoise(position + new float3(0f, 0f, -radius), noiseAmount.x);
            }
        }

        /// <summary>路段：沿曲线每半格取一个采样点，把总量均分到各点。</summary>
        private void ApplyPollution(Curve curve, float radius, float3 noisePollution, float airPollution,
            ref PollutionParameterData pollutionParameters)
        {
            if (airPollution != 0f)
            {
                float airCellSize = (float)m_MapSize / m_AirPollutionTextureSize;
                int airSampleCount = Mathf.CeilToInt(2f * curve.m_Length / airCellSize);
                int airAmount = (int)(pollutionParameters.m_NetAirMultiplier * airPollution / airSampleCount);
                for (int i = 1; i <= airSampleCount; i++)
                {
                    float3 position = MathUtils.Position(curve.m_Bezier, i / (airSampleCount + 1f));
                    AddAirPollution(position, airAmount);
                }
            }

            if (!math.any(noisePollution != 0f))
            {
                return;
            }

            float noiseCellSize = (float)m_MapSize / m_NoisePollutionTextureSize;
            int noiseSampleCount = Mathf.CeilToInt(2f * curve.m_Length / noiseCellSize);
            int3 noiseAmount = (int3)(pollutionParameters.m_NetNoiseMultiplier * noisePollution / (4f * noiseSampleCount));
            if (radius > pollutionParameters.m_NetNoiseRadius)
            {
                noiseAmount.y >>= 1;
            }

            for (int i = 1; i <= noiseSampleCount; i++)
            {
                float t = i / (noiseSampleCount + 1f);
                float3 position = MathUtils.Position(curve.m_Bezier, t);
                float3 tangent = MathUtils.Tangent(curve.m_Bezier, t);
                float3 normal = math.normalize(new float3(-tangent.z, 0f, tangent.x));
                if (radius > pollutionParameters.m_NetNoiseRadius)
                {
                    AddNoise(position + radius * 0.33333f * normal, noiseAmount.y);
                    AddNoise(position - radius * 0.33333f * normal, noiseAmount.y);
                }
                else
                {
                    AddNoise(position, noiseAmount.y);
                }

                if (noiseAmount.x != 0)
                {
                    AddNoise(position + radius * normal, noiseAmount.x);
                }

                if (noiseAmount.z != 0)
                {
                    AddNoise(position - radius * normal, noiseAmount.z);
                }
            }
        }

        private void AddAirPollution(float3 position, int amount)
        {
            int2 cell = CellMapSystem<AirPollution>.GetCell(position, m_MapSize, m_AirPollutionTextureSize);
            if (math.all((cell >= 0) & (cell < m_AirPollutionTextureSize)))
            {
                int index = cell.x + cell.y * m_AirPollutionTextureSize;
                AirPollution value = m_AirPollutionMap[index];
                // [修复] 原版的 amount 在调用前已转 short
                value.Add(PollutionWrite.ToShort(amount, PollutionWritePath.RoadAir));
                m_AirPollutionMap[index] = value;
            }
        }

        /// <summary>把一个采样点的噪音按双线性权重分到相邻四格。</summary>
        private void AddNoise(float3 position, int amount)
        {
            float2 cellCoords = CellMapSystem<NoisePollution>.GetCellCoords(position, m_MapSize, m_NoisePollutionTextureSize);
            float2 fraction = math.frac(cellCoords);
            float2 sideX = (fraction.x < 0.5f) ? new float2(0f, 1f) : new float2(1f, 0f);
            float2 sideY = (fraction.y < 0.5f) ? new float2(0f, 1f) : new float2(1f, 0f);
            int2 cell = new int2(Mathf.FloorToInt(cellCoords.x - sideX.y), Mathf.FloorToInt(cellCoords.y - sideY.y));
            AddNoiseSingle(cell, (int)((0.5 + sideX.x - fraction.x) * (0.5 + sideY.x - fraction.y) * amount));
            cell.x++;
            AddNoiseSingle(cell, (int)((-0.5 + sideX.y + fraction.x) * (0.5 + sideY.x - fraction.y) * amount));
            cell.y++;
            AddNoiseSingle(cell, (int)((-0.5 + sideX.y + fraction.x) * (-0.5 + sideY.y + fraction.y) * amount));
            cell.x--;
            AddNoiseSingle(cell, (int)((0.5 + sideX.x - fraction.x) * (-0.5 + sideY.y + fraction.y) * amount));
        }

        private void AddNoiseSingle(int2 cell, int amount)
        {
            if (math.all((cell >= 0) & (cell < m_NoisePollutionTextureSize)))
            {
                int index = cell.x + cell.y * m_NoisePollutionTextureSize;
                NoisePollution value = m_NoisePollutionMap[index];
                // [修复] 原版的 amount 在拆分前后各转过一次 short
                value.Add(PollutionWrite.ToShort(amount, PollutionWritePath.RoadNoise));
                m_NoisePollutionMap[index] = value;
            }
        }
    }

    #endregion

    // === 写入量封顶 ===

    #region Helpers

    /// <summary>污染写入的五条路径；只用来在 Debug 计数里区分来源。</summary>
    internal enum PollutionWritePath
    {
        BuildingGround,
        BuildingAir,
        BuildingNoise,
        RoadAir,
        RoadNoise,
    }

    internal static class PollutionWrite
    {
        /// <summary>单格写入量封顶后转 short，上限与各污染格 <c>Add</c> 的封顶值相同。</summary>
        public static short ToShort(int amount, PollutionWritePath path)
        {
#if DEBUG
            if (amount > short.MaxValue) PollutionClampStats.CountClamp(path, amount);
#endif
            return (short)math.min(amount, short.MaxValue);
        }
    }

    /// <summary>
    /// 建筑污染写入的实现，三张图共用；对应原版 <c>ApplyBuildingPollutionJob&lt;T&gt;</c> 的方法体。
    /// 原版 Job 是泛型的，这里拆成三个非泛型 Job 各自调用，Burst 直接按 Job 编译，不必登记泛型 Job 类型。
    /// </summary>
    internal static class BuildingPollutionWriter
    {
        public static void Execute<T>(NativeArray<T> pollutionMap, NativeQueue<BuildingPollutionItem> pollutionQueue,
            int mapSize, int textureSize, float maxRadiusSq, float radius, float multiplier,
            NativeArray<float> distanceWeightCache, PollutionWritePath path) where T : struct, IPollution
        {
#if DEBUG
            PollutionClampStats.CountExecution(path);
#endif
            int cellsPerSide = 3 + Mathf.CeilToInt(2f * radius * textureSize / mapSize);
            StackList<float> weights = stackalloc float[cellsPerSide * cellsPerSide];
            weights.Length = cellsPerSide * cellsPerSide;
            while (pollutionQueue.TryDequeue(out BuildingPollutionItem item))
            {
                AddSingle((int)(multiplier * item.amount), mapSize, textureSize, item.position, radius, maxRadiusSq,
                    distanceWeightCache, pollutionMap, ref weights, path);
            }
        }

        /// <summary>把一栋建筑本次的排放按距离权重分到半径内的各格，权重和归一。</summary>
        private static void AddSingle<T>(int pollution, int mapSize, int textureSize, float2 position, float radius,
            float maxRadiusSq, NativeArray<float> distanceWeightCache, NativeArray<T> map, ref StackList<float> weights,
            PollutionWritePath path) where T : struct, IPollution
        {
            int cellSize = mapSize / textureSize;
            float halfMapSize = mapSize / 2f;
            float radiusSq = radius * radius;
            int2 minCell = new int2(
                math.max(0, Mathf.FloorToInt((position.x + halfMapSize - radius) / cellSize)),
                math.max(0, Mathf.FloorToInt((position.y + halfMapSize - radius) / cellSize)));
            int2 maxCell = new int2(
                math.min(textureSize - 1, Mathf.CeilToInt((position.x + halfMapSize + radius) / cellSize)),
                math.min(textureSize - 1, Mathf.CeilToInt((position.y + halfMapSize + radius) / cellSize)));

            float weightSum = 0f;
            int weightIndex = 0;
            int2 cell = default(int2);
            for (cell.x = minCell.x; cell.x <= maxCell.x; cell.x++)
            {
                for (cell.y = minCell.y; cell.y <= maxCell.y; cell.y++)
                {
                    float weight = GetWeight(cell, position, radiusSq, 0.5f * mapSize, cellSize, maxRadiusSq, distanceWeightCache);
                    weightSum += weight;
                    weights[weightIndex] = weight;
                    weightIndex++;
                }
            }

            weightIndex = 0;
            float amountPerWeight = 1f / (weightSum * BuildingPollutionAddSystem.kUpdatesPerDay);
            for (cell.x = minCell.x; cell.x <= maxCell.x; cell.x++)
            {
                int mapIndex = cell.x + textureSize * minCell.y;
                for (cell.y = minCell.y; cell.y <= maxCell.y; cell.y++)
                {
                    float amount = pollution * amountPerWeight * weights[weightIndex];
                    weightIndex++;
                    if (amount > 0.2f)
                    {
                        T value = map[mapIndex];
                        // [修复] 原版为 value.Add((short)Mathf.CeilToInt(amount))
                        value.Add(PollutionWrite.ToShort(Mathf.CeilToInt(amount), path));
                        map[mapIndex] = value;
                    }

                    mapIndex += textureSize;
                }
            }
        }

        private static float GetWeight(int2 cell, float2 position, float radiusSq, float offset, int cellSize,
            float maxRadiusSq, NativeArray<float> distanceWeightCache)
        {
            float2 cellCenter = new float2(-offset + (cell.x + 0.5f) * cellSize, -offset + (cell.y + 0.5f) * cellSize);
            float distanceSq = math.lengthsq(position - cellCenter);
            if (distanceSq < radiusSq)
            {
                float cachePosition = 255f * distanceSq / maxRadiusSq;
                int cacheIndex = Mathf.FloorToInt(cachePosition);
                return math.lerp(distanceWeightCache[cacheIndex], distanceWeightCache[cacheIndex + 1], math.frac(cachePosition));
            }

            return 0f;
        }
    }

#if DEBUG
    // === Debug 计数 ===

    /// <summary>
    /// 污染写入封顶的计数，只在 Debug 编译。替换 Job 的字段必须与原版逐一对齐，不能另加计数字段，
    /// 所以用 <see cref="SharedStatic{T}"/> 从 Burst 传回托管侧。
    /// 从进程启动起累加、不清零，附在 CellMap 统计导出的末尾（<c>CellMapStatsExporter</c>）。
    /// <para>类内不要加托管类型的静态字段：Burst 编译时会求值本类的静态构造函数。</para>
    /// </summary>
    internal static class PollutionClampStats
    {
        private const int kPathCount = 5;

        /// <summary>写入 Job 的执行次数；道路按 chunk 计。为 0 说明替换没有生效，或计数没有接通。</summary>
        private const int kExecutions = 0;

        /// <summary>被封顶的单格写入次数。</summary>
        private const int kClamped = 1;

        /// <summary>封顶前出现过的最大单格写入量。</summary>
        private const int kMaxAmount = 2;

        private const int kSlotsPerPath = 3;

        private unsafe struct Counters
        {
            public fixed int m_Values[kPathCount * kSlotsPerPath];
        }

        private class SharedKey
        {
        }

        private static readonly SharedStatic<Counters> s_Counters = SharedStatic<Counters>.GetOrCreate<SharedKey>();

        public static void CountExecution(PollutionWritePath path)
        {
            Interlocked.Increment(ref Slot(path, kExecutions));
        }

        public static void CountClamp(PollutionWritePath path, int amount)
        {
            Interlocked.Increment(ref Slot(path, kClamped));

            ref int maxAmount = ref Slot(path, kMaxAmount);
            int seen = maxAmount;
            while (amount > seen)
            {
                int previous = Interlocked.CompareExchange(ref maxAmount, amount, seen);
                if (previous == seen) break;
                seen = previous;
            }
        }

        /// <summary>各路径一行的摘要（托管侧调用）。</summary>
        public static List<string> Describe()
        {
            var lines = new List<string> { "污染写入封顶（自本次启动累计，仅 Debug 构建）:" };
            Append(lines, "建筑 地面", PollutionWritePath.BuildingGround);
            Append(lines, "建筑 空气", PollutionWritePath.BuildingAir);
            Append(lines, "建筑 噪音", PollutionWritePath.BuildingNoise);
            Append(lines, "道路 空气", PollutionWritePath.RoadAir);
            Append(lines, "道路 噪音", PollutionWritePath.RoadNoise);
            return lines;
        }

        private static void Append(List<string> lines, string label, PollutionWritePath path)
        {
            lines.Add($"  {label}: 执行 {Slot(path, kExecutions)} 次，封顶 {Slot(path, kClamped)} 次，" +
                      $"封顶前最大写入量 {Slot(path, kMaxAmount)}");
        }

        private static unsafe ref int Slot(PollutionWritePath path, int slot)
        {
            return ref ((int*)s_Counters.UnsafeDataPointer)[(int)path * kSlotsPerPath + slot];
        }
    }
#endif

    #endregion
}
