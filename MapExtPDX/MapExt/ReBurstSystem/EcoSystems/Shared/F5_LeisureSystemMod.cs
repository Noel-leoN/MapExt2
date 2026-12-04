using System;
using LeisureSearchOutcome = Game.Simulation.LeisureSystem.LeisureSearchOutcome;
using StudentSystem = Game.Simulation.StudentSystem;
using Game;
using Game.Simulation;
using System.Runtime.CompilerServices;
using Colossal.Entities;
using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Game.Agents;
using Game.Areas;
using Game.Buildings;
using Game.Citizens;
using Game.City;
using Game.Common;
using Game.Companies;
using Game.Debug;
using Game.Economy;
using Game.Events;
using Game.Net;
using Game.Objects;
using Game.Pathfind;
using Game.Policies;
using Game.Prefabs;
using Game.Reflection;
using Game.Routes;
using Game.Serialization;
using Game.Tools;
using Game.Vehicles;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using Unity.Entities.Internal;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Scripting;

namespace MapExtPDX.EcoShared
{

public partial class LeisureSystemMod : GameSystemBase, IPreDeserialize
{

	[BurstCompile]
	private struct SpendLeisureJob : IJob
	{
		public NativeQueue<LeisureEvent> m_LeisureQueue;

		public ComponentLookup<ServiceAvailable> m_ServiceAvailables;

		public BufferLookup<Game.Economy.Resources> m_Resources;

		[ReadOnly]
		public ComponentLookup<PrefabRef> m_Prefabs;

		[ReadOnly]
		public ComponentLookup<IndustrialProcessData> m_IndustrialProcesses;

		[ReadOnly]
		public ComponentLookup<HouseholdMember> m_HouseholdMembers;

		[ReadOnly]
		public ComponentLookup<ResourceData> m_ResourceDatas;

		[ReadOnly]
		public ComponentLookup<ServiceCompanyData> m_ServiceCompanyDatas;

		[ReadOnly]
		public ResourcePrefabs m_ResourcePrefabs;

		public NativeArray<int> m_CitizensConsumptionAccumulator;

		public void Execute()
		{
			LeisureEvent item;
			while (m_LeisureQueue.TryDequeue(out item))
			{
				if (!m_HouseholdMembers.HasComponent(item.m_Citizen) || !m_Prefabs.HasComponent(item.m_Provider))
				{
					continue;
				}
				Entity household = m_HouseholdMembers[item.m_Citizen].m_Household;
				Entity prefab = m_Prefabs[item.m_Provider].m_Prefab;
				if (!m_IndustrialProcesses.HasComponent(prefab))
				{
					continue;
				}
				Resource resource = m_IndustrialProcesses[prefab].m_Output.m_Resource;
				if (resource == Resource.NoResource || !m_Resources.HasBuffer(item.m_Provider) || !m_Resources.HasBuffer(household))
				{
					continue;
				}
				bool flag = false;
				float marketPrice = EconomyUtils.GetMarketPrice(resource, m_ResourcePrefabs, ref m_ResourceDatas);
				int num = 0;
				float num2 = 1f;
				if (m_ServiceAvailables.HasComponent(item.m_Provider) && m_ServiceCompanyDatas.HasComponent(prefab))
				{
					ServiceAvailable value = m_ServiceAvailables[item.m_Provider];
					ServiceCompanyData serviceCompanyData = m_ServiceCompanyDatas[prefab];
					if (value.m_ServiceAvailable > 0)
					{
						num = item.m_ServiceUse;
						value.m_ServiceAvailable -= num;
						value.m_MeanPriority = math.lerp(value.m_MeanPriority, (float)value.m_ServiceAvailable / (float)serviceCompanyData.m_MaxService, 0.1f);
						m_ServiceAvailables[item.m_Provider] = value;
						num2 = EconomyUtils.GetServicePriceMultiplier(value.m_ServiceAvailable, serviceCompanyData.m_MaxService);
					}
					else
					{
						flag = true;
					}
				}
				if (!flag)
				{
					DynamicBuffer<Game.Economy.Resources> resources = m_Resources[item.m_Provider];
					num = math.min(EconomyUtils.GetResources(resource, resources), num);
					int num3 = (int)((float)num * marketPrice * num2);
					DynamicBuffer<Game.Economy.Resources> resources2 = m_Resources[household];
					EconomyUtils.AddResources(resource, -num, resources);
					EconomyUtils.AddResources(Resource.Money, Mathf.RoundToInt(num3), resources);
					EconomyUtils.AddResources(Resource.Money, -Mathf.RoundToInt(num3), resources2);
					m_CitizensConsumptionAccumulator[EconomyUtils.GetResourceIndex(resource)] += num;
				}
			}
		}
	}

	[BurstCompile]
	private struct LeisureJob : IJobChunk
	{
		public ComponentTypeHandle<Leisure> m_LeisureType;

		[ReadOnly]
		public EntityTypeHandle m_EntityType;

		[ReadOnly]
		public ComponentTypeHandle<HouseholdMember> m_HouseholdMemberType;

		[ReadOnly]
		public SharedComponentTypeHandle<UpdateFrame> m_UpdateFrameType;

		public BufferTypeHandle<TripNeeded> m_TripType;

		[ReadOnly]
		public ComponentTypeHandle<CreatureData> m_CreatureDataType;

		[ReadOnly]
		public ComponentTypeHandle<ResidentData> m_ResidentDataType;

		public ComponentTypeHandle<AreaVisitor> m_AreaVisitorType;

		[ReadOnly]
		public ComponentTypeHandle<EngagedInActivity> m_EngagedInActivityType;

		[ReadOnly]
		public ComponentLookup<PathInformation> m_PathInfos;

		[ReadOnly]
		public ComponentLookup<PropertyRenter> m_PropertyRenters;

		[ReadOnly]
		public ComponentLookup<Target> m_Targets;

		[ReadOnly]
		public ComponentLookup<CarKeeper> m_CarKeepers;

		[ReadOnly]
		public ComponentLookup<BicycleOwner> m_BicycleOwners;

		[ReadOnly]
		public ComponentLookup<ParkedCar> m_ParkedCarData;

		[ReadOnly]
		public ComponentLookup<Game.Vehicles.PersonalCar> m_PersonalCarData;

		[ReadOnly]
		public ComponentLookup<CurrentBuilding> m_CurrentBuildings;

		[ReadOnly]
		public ComponentLookup<Building> m_BuildingData;

		[ReadOnly]
		public ComponentLookup<PrefabRef> m_PrefabRefs;

		[ReadOnly]
		public ComponentLookup<LeisureProviderData> m_LeisureProviderDatas;

		public LeisurePointsContext m_LeisurePoints;

		[ReadOnly]
		public BufferLookup<Efficiency> m_Efficiencies;

		[ReadOnly]
		public ComponentLookup<Owner> m_Owners;

		[ReadOnly]
		public ComponentLookup<Worker> m_Workers;

		[ReadOnly]
		public ComponentLookup<Game.Citizens.Student> m_Students;

		[ReadOnly]
		public BufferLookup<Game.Economy.Resources> m_Resources;

		[ReadOnly]
		public ComponentLookup<Household> m_Households;

		[ReadOnly]
		public ComponentLookup<PropertyRenter> m_Renters;

		[NativeDisableParallelForRestriction]
		public ComponentLookup<Citizen> m_CitizenDatas;

		[ReadOnly]
		public BufferLookup<HouseholdCitizen> m_HouseholdCitizens;

		[ReadOnly]
		public ComponentLookup<CarData> m_PrefabCarData;

		[ReadOnly]
		public ComponentLookup<ObjectGeometryData> m_ObjectGeometryData;

		[ReadOnly]
		public ComponentLookup<HumanData> m_PrefabHumanData;

		[ReadOnly]
		public ComponentLookup<TravelPurpose> m_Purposes;

		[ReadOnly]
		public ComponentLookup<OutsideConnectionData> m_OutsideConnectionDatas;

		[ReadOnly]
		public ComponentLookup<TouristHousehold> m_TouristHouseholds;

		[ReadOnly]
		public ComponentLookup<IndustrialProcessData> m_IndustrialProcesses;

		[ReadOnly]
		public ComponentLookup<ServiceAvailable> m_ServiceAvailables;

		[ReadOnly]
		public ComponentLookup<Population> m_PopulationData;

		[ReadOnly]
		public ComponentLookup<CurrentDistrict> m_CurrentDistrictData;

		[ReadOnly]
		public BufferLookup<DistrictModifier> m_DistrictModifiers;

		public EconomyParameterData m_EconomyParameters;

		public LeisureServiceUseContext m_ServiceUseContext;

		[ReadOnly]
		public ComponentLookup<LeisureState> m_LeisureStates;

		[ReadOnly]
		public ComponentLookup<Deleted> m_Deleteds;

		[ReadOnly]
		public BufferLookup<LocationVisitor> m_LocationVisitors;

		[ReadOnly]
		public ComponentLookup<VisitLocationData> m_VisitLocationDatas;

		[ReadOnly]
		public ComponentLookup<VisitLocationPerCellData> m_VisitLocationPerCellDatas;

		[ReadOnly]
		public ComponentLookup<BuildingData> m_BuildingPrefabDatas;

		[ReadOnly]
		public ComponentLookup<BuildingPropertyData> m_BuildingPropertyDatas;

		[ReadOnly]
		public BufferLookup<InstalledUpgrade> m_InstalledUpgrades;

		[ReadOnly]
		public BufferLookup<RideVisitors> m_RideVisitors;

		[ReadOnly]
		public ComponentLookup<AmusementRideData> m_AmusementRideDatas;

		[ReadOnly]
		public ComponentLookup<Game.Buildings.AmusementRideBuilding> m_RideBuildings;

		[NativeDisableParallelForRestriction]
		public BufferLookup<VisitedLeisures> m_VisitedLeisures;

		[NativeDisableParallelForRestriction]
		public ComponentLookup<LeisureSearchInfo> m_LeisureSearchInfos;

		[NativeDisableParallelForRestriction]
		public ComponentLookup<LeisureSearchResult> m_LeisureSearchResults;

		[NativeDisableParallelForRestriction]
		public BufferLookup<LeisureCandidate> m_LeisureCandidates;

		[NativeDisableParallelForRestriction]
		public BufferLookup<LeisureStayRoll> m_LeisureStayRolls;

		[ReadOnly]
		public ComponentLookup<CurrentOverlayDistrict> m_CurrentOverlayDistricts;

		[ReadOnly]
		public ComponentLookup<LeisureDistrict> m_LeisureDistricts;

		[ReadOnly]
		public BufferLookup<LeisureDistrictProvider> m_DistrictProviders;

		[ReadOnly]
		public BufferLookup<Policy> m_Policies;

		[ReadOnly]
		public ComponentLookup<ParkTierData> m_ParkTierDatas;

		[ReadOnly]
		public EntityArchetype m_LeisureAreaVisitorArchetype;

		[ReadOnly]
		public RandomSeed m_RandomSeed;

		[ReadOnly]
		public ComponentTypeSet m_PathfindTypes;

		[ReadOnly]
		public NativeList<ArchetypeChunk> m_HumanChunks;

		[ReadOnly]
		public PersonalCarSelectData m_PersonalCarSelectData;

		public TripPriorityParametersData m_TripPriorityParameters;

		// MapExt setting remains live for every scheduled leisure job.
		public float m_DynamicLeisureMaxCost;

		public LeisureConfigData m_LeisureConfig;

		public LeisureDistrictConfigData m_LeisureDistrictConfig;

		public float m_CapacityHardCapMultiplier;

		public EntityCommandBuffer.ParallelWriter m_CommandBuffer;

		public NativeQueue<SetupQueueItem>.ParallelWriter m_PathfindQueue;

