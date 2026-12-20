// Copyright (c) 2024 Noel2(Noel-leoN)
// Licensed under the MIT License.
// See LICENSE in the project root for full license information.
// When using this part of the code, please clearly credit MapExt2 and the author.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using System.Threading.Tasks;
using Game;
using Game.Simulation;
using HarmonyLib;
using MapExtPDX.MapExt.Core;



namespace MapExtPDX.MapExt.MapSizePatchSet
{   
    /// <summary>
    /// 此class修补所有直接调用下列字段的托管代码方法：
    /// CellMapSystem.kMapSize / cellmapClosedType.kTextureSize
    /// </summary>
    /// <remarks>
    /// 技术方案：自动搜索并修补目标字段，日志统一经 ModLog 输出。
    /// </remarks>
    
    public static class CellMapSystemPatchManager
    {
        // === 日志 Tag ===
        private const string Tag = nameof(CellMapSystemPatchManager);

        // 日志输出：方法名 -> 修改记录列表
        private static readonly ConcurrentDictionary<string, List<string>> _patchLog =
            new ConcurrentDictionary<string, List<string>>();

        // 核心映射表: FieldInfo -> int (目标值)
        private static readonly Dictionary<FieldInfo, int> _replacementMap =
            new Dictionary<FieldInfo, int>(new FieldInfoEqualityComparer());

        // 存储在注册阶段显式发现的基类方法 (闭合泛型方法)
        private static readonly ConcurrentBag<MethodBase> _manualMethodsToPatch = new ConcurrentBag<MethodBase>();

        // 缓存基类定义
        private static readonly Type BaseGenericType = typeof(CellMapSystem<>);

        #region System Loop

        /// <summary>
        /// 读取设置，注册列表，并应用补丁
        /// </summary>
        public static void ApplyPatches(Harmony harmony)
        {
            ModLog.Patch(Tag, "开始修补 CellMapSystem<T> kMapSize/kTextureSize");

            int mapMult = PatchManager.CurrentCoreValue;
            // 贴图倍率与地图倍率相同，各模式 256 基图层格距都是原版的 56 m。
            // 必须与 XCellMapSystemRe.CellMapTextureSizeMultiplier 一致，否则原版读写方与 Mod 贴图错位
            int texMult = mapMult;

            // --- 在此处配置清单 ---
            // 格式: Register<系统类>(Map倍率, Texture倍率);
            // 继承CellMapSystem<T>基类的共15个系统/14个派生类型
            // kMapSize修改14个，kTextureSize修改12个
            // TelecomPreviewSystem与TelecomCoverageSystem 封闭类型相同，kTextureSize内部硬编码不作修改
            // WindSystem kTextureSize需要额外处理，暂不加入
            Register<AirPollutionSystem>(mapMult, texMult);
            Register<AvailabilityInfoToGridSystem>(mapMult, texMult);
            Register<GroundPollutionSystem>(mapMult, texMult);
            Register<GroundWaterSystem>(mapMult, texMult);
            Register<LandValueSystem>(mapMult, texMult);
            Register<NaturalResourceSystem>(mapMult, texMult);
            Register<NoisePollutionSystem>(mapMult, texMult);
            Register<PopulationToGridSystem>(mapMult, texMult);
            Register<SoilWaterSystem>(mapMult, texMult);
            Register<TerrainAttractivenessSystem>(mapMult, texMult);
            Register<TrafficAmbienceSystem>(mapMult, texMult);
            Register<ZoneAmbienceSystem>(mapMult, texMult);
            // 例外处理
            Register<TelecomCoverageSystem>(mapMult, 1);
            Register<WindSystem>(mapMult, 1);

            ModLog.Ok(Tag, $"已注册 {_replacementMap.Count} 个字段映射 (mapMult={mapMult}, texMult={texMult})");

            // 扩展模式下 kMapSize 倍率必大于 1，一个字段都没登记只可能是字段找不到（游戏版本改名），
            // 不能当作"无需修补"静默返回
            if (mapMult > 1 && _replacementMap.Count == 0)
                throw new InvalidOperationException("未找到任何 CellMap 尺寸字段（kMapSize／kTextureSize），可能是游戏版本改名");

            // --- 执行修补 ---
            ApplyAllPatches(harmony);
        }

        #endregion

        #region Config

        // --- 限定搜索范围：配置允许扫描的命名空间前缀 ---
        private static readonly string[] AllowedNamespaces =
        {
            "Game.Simulation",
            "Game.Debug",
            "Game.UI.Tooltip",
            "Game.Tools",
            // 根据实际需求增删
            // "Game.Rendering"  // WindTextureSystem 暂未修改（WindSystem kTextureSize=×1）
        };

