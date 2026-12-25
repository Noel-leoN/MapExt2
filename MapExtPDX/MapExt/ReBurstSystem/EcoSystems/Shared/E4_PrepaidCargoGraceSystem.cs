// Copyright (c) 2024 Noel2(Noel-leoN)
// Licensed under the MIT License.
// See LICENSE in the project root for full license information.

using Game;
using Game.Agents;
using Game.Buildings;
using Game.Citizens;
using Game.Common;
using Game.Companies;
using Game.Economy;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Game.Vehicles;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;

namespace MapExtPDX.EcoShared
{
    /// <summary>
    /// 货款悬空宽限：不让原版把“钱已付、货没装车”的企业误当成破产清退（基准 1.7.0f）。
    ///
    /// <para>【原版问题】企业买原料当场扣款，货要等货车在卖家处装好才计入净值
    /// （<c>EconomyUtils.GetCompanyTotalWorth</c> 只数带 <c>Loaded</c> 的车）。订单排队和货车空驶去程这段时间，
    /// 钱和货两头都不算，净值可能被压到破产线以下；持续超过 65,536 帧（6 游戏小时），
    /// <see cref="CompanyMoveAwaySystem"/> 就会清退它。</para>
    ///
    /// <para>【做法】赶在原版检查之前，同一帧先看同一批企业：净值低于破产线、但加上悬空货款就不低于的，
    /// 把低净值计时刷新成当前帧，紧接着的原版检查就当它正常。真亏损的企业照常清退，
    /// 因税率或缺工搬走的也不受影响。原版清退系统照常运行，不替换、不打补丁。</para>
    ///
    /// <para>【登记】必须用 <c>UpdateBefore&lt;本系统, CompanyMoveAwaySystem&gt;</c> 挂在 <c>GameSimulation</c>：
    /// 更新间隔相同时会沿用原版系统的执行帧，所以总在同一帧、排在它前面；写成 <c>UpdateAt</c> 会另占一个错峰位置，
    /// 挪动其他系统。</para>
    ///
    /// <para>【存档】只改写 <see cref="CompanyStatisticData.m_LastFrameLowIncome"/> 这一个原版字段（原版只有清退检查在用），
    /// 不加组件、不写新数据，停用后存档照常读。</para>
    /// </summary>
    public partial class E4_PrepaidCargoGraceSystem : GameSystemBase
    {
        #region Constants

        /// <summary>企业的更新分片数，与原版 <see cref="CompanyMoveAwaySystem"/> 相同。</summary>
        private const int kUpdateGroupCount = 16;

        /// <summary>
        /// 带任一标志的货车不算“货款悬空”：返程的货已计入净值，取消的订单不再有货可等，
        /// 过境车流和仓储调拨没有预付货款。
        /// </summary>
        private const DeliveryTruckFlags kNotPrepaidFlags =
            DeliveryTruckFlags.Returning | DeliveryTruckFlags.TransactionCancelled |
            DeliveryTruckFlags.DummyTraffic | DeliveryTruckFlags.StorageTransfer;

        #endregion

        #region Fields

        private SimulationSystem m_SimulationSystem;
        private ResourceSystem m_ResourceSystem;
        private CompanyMoveAwaySystem m_CompanyMoveAwaySystem;
        private EntityQuery m_CompanyQuery;
        private EntityQuery m_EconomyParameterQuery;

        #endregion

        #region Lifecycle

        /// <summary>必须与原版 <see cref="CompanyMoveAwaySystem"/> 相同（1,024 帧），否则不会沿用它的执行帧。</summary>
        public override int GetUpdateInterval(SystemUpdatePhase phase) =>
            262144 / (CompanyMoveAwaySystem.kUpdatesPerDay * kUpdateGroupCount);

        protected override void OnCreate()
        {
            base.OnCreate();

            m_SimulationSystem = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_ResourceSystem = World.GetOrCreateSystemManaged<ResourceSystem>();
            m_CompanyMoveAwaySystem = World.GetOrCreateSystemManaged<CompanyMoveAwaySystem>();

            // 与原版清退检查的查询相同。OwnedVehicle 不能写进条件：没有自备货车的企业没有这个缓冲
            m_CompanyQuery = GetEntityQuery(
                ComponentType.ReadWrite<CompanyStatisticData>(),
                ComponentType.ReadOnly<Game.Companies.ProcessingCompany>(),
                ComponentType.ReadOnly<PropertyRenter>(),
                ComponentType.ReadOnly<WorkProvider>(),
                ComponentType.ReadOnly<Game.Economy.Resources>(),
                ComponentType.ReadOnly<PrefabRef>(),
                ComponentType.Exclude<Game.Companies.ExtractorCompany>(),
                ComponentType.Exclude<MovingAway>(),
                ComponentType.Exclude<Deleted>(),
                ComponentType.Exclude<Temp>());
            m_EconomyParameterQuery = GetEntityQuery(ComponentType.ReadOnly<EconomyParameterData>());

            RequireForUpdate(m_CompanyQuery);
            RequireForUpdate(m_EconomyParameterQuery);
        }

