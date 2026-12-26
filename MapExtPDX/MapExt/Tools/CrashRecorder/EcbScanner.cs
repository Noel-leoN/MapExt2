// Copyright (c) 2024 Noel2(Noel-leoN)
// Licensed under the MIT License.
// See LICENSE in the project root for full license information.
// When using this part of the code, please clearly credit MapExt2 and the author.

using System;
using System.Collections.Generic;

namespace MapExtPDX.MapExt.Tools.CrashRecording
{
    /// <summary>扫描时要向游戏世界问的三件事。单独抽成接口，扫描逻辑可以脱离游戏测试。</summary>
    internal interface IEcbWorldView
    {
        /// <summary>这个编号加版本号的实体现在是否存在。</summary>
        bool Exists(int index, int version);

        /// <summary>实体存在且带有该组件。</summary>
        bool Has(int index, int version, int typeIndex);

        /// <summary>原型（<c>EntityArchetype</c> 的指针值）是否带有该组件。</summary>
        bool ArchetypeHas(long archetype, int typeIndex);
    }

    /// <summary>踩空的原因。</summary>
    internal enum EcbFault : byte
    {
        /// <summary>目标已销毁：编号空着，或已换给别的实体。</summary>
        Dead,

        /// <summary>目标还在，但没有这个组件。</summary>
        Missing,

        /// <summary>同一缓冲里先销毁了目标。</summary>
        DestroyedEarlier,

        /// <summary>同一缓冲里先摘掉了这个组件。</summary>
        RemovedEarlier,

        /// <summary>临时编号属于别的命令缓冲。</summary>
        ForeignDeferred,

        /// <summary>临时编号对应的实体此时还没创建。</summary>
        NotCreatedYet,

        /// <summary>本缓冲新建的实体，原型里没有这个组件。</summary>
        ArchetypeMissing,
    }

    /// <summary>一处踩空。</summary>
    internal struct EcbFinding
    {
        public EcbCommand Command;
        public EcbFault Fault;
        public int TypeIndex;
        public int Index;
        public int Version;

        /// <summary>按回放次序的第几条命令（从 0 起）。</summary>
        public int Order;

        public int SortKey;

        /// <summary>目标是本缓冲新建的实体时，它的原型；否则为 0。</summary>
        public long Archetype;
    }

    /// <summary>
    /// 回放前把一个命令缓冲从头读一遍，按回放的先后次序推演，找出会“踩空”的写入：
    /// 目标实体不存在，或目标上没有要写的组件。只读，不改任何命令。
    ///
    /// <para>两种读法：<see cref="Scan"/> 完整推演，准确但较慢；<see cref="Quick"/> 不看先后次序，
    /// 只问目标此刻在不在、有没有那个组件，用来在命令很多的阶段先筛一遍。</para>
    ///
    /// <para>本文件不引用 Unity，离线测试直接编译它。</para>
    /// </summary>
    internal sealed unsafe class EcbScanner
    {
        // === Constants ===

        #region Constants

        /// <summary>单个缓冲超过这么多条命令就不推演（读档时会有这种缓冲）。</summary>
        public const int MaxCommands = 100000;

        private const int kMaxFindings = 200;

        /// <summary>一条批量命令最多看这么多个实体。</summary>
        private const int kMaxBulk = 20000;

        /// <summary>一条命令最短 12 字节（种类、长度、排序键）。</summary>
        private const int kMinCommandSize = 12;

        private const int kRecentSize = 8;

        /// <summary><see cref="m_Created"/> 里表示“由复制得来”的标记，原型改看来源实体。</summary>
        private const long kInstantiated = -1;

        #endregion

        // === Fields ===

        #region Fields

        // 完整推演：命令按（排序键, 录制次序）排队
        private long[] m_Order = new long[1024];
        private long[] m_Command = new long[1024];

        // 完整推演：到当前命令为止，本缓冲已经造成的变化。键为（实体编号, 类型编号）或（实体编号, 版本号）
        private readonly Dictionary<long, bool> m_Delta = new Dictionary<long, bool>(256);
        private readonly HashSet<long> m_Destroyed = new HashSet<long>();
        private readonly Dictionary<int, long> m_Created = new Dictionary<int, long>(256);
        private readonly Dictionary<int, long> m_Source = new Dictionary<int, long>();