        #endregion

        #region Registration

        /// <summary>
        /// 注册目标系统
        /// </summary>
        public static void Register<TDerived>(int mapMultiplier, int textureMultiplier)
        {
            Type derivedType = typeof(TDerived);

            // 1. 注册泛型基类的 kMapSize
            Type baseType = derivedType.BaseType;
            while (baseType != null)
            {
                if (baseType.IsGenericType && baseType.GetGenericTypeDefinition() == BaseGenericType)
                {
                    FieldInfo mapField = baseType.GetField("kMapSize",
                        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

                    if (mapField != null) RegisterField(mapField, mapMultiplier);

                    // --- 手动扫描该闭合基类的所有方法 ---
                    // 程序集的 GetTypes() 扫不到
                    ScanBaseMethods(baseType);

                    break;
                }

                baseType = baseType.BaseType;
            }

            // 2. 注册派生类的 kTextureSize
            FieldInfo texField = derivedType.GetField("kTextureSize",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

            if (texField != null) RegisterField(texField, textureMultiplier);
        }

        // 主动扫描基类方法
        private static void ScanBaseMethods(Type closedBaseType)
        {
            // 获取基类定义的所有方法 (GetData, GetCellCenter 等)
            var methods = closedBaseType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                    BindingFlags.Instance | BindingFlags.Static |
                                                    BindingFlags.DeclaredOnly);

            foreach (var method in methods)
            {
                if (method.IsAbstract || method.ContainsGenericParameters) continue;
                _manualMethodsToPatch.Add(method);
            }
        }

        private static void RegisterField(FieldInfo field, int multiplier)
        {
            // 倍率为1则不修改，优化性能
            if (multiplier <= 1) return;

            try
            {
                // 动态读取该字段在内存中的实际值
                // 对于 static 字段，obj 参数传 null
                object rawValue = field.GetValue(null);

                if (rawValue is int originalValue)
                {
                    if (field.Name == "kMapSize" && originalValue != PatchManager.OriginalMapSize)
                    {
                        ModLog.Warn(Tag,
                            $"检测到 {field.DeclaringType?.Name}.kMapSize 在补丁注册前已被改写为 {originalValue}（预期原版值 {PatchManager.OriginalMapSize}）");
                    }

                    int newValue = originalValue * multiplier;

                    if (!_replacementMap.ContainsKey(field))
                    {
                        _replacementMap[field] = newValue;
                        ModLog.Swap(Tag,
                            $"{field.DeclaringType.Name}.{field.Name}: {originalValue} → {newValue} (×{multiplier})");
                    }
                }
            }
            catch (Exception ex)
            {
                ModLog.Warn(Tag,
                    $"无法读取 {field.DeclaringType.Name}.{field.Name} 初始值，已跳过: {ex.Message}");
            }
        }

        #endregion

        #region Patch Engine

        public static void ApplyAllPatches(Harmony harmony)
        {
            if (_replacementMap.Count == 0) return;

            Stopwatch sw = Stopwatch.StartNew();
            _patchLog.Clear();

            // 统计变量
            int totalTypesScanned = 0;
            int totalMethodsScanned = 0;

            // 使用 Set 去重 (防止手动注册的方法和自动扫描的方法重复)
            HashSet<MethodBase> distinctMethodsToPatch = new(new MethodComparer());

            // --- 1. 准备扫描程序集 ---

            // 先加入手动注册的基类方法
            foreach (var m in _manualMethodsToPatch) distinctMethodsToPatch.Add(m);

            // 自动扫描程序集
            Assembly gameAssembly = typeof(GameSystemBase).Assembly;
            ModLog.Scan(Tag, $"扫描程序集 {gameAssembly.GetName().Name}...");

            // --- 2. 第一层过滤：仅保留白名单内的类型，排除接口、泛型以及带有 BurstCompile 的结构 ---
            var filteredTypes = gameAssembly.GetTypes()
                .Where(t => t.Namespace != null && AllowedNamespaces.Any(ns => t.Namespace.StartsWith(ns)))
                .Where(t => !t.IsGenericTypeDefinition && !t.IsInterface && !t.GetCustomAttributes()
                    .Any(attr => attr.GetType().Name == "BurstCompileAttribute"))
                .ToList();

            totalTypesScanned = filteredTypes.Count;

            // 方法集合
            ConcurrentBag<MethodBase> scannedMethods = new();

            // --- 3. 第二层过滤：并行扫描方法 ---
            Parallel.ForEach(filteredTypes, type =>
            {
                var members = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance |
                                              BindingFlags.Static | BindingFlags.DeclaredOnly)
                    .Cast<MethodBase>()
                    .Concat(type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance |
                                                 BindingFlags.Static | BindingFlags.DeclaredOnly));

                foreach (var method in members)
                {
                    // 原子累加总方法数
                    Interlocked.Increment(ref totalMethodsScanned);

                    if (method.IsAbstract || method.ContainsGenericParameters ||
                        method.MethodImplementationFlags.HasFlag(MethodImplAttributes.InternalCall))
                        continue;

                    if (IsClientMethod(method))
                    {
                        scannedMethods.Add(method);
                    }
                }
            });

