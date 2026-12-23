// Copyright (c) 2024 Noel2(Noel-leoN)
// Licensed under the MIT License.
// See LICENSE in the project root for full license information.
// When using this part of the code, please clearly credit MapExt2 and the author.

using HarmonyLib;
using MapExtPDX.MapExt.MapSizePatchSet;
using System;
using System.Collections.Generic;

namespace MapExtPDX.MapExt.Core
{
    /// <summary>
    /// MapSize模式补丁集管理器
    /// </summary>
    public static class PatchManager
    {
        private const string Tag = nameof(PatchManager);

        // 定义PatchManager的Harmony实例引用字段
        private static Harmony _modePatcher;

        // 定义MapSize PatchModeSetting引用字段
        private static PatchModeSetting _currentMode;

        // 核心字段！(CV值)
        // 当前地图尺寸倍率核心值属性器；可读取/私有写入
        public static int CurrentCoreValue { get; private set; }

        // 地图尺寸原始值；用于某些补丁set调用计算
        public const int OriginalMapSize = 14336;

        // 当前缩放后的地图尺寸 = CV × OriginalMapSize
        // 供 BaseDataReader.GetReadbackBounds 等需要实际世界尺寸的场景使用
        public static int CurrentMapSize => CurrentCoreValue * OriginalMapSize;

        // 调用当前模式状态
        public static PatchModeSetting CurrentMode => _currentMode;

        /// <summary>
        /// 补丁集注册表系统
        /// </summary>
        /// <remarks>
        /// string 是名称，PatchSet 是分级与应用补丁的委托。
        /// 初始化保持 { "Key", new PatchSet(...) } 单行字典字面量写法，供覆盖率校验解析键名。
        /// </remarks>
        private static readonly Dictionary<string, PatchSet> s_AllPatchSets;

        // 补丁集分级（让注册表条目一眼可读）
        // 关键：失败会让地形、水或 CellMap 按错误尺寸运行并写进存档，本会话进入降级状态（见 MapExtHealth）
        // 可选：性能、编辑器与工具类补丁，失败只影响该功能本身
        private const bool Critical = true;
        private const bool Optional = false;

