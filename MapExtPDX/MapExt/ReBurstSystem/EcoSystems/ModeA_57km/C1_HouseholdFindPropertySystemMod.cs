// Game.Simulation.HouseholdFindPropertySystem

// Game.Simulation.CitizenPathFindSetup + SetupFindHomeJob

using System;
using System.Reflection;
using Colossal;
using Colossal.Collections;
using Colossal.Entities;
using Game;
using Game.Agents;
using Game.Buildings;
using Game.Citizens;
using Game.City;
using Game.Common;
using Game.Companies;
using Game.Debug;
using Game.Economy;
using Game.Net;
using Game.Objects;
using Game.Pathfind;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Game.Triggers;
using Game.Vehicles;
using Game.Zones;
using HarmonyLib;
using MapExtPDX.MapExt.Core;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace MapExtPDX.ModeA
{
    public partial class HouseholdFindPropertySystemMod : GameSystemBase
    {
        #region Constants

        private const int UPDATE_INTERVAL = 16;
        public static readonly int kFindPropertyCoolDown = 5000;
        public override int GetUpdateInterval(SystemUpdatePhase phase) => UPDATE_INTERVAL;

        #endregion

        #region Fields

        public bool debugDisableHomeless;
        private EntityQuery m_HouseholdQuery;
        private EntityQuery m_HomelessHouseholdQuery;
        private EntityQuery m_FreePropertyQuery;
        private EntityQuery m_EconomyParameterQuery;
        private EntityQuery m_DemandParameterQuery;
        private EndFrameBarrier m_EndFrameBarrier;
        private PathfindSetupSystem m_PathfindSetupSystem;
        private TaxSystem m_TaxSystem;
        private GroundPollutionSystem m_GroundPollutionSystem;
        private AirPollutionSystem m_AirPollutionSystem;
        private NoisePollutionSystem m_NoisePollutionSystem;
        private TelecomCoverageSystem m_TelecomCoverageSystem;
        private CitySystem m_CitySystem;
        private SimulationSystem m_SimulationSystem;
        private PropertyProcessingSystem m_PropertyProcessingSystem;
        private CountResidentialPropertySystem m_CountResidentialPropertySystem;
        private EntityQuery m_HealthcareParameterQuery;
        private EntityQuery m_ParkParameterQuery;
        private EntityQuery m_EducationParameterQuery;
        private EntityQuery m_TelecomParameterQuery;
        private EntityQuery m_GarbageParameterQuery;
        private EntityQuery m_PoliceParameterQuery;
        private EntityQuery m_CitizenHappinessParameterQuery;
        private EntityQuery m_TripPriorityParametersQuery;

#if DEBUG
        // --- 1.6.0f Debug 计数器 ---
        [DebugWatchValue] private NativeValue<int> m_DebugStartFindHomeHomeless;
        [DebugWatchValue] private NativeValue<int> m_DebugStartFindHomeNormal;
        [DebugWatchValue] private NativeValue<int> m_DebugRetryInvalidTarget;
        [DebugWatchValue] private NativeValue<int> m_DebugMoveAwayNoProperty;
        [DebugWatchValue] private NativeValue<int> m_DebugKeptOldHome;
        [DebugWatchValue] private NativeValue<int> m_DebugRentedNewProperty;
        private NativeCounter m_DebugStartFindHomeHomelessCounter;
        private NativeCounter m_DebugStartFindHomeNormalCounter;
        private NativeCounter m_DebugRetryInvalidTargetCounter;
        private NativeCounter m_DebugMoveAwayNoPropertyCounter;
        private NativeCounter m_DebugKeptOldHomeCounter;
        private NativeCounter m_DebugRentedNewPropertyCounter;
#endif

        #endregion

        #region Lifecycle

        protected override void OnCreate()
        {
            base.OnCreate();
            m_EndFrameBarrier = World.GetOrCreateSystemManaged<EndFrameBarrier>();
            m_PathfindSetupSystem = World.GetOrCreateSystemManaged<PathfindSetupSystem>();
            m_GroundPollutionSystem = World.GetOrCreateSystemManaged<GroundPollutionSystem>();
            m_AirPollutionSystem = World.GetOrCreateSystemManaged<AirPollutionSystem>();
            m_NoisePollutionSystem = World.GetOrCreateSystemManaged<NoisePollutionSystem>();
            m_TelecomCoverageSystem = World.GetOrCreateSystemManaged<TelecomCoverageSystem>();
            m_CitySystem = World.GetOrCreateSystemManaged<CitySystem>();
            m_TaxSystem = World.GetOrCreateSystemManaged<TaxSystem>();
            m_SimulationSystem = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_PropertyProcessingSystem = World.GetOrCreateSystemManaged<PropertyProcessingSystem>();
            m_CountResidentialPropertySystem = World.GetOrCreateSystemManaged<CountResidentialPropertySystem>();
            m_HomelessHouseholdQuery = GetEntityQuery(ComponentType.ReadWrite<HomelessHousehold>(),
                ComponentType.ReadWrite<PropertySeeker>(), ComponentType.ReadOnly<HouseholdCitizen>(),
                ComponentType.Exclude<MovingAway>(), ComponentType.Exclude<TouristHousehold>(),
                ComponentType.Exclude<CommuterHousehold>(), ComponentType.Exclude<CurrentBuilding>(),
                ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>());
            m_HouseholdQuery = GetEntityQuery(ComponentType.ReadWrite<Household>(),
                ComponentType.ReadWrite<PropertySeeker>(), ComponentType.ReadOnly<HouseholdCitizen>(),
                ComponentType.Exclude<HomelessHousehold>(), ComponentType.Exclude<MovingAway>(),
                ComponentType.Exclude<TouristHousehold>(), ComponentType.Exclude<CommuterHousehold>(),
                ComponentType.Exclude<CurrentBuilding>(), ComponentType.Exclude<Deleted>(),
                ComponentType.Exclude<Temp>());
            m_EconomyParameterQuery = GetEntityQuery(ComponentType.ReadOnly<EconomyParameterData>());
            m_DemandParameterQuery = GetEntityQuery(ComponentType.ReadOnly<DemandParameterData>());
            m_HealthcareParameterQuery = GetEntityQuery(ComponentType.ReadOnly<HealthcareParameterData>());
            m_ParkParameterQuery = GetEntityQuery(ComponentType.ReadOnly<ParkParameterData>());
            m_EducationParameterQuery = GetEntityQuery(ComponentType.ReadOnly<EducationParameterData>());
            m_TelecomParameterQuery = GetEntityQuery(ComponentType.ReadOnly<TelecomParameterData>());
            m_GarbageParameterQuery = GetEntityQuery(ComponentType.ReadOnly<GarbageParameterData>());
            m_PoliceParameterQuery = GetEntityQuery(ComponentType.ReadOnly<PoliceConfigurationData>());
            m_CitizenHappinessParameterQuery =
                GetEntityQuery(ComponentType.ReadOnly<CitizenHappinessParameterData>());
            EntityQueryDesc entityQueryDesc = new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Building>() },
                Any = new[]
                {
                    ComponentType.ReadOnly<Abandoned>(),
                    ComponentType.ReadOnly<Game.Buildings.Park>()
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Destroyed>(),
                    ComponentType.ReadOnly<Temp>()
                }
            };
            EntityQueryDesc entityQueryDesc2 = new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<PropertyOnMarket>(),
                    ComponentType.ReadOnly<ResidentialProperty>(),
                    ComponentType.ReadOnly<Building>()
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Abandoned>(),
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Destroyed>(),
                    ComponentType.ReadOnly<Temp>(),
                    ComponentType.ReadOnly<Condemned>()
                }
            };
            m_FreePropertyQuery = GetEntityQuery(entityQueryDesc, entityQueryDesc2);
            m_TripPriorityParametersQuery = GetEntityQuery(ComponentType.ReadOnly<TripPriorityParametersData>());
            RequireForUpdate(m_EconomyParameterQuery);
            RequireForUpdate(m_HealthcareParameterQuery);
            RequireForUpdate(m_ParkParameterQuery);
            RequireForUpdate(m_EducationParameterQuery);
            RequireForUpdate(m_TelecomParameterQuery);
            RequireAnyForUpdate(m_HouseholdQuery, m_HomelessHouseholdQuery);
            RequireForUpdate(m_DemandParameterQuery);
            RequireForUpdate(m_TripPriorityParametersQuery);
#if DEBUG
            m_DebugStartFindHomeHomeless = new NativeValue<int>(Allocator.Persistent);
            m_DebugStartFindHomeNormal = new NativeValue<int>(Allocator.Persistent);
            m_DebugRetryInvalidTarget = new NativeValue<int>(Allocator.Persistent);
            m_DebugMoveAwayNoProperty = new NativeValue<int>(Allocator.Persistent);
            m_DebugKeptOldHome = new NativeValue<int>(Allocator.Persistent);
            m_DebugRentedNewProperty = new NativeValue<int>(Allocator.Persistent);
            m_DebugStartFindHomeHomelessCounter = new NativeCounter(Allocator.Persistent);
            m_DebugStartFindHomeNormalCounter = new NativeCounter(Allocator.Persistent);
            m_DebugRetryInvalidTargetCounter = new NativeCounter(Allocator.Persistent);
            m_DebugMoveAwayNoPropertyCounter = new NativeCounter(Allocator.Persistent);
            m_DebugKeptOldHomeCounter = new NativeCounter(Allocator.Persistent);
            m_DebugRentedNewPropertyCounter = new NativeCounter(Allocator.Persistent);
