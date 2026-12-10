// Copyright (c) 2024 Noel2(Noel-leoN)
// Licensed under the MIT License.

using Colossal.Mathematics;
using Game;
using Game.Common;
using Game.Tools;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace MapExtPDX.MapExt.Tools
{
    /// <summary>
    /// 扩展模式网络工具单点指引光标精度修正系统。
    /// 原版对四控制点重合的单点 <see cref="NetCourse"/> 使用 16 段折线估算长度，
    /// 在大坐标下因 float32 舍入累积出不小于 0.01 m 的假弧长，导致 <c>GuideLinesSystem.DrawNetCourse</c>
    /// 误走曲线分支并绘制竖条或丢弃圆饼。
    /// 本系统仅在扩展模式（<c>CoreValue &gt; 1</c>）注册于 <see cref="SystemUpdatePhase.Rendering"/> 阶段、
    /// 紧贴 <c>GuideLinesSystem</c> 之前，将控制点包围盒 XZ 两轴跨度均小于 <c>max(0.01f, 16 * ULP)</c> 的非永久路线 <c>m_Length</c> 归零。
    /// </summary>
    public partial class NetCourseZeroLengthFixSystem : GameSystemBase
    {
        // === Constants ===

        #region Constants

        /// <summary>
        /// 单点路线包围盒基础跨度阈值（米），与原版 <c>GuideLinesSystem.DrawNetCourse</c> 的单点判定阈值保持一致。
        /// </summary>
        private const float kSinglePointThreshold = 0.01f;

        /// <summary>
        /// 随坐标量级放大的 float32 ULP 安全倍率：覆盖单点被 <c>CourseSplitSystem</c> 切分后的控制点漂移
        /// （已知极值 8 × ULP），留出 2 倍余量；114km 边界（57344 m）处为 0.0625 m，对角约 0.0884 m 仍小于 <c>DrawZones</c> 的 0.1 m 守卫。
        /// </summary>
        private const float kUlpMargin = 16f;

        #endregion

        // === Fields ===

        #region Fields

        private ToolSystem m_ToolSystem;
        private NetToolSystem m_NetToolSystem;
        private ObjectToolSystem m_ObjectToolSystem;
        private EntityQuery m_CourseQuery;
        private ComponentTypeHandle<CreationDefinition> m_CreationDefinitionType;
        private ComponentTypeHandle<NetCourse> m_NetCourseType;

        #endregion

        // === Lifecycle ===

        #region Lifecycle

        /// <inheritdoc/>
        protected override void OnCreate()
        {
            base.OnCreate();

            m_ToolSystem = World.GetOrCreateSystemManaged<ToolSystem>();
            m_NetToolSystem = World.GetOrCreateSystemManaged<NetToolSystem>();
            m_ObjectToolSystem = World.GetOrCreateSystemManaged<ObjectToolSystem>();

            m_CourseQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadWrite<NetCourse>(),
                    ComponentType.ReadOnly<CreationDefinition>(),
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(),
                },
            });

            m_CreationDefinitionType = GetComponentTypeHandle<CreationDefinition>(true);
            m_NetCourseType = GetComponentTypeHandle<NetCourse>(false);

            RequireForUpdate(m_CourseQuery);
        }

        /// <inheritdoc/>
        protected override void OnUpdate()
        {
            // 模拟侧 CreateSubNet 生成的 Permanent 定义不带 Deleted，会滞留到工具下次清理定义；
            // 不能仅依赖 RequireForUpdate 休眠，必须按 GuideLinesSystem 实际绘制 NetCourse 的当前工具门控。
            ToolBaseSystem activeTool = m_ToolSystem.activeTool;
            if (activeTool != m_NetToolSystem && activeTool != m_ObjectToolSystem)
            {
                return;
            }

            m_CreationDefinitionType.Update(this);
            m_NetCourseType.Update(this);

            var job = new FixZeroLengthCourseJob
            {
                m_CreationDefinitionType = m_CreationDefinitionType,
                m_NetCourseType = m_NetCourseType,
            };

            // 悬停选点通常仅含极少量定义实体，单线程调度并通过 Dependency 衔接至 GuideLinesSystem。
            Dependency = job.Schedule(m_CourseQuery, Dependency);
        }

        #endregion

        // === Jobs ===

        #region Jobs

        /// <summary>
        /// 仅归零退化为单点的非永久 <see cref="NetCourse.m_Length"/>，不改写曲线控制点、首尾位置与标志位。
        /// </summary>
        [BurstCompile]
        private struct FixZeroLengthCourseJob : IJobChunk
        {
            [ReadOnly] public ComponentTypeHandle<CreationDefinition> m_CreationDefinitionType;
            public ComponentTypeHandle<NetCourse> m_NetCourseType;

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
            {
                NativeArray<CreationDefinition> definitions = chunk.GetNativeArray(ref m_CreationDefinitionType);
                NativeArray<NetCourse> courses = chunk.GetNativeArray(ref m_NetCourseType);

                for (int i = 0; i < courses.Length; i++)
                {
                    if ((definitions[i].m_Flags & CreationFlags.Permanent) != 0)
                    {
                        continue;
                    }

                    NetCourse course = courses[i];
                    if (course.m_Length == 0f)
                    {
                        continue;
                    }

                    // 使用纯控制点包围盒 Bounds（非采样求值），避免大坐标下再次引入 float32 折线误差。
                    Bounds3 bounds = MathUtils.Bounds(course.m_Curve);
                    float maxCoord = math.cmax(math.max(math.abs(bounds.min.xz), math.abs(bounds.max.xz)));
                    if (!math.isfinite(maxCoord))
                    {
                        continue;
                    }

                    // 从 IEEE-754 float32 指数位直接推导正向 ULP（2^(exp - 23)），避免浮点相减溢出或被重排。
                    uint expBits = math.asuint(math.max(maxCoord, 1f)) & 0x7F800000u;
                    float ulp = math.asfloat(expBits - (23u << 23));
                    float threshold = math.max(kSinglePointThreshold, kUlpMargin * ulp);

                    // 仅校验 XZ 两轴：同时覆盖切分后的 XZ 控制点 ULP 离散，以及端点无 FreeHeight、内部切点有 FreeHeight
                    // 引发的 Y 轴分叉（及 hanging 竖向下垂）；GuideLinesSystem.DrawNetCourse 曲线分支会覆写四控制点 y。
                    if (math.all(MathUtils.Size(bounds).xz < threshold))
                    {
                        course.m_Length = 0f;
                        courses[i] = course;
                    }
                }
            }
        }

        #endregion
    }
}
