// Copyright (c) 2024 Noel2(Noel-leoN)
// Licensed under the MIT License.
// See LICENSE in the project root for full license information.
// When using this part of the code, please clearly credit MapExt2 and the author.

using Game.Common;
using Game.Prefabs;
using Game.Rendering;
using Game.UI.Editor;
using HarmonyLib;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using HierarchyItem = Game.UI.Editor.EditorHierarchyUISystem.HierarchyItem;
using ItemId = Game.UI.Editor.EditorHierarchyUISystem.ItemId;
using ItemType = Game.UI.Editor.EditorHierarchyUISystem.ItemType;

namespace MapExtPDX.MapExt.Tools
{
    /// <summary>
    /// 编辑器左侧的层级列表按需收集，减轻地图上树木很多时的卡顿。只在编辑器里起作用。
    ///
    /// <para><b>原版的问题</b>：<see cref="EditorHierarchyUISystem"/> 在任何独立物件新增、变动或删除时，
    /// 都重新收集并排序全图物件，“物件”节点收起时也照做，主线程下一帧要等它做完。
    /// 每个物件除自身一行外，每个子网格再占一行，而自带、订阅等只读资产的子网格行根本展不开。
    /// 另外，物件种类经并行写入器记进容量 128 的哈希集，满了不会扩容，正式版也没有检查，会写到缓冲区之外。</para>
    ///
    /// <para><b>做法</b>：
    /// ① 物件行不会显示时（“物件”收起，也没在搜索）不收集；
    /// ② 会显示时每个物件一行，已展开的物件才加子网格行；
    /// ③ 列表很长时，变动后先不重建，停手 <see cref="kQuietSeconds"/> 秒再做，一直在变动则最多等 <see cref="kMaxWaitSeconds"/> 秒；
    /// ④ 物件种类改用会自动扩容的方式记录。</para>
    ///
    /// <para><b>怎么补回</b>：<see cref="OnUpdatePatch"/> 在每帧开头判断是否该重建，需要时置上原版的 <c>m_HierarchyDirty</c>，
    /// 由原版在同一帧末尾重建、下一帧筛选，不另外调用原版的私有方法。</para>
    /// </summary>
    public static class EditorHierarchyRefresh
    {
        // === Constants ===

        #region Constants

        /// <summary>列表超过这么多行才推迟重建；更短时重建很快，照原版每次变动都做。</summary>
        private const int kLargeListRows = 20000;

        /// <summary>最后一次变动过去多久（秒）后重建。</summary>
        private const float kQuietSeconds = 0.4f;

        /// <summary>一直有变动时，最多隔多久（秒）重建一次。</summary>
        private const float kMaxWaitSeconds = 10f;

        #endregion

        // === Fields ===

        #region Fields

        /// <summary>四个补丁是否都已挂上；缺一个就全部按原版走。</summary>
        private static bool s_Active;

        // 上次收集的情况：是否略过了物件行、当时已展开物件的指纹
        private static bool s_ObjectRowsSkipped;
        private static int s_CollectedExpandedHash;

        // 推迟中的变动：首次与最近一次的时间
        private static bool s_Pending;
        private static float s_FirstChangeTime;
        private static float s_LastChangeTime;

        // 本帧状态：必须重建、已推迟、推迟前的 m_FilteringDirty
        private static bool s_RebuildNow;
        private static bool s_DeferredThisFrame;
        private static bool s_FilteringDirtyBefore;

        // 刚从列表里删除了物件：下次变动时立即重建，让那一行马上消失
        private static bool s_DeletedFromList;

        #endregion

        // === Lifecycle ===

        #region Lifecycle