        // 静态构造函数，用于初始化注册表
        static PatchManager()
        {
            ModLog.Info(Tag, "Initializing MapSize Mode PatchSet Registry...");

            s_AllPatchSets = new Dictionary<string, PatchSet>
            {
                // string Key: 补丁集名称
                // PatchSet Value: 分级＋应用该补丁集的委托(传统注释调用，集中方式调用)
                // 判定失败＝委托有异常逸出；内部逐项执行的辅助方法做完能做的部分后汇总抛出

                // PatchSet1:TerrainSystem
                { "TerrainSystemPatch", new PatchSet(Critical, (h) => h.CreateClassProcessor(typeof(TerrainSystemPatches)).Patch()) },
                // 只作用于编辑器导入高度图；读档用的是存档里的高度图，不经过这里
                { "TerrainToR16Patch", new PatchSet(Optional, (h) => PatchHelpers.PatchAllMethodsInType(h, typeof(TerrainToR16Patch))) },
                // WorldMap 导入性能警告对话框
                { "WorldMapImportWarning", new PatchSet(Optional, (h) => h.CreateClassProcessor(typeof(WorldMapImportWarningPatch)).Patch()) },
                // 远距级联降频优化
                { "TerrainCascadeThrottle", new PatchSet(Optional, (h) => h.CreateClassProcessor(typeof(TerrainSystem_RenderCascades_Patch)).Patch()) },
                // Backdrop 高度圖降採樣事件化：cascade 未重繪時跳過每幀 dispatch
                // 四個 patch 類必須同時註冊（門控本體 + OnUpdate 標記 + dirty latch + 載入重置）
                { "TerrainDownsampleGate", new PatchSet(Optional, (h) => {
                    h.CreateClassProcessor(typeof(TerrainSystem_DownSampleHeightMap_Gate)).Patch();
                    h.CreateClassProcessor(typeof(TerrainSystem_OnUpdate_DownsampleMarker)).Patch();
                    h.CreateClassProcessor(typeof(TerrainSystem_RenderCascades_DirtyLatch)).Patch();
                    h.CreateClassProcessor(typeof(TerrainSystem_FinalizeTerrainData_DownsampleReset)).Patch();
                })},

                // PatchSet2:WaterSystem
                { "WaterSystemPatch_Static", new PatchSet(Critical, (h) => h.CreateClassProcessor(typeof(WaterSystemMethodPatches)).Patch()) },
                {
                    "WaterSimulationPatch_Static",
                    new PatchSet(Critical, (h) => h.CreateClassProcessor(typeof(WaterSimulationMethodPatches)).Patch())
                },
                {
                    "WaterSimulationLegacyPatch_Static",
                    new PatchSet(Critical, (h) => h.CreateClassProcessor(typeof(WaterSimulationLegacyMethodPatches)).Patch())
                },
                {
                    "WaterLevelChangeSystemMethodPatches_Static",
                    new PatchSet(Critical, (h) => h.CreateClassProcessor(typeof(WaterLevelChangeSystemMethodPatches)).Patch())
                },
                { "WaterSystem_BaseDataReader_Patch", new PatchSet(Critical, (h) => WaterSystem_BaseDataReader_Patch.Apply(h)) },
                // WaterSystem.InitTextures() 重置
                { "WaterSystemInitFix", new PatchSet(Critical, (_) => WaterSystemReinitializer.Execute()) },

                // 水模拟地形级联降采样适配 (方法拦截 + 全局变量双通道)
                // 仅当地形分辨率 > 4096 时才注册 Harmony Patch，避免每帧 detour 开销
                // 列为关键：注册了却失败，水模拟会读错纹理；跳过时不算失败
                { "WaterAdapterOnUpdatePatch", new PatchSet(Critical, (h) => {
                    if (!ResolutionManager.NeedsDownsampleForWater)
                    {
                        ModLog.Info(Tag, "Terrain ≤ 4096, skipping water adapter patches");
                        return;
                    }
                    h.CreateClassProcessor(typeof(WaterSystem_OnSimulateGPU_Patch)).Patch();
                    h.CreateClassProcessor(typeof(TerrainSystem_GetCascadeTexture_Patch)).Patch();
                })},

                // 水模拟运行时频率优化补丁
                { "WaterSystemOptRuntimePatch", new PatchSet(Optional, (h) => h.CreateClassProcessor(typeof(WaterSystemOptRuntimePatch)).Patch()) },
                // Editor 水模拟速度横跳修复：防止 TerrainWillChange 每帧重复设 speed=0
                { "WaterTerrainWillChangeFix", new PatchSet(Optional, (h) => h.CreateClassProcessor(typeof(WaterSystem_TerrainWillChange_Patch)).Patch()) },
                // 雪模拟运行时冻结补丁（SnowSimSpeed=0，由 Settings 开关实时控制）
                { "SnowOptRuntimePatch", new PatchSet(Optional, (h) => h.CreateClassProcessor(typeof(SnowSystemOptRuntimePatch)).Patch()) },

                // 地形 Backdrop 禁用补丁 (InitializeTerrainData 源头拦截)
                { "TerrainBackdropDisable", new PatchSet(Optional, (h) => h.CreateClassProcessor(typeof(TerrainSystem_InitializeTerrainData_DisableBackdrop)).Patch()) },

                // PatchSet3: CellMapSystem<T> 托管代码部分
                { "CellMapSystemValuesPatch", new PatchSet(Critical, (h) => CellMapSystemPatchManager.ApplyPatches(h)) },

                // PatchSet4:AirWaySystem
                // 列为可选：失败时本会话空中交通按 14km 网格运行，但不涉及地形、水与 CellMap 数据
                { "AirwaySystemPatch", new PatchSet(Optional, (h) => h.CreateClassProcessor(typeof(AirwaySystem_OnUpdate_Patch)).Patch()) },

                // PatchSet5:Tools — 地形笔刷道路阻挡
                // 始终注册，由 Prefix 内部 Settings 开关控制启停，实现实时切换
                { "TerrainBrushRoadBlock", new PatchSet(Optional, (h) => h.CreateClassProcessor(typeof(Tools.TerrainBrushBlockPatch)).Patch()) },

                // 编辑器层级列表按需收集：树木很多时，原版每次变动都整表重建
                { "EditorHierarchyRefresh", new PatchSet(Optional, (h) => Tools.EditorHierarchyRefresh.Apply(h)) },

                // PatchSet6:SaveLoad — 28→57 存档扩展的类型路由
                // 只在 ModeA 挂（委托内判断，其余模式跳过不算失败）；失败只让 28→57 不可用，存档闸门照常按模式不符拦下
                { "SaveExpansionTypeMap", new PatchSet(Optional, (h) => SaveLoadSystem.SaveExpansionTypeMapPatch.Apply(h)) },

                // PatchSetFinal:ReBurstJobSystems
                // 集中调用方式
                {
                    "ReBurstSystemsPatches",
                    new PatchSet(Critical, (h) => ReBurstSystem.Core.JobPatchHelper.Apply(h,
                        ReBurstSystem.Core.JobPatchDefinitions.GetCellSystemTargets(CurrentMode)))
                },
            };
            ModLog.Ok(Tag, $"Registry initialized with {s_AllPatchSets.Count} patch sets.");
        }