		public NativeQueue<LeisureEvent>.ParallelWriter m_LeisureQueue;

		public NativeQueue<AreaVisitorEvent>.ParallelWriter m_AreaVisitorEventQueue;

		public NativeQueue<LeisureInflow>.ParallelWriter m_LeisureInflowQueue;

		public NativeQueue<AddMeetingSystem.AddMeeting>.ParallelWriter m_MeetingQueue;

		[ReadOnly]
		public NativeArray<int> m_RequestedLeisureTypes;

		[ReadOnly]
		public NativeArray<int> m_ResultLeisureTypes;

		[ReadOnly]
		public NativeArray<int> m_SearchOutcomes;

		[ReadOnly]
		public NativeArray<int> m_SearchTargetAvailability;

		[ReadOnly]
		public NativeArray<int> m_OutsideSearchTargetAvailability;

		public uint m_SimulationFrame;

		public uint m_UpdateFrameIndex;

		public float m_TimeOfDay;

		public float m_Weather;

		public float m_Temperature;

		public Entity m_PopulationEntity;

		public TimeData m_TimeData;

		public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
		{
			if (chunk.GetSharedComponent(m_UpdateFrameType).m_Index != m_UpdateFrameIndex)
			{
				return;
			}
			NativeArray<Entity> nativeArray = chunk.GetNativeArray(m_EntityType);
			NativeArray<Leisure> nativeArray2 = chunk.GetNativeArray(ref m_LeisureType);
			NativeArray<HouseholdMember> nativeArray3 = chunk.GetNativeArray(ref m_HouseholdMemberType);
			BufferAccessor<TripNeeded> bufferAccessor = chunk.GetBufferAccessor(ref m_TripType);
			NativeArray<AreaVisitor> nativeArray4 = chunk.GetNativeArray(ref m_AreaVisitorType);
			int population = m_PopulationData[m_PopulationEntity].m_Population;
			bool flag = chunk.Has(ref m_EngagedInActivityType);
			Unity.Mathematics.Random random = m_RandomSeed.GetRandom(unfilteredChunkIndex);
			for (int i = 0; i < nativeArray.Length; i++)
			{
				Entity entity = nativeArray[i];
				Leisure leisure = nativeArray2[i];
				DynamicBuffer<TripNeeded> dynamicBuffer = bufferAccessor[i];
				AreaVisitor areaVisitor = nativeArray4[i];
				Citizen citizen = m_CitizenDatas[entity];
				bool flag2 = m_Purposes.HasComponent(entity) && m_Purposes[entity].m_Purpose == Game.Citizens.Purpose.Traveling;
				bool flag3 = chunk.IsComponentEnabled(ref m_AreaVisitorType, i) && !TryResolveLeisureDistrictOf(unfilteredChunkIndex, entity, areaVisitor.m_VisitorEntity);
				bool flag4 = chunk.IsComponentEnabled(ref m_AreaVisitorType, i) && m_LeisureStates.HasComponent(areaVisitor.m_VisitorEntity);
				Entity entity2 = leisure.m_TargetAgent;
				Entity entity3 = Entity.Null;
				LeisureProviderData componentData = default(LeisureProviderData);
				if (leisure.m_TargetAgent != Entity.Null && m_CurrentBuildings.HasComponent(entity))
				{
					Entity currentBuilding = m_CurrentBuildings[entity].m_CurrentBuilding;
					if (m_PropertyRenters.HasComponent(leisure.m_TargetAgent) && m_PropertyRenters[leisure.m_TargetAgent].m_Property == currentBuilding && m_PrefabRefs.HasComponent(leisure.m_TargetAgent))
					{
						Entity prefab = m_PrefabRefs[leisure.m_TargetAgent].m_Prefab;
						if (m_LeisureProviderDatas.HasComponent(prefab))
						{
							entity3 = prefab;
							componentData = m_LeisureProviderDatas[entity3];
						}
					}
					else if (m_PrefabRefs.HasComponent(currentBuilding))
					{
						Entity prefab2 = m_PrefabRefs[currentBuilding].m_Prefab;
						entity2 = currentBuilding;
						if (m_LeisureProviderDatas.HasComponent(prefab2))
						{
							entity3 = prefab2;
							componentData = m_LeisureProviderDatas[entity3];
						}
						else if (flag2 && m_OutsideConnectionDatas.HasComponent(prefab2))
						{
							entity3 = prefab2;
							componentData = new LeisureProviderData
							{
								m_Efficiency = 20,
								m_LeisureType = LeisureType.Travel,
								m_Resources = Resource.NoResource
							};
						}
					}
				}
				if (entity3 != Entity.Null)
				{
					bool isOrdinaryStay = !flag4 && !flag && componentData.m_LeisureType != LeisureType.Travel;
					if (SpendLeisure(unfilteredChunkIndex, entity, areaVisitor.m_VisitorEntity, ref citizen, ref leisure, entity2, flag, isOrdinaryStay, ref random) && m_LeisureStates.TryGetComponent(areaVisitor.m_VisitorEntity, out var componentData2))
					{
						if (flag3)
						{
							LeaveLeisureDistrict(unfilteredChunkIndex, entity, areaVisitor.m_VisitorEntity, entity2, AreaVisitorEventReason.InvalidDestination, isAreaVisitorEnabled: true, leisure.m_LastPossibleFrame);
							m_CommandBuffer.RemoveComponent<Leisure>(unfilteredChunkIndex, entity);
						}
						else if (componentData2.m_FirstUpdateAtTarget)
						{
							bool visitAmenities = componentData2.m_VisitAmenities;
							EnterLeisureDistrict(unfilteredChunkIndex, entity, leisure.m_TargetAgent, areaVisitor.m_VisitorEntity, leisure.m_LastPossibleFrame, visitAmenities, ref componentData2);
						}
						else if (!flag && componentData2.m_LeisureDistrict != Entity.Null && componentData2.m_LeisureChangeFrame <= m_SimulationFrame)
						{
							uint num = ((leisure.m_LastPossibleFrame > m_SimulationFrame) ? (leisure.m_LastPossibleFrame - m_SimulationFrame) : 0u);
							if (HasFinishedPlannedVisits(areaVisitor.m_VisitorEntity, in componentData2))
							{
								LeaveLeisureDistrict(unfilteredChunkIndex, entity, areaVisitor.m_VisitorEntity, entity2, AreaVisitorEventReason.VisitComplete, isAreaVisitorEnabled: true, leisure.m_LastPossibleFrame);
								m_CommandBuffer.RemoveComponent<Leisure>(unfilteredChunkIndex, entity);
							}
							else if (num >= (uint)m_LeisureConfig.m_MinVisitDuration)
							{
								RetargetLeisureDistrict(unfilteredChunkIndex, entity, areaVisitor.m_VisitorEntity, ref leisure);
							}
							else
							{
								componentData2.m_LeisureChangeFrame = uint.MaxValue;
								m_CommandBuffer.SetComponent(unfilteredChunkIndex, areaVisitor.m_VisitorEntity, componentData2);
							}
						}
					}
					nativeArray2[i] = leisure;
					m_CitizenDatas[entity] = citizen;
				}
				else if (!flag2 && m_PathInfos.HasComponent(entity))
				{
					PathInformation pathInformation = m_PathInfos[entity];
					if ((pathInformation.m_State & PathFlags.Pending) != 0)
					{
						continue;
					}
					Entity destination = pathInformation.m_Destination;
					if ((m_PropertyRenters.HasComponent(destination) || m_PrefabRefs.HasComponent(destination)) && !m_Targets.HasComponent(entity))
					{
						bool num2 = !m_Workers.HasComponent(entity) || WorkerSystem.IsTodayOffDay(citizen, ref m_EconomyParameters, m_SimulationFrame, m_TimeData, population) || !WorkerSystem.IsTimeToWork(citizen, m_Workers[entity], ref m_EconomyParameters, m_TimeOfDay);
						bool flag5 = !m_Students.HasComponent(entity) || !StudentSystem.IsTimeToStudy(citizen, m_Students[entity], ref m_EconomyParameters, m_TimeOfDay, m_SimulationFrame, m_TimeData, population);
						CurrentOverlayDistrict overlayDistrict = AreaUtils.GetOverlayDistrict(destination, ref m_CurrentOverlayDistricts, ref m_PropertyRenters);
						LeisureDistrict componentData3;
						bool flag6 = overlayDistrict.m_District != Entity.Null && m_LeisureDistricts.TryGetComponent(overlayDistrict.m_District, out componentData3);
						bool flag7 = (num2 && flag5) || (flag6 && flag4);
						LeisureState componentData4;
						bool flag8 = chunk.IsComponentEnabled(ref m_AreaVisitorType, i) && m_LeisureStates.TryGetComponent(areaVisitor.m_VisitorEntity, out componentData4) && componentData4.m_LeisureDistrict != Entity.Null;
						uint num3 = (flag6 ? leisure.m_LastPossibleFrameSkippingWork : leisure.m_LastPossibleFrame);
						float num4 = ((num3 > m_SimulationFrame) ? ((float)(num3 - m_SimulationFrame) / 60f) : 0f);
						float num5 = (flag6 ? m_LeisureConfig.m_VisitDuration : GetRequiredStaySeconds(destination, citizen.GetLeisureCounter()));
						float num6 = num4 * m_LeisureConfig.m_RoundTripTimeTolerance;
						float num7 = 2f * pathInformation.m_Duration;
						bool flag9 = flag8 || num6 >= num7 + num5;
						bool flag10 = !flag9 && num6 >= num7 + m_LeisureConfig.m_VisitDuration;
						if (m_LeisureSearchResults.HasComponent(entity))
						{
							m_LeisureSearchResults[entity] = new LeisureSearchResult
							{
								m_ResultFrame = m_SimulationFrame,
								m_Outcome = ((!flag9) ? (flag10 ? LeisureSearchOutcome.StayTooLong : LeisureSearchOutcome.RoundTripTooLong) : LeisureSearchOutcome.Committed),
								m_TargetAvailability = pathInformation.m_TargetAvailability,
								m_Destination = destination,
								m_Methods = pathInformation.m_Methods,
								m_FreeForLeisure = flag7,
								m_PartOfLeisureDistrict = flag6,
								m_InsideLeisureDistrict = flag8,
								m_TravelSeconds = pathInformation.m_Duration,
								m_Distance = pathInformation.m_Distance,
								m_TotalCost = pathInformation.m_TotalCost,
								m_LeisureSecondsLeft = num4,
								m_ToleratedSeconds = num6,
								m_RequiredStaySeconds = num5
							};
						}
						if (flag7 && flag9 && m_LeisureProviderDatas.TryGetComponent(m_PrefabRefs[destination].m_Prefab, out componentData))
						{
							if ((uint)componentData.m_LeisureType < 15u)
							{
								DebugWatchCounters.Increment(m_ResultLeisureTypes, (int)componentData.m_LeisureType);
							}
							leisure.m_TargetAgent = destination;
							if (flag6)
							{
								leisure.m_LastPossibleFrame = leisure.m_LastPossibleFrameSkippingWork;
								if (flag4)
								{
									ResetVisitorTargetState(unfilteredChunkIndex, areaVisitor.m_VisitorEntity, pathInformation.m_Distance);
								}
								else
								{
									InitLeisureDistrictVisitor(unfilteredChunkIndex, entity, destination, overlayDistrict, LeisureUtils.GetTravelMethod(pathInformation.m_Methods), ref areaVisitor);
								}
							}
							nativeArray2[i] = leisure;
							dynamicBuffer.Add(new TripNeeded
							{
								m_TargetAgent = destination,
								m_Purpose = Game.Citizens.Purpose.Leisure,
								m_Priority = 128
							});
							m_CommandBuffer.AddComponent(unfilteredChunkIndex, entity, new Target
							{
								m_Target = destination
							});
							DebugWatchCounters.Increment(m_SearchOutcomes, 0);
						}
						else
						{
							if (m_Purposes.HasComponent(entity) && (m_Purposes[entity].m_Purpose == Game.Citizens.Purpose.Leisure || m_Purposes[entity].m_Purpose == Game.Citizens.Purpose.Traveling))
							{
								m_CommandBuffer.RemoveComponent<TravelPurpose>(unfilteredChunkIndex, entity);
							}
							LeaveLeisureDistrict(unfilteredChunkIndex, entity, areaVisitor.m_VisitorEntity, leisure.m_TargetAgent, AreaVisitorEventReason.VisitRevert, chunk.IsComponentEnabled(ref m_AreaVisitorType, i), leisure.m_LastPossibleFrame);
							m_CommandBuffer.RemoveComponent<Leisure>(unfilteredChunkIndex, entity);
							m_CommandBuffer.RemoveComponent(unfilteredChunkIndex, entity, in m_PathfindTypes);
							if (flag7 && !flag9)
							{
								m_CommandBuffer.SetComponent(unfilteredChunkIndex, entity, new LeisureSeekerCooldown
								{
									m_EndFrame = m_SimulationFrame + CitizenBehaviorSystem.kLeisureSeekerCooldownFrames
								});
								ReportRoundTripTooLong(entity, destination);
								DebugWatchCounters.Increment(m_SearchOutcomes, flag10 ? 5 : 4);
							}
						}
					}
					else if (!m_Targets.HasComponent(entity))
					{
						if (m_Purposes.HasComponent(entity) && (m_Purposes[entity].m_Purpose == Game.Citizens.Purpose.Leisure || m_Purposes[entity].m_Purpose == Game.Citizens.Purpose.Traveling))
						{
							m_CommandBuffer.RemoveComponent<TravelPurpose>(unfilteredChunkIndex, entity);
						}
						LeisureState componentData5 = default(LeisureState);
						bool flag11 = areaVisitor.m_VisitorEntity != Entity.Null && m_LeisureStates.TryGetComponent(areaVisitor.m_VisitorEntity, out componentData5) && componentData5.m_VisitAmenities;
						LeisureState componentData6;
						bool flag12 = areaVisitor.m_VisitorEntity != Entity.Null && m_LeisureStates.TryGetComponent(areaVisitor.m_VisitorEntity, out componentData6) && componentData6.m_LeisureDistrict != Entity.Null;
						LeisureSearchOutcome leisureSearchOutcome = ((!(destination == Entity.Null)) ? LeisureSearchOutcome.InvalidDestination : (flag12 ? LeisureSearchOutcome.NoDestinationInDistrict : LeisureSearchOutcome.NoDestinationOutside));
						DebugWatchCounters.Increment(m_SearchOutcomes, (int)leisureSearchOutcome);
						if (m_LeisureSearchResults.HasComponent(entity))
						{
							m_LeisureSearchResults[entity] = new LeisureSearchResult
							{
								m_ResultFrame = m_SimulationFrame,
								m_Outcome = leisureSearchOutcome,
								m_TargetAvailability = pathInformation.m_TargetAvailability,
								m_Destination = destination,
								m_FreeForLeisure = true,
								m_InsideLeisureDistrict = flag12
							};
						}
						if (destination == Entity.Null)
						{
							DebugWatchCounters.Increment(flag12 ? m_SearchTargetAvailability : m_OutsideSearchTargetAvailability, (int)pathInformation.m_TargetAvailability);
						}
						bool flag13 = pathInformation.m_TargetAvailability == PathTargetAvailability.NoEndTargets;
						if (destination == Entity.Null && flag12 && pathInformation.m_TargetAvailability == PathTargetAvailability.NoStartTargets && m_SimulationFrame < leisure.m_LastPossibleFrame)
						{
							m_CommandBuffer.RemoveComponent(unfilteredChunkIndex, entity, in m_PathfindTypes);
						}
						else if (destination == Entity.Null && flag13 && flag11 && m_SimulationFrame < leisure.m_LastPossibleFrame)
						{
							componentData5.m_VisitAmenities = false;
							componentData5.m_AmenityNotFound = true;
							m_CommandBuffer.SetComponent(unfilteredChunkIndex, areaVisitor.m_VisitorEntity, componentData5);
							m_CommandBuffer.RemoveComponent(unfilteredChunkIndex, entity, in m_PathfindTypes);
						}
						else
						{
							AreaVisitorEventReason reason = ((destination == Entity.Null && flag13) ? GetNothingOfferedReason(areaVisitor.m_VisitorEntity, flag11) : AreaVisitorEventReason.InvalidDestination);
							LeaveLeisureDistrict(unfilteredChunkIndex, entity, areaVisitor.m_VisitorEntity, leisure.m_TargetAgent, reason, chunk.IsComponentEnabled(ref m_AreaVisitorType, i), leisure.m_LastPossibleFrame);
							m_CommandBuffer.RemoveComponent<Leisure>(unfilteredChunkIndex, entity);
							m_CommandBuffer.RemoveComponent(unfilteredChunkIndex, entity, in m_PathfindTypes);
							m_CommandBuffer.SetComponent(unfilteredChunkIndex, entity, new LeisureSeekerCooldown
							{
								m_EndFrame = m_SimulationFrame + CitizenBehaviorSystem.kLeisureSeekerCooldownFrames
							});
						}
					}
				}
				else if (flag3)
				{
					LeaveLeisureDistrict(unfilteredChunkIndex, entity, areaVisitor.m_VisitorEntity, entity2, AreaVisitorEventReason.InvalidDestination, isAreaVisitorEnabled: true, leisure.m_LastPossibleFrame);
					m_CommandBuffer.RemoveComponent<Leisure>(unfilteredChunkIndex, entity);
				}
				else if (!m_Purposes.HasComponent(entity))
				{
					Entity household = nativeArray3[i].m_Household;
					Entity areaVisitorEntity = (chunk.IsComponentEnabled(ref m_AreaVisitorType, i) ? areaVisitor.m_VisitorEntity : Entity.Null);
					FindLeisure(unfilteredChunkIndex, entity, household, citizen, areaVisitorEntity, in leisure, ref random, m_TouristHouseholds.HasComponent(household));
					nativeArray2[i] = leisure;
				}
			}
		}