        // 快速检查：最近几条加组件的命令
        private readonly long[] m_RecentEntity = new long[kRecentSize];
        private readonly long[] m_RecentCommand = new long[kRecentSize];
        private int m_Recent;

        private IEcbWorldView m_World;
        private int m_BufferId;

        /// <summary>完整推演找到的踩空，最多 200 处。</summary>
        public readonly List<EcbFinding> Findings = new List<EcbFinding>(16);

        /// <summary>完整推演看过的命令数。</summary>
        public int Commands;

        /// <summary>录制链条数。</summary>
        public int Chains;

        /// <summary>快速检查看过的命令数。</summary>
        public int QuickCommands;

        /// <summary>命令太多，没有推演。</summary>
        public bool Skipped;

        /// <summary>命令块读不通：布局对不上，或内存已经坏了。</summary>
        public bool Broken;

        /// <summary>含有按查询批量增删组件的命令，结论可能不准。</summary>
        public bool QueryOps;

        #endregion

        // === Lifecycle ===

        #region Lifecycle

        /// <summary>完整推演一个缓冲。<paramref name="data"/> 指向 <c>EntityCommandBufferData</c>。</summary>
        public void Scan(byte* data, int threadCount, IEcbWorldView world)
        {
            m_Delta.Clear();
            m_Destroyed.Clear();
            m_Created.Clear();
            m_Source.Clear();
            Findings.Clear();
            Chains = 0;
            Commands = 0;
            Skipped = Broken = QueryOps = false;
            m_World = world;
            m_BufferId = *(int*)(data + EcbLayout.DataBufferId);

            Gather(data + EcbLayout.DataMainChain);
            byte* threaded = *(byte**)(data + EcbLayout.DataThreadedChains);
            if (threaded != null)
            {
                for (int i = 0; i < threadCount; i++)
                    Gather(threaded + (long)i * EcbLayout.ChainSize);
            }

            if (Skipped || Broken)
                return;

            // 回放按排序键从小到大、同键按录制链依次进行；这里排成同样的次序
            if (Chains > 1)
                Array.Sort(m_Order, m_Command, 0, Commands);
            for (int i = 0; i < Commands; i++)
                Step((byte*)m_Command[i], i);
        }

        /// <summary>
        /// 快速检查，返回 true 表示有疑点，应再做完整推演。
        /// 本缓冲新建的实体、同一缓冲里先删后写的情况不在此列。
        /// </summary>
        public bool Quick(byte* data, int threadCount, IEcbWorldView world)
        {
            m_World = world;
            m_Recent = 0;
            QuickCommands = 0;
            for (int i = 0; i < kRecentSize; i++)
                m_RecentEntity[i] = -1;

            if (QuickChain(data + EcbLayout.DataMainChain))
                return true;
            byte* threaded = *(byte**)(data + EcbLayout.DataThreadedChains);
            if (threaded == null)
                return false;
            for (int i = 0; i < threadCount; i++)
            {
                if (QuickChain(threaded + (long)i * EcbLayout.ChainSize))
                    return true;
            }

            return false;
        }

        #endregion

        // === Helpers ===

        #region Helpers

        // --- 快速检查 ---

        private bool QuickChain(byte* chain)
        {
            for (; chain != null; chain = *(byte**)(chain + EcbLayout.ChainNext))
            {
                for (byte* chunk = *(byte**)(chain + EcbLayout.ChainHead); chunk != null; chunk = *(byte**)(chunk + EcbLayout.ChunkNext))
                {
                    int used = *(int*)(chunk + EcbLayout.ChunkUsed);
                    byte* first = chunk + EcbLayout.ChunkSize;
                    for (int at = 0; at < used;)
                    {
                        byte* command = first + at;
                        int total = *(int*)(command + EcbLayout.CommandTotalSize);
                        if (total < kMinCommandSize || total > used - at)
                            return true;
                        QuickCommands++;
                        if (Doubtful(command))
                            return true;
                        at += total;
                    }
                }
            }

            return false;
        }