#endif
        }

        protected override void OnDestroy()
        {
#if DEBUG
            m_DebugStartFindHomeHomeless.Dispose();
            m_DebugStartFindHomeNormal.Dispose();
            m_DebugRetryInvalidTarget.Dispose();
            m_DebugMoveAwayNoProperty.Dispose();
            m_DebugKeptOldHome.Dispose();
            m_DebugRentedNewProperty.Dispose();
            m_DebugStartFindHomeHomelessCounter.Dispose();
            m_DebugStartFindHomeNormalCounter.Dispose();
            m_DebugRetryInvalidTargetCounter.Dispose();
            m_DebugMoveAwayNoPropertyCounter.Dispose();
            m_DebugKeptOldHomeCounter.Dispose();
            m_DebugRentedNewPropertyCounter.Dispose();
#endif
            base.OnDestroy();
        }

        protected override void OnUpdate()
        {
            NativeParallelHashMap<Entity, CachedPropertyInformation> cachedPropertyInfo =
                new NativeParallelHashMap<Entity, CachedPropertyInformation>(
                    m_FreePropertyQuery.CalculateEntityCount(), Allocator.TempJob);
            NativeArray<GroundPollution> groundPollutionMap =
                m_GroundPollutionSystem.GetMap(readOnly: true, out var groundPollutionDependencies);
            NativeArray<AirPollution> airPollutionMap =
                m_AirPollutionSystem.GetMap(readOnly: true, out var airPollutionDependencies);
            NativeArray<NoisePollution> noisePollutionMap =
                m_NoisePollutionSystem.GetMap(readOnly: true, out var noisePollutionDependencies);
            CellMapData<TelecomCoverage> telecomCoverageData =
                m_TelecomCoverageSystem.GetData(readOnly: true, out var telecomDependencies);
            PreparePropertyJob preparePropertyJobData = new PreparePropertyJob
            {
                m_EntityType = SystemAPI.GetEntityTypeHandle(),
                m_BuildingProperties = SystemAPI.GetComponentLookup<BuildingPropertyData>(isReadOnly: true),
                m_Prefabs = SystemAPI.GetComponentLookup<PrefabRef>(isReadOnly: true),
                m_BuildingDatas = SystemAPI.GetComponentLookup<BuildingData>(isReadOnly: true),
                m_ParkDatas = SystemAPI.GetComponentLookup<ParkData>(isReadOnly: true),
                m_Renters = SystemAPI.GetBufferLookup<Renter>(isReadOnly: true),
                m_Households = SystemAPI.GetComponentLookup<Household>(isReadOnly: true),
                m_Abandoneds = SystemAPI.GetComponentLookup<Abandoned>(isReadOnly: true),
                m_Parks = SystemAPI.GetComponentLookup<Game.Buildings.Park>(isReadOnly: true),
                m_SpawnableDatas = SystemAPI.GetComponentLookup<SpawnableBuildingData>(isReadOnly: true),
                m_BuildingPropertyData = SystemAPI.GetComponentLookup<BuildingPropertyData>(isReadOnly: true),
                m_Buildings = SystemAPI.GetComponentLookup<Building>(isReadOnly: true),
                m_ServiceCoverages = SystemAPI.GetBufferLookup<Game.Net.ServiceCoverage>(isReadOnly: true),
                m_Crimes = SystemAPI.GetComponentLookup<CrimeProducer>(isReadOnly: true),
                m_Locked = SystemAPI.GetComponentLookup<Locked>(isReadOnly: true),
                m_Transforms = SystemAPI.GetComponentLookup<Transform>(isReadOnly: true),
                m_CityModifiers = SystemAPI.GetBufferLookup<CityModifier>(isReadOnly: true),
                m_ElectricityConsumers = SystemAPI.GetComponentLookup<ElectricityConsumer>(isReadOnly: true),
                m_WaterConsumers = SystemAPI.GetComponentLookup<WaterConsumer>(isReadOnly: true),
                m_GarbageProducers = SystemAPI.GetComponentLookup<GarbageProducer>(isReadOnly: true),
                m_MailProducers = SystemAPI.GetComponentLookup<MailProducer>(isReadOnly: true),
                m_PollutionMap = groundPollutionMap,
                m_AirPollutionMap = airPollutionMap,
                m_NoiseMap = noisePollutionMap,
                m_TelecomCoverages = telecomCoverageData,
                m_HealthcareParameters = m_HealthcareParameterQuery.GetSingleton<HealthcareParameterData>(),
                m_ParkParameters = m_ParkParameterQuery.GetSingleton<ParkParameterData>(),
                m_EducationParameters = m_EducationParameterQuery.GetSingleton<EducationParameterData>(),
                m_TelecomParameters = m_TelecomParameterQuery.GetSingleton<TelecomParameterData>(),
                m_GarbageParameters = m_GarbageParameterQuery.GetSingleton<GarbageParameterData>(),
                m_PoliceParameters = m_PoliceParameterQuery.GetSingleton<PoliceConfigurationData>(),
                m_CitizenHappinessParameterData =
                    m_CitizenHappinessParameterQuery.GetSingleton<CitizenHappinessParameterData>(),
                m_City = m_CitySystem.City,
                m_PropertyData = cachedPropertyInfo.AsParallelWriter()
            };
            JobHandle homelessHouseholdListDeps;
            JobHandle movedInHouseholdListDeps;
            JobHandle deps;
            FindPropertyJob findPropertyJobData = new FindPropertyJob
            {
                m_HomelessHouseholdEntities =
                    m_HomelessHouseholdQuery.ToEntityListAsync(World.UpdateAllocator.ToAllocator,
                        out homelessHouseholdListDeps),
                m_MovedInHouseholdEntities =
                    m_HouseholdQuery.ToEntityListAsync(World.UpdateAllocator.ToAllocator,
                        out movedInHouseholdListDeps),
                m_CachedPropertyInfo = cachedPropertyInfo,
                m_BuildingDatas = SystemAPI.GetComponentLookup<BuildingData>(isReadOnly: true),
                m_PropertiesOnMarket = SystemAPI.GetComponentLookup<PropertyOnMarket>(isReadOnly: true),
                m_Availabilities = SystemAPI.GetBufferLookup<ResourceAvailability>(isReadOnly: true),
                m_SpawnableDatas = SystemAPI.GetComponentLookup<SpawnableBuildingData>(isReadOnly: true),
                m_BuildingProperties = SystemAPI.GetComponentLookup<BuildingPropertyData>(isReadOnly: true),
                m_Buildings = SystemAPI.GetComponentLookup<Building>(isReadOnly: true),
                m_PathInformationBuffers = SystemAPI.GetBufferLookup<PathInformations>(isReadOnly: true),
                m_PrefabRefs = SystemAPI.GetComponentLookup<PrefabRef>(isReadOnly: true),
                m_ServiceCoverages = SystemAPI.GetBufferLookup<Game.Net.ServiceCoverage>(isReadOnly: true),
                m_Workers = SystemAPI.GetComponentLookup<Worker>(isReadOnly: true),
                m_Students = SystemAPI.GetComponentLookup<Game.Citizens.Student>(isReadOnly: true),
                m_PropertyRenters = SystemAPI.GetComponentLookup<PropertyRenter>(isReadOnly: true),
                m_HomelessHouseholds = SystemAPI.GetComponentLookup<HomelessHousehold>(isReadOnly: true),
                m_Citizens = SystemAPI.GetComponentLookup<Citizen>(isReadOnly: true),
                m_Crimes = SystemAPI.GetComponentLookup<CrimeProducer>(isReadOnly: true),
                m_Lockeds = SystemAPI.GetComponentLookup<Locked>(isReadOnly: true),
                m_Transforms = SystemAPI.GetComponentLookup<Transform>(isReadOnly: true),
                m_CityModifiers = SystemAPI.GetBufferLookup<CityModifier>(isReadOnly: true),
                m_HealthProblems = SystemAPI.GetComponentLookup<HealthProblem>(isReadOnly: true),
                m_Abandoneds = SystemAPI.GetComponentLookup<Abandoned>(isReadOnly: true),
                m_Parks = SystemAPI.GetComponentLookup<Game.Buildings.Park>(isReadOnly: true),
                m_OwnedVehicles = SystemAPI.GetBufferLookup<OwnedVehicle>(isReadOnly: true),
                m_ElectricityConsumers = SystemAPI.GetComponentLookup<ElectricityConsumer>(isReadOnly: true),
                m_WaterConsumers = SystemAPI.GetComponentLookup<WaterConsumer>(isReadOnly: true),
                m_GarbageProducers = SystemAPI.GetComponentLookup<GarbageProducer>(isReadOnly: true),
                m_MailProducers = SystemAPI.GetComponentLookup<MailProducer>(isReadOnly: true),
                m_Households = SystemAPI.GetComponentLookup<Household>(isReadOnly: true),
                m_CurrentBuildings = SystemAPI.GetComponentLookup<CurrentBuilding>(isReadOnly: true),
                m_CurrentTransports = SystemAPI.GetComponentLookup<CurrentTransport>(isReadOnly: true),
                m_PathInformations = SystemAPI.GetComponentLookup<PathInformation>(isReadOnly: true),
                m_CitizenBuffers = SystemAPI.GetBufferLookup<HouseholdCitizen>(isReadOnly: true),
                m_PropertySeekers = SystemAPI.GetComponentLookup<PropertySeeker>(isReadOnly: false),
                m_PollutionMap = groundPollutionMap,
                m_AirPollutionMap = airPollutionMap,
                m_NoiseMap = noisePollutionMap,
                m_TelecomCoverages = telecomCoverageData,
                m_ResidentialPropertyData = m_CountResidentialPropertySystem.GetResidentialPropertyData(),
                m_HealthcareParameters = m_HealthcareParameterQuery.GetSingleton<HealthcareParameterData>(),
                m_ParkParameters = m_ParkParameterQuery.GetSingleton<ParkParameterData>(),
                m_EducationParameters = m_EducationParameterQuery.GetSingleton<EducationParameterData>(),
                m_TelecomParameters = m_TelecomParameterQuery.GetSingleton<TelecomParameterData>(),
                m_GarbageParameters = m_GarbageParameterQuery.GetSingleton<GarbageParameterData>(),
                m_PoliceParameters = m_PoliceParameterQuery.GetSingleton<PoliceConfigurationData>(),
                m_CitizenHappinessParameterData =
                    m_CitizenHappinessParameterQuery.GetSingleton<CitizenHappinessParameterData>(),
                m_TaxRates = m_TaxSystem.GetTaxRates(),
                m_EconomyParameters = m_EconomyParameterQuery.GetSingleton<EconomyParameterData>(),
                m_SimulationFrame = m_SimulationSystem.frameIndex,
                m_RentActionQueue = m_PropertyProcessingSystem.GetRentActionQueue(out deps).AsParallelWriter(),
                m_City = m_CitySystem.City,
                m_PathfindQueue = m_PathfindSetupSystem.GetQueue(this, 80, 16).AsParallelWriter(),
                m_CommandBuffer = m_EndFrameBarrier.CreateCommandBuffer(),
                m_TripPriorityParameters = m_TripPriorityParametersQuery.GetSingleton<TripPriorityParametersData>(),
                m_DynamicFindHomeMaxCost = Mod.Instance.Settings.FindHomeMaxCost,
                m_MaxProcessHomelessPerUpdate = Mod.Instance.Settings.HomelessSeekerCap,
                m_MaxProcessNormalPerUpdate = Mod.Instance.Settings.HomeSeekerCap,
#if DEBUG
                m_DebugStartFindHomeHomelessCounter = m_DebugStartFindHomeHomelessCounter.ToConcurrent(),
                m_DebugStartFindHomeNormalCounter = m_DebugStartFindHomeNormalCounter.ToConcurrent(),
                m_DebugRetryInvalidTargetCounter = m_DebugRetryInvalidTargetCounter.ToConcurrent(),
                m_DebugMoveAwayNoPropertyCounter = m_DebugMoveAwayNoPropertyCounter.ToConcurrent(),
                m_DebugKeptOldHomeCounter = m_DebugKeptOldHomeCounter.ToConcurrent(),
                m_DebugRentedNewPropertyCounter = m_DebugRentedNewPropertyCounter.ToConcurrent()
#endif
            };
            JobHandle prepareJobHandle = preparePropertyJobData.ScheduleParallel(m_FreePropertyQuery,
                JobUtils.CombineDependencies(Dependency, groundPollutionDependencies, noisePollutionDependencies,
                    airPollutionDependencies, telecomDependencies));
            JobHandle findPropertyHandle = findPropertyJobData.Schedule(JobUtils.CombineDependencies(prepareJobHandle,
                movedInHouseholdListDeps, homelessHouseholdListDeps, deps));
            m_PropertyProcessingSystem.AddWriter(findPropertyHandle);
#if DEBUG
            SumDebugCountersJob sumDebugJob = new SumDebugCountersJob
            {
                m_DebugStartFindHomeHomelessCounter = m_DebugStartFindHomeHomelessCounter,
                m_DebugStartFindHomeNormalCounter = m_DebugStartFindHomeNormalCounter,
                m_DebugRetryInvalidTargetCounter = m_DebugRetryInvalidTargetCounter,
                m_DebugMoveAwayNoPropertyCounter = m_DebugMoveAwayNoPropertyCounter,
                m_DebugKeptOldHomeCounter = m_DebugKeptOldHomeCounter,
                m_DebugRentedNewPropertyCounter = m_DebugRentedNewPropertyCounter,
                m_DebugStartFindHomeHomeless = m_DebugStartFindHomeHomeless,
                m_DebugStartFindHomeNormal = m_DebugStartFindHomeNormal,
                m_DebugRetryInvalidTarget = m_DebugRetryInvalidTarget,
                m_DebugMoveAwayNoProperty = m_DebugMoveAwayNoProperty,
                m_DebugKeptOldHome = m_DebugKeptOldHome,
                m_DebugRentedNewProperty = m_DebugRentedNewProperty
            };
            Dependency = sumDebugJob.Schedule(findPropertyHandle);
#else
            Dependency = findPropertyHandle;
#endif
            m_EndFrameBarrier.AddJobHandleForProducer(Dependency);
            m_PathfindSetupSystem.AddQueueWriter(Dependency);
            m_AirPollutionSystem.AddReader(Dependency);
            m_NoisePollutionSystem.AddReader(Dependency);
            m_GroundPollutionSystem.AddReader(Dependency);
            m_TelecomCoverageSystem.AddReader(Dependency);
            m_TaxSystem.AddReader(Dependency);
            cachedPropertyInfo.Dispose(Dependency);
        }

        #endregion

        #region Jobs

        /// <summary>
        /// [Job] PreparePropertyJob: 生成所有可用房源的缓存数据。
        /// <para>
        /// 核心职责：遍历地图上所有具有空位能力的建筑（普通住宅 或 收容所），
        /// 预先计算并缓存每个建筑的基础物理质量（GenericApartmentQuality）和其实际剩余空位（freeCapacity）。
        /// 这些属性与找房家庭的具体情况无关，预先缓存后可以避免在后续数以万计的找房循环中重复计算
        /// （例如复杂的污染、服务覆盖面积计算等），极大地提升了系统性能。
        /// </para>
        /// </summary>
        [BurstCompile]
        private struct PreparePropertyJob : IJobChunk
        {
            [ReadOnly] public EntityTypeHandle m_EntityType;
            [ReadOnly] public ComponentLookup<BuildingPropertyData> m_BuildingProperties;
            [ReadOnly] public ComponentLookup<PrefabRef> m_Prefabs;
            [ReadOnly] public BufferLookup<Renter> m_Renters;
            [ReadOnly] public ComponentLookup<Abandoned> m_Abandoneds;
            [ReadOnly] public ComponentLookup<Game.Buildings.Park> m_Parks;
            [ReadOnly] public ComponentLookup<BuildingData> m_BuildingDatas;
            [ReadOnly] public ComponentLookup<ParkData> m_ParkDatas;
            [ReadOnly] public ComponentLookup<Household> m_Households;
            [ReadOnly] public ComponentLookup<Building> m_Buildings;
            [ReadOnly] public ComponentLookup<SpawnableBuildingData> m_SpawnableDatas;
            [ReadOnly] public ComponentLookup<BuildingPropertyData> m_BuildingPropertyData;
            [ReadOnly] public BufferLookup<Game.Net.ServiceCoverage> m_ServiceCoverages;
            [ReadOnly] public ComponentLookup<CrimeProducer> m_Crimes;
            [ReadOnly] public ComponentLookup<Transform> m_Transforms;
            [ReadOnly] public ComponentLookup<Locked> m_Locked;
            [ReadOnly] public BufferLookup<CityModifier> m_CityModifiers;
            [ReadOnly] public ComponentLookup<ElectricityConsumer> m_ElectricityConsumers;
            [ReadOnly] public ComponentLookup<WaterConsumer> m_WaterConsumers;
            [ReadOnly] public ComponentLookup<GarbageProducer> m_GarbageProducers;
            [ReadOnly] public ComponentLookup<MailProducer> m_MailProducers;
            [ReadOnly] public NativeArray<AirPollution> m_AirPollutionMap;
            [ReadOnly] public NativeArray<GroundPollution> m_PollutionMap;
            [ReadOnly] public NativeArray<NoisePollution> m_NoiseMap;
            [ReadOnly] public CellMapData<TelecomCoverage> m_TelecomCoverages;
            public HealthcareParameterData m_HealthcareParameters;
            public ParkParameterData m_ParkParameters;
            public EducationParameterData m_EducationParameters;
            public TelecomParameterData m_TelecomParameters;
            public GarbageParameterData m_GarbageParameters;
            public PoliceConfigurationData m_PoliceParameters;
            public CitizenHappinessParameterData m_CitizenHappinessParameterData;
            public Entity m_City;

            public NativeParallelHashMap<Entity, CachedPropertyInformation>.ParallelWriter m_PropertyData;

            /// <summary>
            /// 🏠 计算建筑当前还能容纳的家庭数量或无家可归者数量。
            /// </summary>
            private int CalculateFree(Entity propertyEntity)
            {
                Entity propertyPrefab = m_Prefabs[propertyEntity].m_Prefab;
                int freeCapacity = 0;

                // ⛺ 如果是废弃建筑或允许流浪汉居住的公园，则按收容所计算空位
                if (m_BuildingDatas.HasComponent(propertyPrefab) &&
                    (m_Abandoneds.HasComponent(propertyEntity) ||
                     (m_Parks.HasComponent(propertyEntity) &&
                      m_ParkDatas[propertyPrefab].m_AllowHomeless)))
                {
                    // 将剩余容量正确赋值给 freeCapacity
                    freeCapacity =
                        BuildingUtils.GetShelterHomelessCapacity(propertyPrefab, ref m_BuildingDatas,
                            ref m_BuildingPropertyData) - m_Renters[propertyEntity].Length;
                }
                // 🏘️ 如果是普通住宅，按户数计算空位
                else if (m_BuildingProperties.HasComponent(propertyPrefab))
                {
                    BuildingPropertyData buildingPropertyData = m_BuildingProperties[propertyPrefab];
                    DynamicBuffer<Renter> rentersBuffer = m_Renters[propertyEntity];
                    freeCapacity = buildingPropertyData.CountProperties(AreaType.Residential);

                    for (int i = 0; i < rentersBuffer.Length; i++)
                    {
                        Entity renterEntity = rentersBuffer[i].m_Renter;
                        // 这里判断是否为家庭Household，主要是排除商业等其他类型的租户（如果是混合建筑）
                        if (m_Households.HasComponent(renterEntity))
                        {
                            freeCapacity--;
                        }
                    }
                }

                return freeCapacity;
            }

            /// <summary>
            /// 🔄 遍历处理拥有空闲房屋的建筑 Chunk。
            /// </summary>
            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask,
                in v128 chunkEnabledMask)
            {
                NativeArray<Entity> chunkEntities = chunk.GetNativeArray(m_EntityType);
                for (int i = 0; i < chunkEntities.Length; i++)
                {
                    Entity propertyEntity = chunkEntities[i];
                    int freeCapacity = CalculateFree(propertyEntity);

                    // 🌟 只有有空位的房子才值得缓存其物理质量
                    if (freeCapacity > 0)
                    {
                        Entity propertyPrefab = m_Prefabs[propertyEntity].m_Prefab;
                        Building buildingData = m_Buildings[propertyEntity];

                        Entity healthcareServicePrefab = m_HealthcareParameters.m_HealthcareServicePrefab;
                        Entity parkServicePrefab = m_ParkParameters.m_ParkServicePrefab;
                        Entity educationServicePrefab = m_EducationParameters.m_EducationServicePrefab;
                        Entity telecomServicePrefab = m_TelecomParameters.m_TelecomServicePrefab;
                        Entity garbageServicePrefab = m_GarbageParameters.m_GarbageServicePrefab;
                        Entity policeServicePrefab = m_PoliceParameters.m_PoliceServicePrefab;
                        DynamicBuffer<CityModifier> cityModifiers = m_CityModifiers[m_City];

                        // 📊 计算该套公寓的客观通用指标 (GenericApartmentQuality)
                        XCellMapSystemRe.GenericApartmentQuality apartmentQuality =
                            XCellMapSystemRe.GetGenericApartmentQuality(propertyEntity, propertyPrefab,
                                ref buildingData, ref m_BuildingProperties, ref m_BuildingDatas,
                                ref m_SpawnableDatas, ref m_Crimes, ref m_ServiceCoverages,
                                ref m_Locked, ref m_ElectricityConsumers, ref m_WaterConsumers,
                                ref m_GarbageProducers, ref m_MailProducers, ref m_Transforms,
                                ref m_Abandoneds, m_PollutionMap, m_AirPollutionMap, m_NoiseMap,
                                m_TelecomCoverages, cityModifiers, healthcareServicePrefab, parkServicePrefab,
                                educationServicePrefab, telecomServicePrefab, garbageServicePrefab, policeServicePrefab,
                                m_CitizenHappinessParameterData, m_GarbageParameters);

                        // 💾 提交到缓存供后续的单人找房线程高速调用
                        m_PropertyData.TryAdd(propertyEntity, new CachedPropertyInformation
                        {
                            free = freeCapacity,
                            quality = apartmentQuality
                        });
                    }
                }
            }
        }

        /// <summary>
        /// [Job] FindPropertyJob: 收集所有有需求的家庭（由于破产、刚搬入或改善型需求），
        /// 评估其经济状况并整理其找房参数，最终封装放入 PathfindSetupQueue 队列中交给底层 A* 寻路。
        /// <para>
        /// 注意：由于目前采用了 IJob 而不是 IJobChunk，且未通过任何 NativeArray 切分，
        /// 这个 Job 实际上是【单线程顺序执行】的。
        /// 这虽然避免了操作同一 CommandBuffer 及 NativeQueue 时的资源竞争（竞态条件），
        /// 但当城市规模达百万级、单帧需处理几千个家庭迁徙时，该单步 Job 虽然异步运行在 Worker 线程，单线程顺序执行仍会拉长关键路径耗时。
        /// </para>
        /// </summary>
        [BurstCompile]
        private struct FindPropertyJob : IJob
        {
            public NativeList<Entity> m_HomelessHouseholdEntities;
            public NativeList<Entity> m_MovedInHouseholdEntities;

            public NativeParallelHashMap<Entity, CachedPropertyInformation> m_CachedPropertyInfo;
            [ReadOnly] public ComponentLookup<BuildingData> m_BuildingDatas;
            [ReadOnly] public ComponentLookup<PropertyOnMarket> m_PropertiesOnMarket;
            [ReadOnly] public BufferLookup<PathInformations> m_PathInformationBuffers;
            [ReadOnly] public ComponentLookup<PrefabRef> m_PrefabRefs;
            [ReadOnly] public ComponentLookup<Building> m_Buildings;
            [ReadOnly] public ComponentLookup<Worker> m_Workers;
            [ReadOnly] public ComponentLookup<Game.Citizens.Student> m_Students;
            [ReadOnly] public ComponentLookup<BuildingPropertyData> m_BuildingProperties;
            [ReadOnly] public ComponentLookup<SpawnableBuildingData> m_SpawnableDatas;
            [ReadOnly] public ComponentLookup<PropertyRenter> m_PropertyRenters;
            [ReadOnly] public BufferLookup<ResourceAvailability> m_Availabilities;
            [ReadOnly] public BufferLookup<Game.Net.ServiceCoverage> m_ServiceCoverages;
            [ReadOnly] public ComponentLookup<HomelessHousehold> m_HomelessHouseholds;
            [ReadOnly] public ComponentLookup<Citizen> m_Citizens;
            [ReadOnly] public ComponentLookup<CrimeProducer> m_Crimes;
            [ReadOnly] public ComponentLookup<Transform> m_Transforms;
            [ReadOnly] public ComponentLookup<Locked> m_Lockeds;
            [ReadOnly] public BufferLookup<CityModifier> m_CityModifiers;
            [ReadOnly] public ComponentLookup<HealthProblem> m_HealthProblems;
            [ReadOnly] public ComponentLookup<Game.Buildings.Park> m_Parks;
            [ReadOnly] public ComponentLookup<Abandoned> m_Abandoneds;
            [ReadOnly] public BufferLookup<OwnedVehicle> m_OwnedVehicles;
            [ReadOnly] public ComponentLookup<ElectricityConsumer> m_ElectricityConsumers;
            [ReadOnly] public ComponentLookup<WaterConsumer> m_WaterConsumers;
            [ReadOnly] public ComponentLookup<GarbageProducer> m_GarbageProducers;
            [ReadOnly] public ComponentLookup<MailProducer> m_MailProducers;
            [ReadOnly] public ComponentLookup<Household> m_Households;
            [ReadOnly] public ComponentLookup<CurrentBuilding> m_CurrentBuildings;
            [ReadOnly] public ComponentLookup<CurrentTransport> m_CurrentTransports;
            [ReadOnly] public ComponentLookup<PathInformation> m_PathInformations;
            [ReadOnly] public BufferLookup<HouseholdCitizen> m_CitizenBuffers;
            public ComponentLookup<PropertySeeker> m_PropertySeekers;
            [ReadOnly] public NativeArray<AirPollution> m_AirPollutionMap;
            [ReadOnly] public NativeArray<GroundPollution> m_PollutionMap;
            [ReadOnly] public NativeArray<NoisePollution> m_NoiseMap;
            [ReadOnly] public CellMapData<TelecomCoverage> m_TelecomCoverages;
            [ReadOnly] public NativeArray<int> m_TaxRates;
            [ReadOnly] public CountResidentialPropertySystem.ResidentialPropertyData m_ResidentialPropertyData;
            [ReadOnly] public HealthcareParameterData m_HealthcareParameters;
            [ReadOnly] public ParkParameterData m_ParkParameters;
            [ReadOnly] public EducationParameterData m_EducationParameters;
            [ReadOnly] public TelecomParameterData m_TelecomParameters;
            [ReadOnly] public GarbageParameterData m_GarbageParameters;
            [ReadOnly] public PoliceConfigurationData m_PoliceParameters;
            [ReadOnly] public CitizenHappinessParameterData m_CitizenHappinessParameterData;
            [ReadOnly] public EconomyParameterData m_EconomyParameters;
            [ReadOnly] public uint m_SimulationFrame;
            public EntityCommandBuffer m_CommandBuffer;
            [ReadOnly] public Entity m_City;
            public NativeQueue<SetupQueueItem>.ParallelWriter m_PathfindQueue;
            public NativeQueue<RentAction>.ParallelWriter m_RentActionQueue;
            [ReadOnly] public TripPriorityParametersData m_TripPriorityParameters;
            public float m_DynamicFindHomeMaxCost;
            public int m_MaxProcessHomelessPerUpdate;
            public int m_MaxProcessNormalPerUpdate;
#if DEBUG
            public NativeCounter.Concurrent m_DebugStartFindHomeHomelessCounter;
            public NativeCounter.Concurrent m_DebugStartFindHomeNormalCounter;
            public NativeCounter.Concurrent m_DebugRetryInvalidTargetCounter;
            public NativeCounter.Concurrent m_DebugMoveAwayNoPropertyCounter;
            public NativeCounter.Concurrent m_DebugKeptOldHomeCounter;
            public NativeCounter.Concurrent m_DebugRentedNewPropertyCounter;
#endif

            /// <summary>
            /// 🧳 构造寻找新家的参数（起点、方法、权重及目标分）并发出寻路请求。
            /// </summary>
            private void StartHomeFinding(Entity householdEntity, Entity commuteCitizen, Entity targetLocation,
                Entity oldHome, float minimumScore, bool targetIsOrigin,
                DynamicBuffer<HouseholdCitizen> householdCitizens)
            {
                m_CommandBuffer.AddComponent(householdEntity, new PathInformation
                {
                    m_State = PathFlags.Pending
                });
                Household householdData = m_Households[householdEntity];
                PathfindWeights weights = default(PathfindWeights);

                // 🚶‍♂️ 如果有指定的通勤者（比如第一份工作的成年人或上学的孩子）
                if (m_Citizens.TryGetComponent(commuteCitizen, out var commuteCitizenData))
                {
                    weights = CitizenUtils.GetPathfindWeights(commuteCitizenData, householdData,
                        householdCitizens.Length);
                }
                else
                {
                    // 👨‍👩‍👧‍👦 如果没有工作的人（例如纯老人家庭），则综合计算所有家庭成员的通勤权重偏好
                    for (int i = 0; i < householdCitizens.Length; i++)
                    {
                        // 反编译修复：读取 m_Citizens[householdCitizens[i].m_Citizen]（避免误用未赋值的外层局部变量）
                        // 防御性检查：防止已销毁但未清理的 citizen entity 导致 IndexOutOfRange
                        if (!m_Citizens.HasComponent(householdCitizens[i].m_Citizen)) continue;
                        Citizen citizenDataObj = m_Citizens[householdCitizens[i].m_Citizen];
                        weights.m_Value += CitizenUtils
                            .GetPathfindWeights(citizenDataObj, householdData, householdCitizens.Length)
                            .m_Value;
                    }

                    weights.m_Value *= 1f / householdCitizens.Length;
                }

                PathfindParameters parameters = new PathfindParameters
                {
                    m_MaxSpeed = 111.111115f,
                    m_WalkSpeed = 1.6666667f,
                    m_Weights = weights,
                    m_Methods = (PathMethod.Pedestrian | PathMethod.PublicTransportDay),
                    m_MaxCost = m_DynamicFindHomeMaxCost,
                    m_PathfindFlags = (PathfindFlags.Simplified | PathfindFlags.IgnorePath)
                };

                // 📍 A点：通勤地点（工作或学校所在地）
                SetupQueueTarget targetLocationTarget = new SetupQueueTarget
                {
                    m_Type = SetupTargetType.CurrentLocation,
                    m_Methods = PathMethod.Pedestrian,
                    m_Entity = targetLocation
                };

                // 📍 B点：未知的找房目标
                SetupQueueTarget findHomeTarget = new SetupQueueTarget
                {
                    m_Type = SetupTargetType.FindHome,
                    m_Methods = PathMethod.Pedestrian,
                    m_Entity = householdEntity,
                    m_Entity2 = oldHome,
                    m_Value2 = minimumScore
                };

                // 🚗 如果家庭拥有车辆，允许通过道路通行
                if (m_OwnedVehicles.TryGetBuffer(householdEntity, out var ownedVehiclesBuffer) &&
                    ownedVehiclesBuffer.Length != 0)
                {
                    parameters.m_Methods |= (PathMethod)(targetIsOrigin ? 8194 : 8198);
                    parameters.m_ParkingSize = float.MinValue;
                    parameters.m_IgnoredRules |= RuleFlags.ForbidCombustionEngines | RuleFlags.ForbidHeavyTraffic |
                                                 RuleFlags.ForbidSlowTraffic | RuleFlags.AvoidBicycles;
                    targetLocationTarget.m_Methods |= PathMethod.Road | PathMethod.MediumRoad;
                    targetLocationTarget.m_RoadTypes |= RoadTypes.Car;
                    findHomeTarget.m_Methods |= PathMethod.Road | PathMethod.MediumRoad;
                    findHomeTarget.m_RoadTypes |= RoadTypes.Car;
                }

                if (targetIsOrigin)
                {
                    parameters.m_MaxSpeed.y = 277.77777f;
                    parameters.m_Methods |= PathMethod.Taxi | PathMethod.PublicTransportNight;
                    parameters.m_TaxiIgnoredRules = VehicleUtils.GetIgnoredPathfindRulesTaxiDefaults();
                }
                else
                {
                    CommonUtils.Swap(ref targetLocationTarget, ref findHomeTarget);
                }

                parameters.m_MaxResultCount = 10;
                parameters.m_PathfindFlags |= (PathfindFlags)(targetIsOrigin ? 256 : 128);
                m_CommandBuffer.AddBuffer<PathInformations>(householdEntity).Add(new PathInformations
                {
                    m_State = PathFlags.Pending
                });
                SetupQueueItem queueItem =
                    new SetupQueueItem(householdEntity, parameters, targetLocationTarget, findHomeTarget);
                m_PathfindQueue.Enqueue(queueItem);
            }

            /// <summary>
            /// 🏢 寻找该家庭中第一个有工作地点或学校地点的成员。
            /// 其地点会被当作评价住宅地段优劣时的通勤参考中心 (Commute Center)。
            /// </summary>
            private Entity GetFirstWorkplaceOrSchool(DynamicBuffer<HouseholdCitizen> householdCitizens,
                ref Entity commuteCitizen)
            {
                for (int i = 0; i < householdCitizens.Length; i++)
                {
                    commuteCitizen = householdCitizens[i].m_Citizen;
                    if (m_Workers.HasComponent(commuteCitizen))
                    {
                        return m_Workers[commuteCitizen].m_Workplace;
                    }

                    if (m_Students.HasComponent(commuteCitizen))
                    {
                        return m_Students[commuteCitizen].m_School;
                    }
                }

                return Entity.Null;
            }

            /// <summary>
            /// 🧍 获取成员目前的实际物理地点。
            /// </summary>
            private Entity GetCurrentLocation(DynamicBuffer<HouseholdCitizen> householdCitizens)
            {
                for (int i = 0; i < householdCitizens.Length; i++)
                {
                    if (m_CurrentBuildings.TryGetComponent(householdCitizens[i].m_Citizen,
                            out var currentBuildingData))
                    {
                        return currentBuildingData.m_CurrentBuilding;
                    }

                    if (m_CurrentTransports.TryGetComponent(householdCitizens[i].m_Citizen,
                            out var currentTransportData))
                    {
                        return currentTransportData.m_CurrentTransport;
                    }
                }

                return Entity.Null;
            }

            /// <summary>
            /// IJob 只有一个总控制流。
            /// 顺序处理最多 m_MaxProcessHomelessPerUpdate 户流浪家庭，
            /// 以及 m_MaxProcessNormalPerUpdate 户常规搬家家庭。
            /// </summary>
            public void Execute()
            {
                int count = 0;
                for (int i = 0; i < m_HomelessHouseholdEntities.Length; i++)
                {
                    Entity householdEntity = m_HomelessHouseholdEntities[i];
                    if (ProcessFindHome(householdEntity))
                    {
                        count++;
                    }

                    if (count >= m_MaxProcessHomelessPerUpdate)
                    {
                        break;
                    }
                }

                count = 0;
                for (int j = 0; j < m_MovedInHouseholdEntities.Length; j++)
                {
                    Entity householdEntity2 = m_MovedInHouseholdEntities[j];
                    if (ProcessFindHome(householdEntity2))
                    {
                        count++;
                    }

                    if (count >= m_MaxProcessNormalPerUpdate)
                    {
                        break;
                    }
                }
            }

            /// <summary>
            /// 🚦 单个家庭的寻房状态判定与启动逻辑。
            /// </summary>
            private bool ProcessFindHome(Entity householdEntity)
            {
                DynamicBuffer<HouseholdCitizen> householdCitizens = m_CitizenBuffers[householdEntity];
                if (householdCitizens.Length == 0)
                {
                    return false;
                }

                PropertySeeker propertySeeker = m_PropertySeekers[householdEntity];
                int householdIncome = EconomyUtils.GetHouseholdIncome(householdCitizens, ref m_Workers,
                    ref m_Citizens,
                    ref m_HealthProblems, ref m_EconomyParameters, m_TaxRates);

                // 1. 📬 如果已经申请寻路且寻路引擎有返回结果，则前往处理
                if (m_PathInformationBuffers.TryGetBuffer(householdEntity, out var pathInformations))
                {
                    ProcessPathInformations(householdEntity, pathInformations, propertySeeker, householdCitizens,
                        householdIncome);
                    return false;
                }

                Entity householdHomeBuilding = BuildingUtils.GetHouseholdHomeBuilding(householdEntity,
                    ref m_PropertyRenters, ref m_HomelessHouseholds);

                // --- 📉 2. 预估当前住房分数 ---
                // 使用复杂的 GetPropertyScore 判断现在的居住条件的各项指标基线。
                float bestPropertyScore = ((householdHomeBuilding != Entity.Null)
                    ? XCellMapSystemRe.GetPropertyScore(householdHomeBuilding, householdEntity,
                        householdCitizens, ref m_PrefabRefs, ref m_BuildingProperties, ref m_Buildings,
                        ref m_BuildingDatas, ref m_Households, ref m_Citizens, ref m_Students,
                        ref m_Workers, ref m_SpawnableDatas, ref m_Crimes, ref m_ServiceCoverages,
                        ref m_Lockeds, ref m_ElectricityConsumers, ref m_WaterConsumers,
                        ref m_GarbageProducers, ref m_MailProducers, ref m_Transforms,
                        ref m_Abandoneds, ref m_Parks, ref m_Availabilities, m_TaxRates,
                        m_PollutionMap, m_AirPollutionMap, m_NoiseMap, m_TelecomCoverages,
                        m_CityModifiers[m_City], m_HealthcareParameters.m_HealthcareServicePrefab,
                        m_ParkParameters.m_ParkServicePrefab, m_EducationParameters.m_EducationServicePrefab,
                        m_TelecomParameters.m_TelecomServicePrefab,
                        m_GarbageParameters.m_GarbageServicePrefab, m_PoliceParameters.m_PoliceServicePrefab,
                        m_CitizenHappinessParameterData, m_GarbageParameters)
                    : float.NegativeInfinity);

                // 😿 3. 流浪汉大逃亡逻辑：
                if (householdHomeBuilding == Entity.Null &&
                    propertySeeker.m_LastPropertySeekFrame +
                    kFindPropertyCoolDown > m_SimulationFrame)
                {
                    // 若当前无住房且尚在找房冷却期内，同时城市中几乎没有可用空房子 (<MinFreeResidentialProperties)，此户直接搬离城市
                    if (m_PathInformations.TryGetComponent(householdEntity, out var pathInfo) &&
                        pathInfo.m_State != PathFlags.Pending &&
                        math.csum(m_ResidentialPropertyData.m_FreeProperties) < m_EconomyParameters.m_MinFreeResidentialProperties)
                    {
#if DEBUG
                        m_DebugMoveAwayNoPropertyCounter.Increment();
#endif
                        CitizenUtils.HouseholdMoveAway(m_CommandBuffer, householdEntity);
                    }

                    return false;
                }

                // 🗺️ 4. 寻找起点：用于测算去新家的通勤距离
                Entity commuteCitizen = Entity.Null;
                Entity firstWorkplaceOrSchool = GetFirstWorkplaceOrSchool(householdCitizens, ref commuteCitizen);
                bool isWorkplaceNull = firstWorkplaceOrSchool == Entity.Null;

                // 如果没有工作，就从当前物理站点的地点开始寻找计算
                Entity targetLocation =
                    (isWorkplaceNull ? GetCurrentLocation(householdCitizens) : firstWorkplaceOrSchool);
                if (householdHomeBuilding == Entity.Null && targetLocation == Entity.Null)
                {
#if DEBUG
                    m_DebugMoveAwayNoPropertyCounter.Increment();
#endif
                    CitizenUtils.HouseholdMoveAway(m_CommandBuffer, householdEntity);
                    return false;
                }

                // 🚀 5. 设置参数并启动寻找
                propertySeeker.m_TargetProperty = firstWorkplaceOrSchool;
                propertySeeker.m_BestProperty = householdHomeBuilding;
                propertySeeker.m_BestPropertyScore = bestPropertyScore;
                propertySeeker.m_LastPropertySeekFrame = m_SimulationFrame;
                m_PropertySeekers[householdEntity] = propertySeeker;
#if DEBUG
                if (m_HomelessHouseholds.HasComponent(householdEntity))
                {
                    m_DebugStartFindHomeHomelessCounter.Increment();
                }
                else
                {
                    m_DebugStartFindHomeNormalCounter.Increment();
                }
#endif
                StartHomeFinding(householdEntity, commuteCitizen, targetLocation, householdHomeBuilding,
                    propertySeeker.m_BestPropertyScore, isWorkplaceNull, householdCitizens);
                return true;
            }

            /// <summary>
            /// 🏁 收到底层 A* 引擎的寻路结果后，处理最终入住 (RentAction)
            /// 或判定寻路彻底失败并让由于极度困顿或绝望之极的家庭离开该座城市。
            /// </summary>
            private void ProcessPathInformations(Entity householdEntity,
                DynamicBuffer<PathInformations> pathInformations, PropertySeeker propertySeeker,
                DynamicBuffer<HouseholdCitizen> householdCitizens, int income)
            {
                int pathIndex = 0;
                PathInformations pathInfo = pathInformations[pathIndex];
                if ((pathInfo.m_State & PathFlags.Pending) != 0)
                {
                    return; // ⏳ 正在寻找中，直接跳过等这一帧结束
                }

                m_CommandBuffer.RemoveComponent<PathInformations>(householdEntity);
                bool hasTargetProperty = propertySeeker.m_TargetProperty != Entity.Null;
                Entity candidateProperty = (hasTargetProperty ? pathInfo.m_Origin : pathInfo.m_Destination);
                bool noFreeProperty = false;

                // 🔍 阶段1：验证寻路结果是否有效
                // A* 返回的结果是从 CustomSetupFindHomeJob 中挑选的最多10个距离最优解
                // 需要再次查验这套房子现在究竟是否仍旧真的还有空位，因为可能就在这几帧间被别人捷足先登了
                while (!m_CachedPropertyInfo.ContainsKey(candidateProperty) ||
                       m_CachedPropertyInfo[candidateProperty].free <= 0)
                {
                    pathIndex++;
                    if (pathInformations.Length > pathIndex)
                    {
                        pathInfo = pathInformations[pathIndex];
                        candidateProperty = (hasTargetProperty ? pathInfo.m_Origin : pathInfo.m_Destination);
                        continue;
                    }

                    candidateProperty = Entity.Null;
                    noFreeProperty = true;
                    break;
                }

                // ⛔ 如果找到的全满或者无有效目标，意味着本次寻路扑空，暂时罢手
                if (noFreeProperty && pathInformations.Length != 0 && pathInformations[0].m_Destination != Entity.Null)
                {
                    return;
                }

                // ⚖️ 阶段2：评估最终候选目标的综合总分，通过 GetPropertyScoreWithCachedQuality
                // 复用 PreparePropertyJob 预缓存的 GenericApartmentQuality 数据，
                // 综合判断是否值得真正下发搬入这套房子。
                float targetPropertyScore = float.NegativeInfinity;
                if (candidateProperty != Entity.Null && m_CachedPropertyInfo.ContainsKey(candidateProperty) &&
                    m_CachedPropertyInfo[candidateProperty].free > 0)
                {
                    // === [MOD OPT] 复用 PreparePropertyJob 预缓存的 GenericApartmentQuality ===
                    // candidateProperty 此处必然已被 PreparePropertyJob 收录（上方 free>0 已校验），
                    // 其 quality 是按建筑的纯函数计算、与家庭和占用率无关，同帧只读快照下与重算等价。
                    // 改走 GetPropertyScoreWithCachedQuality 跳过昂贵的 GetGenericApartmentQuality 重算。
                    CachedPropertyInformation cachedTarget = m_CachedPropertyInfo[candidateProperty];
                    targetPropertyScore = XCellMapSystemRe.GetPropertyScoreWithCachedQuality(candidateProperty,
                        householdEntity, householdCitizens, in cachedTarget.quality,
                        ref m_Buildings, ref m_Households, ref m_Citizens, ref m_Students,
                        ref m_Workers, ref m_ServiceCoverages, ref m_Abandoneds, ref m_Parks,
                        ref m_Availabilities, m_TaxRates, m_CityModifiers[m_City],
                        m_CitizenHappinessParameterData);
                }

                // ❌ 阶段3：权衡比对阶段
                // 候选目标分数如果还不如自己现在房子舒服（也可能是分数过低为负无穷），就放弃本次找房结果继续留在现有的家
                if (targetPropertyScore < propertySeeker.m_BestPropertyScore)
                {
                    candidateProperty = propertySeeker.m_BestProperty;
                }

                bool isMovedIn = (m_Households[householdEntity].m_Flags & HouseholdFlags.MovedIn) != 0;
                bool isHomelessShelter = candidateProperty != Entity.Null &&
                                         BuildingUtils.IsHomelessShelterBuilding(candidateProperty, ref m_Parks,
                                             ref m_Abandoneds);
                bool needSupport =
                    CitizenUtils.IsHouseholdNeedSupport(householdCitizens, ref m_Citizens, ref m_Students);
                bool isAffordableProperty = m_PropertiesOnMarket.HasComponent(candidateProperty) &&
                                            (needSupport || m_PropertiesOnMarket[candidateProperty].m_AskingRent <
                                                income);
                bool isNotCurrentHome = !m_PropertyRenters.HasComponent(householdEntity) ||
                                        !m_PropertyRenters[householdEntity].m_Property.Equals(candidateProperty);
                Entity currentHomeBuilding = BuildingUtils.GetHouseholdHomeBuilding(householdEntity,
                    ref m_PropertyRenters, ref m_HomelessHouseholds);

                // --- 4. 判决执行阶段 ---

                // 情况 1：放弃了新选择，决定继续住在现有住房中
                if (currentHomeBuilding != Entity.Null && currentHomeBuilding == candidateProperty)
                {
                    // 若彻底破产无法支付自己现在的房子租金，滚出城市
                    if (!m_HomelessHouseholds.HasComponent(householdEntity) && !needSupport &&
                        income < m_PropertyRenters[householdEntity].m_Rent)
                    {
#if DEBUG
                        m_DebugMoveAwayNoPropertyCounter.Increment();
#endif
                        CitizenUtils.HouseholdMoveAway(m_CommandBuffer, householdEntity, MoveAwayReason.NoMoney);
                    }
                    else
                    {
#if DEBUG
                        m_DebugKeptOldHomeCounter.Increment();
#endif
                        // 移除找房组件，消停一会不要再一直找了（进入冷却周期）
                        m_CommandBuffer.SetComponentEnabled<PropertySeeker>(householdEntity, value: false);
                    }
                }
                // 情况 2：找到了一套租得起的新房 且 不是同一套老房子，或者被收容所接纳了：喜气洋洋乔迁新居！
                else if ((isAffordableProperty && isNotCurrentHome) || (isMovedIn && isHomelessShelter))
                {
                    m_RentActionQueue.Enqueue(new RentAction
                    {
                        m_Property = candidateProperty,
                        m_Renter = householdEntity
                    });

                    // 扣除掉缓存容量里的空位，防止下一个人以为还能住进来
                    if (m_CachedPropertyInfo.ContainsKey(candidateProperty))
                    {
                        CachedPropertyInformation cachedInfo = m_CachedPropertyInfo[candidateProperty];
                        cachedInfo.free--;
                        m_CachedPropertyInfo[candidateProperty] = cachedInfo;
                    }

#if DEBUG
                    m_DebugRentedNewPropertyCounter.Increment();
#endif
                    m_CommandBuffer.SetComponentEnabled<PropertySeeker>(householdEntity, value: false);
                }
                // 情况 3：依然无家可归，并且在收容所里也没有哪怕一个临时安身之所 -> 离开城市
                else if (candidateProperty == Entity.Null &&
                         (!m_HomelessHouseholds.HasComponent(householdEntity) ||
                          m_HomelessHouseholds[householdEntity].m_TempHome ==
                          Entity.Null))
                {
#if DEBUG
                    m_DebugMoveAwayNoPropertyCounter.Increment();
#endif
                    CitizenUtils.HouseholdMoveAway(m_CommandBuffer, householdEntity);
                }
                // 情况 4：没有通过验证，什么也没发生成为过眼烟云。刷新 PropertySeeker 不断重试。
                else
                {
#if DEBUG
                    m_DebugRetryInvalidTargetCounter.Increment();
#endif
                    propertySeeker.m_BestProperty = default(Entity);
                    propertySeeker.m_BestPropertyScore = float.NegativeInfinity;
                    m_PropertySeekers[householdEntity] = propertySeeker;

                    // [MOD FIX: 斩断原版的无限重试死循环]
                    // 如果不是无家可归者（说明在试图搬家改善环境），并且本次寻路失败（由于满员、太贵或确实比现在差），
                    // 强制关闭其找房意向组件，迫使其进入引擎原装系统级的冷却池中等待唤醒。
                    // 否则这个家庭会在下一帧无视一切 Cooldown 瞬间发起下一轮全城最高级 A* 暴搜。
                    if (currentHomeBuilding != Entity.Null)
                    {
                        m_CommandBuffer.SetComponentEnabled<PropertySeeker>(householdEntity, value: false);
                    }
                }
            }
        }