		private bool SpendLeisure(int index, Entity entity, Entity areaVisitorEntity, ref Citizen citizen, ref Leisure leisure, Entity providerEntity, bool isEngagedInActivity, bool isOrdinaryStay, ref Unity.Mathematics.Random random)
		{
			bool flag = m_BuildingData.HasComponent(providerEntity) && BuildingUtils.CheckOption(m_BuildingData[providerEntity], BuildingOption.Inactive);
			if (!flag && LeisureUtils.TryGetRide(providerEntity, ref m_PropertyRenters, ref m_RideBuildings, out var ride))
			{
				flag = (ride.m_Flags & AmusementRideFlags.OutOfOrder) != 0;
			}
			if (!flag)
			{
				flag = OverlayDistrictUtils.IsOutsideRequiredDistrict(providerEntity, ref m_Efficiencies, ref m_Owners, ref m_PropertyRenters);
			}
			Entity prefab = m_PrefabRefs[providerEntity].m_Prefab;
			if (m_ServiceAvailables.TryGetComponent(providerEntity, out var componentData) && LeisureUtils.GetServiceAvailability(providerEntity, prefab, componentData.m_ServiceAvailable, ref m_IndustrialProcesses, ref m_Resources) <= 0f)
			{
				flag = true;
			}
			if (!flag)
			{
				LeisureEvent value = new LeisureEvent
				{
					m_Citizen = entity,
					m_Provider = providerEntity
				};
				if (m_ServiceAvailables.HasComponent(providerEntity))
				{
					VisitLocationContext visitLocations = BuildVisitLocationContext();
					if (LeisureUtils.TryGetServiceUsePerDay(providerEntity, prefab, in m_LeisureConfig, ref visitLocations, ref m_ServiceUseContext, out var usePerDay))
					{
						value.m_ServiceUse = MathUtils.RoundToIntRandom(ref random, usePerDay / GetCitizenUpdatesPerDay());
					}
				}
				m_LeisureQueue.Enqueue(value);
			}
			AreaVisitorEventReason areaVisitorEventReason;
			if ((m_SimulationFrame >= leisure.m_LastPossibleFrame || flag) && !isEngagedInActivity)
			{
				areaVisitorEventReason = (flag ? AreaVisitorEventReason.ProviderFailed : AreaVisitorEventReason.LeisureTimeUp);
				if (!flag && leisure.m_LastPossibleFrame == 0 && LeisureUtils.TryGetRide(providerEntity, ref m_PropertyRenters, ref m_RideBuildings, out var _))
				{
					GainLeisure(ref citizen, providerEntity, LeisureUtils.GetRideLeisureGain(in m_LeisureConfig), ref random);
				}
			}
			else
			{
				if (!isOrdinaryStay)
				{
					return true;
				}
				float value2 = LeisureUtils.GetLeisureGainPerRound(in m_LeisureConfig) * GetRoundsPerCitizenUpdate(in m_LeisureConfig);
				int gain = MathUtils.RoundToIntRandom(ref random, value2);
				GainLeisure(ref citizen, providerEntity, gain, ref random);
				float num = -1f;
				if (citizen.GetLeisureCounter() >= 15)
				{
					areaVisitorEventReason = AreaVisitorEventReason.VisitComplete;
				}
				else
				{
					num = random.NextFloat();
					areaVisitorEventReason = ((num < GetLeaveChancePerCitizenUpdate(providerEntity, in citizen)) ? AreaVisitorEventReason.LostInterest : AreaVisitorEventReason.Default);
				}
				TraceStayRoll(entity, providerEntity, in citizen, gain, num, areaVisitorEventReason);
				if (areaVisitorEventReason == AreaVisitorEventReason.Default)
				{
					return true;
				}
			}
			m_AreaVisitorEventQueue.Enqueue(new AreaVisitorEvent
			{
				m_Citizen = entity,
				m_Provider = providerEntity,
				m_Action = AreaVisitorActionType.Leave,
				m_Reason = areaVisitorEventReason,
				m_Source = AreaVisitorEventSource.Leisure,
				m_LastPossibleFrameAtLeave = leisure.m_LastPossibleFrame
			});
			m_CommandBuffer.RemoveComponent<Leisure>(index, entity);
			return false;
		}

		private void GainLeisure(ref Citizen citizen, Entity providerEntity, int gain, ref Unity.Mathematics.Random random)
		{
			int leisureCounter = citizen.GetLeisureCounter();
			gain = math.min(gain, 15 - leisureCounter);
			if (gain > 0)
			{
				float visitGrade = LeisureUtils.GetVisitGrade(in m_LeisureConfig, GetVenueValue(providerEntity));
				float blendedLeisureQuality = LeisureUtils.GetBlendedLeisureQuality(citizen.GetLeisureQuality(), leisureCounter, gain, visitGrade);
				citizen.SetLeisureQuality(MathUtils.RoundToIntRandom(ref random, blendedLeisureQuality));
				citizen.SetLeisureCounter(leisureCounter + gain);
				if ((citizen.m_State & (CitizenFlags.Tourist | CitizenFlags.Commuter)) == 0)
				{
					m_LeisureInflowQueue.Enqueue(new LeisureInflow
					{
						m_Venue = providerEntity,
						m_Gain = gain,
						m_Grade = visitGrade
					});
				}
			}
		}

		private float GetVenueValue(Entity providerEntity)
		{
			float occupancyValue = LeisureUtils.GetOccupancyValue(in m_LeisureConfig, GetProviderOccupancy(providerEntity));
			return LeisureUtils.GetOccupancyAdjustedLeisurePoints(providerEntity, occupancyValue, ref m_LeisurePoints);
		}