        // 定义每个模式的“配方”：按顺序应用的补丁集

        // 扩展模式（ModeA–D）共用一份：四个模式原先各写一份，内容逐项相同
        private static readonly string[] ExpandedRecipe =
        {
            "TerrainSystemPatch",
            "TerrainToR16Patch",
            "WorldMapImportWarning",
            "TerrainCascadeThrottle",
            "TerrainDownsampleGate",
            "WaterSystemPatch_Static",
            "WaterSimulationPatch_Static",
            "WaterSimulationLegacyPatch_Static",
            "WaterLevelChangeSystemMethodPatches_Static",
            "WaterSystem_BaseDataReader_Patch",
            "WaterSystemInitFix",
            "WaterAdapterOnUpdatePatch",
            "WaterSystemOptRuntimePatch",
            "WaterTerrainWillChangeFix",
            "SnowOptRuntimePatch",
            "TerrainBackdropDisable",
            "CellMapSystemValuesPatch",
            "AirwaySystemPatch",
            "TerrainBrushRoadBlock",
            "EditorHierarchyRefresh",
            "SaveExpansionTypeMap",
            "ReBurstSystemsPatches",
        };

        // 14km vanilla模式：不含地图尺寸补丁，只有编辑器、性能与工具类
        private static readonly string[] VanillaRecipe =
        {
            "TerrainToR16Patch",
            "WorldMapImportWarning",
            "TerrainBackdropDisable",
            "WaterSystemOptRuntimePatch",
            "WaterTerrainWillChangeFix",
            "SnowOptRuntimePatch",
            "TerrainBrushRoadBlock",
            "EditorHierarchyRefresh",
        };

        private static IReadOnlyList<string> GetRecipeForMode(PatchModeSetting mode) =>
            mode == PatchModeSetting.None ? VanillaRecipe : ExpandedRecipe;