        private bool Doubtful(byte* command)
        {
            int index = *(int*)(command + EcbLayout.CommandEntity);
            int version = *(int*)(command + EcbLayout.CommandEntity + 4);
            int type;
            switch (KindOf(command))
            {
                case EcbCommand.AddComponent:
                    // 给已失效的实体加不带值的组件，不起作用也不出错
                    if (index < 0 || (*(short*)(command + EcbLayout.ComponentValueSize) == 0 && !m_World.Exists(index, version)))
                        return false;
                    break;
                case EcbCommand.AddMultipleComponents:
                case EcbCommand.AddBuffer:
                    if (index < 0)
                        return false;
                    break;
                case EcbCommand.SetComponent:
                    if (index < 0 || *(short*)(command + EcbLayout.ComponentValueSize) == 0)
                        return false;
                    type = *(int*)(command + EcbLayout.ComponentTypeIndex);
                    return !m_World.Has(index, version, type) && !RecentlyAdded(Pack(index, version), type);
                case EcbCommand.SetBuffer:
                case EcbCommand.AppendToBuffer:
                    if (index < 0)
                        return false;
                    type = *(int*)(command + EcbLayout.ComponentTypeIndex);
                    return !m_World.Has(index, version, type) && !RecentlyAdded(Pack(index, version), type);
                case EcbCommand.SetComponentEnabled:
                    if (index < 0)
                        return false;
                    type = *(int*)(command + EcbLayout.EnabledTypeIndex);
                    return !m_World.Has(index, version, type) && !RecentlyAdded(Pack(index, version), type);
                default:
                    return false;
            }

            if (!m_World.Exists(index, version))
                return true;
            m_RecentEntity[m_Recent % kRecentSize] = Pack(index, version);
            m_RecentCommand[m_Recent % kRecentSize] = (long)command;
            m_Recent++;
            return false;
        }

        /// <summary>“先加组件、紧接着写值”是常见写法；只记最近几条加组件的命令就够排除它。</summary>
        private bool RecentlyAdded(long entity, int type)
        {
            for (int i = 0; i < kRecentSize; i++)
            {
                if (m_RecentEntity[i] != entity)
                    continue;
                byte* command = (byte*)m_RecentCommand[i];
                if (KindOf(command) != EcbCommand.AddMultipleComponents)
                {
                    if (*(int*)(command + EcbLayout.ComponentTypeIndex) == type)
                        return true;
                    continue;
                }

                byte* set = command + EcbLayout.MultipleTypeSet;
                int count = Math.Min((int)(*(ushort*)set), EcbLayout.TypeSetMax);
                for (int k = 0; k < count; k++)
                {
                    if (((int*)(set + EcbLayout.TypeSetFirst))[k] == type)
                        return true;
                }
            }

            return false;
        }

        // --- 完整推演 ---

        /// <summary>把一条录制链（及其后续链）上的命令登记进待推演的队列。</summary>
        private void Gather(byte* chain)
        {
            for (; chain != null; chain = *(byte**)(chain + EcbLayout.ChainNext))
            {
                byte* chunk = *(byte**)(chain + EcbLayout.ChainHead);
                if (chunk == null)
                    continue;
                Chains++;
                for (; chunk != null; chunk = *(byte**)(chunk + EcbLayout.ChunkNext))
                {
                    int used = *(int*)(chunk + EcbLayout.ChunkUsed);
                    byte* first = chunk + EcbLayout.ChunkSize;
                    for (int at = 0; at < used;)
                    {
                        byte* command = first + at;
                        int total = *(int*)(command + EcbLayout.CommandTotalSize);
                        if (total < kMinCommandSize || total > used - at)
                        {
                            Broken = true;
                            return;
                        }

                        if (Commands == MaxCommands)
                        {
                            Skipped = true;
                            return;
                        }

                        if (Commands == m_Order.Length)
                        {
                            Array.Resize(ref m_Order, m_Order.Length * 2);
                            Array.Resize(ref m_Command, m_Command.Length * 2);
                        }

                        m_Order[Commands] = Pack(*(int*)(command + EcbLayout.CommandSortKey), Commands);
                        m_Command[Commands] = (long)command;
                        Commands++;
                        at += total;
                    }
                }
            }
        }