		private float GetLeaveChancePerCitizenUpdate(Entity providerEntity, in Citizen citizen)
		{
			return LeisureSystem.GetLeaveChancePerCitizenUpdate(LeisureUtils.GetLeaveChancePerRound(in m_LeisureConfig, GetVenueValue(providerEntity), citizen.GetLeisureCounter(), citizen.GetLeisureQuality()), in m_LeisureConfig);
		}

		private void TraceStayRoll(Entity entity, Entity providerEntity, in Citizen citizen, int gain, float roll, AreaVisitorEventReason outcome)
		{
			if (m_LeisureStayRolls.TryGetBuffer(entity, out var bufferData))
			{
				if (bufferData.Length > 0 && bufferData[bufferData.Length - 1].m_Provider != providerEntity)
				{
					bufferData.Clear();
				}
				if (bufferData.Length >= 20)
				{
					bufferData.RemoveAt(0);
				}
				float venueValue = GetVenueValue(providerEntity);
				int leisureCounter = citizen.GetLeisureCounter();
				int leisureQuality = citizen.GetLeisureQuality();
				float leaveChancePerRound = LeisureUtils.GetLeaveChancePerRound(in m_LeisureConfig, venueValue, leisureCounter, leisureQuality);
				bufferData.Add(new LeisureStayRoll
				{
					m_Provider = providerEntity,
					m_Gain = gain,
					m_Counter = leisureCounter,
					m_Quality = leisureQuality,
					m_VisitGrade = LeisureUtils.GetVisitGrade(in m_LeisureConfig, venueValue),
					m_VenueValueRatio = LeisureUtils.GetVenueValueRatio(in m_LeisureConfig, venueValue),
					m_BaseChancePerRound = LeisureUtils.GetBaseLeaveChancePerRound(in m_LeisureConfig, venueValue),
					m_Shortfall = LeisureUtils.GetLeaveChanceShortfall(in m_LeisureConfig, venueValue, leisureQuality),
					m_ChancePerRound = leaveChancePerRound,
					m_RoundsPerUpdate = GetRoundsPerCitizenUpdate(in m_LeisureConfig),
					m_ChancePerRoll = LeisureSystem.GetLeaveChancePerCitizenUpdate(leaveChancePerRound, in m_LeisureConfig),
					m_Roll = roll,
					m_Outcome = outcome
				});
			}
		}

		private float GetRequiredStaySeconds(Entity destination, int leisureCounter)
		{
			if (LeisureUtils.TryGetRide(destination, ref m_PropertyRenters, ref m_RideBuildings, out var _) || !m_PrefabRefs.TryGetComponent(destination, out var componentData) || !m_LeisureProviderDatas.HasComponent(componentData.m_Prefab))
			{
				return m_LeisureConfig.m_VisitDuration;
			}
			return LeisureUtils.GetRequiredStayRounds(in m_LeisureConfig, GetVenueValue(destination), leisureCounter) * m_LeisureConfig.m_VisitDuration;
		}

		private float GetWeight(LeisureType type, int disposableIncome, int affluenceIncome, CitizenAge age)
		{
			float num = 1f;
			float num2;
			float xMin;
			float num3;
			switch (type)
			{
			case LeisureType.Meals:
				num2 = 10f;
				xMin = 0.2f;
				num3 = age switch
				{
					CitizenAge.Child => 10f,
					CitizenAge.Teen => 25f,
					CitizenAge.Elderly => 35f,
					_ => 35f,
				};
				break;
			case LeisureType.Entertainment:
				num2 = 10f;
				xMin = 0.3f;
				num3 = age switch
				{
					CitizenAge.Child => 0f,
					CitizenAge.Teen => 45f,
					CitizenAge.Elderly => 10f,
					_ => 45f,
				};
				break;
			case LeisureType.Commercial:
				num2 = 10f;
				xMin = 0.4f;
				num3 = age switch
				{
					CitizenAge.Child => 20f,
					CitizenAge.Teen => 25f,
					CitizenAge.Elderly => 25f,
					_ => 30f,
				};
				break;
			case LeisureType.CityIndoors:
			case LeisureType.CityPark:
			case LeisureType.CityBeach:
				num2 = 10f;
				xMin = 0f;
				num3 = age switch
				{
					CitizenAge.Child => 30f,
					CitizenAge.Teen => 25f,
					CitizenAge.Elderly => 15f,
					_ => 30f,
				};
				num = type switch
				{
					LeisureType.CityIndoors => 1f,
					LeisureType.CityPark => 2f * (1f - 0.95f * m_Weather),
					_ => 0.05f + 4f * math.saturate(0.35f - m_Weather) * math.saturate((m_Temperature - 20f) / 30f),
				};
				break;
			case LeisureType.Travel:
				num2 = 1f;
				xMin = 0.5f;
				num = 0.5f + math.saturate((30f - m_Temperature) / 50f);
				num3 = age switch
				{
					CitizenAge.Child => 15f,
					CitizenAge.Teen => 15f,
					CitizenAge.Elderly => 30f,
					_ => 40f,
				};
				break;
			case LeisureType.Amenities:
				num2 = 1f;
				xMin = 0f;
				num3 = age switch
				{
					CitizenAge.Child => 25f,
					CitizenAge.Teen => 20f,
					CitizenAge.Elderly => 25f,
					_ => 25f,
				};
				break;
			default:
				num2 = 0f;
				xMin = 0f;
				num3 = 0f;
				num = 0f;
				break;
			}
			return num3 * num * num2 * math.smoothstep(xMin, 1f, math.max(0.01f, (float)disposableIncome / (float)affluenceIncome));
		}

		private LeisureType SelectLeisureType(Entity household, bool tourist, Citizen citizenData, ref Unity.Mathematics.Random random, bool trace, ref LeisureSearchInfo searchInfo)
		{
			if (tourist)
			{
				float num = (searchInfo.m_ChanceRoll = random.NextFloat());
				if (num < m_LeisureConfig.m_TouristAttractionChance)
				{
					searchInfo.m_TypeSource = LeisureTypeSource.TouristAttractionChance;
					return LeisureType.Attractions;
				}
				if (num < m_LeisureConfig.m_TouristAttractionChance + m_LeisureConfig.m_LeisureDistrictChance)
				{
					searchInfo.m_TypeSource = LeisureTypeSource.DistrictChance;
					return LeisureUtils.GetRandomLeisureDistrictType(ref random);
				}
			}
			else if ((searchInfo.m_ChanceRoll = random.NextFloat()) < m_LeisureConfig.m_LeisureDistrictChance)
			{
				searchInfo.m_TypeSource = LeisureTypeSource.DistrictChance;
				return LeisureUtils.GetRandomLeisureDistrictType(ref random);
			}
			if (TryGetLeisureIncomes(household, tourist, citizenData, out var disposableIncome, out var affluenceIncome))
			{
				CitizenAge age = citizenData.GetAge();
				FixedList128Bytes<float> weights = default(FixedList128Bytes<float>);
				for (int i = 0; i < 15; i++)
				{
					weights.Add(GetWeight((LeisureType)i, disposableIncome, affluenceIncome, age));
				}
				searchInfo.m_IncomeRatio = (float)disposableIncome / (float)affluenceIncome;
				searchInfo.m_TypeSource = LeisureTypeSource.Weighted;
				LeisureType leisureType = RollLeisureType(in weights, ref random, trace, ref searchInfo);
				if (leisureType != LeisureType.Count)
				{
					return leisureType;
				}
			}
			UnityEngine.Debug.LogWarning("Leisure type randomization failed");
			searchInfo.m_TypeSource = LeisureTypeSource.Failed;
			return LeisureType.Count;
		}

		private LeisureType SelectAmenityLeisureType(Entity household, bool tourist, Citizen citizenData, ref Unity.Mathematics.Random random, bool trace, ref LeisureSearchInfo searchInfo)
		{
			searchInfo.m_TypeSource = LeisureTypeSource.AmenityInDistrict;
			if (TryGetLeisureIncomes(household, tourist, citizenData, out var disposableIncome, out var affluenceIncome))
			{
				CitizenAge age = citizenData.GetAge();
				FixedList128Bytes<float> weights = default(FixedList128Bytes<float>);
				for (int i = 0; i < 15; i++)
				{
					weights.Add(LeisureUtils.IsAmenityLeisureType((LeisureType)i) ? GetWeight((LeisureType)i, disposableIncome, affluenceIncome, age) : 0f);
				}
				searchInfo.m_IncomeRatio = (float)disposableIncome / (float)affluenceIncome;
				LeisureType leisureType = RollLeisureType(in weights, ref random, trace, ref searchInfo);
				if (leisureType != LeisureType.Count)
				{
					return leisureType;
				}
			}
			return LeisureType.Amenities;
		}

		private LeisureType SelectDistrictLeisureType(Entity household, bool tourist, Citizen citizenData, ref Unity.Mathematics.Random random, bool trace, ref LeisureSearchInfo searchInfo)
		{
			searchInfo.m_TypeSource = LeisureTypeSource.InDistrict;
			if (TryGetLeisureIncomes(household, tourist, citizenData, out var disposableIncome, out var affluenceIncome))
			{
				CitizenAge age = citizenData.GetAge();
				FixedList128Bytes<float> weights = default(FixedList128Bytes<float>);
				float num = 0f;
				int num2 = 0;
				for (int i = 0; i < 15; i++)
				{
					LeisureType leisureType = (LeisureType)i;
					float item = ((LeisureUtils.IsMeetingLeisureType(leisureType) || LeisureUtils.IsAmenityLeisureType(leisureType)) ? 0f : GetWeight(leisureType, disposableIncome, affluenceIncome, age));
					weights.Add(in item);
					if (item > 0f && !LeisureUtils.IsLeisureDistrictType(leisureType))
					{
						num += item;
						num2++;
					}
				}
				float value = ((num2 > 0) ? (num / (float)num2) : 0f);
				for (int j = 0; j < weights.Length; j++)
				{
					LeisureType leisureType2 = (LeisureType)j;
					if (LeisureUtils.IsLeisureDistrictType(leisureType2))
					{
						weights[j] = value;
					}
					weights[j] *= m_LeisureConfig.GetDistrictLeisureTypeMultiplier(leisureType2);
				}
				searchInfo.m_IncomeRatio = (float)disposableIncome / (float)affluenceIncome;
				LeisureType leisureType3 = RollLeisureType(in weights, ref random, trace, ref searchInfo);
				if (leisureType3 != LeisureType.Count)
				{
					return leisureType3;
				}
			}
			return LeisureUtils.GetRandomLeisureDistrictType(ref random);
		}

		private bool TryGetLeisureIncomes(Entity household, bool tourist, Citizen citizenData, out int disposableIncome, out int affluenceIncome)
		{
			if (!m_Households.HasComponent(household) || !m_Resources.HasBuffer(household) || !m_HouseholdCitizens.HasBuffer(household))
			{
				disposableIncome = 0;
				affluenceIncome = 0;
				return false;
			}
			if (tourist)
			{
				disposableIncome = EconomyUtils.GetTouristDisposableIncome(citizenData, m_EconomyParameters, m_EconomyParameters.m_TouristTravelSpendMultiplier);
				affluenceIncome = EconomyUtils.GetAffluenceReferenceIncome(m_EconomyParameters);
			}
			else
			{
				PropertyRenter propertyRenter = (m_Renters.HasComponent(household) ? m_Renters[household] : default(PropertyRenter));
				disposableIncome = EconomyUtils.GetHouseholdDisposableIncome(m_Households[household], propertyRenter);
				affluenceIncome = EconomyUtils.GetAffluenceReferenceIncome(m_EconomyParameters) * m_HouseholdCitizens[household].Length;
			}
			return true;
		}

