using Unity.Entities;
using Unity.Collections;
using Game;
using Game.Prefabs;
using Game.Citizens;
using Game.Common;
using Game.Tools;
using MapExtPDX.MapExt.Core;

namespace MapExtPDX.EcoShared
{
    public partial class P1_NoDogsPatchSystem : GameSystemBase
    {
        private const string Tag = nameof(P1_NoDogsPatchSystem);

        private EntityQuery m_HouseholdDataQuery;
        private EntityQuery m_HouseholdPetQuery;
        private EntityQuery m_HouseholdWithAnimalsQuery;
        private bool m_HasInitializedPrefabs = false;
        
        protected override void OnCreate()
        {
            base.OnCreate();
            
            // 查询所有携带有 HouseholdData 的预制体 Entity
            m_HouseholdDataQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadWrite<HouseholdData>(), ComponentType.ReadOnly<PrefabData>() }
            });
            
            // 查询所有活着的家庭宠物逻辑对象
            m_HouseholdPetQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<HouseholdPet>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() }
            });

            // 查询所有带宠物列表的家庭
            m_HouseholdWithAnimalsQuery = GetEntityQuery(ComponentType.ReadWrite<HouseholdAnimal>());
        }

        protected override void OnUpdate()
        {
            // 兜底：平时由读档前的 ModSettings.ReapplyEnabledToggles 套用，这里只补本 Mod 在城市载入后才加载的情形
            if (!m_HasInitializedPrefabs && !m_HouseholdDataQuery.IsEmptyIgnoreFilter)
            {
                // 开关没打开时不写：预制体本来就是原版数值，强写会盖掉别处的改动
                if (Mod.Instance?.CurrentSettings?.NoDogsGeneration ?? false)
                    ApplyPrefabChanges(true);
                m_HasInitializedPrefabs = true;
                
                // 禁用本系统的循环更新，采用纯事件（UI操作）驱动模式，避免性能浪费
                Enabled = false;
            }
        }

        /// <summary>
        /// 提供给外部或UI展示当前存档仍在活动的逻辑宠物总数
        /// </summary>
        public int CountPets()
        {
            if (!m_HouseholdPetQuery.IsEmptyIgnoreFilter)
            {
                return m_HouseholdPetQuery.CalculateEntityCount();
            }
            return 0;
        }

        /// <summary>
        /// 被外部 ModSettings UI 勾选更改时调用
        /// </summary>
        public void ApplySettings(bool preventGeneration, bool purgeExisting)
        {
            ApplyPrefabChanges(preventGeneration);

            if (purgeExisting)
            {
                PurgeAllPets();
            }
        }

        private void ApplyPrefabChanges(bool preventGeneration)
        {
            int targetFirst = preventGeneration ? 0 : 20;
            int targetNext = preventGeneration ? 0 : 10;

            if (m_HouseholdDataQuery.IsEmptyIgnoreFilter)
            {
                // 游戏先加载 Mod、后加载预制体，启动时走到这里属正常
                ModLog.Info(Tag, "HouseholdData 预制体尚未加载，读档时再套用");
                return;
            }

            int count = 0;
            using (var entities = m_HouseholdDataQuery.ToEntityArray(Allocator.Temp))
            {
                foreach (var entity in entities)
                {
                    if (EntityManager.HasComponent<HouseholdData>(entity))
                    {
                        var data = EntityManager.GetComponentData<HouseholdData>(entity);
                        if (data.m_FirstPetProbability != targetFirst || data.m_NextPetProbability != targetNext)
                        {
                            data.m_FirstPetProbability = targetFirst;
                            data.m_NextPetProbability = targetNext;
                            EntityManager.SetComponentData(entity, data);
                            count++;
                        }
                    }
                }
            }

            // 每次读档都会重新套用，数值已经一致时不写日志
            if (count > 0)
                ModLog.Ok(Tag, $"已更新 {count} 个 HouseholdData 预制体：FirstPet={targetFirst}%，NextPet={targetNext}%");
        }

        private void PurgeAllPets()
        {
            if (m_HouseholdPetQuery.IsEmptyIgnoreFilter)
            {
                ModLog.Info(Tag, "没有需要清除的逻辑宠物");
                return;
            }

            int count = m_HouseholdPetQuery.CalculateEntityCount();
            
            // 安全地为所有逻辑宠物添加 Deleted 组件，依赖底层机制完成物理与逻辑上的清理
            EntityManager.AddComponent<Deleted>(m_HouseholdPetQuery);
            
            // 同步清理所有家庭的 HouseholdAnimal 动态缓冲，防止 UI 与其它模块读到死 Entity 报错
            if (!m_HouseholdWithAnimalsQuery.IsEmptyIgnoreFilter)
            {
                using var entities = m_HouseholdWithAnimalsQuery.ToEntityArray(Allocator.Temp);
                foreach (var entity in entities)
                {
                    var buffer = EntityManager.GetBuffer<HouseholdAnimal>(entity);
                    buffer.Clear();
                }
            }

            ModLog.Ok(Tag, $"已将 {count} 只逻辑宠物加入删除队列（Purge）");
        }
    }
}
