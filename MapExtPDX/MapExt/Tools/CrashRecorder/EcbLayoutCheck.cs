// Copyright (c) 2024 Noel2(Noel-leoN)
// Licensed under the MIT License.
// See LICENSE in the project root for full license information.
// When using this part of the code, please clearly credit MapExt2 and the author.

using System;
using System.Reflection;
using System.Text;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;

namespace MapExtPDX.MapExt.Tools.CrashRecording
{
    /// <summary>核对 <see cref="EcbLayout"/> 里写死的偏移与命令编号，是否与游戏当前自带的 Unity.Entities 一致。</summary>
    internal static class EcbLayoutCheck
    {
        private const BindingFlags kAnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        /// <returns>全部一致返回 null，否则返回不一致的清单。</returns>
        public static string Run()
        {
            var mismatches = new StringBuilder();
            Assembly assembly = typeof(EntityCommandBuffer).Assembly;

            void Field(string type, string field, int expected)
            {
                FieldInfo info = assembly.GetType("Unity.Entities." + type)?.GetField(field, kAnyInstance);
                int actual = info == null ? -1 : UnsafeUtility.GetFieldOffset(info);
                if (actual != expected)
                    mismatches.Append(type).Append('.').Append(field).Append(" 应为 ").Append(expected).Append("，实际 ").Append(actual).Append("；");
            }

            void Size(string type, int expected)
            {
                Type owner = assembly.GetType("Unity.Entities." + type);
                int actual = owner == null ? -1 : UnsafeUtility.SizeOf(owner);
                if (actual != expected)
                    mismatches.Append(type).Append(" 大小应为 ").Append(expected).Append("，实际 ").Append(actual).Append("；");
            }

            Field("EntityCommandBuffer", "m_Data", EcbLayout.BufferData);
            Field("EntityCommandBufferData", "m_MainThreadChain", EcbLayout.DataMainChain);
            Field("EntityCommandBufferData", "m_ThreadedChains", EcbLayout.DataThreadedChains);
            Field("EntityCommandBufferData", "m_RecordedChainCount", EcbLayout.DataChainCount);
            Field("EntityCommandBufferData", "m_ShouldPlayback", EcbLayout.DataShouldPlayback);
            Field("EntityCommandBufferData", "m_CommandBufferID", EcbLayout.DataBufferId);
            Size("EntityCommandBufferChain", EcbLayout.ChainSize);
            Field("EntityCommandBufferChain", "m_Head", EcbLayout.ChainHead);
            Field("EntityCommandBufferChain", "m_NextChain", EcbLayout.ChainNext);
            Size("ECBChunk", EcbLayout.ChunkSize);
            Field("ECBChunk", "Used", EcbLayout.ChunkUsed);
            Field("ECBChunk", "Next", EcbLayout.ChunkNext);
            Field("BasicCommand", "CommandType", EcbLayout.CommandType);
            Field("BasicCommand", "TotalSize", EcbLayout.CommandTotalSize);
            Field("BasicCommand", "SortKey", EcbLayout.CommandSortKey);
            Field("EntityCommand", "Entity", EcbLayout.CommandEntity);
            Field("EntityCommand", "IdentityIndex", EcbLayout.CommandIdentity);
            Field("EntityCommand", "BatchCount", EcbLayout.CommandBatch);
            Size("EntityArchetype", EcbLayout.ArchetypeSize);
            Field("CreateCommand", "Archetype", EcbLayout.CreateArchetype);
            Field("CreateCommand", "IdentityIndex", EcbLayout.CreateIdentity);
            Field("CreateCommand", "BatchCount", EcbLayout.CreateBatch);
            Field("EntityComponentCommand", "ComponentTypeIndex", EcbLayout.ComponentTypeIndex);
            Field("EntityComponentCommand", "ComponentSize", EcbLayout.ComponentValueSize);
            Field("EntityBufferCommand", "ComponentTypeIndex", EcbLayout.ComponentTypeIndex);
            Field("EntityComponentEnabledCommand", "ComponentTypeIndex", EcbLayout.EnabledTypeIndex);
            Field("EntityMultipleComponentsCommand", "TypeSet", EcbLayout.MultipleTypeSet);
            Field("MultipleEntitiesCommand", "Entities", EcbLayout.BulkEntities);
            Field("MultipleEntitiesCommand", "EntitiesCount", EcbLayout.BulkCount);
            Field("MultipleEntitiesComponentCommand", "ComponentTypeIndex", EcbLayout.BulkTypeIndex);
            Field("MultipleEntitiesComponentCommand", "ComponentSize", EcbLayout.BulkValueSize);
            Field("MultipleEntitiesAndComponentsCommand", "TypeSet", EcbLayout.BulkTypeSet);

            Type commands = assembly.GetType("Unity.Entities.ECBCommand");
            foreach (EcbCommand value in Enum.GetValues(typeof(EcbCommand)))
            {
                string actual = commands == null ? null : Enum.GetName(commands, (int)value);
                if (actual != value.ToString())
                    mismatches.Append("命令 ").Append((int)value).Append(" 应为 ").Append(value.ToString()).Append("，实际 ").Append(actual ?? "无").Append("；");
            }

            return mismatches.Length == 0 ? null : mismatches.ToString();
        }
    }
}