		private static LeisureType RollLeisureType(in FixedList128Bytes<float> weights, ref Unity.Mathematics.Random random, bool trace, ref LeisureSearchInfo searchInfo)
		{
			float num = 0f;
			for (int i = 0; i < weights.Length; i++)
			{
				num += weights[i];
			}
			float num2 = random.NextFloat();
			float num3 = num * num2;
			searchInfo.m_WeightRoll = num2;
			if (trace)
			{
				searchInfo.m_TypeWeights = weights;
			}
			for (int j = 0; j < weights.Length; j++)
			{
				if (!(weights[j] <= 0f))
				{
					num3 -= weights[j];
					if (num3 <= 0.001f)
					{
						return (LeisureType)j;
					}
				}
			}
			return LeisureType.Count;
		}

		private LeisureType GetLeisureType(int chunkIndex, Entity areaVisitorEntity, Entity household, bool tourist, Citizen citizenData, ref Unity.Mathematics.Random random, bool trace, ref LeisureSearchInfo searchInfo)
		{
			LeisureState componentData = default(LeisureState);
			if (areaVisitorEntity != Entity.Null)
			{
				m_LeisureStates.TryGetComponent(areaVisitorEntity, out componentData);
			}
			bool flag = componentData.m_LeisureDistrict != Entity.Null;
			bool visitAmenities = componentData.m_VisitAmenities;
			if (flag && HasEnteredLeisureDistrict(areaVisitorEntity) && (visitAmenities || (!LastVisitWasAmenity(areaVisitorEntity) && !componentData.m_AmenityNotFound && ShouldVisitAmenities(componentData.m_LeisureDistrict, ref random))))
			{
				componentData.m_VisitAmenities = true;
				m_CommandBuffer.SetComponent(chunkIndex, areaVisitorEntity, componentData);
				return SelectAmenityLeisureType(household, tourist, citizenData, ref random, trace, ref searchInfo);
			}
			if (flag)
			{
				return SelectDistrictLeisureType(household, tourist, citizenData, ref random, trace, ref searchInfo);
			}
			return SelectLeisureType(household, tourist, citizenData, ref random, trace, ref searchInfo);
		}

		private void FindLeisure(int chunkIndex, Entity citizen, Entity household, Citizen citizenData, Entity areaVisitorEntity, in Leisure leisure, ref Unity.Mathematics.Random random, bool tourist)
		{
			bool flag = m_LeisureSearchInfos.HasComponent(citizen);
			LeisureSearchInfo searchInfo = new LeisureSearchInfo
			{
				m_SearchFrame = m_SimulationFrame
			};
			LeisureType leisureType = (searchInfo.m_Type = GetLeisureType(chunkIndex, areaVisitorEntity, household, tourist, citizenData, ref random, flag, ref searchInfo));
			if (flag && m_LeisureCandidates.TryGetBuffer(citizen, out var bufferData))
			{
				bufferData.Clear();
			}
			if ((uint)leisureType < 15u)
			{
				DebugWatchCounters.Increment(m_RequestedLeisureTypes, (int)leisureType);
			}
			if (LeisureUtils.IsMeetingLeisureType(leisureType))
			{
				if (m_Purposes.HasComponent(citizen))
				{
					m_CommandBuffer.RemoveComponent<TravelPurpose>(chunkIndex, citizen);
				}
				m_MeetingQueue.Enqueue(new AddMeetingSystem.AddMeeting
				{
					m_Household = household,
					m_Type = leisureType
				});
				if (flag)
				{
					m_LeisureSearchInfos[citizen] = searchInfo;
				}
				return;
			}
			m_CommandBuffer.AddComponent(chunkIndex, citizen, in m_PathfindTypes);
			m_CommandBuffer.SetComponent(chunkIndex, citizen, new PathInformation
			{
				m_State = PathFlags.Pending
			});
			CreatureData creatureData;
			PseudoRandomSeed randomSeed;
			Entity entity = ObjectEmergeSystem.SelectResidentPrefab(citizenData, m_HumanChunks, m_EntityType, ref m_CreatureDataType, ref m_ResidentDataType, out creatureData, out randomSeed);
			HumanData humanData = default(HumanData);
			if (entity != Entity.Null)
			{
				humanData = m_PrefabHumanData[entity];
			}
			Household household2 = m_Households[household];
			DynamicBuffer<HouseholdCitizen> dynamicBuffer = m_HouseholdCitizens[household];
			PathfindWeights pathfindWeights = CitizenUtils.GetPathfindWeights(citizenData, household2, dynamicBuffer.Length);
			float remainingLeisureSeconds = ((leisure.m_LastPossibleFrame > m_SimulationFrame) ? ((float)(leisure.m_LastPossibleFrame - m_SimulationFrame) / 60f) : 0f);
			LeisureState componentData;
			bool insideLeisureDistrict = areaVisitorEntity != Entity.Null && m_LeisureStates.TryGetComponent(areaVisitorEntity, out componentData) && componentData.m_LeisureDistrict != Entity.Null;
			float priorityCost;
			float travelCost;
			float leisureMaxCost = m_TripPriorityParameters.GetLeisureMaxCost(citizenData, pathfindWeights.time, remainingLeisureSeconds, insideLeisureDistrict, out priorityCost, out travelCost);
			PathfindParameters parameters = new PathfindParameters
			{
				m_MaxSpeed = 277.77777f,
				m_WalkSpeed = humanData.m_WalkSpeed,
				m_Weights = pathfindWeights,
				m_Methods = (PathMethod.Pedestrian | PathMethod.Taxi | RouteUtils.GetPublicTransportMethods(m_TimeOfDay)),
				m_TaxiIgnoredRules = VehicleUtils.GetIgnoredPathfindRulesTaxiDefaults(),
				m_MaxCost = math.max(CitizenBehaviorSystem.kMaxPathfindCost, m_DynamicLeisureMaxCost)
			};
			SetupQueueTarget origin = new SetupQueueTarget
			{
				m_Type = SetupTargetType.CurrentLocation,
				m_Methods = PathMethod.Pedestrian,
				m_RandomCost = 30f
			};
			SetupQueueTarget destination = new SetupQueueTarget
			{
				m_Type = SetupTargetType.Leisure,
				m_Methods = PathMethod.Pedestrian,
				m_Value = (int)leisureType,
				m_RandomCost = 30f,
				m_ActivityMask = creatureData.m_SupportedActivities,
				m_Entity = citizen
			};
			destination.m_ActivityMask.m_Mask |= new ActivityMask(ActivityType.WaitingAccess).m_Mask;
			destination.m_ActivityMask.m_Mask &= ~new ActivityMask(ActivityType.JoyRideSitting).m_Mask;
			if (m_PropertyRenters.TryGetComponent(household, out var componentData2))
			{
				parameters.m_Authorization1 = componentData2.m_Property;
			}
			if (m_Workers.HasComponent(citizen))
			{
				Worker worker = m_Workers[citizen];
				if (m_PropertyRenters.HasComponent(worker.m_Workplace))
				{
					parameters.m_Authorization2 = m_PropertyRenters[worker.m_Workplace].m_Property;
				}
				else
				{
					parameters.m_Authorization2 = worker.m_Workplace;
				}
			}
			float value = 20f;
			if (m_CurrentDistrictData.TryGetComponent(componentData2.m_Property, out var componentData3))
			{
				CurrentOverlayDistrict currentOverlayDistrict = (m_CurrentOverlayDistricts.HasComponent(componentData2.m_Property) ? m_CurrentOverlayDistricts[componentData2.m_Property] : default(CurrentOverlayDistrict));
				AreaUtils.ApplyModifier(ref value, componentData3, currentOverlayDistrict, m_DistrictModifiers, DistrictModifierType.BikeProbability);
			}
			bool flag2 = random.NextFloat(100f) < value;
			if (m_CarKeepers.IsComponentEnabled(citizen))
			{
				Entity car = m_CarKeepers[citizen].m_Car;
				if (m_ParkedCarData.HasComponent(car))
				{
					PrefabRef prefabRef = m_PrefabRefs[car];
					ParkedCar parkedCar = m_ParkedCarData[car];
					CarData carData = m_PrefabCarData[prefabRef.m_Prefab];
					parameters.m_MaxSpeed.x = carData.m_MaxSpeed;
					parameters.m_ParkingTarget = parkedCar.m_Lane;
					parameters.m_ParkingDelta = parkedCar.m_CurvePosition;
					parameters.m_ParkingSize = VehicleUtils.GetParkingSize(car, ref m_PrefabRefs, ref m_ObjectGeometryData);
					parameters.m_Methods |= VehicleUtils.GetPathMethods(carData) | PathMethod.Parking;
					parameters.m_IgnoredRules = VehicleUtils.GetIgnoredPathfindRules(carData);
					if (m_PersonalCarData.TryGetComponent(car, out var componentData4) && (componentData4.m_State & PersonalCarFlags.HomeTarget) == 0)
					{
						parameters.m_PathfindFlags |= PathfindFlags.ParkingReset;
					}
				}
			}
			else if (m_BicycleOwners.IsComponentEnabled(citizen) && flag2)
			{
				Entity bicycle = m_BicycleOwners[citizen].m_Bicycle;
				if (!m_PrefabRefs.TryGetComponent(bicycle, out var componentData5) && m_CurrentBuildings.TryGetComponent(citizen, out var componentData6) && componentData6.m_CurrentBuilding == componentData2.m_Property)
				{
					Unity.Mathematics.Random random2 = citizenData.GetPseudoRandom(CitizenPseudoRandom.BicycleModel);
					componentData5.m_Prefab = m_PersonalCarSelectData.SelectVehiclePrefab(ref random2, 1, 0, avoidTrailers: true, noSlowVehicles: false, bicycle: true, out var _);
				}
				if (m_PrefabCarData.TryGetComponent(componentData5.m_Prefab, out var componentData7) && m_ObjectGeometryData.TryGetComponent(componentData5.m_Prefab, out var componentData8))
				{
					parameters.m_MaxSpeed.x = componentData7.m_MaxSpeed;
					parameters.m_ParkingSize = VehicleUtils.GetParkingSize(componentData8, out var _);
					parameters.m_Methods |= PathMethod.Bicycle | PathMethod.BicycleParking;
					parameters.m_IgnoredRules = VehicleUtils.GetIgnoredPathfindRulesBicycleDefaults();
					if (m_ParkedCarData.TryGetComponent(bicycle, out var componentData9))
					{
						parameters.m_ParkingTarget = componentData9.m_Lane;
						parameters.m_ParkingDelta = componentData9.m_CurvePosition;
						if (m_PersonalCarData.TryGetComponent(bicycle, out var componentData10) && (componentData10.m_State & PersonalCarFlags.HomeTarget) == 0)
						{
							parameters.m_PathfindFlags |= PathfindFlags.ParkingReset;
						}
					}
					else
					{
						origin.m_Methods |= PathMethod.Bicycle;
						origin.m_RoadTypes |= RoadTypes.Bicycle;
					}
				}
			}
			SetupQueueItem value2 = new SetupQueueItem(citizen, parameters, origin, destination);
			m_PathfindQueue.Enqueue(value2);
			if (flag)
			{
				searchInfo.m_Pathfind = true;
				searchInfo.m_InsideLeisureDistrict = insideLeisureDistrict;
				searchInfo.m_Methods = parameters.m_Methods;
				searchInfo.m_PathfindWeights = pathfindWeights.m_Value;
				searchInfo.m_PriorityMaxCost = priorityCost;
				searchInfo.m_TimeMaxCost = travelCost;
				searchInfo.m_MaxCost = parameters.m_MaxCost;
				m_LeisureSearchInfos[citizen] = searchInfo;
			}
		}

