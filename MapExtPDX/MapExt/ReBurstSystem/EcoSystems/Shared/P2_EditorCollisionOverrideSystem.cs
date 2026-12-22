// Copyright (c) 2024 Noel2(Noel-leoN)
// Licensed under the MIT License.

using System.Collections.Generic;
using Game;
using Game.Prefabs;
using Game.Tools;
using MapExtPDX.MapExt.Core;
using Unity.Collections;
using Unity.Entities;

namespace MapExtPDX.EcoShared
{
    /// <summary>
    /// P2: Editor Collision Override System
    /// 编辑器里用物件工具放置或移动物件时，按 ModSettings 的三档开关跳过放置校验，让物件能压着既有内容放下。
    ///
    /// <para>注册在 ModificationEnd、紧贴 <see cref="ValidationSystem"/> 之前：给错误预制体置上原版自带的
    /// <see cref="ToolErrorFlags.DisableInEditor"/>，原版收集错误预制体时就会略过这些类型，
    /// 红框、图标与既有实体上的 Error／Warning 从源头不产生，不需要事后清理。</para>
    ///
    /// <para>只管物件工具：笔刷仍按原版自动避让，画路与画区域照常校验。换工具、关闭选项或离开编辑器后，
    /// 只还原本系统置上的标志。该标志不写入存档，也不影响游戏内（游戏内看的是 DisableInGame）。</para>
    /// </summary>
    public partial class P2_EditorCollisionOverrideSystem : GameSystemBase
    {
        // === Constants ===

        #region Constants

        private const string Tag = nameof(P2_EditorCollisionOverrideSystem);

        #endregion

        // === Fields ===

        #region Fields

        private ToolSystem m_ToolSystem;
        private PrefabSystem m_PrefabSystem;
        private EntityQuery m_ErrorPrefabQuery;

        /// <summary>由本系统置上标志的错误预制体。还原时只动这些，原版或别处已停用的类型不碰。</summary>
        private readonly List<Entity> m_DisabledErrorPrefabs = new();

        /// <summary>上次写日志时的档位。换工具会反复停用与还原，同一档位只记一次。</summary>
        private EditorCollisionSkipMode m_LoggedMode = EditorCollisionSkipMode.Off;

        #endregion

        // === Lifecycle ===

        #region Lifecycle

        /// <inheritdoc/>
        protected override void OnCreate()
        {
            base.OnCreate();
            m_ToolSystem = World.GetOrCreateSystemManaged<ToolSystem>();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();

            // 与原版 ValidationSystem 收集错误预制体的查询一致
            m_ErrorPrefabQuery = GetEntityQuery(
                ComponentType.ReadOnly<NotificationIconData>(),
                ComponentType.ReadOnly<ToolErrorData>());

            ModLog.Ok(Tag, "System Created.");
        }

        /// <inheritdoc/>
        protected override void OnUpdate()
        {
            EditorCollisionSkipMode mode = GetActiveSkipMode();
            if (mode != EditorCollisionSkipMode.Off)
                DisableErrors(mode);
            else if (m_DisabledErrorPrefabs.Count > 0)
                RestoreErrors();
        }

        #endregion

        // === Helpers ===

        #region Helpers

        /// <summary>当前这一帧要按哪一档跳过校验；不在编辑器、不是物件工具或正在用笔刷时返回 Off。</summary>
        private EditorCollisionSkipMode GetActiveSkipMode()
        {
            if (!m_ToolSystem.actionMode.IsEditor())
                return EditorCollisionSkipMode.Off;

            EditorCollisionSkipMode mode = Mod.Instance?.Settings?.EditorCollisionSkip ?? EditorCollisionSkipMode.Off;
            if (mode == EditorCollisionSkipMode.Off)
                return EditorCollisionSkipMode.Off;

            // 笔刷靠碰撞错误取消压到别物的那几棵，停用后会全部叠着种下去
            if (m_ToolSystem.activeTool is not ObjectToolBaseSystem tool || tool.brushing)
                return EditorCollisionSkipMode.Off;

            if (mode == EditorCollisionSkipMode.TreesOnly && !IsPlacingTree(tool))
                return EditorCollisionSkipMode.Off;

            return mode;
        }

        private bool IsPlacingTree(ObjectToolBaseSystem tool)
        {
            // 移动既有物件时 GetPrefab() 返回空，改取工具里选中的预制体
            PrefabBase prefab = tool is ObjectToolSystem objectTool ? objectTool.prefab : tool.GetPrefab();
            return prefab != null
                   && m_PrefabSystem.TryGetEntity(prefab, out Entity entity)
                   && EntityManager.HasComponent<TreeData>(entity);
        }

        /// <summary>每帧确认各错误类型仍处于停用状态：预制体可能重建，标志也可能被别处清掉。</summary>
        private void DisableErrors(EditorCollisionSkipMode mode)
        {
            using var prefabs = m_ErrorPrefabQuery.ToEntityArray(Allocator.Temp);
            foreach (Entity prefab in prefabs)
            {
                var data = EntityManager.GetComponentData<ToolErrorData>(prefab);

                // NotEditable 保护只读的内置资产，与放置位置无关，始终保留
                if (data.m_Error == ErrorType.NotEditable || (data.m_Flags & ToolErrorFlags.DisableInEditor) != 0)
                    continue;

                data.m_Flags |= ToolErrorFlags.DisableInEditor;
                EntityManager.SetComponentData(prefab, data);

                if (!m_DisabledErrorPrefabs.Contains(prefab))
                    m_DisabledErrorPrefabs.Add(prefab);
            }

            if (m_LoggedMode != mode)
            {
                m_LoggedMode = mode;
                ModLog.Info(Tag, $"编辑器放置物件时跳过 {m_DisabledErrorPrefabs.Count} 类校验错误（{mode}），换工具后自动还原");
            }
        }

        private void RestoreErrors()
        {
            foreach (Entity prefab in m_DisabledErrorPrefabs)
            {
                // 预制体重建后旧实体已不存在，新实体的标志本来就是原值
                if (!EntityManager.HasComponent<ToolErrorData>(prefab))
                    continue;

                var data = EntityManager.GetComponentData<ToolErrorData>(prefab);
                data.m_Flags &= ~ToolErrorFlags.DisableInEditor;
                EntityManager.SetComponentData(prefab, data);
            }

            m_DisabledErrorPrefabs.Clear();
        }

        #endregion
    }
}