        /// <summary>挂载四个补丁，由 <c>PatchManager</c> 的 <c>EditorHierarchyRefresh</c> 补丁集调用；失败时抛出，不启用。</summary>
        public static void Apply(Harmony harmony)
        {
            harmony.CreateClassProcessor(typeof(OnUpdatePatch)).Patch();
            harmony.CreateClassProcessor(typeof(OnBulldozePatch)).Patch();
            harmony.CreateClassProcessor(typeof(UpdateHierarchyPatch)).Patch();
            harmony.CreateClassProcessor(typeof(CollectObjectsPatch)).Patch();
            s_Active = true;
        }

        #endregion

        // === Harmony Patches ===

        #region Harmony Patches

        /// <summary>每帧开头判断是否该重建；推迟的那一帧撤回原版随后提出的筛选。</summary>
        [HarmonyPatch(typeof(EditorHierarchyUISystem), "OnUpdate")]
        internal static class OnUpdatePatch
        {
            [HarmonyPrefix]
            private static void Prefix(
                NativeParallelHashSet<ItemId> ___m_ExpandedIds,
                string ___m_SearchQuery,
                bool ___m_ScrollDirty,
                ref bool ___m_HierarchyDirty,
                ref bool ___m_FilteringDirty)
            {
                s_DeferredThisFrame = false;
                if (!s_Active) return;

                if (IsListOutdated(___m_ExpandedIds, ___m_SearchQuery, ___m_ScrollDirty))
                {
                    // 原版会在本帧末尾重建并重新提出筛选。这一帧先不筛选：
                    // 用旧列表算一遍没有意义，还会把“滚动到选中项”的请求用掉
                    ___m_HierarchyDirty = true;
                    ___m_FilteringDirty = false;
                }

                // 换图、资产包或自建资产有变化时，原版自己会置上，同样立即重建
                s_RebuildNow = ___m_HierarchyDirty;
            }

            [HarmonyPostfix]
            private static void Postfix(ref bool ___m_FilteringDirty)
            {
                // 列表没有重建，内容不变；不还原的话每帧都会整表复制、重新筛选一遍
                if (s_DeferredThisFrame) ___m_FilteringDirty = s_FilteringDirtyBefore;
            }
        }

        /// <summary>从列表里删除物件前，先确认它还在。</summary>
        [HarmonyPatch(typeof(EditorHierarchyUISystem), "OnBulldoze")]
        internal static class OnBulldozePatch
        {
            [HarmonyPrefix]
            private static bool Prefix(EditorHierarchyUISystem __instance, ItemId item)
            {
                if (!s_Active) return true;
                if (item.type != ItemType.Object && item.type != ItemType.WaterSource) return true;

                // 列表比地图晚更新，可能还留着已删除的物件；原版会给不存在的实体加组件，正式版没有检查，可能闪退
                if (!__instance.EntityManager.Exists(item.entity)) return false;

                s_DeletedFromList = true;
                return true;
            }
        }

        /// <summary>列表很长时推迟重建。有新放的水源时除外：原版会顺便展开“水”节点，过了这一帧就认不出它是新放的了。</summary>
        [HarmonyPatch(typeof(EditorHierarchyUISystem), "UpdateHierarchy")]
        internal static class UpdateHierarchyPatch
        {
            [HarmonyPrefix]
            private static bool Prefix(
                NativeList<HierarchyItem> hierarchy,
                NativeParallelHashSet<ItemId> ___m_ExpandedIds,
                string ___m_SearchQuery,
                bool ___m_FilteringDirty,
                EntityQuery ___m_WaterSourceQuery)
            {
                if (!s_Active) return true;

                if (s_RebuildNow
                    || s_DeletedFromList
                    || hierarchy.Length < kLargeListRows
                    || !ShowsObjectRows(___m_ExpandedIds, ___m_SearchQuery)
                    || HasNewWaterSource(___m_WaterSourceQuery))
                {
                    s_Pending = false;
                    s_DeletedFromList = false;
                    return true;
                }

                float now = Time.realtimeSinceStartup;
                if (!s_Pending) s_FirstChangeTime = now;
                s_LastChangeTime = now;
                s_Pending = true;

                s_DeferredThisFrame = true;
                s_FilteringDirtyBefore = ___m_FilteringDirty;
                return false;
            }
        }