            // 合并
            foreach (var m in scannedMethods) distinctMethodsToPatch.Add(m);

            // 测量扫描时间
            sw.Stop();
            long scanTime = sw.ElapsedMilliseconds;

            // --- 4. 应用补丁 ---
            // (此阶段必须单线程)
            sw.Restart();
            var transpiler = new HarmonyMethod(typeof(CellMapSystemPatchManager), nameof(Transpiler));
            int patchFailed = 0;
            foreach (var method in distinctMethodsToPatch)
            {
                try
                {
                    harmony.Patch(method, transpiler: transpiler);
                }
                catch (Exception ex)
                {
                    // 记录修补失败的方法，便于诊断坐标映射错位问题
                    patchFailed++;
                    ModLog.Warn(Tag,
                        $"Transpiler 修补失败: {method.DeclaringType?.Name}::{method.Name} — {ex.GetType().Name}: {ex.Message}");
                }
            }

            sw.Stop();

            // --- 5. 关键系统修补验证 ---
            // 验证噪声/污染写入者系统是否被成功修补，这些系统使用 m_MapSize/m_TextureSize 写入 CellMap
            int unverified = VerifyCriticalSystems();

            // 6. 输出结构化报告
            PrintSummary(totalTypesScanned, totalMethodsScanned, distinctMethodsToPatch.Count, scanTime,
                sw.ElapsedMilliseconds, patchFailed);

            // 7. 部分成功也算失败：已挂上的保留，汇总抛出，由 PatchManager 按关键补丁集处理
            if (patchFailed > 0 || unverified > 0)
                throw new InvalidOperationException(
                    $"CellMap 字段修补不完整：{patchFailed} 个方法修补失败，{unverified} 个关键写入系统未确认挂上 transpiler");
        }

        #endregion

        #region Helpers

        /// <summary>
        /// 验证关键 CellMap 读写系统是否被 transpiler 成功修补
        /// BuildingPollutionAddSystem / NetPollutionSystem 直接使用 kMapSize/kTextureSize 写入污染 CellMap，
        /// DistrictUpkeepUtils::AverageLandValue 在 1.7.0f 用于公园叠加区平均地价采样；
        /// 若修补失败，坐标映射将回退原版 kMapSize=14336，导致建筑效果、公园维护费或 Infoview 不一致
        /// </summary>
        /// <returns>未能确认已挂上 transpiler 的系统数（含找不到方法的）。</returns>
        private static int VerifyCriticalSystems()
        {
            var criticalTypes = new[]
            {
                (typeof(Game.Simulation.BuildingPollutionAddSystem), "OnUpdate"),
                (typeof(Game.Simulation.NetPollutionSystem),         "OnUpdate"),
                (typeof(Game.Simulation.DistrictUpkeepUtils),        "AverageLandValue"),
            };

            int unverified = 0;
            foreach (var (type, methodName) in criticalTypes)
            {
                var method = type.GetMethod(methodName,
                    BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);

                if (method == null)
                {
                    ModLog.Warn(Tag, $"[关键系统验证] 未找到方法: {type.Name}::{methodName}");
                    unverified++;
                    continue;
                }

                // 检查该方法是否已被 Harmony 修补（是否存在 transpiler patch）
                var patches = Harmony.GetPatchInfo(method);
                bool isPatched = patches != null &&
                                 patches.Transpilers.Any(p => p.owner == Mod.HarmonyIdModes);

                if (isPatched)
                {
                    ModLog.Ok(Tag, $"[关键系统验证] ✓ {type.Name}::{methodName} — transpiler 已应用");
                }
                else
                {
                    ModLog.Warn(Tag,
                        $"[关键系统验证] ✗ {type.Name}::{methodName} — transpiler 未应用！" +
                        $" CellMap 坐标映射将使用原版 kMapSize=14336，可能导致污染写入或公园叠加区地价采样异常。");
                    unverified++;
                }
            }

            return unverified;
        }

