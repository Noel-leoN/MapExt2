// Copyright (c) 2024 Noel2(Noel-leoN)
// Licensed under the MIT License.
// See LICENSE in the project root for full license information.
// When using this part of the code, please clearly credit MapExt2 and the author.

using System;
using System.Text;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;

namespace MapExtPDX.MapExt.Tools.CrashRecording
{
    /// <summary>
    /// <see cref="CrashRecorder"/> 的每帧部分，排在修改阶段的最前面：结算记录器的开销，
    /// 并记下当前工具与它这一帧要预览的对象（例如推土机悬停的那一个），闪退后就知道当时在做什么。
    ///
    /// <para>不论开关都在 <c>OnLoad</c> 登记，启停由 <see cref="CrashRecorder"/> 控制；没有在记录时停用，不更新。
    /// 读档回调不受停用影响，没有在记录时写日志是空操作。</para>
    /// </summary>
    public partial class CrashRecorderSystem : GameSystemBase
    {
        // === Constants ===

        #region Constants

        /// <summary>一次会话最多往文本日志写多少行预览，到了上限后只更新循环记录。</summary>
        private const int kMaxPreviewLines = 2000;

        /// <summary>一行预览最多列几个对象。</summary>
        private const int kMaxPreviewItems = 12;

        #endregion

        // === Fields ===

        #region Fields

        private readonly StringBuilder m_Text = new StringBuilder(1024);
        private ToolSystem m_ToolSystem;
        private EntityQuery m_DefinitionQuery;
        private string m_LastTool;
        private string m_LastPreview;
        private int m_PreviewLines;

        #endregion

        // === Lifecycle ===

        #region Lifecycle

        /// <inheritdoc/>
        protected override void OnCreate()
        {
            base.OnCreate();
            m_ToolSystem = World.GetOrCreateSystemManaged<ToolSystem>();
            m_DefinitionQuery = GetEntityQuery(ComponentType.ReadOnly<CreationDefinition>(), ComponentType.ReadOnly<Updated>());
        }

        /// <summary>每次重新启用（开始一份新记录）时从头记起。</summary>
        protected override void OnStartRunning()
        {
            base.OnStartRunning();
            m_LastTool = null;
            m_LastPreview = null;
            m_PreviewLines = 0;
        }

        /// <inheritdoc/>
        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            CrashRecorder.WriteLine("开始载入：" + purpose + "，" + mode);
        }

        /// <inheritdoc/>
        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            CrashRecorder.WriteLine("载入完成：" + purpose + "，" + mode);
        }

        /// <inheritdoc/>
        protected override void OnUpdate()
        {
            try
            {
                CrashRecorder.Tick();
                string tool = m_ToolSystem.activeTool?.toolID ?? "无";
                if (tool != m_LastTool)
                {
                    CrashRecorder.WriteLine("工具切换：" + (m_LastTool ?? "无") + " → " + tool);
                    m_LastTool = tool;
                    m_LastPreview = null;
                    PlaybackTrail.Note(tool);
                }

                if (!m_DefinitionQuery.IsEmptyIgnoreFilter)
                    NotePreview(tool);
            }
            catch (Exception e)
            {
                // 只停下工具与开销记录，回放记录照常
                CrashRecorder.Fail("记录工具", e);
                Enabled = false;
            }
        }

        #endregion

        // === Helpers ===

        #region Helpers

        /// <summary>
        /// 记下工具这一帧要预览的对象，与上一帧相同就不重复写。
        /// 平时移动鼠标只是悬停选中，不写进文本日志，免得很快用完行数；循环记录里总有最近一次。
        /// </summary>
        private void NotePreview(string tool)
        {
            NativeArray<Entity> entities = m_DefinitionQuery.ToEntityArray(Allocator.Temp);
            m_Text.Clear().Append(tool).Append(" 预览 ").Append(entities.Length).Append(" 个：");
            bool hoverOnly = true;
            for (int i = 0; i < entities.Length && i < kMaxPreviewItems; i++)
            {
                CreationDefinition definition = EntityManager.GetComponentData<CreationDefinition>(entities[i]);
                hoverOnly &= definition.m_Flags == CreationFlags.Select;
                m_Text.Append(i == 0 ? "" : "；").Append(definition.m_Flags).Append(' ');
                if (definition.m_Original == Entity.Null)
                {
                    m_Text.Append("新建〔").Append(CrashRecorder.View.PrefabName(definition.m_Prefab)).Append('〕');
                    continue;
                }

                m_Text.Append(definition.m_Original.Index).Append(':').Append(definition.m_Original.Version).Append(' ').Append(KindOf(definition.m_Original));
                CrashRecorder.View.DescribeIdentity(m_Text, definition.m_Original);
            }

            entities.Dispose();
            string text = m_Text.ToString();
            if (text == m_LastPreview)
                return;
            m_LastPreview = text;
            PlaybackTrail.Note(text);
            if (hoverOnly || m_PreviewLines >= kMaxPreviewLines)
                return;
            CrashRecorder.WriteLine(text);
            if (++m_PreviewLines == kMaxPreviewLines)
                CrashRecorder.WriteLine("预览行数已到上限，此后只写进循环记录");
        }

        private string KindOf(Entity entity)
        {
            if (EntityManager.HasComponent<Game.Net.Edge>(entity))
                return "路段";
            if (EntityManager.HasComponent<Game.Net.Node>(entity))
                return "路口";
            if (EntityManager.HasComponent<Game.Buildings.Building>(entity))
                return "建筑";
            if (EntityManager.HasComponent<Game.Buildings.Extension>(entity))
                return "扩建";
            if (EntityManager.HasComponent<Game.Areas.Area>(entity))
                return "区域";
            return EntityManager.HasComponent<Game.Objects.Object>(entity) ? "物件" : "其他";
        }

        #endregion
    }
}