        /// <summary>代替原版收集“物件”节点及其下的行。</summary>
        [HarmonyPatch(typeof(EditorHierarchyUISystem), "CollectObjects")]
        internal static class CollectObjectsPatch
        {
            [HarmonyPrefix]
            private static bool Prefix(
                EditorHierarchyUISystem __instance,
                NativeList<HierarchyItem> hierarchy,
                NativeParallelHashSet<PrefabData> prefabsCache,
                EntityQuery ___m_ObjectQuery,
                NativeParallelHashSet<ItemId> ___m_ExpandedIds,
                string ___m_SearchQuery)
            {
                if (!s_Active) return true;

                bool showsRows = ShowsObjectRows(___m_ExpandedIds, ___m_SearchQuery);
                s_ObjectRowsSkipped = !showsRows;
                s_CollectedExpandedHash = HashExpandedObjects(___m_ExpandedIds);

                // 与原版一致：一个物件都没有时，不显示“物件”节点
                if (___m_ObjectQuery.IsEmptyIgnoreFilter) return false;

                hierarchy.Add(new HierarchyItem
                {
                    id = ItemId.Objects,
                    parentId = ItemId.Map,
                    level = 1,
                    expandable = true,
                    expanded = ___m_ExpandedIds.Contains(ItemId.Objects),
                });

                if (!showsRows) return false;

                ref SystemState state = ref __instance.CheckedStateRef;
                var job = new CollectObjectRowsJob
                {
                    m_EntityType = state.GetEntityTypeHandle(),
                    m_PrefabRefType = state.GetComponentTypeHandle<PrefabRef>(true),
                    m_PrefabDatas = state.GetComponentLookup<PrefabData>(true),
                    m_SubMeshes = state.GetBufferLookup<SubMesh>(true),
                    m_MeshGroups = state.GetBufferLookup<MeshGroup>(true),
                    m_SubMeshGroups = state.GetBufferLookup<SubMeshGroup>(true),
                    m_ExpandedIds = ___m_ExpandedIds,
                    m_Hierarchy = hierarchy,
                    m_PrefabsCache = prefabsCache,
                };
                state.Dependency = job.Schedule(___m_ObjectQuery, state.Dependency);
                return false;
            }
        }

        #endregion

        // === Jobs ===

        #region Jobs

        /// <summary>
        /// 每个物件一行，已展开的物件再加子网格行。行内容与原版 <c>ObjectHierarchyJob</c> 相同，只差两点：
        /// 没展开的物件不收子网格行；物件种类直接写进哈希集，满了会自动扩容。
        /// </summary>
        [BurstCompile]
        private struct CollectObjectRowsJob : IJobChunk
        {
            [ReadOnly] public EntityTypeHandle m_EntityType;
            [ReadOnly] public ComponentTypeHandle<PrefabRef> m_PrefabRefType;
            [ReadOnly] public ComponentLookup<PrefabData> m_PrefabDatas;
            [ReadOnly] public BufferLookup<SubMesh> m_SubMeshes;
            [ReadOnly] public BufferLookup<MeshGroup> m_MeshGroups;
            [ReadOnly] public BufferLookup<SubMeshGroup> m_SubMeshGroups;
            [ReadOnly] public NativeParallelHashSet<ItemId> m_ExpandedIds;
            public NativeList<HierarchyItem> m_Hierarchy;
            public NativeParallelHashSet<PrefabData> m_PrefabsCache;

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
            {
                NativeArray<Entity> entities = chunk.GetNativeArray(m_EntityType);
                NativeArray<PrefabRef> prefabRefs = chunk.GetNativeArray(ref m_PrefabRefType);

                for (int i = 0; i < entities.Length; i++)
                {
                    Entity entity = entities[i];
                    Entity prefab = prefabRefs[i].m_Prefab;
                    PrefabData prefabData = m_PrefabDatas[prefab];
                    var id = new ItemId(ItemType.Object, entity, prefabData);
                    bool expandable = m_SubMeshes.TryGetBuffer(prefab, out DynamicBuffer<SubMesh> subMeshes) && subMeshes.Length > 0;
                    bool expanded = expandable && m_ExpandedIds.Contains(id);

                    m_Hierarchy.Add(new HierarchyItem
                    {
                        id = id,
                        parentId = ItemId.Objects,
                        level = 2,
                        expandable = expandable,
                        expanded = expanded,
                        selectable = true,
                        removable = true,
                    });
                    m_PrefabsCache.Add(prefabData);

                    if (!expanded) continue;

                    // 网格分组的物件只列当前用到的分组，其余列出全部子网格
                    if (m_SubMeshGroups.TryGetBuffer(prefab, out DynamicBuffer<SubMeshGroup> subMeshGroups))
                    {
                        if (!m_MeshGroups.TryGetBuffer(entity, out DynamicBuffer<MeshGroup> meshGroups)) continue;
                        for (int j = 0; j < meshGroups.Length; j++)
                        {
                            int2 range = subMeshGroups[meshGroups[j].m_SubMeshGroup].m_SubMeshRange;
                            AddSubMeshRows(id, range.x, range.y);
                        }
                    }
                    else
                    {
                        AddSubMeshRows(id, 0, subMeshes.Length);
                    }
                }
            }

