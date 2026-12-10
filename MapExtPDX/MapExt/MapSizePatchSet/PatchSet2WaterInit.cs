namespace MapExtPDX.MapExt.MapSizePatchSet
{
    using System;
    using Game.Simulation;
    using HarmonyLib;
    using MapExtPDX.MapExt.Core;
    using Unity.Entities;
    using Unity.Jobs;
    using Unity.Mathematics;
    using UnityEngine.Experimental.Rendering;

    /// <summary>
    /// InitTextures()在WaterSystem.OnCreate初始化，Harmony框架延迟加载因而直接修补该方法无效，采取方案：
    /// 1.Transpiler修补InitTextures()；
    /// 2.强制清除初始化生成字段；
    /// 3.重新运行一次InitTextures()；
    /// 4. 如果水分辨率需要降级，在 InitTextures 后再次 Dispose + 以新尺寸重建。
    /// 此class修补WaterSystem.OnCreate初始化后的重置逻辑(针对InitTextures)，专门负责处理 WaterSystem 的安全重置、内存清理和重新初始化
    /// InitTextures 修补已归一至WaterSystemMethodPatches
    /// </summary>
    public static class WaterSystemReinitializer
    {
        private const string Tag = nameof(WaterSystemReinitializer);

        // ========================================================================
        // 核心重置逻辑
        // ========================================================================
        // 重建失败时先把能做的做完（IsAsync 初值），最后汇总抛出，由 PatchManager 按关键补丁集处理
        public static void Execute()
        {
            var world = World.DefaultGameObjectInjectionWorld;
            var waterSystem = world.GetExistingSystemManaged<WaterSystem>();

            if (waterSystem == null)
                throw new InvalidOperationException("WaterSystem managed instance not found! Initialization aborted.");

            ModLog.Patch(Tag, "WaterSystem instance found. Starting safe re-initialization...");

            // 获取 Traverse 对象以便访问私有成员
            var traverse = Traverse.Create(waterSystem);

            // Traverse 调用不存在的方法不会报错、只会静默返回，必须在释放纹理之前确认，
            // 否则现有水体纹理被释放后无法重建
            if (!traverse.Method("InitTextures").MethodExists())
                throw new InvalidOperationException("找不到 WaterSystem.InitTextures（游戏版本可能已改名），未做重新初始化");

            // 1. 清理 m_Water (RenderTextures)
            DisposeQuadWaterBuffer(traverse);

            // 2. 清理 Helpers (Native Arrays & ComputeBuffers)
#if DEBUG
            ModLog.Debug(Tag, "Processing 'm_waterSimActiveTilesHelper'...");
#endif
            DisposeHelper(traverse.Field("m_waterSimActiveTilesHelper").GetValue());

#if DEBUG
            ModLog.Debug(Tag, "Processing 'm_waterBackdropSimActiveTilesHelper'...");
#endif
            DisposeHelper(traverse.Field("m_waterBackdropSimActiveTilesHelper").GetValue());

            // 3. 调用 InitTextures 重建系统 (此时 Transpiler 已生效，kMapSize/kCellSize 被正确替换)
            Exception failure = null;
            try
            {
#if DEBUG
                ModLog.Debug(Tag, "Invoking WaterSystem.InitTextures() to apply new settings...");
#endif
                traverse.Method("InitTextures").GetValue();
                ModLog.Ok(Tag, "WaterSystem re-initialized with Transpiler-patched values.");

                // === 水分辨率降低 ===
                // [FIX] 判斷與能力對齊：僅解析度變更才觸發重建。
                // 深度/傳播（waterTextures、m_depthsReader）因迭代精度鎖 R32；
                // 流速（downdScaledFlowTextures、m_velocitiesReader）與原版一致為 R16，
                // 兩類格式不可混用。InitQuadWaterBuffer / RebuildDataReaders 已按紋理類型分流。
                // 若因 IsWaterTextureFormatModified（UI 已隱藏，僅殘留設定檔可能為 true）觸發，
                // 只會高成本 Dispose+重建出與原版完全相同的資源。
                if (ResolutionManager.IsWaterResolutionModified)
                {
                    // 降级失败但回退到原版 2048 成功不算失败：尺寸常量已正确，只是没降分辨率
                    if (!ApplyWaterResolutionDowngrade(traverse, waterSystem))
                        failure = new InvalidOperationException("水分辨率降级失败，回退到原版 2048 也失败");
                }
                else
                {
                    if (ResolutionManager.IsWaterTextureFormatModified)
                    {
                        ModLog.Warn(Tag,
                            "WaterTextureFormat 为 16-bit（残留设置），该格式已锁死为 32-bit，忽略并沿用原版纹理");
                    }
                    // 原版分辨率和精度，仅验证
                    VerifyTexSize(traverse, ResolutionManager.VanillaWaterTextureSize);
                }
            }
            catch (Exception e)
            {
                ModLog.Error(Tag, $"CRITICAL: Failed to invoke InitTextures. Exception: {e}");
                failure = e;
            }

            // 级联纹理降采样现在由 WaterSystem.OnSimulateGPU Prefix/Postfix 自动处理，
            // 不再需要手动初始化。

            // === Async Compute（已硬掛起，此處僅確保初值為 false）===
            // 在此設一次，確保載入後第一幀 UpdateSystem.OnBeginFrame 讀到 IsAsync=false。
            // 之後每幀由 PatchSet2WaterOpt.Prefix 維持（兜底外部 Mod 的寫入）。
            // 掛起原因見 ResolutionManager.WaterAsyncCompute。
            try
            {
                waterSystem.IsAsync = ResolutionManager.WaterAsyncCompute;
                ModLog.Ok(Tag, "WaterSystem.IsAsync set to False at reinit (Async Compute 已挂起)");
            }
            catch (Exception asyncEx)
            {
                ModLog.Warn(Tag, $"Failed to set IsAsync at reinit (non-fatal): {asyncEx.Message}");
            }

            if (failure != null)
                throw new InvalidOperationException("WaterSystem 重新初始化失败，水体纹理可能仍是补丁前的尺寸或已被释放", failure);
        }

        // ========================================================================
        // 水分辨率降级
        // ========================================================================




        /// <summary>
        /// 在 InitTextures() 创建标准 2048 纹理后，以用户配置的分辨率重建所有水体组件。
        /// 步骤: Dispose 旧 2048 资源 → 设置 m_TexSize → 重建 m_Water/Helpers/Readers。
        /// </summary>
        /// <returns>false＝降级与回退到原版 2048 都失败。</returns>
        private static bool ApplyWaterResolutionDowngrade(Traverse traverse, WaterSystem waterSystem)
        {
            int targetTexSize = ResolutionManager.WaterTextureSize;
            ModLog.Patch(Tag, $"Layer 3: Applying water resolution downgrade 2048 → {targetTexSize}");

            try
            {
                // --- 3a. Dispose InitTextures 刚创建的 2048 版 m_Water ---
                DisposeQuadWaterBuffer(traverse);

                // --- 3b. 设置 m_TexSize 为用户配置的分辨率 ---
                traverse.Field("m_TexSize").SetValue(new int2(targetTexSize, targetTexSize));

                // --- 3c. 以新尺寸重建 QuadWaterBuffer ---
                var newWater = InitQuadWaterBuffer(new int2(targetTexSize, targetTexSize));
                traverse.Field("m_Water").SetValue(newWater);
                ModLog.Ok(Tag, $"Rebuilt m_Water at {targetTexSize}x{targetTexSize}");

                // --- 3d. Dispose + 重建 ActiveWaterTilesHelper (internal class) ---
                RebuildActiveWaterTilesHelpers(traverse, targetTexSize);

                // --- 3e. Dispose + 重建 SurfaceDataReader / HeightDataReader (internal class) ---
                RebuildDataReaders(traverse, waterSystem, targetTexSize);

                // --- 3f. 重新绑定全局着色器变量 ---
                // BindTextures() 在 SetDefaults/Deserialize 中被原版调用，用于设置
                // colossal_WaterTexture / colossal_WaterRenderTexture 等全局变量。
                // 重建纹理后必须重新绑定，否则渲染着色器指向已 Dispose 的旧纹理。
                try
                {
                    traverse.Method("BindTextures").GetValue();
                    ModLog.Ok(Tag, $"Re-bound global shader textures after resolution downgrade");
                }
                catch (Exception bindEx)
                {
                    ModLog.Warn(Tag, $"BindTextures() failed (non-fatal, will be called later): {bindEx.Message}");
                }

                // --- 3g. 验证 ---
                VerifyTexSize(traverse, targetTexSize);

                float actualCellSize = ResolutionManager.GetWaterCellSize(PatchManager.CurrentMapSize);
                float computedMapSize = actualCellSize * targetTexSize;
                ModLog.Ok(Tag, $"Layer 3 complete: water={targetTexSize}x{targetTexSize}, " +
                    $"cellSize={actualCellSize:F1}, cellSize×texSize={computedMapSize:F0}, " +
                    $"expectedMapSize={PatchManager.CurrentMapSize}");
                return true;
            }
            catch (Exception e)
            {
                ModLog.Error(Tag, $"Layer 3 failed: {e}");
                ModLog.Warn(Tag, "Attempting fallback: re-invoke InitTextures at vanilla 2048...");

                // 回退: 重新用原版参数重建
                try
                {
                    traverse.Method("InitTextures").GetValue();
                    ModLog.Warn(Tag, "Fallback succeeded. Water at 2048 (vanilla).");
                    return true;
                }
                catch (Exception fallbackEx)
                {
                    ModLog.Error(Tag, $"Fallback also failed: {fallbackEx.Message}");
                    return false;
                }
            }
        }

        /// <summary>
        /// 反射重建两个 ActiveWaterTilesHelper 实例 (internal class)。
        /// 构造器签名: ActiveWaterTilesHelper(int2 gridSize, int textureSize, JobHandle activeReaders)
        /// </summary>
        private static void RebuildActiveWaterTilesHelpers(Traverse traverse, int targetTexSize)
        {
            // Dispose 旧的
            DisposeHelper(traverse.Field("m_waterSimActiveTilesHelper").GetValue());
            DisposeHelper(traverse.Field("m_waterBackdropSimActiveTilesHelper").GetValue());

            // 获取 ActiveWaterTilesHelper 类型 (internal)
            var helperType = ResolveGameType("Game.Simulation.ActiveWaterTilesHelper");
            if (helperType == null)
            {
                ModLog.Error(Tag, "Could not find type 'Game.Simulation.ActiveWaterTilesHelper'!");
                return;
            }

            // 获取 m_ActiveReaders (JobHandle)
            var activeReaders = traverse.Field("m_ActiveReaders").GetValue<JobHandle>();

            // 计算 gridSize: TexSize / GridSize。GridSize = 32 * (1 << GridSizeMultiplier)
            // GridSizeMultiplier 默认为 3，所以 GridSize = 32 * 8 = 256
            int gridSizeValue = 32 * (1 << traverse.Property("GridSizeMultiplier").GetValue<int>());
            int2 gridCount = new int2(targetTexSize / gridSizeValue);

            // 处理 gridCount 为 0 的情况 (当 targetTexSize < gridSizeValue)
            if (gridCount.x <= 0 || gridCount.y <= 0)
            {
                ModLog.Warn(Tag, $"GridCount={gridCount} invalid (texSize={targetTexSize}, gridSize={gridSizeValue}). " +
                    "Falling back to gridCount=(1,1).");
                gridCount = new int2(1, 1);
            }

            // 查找构造器: (int2, int, JobHandle)
            var helperCtor = helperType.GetConstructor(new[] { typeof(int2), typeof(int), typeof(JobHandle) });
            if (helperCtor == null)
            {
                ModLog.Error(Tag, "Could not find ActiveWaterTilesHelper constructor (int2, int, JobHandle)!");
                return;
            }

            // 构造 sim helper (水纹理全尺寸)
            var simHelper = helperCtor.Invoke(new object[] { gridCount, targetTexSize, activeReaders });
            traverse.Field("m_waterSimActiveTilesHelper").SetValue(simHelper);
            ModLog.Ok(Tag, $"Rebuilt m_waterSimActiveTilesHelper: grid={gridCount}, texSize={targetTexSize}");

            // 构造 backdrop helper (半分辨率)
            int backdropTexSize = targetTexSize / 2;
            int2 backdropGridCount = new int2(backdropTexSize / gridSizeValue);
            if (backdropGridCount.x <= 0 || backdropGridCount.y <= 0)
            {
                backdropGridCount = new int2(1, 1);
            }
            var backdropHelper = helperCtor.Invoke(new object[] { backdropGridCount, backdropTexSize, activeReaders });
            traverse.Field("m_waterBackdropSimActiveTilesHelper").SetValue(backdropHelper);
            ModLog.Ok(Tag, $"Rebuilt m_waterBackdropSimActiveTilesHelper: grid={backdropGridCount}, texSize={backdropTexSize}");
        }

        /// <summary>
        /// 优先在 Game.dll 内直查 internal 类型，未命中时回退 AccessTools.TypeByName 兼容类型迁移。
        /// </summary>
        private static Type ResolveGameType(string fullName) =>
            typeof(WaterSystem).Assembly.GetType(fullName, throwOnError: false)
            ?? AccessTools.TypeByName(fullName);

        /// <summary>
        /// 反射重建 SurfaceDataReader / HeightDataReader (internal class)。
        /// InitTextures 创建的 reader 引用旧的 2048 纹理，需要用新纹理重建。
        /// 构造器签名: BaseDataReader(RenderTexture source, int mapSize, GraphicsFormat format)
        /// </summary>
        private static void RebuildDataReaders(Traverse traverse, WaterSystem waterSystem, int targetTexSize)
        {
            int mapSize = PatchManager.CurrentMapSize;
            // depths Reader：與原版 WaterSystem 一致，深度/傳播用 R32。
            // 16-bit 精度不足會截斷水流傳播；此 32-bit 鎖只約束 m_depthsReader，不含流速。
            GraphicsFormat targetFormat = GraphicsFormat.R32G32B32A32_SFloat;

            // === m_depthsReader (SurfaceDataReader) ===
            var oldDepths = traverse.Field("m_depthsReader").GetValue();
            if (oldDepths != null) Traverse.Create(oldDepths).Method("Dispose").GetValue();

            var surfaceReaderType = ResolveGameType("Game.Simulation.SurfaceDataReader");
            if (surfaceReaderType != null)
            {
                // 需要新的 WaterTexture (已重建为 targetTexSize)
                var newDepths = Activator.CreateInstance(surfaceReaderType,
                    waterSystem.WaterTexture, mapSize, targetFormat);
                traverse.Field("m_depthsReader").SetValue(newDepths);
                ModLog.Ok(Tag, $"Rebuilt m_depthsReader: tex={targetTexSize}, mapSize={mapSize}, format={targetFormat}");
            }
            else
            {
                ModLog.Error(Tag, "Could not find type 'Game.Simulation.SurfaceDataReader'!");
            }

            // === m_velocitiesReader (SurfaceDataReader) ===
            var oldVelocities = traverse.Field("m_velocitiesReader").GetValue();
            if (oldVelocities != null) Traverse.Create(oldVelocities).Method("Dispose").GetValue();

            if (surfaceReaderType != null)
            {
                // velocities Reader：讀 FlowDownScaled(0)。原版 1.6.2f 改為 R16G16B16A16_SFloat，
                // 讀取端必須與 downdScaledFlowTextures 一致，不可跟 depths 共用 R32。
                var newVelocities = Activator.CreateInstance(surfaceReaderType,
                    waterSystem.FlowDownScaled(0), mapSize, GraphicsFormat.R16G16B16A16_SFloat);
                traverse.Field("m_velocitiesReader").SetValue(newVelocities);
                ModLog.Ok(Tag, $"Rebuilt m_velocitiesReader: mapSize={mapSize}");
            }

            // === m_maxHeightReader (HeightDataReader) ===
            var oldMaxHeight = traverse.Field("m_maxHeightReader").GetValue();
            if (oldMaxHeight != null) Traverse.Create(oldMaxHeight).Method("Dispose").GetValue();

            var heightReaderType = ResolveGameType("Game.Simulation.HeightDataReader");
            if (heightReaderType != null)
            {
                // MaxHeightDownscaled 的尺寸 = targetTexSize / 2
                var newMaxHeight = Activator.CreateInstance(heightReaderType,
                    waterSystem.MaxHeightDownscaled, mapSize, GraphicsFormat.R16_SFloat);
                traverse.Field("m_maxHeightReader").SetValue(newMaxHeight);
                ModLog.Ok(Tag, $"Rebuilt m_maxHeightReader: mapSize={mapSize}");
            }
            else
            {
                ModLog.Error(Tag, "Could not find type 'Game.Simulation.HeightDataReader'!");
            }

            // === m_depthsBackdropReader (SurfaceDataReader, 空构造器) ===
            var oldBackdrop = traverse.Field("m_depthsBackdropReader").GetValue();
            if (oldBackdrop != null) Traverse.Create(oldBackdrop).Method("Dispose").GetValue();

            if (surfaceReaderType != null)
            {
                // backdrop reader 使用无参构造器 (与 InitTextures 原版逻辑一致)
                var newBackdrop = Activator.CreateInstance(surfaceReaderType);
                traverse.Field("m_depthsBackdropReader").SetValue(newBackdrop);
#if DEBUG
                ModLog.Debug(Tag, "Rebuilt m_depthsBackdropReader (empty)");
#endif
            }
        }

        /// <summary>
        /// 验证 m_TexSize 是否与预期值一致。
        /// </summary>
        private static void VerifyTexSize(Traverse traverse, int expectedTexSize)
        {
            try
            {
                var texSizeField = traverse.Field("m_TexSize");
                if (texSizeField.FieldExists())
                {
                    var texSize = texSizeField.GetValue<int2>();
                    ModLog.Info(Tag, $"Post-reinit verification: m_TexSize={texSize}, expected={expectedTexSize}");
                    if (texSize.x != expectedTexSize)
                    {
                        ModLog.Warn(Tag, $"Water texture size mismatch! Got {texSize.x}x{texSize.y}, " +
                             $"expected {expectedTexSize}x{expectedTexSize}.");
                    }
                }
            }
            catch (Exception verifyEx)
            {
                ModLog.Warn(Tag, $"Post-reinit verification failed (non-fatal): {verifyEx.Message}");
            }
        }

        // ========================================================================
        // 资源清理工具方法
        // ========================================================================

        private static void DisposeQuadWaterBuffer(Traverse systemTraverse)
        {
            try
            {
                var field = systemTraverse.Field("m_Water");
                if (!field.FieldExists())
                {
                    ModLog.Warn(Tag, "Field 'm_Water' not found.");
                    return;
                }

                var bufferInstance = field.GetValue();
                if (bufferInstance != null)
                {
                    Traverse.Create(bufferInstance).Method("Dispose").GetValue();
#if DEBUG
                    ModLog.Debug(Tag, "Disposed old 'm_Water' (RenderTextures).");
#endif
                }
            }
            catch (Exception e)
            {
                ModLog.Warn(Tag, $"Failed to dispose m_Water. {e.Message}");
            }
        }

        private static WaterSystem.QuadWaterBuffer InitQuadWaterBuffer(int2 size)
        {
            // waterTextures / waterBackdropTextures：深度与水面传播锁 R32（16-bit 会截断迭代精度）
            // 下方 flow / seaPropagation 仍按原版用 R16 系格式，不要把這把 32-bit 鎖套過去
            GraphicsFormat targetFormat = GraphicsFormat.R32G32B32A32_SFloat;
            
            var buffer = new WaterSystem.QuadWaterBuffer();
            
            buffer.waterTextures = new UnityEngine.RenderTexture[2];
            buffer.waterTextures[0] = CreateRenderTexture("WaterRT0", size, targetFormat);
            buffer.waterTextures[1] = CreateRenderTexture("WaterRT1", size, targetFormat);
            // seaPropagationTexture 必须使用 R16_SFloat (原版格式)
            // 使用 R32_SFloat 会导致着色器按错误的数据布局采样，破坏海平面传播
            buffer.seaPropagationTexture = CreateRenderTexture("SeaPropagationTexture", size, GraphicsFormat.R16_SFloat);
            
            buffer.waterBackdropTextures = new UnityEngine.RenderTexture[2];
            buffer.waterBackdropTextures[0] = CreateRenderTexture("WaterBackdropRT0", size / 2, targetFormat);
            buffer.waterBackdropTextures[1] = CreateRenderTexture("WaterBackdropRT1", size / 2, targetFormat);
            
            buffer.downdScaledBackdropFlowTextures = new UnityEngine.RenderTexture[3];
            int2 size2 = new int2(buffer.waterBackdropTextures[0].width / 2, buffer.waterBackdropTextures[0].height / 2); 
            for (int i = 0; i < 3; i++)
            {
                buffer.downdScaledBackdropFlowTextures[i] = CreateRenderTexture($"BackdropFlowTextureDownScaled{i}", size2, GraphicsFormat.R16G16_SFloat);
            }
            buffer.maxHeightDownscaled = CreateRenderTexture("MaxHeightDownscaled", size / 2, GraphicsFormat.R16_SFloat);
            buffer.seaPropagationDownscaled = CreateRenderTexture("SeaPropagationDownscaled", size / 4, GraphicsFormat.R16G16B16A16_SFloat);
            
            buffer.downdScaledFlowTextures = new UnityEngine.RenderTexture[4];
            int2 flowSize = size;
            // 原版行为: downdScaledFlowTextures[2] 和 [3] 共享相同尺寸
            // 匹配 QuadWaterBuffer.Init() 的原始逻辑
            for (int j = 0; j < 4; j++)
            {
                flowSize /= 2;
                buffer.downdScaledFlowTextures[j] = CreateRenderTexture($"FlowTextureDownScaled{j}", flowSize, GraphicsFormat.R16G16B16A16_SFloat);
                if (j == 2)
                {
                    buffer.downdScaledFlowTextures[++j] = CreateRenderTexture($"FlowTextureDownScaled{j}", flowSize, GraphicsFormat.R16G16B16A16_SFloat);
                }
            }
            return buffer;
        }

        private static UnityEngine.RenderTexture CreateRenderTexture(string name, int2 size, GraphicsFormat format)
        {
            var renderTexture = new UnityEngine.RenderTexture(size.x, size.y, 0, format);
            renderTexture.name = name;
            renderTexture.hideFlags = UnityEngine.HideFlags.DontSave;
            renderTexture.enableRandomWrite = true;
            renderTexture.wrapMode = UnityEngine.TextureWrapMode.Clamp;
            renderTexture.filterMode = UnityEngine.FilterMode.Bilinear;
            renderTexture.Create();
            return renderTexture;
        }

        private static void DisposeHelper(object helperInstance)
        {
            if (helperInstance == null)
            {
                ModLog.Warn(Tag, "Helper instance is null, skipping.");
                return;
            }

            if (helperInstance is IDisposable disposable)
            {
#if DEBUG
                ModLog.Debug(Tag, $"Helper ({helperInstance.GetType().Name}) implements IDisposable. Disposing...");
#endif
                disposable.Dispose();
                return;
            }

            // 手动清理内部字段
#if DEBUG
            ModLog.Debug(Tag, $"Helper ({helperInstance.GetType().Name}) requires manual reflection dispose.");
#endif
            var t = Traverse.Create(helperInstance);
            DisposeNativeField(t, "m_ActiveCPU", "NativeArray");
            DisposeNativeField(t, "m_Active", "ComputeBuffer");
            DisposeNativeField(t, "m_CurrentActiveTilesIndices", "ComputeBuffer");
        }

        private static void DisposeNativeField(Traverse helperTraverse, string fieldName, string typeDesc)
        {
            try
            {
                var field = helperTraverse.Field(fieldName);
                if (!field.FieldExists()) return;

                var val = field.GetValue();
                if (val == null) return;

                if (val is IDisposable disposable)
                {
                    disposable.Dispose();
#if DEBUG
                    ModLog.Debug(Tag, $"Disposed {fieldName} ({typeDesc}) via IDisposable.");
#endif
                }
                else
                {
                    var method = val.GetType().GetMethod("Dispose", Type.EmptyTypes);
                    if (method != null)
                    {
                        method.Invoke(val, null);
#if DEBUG
                        ModLog.Debug(Tag, $"Disposed {fieldName} ({typeDesc}) via Reflection.");
#endif
                    }
                    else
                    {
                        ModLog.Warn(Tag, $"Could not find Dispose() on {fieldName}.");
                    }
                }
            }
            catch (Exception e)
            {
                ModLog.Error(Tag, $"Failed to dispose {fieldName}: {e.Message}");
            }
        }

    }

}