        /// <summary>
        /// 结构化报告输出
        /// Release: 仅输出统计摘要
        /// Debug: 输出完整修补列表（缩短名称）
        /// </summary>
        private static void PrintSummary(int types, int methods, int patched, long scanTime, long patchTime, int failed)
        {
            ModLog.Report(Tag, "CellMap Fields 修补报告", rb =>
            {
                rb.Stat("Namespaces", string.Join(", ", AllowedNamespaces));
                rb.Stat("Scanned", $"{types} Types, {methods} Methods in {scanTime}ms");
                rb.Stat("Patched", $"{patched} Methods in {patchTime}ms");
                rb.Stat("Failed",  $"{failed} Methods (see Warn logs above)");
                rb.Stat("Fields",  $"{_replacementMap.Count} registered");
#if DEBUG
                // Debug 模式: 输出完整修补详情（名称已缩短）
                foreach (var entry in _patchLog.OrderBy(e => e.Key))
                {
                    rb.Add($"[MODIFIED] {entry.Key}");
                    foreach (var detail in entry.Value)
                    {
                        rb.Item(detail);
                    }
                }
#endif
            });
        }

        private static bool IsClientMethod(MethodBase method)
        {
            try
            {
                var body = method.GetMethodBody();
                if (body == null) return false;

                // 1. 极速预筛选：检查是否包含 Ldsfld (OpCode 0x7E)
                byte[] il = body.GetILAsByteArray();
                if (il == null) return false;

                bool hasLdsfld = false;
                for (int i = 0; i < il.Length; i++)
                    if (il[i] == 0x7E)
                    {
                        hasLdsfld = true;
                        break;
                    }

                if (!hasLdsfld) return false;

                // 2. 精确筛选：检查 Operand
                foreach (var instr in PatchProcessor.GetOriginalInstructions(method))
                {
                    if (instr.opcode == OpCodes.Ldsfld && instr.operand is FieldInfo field &&
                        _replacementMap.ContainsKey(field))
                        return true;
                }
            }
            catch
            {
                return false;
            }

            return false;
        }

        #endregion

        #region Transpiler

        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions,
            MethodBase original)
        {
            // 使用缩短的类型名，避免反射泛型全限定名过长
            string shortKey = ModLog.ShortenTypeName(
                (original.DeclaringType?.FullName ?? "Unknown") + "::" + original.Name);

            foreach (var instr in instructions)
            {
                if (instr.opcode == OpCodes.Ldsfld && instr.operand is FieldInfo field)
                {
                    if (_replacementMap.TryGetValue(field, out int newValue))
                    {
                        // 记录日志（仅 Debug 构建会在报告中展示）
                        string logEntry = $"{field.DeclaringType.Name}.{field.Name} → {newValue}";
                        var list = _patchLog.GetOrAdd(shortKey, new List<string>());
                        if (!list.Contains(logEntry)) list.Add(logEntry);

                        // *** 关键修复 ***
                        // 1. 直接修改 OpCode 为 ldc.i4
                        // 2. 直接修改 Operand 为 int 值
                        // 3. 绝不触碰 Labels 和 Blocks，它们会自动依附在当前指令对象上
                        instr.opcode = OpCodes.Ldc_I4;
                        instr.operand = newValue;

                        // 注意：不再尝试检测并删除后面的 conv.r4
                        // 让 JIT/Burst 编译器去处理 "ldc.i4 -> conv.r4" 这种微小的冗余
                        // 这能保证 100% 的 IL 结构安全性
                    }
                }

                yield return instr;
            }
        }

        #endregion

        #region Comparers

        private class FieldInfoEqualityComparer : IEqualityComparer<FieldInfo>
        {
            public bool Equals(FieldInfo x, FieldInfo y)
            {
                if (x == null || y == null) return x == y;
                // 必须比较 DeclaringType，因为不同泛型实例的字段 Token 相同
                return x.MetadataToken == y.MetadataToken &&
                       x.Module == y.Module &&
                       x.DeclaringType == y.DeclaringType;
            }

            public int GetHashCode(FieldInfo obj)
            {
                // 组合 Hash，防止碰撞
                return obj.MetadataToken.GetHashCode() ^ (obj.DeclaringType?.GetHashCode() ?? 0);
            }
        }

        // 用于 HashSet 去重的方法比较器
        private class MethodComparer : IEqualityComparer<MethodBase>
        {
            public bool Equals(MethodBase x, MethodBase y)
            {
                if (x == null || y == null) return x == y;
                // 方法元数据Token和模块相同即为同一方法
                return x.MetadataToken == y.MetadataToken &&
                       x.Module == y.Module &&
                       x.DeclaringType == y.DeclaringType;
            }

            public int GetHashCode(MethodBase obj) =>
                obj.MetadataToken.GetHashCode() ^ (obj.DeclaringType?.GetHashCode() ?? 0);
        }

        #endregion
    }
}