            private void AddSubMeshRows(ItemId parent, int start, int end)
            {
                for (int i = start; i < end; i++)
                {
                    m_Hierarchy.Add(new HierarchyItem
                    {
                        id = new ItemId(ItemType.SubMesh, parent.entity, parent.prefab, i),
                        parentId = parent,
                        level = 3,
                        selectable = true,
                    });
                }
            }
        }

        #endregion

        // === Helpers ===

        #region Helpers

        /// <summary>物件行现在会不会显示：正在搜索，或“地图”“物件”两级都已展开。</summary>
        private static bool ShowsObjectRows(NativeParallelHashSet<ItemId> expandedIds, string searchQuery)
        {
            return !string.IsNullOrWhiteSpace(searchQuery)
                   || (expandedIds.Contains(ItemId.Map) && expandedIds.Contains(ItemId.Objects));
        }

        /// <summary>现有列表是否缺了要显示的行，或者推迟的变动该刷新了。</summary>
        private static bool IsListOutdated(NativeParallelHashSet<ItemId> expandedIds, string searchQuery, bool scrollToSelection)
        {
            // 刚要显示物件行，或刚展开某个物件、要补上它的子网格行
            if (ShowsObjectRows(expandedIds, searchQuery)
                && (s_ObjectRowsSkipped || s_CollectedExpandedHash != HashExpandedObjects(expandedIds)))
                return true;

            if (!s_Pending) return false;

            // 刚点选了物件，列表要滚动到它那一行，不再等
            if (scrollToSelection) return true;

            float now = Time.realtimeSinceStartup;
            return now - s_LastChangeTime >= kQuietSeconds || now - s_FirstChangeTime >= kMaxWaitSeconds;
        }

        /// <summary>已展开物件的指纹，与顺序无关；展开或收起任何一个物件都会变。</summary>
        private static int HashExpandedObjects(NativeParallelHashSet<ItemId> expandedIds)
        {
            int hash = 0;
            foreach (ItemId id in expandedIds)
            {
                if (id.type == ItemType.Object) hash += id.GetHashCode();
            }

            return hash;
        }

        /// <summary>本帧是否有新放的水源。</summary>
        private static bool HasNewWaterSource(EntityQuery waterSourceQuery)
        {
            using NativeArray<ArchetypeChunk> chunks = waterSourceQuery.ToArchetypeChunkArray(Allocator.Temp);
            for (int i = 0; i < chunks.Length; i++)
            {
                if (chunks[i].Has<Created>()) return true;
            }

            return false;
        }

        #endregion
    }
}