        private void Step(byte* command, int order)
        {
            int index = *(int*)(command + EcbLayout.CommandEntity);
            int version = *(int*)(command + EcbLayout.CommandEntity + 4);
            EcbCommand kind = KindOf(command);
            switch (kind)
            {
                case EcbCommand.CreateEntity:
                {
                    long archetype = *(long*)(command + EcbLayout.CreateArchetype);
                    int identity = *(int*)(command + EcbLayout.CreateIdentity);
                    int count = Math.Min(*(int*)(command + EcbLayout.CreateBatch), kMaxBulk);
                    for (int i = 0; i < count; i++)
                        m_Created[identity - i] = archetype;
                    break;
                }
                case EcbCommand.InstantiateEntity:
                {
                    int identity = *(int*)(command + EcbLayout.CommandIdentity);
                    int count = Math.Min(*(int*)(command + EcbLayout.CommandBatch), kMaxBulk);
                    for (int i = 0; i < count; i++)
                    {
                        m_Created[identity - i] = kInstantiated;
                        m_Source[identity - i] = Pack(index, version);
                    }

                    break;
                }
                case EcbCommand.DestroyEntity:
                    m_Destroyed.Add(Pack(index, version));
                    break;
                case EcbCommand.AddComponent:
                {
                    int type = *(int*)(command + EcbLayout.ComponentTypeIndex);
                    if (*(short*)(command + EcbLayout.ComponentValueSize) != 0)
                        Check(kind, command, index, version, type, false, order);
                    Mark(index, version, type, true);
                    break;
                }
                case EcbCommand.RemoveComponent:
                    Mark(index, version, *(int*)(command + EcbLayout.ComponentTypeIndex), false);
                    break;
                case EcbCommand.AddMultipleComponents:
                    // 唯独这条命令不检查实体是否还在：目标已失效时，组件会加到占用同一编号的别的实体上
                    Check(kind, command, index, version,
                        *(int*)(command + EcbLayout.MultipleTypeSet + EcbLayout.TypeSetFirst), false, order);
                    MarkSet(command + EcbLayout.MultipleTypeSet, index, true);
                    break;
                case EcbCommand.RemoveMultipleComponents:
                    if (Live(index, version))
                        MarkSet(command + EcbLayout.MultipleTypeSet, index, false);
                    break;
                case EcbCommand.SetComponent:
                    if (*(short*)(command + EcbLayout.ComponentValueSize) != 0)
                        Check(kind, command, index, version, *(int*)(command + EcbLayout.ComponentTypeIndex), true, order);
                    break;
                case EcbCommand.SetComponentEnabled:
                    Check(kind, command, index, version, *(int*)(command + EcbLayout.EnabledTypeIndex), true, order);
                    break;
                case EcbCommand.AddBuffer:
                {
                    int type = *(int*)(command + EcbLayout.ComponentTypeIndex);
                    Check(kind, command, index, version, type, false, order);
                    Mark(index, version, type, true);
                    break;
                }
                case EcbCommand.SetBuffer:
                case EcbCommand.AppendToBuffer:
                    Check(kind, command, index, version, *(int*)(command + EcbLayout.ComponentTypeIndex), true, order);
                    break;
                case EcbCommand.AddComponentForMultipleEntities:
                case EcbCommand.RemoveComponentForMultipleEntities:
                case EcbCommand.AddMultipleComponentsForMultipleEntities:
                case EcbCommand.RemoveMultipleComponentsForMultipleEntities:
                case EcbCommand.DestroyMultipleEntities:
                    Bulk(kind, command, order);
                    break;
                case EcbCommand.AddComponentForEntityQuery:
                case EcbCommand.AddMultipleComponentsForEntityQuery:
                case EcbCommand.RemoveComponentForEntityQuery:
                case EcbCommand.RemoveMultipleComponentsForEntityQuery:
                case EcbCommand.DestroyForEntityQuery:
                    QueryOps = true;
                    break;
            }
        }

        private void Bulk(EcbCommand kind, byte* command, int order)
        {
            int* entities = *(int**)(command + EcbLayout.BulkEntities);
            int count = Math.Min(*(int*)(command + EcbLayout.BulkCount), kMaxBulk);
            for (int i = 0; i < count; i++)
            {
                int index = entities[i * 2];
                int version = entities[i * 2 + 1];
                switch (kind)
                {
                    case EcbCommand.DestroyMultipleEntities:
                        m_Destroyed.Add(Pack(index, version));
                        break;
                    case EcbCommand.AddComponentForMultipleEntities:
                    {
                        int type = *(int*)(command + EcbLayout.BulkTypeIndex);
                        if (*(short*)(command + EcbLayout.BulkValueSize) != 0)
                            Check(kind, command, index, version, type, false, order);
                        Mark(index, version, type, true);
                        break;
                    }
                    case EcbCommand.RemoveComponentForMultipleEntities:
                        Mark(index, version, *(int*)(command + EcbLayout.BulkTypeIndex), false);
                        break;
                    default:
                        if (Live(index, version))
                            MarkSet(command + EcbLayout.BulkTypeSet, index, kind == EcbCommand.AddMultipleComponentsForMultipleEntities);
                        break;
                }
            }
        }