        // Mod主入口调用执行
        public static void Initialize(Harmony harmony, PatchModeSetting initialModeFromSettings)
        {
            // 传入Mod主入口_modePatcher harmony实例
            _modePatcher = harmony;

            // 从已保存设置中读取模式并应用补丁集
            // 游戏启动时（载入 Prefab 前）由 Mod.OnLoad 一次性初始化，不需要进行 UnpatchAll 或 CleanUpAllContexts
            _currentMode = initialModeFromSettings;
            CurrentCoreValue = GetCoreValueForMode(_currentMode);

            // === 初始化分辨率管理器 (必须在任何 PatchSet 应用之前) ===
            var settings = Mod.Instance?.Settings;
            if (settings != null)
            {
                ResolutionManager.Initialize(settings.TerrainResolution, settings.WaterResolution,
                    settings.WaterSimQuality, settings.WaterTextureFormat, settings.WaterAsyncCompute,
                    settings.WaterPauseFreeze, settings.SnowSimFreeze);
            }
            else
            {
                ModLog.Warn(Tag, "ModSettings not available, using default resolution values.");
            }

            ModLog.Info(Tag,
                $"Initialized. Mode={_currentMode}, CV={CurrentCoreValue}, " +
                $"TerrainRes={ResolutionManager.TerrainResolution}, WaterTex={ResolutionManager.WaterTextureSize}. Applying patches...");

            // 核心方法：执行模式加载
            ApplyPatchesForMode(_currentMode);

            ModLog.Ok(Tag, "初始化完成! (Transpiler已烘焙; Pre/Postfix将在方法调用时执行)");
        }

        /// <summary>
        /// 获取指定模式对应的核心倍率（CV 值），用于初始化与模式查询。
        /// </summary>
        internal static int GetCoreValueForMode(PatchModeSetting mode) // Changed to internal or could be public
        {
            switch (mode)
            {
                case PatchModeSetting.ModeA:
                default: return 4;
                case PatchModeSetting.ModeB: return 2;
                case PatchModeSetting.ModeC: return 8;
                case PatchModeSetting.ModeD: return 3; // 43km (3x) — 注意: 旧版 ModeD 曾为 16x/229km，已废弃，此处为全新 3x 语义
                case PatchModeSetting.None: return 1;
            }
        }

        // 核心方法：应用PatchSet's Recipe
        // 单个补丁集失败只记录并继续；关键补丁集失败让本会话进入降级状态
        private static void ApplyPatchesForMode(PatchModeSetting mode)
        {
            // 获取当前模式的“配方”
            var recipe = GetRecipeForMode(mode);
            ModLog.Info(Tag, $"Applying patchset recipe for {mode}: [{string.Join(", ", recipe)}]");

            foreach (var setName in recipe)
            {
                if (s_AllPatchSets.TryGetValue(setName, out var patchSet))
                {
                    try
                    {
                        // 执行注册表中对应的委托来应用补丁
                        patchSet.Apply(_modePatcher);
#if DEBUG
                        // 故障注入：补丁照常挂上后再抛出，只验证降级信号
                        if (MapExtHealth.IsFaultInjected(setName))
                            throw new InvalidOperationException("Fault injected (DEBUG self-test)");
#endif
                        ModLog.Ok(Tag, $"Applied patchset: {setName}");
                    }
                    catch (Exception e)
                    {
                        ModLog.Error(Tag, e, $"Failed to apply patchset '{setName}'.");
                        if (patchSet.IsCritical)
                            MapExtHealth.MarkDegraded(setName, e.Message);
                    }
                }
                else
                {
                    ModLog.Warn(Tag, $"Patchset '{setName}' not found in registry.");
                }
            }
        }

        /// <summary>
        /// 用于存档验证系统弹窗警告显示；
        /// 根据 CoreValue 获取其对应的模式显示名称。
        /// 这是 GetCoreValueForMode 方法的反向操作。
        /// </summary>
        /// <param name="coreValue">要查询的 CoreValue。</param>
        /// <returns>模式显示名称（例如 "ModeA 57km" / "Vanilla 14km"），未命中时返回描述性文本。</returns>
        public static string GetModeNameForCoreValue(int coreValue)
        {
            switch (coreValue)
            {
                case 4: return ("ModeA 57km");
                case 2: return ("ModeB 28km");
                case 8: return ("ModeC 114km");
                case 3: return ("ModeD 43km");
                case 1: return ("Vanilla 14km");

                // 防止意外传入未知CV
                default:
                    return $"Unknown Mode (ID: {coreValue})";
            }
        }

        /// <summary>是否为现行模式之一的 CoreValue；已废弃的旧 ModeD（CV=16）不算。</summary>
        public static bool IsKnownCoreValue(int coreValue)
        {
            foreach (PatchModeSetting mode in Enum.GetValues(typeof(PatchModeSetting)))
            {
                if (GetCoreValueForMode(mode) == coreValue) return true;
            }

            return false;
        }