		private void ResetVisitorTargetState(int unfilteredChunkIndex, Entity visitorEntity, float travelDistance = 0f)
		{
			if (m_LeisureStates.TryGetComponent(visitorEntity, out var componentData))
			{
				componentData.m_FirstUpdateAtTarget = true;
				componentData.m_PendingTravelDistance = travelDistance;
				m_CommandBuffer.SetComponent(unfilteredChunkIndex, visitorEntity, componentData);
			}
		}

		private void RetargetLeisureDistrict(int unfilteredChunkIndex, Entity entity, Entity visitorEntity, ref Leisure leisure)
		{
			m_AreaVisitorEventQueue.Enqueue(new AreaVisitorEvent
			{
				m_Citizen = entity,
				m_Provider = leisure.m_TargetAgent,
				m_Action = AreaVisitorActionType.FinishStop,
				m_Source = AreaVisitorEventSource.Leisure
			});
			leisure.m_TargetAgent = Entity.Null;
			m_CommandBuffer.RemoveComponent<Target>(unfilteredChunkIndex, entity);
			ResetVisitorTargetState(unfilteredChunkIndex, visitorEntity);
		}

		private void EnterLeisureDistrict(int unfilteredChunkIndex, Entity entity, Entity provider, Entity visitorEntity, uint lastPossibleFrame, bool isAmenity, ref LeisureState leisureState)
		{
			if (m_VisitedLeisures.TryGetBuffer(visitorEntity, out var bufferData))
			{
				bool num = bufferData.Length == 0;
				bufferData.Add(new VisitedLeisures
				{
					m_Entity = provider,
					m_IsAmenity = isAmenity,
					m_TravelDistance = leisureState.m_PendingTravelDistance,
					m_Occupancy = GetProviderOccupancy(provider)
				});
				if (num)
				{
					leisureState.m_EntryFee = GetEntryFee(leisureState.m_LeisureDistrict);
					m_AreaVisitorEventQueue.Enqueue(new AreaVisitorEvent
					{
						m_Citizen = entity,
						m_Provider = provider,
						m_Action = AreaVisitorActionType.Enter,
						m_Source = AreaVisitorEventSource.Leisure,
						m_EntryFee = leisureState.m_EntryFee
					});
					leisureState.m_TargetVisitCount = (byte)SelectTargetVisitCount(lastPossibleFrame);
				}
				leisureState.m_LeisureChangeFrame = (isAmenity ? (m_SimulationFrame + (uint)m_LeisureConfig.m_MinVisitDuration) : CalculateLeisureChangeFrame(leisureState.m_TargetVisitCount, CountTargetVisits(bufferData), lastPossibleFrame));
			}
			else
			{
				leisureState.m_LeisureChangeFrame = uint.MaxValue;
			}
			leisureState.m_FirstUpdateAtTarget = false;
			leisureState.m_VisitAmenities = false;
			leisureState.m_PendingTravelDistance = 0f;
			m_CommandBuffer.SetComponent(unfilteredChunkIndex, visitorEntity, leisureState);
		}

		private int GetEntryFee(Entity district)
		{
			if (!m_Policies.TryGetBuffer(district, out var bufferData))
			{
				return 0;
			}
			return OverlayDistrictUtils.CalculateEntryFee(bufferData, in m_LeisureConfig, in m_LeisureDistrictConfig, in m_ParkTierDatas);
		}

		private float GetProviderOccupancy(Entity provider)
		{
			VisitLocationContext context = BuildVisitLocationContext();
			if (!m_PrefabRefs.TryGetComponent(provider, out var componentData) || !LeisureUtils.TryGetProviderOccupancy(provider, componentData.m_Prefab, ref context, out var occupancy))
			{
				return 0f;
			}
			return occupancy;
		}

		private AreaVisitorEventReason GetNothingOfferedReason(Entity visitorEntity, bool visitAmenities)
		{
			if (visitAmenities)
			{
				return AreaVisitorEventReason.AmenitiesNotFound;
			}
			if (!m_LeisureStates.TryGetComponent(visitorEntity, out var componentData) || !m_DistrictProviders.TryGetBuffer(componentData.m_LeisureDistrict, out var bufferData) || !m_VisitedLeisures.TryGetBuffer(visitorEntity, out var bufferData2))
			{
				return AreaVisitorEventReason.NothingLeftToVisit;
			}
			VisitLocationContext context = BuildVisitLocationContext();
			for (int i = 0; i < bufferData.Length; i++)
			{
				Entity provider = bufferData[i].m_Provider;
				if (!HasVisited(bufferData2, provider) && m_PrefabRefs.TryGetComponent(provider, out var componentData2) && LeisureUtils.TryGetProviderOccupancy(provider, componentData2.m_Prefab, ref context, out var occupancy) && occupancy >= m_CapacityHardCapMultiplier)
				{
					return AreaVisitorEventReason.BuildingsFull;
				}
			}
			return AreaVisitorEventReason.NothingLeftToVisit;
		}

		private static bool HasVisited(DynamicBuffer<VisitedLeisures> visitedLeisures, Entity provider)
		{
			for (int i = 0; i < visitedLeisures.Length; i++)
			{
				if (visitedLeisures[i].m_Entity == provider)
				{
					return true;
				}
			}
			return false;
		}

		private VisitLocationContext BuildVisitLocationContext()
		{
			return new VisitLocationContext
			{
				m_LocationVisitors = m_LocationVisitors,
				m_RideVisitors = m_RideVisitors,
				m_InstalledUpgrades = m_InstalledUpgrades,
				m_PropertyRenters = m_PropertyRenters,
				m_PrefabRefs = m_PrefabRefs,
				m_VisitLocationDatas = m_VisitLocationDatas,
				m_AmusementRideDatas = m_AmusementRideDatas,
				m_VisitLocationPerCellDatas = m_VisitLocationPerCellDatas,
				m_BuildingPrefabDatas = m_BuildingPrefabDatas,
				m_BuildingPropertyDatas = m_BuildingPropertyDatas,
				m_MixedBuildingCompanyRentPercentage = m_EconomyParameters.m_MixedBuildingCompanyRentPercentage
			};
		}

		private bool TryResolveLeisureDistrictOf(int unfilteredChunkIndex, Entity entity, Entity visitorEntity)
		{
			if (visitorEntity == Entity.Null || !m_LeisureStates.TryGetComponent(visitorEntity, out var leisureState))
			{
				return true;
			}
			return TryResolveLeisureDistrict(unfilteredChunkIndex, entity, visitorEntity, ref leisureState);
		}

		private bool TryResolveLeisureDistrict(int unfilteredChunkIndex, Entity entity, Entity visitorEntity, ref LeisureState leisureState)
		{
			if (leisureState.m_LeisureDistrict == Entity.Null || m_LeisureDistricts.HasComponent(leisureState.m_LeisureDistrict))
			{
				return true;
			}
			CurrentBuilding componentData;
			CurrentOverlayDistrict overlayDistrict = AreaUtils.GetOverlayDistrict(m_CurrentBuildings.TryGetComponent(entity, out componentData) ? componentData.m_CurrentBuilding : Entity.Null, ref m_CurrentOverlayDistricts, ref m_PropertyRenters);
			if (overlayDistrict.m_District == Entity.Null || !m_LeisureDistricts.HasComponent(overlayDistrict.m_District))
			{
				return false;
			}
			leisureState.m_LeisureDistrict = overlayDistrict.m_District;
			m_CommandBuffer.SetComponent(unfilteredChunkIndex, visitorEntity, leisureState);
			return true;
		}

		private int SelectTargetVisitCount(uint lastPossibleFrame)
		{
			uint num = ((lastPossibleFrame > m_SimulationFrame) ? (lastPossibleFrame - m_SimulationFrame) : 0u);
			return math.clamp((int)m_LeisureConfig.GetPlannableVisitCount((float)num / 60f), 1, math.max(1, m_LeisureConfig.m_MaxPlannedVisits));
		}

		private int CountTargetVisits(DynamicBuffer<VisitedLeisures> visitedLeisures)
		{
			int num = 0;
			for (int i = 0; i < visitedLeisures.Length; i++)
			{
				if (!visitedLeisures[i].m_IsAmenity)
				{
					num++;
				}
			}
			return num;
		}

		private bool HasFinishedPlannedVisits(Entity visitorEntity, in LeisureState leisureState)
		{
			if (m_VisitedLeisures.TryGetBuffer(visitorEntity, out var bufferData))
			{
				return CountTargetVisits(bufferData) >= leisureState.m_TargetVisitCount;
			}
			return false;
		}

		private bool ShouldVisitAmenities(Entity district, ref Unity.Mathematics.Random random)
		{
			float value = m_LeisureConfig.m_AmenitiesChance;
			if (m_DistrictModifiers.TryGetBuffer(district, out var bufferData))
			{
				AreaUtils.ApplyModifier(ref value, bufferData, DistrictModifierType.AmenityNeed);
			}
			return random.NextFloat() < value;
		}

		private bool LastVisitWasAmenity(Entity visitorEntity)
		{
			if (visitorEntity != Entity.Null && m_VisitedLeisures.TryGetBuffer(visitorEntity, out var bufferData) && bufferData.Length > 0)
			{
				return bufferData[bufferData.Length - 1].m_IsAmenity;
			}
			return false;
		}

		private bool HasEnteredLeisureDistrict(Entity visitorEntity)
		{
			if (visitorEntity != Entity.Null && m_VisitedLeisures.TryGetBuffer(visitorEntity, out var bufferData))
			{
				return bufferData.Length > 0;
			}
			return false;
		}

		private uint CalculateLeisureChangeFrame(int targetVisitCount, int visitedCount, uint lastPossibleFrame)
		{
			int num = math.max(0, targetVisitCount - visitedCount);
			uint num2 = math.min(((lastPossibleFrame > m_SimulationFrame) ? (lastPossibleFrame - m_SimulationFrame) : 0) / (uint)(num + 1), (uint)(m_LeisureConfig.m_VisitDuration * 60f));
			if (num2 < (uint)m_LeisureConfig.m_MinVisitDuration)
			{
				num2 = (uint)m_LeisureConfig.m_MinVisitDuration;
			}
			return m_SimulationFrame + num2;
		}

		private void LeaveLeisureDistrict(int unfilteredChunkIndex, Entity entity, Entity visitorEntity, Entity provider, AreaVisitorEventReason reason, bool isAreaVisitorEnabled, uint lastPossibleFrame)
		{
			if (isAreaVisitorEnabled)
			{
				m_AreaVisitorEventQueue.Enqueue(new AreaVisitorEvent
				{
					m_Citizen = entity,
					m_Provider = provider,
					m_Action = AreaVisitorActionType.Leave,
					m_Reason = reason,
					m_Source = AreaVisitorEventSource.Leisure,
					m_LastPossibleFrameAtLeave = lastPossibleFrame
				});
			}
		}

		private void ReportRoundTripTooLong(Entity entity, Entity destination)
		{
			m_AreaVisitorEventQueue.Enqueue(new AreaVisitorEvent
			{
				m_Citizen = entity,
				m_Provider = destination,
				m_Action = AreaVisitorActionType.Target,
				m_Source = AreaVisitorEventSource.Leisure
			});
			m_AreaVisitorEventQueue.Enqueue(new AreaVisitorEvent
			{
				m_Citizen = entity,
				m_Provider = destination,
				m_Action = AreaVisitorActionType.LeaveBeforeEnter,
				m_Reason = AreaVisitorEventReason.RoundTripTooLong,
				m_Source = AreaVisitorEventSource.Leisure
			});
		}

