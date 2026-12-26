// Copyright (c) 2024 Noel2(Noel-leoN)
// Licensed under the MIT License.
// See LICENSE in the project root for full license information.
// When using this part of the code, please clearly credit MapExt2 and the author.

namespace MapExtPDX.MapExt.Tools.CrashRecording
{
    /// <summary>
    /// 命令缓冲（<c>EntityCommandBuffer</c>）录制内容在内存里的字节偏移，取自 CS2 1.7.0f 自带的 Unity.Entities。
    /// 每次启用记录器都由 <see cref="EcbLayoutCheck"/> 与真实类型逐项核对，有一项对不上就完全不按这些偏移读内存。
    /// 本文件不引用 Unity，离线测试直接编译它。
    /// </summary>
    internal static class EcbLayout
    {
        // EntityCommandBuffer
        public const int BufferData = 0;

        // EntityCommandBufferData
        public const int DataMainChain = 0;
        public const int DataThreadedChains = 64;
        public const int DataChainCount = 72;
        public const int DataShouldPlayback = 88;
        public const int DataBufferId = 112;

        // EntityCommandBufferChain
        public const int ChainSize = 64;
        public const int ChainHead = 8;
        public const int ChainNext = 40;

        // ECBChunk：头之后紧接命令
        public const int ChunkUsed = 0;
        public const int ChunkNext = 8;
        public const int ChunkSize = 24;

        // BasicCommand 与 EntityCommand
        public const int CommandType = 0;
        public const int CommandTotalSize = 4;
        public const int CommandSortKey = 8;
        public const int CommandEntity = 12;
        public const int CommandIdentity = 20;
        public const int CommandBatch = 24;

        // CreateCommand。原型按 8 字节整数读出，再当作 EntityArchetype 使用
        public const int ArchetypeSize = 8;
        public const int CreateArchetype = 16;
        public const int CreateIdentity = 24;
        public const int CreateBatch = 28;

        // EntityComponentCommand 与 EntityBufferCommand 的开头相同
        public const int ComponentTypeIndex = 28;
        public const int ComponentValueSize = 32;

        // EntityComponentEnabledCommand
        public const int EnabledTypeIndex = 32;

        // EntityMultipleComponentsCommand
        public const int MultipleTypeSet = 32;

        // MultipleEntitiesCommand 及带组件的两种
        public const int BulkEntities = 16;
        public const int BulkCount = 32;
        public const int BulkTypeIndex = 48;
        public const int BulkValueSize = 52;
        public const int BulkTypeSet = 48;

        // ComponentTypeSet：开头 2 字节是个数，类型编号从第 4 字节起。由自检覆盖
        public const int TypeSetFirst = 4;
        public const int TypeSetMax = 15;
    }

    /// <summary>命令种类，数值与 Unity 内部的 <c>ECBCommand</c> 一致，同样由 <see cref="EcbLayoutCheck"/> 核对。</summary>
    internal enum EcbCommand
    {
        InstantiateEntity, CreateEntity, DestroyEntity, AddComponent, AddMultipleComponents, RemoveComponent,
        RemoveMultipleComponents, SetComponent, SetEntityEnabled, SetComponentEnabled, SetName, AddBuffer, SetBuffer,
        AppendToBuffer, AddManagedComponentData, SetManagedComponentData, MoveManagedComponentData,
        AddComponentLinkedEntityGroup, SetComponentLinkedEntityGroup, ReplaceComponentLinkedEntityGroup,
        AddSharedComponentData, SetSharedComponentData, AddUnmanagedSharedComponentData, SetUnmanagedSharedComponentData,
        AddUnmanagedSharedComponentValueForMultipleEntities, SetUnmanagedSharedComponentValueForMultipleEntities,
        AddUnmanagedSharedComponentValueForEntityQuery, SetUnmanagedSharedComponentValueForEntityQuery,
        AddComponentForEntityQuery, AddMultipleComponentsForMultipleEntities, AddMultipleComponentsForEntityQuery,
        RemoveComponentForEntityQuery, RemoveMultipleComponentsForMultipleEntities, RemoveMultipleComponentsForEntityQuery,
        AddSharedComponentWithValueForMultipleEntities, AddSharedComponentWithValueForEntityQuery,
        SetSharedComponentValueForMultipleEntities, SetSharedComponentValueForEntityQuery, AddComponentForMultipleEntities,
        AddComponentObjectForMultipleEntities, AddComponentObjectForEntityQuery, SetComponentObjectForMultipleEntities,
        RemoveComponentForMultipleEntities, DestroyMultipleEntities, DestroyForEntityQuery,
    }
}
