// Copyright (c) 2024 Noel2(Noel-leoN)
// Licensed under the MIT License.
// See LICENSE in the project root for full license information.
// When using this part of the code, please clearly credit MapExt2 and the author.

using System;
using System.Collections.Generic;
using System.Text;
using Game.Common;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;

namespace MapExtPDX.MapExt.Tools.CrashRecording
{
    /// <summary>用真实的 <see cref="EntityManager"/> 回答扫描器的问题，并把实体写成看得懂的文字。只读，只在主线程使用。</summary>
    internal sealed class EcbWorldView : IEcbWorldView
    {
        // === Constants ===

        #region Constants

        /// <summary>实体编号上限：编号表最多 16384 块、每块 8192 个。超过就是坏编号，不能拿去查。</summary>
        private const int kMaxEntityIndex = 16384 * 8192;

        /// <summary>沿所属关系最多往上写几层。</summary>
        private const int kMaxOwners = 4;

        #endregion

        // === Fields ===

        #region Fields

        // 原型在世界销毁前不会释放，按指针缓存是安全的
        private readonly Dictionary<long, HashSet<int>> m_Archetypes = new Dictionary<long, HashSet<int>>();
        private readonly World m_World;
        private EntityManager m_Manager;
        private PrefabSystem m_PrefabSystem;

        #endregion

        // === Lifecycle ===

        #region Lifecycle

        public EcbWorldView(World world)
        {
            m_World = world;
            m_Manager = world.EntityManager;
        }

        /// <inheritdoc/>
        public bool Exists(int index, int version)
            => index >= 0 && index < kMaxEntityIndex && m_Manager.Exists(new Entity { Index = index, Version = version });

        /// <inheritdoc/>
        public bool Has(int index, int version, int typeIndex)
            => index >= 0 && index < kMaxEntityIndex
                && m_Manager.HasComponent(new Entity { Index = index, Version = version },
                    ComponentType.FromTypeIndex(new TypeIndex { Value = typeIndex }));

        /// <inheritdoc/>
        public unsafe bool ArchetypeHas(long archetype, int typeIndex)
        {
            if (!m_Archetypes.TryGetValue(archetype, out HashSet<int> types))
            {
                types = new HashSet<int>();
                NativeArray<ComponentType> list = (*(EntityArchetype*)&archetype).GetComponentTypes(Allocator.Temp);
                for (int i = 0; i < list.Length; i++)
                    types.Add(list[i].TypeIndex.Value);
                list.Dispose();
                m_Archetypes[archetype] = types;
            }

            return types.Contains(typeIndex);
        }

        /// <summary>写出这个编号现在的占用者，以及它的原型。</summary>
        public void Describe(StringBuilder text, int index, int version)
        {
            if (index < 0)
            {
                text.Append("本缓冲新建的实体（临时编号）");
                return;
            }

            if (index >= kMaxEntityIndex)
            {
                text.Append("编号越界");
                return;
            }

            ArchetypeChunk chunk = m_Manager.GetChunk(new Entity { Index = index, Version = version });
            if (chunk.Invalid())
            {
                text.Append("编号现在空着");
                return;
            }

            Entity occupant = Entity.Null;
            NativeArray<Entity> entities = chunk.GetNativeArray(m_Manager.GetEntityTypeHandle());
            for (int i = 0; i < entities.Length; i++)
            {
                if (entities[i].Index == index)
                    occupant = entities[i];
            }

            text.Append("现在的实体 ").Append(occupant.Index).Append(':').Append(occupant.Version);
            DescribeIdentity(text, occupant);
            DescribeArchetype(text, chunk.Archetype);
        }

        /// <summary>写出本缓冲新建实体所用的原型；没有原型时不写。</summary>
        public unsafe void DescribeArchetype(StringBuilder text, long archetype)
        {
            if (archetype > 0)
                DescribeArchetype(text, *(EntityArchetype*)&archetype);
        }

        /// <summary>写出资产名、预览对应的原物，以及所属关系。</summary>
        public void DescribeIdentity(StringBuilder text, Entity entity)
        {
            if (!m_Manager.Exists(entity))
            {
                text.Append(" 已不存在");
                return;
            }

            AppendPrefab(text, entity);
            if (m_Manager.HasComponent<Temp>(entity))
            {
                Temp temp = m_Manager.GetComponentData<Temp>(entity);
                text.Append(" 预览〔").Append(temp.m_Flags).Append("〕原物 ").Append(temp.m_Original.Index).Append(':').Append(temp.m_Original.Version);
                if (temp.m_Original != Entity.Null && m_Manager.Exists(temp.m_Original))
                    AppendPrefab(text, temp.m_Original);
            }

            Entity owner = entity;
            for (int i = 0; i < kMaxOwners && m_Manager.HasComponent<Owner>(owner); i++)
            {
                owner = m_Manager.GetComponentData<Owner>(owner).m_Owner;
                text.Append(" ← 属于 ").Append(owner.Index).Append(':').Append(owner.Version);
                if (owner == Entity.Null || !m_Manager.Exists(owner))
                    break;
                AppendPrefab(text, owner);
            }
        }

        /// <summary>资产名；资产已缺失时注明。</summary>
        public string PrefabName(Entity prefab)
        {
            if (prefab == Entity.Null || !m_Manager.Exists(prefab) || !m_Manager.HasComponent<PrefabData>(prefab))
                return "无资产 " + prefab.Index + ":" + prefab.Version;
            m_PrefabSystem = m_PrefabSystem ?? m_World.GetExistingSystemManaged<PrefabSystem>();
            bool missing = m_Manager.GetComponentData<PrefabData>(prefab).m_Index < 0;
            string name;
            try
            {
                name = m_PrefabSystem.GetPrefabName(prefab);
            }
            catch (Exception)
            {
                name = "名称取不到";
            }

            return missing ? name + "，缺失资产" : name;
        }

        /// <summary>组件类型名，去掉开头的 <c>Game.</c>。</summary>
        public static string TypeName(int typeIndex)
        {
            Type type = TypeManager.GetType(new TypeIndex { Value = typeIndex });
            string name = type == null ? "类型" + typeIndex : type.FullName;
            return name.StartsWith("Game.", StringComparison.Ordinal) ? name.Substring(5) : name;
        }

        #endregion

        // === Helpers ===

        #region Helpers

        private void DescribeArchetype(StringBuilder text, EntityArchetype archetype)
        {
            text.Append("\n      原型（区块 ").Append(archetype.ChunkCount).Append("，每块容量 ").Append(archetype.ChunkCapacity).Append("）：");
            NativeArray<ComponentType> list = archetype.GetComponentTypes(Allocator.Temp);
            for (int i = 0; i < list.Length; i++)
                text.Append(i == 0 ? "" : ", ").Append(TypeName(list[i].TypeIndex.Value));
            list.Dispose();
        }

        private void AppendPrefab(StringBuilder text, Entity entity)
        {
            if (m_Manager.HasComponent<PrefabRef>(entity))
                text.Append("〔").Append(PrefabName(m_Manager.GetComponentData<PrefabRef>(entity).m_Prefab)).Append("〕");
        }

        #endregion
    }
}