        /// <summary>
        /// 补丁集：分级＋应用委托。关键补丁集失败会让本会话进入降级状态（见 <see cref="MapExtHealth"/>）。
        /// </summary>
        private sealed class PatchSet
        {
            public bool IsCritical { get; }
            public Action<Harmony> Apply { get; }

            public PatchSet(bool critical, Action<Harmony> apply)
            {
                IsCritical = critical;
                Apply = apply;
            }
        }
    }

    /// <summary>
    /// Harmony 辅助工具：处理没有类级别 [HarmonyPatch] 属性、
    /// 但方法级别各自指定了不同目标类的 Patch 类型
    /// </summary>
    internal static class PatchHelpers
    {
        private const string Tag = nameof(PatchHelpers);

        /// <summary>
        /// 扫描 patchType 中所有带有 [HarmonyPatch] 属性的方法，
        /// 逐一创建 PatchProcessor 并应用。
        /// 解决 CreateClassProcessor 要求类级别属性的限制。
        /// </summary>
        public static void PatchAllMethodsInType(HarmonyLib.Harmony harmony, System.Type patchType)
        {
            int patchedCount = 0;
            foreach (var method in patchType.GetMethods(
                System.Reflection.BindingFlags.Static |
                System.Reflection.BindingFlags.Public |
                System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.DeclaredOnly))
            {
                var patchAttrs = method.GetCustomAttributes(typeof(HarmonyLib.HarmonyPatch), false);
                if (patchAttrs.Length == 0) continue;

                try
                {
                    // 从属性中提取目标类和方法信息
                    System.Type targetType = null;
                    string targetMethodName = null;

                    foreach (HarmonyLib.HarmonyPatch attr in patchAttrs)
                    {
                        if (attr.info.declaringType != null) targetType = attr.info.declaringType;
                        if (attr.info.methodName != null) targetMethodName = attr.info.methodName;
                    }

                    if (targetType == null || targetMethodName == null)
                    {
                        ModLog.Warn(Tag, $"Skipping {method.Name}: missing target type or method name in [HarmonyPatch]");
                        continue;
                    }

                    // 查找目标方法
                    var targetMethod = HarmonyLib.AccessTools.Method(targetType, targetMethodName);
                    if (targetMethod == null)
                    {
                        ModLog.Warn(Tag, $"Target method {targetType.Name}.{targetMethodName} not found! Skipping {method.Name}.");
                        continue;
                    }

                    // 判断 patch 类型（Prefix/Postfix/Transpiler）
                    var processor = harmony.CreateProcessor(targetMethod);
                    if (method.GetCustomAttributes(typeof(HarmonyLib.HarmonyPrefix), false).Length > 0)
                        processor.AddPrefix(new HarmonyLib.HarmonyMethod(method));
                    else if (method.GetCustomAttributes(typeof(HarmonyLib.HarmonyPostfix), false).Length > 0)
                        processor.AddPostfix(new HarmonyLib.HarmonyMethod(method));
                    else if (method.GetCustomAttributes(typeof(HarmonyLib.HarmonyTranspiler), false).Length > 0)
                        processor.AddTranspiler(new HarmonyLib.HarmonyMethod(method));
                    else
                    {
                        ModLog.Warn(Tag, $"Skipping {method.Name}: no Prefix/Postfix/Transpiler attribute found.");
                        continue;
                    }

                    processor.Patch();
                    patchedCount++;
                    ModLog.Ok(Tag, $"Patched {targetType.Name}.{targetMethodName} via {method.Name}");
                }
                catch (System.Exception ex)
                {
                    ModLog.Warn(Tag, $"Failed to patch via {method.Name}: {ex.Message}");
                }
            }

            ModLog.Ok(Tag, $"PatchAllMethodsInType({patchType.Name}): Applied {patchedCount} patches.");
        }
    }
}