		private void InitLeisureDistrictVisitor(int unfilteredChunkIndex, Entity entity, Entity destination, CurrentOverlayDistrict overlayDistrict, LeisureTravelMethod travelMethod, ref AreaVisitor areaVisitor)
		{
			if (m_LeisureStates.HasComponent(areaVisitor.m_VisitorEntity) && !m_Deleteds.HasComponent(areaVisitor.m_VisitorEntity))
			{
				m_CommandBuffer.AddComponent<Deleted>(unfilteredChunkIndex, areaVisitor.m_VisitorEntity);
			}
			Entity entity2 = m_CommandBuffer.CreateEntity(unfilteredChunkIndex, m_LeisureAreaVisitorArchetype);
			LeisureState component = new LeisureState
			{
				m_LeisureDistrict = overlayDistrict.m_District,
				m_FirstUpdateAtTarget = true,
				m_TravelMethod = travelMethod
			};
			m_CommandBuffer.SetComponent(unfilteredChunkIndex, entity2, component);
			m_CommandBuffer.AddBuffer<VisitedLeisures>(unfilteredChunkIndex, entity2);
			areaVisitor.m_VisitorEntity = entity2;
			m_CommandBuffer.SetComponent(unfilteredChunkIndex, entity, areaVisitor);
			m_CommandBuffer.SetComponentEnabled<AreaVisitor>(unfilteredChunkIndex, entity, value: true);
			m_AreaVisitorEventQueue.Enqueue(new AreaVisitorEvent
			{
				m_Citizen = entity,
				m_Provider = destination,
				m_Action = AreaVisitorActionType.Target,
				m_Source = AreaVisitorEventSource.Leisure
			});
		}

		void IJobChunk.Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
		{
			Execute(in chunk, unfilteredChunkIndex, useEnabledMask, in chunkEnabledMask);
		}
	}


	public static readonly int kUpdatePerDay = 4096;

	public static readonly float kCitizenUpdateSeconds = (float)(262144 / kUpdatePerDay * 16) / 60f;

	private SimulationSystem m_SimulationSystem;

	private EndFrameBarrier m_EndFrameBarrier;

	private PathfindSetupSystem m_PathFindSetupSystem;

	private TimeSystem m_TimeSystem;

	private ResourceSystem m_ResourceSystem;

	private ClimateSystem m_ClimateSystem;

	private AddMeetingSystem m_AddMeetingSystem;

	private CityProductionStatisticSystem m_CityProductionStatisticSystem;

	private CityConfigurationSystem m_CityConfigurationSystem;

	private AreaVisitorEventSystem m_AreaVisitorEventSystem;

	private LeisureContributionSystem m_LeisureContributionSystem;

	private EntityQuery m_LeisureQuery;

	private EntityQuery m_EconomyParameterQuery;

	private EntityQuery m_LeisureParameterQuery;

	private EntityQuery m_TripPriorityParametersQuery;

	private EntityQuery m_ResidentPrefabQuery;

	private EntityQuery m_TimeDataQuery;

	private EntityQuery m_PopulationQuery;

	private EntityQuery m_CarPrefabQuery;

	private ComponentTypeSet m_PathfindTypes;

	private NativeQueue<LeisureEvent> m_LeisureQueue;

	private PersonalCarSelectData m_PersonalCarSelectData;

	private EntityArchetype m_LeisureAreaVisitorArchetype;

	[EnumArray(typeof(LeisureType))]
	[DebugWatchValue]
	private NativeArray<int> m_RequestedLeisureTypes;

	[EnumArray(typeof(LeisureType))]
	[DebugWatchValue]
	private NativeArray<int> m_ResultLeisureTypes;

	[EnumArray(typeof(LeisureSearchOutcome))]
	[DebugWatchValue]
	private NativeArray<int> m_SearchOutcomes;

	[EnumArray(typeof(PathTargetAvailability))]
	[DebugWatchValue]
	private NativeArray<int> m_SearchTargetAvailability;

	[EnumArray(typeof(PathTargetAvailability))]
	[DebugWatchValue]
	private NativeArray<int> m_OutsideSearchTargetAvailability;

	[DebugWatchDeps]
	private JobHandle m_WriteDeps;





	public override int GetUpdateInterval(SystemUpdatePhase phase)
	{
		return 262144 / kUpdatePerDay;
	}

	public static float GetRoundsPerCitizenUpdate(in LeisureConfigData leisureConfig)
	{
		return kCitizenUpdateSeconds / math.max(1f, leisureConfig.m_VisitDuration);
	}

	public static float GetLeaveChancePerCitizenUpdate(float leaveChancePerRound, in LeisureConfigData leisureConfig)
	{
		return 1f - math.pow(1f - leaveChancePerRound, GetRoundsPerCitizenUpdate(in leisureConfig));
	}

	public static float GetCitizenUpdatesPerDay()
	{
		return (float)kUpdatePerDay / 16f;
	}

	[Preserve]
	protected override void OnCreate()
	{
		base.OnCreate();
		m_SimulationSystem = base.World.GetOrCreateSystemManaged<SimulationSystem>();
		m_EndFrameBarrier = base.World.GetOrCreateSystemManaged<EndFrameBarrier>();
		m_PathFindSetupSystem = base.World.GetOrCreateSystemManaged<PathfindSetupSystem>();
		m_TimeSystem = base.World.GetOrCreateSystemManaged<TimeSystem>();
		m_ResourceSystem = base.World.GetOrCreateSystemManaged<ResourceSystem>();
		m_ClimateSystem = base.World.GetOrCreateSystemManaged<ClimateSystem>();
		m_AddMeetingSystem = base.World.GetOrCreateSystemManaged<AddMeetingSystem>();
		m_CityProductionStatisticSystem = base.World.GetOrCreateSystemManaged<CityProductionStatisticSystem>();
		m_CityConfigurationSystem = base.World.GetOrCreateSystemManaged<CityConfigurationSystem>();
		m_AreaVisitorEventSystem = base.World.GetOrCreateSystemManaged<AreaVisitorEventSystem>();
		m_LeisureContributionSystem = base.World.GetOrCreateSystemManaged<LeisureContributionSystem>();
		m_PersonalCarSelectData = new PersonalCarSelectData(this);
		m_EconomyParameterQuery = GetEntityQuery(ComponentType.ReadOnly<EconomyParameterData>());
		m_LeisureParameterQuery = GetEntityQuery(ComponentType.ReadOnly<LeisureParametersData>());
		m_LeisureQuery = GetEntityQuery(ComponentType.ReadWrite<Citizen>(), ComponentType.ReadWrite<Leisure>(), ComponentType.ReadWrite<TripNeeded>(), ComponentType.ReadWrite<CurrentBuilding>(), ComponentType.Exclude<HealthProblem>(), ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>());
		m_ResidentPrefabQuery = GetEntityQuery(ComponentType.ReadOnly<ObjectData>(), ComponentType.ReadOnly<HumanData>(), ComponentType.ReadOnly<ResidentData>(), ComponentType.ReadOnly<PrefabData>());
		m_TimeDataQuery = GetEntityQuery(ComponentType.ReadOnly<TimeData>());
		m_PopulationQuery = GetEntityQuery(ComponentType.ReadOnly<Population>());
		m_CarPrefabQuery = GetEntityQuery(PersonalCarSelectData.GetEntityQueryDesc());
		m_PathfindTypes = new ComponentTypeSet(ComponentType.ReadWrite<PathInformation>(), ComponentType.ReadWrite<PathElement>());
		m_LeisureQueue = new NativeQueue<LeisureEvent>(Allocator.Persistent);
		m_RequestedLeisureTypes = new NativeArray<int>(15, Allocator.Persistent);
		m_ResultLeisureTypes = new NativeArray<int>(15, Allocator.Persistent);
		m_SearchOutcomes = new NativeArray<int>(6, Allocator.Persistent);
		m_SearchTargetAvailability = new NativeArray<int>(Enum.GetValues(typeof(PathTargetAvailability)).Length, Allocator.Persistent);
		m_OutsideSearchTargetAvailability = new NativeArray<int>(Enum.GetValues(typeof(PathTargetAvailability)).Length, Allocator.Persistent);
		m_TripPriorityParametersQuery = GetEntityQuery(ComponentType.ReadOnly<TripPriorityParametersData>());
		m_LeisureAreaVisitorArchetype = base.EntityManager.CreateArchetype(ComponentType.ReadWrite<Visitor>(), ComponentType.ReadWrite<LeisureState>(), ComponentType.ReadWrite<VisitedLeisures>());
		RequireForUpdate(m_LeisureQuery);
		RequireForUpdate(m_EconomyParameterQuery);
		RequireForUpdate(m_LeisureParameterQuery);
		RequireForUpdate(m_TripPriorityParametersQuery);
		RequireForUpdate<LeisurePathfindParametersData>();
	}

	public void PreDeserialize(Context context)
	{
		m_WriteDeps.Complete();
		DebugWatchCounters.Clear(m_RequestedLeisureTypes);
		DebugWatchCounters.Clear(m_ResultLeisureTypes);
		DebugWatchCounters.Clear(m_SearchOutcomes);
		DebugWatchCounters.Clear(m_SearchTargetAvailability);
		DebugWatchCounters.Clear(m_OutsideSearchTargetAvailability);
	}

	[Preserve]
	protected override void OnDestroy()
	{
		m_LeisureQueue.Dispose();
		m_RequestedLeisureTypes.Dispose();
		m_ResultLeisureTypes.Dispose();
		m_SearchOutcomes.Dispose();
		m_SearchTargetAvailability.Dispose();
		m_OutsideSearchTargetAvailability.Dispose();
		base.OnDestroy();
	}