        private bool Live(int index, int version)
            => (m_Destroyed.Count == 0 || !m_Destroyed.Contains(Pack(index, version))) && (index < 0 || m_World.Exists(index, version));

        /// <summary>单个增删组件的命令对已失效的实体不起作用。</summary>
        private void Mark(int index, int version, int type, bool added)
        {
            if (Live(index, version))
                m_Delta[Pack(index, type)] = added;
        }

        private void MarkSet(byte* set, int index, bool added)
        {
            int count = Math.Min((int)(*(ushort*)set), EcbLayout.TypeSetMax);
            int* types = (int*)(set + EcbLayout.TypeSetFirst);
            for (int i = 0; i < count; i++)
                m_Delta[Pack(index, types[i])] = added;
        }

        /// <param name="mustHave">true：目标上必须已有该组件；false：只要求目标存在。</param>
        private void Check(EcbCommand kind, byte* command, int index, int version, int type, bool mustHave, int order)
        {
            bool has;
            if (index < 0)
            {
                // 负编号是临时实体，回放时才换成真实体；版本号里存的是所属缓冲的编号
                if (version != m_BufferId)
                {
                    Add(kind, command, EcbFault.ForeignDeferred, type, index, version, order, 0);
                    return;
                }

                if (!m_Created.TryGetValue(index, out long archetype))
                {
                    Add(kind, command, EcbFault.NotCreatedYet, type, index, version, order, 0);
                    return;
                }

                if (m_Destroyed.Count != 0 && m_Destroyed.Contains(Pack(index, version)))
                {
                    Add(kind, command, EcbFault.DestroyedEarlier, type, index, version, order, archetype);
                    return;
                }

                if (!mustHave)
                    return;
                if (m_Delta.TryGetValue(Pack(index, type), out has))
                {
                    if (!has)
                        Add(kind, command, EcbFault.RemovedEarlier, type, index, version, order, archetype);
                    return;
                }

                if (archetype == kInstantiated)
                {
                    long source = m_Source[index];
                    has = m_World.Has((int)(source >> 32), (int)source, type);
                }
                else
                {
                    has = archetype != 0 && m_World.ArchetypeHas(archetype, type);
                }

                if (!has)
                    Add(kind, command, EcbFault.ArchetypeMissing, type, index, version, order, archetype);
                return;
            }

            if (m_Destroyed.Count != 0 && m_Destroyed.Contains(Pack(index, version)))
            {
                Add(kind, command, EcbFault.DestroyedEarlier, type, index, version, order, 0);
                return;
            }

            if (!m_World.Exists(index, version))
            {
                Add(kind, command, EcbFault.Dead, type, index, version, order, 0);
                return;
            }

            if (!mustHave)
                return;
            if (m_Delta.Count != 0 && m_Delta.TryGetValue(Pack(index, type), out has))
            {
                if (!has)
                    Add(kind, command, EcbFault.RemovedEarlier, type, index, version, order, 0);
                return;
            }

            if (!m_World.Has(index, version, type))
                Add(kind, command, EcbFault.Missing, type, index, version, order, 0);
        }

        private void Add(EcbCommand kind, byte* command, EcbFault fault, int type, int index, int version, int order, long archetype)
        {
            if (Findings.Count >= kMaxFindings)
                return;
            Findings.Add(new EcbFinding
            {
                Command = kind,
                Fault = fault,
                TypeIndex = type,
                Index = index,
                Version = version,
                Order = order,
                SortKey = *(int*)(command + EcbLayout.CommandSortKey),
                Archetype = archetype,
            });
        }

        // --- 共用 ---

        private static EcbCommand KindOf(byte* command) => (EcbCommand)(*(int*)(command + EcbLayout.CommandType));

        private static long Pack(int high, int low) => ((long)high << 32) | (uint)low;

        #endregion
    }
}
