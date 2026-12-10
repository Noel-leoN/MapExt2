// Copyright (c) 2024 Noel2(Noel-leoN)
// Licensed under the MIT License.
// See LICENSE in the project root for full license information.
// When using this part of the code, please clearly credit MapExt2 and the author.

namespace MapExtPDX.MapExt.MapSizePatchSet
{
    using HarmonyLib;
    using System;
    using System.Collections.Generic;
    using System.Reflection;
    using System.Reflection.Emit;
    using Game.Simulation;
    using MapExtPDX.MapExt.Core;

    /// <summary>
    /// BaseDataReader基类/SurfaceDataReader派生类/HeightDataReader派生类修补GetReadbackBounds方法
    /// v1.4.2f版本将水系统SurfaceDataReader改变为BaseDataReader基类下的子类，并在基类GetReadbackBounds方法引用WaterSystem.kMapSize字段
    /// </summary>
    public static class WaterSystem_BaseDataReader_Patch
    {
        private const string Tag = nameof(WaterSystem_BaseDataReader_Patch);

        // --- 应用补丁 ---
        // 找不到类型、基类或目标方法都抛出，由 PatchManager 按关键补丁集处理（记日志并进入降级状态）；
        // 两个 reader 互不依赖，先各自尝试，缺了哪个最后汇总抛出
        public static void Apply(Harmony harmony)
        {
            ModLog.Patch(Tag, "Starting to patch BaseDataReader.GetReadbackBounds...");

            // 1. 优先在 Game.dll 内直查 internal 类型，未命中时回退 AccessTools.TypeByName 兼容类型迁移
            // 注意：字符串必须包含完整的命名空间
            Assembly gameAssembly = typeof(WaterSystem).Assembly;
            Type surfaceType = gameAssembly.GetType("Game.Simulation.SurfaceDataReader", throwOnError: false)
                               ?? AccessTools.TypeByName("Game.Simulation.SurfaceDataReader");
            Type heightType = gameAssembly.GetType("Game.Simulation.HeightDataReader", throwOnError: false)
                              ?? AccessTools.TypeByName("Game.Simulation.HeightDataReader");

            if (surfaceType == null)
                throw new InvalidOperationException("Failed to find type: Game.Simulation.SurfaceDataReader. It might be renamed or moved.");
            if (heightType == null)
                throw new InvalidOperationException("Failed to find type: Game.Simulation.HeightDataReader. It might be renamed or moved.");

            // 2. 获取它们的基类 (即 BaseDataReader<T,V> 的具体实例)
            Type surfaceBaseType = surfaceType.BaseType;
            Type heightBaseType = heightType.BaseType;

            if (surfaceBaseType == null || heightBaseType == null)
                throw new InvalidOperationException("Failed to resolve BaseDataReader generic types from subclasses.");

            ModLog.Scan(Tag, $"Resolved types. SurfaceBase: {surfaceBaseType.Name}, HeightBase: {heightBaseType.Name}");

            // 3. 定义目标方法的参数签名: (out int2 pos, out int2 size)
            // 注意：Unity.Mathematics.int2 是 struct，所以需要 MakeByRefType
            Type[] paramTypes = new Type[] { typeof(Unity.Mathematics.int2).MakeByRefType(), typeof(Unity.Mathematics.int2).MakeByRefType() };

            // 4. 获取 Internal 基类中的 Internal 方法
            MethodInfo targetSurfaceMethod = AccessTools.Method(surfaceBaseType, "GetReadbackBounds", paramTypes);
            MethodInfo targetHeightMethod = AccessTools.Method(heightBaseType, "GetReadbackBounds", paramTypes);

            // 5. 获取 Transpiler
            var transpiler = new HarmonyMethod(typeof(WaterSystem_BaseDataReader_Patch), nameof(TargetTranspiler));

            // 6. 执行修补
            int missing = 0;
            if (targetSurfaceMethod != null)
            {
                harmony.Patch(targetSurfaceMethod, transpiler: transpiler);
                ModLog.Ok(Tag, $"Patched {surfaceBaseType.Name}.GetReadbackBounds successfully.");
            }
            else
            {
                ModLog.Error(Tag, $"Could not find GetReadbackBounds in {surfaceBaseType.Name}.");
                missing++;
            }

            if (targetHeightMethod != null)
            {
                harmony.Patch(targetHeightMethod, transpiler: transpiler);
                ModLog.Ok(Tag, $"Patched {heightBaseType.Name}.GetReadbackBounds successfully.");
            }
            else
            {
                ModLog.Error(Tag, $"Could not find GetReadbackBounds in {heightBaseType.Name}.");
                missing++;
            }

            if (missing > 0)
                throw new InvalidOperationException($"GetReadbackBounds 有 {missing} 处找不到，未修补");
        }

        // --- Transpiler 逻辑 ---
        private static IEnumerable<CodeInstruction> TargetTranspiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            // 目标：将 WaterSystem.kMapSize (field) 替换为 PatchManager.CurrentMapSize (property getter)
            // CurrentMapSize = CurrentCoreValue × OriginalMapSize，返回缩放后的世界空间尺寸

            // 获取 WaterSystem.kMapSize 字段
            var originalField = AccessTools.Field(typeof(WaterSystem), nameof(WaterSystem.kMapSize));

            // 获取 PatchManager.CurrentMapSize 的 Getter（返回缩放后的 MapSize，如 57344）
            var replacementMethod = AccessTools.PropertyGetter(typeof(PatchManager), nameof(PatchManager.CurrentMapSize));

            if (originalField == null)
            {
                ModLog.Error(Tag, $"Could not find field WaterSystem.kMapSize. Patch aborted for {original.DeclaringType?.Name}.");
                foreach (var instruction in instructions) yield return instruction;
                yield break;
            }

            if (replacementMethod == null)
            {
                ModLog.Error(Tag, $"Could not find PatchManager.CurrentMapSize getter. Patch aborted for {original.DeclaringType?.Name}.");
                foreach (var instruction in instructions) yield return instruction;
                yield break;
            }

            int replaceCount = 0;

            foreach (var instruction in instructions)
            {
                // 检查指令是否是加载静态字段 kMapSize
                if (instruction.LoadsField(originalField))
                {
                    // 替换为调用 PatchManager.CurrentMapSize 的 getter 方法
                    yield return new CodeInstruction(OpCodes.Call, replacementMethod);
                    replaceCount++;
                }
                else
                {
                    yield return instruction;
                }
            }

            if (replaceCount > 0)
            {
                ModLog.Swap(Tag, $"Replaced {replaceCount}× kMapSize → CurrentMapSize in {original.DeclaringType?.Name}");
            }
            else
            {
                ModLog.Warn(Tag, $"No kMapSize found in {original.DeclaringType?.Name}. Game code may have changed.");
            }
        }
    }
}