	[Preserve]
	protected override void OnUpdate()
	{
		uint updateFrameWithInterval = SimulationUtils.GetUpdateFrameWithInterval(m_SimulationSystem.frameIndex, (uint)GetUpdateInterval(SystemUpdatePhase.GameSimulation), 16);
		float value = m_ClimateSystem.precipitation.value;
		LeisureConfigData leisureConfig = SystemAPI.GetSingleton<LeisureConfigData>();
		m_PersonalCarSelectData.PreUpdate(this, m_CityConfigurationSystem, m_CarPrefabQuery, Allocator.TempJob, out var jobHandle);
		SystemAPI.TryGetSingleton<LeisureDistrictConfigData>(out var value2);
		JobHandle outJobHandle;
		JobHandle deps;
		JobHandle deps2;
		JobHandle deps3;
		JobHandle jobHandle2 = JobChunkExtensions.ScheduleParallel(new LeisureJob
		{
			m_EntityType = SystemAPI.GetEntityTypeHandle(),
			m_LeisureType = SystemAPI.GetComponentTypeHandle<Leisure>(),
			m_HouseholdMemberType = SystemAPI.GetComponentTypeHandle<HouseholdMember>(isReadOnly: true),
			m_UpdateFrameType = SystemAPI.GetSharedComponentTypeHandle<UpdateFrame>(),
			m_TripType = SystemAPI.GetBufferTypeHandle<TripNeeded>(),
			m_CreatureDataType = SystemAPI.GetComponentTypeHandle<CreatureData>(isReadOnly: true),
			m_ResidentDataType = SystemAPI.GetComponentTypeHandle<ResidentData>(isReadOnly: true),
			m_AreaVisitorType = SystemAPI.GetComponentTypeHandle<AreaVisitor>(),
			m_EngagedInActivityType = SystemAPI.GetComponentTypeHandle<EngagedInActivity>(isReadOnly: true),
			m_PathInfos = SystemAPI.GetComponentLookup<PathInformation>(isReadOnly: true),
			m_CurrentBuildings = SystemAPI.GetComponentLookup<CurrentBuilding>(isReadOnly: true),
			m_BuildingData = SystemAPI.GetComponentLookup<Building>(isReadOnly: true),
			m_PropertyRenters = SystemAPI.GetComponentLookup<PropertyRenter>(isReadOnly: true),
			m_CarKeepers = SystemAPI.GetComponentLookup<CarKeeper>(isReadOnly: true),
			m_BicycleOwners = SystemAPI.GetComponentLookup<BicycleOwner>(isReadOnly: true),
			m_ParkedCarData = SystemAPI.GetComponentLookup<ParkedCar>(isReadOnly: true),
			m_PersonalCarData = SystemAPI.GetComponentLookup<Game.Vehicles.PersonalCar>(isReadOnly: true),
			m_Targets = SystemAPI.GetComponentLookup<Target>(isReadOnly: true),
			m_PrefabRefs = SystemAPI.GetComponentLookup<PrefabRef>(isReadOnly: true),
			m_LeisureProviderDatas = SystemAPI.GetComponentLookup<LeisureProviderData>(isReadOnly: true),
			m_LeisurePoints = LeisurePointsContext.Create(this, in leisureConfig),
			m_Efficiencies = SystemAPI.GetBufferLookup<Efficiency>(isReadOnly: true),
			m_Owners = SystemAPI.GetComponentLookup<Owner>(isReadOnly: true),
			m_Students = SystemAPI.GetComponentLookup<Game.Citizens.Student>(isReadOnly: true),
			m_Workers = SystemAPI.GetComponentLookup<Worker>(isReadOnly: true),
			m_Households = SystemAPI.GetComponentLookup<Household>(isReadOnly: true),
			m_Resources = SystemAPI.GetBufferLookup<Game.Economy.Resources>(isReadOnly: true),
			m_CitizenDatas = SystemAPI.GetComponentLookup<Citizen>(),
			m_Renters = SystemAPI.GetComponentLookup<PropertyRenter>(isReadOnly: true),
			m_PrefabCarData = SystemAPI.GetComponentLookup<CarData>(isReadOnly: true),
			m_ObjectGeometryData = SystemAPI.GetComponentLookup<ObjectGeometryData>(isReadOnly: true),
			m_PrefabHumanData = SystemAPI.GetComponentLookup<HumanData>(isReadOnly: true),
			m_Purposes = SystemAPI.GetComponentLookup<TravelPurpose>(isReadOnly: true),
			m_OutsideConnectionDatas = SystemAPI.GetComponentLookup<OutsideConnectionData>(isReadOnly: true),
			m_TouristHouseholds = SystemAPI.GetComponentLookup<TouristHousehold>(isReadOnly: true),
			m_IndustrialProcesses = SystemAPI.GetComponentLookup<IndustrialProcessData>(isReadOnly: true),
			m_ServiceAvailables = SystemAPI.GetComponentLookup<ServiceAvailable>(isReadOnly: true),
			m_PopulationData = SystemAPI.GetComponentLookup<Population>(isReadOnly: true),
			m_HouseholdCitizens = SystemAPI.GetBufferLookup<HouseholdCitizen>(isReadOnly: true),
			m_CurrentDistrictData = SystemAPI.GetComponentLookup<CurrentDistrict>(isReadOnly: true),
			m_DistrictModifiers = SystemAPI.GetBufferLookup<DistrictModifier>(isReadOnly: true),
			m_EconomyParameters = m_EconomyParameterQuery.GetSingleton<EconomyParameterData>(),
			m_ServiceUseContext = new LeisureServiceUseContext
			{
				m_WorkProviders = SystemAPI.GetComponentLookup<WorkProvider>(isReadOnly: true),
				m_WorkplaceDatas = SystemAPI.GetComponentLookup<WorkplaceData>(isReadOnly: true),
				m_ProcessDatas = SystemAPI.GetComponentLookup<IndustrialProcessData>(isReadOnly: true),
				m_SpawnableBuildingDatas = SystemAPI.GetComponentLookup<SpawnableBuildingData>(isReadOnly: true),
				m_ResourceDatas = SystemAPI.GetComponentLookup<ResourceData>(isReadOnly: true),
				m_ResourcePrefabs = m_ResourceSystem.GetPrefabs(),
				m_EconomyParameters = m_EconomyParameterQuery.GetSingleton<EconomyParameterData>()
			},
			m_TripPriorityParameters = m_TripPriorityParametersQuery.GetSingleton<TripPriorityParametersData>(),
			m_DynamicLeisureMaxCost = Mod.Instance.Settings.LeisureMaxCost,
			m_LeisureConfig = leisureConfig,
			m_LeisureDistrictConfig = value2,
			m_CapacityHardCapMultiplier = SystemAPI.GetSingleton<LeisurePathfindParametersData>().m_CapacityHardCapMultiplier,
			m_LeisureStates = SystemAPI.GetComponentLookup<LeisureState>(isReadOnly: true),
			m_Deleteds = SystemAPI.GetComponentLookup<Deleted>(isReadOnly: true),
			m_LocationVisitors = SystemAPI.GetBufferLookup<LocationVisitor>(isReadOnly: true),
			m_VisitLocationDatas = SystemAPI.GetComponentLookup<VisitLocationData>(isReadOnly: true),
			m_VisitLocationPerCellDatas = SystemAPI.GetComponentLookup<VisitLocationPerCellData>(isReadOnly: true),
			m_BuildingPrefabDatas = SystemAPI.GetComponentLookup<BuildingData>(isReadOnly: true),
			m_BuildingPropertyDatas = SystemAPI.GetComponentLookup<BuildingPropertyData>(isReadOnly: true),
			m_InstalledUpgrades = SystemAPI.GetBufferLookup<InstalledUpgrade>(isReadOnly: true),
			m_RideVisitors = SystemAPI.GetBufferLookup<RideVisitors>(isReadOnly: true),
			m_AmusementRideDatas = SystemAPI.GetComponentLookup<AmusementRideData>(isReadOnly: true),
			m_RideBuildings = SystemAPI.GetComponentLookup<Game.Buildings.AmusementRideBuilding>(isReadOnly: true),
			m_VisitedLeisures = SystemAPI.GetBufferLookup<VisitedLeisures>(),
			m_LeisureSearchInfos = SystemAPI.GetComponentLookup<LeisureSearchInfo>(),
			m_LeisureSearchResults = SystemAPI.GetComponentLookup<LeisureSearchResult>(),
			m_LeisureCandidates = SystemAPI.GetBufferLookup<LeisureCandidate>(),
			m_LeisureStayRolls = SystemAPI.GetBufferLookup<LeisureStayRoll>(),
			m_CurrentOverlayDistricts = SystemAPI.GetComponentLookup<CurrentOverlayDistrict>(isReadOnly: true),
			m_LeisureDistricts = SystemAPI.GetComponentLookup<LeisureDistrict>(isReadOnly: true),
			m_DistrictProviders = SystemAPI.GetBufferLookup<LeisureDistrictProvider>(isReadOnly: true),
			m_Policies = SystemAPI.GetBufferLookup<Policy>(isReadOnly: true),
			m_ParkTierDatas = SystemAPI.GetComponentLookup<ParkTierData>(isReadOnly: true),
			m_LeisureAreaVisitorArchetype = m_LeisureAreaVisitorArchetype,
			m_SimulationFrame = m_SimulationSystem.frameIndex,
			m_TimeOfDay = m_TimeSystem.normalizedTime,
			m_UpdateFrameIndex = updateFrameWithInterval,
			m_Weather = value,
			m_Temperature = m_ClimateSystem.temperature,
			m_RandomSeed = RandomSeed.Next(),
			m_PathfindTypes = m_PathfindTypes,
			m_HumanChunks = m_ResidentPrefabQuery.ToArchetypeChunkListAsync(base.World.UpdateAllocator.ToAllocator, out outJobHandle),
			m_PersonalCarSelectData = m_PersonalCarSelectData,
			m_PathfindQueue = m_PathFindSetupSystem.GetQueue(this, 64, 16).AsParallelWriter(),
			m_CommandBuffer = m_EndFrameBarrier.CreateCommandBuffer().AsParallelWriter(),
			m_MeetingQueue = m_AddMeetingSystem.GetMeetingQueue(out deps).AsParallelWriter(),
			m_LeisureQueue = m_LeisureQueue.AsParallelWriter(),
			m_AreaVisitorEventQueue = m_AreaVisitorEventSystem.GetEventWriter(out deps2),
			m_LeisureInflowQueue = m_LeisureContributionSystem.GetInflowWriter(out deps3),
			m_RequestedLeisureTypes = m_RequestedLeisureTypes,
			m_ResultLeisureTypes = m_ResultLeisureTypes,
			m_SearchOutcomes = m_SearchOutcomes,
			m_SearchTargetAvailability = m_SearchTargetAvailability,
			m_OutsideSearchTargetAvailability = m_OutsideSearchTargetAvailability,
			m_TimeData = m_TimeDataQuery.GetSingleton<TimeData>(),
			m_PopulationEntity = m_PopulationQuery.GetSingletonEntity()
		}, m_LeisureQuery, JobUtils.CombineDependencies(base.Dependency, outJobHandle, deps, jobHandle, deps2, deps3));
		m_EndFrameBarrier.AddJobHandleForProducer(jobHandle2);
		m_ResourceSystem.AddPrefabsReader(jobHandle2);
		m_PathFindSetupSystem.AddQueueWriter(jobHandle2);
		m_PersonalCarSelectData.PostUpdate(jobHandle2);
		m_AreaVisitorEventSystem.AddJobHandleForProducer(jobHandle2);
		m_LeisureContributionSystem.AddInflowWriter(jobHandle2);
		m_WriteDeps = JobHandle.CombineDependencies(jobHandle2, m_WriteDeps);
		JobHandle deps4;
		JobHandle jobHandle3 = IJobExtensions.Schedule(new SpendLeisureJob
		{
			m_ServiceAvailables = SystemAPI.GetComponentLookup<ServiceAvailable>(),
			m_Resources = SystemAPI.GetBufferLookup<Game.Economy.Resources>(),
			m_HouseholdMembers = SystemAPI.GetComponentLookup<HouseholdMember>(isReadOnly: true),
			m_IndustrialProcesses = SystemAPI.GetComponentLookup<IndustrialProcessData>(isReadOnly: true),
			m_Prefabs = SystemAPI.GetComponentLookup<PrefabRef>(isReadOnly: true),
			m_ResourceDatas = SystemAPI.GetComponentLookup<ResourceData>(isReadOnly: true),
			m_ServiceCompanyDatas = SystemAPI.GetComponentLookup<ServiceCompanyData>(isReadOnly: true),
			m_ResourcePrefabs = m_ResourceSystem.GetPrefabs(),
			m_CitizensConsumptionAccumulator = m_CityProductionStatisticSystem.GetCityResourceUsageAccumulator(CityProductionStatisticSystem.CityResourceUsage.Consumer.Citizens, out deps4),
			m_LeisureQueue = m_LeisureQueue
		}, JobHandle.CombineDependencies(jobHandle2, deps4));
		m_ResourceSystem.AddPrefabsReader(jobHandle3);
		m_CityProductionStatisticSystem.AddCityUsageAccumulatorWriter(CityProductionStatisticSystem.CityResourceUsage.Consumer.Citizens, jobHandle3);
		base.Dependency = jobHandle3;
	}

	public static void AddToTempList(NativeList<LeisureProviderData> tempProviderList, LeisureProviderData providerToAdd)
	{
		for (int i = 0; i < tempProviderList.Length; i++)
		{
			LeisureProviderData value = tempProviderList[i];
			if (value.m_LeisureType == providerToAdd.m_LeisureType && value.m_Resources == providerToAdd.m_Resources)
			{
				value.m_Efficiency += providerToAdd.m_Efficiency;
				tempProviderList[i] = value;
				return;
			}
		}
		tempProviderList.Add(in providerToAdd);
	}

}
}