        protected override void OnUpdate()
        {
            // 原版清退系统被停用时，刷新计时没有用处，跟着停
            if (!m_CompanyMoveAwaySystem.Enabled)
            {
                return;
            }

            uint frameIndex = m_SimulationSystem.frameIndex;
            Dependency = new RefreshLowWorthTimerJob
            {
                m_CompanyStatisticType = SystemAPI.GetComponentTypeHandle<CompanyStatisticData>(isReadOnly: false),
                m_UpdateFrameType = SystemAPI.GetSharedComponentTypeHandle<UpdateFrame>(),
                m_PrefabType = SystemAPI.GetComponentTypeHandle<PrefabRef>(isReadOnly: true),
                m_ServiceAvailableType = SystemAPI.GetComponentTypeHandle<ServiceAvailable>(isReadOnly: true),
                m_ResourceType = SystemAPI.GetBufferTypeHandle<Game.Economy.Resources>(isReadOnly: true),
                m_TripNeededType = SystemAPI.GetBufferTypeHandle<TripNeeded>(isReadOnly: true),
                m_OwnedVehicleType = SystemAPI.GetBufferTypeHandle<OwnedVehicle>(isReadOnly: true),
                m_WorkplaceDatas = SystemAPI.GetComponentLookup<WorkplaceData>(isReadOnly: true),
                m_IndustrialProcessDatas = SystemAPI.GetComponentLookup<IndustrialProcessData>(isReadOnly: true),
                m_ResourceDatas = SystemAPI.GetComponentLookup<ResourceData>(isReadOnly: true),
                m_DeliveryTrucks = SystemAPI.GetComponentLookup<Game.Vehicles.DeliveryTruck>(isReadOnly: true),
                m_LayoutElements = SystemAPI.GetBufferLookup<LayoutElement>(isReadOnly: true),
                m_ResourcePrefabs = m_ResourceSystem.GetPrefabs(),
                // 破产线实时读：源码默认值与游戏里的实际值不同，不能写死
                m_BankruptcyLimit = m_EconomyParameterQuery.GetSingleton<EconomyParameterData>().m_CompanyBankruptcyLimit,
                m_UpdateFrameIndex =
                    SimulationUtils.GetUpdateFrame(frameIndex, CompanyMoveAwaySystem.kUpdatesPerDay, kUpdateGroupCount),
                m_FrameIndex = frameIndex
            }.ScheduleParallel(m_CompanyQuery, Dependency);
            m_ResourceSystem.AddPrefabsReader(Dependency);
        }

        #endregion

        #region Jobs

        /// <summary>逐家核对本分片的企业：低净值只因货款悬空的，把计时刷新成当前帧。</summary>
        [BurstCompile]
        private struct RefreshLowWorthTimerJob : IJobChunk
        {
            public ComponentTypeHandle<CompanyStatisticData> m_CompanyStatisticType;

            [ReadOnly] public SharedComponentTypeHandle<UpdateFrame> m_UpdateFrameType;
            [ReadOnly] public ComponentTypeHandle<PrefabRef> m_PrefabType;
            [ReadOnly] public ComponentTypeHandle<ServiceAvailable> m_ServiceAvailableType;
            [ReadOnly] public BufferTypeHandle<Game.Economy.Resources> m_ResourceType;
            [ReadOnly] public BufferTypeHandle<TripNeeded> m_TripNeededType;
            [ReadOnly] public BufferTypeHandle<OwnedVehicle> m_OwnedVehicleType;

            [ReadOnly] public ComponentLookup<WorkplaceData> m_WorkplaceDatas;
            [ReadOnly] public ComponentLookup<IndustrialProcessData> m_IndustrialProcessDatas;
            [ReadOnly] public ComponentLookup<ResourceData> m_ResourceDatas;
            [ReadOnly] public ComponentLookup<Game.Vehicles.DeliveryTruck> m_DeliveryTrucks;
            [ReadOnly] public BufferLookup<LayoutElement> m_LayoutElements;
            [ReadOnly] public ResourcePrefabs m_ResourcePrefabs;