#if DEBUG
        /// <summary>
        /// [Job] 1.6.0f 新增：将并发计数器汇总到 DebugWatch 可观测值。
        /// </summary>
        [BurstCompile]
        private struct SumDebugCountersJob : IJob
        {
            public NativeCounter m_DebugStartFindHomeHomelessCounter;
            public NativeCounter m_DebugStartFindHomeNormalCounter;
            public NativeCounter m_DebugRetryInvalidTargetCounter;
            public NativeCounter m_DebugMoveAwayNoPropertyCounter;
            public NativeCounter m_DebugKeptOldHomeCounter;
            public NativeCounter m_DebugRentedNewPropertyCounter;
            public NativeValue<int> m_DebugStartFindHomeHomeless;
            public NativeValue<int> m_DebugStartFindHomeNormal;
            public NativeValue<int> m_DebugRetryInvalidTarget;
            public NativeValue<int> m_DebugMoveAwayNoProperty;
            public NativeValue<int> m_DebugKeptOldHome;
            public NativeValue<int> m_DebugRentedNewProperty;

            public void Execute()
            {
                m_DebugStartFindHomeHomeless.value = m_DebugStartFindHomeHomelessCounter.Count;
                m_DebugStartFindHomeNormal.value = m_DebugStartFindHomeNormalCounter.Count;
                m_DebugRetryInvalidTarget.value = m_DebugRetryInvalidTargetCounter.Count;
                m_DebugMoveAwayNoProperty.value = m_DebugMoveAwayNoPropertyCounter.Count;
                m_DebugKeptOldHome.value = m_DebugKeptOldHomeCounter.Count;
                m_DebugRentedNewProperty.value = m_DebugRentedNewPropertyCounter.Count;
            }
        }