            public int m_BankruptcyLimit;
            public uint m_UpdateFrameIndex;
            public uint m_FrameIndex;

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask,
                in v128 chunkEnabledMask)
            {
                if (chunk.GetSharedComponent(m_UpdateFrameType).m_Index != m_UpdateFrameIndex)
                {
                    return;
                }

                NativeArray<CompanyStatisticData> statistics = chunk.GetNativeArray(ref m_CompanyStatisticType);
                NativeArray<PrefabRef> prefabRefs = chunk.GetNativeArray(ref m_PrefabType);
                BufferAccessor<Game.Economy.Resources> resources = chunk.GetBufferAccessor(ref m_ResourceType);
                BufferAccessor<TripNeeded> trips = chunk.GetBufferAccessor(ref m_TripNeededType);
                BufferAccessor<OwnedVehicle> vehicles = chunk.GetBufferAccessor(ref m_OwnedVehicleType);
                bool isIndustrial = !chunk.Has(ref m_ServiceAvailableType);
                bool hasTrips = trips.Length != 0;
                bool hasVehicles = vehicles.Length != 0;

                for (int i = 0; i < chunk.Count; i++)
                {
                    // 原版检查同样跳过没有 WorkplaceData 的企业
                    Entity prefab = prefabRefs[i].m_Prefab;
                    if (!m_WorkplaceDatas.HasComponent(prefab))
                    {
                        continue;
                    }

                    long prepaid = 0L;
                    if (hasTrips)
                    {
                        prepaid += GetQueuedOrderValue(trips[i]);
                    }

                    if (hasVehicles)
                    {
                        prepaid += GetOutboundCargoValue(vehicles[i]);
                    }

                    if (prepaid <= 0L)
                    {
                        continue;
                    }

                    // 净值算法与原版检查相同；查不到生产数据时按默认值算
                    m_IndustrialProcessDatas.TryGetComponent(prefab, out IndustrialProcessData processData);
                    int worth = hasVehicles
                        ? EconomyUtils.GetCompanyTotalWorth(isIndustrial, processData, resources[i], vehicles[i],
                            ref m_LayoutElements, ref m_DeliveryTrucks, m_ResourcePrefabs, ref m_ResourceDatas)
                        : EconomyUtils.GetCompanyTotalWorth(isIndustrial, processData, resources[i],
                            m_ResourcePrefabs, ref m_ResourceDatas);

                    if (worth < m_BankruptcyLimit && worth + prepaid >= m_BankruptcyLimit)
                    {
                        CompanyStatisticData statistic = statistics[i];
                        statistic.m_LastFrameLowIncome = m_FrameIndex;
                        statistics[i] = statistic;
                    }
                }
            }

            /// <summary>还在排队等车的采购单：钱在下单时已经扣掉。</summary>
            private long GetQueuedOrderValue(DynamicBuffer<TripNeeded> trips)
            {
                long value = 0L;
                for (int i = 0; i < trips.Length; i++)
                {
                    TripNeeded trip = trips[i];
                    if (trip.m_Purpose == Purpose.Shopping || trip.m_Purpose == Purpose.CompanyShopping)
                    {
                        value += GetCargoValue(trip.m_Resource, trip.m_Data);
                    }
                }

                return value;
            }

            /// <summary>
            /// 正空驶去卖家的货车要装的货。用途标志只在头车上，按头车判断；货量分在各节车上，
            /// 逐节累加（<see cref="LayoutElement"/> 含头车自身）。
            /// </summary>
            private long GetOutboundCargoValue(DynamicBuffer<OwnedVehicle> vehicles)
            {
                long value = 0L;
                for (int i = 0; i < vehicles.Length; i++)
                {
                    Entity vehicle = vehicles[i].m_Vehicle;
                    if (!m_DeliveryTrucks.TryGetComponent(vehicle, out Game.Vehicles.DeliveryTruck truck) ||
                        (truck.m_State & DeliveryTruckFlags.Buying) == 0 ||
                        (truck.m_State & kNotPrepaidFlags) != 0)
                    {
                        continue;
                    }

                    if (m_LayoutElements.TryGetBuffer(vehicle, out DynamicBuffer<LayoutElement> layout) &&
                        layout.Length != 0)
                    {
                        for (int j = 0; j < layout.Length; j++)
                        {
                            if (m_DeliveryTrucks.TryGetComponent(layout[j].m_Vehicle,
                                    out Game.Vehicles.DeliveryTruck part))
                            {
                                value += GetUnloadedCargoValue(part);
                            }
                        }
                    }
                    else
                    {
                        value += GetUnloadedCargoValue(truck);
                    }
                }

                return value;
            }

            /// <summary>单节车上还没装货的那部分；已装货的由原版计入净值，不重复算。</summary>
            private long GetUnloadedCargoValue(Game.Vehicles.DeliveryTruck truck)
            {
                return (truck.m_State & DeliveryTruckFlags.Loaded) == 0
                    ? GetCargoValue(truck.m_Resource, truck.m_Amount)
                    : 0L;
            }

            /// <summary>按工业价折算，取整方式与原版计算在途货值时相同；查不到价格时为 0。</summary>
            private long GetCargoValue(Resource resource, int amount)
            {
                return Mathf.RoundToInt((float)amount *
                                        EconomyUtils.GetIndustrialPrice(resource, m_ResourcePrefabs, ref m_ResourceDatas));
            }
        }

        #endregion
    }
}