#endif

        #endregion

        #region Helpers

        /// <summary>
        /// 用于在 PreparePropertyJob 中通过并发计算而缓存的所有空房基础属性，
        /// 以便于后续的单条业务线（找房/入住判决）中复用无需重算。
        /// </summary>
        public struct CachedPropertyInformation
        {
            public XCellMapSystemRe.GenericApartmentQuality quality;
            public int free;
        }

        #endregion
    }

    #region CustomSetupFindHomeJob RePatcher

    // PartA: Job
    /// <summary>
    /// [Job] CustomSetupFindHomeJob: 找房寻路的候选目标收集与推送逻辑。
    /// <para>
    /// 核心职责：遍历地图上<b>所有</b>挂有 <c>PropertyOnMarket</c> 的空房子（无论是住宅还是收容所），
    /// 判定家庭是否能负担得起。如果可以，利用 <c>PropertyUtils.GetPropertyScore</c> 算出目标分数，
    /// 然后反转为寻路 Cost，通过 <c>targetSeeker.FindTargets()</c> 将这个建筑候选推送给 A* 寻路引擎作为搜索目标。
    /// </para>
    /// <para>
    /// 【问题根源】：该 Job 的原版实现<b>没有任何空间距离裁剪（Distance Culling）</b>与候选上限，
    /// 会对全图所有符合租金的空房发起完整遍历与昂贵的 <c>GetPropertyScore</c> 计算；
    /// 在扩展大地图上不仅导致 CPU 开销暴增，且远距离候选超出最大寻路成本上限时易失败（<c>PathFlags.Failed</c>），
    /// 从而导致家庭在冷却后反复重试。
    /// </para>
    /// </summary>
    [BurstCompile]
    public struct CustomSetupFindHomeJob : IJobChunk
    {
        [ReadOnly] public EntityTypeHandle m_EntityType;
        [ReadOnly] public BufferTypeHandle<Renter> m_RenterType;
        [ReadOnly] public ComponentTypeHandle<PrefabRef> m_PrefabType;
        [ReadOnly] public ComponentLookup<Building> m_Buildings;
        [ReadOnly] public ComponentLookup<BuildingData> m_BuildingDatas;
        [ReadOnly] public ComponentLookup<ZoneData> m_ZoneDatas;
        [ReadOnly] public ComponentLookup<ZonePropertiesData> m_ZonePropertiesDatas;
        public PathfindSetupSystem.SetupData m_SetupData;
        [ReadOnly] public ComponentLookup<PropertyOnMarket> m_PropertiesOnMarket;
        [ReadOnly] public ComponentLookup<PrefabRef> m_PrefabRefs;
        [ReadOnly] public ComponentLookup<BuildingPropertyData> m_BuildingProperties;
        [ReadOnly] public ComponentLookup<SpawnableBuildingData> m_SpawnableDatas;
        [ReadOnly] public BufferLookup<ResourceAvailability> m_Availabilities;
        [ReadOnly] public BufferLookup<Game.Net.ServiceCoverage> m_ServiceCoverages;
        [ReadOnly] public ComponentLookup<Household> m_Households;
        [ReadOnly] public ComponentLookup<HomelessHousehold> m_HomelessHouseholds;
        [ReadOnly] public ComponentLookup<Citizen> m_Citizens;
        [ReadOnly] public ComponentLookup<HealthProblem> m_HealthProblems;
        [ReadOnly] public ComponentLookup<Worker> m_Workers;
        [ReadOnly] public ComponentLookup<Game.Citizens.Student> m_Students;
        [ReadOnly] public ComponentLookup<CrimeProducer> m_Crimes;
        [ReadOnly] public ComponentLookup<Game.Objects.Transform> m_Transforms;
        [ReadOnly] public ComponentLookup<Locked> m_Lockeds;
        [ReadOnly] public BufferLookup<CityModifier> m_CityModifiers;
        [ReadOnly] public ComponentLookup<Game.Buildings.Park> m_Parks;
        [ReadOnly] public ComponentLookup<Abandoned> m_Abandoneds;
        [ReadOnly] public BufferLookup<HouseholdCitizen> m_HouseholdCitizens;
        [ReadOnly] public BufferLookup<Game.Economy.Resources> m_ResourcesBufs;
        [ReadOnly] public ComponentLookup<ElectricityConsumer> m_ElectricityConsumers;
        [ReadOnly] public ComponentLookup<WaterConsumer> m_WaterConsumers;
        [ReadOnly] public ComponentLookup<GarbageProducer> m_GarbageProducers;
        [ReadOnly] public ComponentLookup<MailProducer> m_MailProducers;
        [ReadOnly] public NativeArray<int> m_TaxRates;
        [ReadOnly] public NativeArray<AirPollution> m_AirPollutionMap;
        [ReadOnly] public NativeArray<GroundPollution> m_PollutionMap;
        [ReadOnly] public NativeArray<NoisePollution> m_NoiseMap;
        [ReadOnly] public CellMapData<TelecomCoverage> m_TelecomCoverages;
        [ReadOnly] public ComponentLookup<CompanyData> m_Companies;

        public HealthcareParameterData m_HealthcareParameters;
        public ParkParameterData m_ParkParameters;
        public EducationParameterData m_EducationParameters;
        public EconomyParameterData m_EconomyParameters;
        public TelecomParameterData m_TelecomParameters;
        public GarbageParameterData m_GarbageParameters;
        public PoliceConfigurationData m_PoliceParameters;
        public ServiceFeeParameterData m_ServiceFeeParameterData; // 1.6.0f: m_GarbageFeeRCIO -> m_GarbageFee
        public CitizenHappinessParameterData m_CitizenHappinessParameterData;

        [ReadOnly] public Entity m_City;

        // [MOD OPT] 可配置候選上限（ModSettings.FindHomeCandidateCap），排程時注入
        [ReadOnly] public int m_MaxCandidatesToFind;

        public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask,
            in v128 chunkEnabledMask)
        {
            NativeArray<Entity> nativeArray = chunk.GetNativeArray(m_EntityType);
            NativeArray<PrefabRef> nativeArray2 = chunk.GetNativeArray(ref m_PrefabType);
            BufferAccessor<Renter> bufferAccessor = chunk.GetBufferAccessor(ref m_RenterType);

            // --- 遍历每个被分配到当前 Task 的找房者家庭（SetupData.Length 通常是 1） ---
            for (int i = 0; i < m_SetupData.Length; i++)
            {
                m_SetupData.GetItem(i, out var _, out var targetSeeker);
                Unity.Mathematics.Random random = targetSeeker.m_RandomSeed.GetRandom(unfilteredChunkIndex);
                // 🧑‍🤝‍🧑 获取传入的找房家庭实体（householdEntity）以备后用
                Entity originEntity = targetSeeker.m_SetupQueueTarget.m_Entity;
                if (!m_HouseholdCitizens.TryGetBuffer(originEntity, out var citizensBuffer))
                {
                    continue;
                }

                // ⚠️ 判断是否是已有住所但当前正在无家可归（比如刚被强拆）的临时状态
                bool isTempHomeless = m_HomelessHouseholds.HasComponent(originEntity) &&
                                      m_HomelessHouseholds[originEntity].m_TempHome != Entity.Null;

                // === 🌟 [性能优化] 提取在内层大循环里不变的计算结果 ===
                int householdIncome = EconomyUtils.GetHouseholdIncome(citizensBuffer, ref m_Workers, ref m_Citizens,
                    ref m_HealthProblems, ref m_EconomyParameters, m_TaxRates);
                bool isHouseholdNeedSupport =
                    CitizenUtils.IsHouseholdNeedSupport(citizensBuffer, ref m_Citizens, ref m_Students);

                // === 🚨 [HOTFIX: Early Exit Optimization - 次优目标提前退出] ===
                // 🔢 局部计数器：记录当前家庭已经成功收集了几个合格的候选房屋。
                // 🎯 我们不再追求“全图最优解”，只要找到足够多的备选项组合，就直接抛给 A* 引擎。
                int candidatesFound = 0;
                // [MOD OPT] 候选上限改为可配置（ModSettings.FindHomeCandidateCap 于排程时注入）；防呆退回 5
                int kMaxCandidatesToFind = (m_MaxCandidatesToFind >= 1) ? m_MaxCandidatesToFind : 5;

                // --- 🔄 核心耗时循环：遍历本 Chunk 内的售/租建筑（配合候选上限执行单 Chunk 内 Early Exit）---
                // [MOD OPT] 随机起始偏移：避免先创建的建筑总是被优先评估，提高新旧城区的公平性
                int startOffset = (nativeArray.Length > 0) ? random.NextInt(nativeArray.Length) : 0;
                for (int jj = 0; jj < nativeArray.Length; jj++)
                {
                    int j = (startOffset + jj) % nativeArray.Length;
                    Entity candidateProperty = nativeArray[j];
                    Entity prefab = nativeArray2[j].m_Prefab;
                    Building building = m_Buildings[candidateProperty];
                    if (!(building.m_RoadEdge != Entity.Null) || !m_ServiceCoverages.HasBuffer(building.m_RoadEdge) ||
                        !m_BuildingDatas.HasComponent(prefab))
                    {
                        continue;
                    }

                    // ⛺ 1. 分支一：如果这是一栋收容所 (Homeless Shelter)
                    if (BuildingUtils.IsHomelessShelterBuilding(candidateProperty, ref m_Parks, ref m_Abandoneds))
                    {
                        if (!isTempHomeless)
                        {
                            float serviceCoverage = NetUtils.GetServiceCoverage(m_ServiceCoverages[building.m_RoadEdge],
                                CoverageService.Police, building.m_CurvePosition);
                            int shelterHomelessCapacity =
                                BuildingUtils.GetShelterHomelessCapacity(prefab, ref m_BuildingDatas,
                                    ref m_BuildingProperties);
                            // ⚡ 如果收容所没住满，无需复杂打分，基于警力覆盖和拥挤度给出一个快速基础分。
                            // 📈 分数越高越靠后寻找。收容所因为没有 GetPropertyScore，这部分计算远快于普通住宅
                            if (bufferAccessor[j].Length < shelterHomelessCapacity)
                            {
                                // === 🏁 [Early Exit Optimization] ===
                                // ➕ 找到一个合格收容所，计入候选
                                // [MOD OPT/FIX] 僅「實際加入了 target」才計數：FindTargets 回傳實際加入的
                                // target 數，可能為 0（該建築無可用路網接入點）。無條件 ++ 會讓路網不可達的
                                // 孤立建筑白占 cap 额度。原版 PolicePathfindSetup.SetupPolicePatrolRequest 亦有检查返回值的先例。
                                if (targetSeeker.FindTargets(candidateProperty,
                                        100f * serviceCoverage + 1000f * bufferAccessor[j].Length /
                                        shelterHomelessCapacity + 10000f) > 0)
                                {
                                    candidatesFound++;
                                    if (candidatesFound >= kMaxCandidatesToFind)
                                    {
                                        break;
                                    }
                                }
                            }
                        }

                        continue;
                    }

                    // 🏠 2. 分支二：常规住宅处理 (Regular Property)
                    int askingRent = m_PropertiesOnMarket[candidateProperty].m_AskingRent;
                    int residentialCapacity = 0;
                    int maxPropertiesInBuilding = 1;
                    int nonResidentialCapacity = 0;

                    if (m_BuildingProperties.HasComponent(prefab))
                    {
                        maxPropertiesInBuilding = m_BuildingProperties[prefab].CountProperties();
                        residentialCapacity = m_BuildingProperties[prefab].CountProperties(Game.Zones.AreaType.Residential);
                        nonResidentialCapacity += m_BuildingProperties[prefab].CountProperties(Game.Zones.AreaType.Commercial);
                        nonResidentialCapacity += m_BuildingProperties[prefab].CountProperties(Game.Zones.AreaType.Industrial);
                    }

                    // 🚫 快速筛选：房子租客要是满了直接不要
                    if (bufferAccessor[j].Length >= maxPropertiesInBuilding)
                    {
                        continue;
                    }

                    // 🏢 混合建筑筛选：剔除公司租客，校验住宅空位
                    if (nonResidentialCapacity == 0)
                    {
                        if (bufferAccessor[j].Length >= residentialCapacity)
                        {
                            continue;
                        }
                    }
                    else
                    {
                        int companyCount = 0;
                        for (int k = 0; k < bufferAccessor[j].Length; k++)
                        {
                            if (m_Companies.HasComponent(bufferAccessor[j][k].m_Renter))
                            {
                                companyCount++;
                            }
                        }
                        if (bufferAccessor[j].Length - companyCount >= residentialCapacity)
                        {
                            continue;
                        }
                    }

                    // 💰 3. 租金预判 (注意：垃圾费依旧以总户数 maxPropertiesInBuilding 分摊)
                    int garbageFeePerProperty = (int)m_ServiceFeeParameterData.m_GarbageFee.m_Default / maxPropertiesInBuilding;
                    // householdIncome 已经提取到外层循环
                    // isHouseholdNeedSupport 已经提取到外层循环
                    Entity zonePrefab = m_SpawnableDatas[prefab].m_ZonePrefab;
                    if (m_ZonePropertiesDatas.TryGetComponent(zonePrefab, out var componentData))
                    {
                        float zoneDensityMultiplier =
                            PropertyUtils.GetZoneDensity(m_ZoneDatas[zonePrefab], componentData) switch
                            {
                                ZoneDensity.Medium => 0.7f,
                                ZoneDensity.Low => 0.5f,
                                _ => 1f,
                            };
                        // 🩺 只有在家庭确实急需救助 (isHouseholdNeedSupport) 或者 能够承担该公寓地段租金 的情况下
                        if (isHouseholdNeedSupport || !(askingRent + garbageFeePerProperty >
                                                        householdIncome * zoneDensityMultiplier))
                        {
                            // === 💀 🚨 全系统最大的算力黑洞：极其昂贵的一对一定向打分 ===
                            // ⚠️ 注意：这里没有引入到目标住宅的空间距离 (Distance)，只要买得起，南极的雪屋也会在北极打工人的考虑之中！
                            float propertyScore = XCellMapSystemRe.GetPropertyScore(candidateProperty, originEntity,
                                citizensBuffer,
                                ref m_PrefabRefs, ref m_BuildingProperties, ref m_Buildings, ref m_BuildingDatas,
                                ref m_Households, ref m_Citizens, ref m_Students, ref m_Workers, ref m_SpawnableDatas,
                                ref m_Crimes, ref m_ServiceCoverages, ref m_Lockeds, ref m_ElectricityConsumers,
                                ref m_WaterConsumers, ref m_GarbageProducers, ref m_MailProducers, ref m_Transforms,
                                ref m_Abandoneds, ref m_Parks, ref m_Availabilities, m_TaxRates, m_PollutionMap,
                                m_AirPollutionMap, m_NoiseMap, m_TelecomCoverages, m_CityModifiers[m_City],
                                m_HealthcareParameters.m_HealthcareServicePrefab, m_ParkParameters.m_ParkServicePrefab,
                                m_EducationParameters.m_EducationServicePrefab,
                                m_TelecomParameters.m_TelecomServicePrefab, m_GarbageParameters.m_GarbageServicePrefab,
                                m_PoliceParameters.m_PoliceServicePrefab, m_CitizenHappinessParameterData,
                                m_GarbageParameters);

                            // 🧮 转化分数为 Cost（因为 A* Pathfinding 是最小堆，Cost 越小越好）。
                            // 📉 综合分数取负后，再叠加拥挤度惩罚因子和随机抖动因子，发往寻路队列。
                            // === 🏁 [Early Exit Optimization] ===
                            // 找到一套付得起且已完成计分的备选房，计入候选
                            // [MOD OPT/FIX] 僅「實際加入了 target」才計數（理由同上方收容所分支）
                            if (targetSeeker.FindTargets(candidateProperty,
                                    0f - propertyScore + 1000f * bufferAccessor[j].Length /
                                    maxPropertiesInBuilding +
                                    random.NextInt(500)) > 0)
                            {
                                candidatesFound++;
                            }
                        }
                    }

                    // === [HOTFIX: Early Exit Optimization - 斩断性能黑洞] ===
                    // 如果已经收集到了足够多的候选目标（哪怕是次优解），立刻无条件跳出内层遍历循环！
                    // 此举直接将百万城市下 O(N * M) 复杂度的全城搜图强行降级为 O(N * 常数)，极大拯救 CPU！
                    if (candidatesFound >= kMaxCandidatesToFind)
                    {
                        break;
                    }
                }
            }
        }
    }

    // =========================================================
    // PartB: Harmony RePatcher
    // =========================================================
    [HarmonyPatch]
    public static class PathfindSetupSystem_FindTargets_Patch
    {
        private const string Tag = nameof(PathfindSetupSystem_FindTargets_Patch);

#if DEBUG
        private static int _callCount = 0;
        private static bool _hasLoggedSuccess = false; 
#endif

        [HarmonyTargetMethod]
        public static MethodBase TargetMethod()
        {
            return typeof(PathfindSetupSystem).GetMethod("FindTargets",
                BindingFlags.NonPublic | BindingFlags.Instance,
                null,
                new[] { typeof(SetupTargetType), typeof(PathfindSetupSystem.SetupData).MakeByRefType() },
                null);
        }

        // --- 静态缓存字段 ---
        private static bool _initialized = false;
        private static World _cachedWorld; // 用于检测 World 重建（场景切换）
        private static PathfindSetupSystem _cachedSystem; // 用于检测同一 World 下系统实例变更
        private static EntityQuery _findHomeQuery;
        private static EntityQuery _healthcareParamQuery;
        private static EntityQuery _parkParamQuery;
        private static EntityQuery _educationParamQuery;
        private static EntityQuery _economyParamQuery;
        private static EntityQuery _telecomParamQuery;
        private static EntityQuery _garbageParamQuery;
        private static EntityQuery _policeParamQuery;
        private static EntityQuery _serviceFeeParamQuery;
        private static EntityQuery _citizenHappinessParamQuery;
        private static Func<SystemBase, JobHandle> _getDependencyAccessor;

        // [OPT-4] 缓存系统引用，避免每帧 GetOrCreateSystemManaged 字典查找
        private static TaxSystem _taxSystem;
        private static GroundPollutionSystem _groundPollutionSystem;
        private static AirPollutionSystem _airPollutionSystem;
        private static NoisePollutionSystem _noisePollutionSystem;
        private static TelecomCoverageSystem _telecomCoverageSystem;
        private static CitySystem _citySystem;

        // 缓存 32 个 TypeHandle / ComponentLookup / BufferLookup，每次 Prefix 通过 .Update(__instance) 刷新
        private static EntityTypeHandle _entityType;
        private static BufferTypeHandle<Renter> _renterType;
        private static ComponentTypeHandle<PrefabRef> _prefabType;
        private static ComponentLookup<Building> _buildings;
        private static ComponentLookup<Household> _households;
        private static ComponentLookup<HomelessHousehold> _homelessHouseholds;
        private static ComponentLookup<BuildingData> _buildingDatas;
        private static ComponentLookup<PropertyOnMarket> _propertiesOnMarket;
        private static BufferLookup<ResourceAvailability> _availabilities;
        private static ComponentLookup<SpawnableBuildingData> _spawnableDatas;
        private static ComponentLookup<BuildingPropertyData> _buildingProperties;
        private static ComponentLookup<PrefabRef> _prefabRefs;
        private static BufferLookup<Game.Net.ServiceCoverage> _serviceCoverages;
        private static ComponentLookup<Citizen> _citizens;
        private static ComponentLookup<CrimeProducer> _crimes;
        private static ComponentLookup<Locked> _lockeds;
        private static ComponentLookup<Transform> _transforms;
        private static BufferLookup<CityModifier> _cityModifiers;
        private static BufferLookup<HouseholdCitizen> _householdCitizens;
        private static ComponentLookup<Abandoned> _abandoneds;
        private static ComponentLookup<Game.Buildings.Park> _parks;
        private static ComponentLookup<ElectricityConsumer> _electricityConsumers;
        private static ComponentLookup<WaterConsumer> _waterConsumers;
        private static ComponentLookup<GarbageProducer> _garbageProducers;
        private static ComponentLookup<MailProducer> _mailProducers;
        private static ComponentLookup<HealthProblem> _healthProblems;
        private static ComponentLookup<Worker> _workers;
        private static ComponentLookup<Game.Citizens.Student> _students;
        private static BufferLookup<Resources> _resourcesBufs;
        private static ComponentLookup<ZoneData> _zoneDatas;
        private static ComponentLookup<ZonePropertiesData> _zonePropertiesDatas;
        private static ComponentLookup<CompanyData> _companies;

        private static void EnsureInitialized(PathfindSetupSystem system)
        {
            // 1. Dependency accessor（只需初始化一次）
            if (_getDependencyAccessor == null)
            {
                MethodInfo dependencyGetter = AccessTools.PropertyGetter(typeof(SystemBase), "Dependency");
                _getDependencyAccessor =
                    (Func<SystemBase, JobHandle>)Delegate.CreateDelegate(typeof(Func<SystemBase, JobHandle>),
                        dependencyGetter);
            }

            // 2. 使用 bool 标记替代 EntityQuery struct 的 default 比较；
            // 场景切换后 World 会被销毁重建，必须检测 World 与系统实例变化并重新初始化所有缓存
            var currentWorld = system.World;
            if (_initialized && _cachedWorld == currentWorld && _cachedWorld.IsCreated && ReferenceEquals(_cachedSystem, system))
                return;

            var world = system.World;

            // 缓存 EntityQuery
            var desc1 = new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Building>() },
                Any = new[]
                {
                    ComponentType.ReadOnly<Abandoned>(),
                    ComponentType.ReadOnly<Game.Buildings.Park>()
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Destroyed>(),
                    ComponentType.ReadOnly<Temp>()
                }
            };
            var desc2 = new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<PropertyOnMarket>(), ComponentType.ReadOnly<ResidentialProperty>(),
                    ComponentType.ReadOnly<Building>()
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Abandoned>(), ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Destroyed>(), ComponentType.ReadOnly<Temp>(),
                    ComponentType.ReadOnly<Condemned>()
                }
            };
            _findHomeQuery = system.GetSetupQuery(desc1, desc2);

            _healthcareParamQuery = system.GetSetupQuery(ComponentType.ReadOnly<HealthcareParameterData>());
            _parkParamQuery = system.GetSetupQuery(ComponentType.ReadOnly<ParkParameterData>());
            _educationParamQuery = system.GetSetupQuery(ComponentType.ReadOnly<EducationParameterData>());
            _economyParamQuery = system.GetSetupQuery(ComponentType.ReadOnly<EconomyParameterData>());
            _telecomParamQuery = system.GetSetupQuery(ComponentType.ReadOnly<TelecomParameterData>());
            _garbageParamQuery = system.GetSetupQuery(ComponentType.ReadOnly<GarbageParameterData>());
            _policeParamQuery = system.GetSetupQuery(ComponentType.ReadOnly<PoliceConfigurationData>());
            _serviceFeeParamQuery = system.GetSetupQuery(ComponentType.ReadOnly<ServiceFeeParameterData>());
            _citizenHappinessParamQuery = system.GetSetupQuery(ComponentType.ReadOnly<CitizenHappinessParameterData>());

            // [OPT-4] 缓存系统引用
            _taxSystem = world.GetOrCreateSystemManaged<TaxSystem>();
            _groundPollutionSystem = world.GetOrCreateSystemManaged<GroundPollutionSystem>();
            _airPollutionSystem = world.GetOrCreateSystemManaged<AirPollutionSystem>();
            _noisePollutionSystem = world.GetOrCreateSystemManaged<NoisePollutionSystem>();
            _telecomCoverageSystem = world.GetOrCreateSystemManaged<TelecomCoverageSystem>();
            _citySystem = world.GetOrCreateSystemManaged<CitySystem>();

            // 初始化缓存句柄（按 World 生命周期只获取一次）
            _entityType = system.GetEntityTypeHandle();
            _renterType = system.GetBufferTypeHandle<Renter>(true);
            _prefabType = system.GetComponentTypeHandle<PrefabRef>(true);
            _buildings = system.GetComponentLookup<Building>(true);
            _households = system.GetComponentLookup<Household>(true);
            _homelessHouseholds = system.GetComponentLookup<HomelessHousehold>(true);
            _buildingDatas = system.GetComponentLookup<BuildingData>(true);
            _propertiesOnMarket = system.GetComponentLookup<PropertyOnMarket>(true);
            _availabilities = system.GetBufferLookup<ResourceAvailability>(true);
            _spawnableDatas = system.GetComponentLookup<SpawnableBuildingData>(true);
            _buildingProperties = system.GetComponentLookup<BuildingPropertyData>(true);
            _prefabRefs = system.GetComponentLookup<PrefabRef>(true);
            _serviceCoverages = system.GetBufferLookup<Game.Net.ServiceCoverage>(true);
            _citizens = system.GetComponentLookup<Citizen>(true);
            _crimes = system.GetComponentLookup<CrimeProducer>(true);
            _lockeds = system.GetComponentLookup<Locked>(true);
            _transforms = system.GetComponentLookup<Transform>(true);
            _cityModifiers = system.GetBufferLookup<CityModifier>(true);
            _householdCitizens = system.GetBufferLookup<HouseholdCitizen>(true);
            _abandoneds = system.GetComponentLookup<Abandoned>(true);
            _parks = system.GetComponentLookup<Game.Buildings.Park>(true);
            _electricityConsumers = system.GetComponentLookup<ElectricityConsumer>(true);
            _waterConsumers = system.GetComponentLookup<WaterConsumer>(true);
            _garbageProducers = system.GetComponentLookup<GarbageProducer>(true);
            _mailProducers = system.GetComponentLookup<MailProducer>(true);
            _healthProblems = system.GetComponentLookup<HealthProblem>(true);
            _workers = system.GetComponentLookup<Worker>(true);
            _students = system.GetComponentLookup<Game.Citizens.Student>(true);
            _resourcesBufs = system.GetBufferLookup<Resources>(true);
            _zoneDatas = system.GetComponentLookup<ZoneData>(true);
            _zonePropertiesDatas = system.GetComponentLookup<ZonePropertiesData>(true);
            _companies = system.GetComponentLookup<CompanyData>(true);

            // 所有查询、系统引用与 32 个句柄全部就绪后再提交初始化标记，避免异常中断留下半初始化缓存
            _cachedWorld = currentWorld;
            _cachedSystem = system;
            _initialized = true;
        }

        public static bool Prefix(
            PathfindSetupSystem __instance,
            SetupTargetType targetType,
            ref PathfindSetupSystem.SetupData setupData,
            ref JobHandle __result)
        {
            if (targetType != SetupTargetType.FindHome)
            {
                return true;
            }

#if DEBUG
            _callCount++;
            if (!_hasLoggedSuccess || _callCount % 600 == 0)
            {
                ModLog.Debug(Tag, $"FindHome 补丁已触发，累计 {_callCount} 次");
                _hasLoggedSuccess = true;
            } 
#endif

            EnsureInitialized(__instance);

            // 刷新已缓存的 32 个 TypeHandle / Lookup 句柄
            _entityType.Update(__instance);
            _renterType.Update(__instance);
            _prefabType.Update(__instance);
            _buildings.Update(__instance);
            _households.Update(__instance);
            _homelessHouseholds.Update(__instance);
            _buildingDatas.Update(__instance);
            _propertiesOnMarket.Update(__instance);
            _availabilities.Update(__instance);
            _spawnableDatas.Update(__instance);
            _buildingProperties.Update(__instance);
            _prefabRefs.Update(__instance);
            _serviceCoverages.Update(__instance);
            _citizens.Update(__instance);
            _crimes.Update(__instance);
            _lockeds.Update(__instance);
            _transforms.Update(__instance);
            _cityModifiers.Update(__instance);
            _householdCitizens.Update(__instance);
            _abandoneds.Update(__instance);
            _parks.Update(__instance);
            _electricityConsumers.Update(__instance);
            _waterConsumers.Update(__instance);
            _garbageProducers.Update(__instance);
            _mailProducers.Update(__instance);
            _healthProblems.Update(__instance);
            _workers.Update(__instance);
            _students.Update(__instance);
            _resourcesBufs.Update(__instance);
            _zoneDatas.Update(__instance);
            _zonePropertiesDatas.Update(__instance);
            _companies.Update(__instance);

            var jobData = new CustomSetupFindHomeJob
            {
                m_EntityType = _entityType,
                m_RenterType = _renterType,
                m_PrefabType = _prefabType,

                m_Buildings = _buildings,
                m_Households = _households,
                m_HomelessHouseholds = _homelessHouseholds,
                m_BuildingDatas = _buildingDatas,
                m_PropertiesOnMarket = _propertiesOnMarket,
                m_Availabilities = _availabilities,
                m_SpawnableDatas = _spawnableDatas,
                m_BuildingProperties = _buildingProperties,
                m_PrefabRefs = _prefabRefs,
                m_ServiceCoverages = _serviceCoverages,
                m_Citizens = _citizens,
                m_Crimes = _crimes,
                m_Lockeds = _lockeds,
                m_Transforms = _transforms,
                m_CityModifiers = _cityModifiers,
                m_HouseholdCitizens = _householdCitizens,
                m_Abandoneds = _abandoneds,
                m_Parks = _parks,
                m_ElectricityConsumers = _electricityConsumers,
                m_WaterConsumers = _waterConsumers,
                m_GarbageProducers = _garbageProducers,
                m_MailProducers = _mailProducers,
                m_HealthProblems = _healthProblems,
                m_Workers = _workers,
                m_Students = _students,
                m_ResourcesBufs = _resourcesBufs,
                m_ZoneDatas = _zoneDatas,
                m_ZonePropertiesDatas = _zonePropertiesDatas,
                m_Companies = _companies,

                m_TaxRates = _taxSystem.GetTaxRates(),
                m_PollutionMap = _groundPollutionSystem.GetMap(true, out var dep1),
                m_AirPollutionMap = _airPollutionSystem.GetMap(true, out var dep2),
                m_NoiseMap = _noisePollutionSystem.GetMap(true, out var dep3),
                m_TelecomCoverages = _telecomCoverageSystem.GetData(true, out var dep4),

                m_HealthcareParameters = _healthcareParamQuery.GetSingleton<HealthcareParameterData>(),
                m_ParkParameters = _parkParamQuery.GetSingleton<ParkParameterData>(),
                m_EducationParameters = _educationParamQuery.GetSingleton<EducationParameterData>(),
                m_EconomyParameters = _economyParamQuery.GetSingleton<EconomyParameterData>(),
                m_TelecomParameters = _telecomParamQuery.GetSingleton<TelecomParameterData>(),
                m_GarbageParameters = _garbageParamQuery.GetSingleton<GarbageParameterData>(),
                m_PoliceParameters = _policeParamQuery.GetSingleton<PoliceConfigurationData>(),
                m_ServiceFeeParameterData = _serviceFeeParamQuery.GetSingleton<ServiceFeeParameterData>(),
                m_CitizenHappinessParameterData =
                    _citizenHappinessParamQuery.GetSingleton<CitizenHappinessParameterData>(),

                m_City = _citySystem.City,
                // 找房候选上限（可配置；managed 端读 settings 注入 Burst job）
                m_MaxCandidatesToFind = Mod.Instance?.Settings?.FindHomeCandidateCap ?? 5,
                m_SetupData = setupData
            };

            JobHandle inputDeps = _getDependencyAccessor(__instance);

            JobHandle combinedDeps = JobUtils.CombineDependencies(inputDeps, dep1, dep2, dep3, dep4);

            JobHandle jobHandle = jobData.ScheduleParallel(_findHomeQuery, combinedDeps);

            _groundPollutionSystem.AddReader(jobHandle);
            _airPollutionSystem.AddReader(jobHandle);
            _noisePollutionSystem.AddReader(jobHandle);
            _telecomCoverageSystem.AddReader(jobHandle);
            _taxSystem.AddReader(jobHandle);

            __result = jobHandle;
            return false;
        }
    }

    #endregion
}




