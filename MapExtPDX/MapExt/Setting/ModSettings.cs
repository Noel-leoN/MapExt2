// Copyright (c) 2024 Noel2(Noel-leoN)
// Licensed under the MIT License.
// See LICENSE in the project root for full license information.
// When using this part of the code, please clearly credit MapExt2 and the author.

using System;
using System.Collections.Generic;
using System.Reflection;
using Colossal.IO.AssetDatabase;
using Game;
using Game.Modding;
using Game.SceneFlow;
using Game.Settings;
using Game.UI.Widgets;
using Unity.Entities;
using MapExtPDX.MapExt.Core;
using MapExtPDX.MapExt.Tools;

// 保持与Mod.cs同一命名空间
namespace MapExtPDX
{
    // Enum for our patch modes
    public enum PatchModeSetting
    {
        ModeA, // CoreValue = 4  // 57km (default)
        ModeB, // CoreValue = 2  // 28km
        ModeC, // CoreValue = 8  // 114km
        ModeD, // CoreValue = 3  // 43km
        None // Vanilla = 1
    }

    /// <summary>地形分辨率选项</summary>
    public enum TerrainResolutionSetting
    {
        Vanilla_4096, // 原版 4096×4096
        High_8192, // 高清 8192×8192
    }

    /// <summary>编辑器碰撞检测跳过选项</summary>
    public enum EditorCollisionSkipMode
    {
        Off, // 不干预
        TreesOnly, // 仅跳过树木
        AllObjects // 跳过所有对象
    }

    /// <summary>水纹理分辨率选项</summary>
    public enum WaterResolutionSetting
    {
        Vanilla_2048, // 原版 2048×2048
        Medium_1024, // 中等 1024×1024
        Low_512, // 低 512×512
        Ultra_256, // 极低 256×256 (最高性能)
    }

    /// <summary>水模拟质量选项</summary>
    public enum WaterSimQualitySetting
    {
        Vanilla_EveryFrame, // 原版：每帧模拟，开启背景水
        Reduced_NoBackdrop, // 降低：每帧模拟，关闭背景水
        Minimal_Every4Frames, // 极简：每四帧模拟，关闭背景水与水流模糊
        Paused_NoFlow, // 暂停：停止水流模拟

        // [SUSPENDED] 事件驱动自适应休眠（实现留在 PatchSet2WaterAdaptive.cs）。
        // 列舉值必須保留在末尾以免已存設定檔序號漂移；UI 已隱藏，運行時強制降級為 Vanilla。
        // 掛起原因：跨幀 WaterSimSpeed=0 與 Postfix 橫跳修復 / PauseFreeze 結構性衝突。
        Adaptive_EventDriven,
    }

    /// <summary>水纹理格式精度</summary>
    public enum WaterTextureFormatSetting
    {
        High_RGBA32F, // 原版高精度 32-bit
        Low_RGBA16F, // 降级低精度 16-bit (省一半显存)
    }

    /// <summary>雪模擬凍結模式</summary>
    public enum SnowSimFreezeSetting
    {
        Off,    // 原版：始終模擬（無溫度門檻，夏季亦全幅 dispatch）
        Auto,   // 自動：僅在明確無雪季節凍結，入冬前自動解凍（推薦）
        Always, // 始終凍結：最省，但降雪不積累、融雪不消退
    }

    //[FileLocation(nameof(MapExtPDX))]
    [FileLocation("ModsSettings/" + Mod.ModName + "/" + Mod.ModName)]
    [SettingsUITabOrder(kMapSizeModeTab, kMiscTab, kRentControlTab, kPerformanceToolTab, kUITab, kDebugTab)]
    // 首页：kCompanionGroup 置顶；kApplyModeGroup 显式列出，保证"兼容性与运行状态"排在"应用设置"之后
    [SettingsUIGroupOrder(kCompanionGroup, kMainModeGroup, kSaveConvertGroup, kResetGroup, kInfoGroup, kEcoGroup, kNoteGroup,
        kApplyModeGroup, kStatusGroup,
        kEcoSystemEnableGroup, kPathfindingGroup, kEcoBehaviorGroup,
        kTerrainWaterOptGroup, kTerrainPerfGroup,
        kLandValueFactorGroup, kRentFormulaGroup,
        kNoDogsGroup, kNoTrafficGroup, kEditorToolGroup, kInGameUIGroup, kDashboardSectionsGroup, kPopDiagGroup, kDebugGroup)]
    // kMainModeGroup 不显示组名：页签名“地图尺寸”与首项“地图尺寸模式”已说明内容，再显示组名会重复
    // kSaveConvertGroup 不显示组名：首项“地图扩展转换（实验性）”已说明，“禁用背景世界地图”也不算存档转换；省一行，首页不必滚动
    [SettingsUIShowGroupName(kResetGroup, kEcoGroup, kStatusGroup,
        kEcoSystemEnableGroup, kPathfindingGroup, kEcoBehaviorGroup,
        kTerrainWaterOptGroup, kTerrainPerfGroup,
        kLandValueFactorGroup, kRentFormulaGroup,
        kNoDogsGroup, kNoTrafficGroup, kEditorToolGroup, kInGameUIGroup, kDashboardSectionsGroup, kPopDiagGroup, kDebugGroup)]
    public class ModSettings : ModSetting
    {
        private const string Tag = nameof(ModSettings);

        // === Tab 常量 ===
        public const string kMapSizeModeTab = "MapSize Mode";
        public const string kPerformanceToolTab = "PerformanceTool";
        public const string kMiscTab = "EconomyEX";
        public const string kRentControlTab = "Rent Control";
        public const string kUITab = "UI";
        public const string kDebugTab = "Debug";

        // === Group 常量 ===
        // -- 首页 Tab --
        public const string kCompanionGroup = "Companion";
        public const string kMainModeGroup = "MainMode";
        public const string kApplyModeGroup = "ApplyMode";
        public const string kInfoGroup = "GameInfo";
        public const string kEcoGroup = "EconomyOverhaul";
        public const string kNoteGroup = "Warning";
        public const string kSaveConvertGroup = "SaveConvert";
        public const string kResetGroup = "Reset";
        public const string kStatusGroup = "Status";

        // -- EconomyEX Tab --
        public const string kEcoSystemEnableGroup = "EcoSystemEnable";
        public const string kPathfindingGroup = "Pathfinding";
        public const string kEcoBehaviorGroup = "EcoBehavior";

        // -- Rent Control Tab --
        public const string kLandValueFactorGroup = "LandValueFactor";
        public const string kRentFormulaGroup = "RentFormula";

        // -- Perf. Tools Tab --
        public const string kTerrainWaterOptGroup = "TerrainWaterOpt";
        public const string kTerrainPerfGroup = "TerrainPerf";
        public const string kNoDogsGroup = "NoDogs";
        public const string kNoTrafficGroup = "NoTraffic";
        public const string kEditorToolGroup = "EditorTool";

        // -- UI Tab --
        public const string kInGameUIGroup = "InGameUI";
        public const string kDashboardSectionsGroup = "DashboardSections";

        // -- Developer Tab --
        public const string kPopDiagGroup = "PopDiag";
        public const string kDebugGroup = "Debug";

        public string DisplayedMapSize { get; set; } = "N/A"; // 用于显示 playableArea
        public string DisplayedTerrainSystemValue { get; set; } = "N/A"; // 用于显示 TerrainSystem 的值
        public string DisplayedWaterSystemValue { get; set; } = "N/A"; // 用于显示 WaterSystem 的值
        public string DisplayedCellMapSystemValue { get; set; } = "N/A"; // 用于显示泛型系统的值
        public string DetectedSaveCoreValue { get; set; } = "N/A"; // 用于显示从存档检测到的CoreValue

        // 构造函数
        public ModSettings(IMod mod) : base(mod)
        {
            // Set default values for any new settings if they are not already persisted
            SetDefaults();
        }

        // --- 控制设置页面的可见性 ---
        //  Returns true (hide) when NOT in the main menu.
        public bool IsNotInMainMenu => GameManager.instance.gameMode != GameMode.MainMenu;

        public bool IsInMainMenu => GameManager.instance.gameMode == GameMode.MainMenu;

        // === 地图尺寸模式 ===

        #region MapSize Mode

        [SettingsUISection(kMapSizeModeTab, kMainModeGroup)]
        [SettingsUIDropdown(typeof(ModSettings),
            nameof(GetPatchModeDropdownItems))] // Use this for enums if want custom display names
        [SettingsUIHideByCondition(typeof(ModSettings), nameof(IsNotInMainMenu))]
        public PatchModeSetting PatchModeChoice { get; set; } // = PatchModeSetting.ModeA; // Default to ModeA

        // 在游戏内显示状态信息 (当前生效模式的地图边长，单位米)
        [SettingsUISection(kMapSizeModeTab, kMainModeGroup)]
        public string ModSettingCoreValue => (PatchManager.CurrentCoreValue * 14336).ToString();

        /// <summary>
        /// 保存所选的地图尺寸模式，并提示完全重启。
        /// <para>模式只在启动时应用一次：模式补丁、CellMap 替换系统与 Burst Job 置换都在 OnLoad 时按模式决定，
        /// 运行中切换会让它们分属不同模式，所以不再热切换。</para>
        /// </summary>
        [SettingsUISection(kMapSizeModeTab, kApplyModeGroup)]
        [SettingsUIButton]
        [SettingsUIHideByCondition(typeof(ModSettings), nameof(IsNotInMainMenu))]
        public bool ApplyPatchChanges
        {
            set
            {
                // 下拉框改动时设定页已自动保存；这里再存一次，确保选择退出游戏前一定落盘
                ApplyAndSave();
                ModLog.Info(Tag, $"Apply 点击：地图尺寸模式已保存为 {PatchModeChoice}，本会话仍为 {PatchManager.CurrentMode}");
                ModeRestartPrompt.Show(PatchModeChoice);
            }
        }

        /// <summary>
        /// 推荐配套工具 MapExTools 的一行说明，置顶于首页最上方（使用普通只读 ValueField 以保持上下居中对齐，并支持悬停显示右侧简介）。
        /// 只读计算属性，不写入设定文件。
        /// </summary>
        [SettingsUISection(kMapSizeModeTab, kCompanionGroup)]
        public string CompanionToolTip => string.Empty;

        #endregion

        // === 地形-水体优化 (Beta) ===

        #region Terrain-Water Optimization

        /// <summary>
        /// 地形 StructuredBuffer 首帧预扩容。
        /// 根据地图倍率预分配更大的 GPU Buffer，避免运行时动态扩容卡顿。
        /// </summary>
        [SettingsUISection(kPerformanceToolTab, kTerrainWaterOptGroup)]
        public bool TerrainBufferPrealloc { get; set; } = true;

        // === 建筑裁剪降频（已移除）===
        // 对应的两个补丁类从未注册，这项优化从未生效，相关死代码已删除；如需重新引入须另行设计与实测。
        // 属性与设定文件键保留（避免旧 .coc 反序列化报未知键），UI 隐藏，任何代码都不再读取。
        [SettingsUIHidden]
        public bool TerrainCullThrottle { get; set; } = true;

        /// <summary>
        /// 远距级联降频更新。
        /// 远距地形级联每 4 帧更新一次，降低 GPU 开销。
        /// ⚠ 可能导致镜头移动时远景地形短暂错位。
        /// </summary>
        [SettingsUISection(kPerformanceToolTab, kTerrainWaterOptGroup)]
        public bool TerrainCascadeThrottle { get; set; } = false;

        /// <summary>
        /// 背景地形降採樣事件化。
        /// 原版每幀無條件對 cascade 做一次降採樣 dispatch，
        /// 但其輸出只在 cascade 被重繪時才會改變——相機靜止時逐幀結果相同。
        /// 改為僅在 RenderCascades 實際執行過後才降採樣。
        /// 僅對有背景世界地圖（world backdrop）的存檔有效。
        /// </summary>
        [SettingsUISection(kPerformanceToolTab, kTerrainWaterOptGroup)]
        public bool TerrainDownsampleThrottle { get; set; } = false;

        // ==========================================
        // 分辨率设置 (部分已隐藏)
        // ==========================================
        // 地形分辨率: 8192 与水模拟级联不兼容，当前仅 4096 可用
        // 水纹理分辨率: Compute Shader 存在纹理尺寸隐式依赖，当前仅 2048 可用
        // 待自定义 Compute Shader 实现后恢复 UI
        [SettingsUIHidden] public TerrainResolutionSetting TerrainResolution { get; set; }

        [SettingsUIHidden] public WaterResolutionSetting WaterResolution { get; set; }

        private WaterSimQualitySetting m_waterSimQuality = WaterSimQualitySetting.Vanilla_EveryFrame;

        [SettingsUISection(kPerformanceToolTab, kTerrainWaterOptGroup)]
        [SettingsUIDropdown(typeof(ModSettings), nameof(GetWaterSimQualityItems))]
        public WaterSimQualitySetting WaterSimQuality
        {
            get
            {
                // 反序列化可能直接寫入掛起的 Adaptive 值：讀取時落回 Vanilla 並持久化乾淨值
                if (m_waterSimQuality == WaterSimQualitySetting.Adaptive_EventDriven)
                    m_waterSimQuality = WaterSimQualitySetting.Vanilla_EveryFrame;
                return m_waterSimQuality;
            }
            set
            {
                // Adaptive 已硬掛起：拒絕寫入並落回 Vanilla
                var sanitized = MapExt.Core.ResolutionManager.SanitizeWaterSimQuality(value);
                if (m_waterSimQuality != sanitized)
                {
                    m_waterSimQuality = sanitized;
                    MapExt.Core.ResolutionManager.UpdateWaterSimQuality(sanitized);
                }
            }
        }

        // 16-bit 格式已被禁用，因为损失精度会导致流水无法蔓延
        [SettingsUIHidden] public WaterTextureFormatSetting WaterTextureFormat { get; set; }

        // === 水 Async Compute（已硬掛起）===
        // 原設計讓水模擬走獨立 Compute 佇列，與圖形管線在 GPU 上並行。
        // 掛起原因（兩個獨立缺陷，與顯示卡／驅動無關，詳見 ResolutionManager.WaterAsyncCompute）：
        //   ① DoTextureClear 的 SetRenderTarget/ClearRenderTarget 是圖形指令，async 佇列拒收，
        //      海水傳播紋理清除靜默失效 → 地形筆刷／改海平面時出現水位與海岸邊界錯誤；
        //   ② 水紋理的三個跨佇列同幀消費點無任何 GraphicsFence，是確定性 race。
        // 屬性與設定檔鍵保留（避免舊 .coc 反序列化噴未知鍵），UI 隱藏，getter 恆 false；
        // setter 保留以吸收殘留 true 並記一次警告。
        [SettingsUIHidden]
        public bool WaterAsyncCompute
        {
            get => false;
            set => MapExt.Core.ResolutionManager.UpdateWaterAsyncCompute(value);
        }

        // === 暫停凍結水模擬 ===
        // 遊戲暫停時原版仍每渲染幀空轉整條水模擬 GPU 管線（timestep=0 物理不推進）。
        // 凍結近零風險（水面流動動畫由 shader time 驅動），預設開啟；地形變更期間自動讓行。
        private bool m_waterPauseFreeze = true;

        [SettingsUISection(kPerformanceToolTab, kTerrainWaterOptGroup)]
        public bool WaterPauseFreeze
        {
            get => m_waterPauseFreeze;
            set
            {
                if (m_waterPauseFreeze != value)
                {
                    m_waterPauseFreeze = value;
                    MapExt.Core.ResolutionManager.UpdateWaterPauseFreeze(value);
                }
            }
        }

        // === 凍結雪模擬 ===
        // 雪深模擬每 4 個模擬幀對 1024² 紋理全幅 dispatch 且無溫度門檻（夏季照常執行）。
        // Auto 檔僅在明確無雪季節凍結（入冬前自動解凍），理論上無可見副作用，
        // 但尚未經遊戲內實測，故暫維持預設關閉（與 SetDefaults 保持一致）。
        private SnowSimFreezeSetting m_snowSimFreeze = SnowSimFreezeSetting.Off;

        [SettingsUISection(kPerformanceToolTab, kTerrainWaterOptGroup)]
        [SettingsUIDropdown(typeof(ModSettings), nameof(GetSnowSimFreezeItems))]
        public SnowSimFreezeSetting SnowSimFreeze
        {
            get => m_snowSimFreeze;
            set
            {
                if (m_snowSimFreeze != value)
                {
                    m_snowSimFreeze = value;
                    MapExt.Core.ResolutionManager.UpdateSnowSimFreeze(value);
                }
            }
        }

        // 分辨率选项隐藏后，VRAM 估算也无需显示
        [SettingsUIHidden]
        public string VRAMEstimate => $"Est. VRAM: {MapExt.Core.ResolutionManager.GetVRAMEstimate()}";

        #endregion

        // === 经济系统总开关 ===

        #region Economy Overhaul

        [SettingsUISection(kMapSizeModeTab, kEcoGroup)]
        [SettingsUIHideByCondition(typeof(ModSettings), nameof(IsNotInMainMenu))]
        public bool isEnableEconomyFix { get; set; } = true;

        public bool IsEconomyFixDisabled => !isEnableEconomyFix;

        [SettingsUISection(kMapSizeModeTab, kNoteGroup)]
        [SettingsUIHideByCondition(typeof(ModSettings), nameof(IsNotInMainMenu))]
        public string ModeChangeWarningMessage => "";

        #endregion

        // 选项可用性（用于隐藏/禁用未开放项）
        public bool IsPatchUnAvailable => true;

        // === EconomyEX Tab - 经济子系统启用开关 ===

        #region Economy System Toggles

        [SettingsUISection(kMiscTab, kEcoSystemEnableGroup)]
        [SettingsUIDisableByCondition(typeof(ModSettings), nameof(IsEconomyFixDisabled))]
        [SettingsUIHideByCondition(typeof(ModSettings), nameof(IsNotInMainMenu))]
        public bool EnableDemandEcoSystem { get; set; } = true;

        [SettingsUISection(kMiscTab, kEcoSystemEnableGroup)]
        [SettingsUIDisableByCondition(typeof(ModSettings), nameof(IsEconomyFixDisabled))]
        [SettingsUIHideByCondition(typeof(ModSettings), nameof(IsNotInMainMenu))]
        public bool EnableJobSearchEcoSystem { get; set; } = true;

        [SettingsUISection(kMiscTab, kEcoSystemEnableGroup)]
        [SettingsUIDisableByCondition(typeof(ModSettings), nameof(IsEconomyFixDisabled))]
        [SettingsUIHideByCondition(typeof(ModSettings), nameof(IsNotInMainMenu))]
        public bool EnableHouseholdPropertyEcoSystem { get; set; } = true;

        [SettingsUISection(kMiscTab, kEcoSystemEnableGroup)]
        [SettingsUIDisableByCondition(typeof(ModSettings), nameof(IsEconomyFixDisabled))]
        [SettingsUIHideByCondition(typeof(ModSettings), nameof(IsNotInMainMenu))]
        public bool EnableResourceBuyerEcoSystem { get; set; } = true;

        [SettingsUISection(kMiscTab, kEcoSystemEnableGroup)]
        [SettingsUIDisableByCondition(typeof(ModSettings), nameof(IsEconomyFixDisabled))]
        [SettingsUIHideByCondition(typeof(ModSettings), nameof(IsNotInMainMenu))]
        public bool EnableResidentAIEcoSystem { get; set; } = true;

        [SettingsUISection(kMiscTab, kEcoSystemEnableGroup)]
        [SettingsUIDisableByCondition(typeof(ModSettings), nameof(IsEconomyFixDisabled))]
        [SettingsUIHideByCondition(typeof(ModSettings), nameof(IsNotInMainMenu))]
        public bool EnableDownstreamAIEcoSystem { get; set; } = true;

        [SettingsUISection(kMiscTab, kEcoSystemEnableGroup)]
        [SettingsUIButton]
        [SettingsUIConfirmation]
        public bool ResetEcoSystemToggles
        {
            set
            {
                EnableDemandEcoSystem = true;
                EnableJobSearchEcoSystem = true;
                EnableHouseholdPropertyEcoSystem = true;
                EnableResourceBuyerEcoSystem = true;
                EnableResidentAIEcoSystem = true;
                EnableDownstreamAIEcoSystem = true;
            }
        }

        #endregion

        // === EconomyEX Tab - 寻路优化参数 ===

        #region Pathfinding Parameters

        [SettingsUISection(kMiscTab, kPathfindingGroup)]
        [SettingsUISlider(min = 1000f, max = 200000f, step = 1000f, scalarMultiplier = 1f,
            unit = Game.UI.Unit.kFloatSingleFraction)]
        public float ShoppingMaxCost { get; set; } = 8000f;

        [SettingsUISection(kMiscTab, kPathfindingGroup)]
        [SettingsUISlider(min = 1000f, max = 200000f, step = 1000f, scalarMultiplier = 1f,
            unit = Game.UI.Unit.kFloatSingleFraction)]
        public float CompanyShoppingMaxCost { get; set; } = 200000f;

        [SettingsUISection(kMiscTab, kPathfindingGroup)]
        [SettingsUISlider(min = 1000f, max = 200000f, step = 1000f, scalarMultiplier = 1f,
            unit = Game.UI.Unit.kFloatSingleFraction)]
        public float LeisureMaxCost { get; set; } = 12000f;

        [SettingsUISection(kMiscTab, kPathfindingGroup)]
        [SettingsUISlider(min = 1000f, max = 200000f, step = 500f, scalarMultiplier = 1f,
            unit = Game.UI.Unit.kFloatSingleFraction)]
        public float EmergencyMaxCost { get; set; } = 17000f;

        [SettingsUISection(kMiscTab, kPathfindingGroup)]
        [SettingsUISlider(min = 17000f, max = 200000f, step = 1000f, scalarMultiplier = 1f,
            unit = Game.UI.Unit.kFloatSingleFraction)]
        public float FindJobMaxCost { get; set; } = 200000f;



        [SettingsUISection(kMiscTab, kPathfindingGroup)]
        [SettingsUISlider(min = 17000f, max = 200000f, step = 1000f, scalarMultiplier = 1f,
            unit = Game.UI.Unit.kFloatSingleFraction)]
        public float FindHomeMaxCost { get; set; } = 200000f;

        [SettingsUISection(kMiscTab, kPathfindingGroup)]
        [SettingsUISlider(min = 1000f, max = 200000f, step = 1000f, scalarMultiplier = 1f,
            unit = Game.UI.Unit.kFloatSingleFraction)]
        public float FindSchoolElementaryMaxCost { get; set; } = 10000f;

        [SettingsUISection(kMiscTab, kPathfindingGroup)]
        [SettingsUISlider(min = 1000f, max = 200000f, step = 1000f, scalarMultiplier = 1f,
            unit = Game.UI.Unit.kFloatSingleFraction)]
        public float FindSchoolHighSchoolMaxCost { get; set; } = 17000f;

        [SettingsUISection(kMiscTab, kPathfindingGroup)]
        [SettingsUISlider(min = 1000f, max = 200000f, step = 1000f, scalarMultiplier = 1f,
            unit = Game.UI.Unit.kFloatSingleFraction)]
        public float FindSchoolCollegeMaxCost { get; set; } = 50000f;

        [SettingsUISection(kMiscTab, kPathfindingGroup)]
        [SettingsUISlider(min = 1000f, max = 200000f, step = 1000f, scalarMultiplier = 1f,
            unit = Game.UI.Unit.kFloatSingleFraction)]
        public float FindSchoolUniversityMaxCost { get; set; } = 100000f;

        [SettingsUISection(kMiscTab, kPathfindingGroup)]
        [SettingsUIButton]
        [SettingsUIConfirmation]
        public bool ResetPathfinding
        {
            set
            {
                ShoppingMaxCost = 8000f;
                CompanyShoppingMaxCost = 200000f;
                LeisureMaxCost = 12000f;
                EmergencyMaxCost = 17000f;
                FindJobMaxCost = 200000f;
                FindHomeMaxCost = 200000f;
                FindSchoolElementaryMaxCost = 10000f;
                FindSchoolHighSchoolMaxCost = 17000f;
                FindSchoolCollegeMaxCost = 50000f;
                FindSchoolUniversityMaxCost = 100000f;
            }
        }

        #endregion

        // === EconomyEX Tab - 经济行为与吞吐量参数 ===

        #region Economy Behavior & Throughput

        /// <summary>
        /// 每次 B1 系统更新最多创建的求职者实体数量
        /// </summary>
        [SettingsUISection(kMiscTab, kEcoBehaviorGroup)]
        [SettingsUISlider(min = 200, max = 5000, step = 100, scalarMultiplier = 1, unit = Game.UI.Unit.kInteger)]
        public int JobSeekerCap { get; set; } = 1000;

        /// <summary>
        /// 每次 B2 系统更新最多处理的寻路请求数量
        /// </summary>
        [SettingsUISection(kMiscTab, kEcoBehaviorGroup)]
        [SettingsUISlider(min = 500, max = 10000, step = 500, scalarMultiplier = 1, unit = Game.UI.Unit.kInteger)]
        public int PathfindRequestCap { get; set; } = 4000;

        /// <summary>
        /// 购物概率人口压制系数。值越大，人口越多时购物概率衰减越快。
        /// 原版硬编码 0.0004f；CS2 1.7.0f 暂未生效，隐藏游戏内滑块并保留键以兼容既有 .coc。
        /// </summary>
        [SettingsUIHidden]
        [SettingsUISection(kMiscTab, kEcoBehaviorGroup)]
        [SettingsUISlider(min = 1, max = 20, step = 1, scalarMultiplier = 10000, unit = Game.UI.Unit.kInteger)]
        public float ShoppingTrafficReduction { get; set; } = 0.0004f;

        /// <summary>
        /// 家庭单次购物量倍率（1.7.0f 起消耗已按更新间隔补偿，1.0 即原版单次购买量）。
        /// 调高会让部分家庭单次买得更多、购物次数更少，但店铺库存门槛（需求的一半）同步提高，过高会导致找不到货够的店；
        /// 游戏中实时生效。默认值暂保持 3.5f，待 Phase 3 实测后定案。
        /// </summary>
        [SettingsUISection(kMiscTab, kEcoBehaviorGroup)]
        [SettingsUISlider(min = 1.0f, max = 8.0f, step = 0.5f, scalarMultiplier = 1f,
            unit = Game.UI.Unit.kFloatSingleFraction)]
        public float HouseholdResourceDemandMultiplier { get; set; } = 3.5f;

        /// <summary>
        /// 每帧处理的常规搬家家庭数上限（已有住房但想搬家的家庭）。
        /// 原版硬编码 128。
        /// </summary>
        [SettingsUISection(kMiscTab, kEcoBehaviorGroup)]
        [SettingsUISlider(min = 32, max = 512, step = 16, scalarMultiplier = 1, unit = Game.UI.Unit.kInteger)]
        public int HomeSeekerCap { get; set; } = 128;

        /// <summary>
        /// 每帧处理的流浪家庭找房数上限（无家可归家庭）。
        /// 原版硬编码 1280。
        /// </summary>
        [SettingsUISection(kMiscTab, kEcoBehaviorGroup)]
        [SettingsUISlider(min = 128, max = 5120, step = 128, scalarMultiplier = 1, unit = Game.UI.Unit.kInteger)]
        public int HomelessSeekerCap { get; set; } = 1280;

        /// <summary>
        /// 企业采购寻路（ResourceSeller）每个请求按 chunk 收集的合格候选供应商上限。
        /// 每个 chunk 凑满即跳出该 chunk 的实体遍历（Early Exit），减少单 chunk 内后续评估；所有 chunk 仍会遍历。
        /// 值越小性能越好但可能错过较优货源；值越大越贴近原版全局最优但开销越高。
        /// 稀缺资源自带保护：合格候选稀少时不会触发提前跳出，自然遍历完全部实体。默认 8。
        /// </summary>
        [SettingsUISection(kMiscTab, kEcoBehaviorGroup)]
        [SettingsUISlider(min = 3, max = 20, step = 1, scalarMultiplier = 1, unit = Game.UI.Unit.kInteger)]
        public int ResourceSellerCandidateCap { get; set; } = 8;

        /// <summary>
        /// 休闲寻路（Leisure）每个请求按 chunk 收集的合格休闲设施候选上限。
        /// 每个 chunk 凑满即跳出该 chunk 的实体遍历（Early Exit），减少单 chunk 内后续评估；所有 chunk 仍会遍历。
        /// 多数候选 cost=0，A* 端以实际路径距离排序，提前退出几乎无质量损失；
        /// 稀缺设施自带保护：合格候选稀少时不会触发提前跳出，自然遍历完全部实体。默认 6。
        /// CS2 1.7.0f 休闲暂退原版引擎，隐藏游戏内滑块并保留键以兼容既有 .coc。
        /// </summary>
        [SettingsUIHidden]
        [SettingsUISection(kMiscTab, kEcoBehaviorGroup)]
        [SettingsUISlider(min = 3, max = 15, step = 1, scalarMultiplier = 1, unit = Game.UI.Unit.kInteger)]
        public int LeisureCandidateCap { get; set; } = 6;

        /// <summary>
        /// 家庭找房（FindHome）每户每次评估按 chunk 收集的合格候选房屋上限。
        /// 每个 chunk 凑满即跳出该 chunk 的实体遍历（Early Exit），所有 chunk 仍会遍历。与采购/休闲不同：找房候选的 cost 是 GetPropertyScore
        /// （房屋质量综合评分，非同质 cost=0），故本 cap 直接影响“居住质量匹配度”——
        /// 值越小性能越好，但家庭越可能住进次优房（仍付得起、可接受，但评分较低），极端偏低时可能加剧搬家频率；
        /// 值越大越贴近全局最优匹配，但每户扫描开销（含最重的 GetPropertyScore 打分）越高。
        /// 稀缺保护：合格房源稀少时不会触发提前跳出，自然遍历完全部实体。默认 5（本 Mod 先前硬编码默认值，零行为变化）。
        /// </summary>
        [SettingsUISection(kMiscTab, kEcoBehaviorGroup)]
        [SettingsUISlider(min = 3, max = 15, step = 1, scalarMultiplier = 1, unit = Game.UI.Unit.kInteger)]
        public int FindHomeCandidateCap { get; set; } = 5;

        [SettingsUISection(kMiscTab, kEcoBehaviorGroup)]
        [SettingsUIButton]
        [SettingsUIConfirmation]
        public bool ResetEcoBehavior
        {
            set
            {
                JobSeekerCap = 1000;
                PathfindRequestCap = 4000;
                ShoppingTrafficReduction = 0.0004f;
                HouseholdResourceDemandMultiplier = 3.5f;
                HomeSeekerCap = 128;
                HomelessSeekerCap = 1280;
                ResourceSellerCandidateCap = 8;
                LeisureCandidateCap = 6;
                FindHomeCandidateCap = 5;
            }
        }

        #endregion

        // === Rent Control Tab ===

        #region Rent Control

        // --- 地价因子组 ---

        /// <summary>
        /// 环境地价影响系数（百分比）。
        /// 控制环境因子（地形吸引力、电信覆盖、污染等）对道路 Edge 地价与网格背景地价的传递比例。
        /// 本 Mod 在全模式（含原版尺寸）生效，1.7.0f 起网格地价同时参与公园叠加区维护费；
        /// 0% 仍保留基线与服务上限（不等效于原版公式），100% = 环境因子完全传递。
        /// </summary>
        [SettingsUISection(kRentControlTab, kLandValueFactorGroup)]
        [SettingsUISlider(min = 0, max = 100, step = 5, scalarMultiplier = 1, unit = Game.UI.Unit.kPercentage)]
        public int LandValueEnvironmentEffect { get; set; } = 40;

        /// <summary>
        /// 服务加成上限乘数（百分比）。
        /// 控制服务覆盖（医疗、警务、教育、交通）对 Edge 地价加成的上限缩放。
        /// 100% = Mod 默认上限，50% = 上限减半（降低服务密集区的地价溢价）。
        /// </summary>
        [SettingsUISection(kRentControlTab, kLandValueFactorGroup)]
        [SettingsUISlider(min = 0, max = 200, step = 10, scalarMultiplier = 1, unit = Game.UI.Unit.kPercentage)]
        public int ServiceBonusCapMultiplier { get; set; } = 100;

        // --- 租金公式组 ---

        /// <summary>住宅租金总乘数（百分比）</summary>
        [SettingsUISection(kRentControlTab, kRentFormulaGroup)]
        [SettingsUISlider(min = 0, max = 200, step = 5, scalarMultiplier = 1, unit = Game.UI.Unit.kPercentage)]
        public int RentMultiplierResidential { get; set; } = 100;

        /// <summary>商业租金总乘数（百分比）</summary>
        [SettingsUISection(kRentControlTab, kRentFormulaGroup)]
        [SettingsUISlider(min = 0, max = 200, step = 5, scalarMultiplier = 1, unit = Game.UI.Unit.kPercentage)]
        public int RentMultiplierCommercial { get; set; } = 100;

        /// <summary>工业租金总乘数（百分比）</summary>
        [SettingsUISection(kRentControlTab, kRentFormulaGroup)]
        [SettingsUISlider(min = 0, max = 200, step = 5, scalarMultiplier = 1, unit = Game.UI.Unit.kPercentage)]
        public int RentMultiplierIndustrial { get; set; } = 100;

        /// <summary>住宅地价贡献系数（百分比）</summary>
        [SettingsUISection(kRentControlTab, kRentFormulaGroup)]
        [SettingsUISlider(min = 0, max = 200, step = 5, scalarMultiplier = 1, unit = Game.UI.Unit.kPercentage)]
        public int LandValueFactorResidential { get; set; } = 100;

        /// <summary>商业地价贡献系数（百分比）</summary>
        [SettingsUISection(kRentControlTab, kRentFormulaGroup)]
        [SettingsUISlider(min = 0, max = 200, step = 5, scalarMultiplier = 1, unit = Game.UI.Unit.kPercentage)]
        public int LandValueFactorCommercial { get; set; } = 100;

        /// <summary>工业地价贡献系数（百分比）</summary>
        [SettingsUISection(kRentControlTab, kRentFormulaGroup)]
        [SettingsUISlider(min = 0, max = 200, step = 5, scalarMultiplier = 1, unit = Game.UI.Unit.kPercentage)]
        public int LandValueFactorIndustrial { get; set; } = 100;

        /// <summary>住宅等级贡献系数（百分比）</summary>
        [SettingsUISection(kRentControlTab, kRentFormulaGroup)]
        [SettingsUISlider(min = 0, max = 200, step = 5, scalarMultiplier = 1, unit = Game.UI.Unit.kPercentage)]
        public int LevelFactorResidential { get; set; } = 100;

        /// <summary>商业等级贡献系数（百分比）</summary>
        [SettingsUISection(kRentControlTab, kRentFormulaGroup)]
        [SettingsUISlider(min = 0, max = 200, step = 5, scalarMultiplier = 1, unit = Game.UI.Unit.kPercentage)]
        public int LevelFactorCommercial { get; set; } = 100;

        /// <summary>工业等级贡献系数（百分比）</summary>
        [SettingsUISection(kRentControlTab, kRentFormulaGroup)]
        [SettingsUISlider(min = 0, max = 200, step = 5, scalarMultiplier = 1, unit = Game.UI.Unit.kPercentage)]
        public int LevelFactorIndustrial { get; set; } = 100;

        [SettingsUISection(kRentControlTab, kRentFormulaGroup)]
        [SettingsUIButton]
        [SettingsUIConfirmation]
        public bool ResetRentControl
        {
            set
            {
                LandValueEnvironmentEffect = 40;
                ServiceBonusCapMultiplier = 100;
                RentMultiplierResidential = 100;
                RentMultiplierCommercial = 100;
                RentMultiplierIndustrial = 100;
                LandValueFactorResidential = 100;
                LandValueFactorCommercial = 100;
                LandValueFactorIndustrial = 100;
                LevelFactorResidential = 100;
                LevelFactorCommercial = 100;
                LevelFactorIndustrial = 100;
            }
        }

        #endregion

        // === 地形性能优化（性能工具 Tab） ===

        #region TerrainPerf

        // DisableWorldBackdrop 已移至 kMapSizeModeTab / kSaveConvertGroup

        #endregion

        // === 存档转换实验性功能 ===

        #region SaveConvert

        private bool m_EnableVanillaConversion = false;

        /// <summary>
        /// ⚠ 高度实验性功能：启用存档与地图扩展转换（涵盖原版 14km / None 存档转换到当前扩展模式、用原版地图开新城以及 28km→57km 存档扩展）。
        ///
        /// <para>與 <see cref="DisableWorldBackdrop"/> 互斥，互斥由 UI 層的
        /// <c>DisableByCondition</c> 保證（對方開啟時本項變灰不可點），setter 不再改寫對方欄位。
        /// 舊作法是在 setter 裡靜默清除對方，但 CS2 的 OptionsUI 對每個 widget 獨立綁定、
        /// 不會刷新另一個 checkbox 的顯示——結果是畫面上兩個都勾著、實際只有後勾的那個生效，
        /// 使用者無從察覺就把「UI 說有、實際沒有」的狀態存進了 .coc。</para>
        /// </summary>
        [SettingsUISection(kMapSizeModeTab, kSaveConvertGroup)]
        [SettingsUIHideByCondition(typeof(ModSettings), nameof(IsNotInMainMenu))]
        [SettingsUIDisableByCondition(typeof(ModSettings), nameof(IsVanillaConversionLocked))]
        public bool EnableVanillaConversion
        {
            get => m_EnableVanillaConversion;
            set
            {
                // 診斷（排查設定回退）：本屬性有兩個寫入來源，靠時間戳與前後文分辨——
                //   ① .coc 反序列化：出現在 Mod.OnLoad 的「SaveConvert 載入值」那行之前；
                //   ② 使用者在 OptionUI 勾選：AutomaticSettings 的 ToggleField setter。
                if (m_EnableVanillaConversion != value)
                {
                    ModLog.Swap(Tag, $"EnableVanillaConversion: {m_EnableVanillaConversion} → {value}");
                }

                m_EnableVanillaConversion = value;

                // 只在設定載入完畢後才探測：建構子的 SetDefaults 與 .coc 反序列化都會走這裡，
                // 那兩個時點其它 Mod 的設定實例還沒建立，探測結果無意義且會佔掉一次性配額。
                if (s_settingsLoaded) ProbeSaveTargetCollision();
            }
        }

        private bool m_DisableWorldBackdrop = false;

        /// <summary>
        /// 禁用已有存档中的背景世界地图（Backdrop）。
        /// 與 <see cref="EnableVanillaConversion"/> 互斥，機制見該屬性說明。
        /// </summary>
        [SettingsUISection(kMapSizeModeTab, kSaveConvertGroup)]
        [SettingsUIHideByCondition(typeof(ModSettings), nameof(IsNotInMainMenu))]
        [SettingsUIDisableByCondition(typeof(ModSettings), nameof(IsWorldBackdropLocked))]
        public bool DisableWorldBackdrop
        {
            get => m_DisableWorldBackdrop;
            set
            {
                if (m_DisableWorldBackdrop != value)
                {
                    ModLog.Swap(Tag, $"DisableWorldBackdrop: {m_DisableWorldBackdrop} → {value}");
                }

                m_DisableWorldBackdrop = value;
            }
        }

        /// <summary>
        /// UI 互斥條件：對方已開啟、<b>而自己未開啟</b>時鎖定本項。
        ///
        /// <para>條件刻意帶上「自己未開啟」這一半：若設定檔被外部工具改成兩者皆 true，
        /// 只判斷對方的話會讓兩個 checkbox 同時變灰而無解；帶上這一半則兩項都保持可點，
        /// 使用者關掉任一個即可解開。正常的三種組合行為不受影響。</para>
        /// </summary>
        public bool IsVanillaConversionLocked => m_DisableWorldBackdrop && !m_EnableVanillaConversion;

        /// <inheritdoc cref="IsVanillaConversionLocked"/>
        public bool IsWorldBackdropLocked => m_EnableVanillaConversion && !m_DisableWorldBackdrop;

        /// <summary>
        /// 载入后的互斥归一化。setter 不再互相清除，正常路径不会产生 (true, true)，
        /// 但手动编辑过的 .coc 或外部配置备份/还原工具（在 Mod <c>OnLoad</c> 之后回写 .coc）
        /// 可能写入这种互斥组合。此时保留地图扩展转换（用户主动发起的一次性流程），
        /// 关闭停用背景世界地图以让路。
        /// </summary>
        internal void NormalizeSaveConvertExclusion()
        {
            if (!m_EnableVanillaConversion || !m_DisableWorldBackdrop) return;

            ModLog.Warn(Tag,
                "配置文件中「地图扩展转换」与「停用背景世界地图」同时开启（互斥组合），" +
                "已关闭后者以保留转换流程");
            m_DisableWorldBackdrop = false;
        }

        // === 即時保存目標撞名探測（診斷用） ===

        private static bool s_saveTargetProbed;

        /// <summary>
        /// 由 <c>Mod.OnLoad</c> 在 <c>LoadSettings</c> 之後置位，用來區分
        /// 「反序列化寫入」與「使用者在 OptionUI 操作」兩類 setter 呼叫。
        /// </summary>
        internal static bool s_settingsLoaded;

        /// <summary>
        /// 探测进程内是否有多个 Mod 的设置类共用同一个短类名。
        ///
        /// <para><b>原因</b>：原版 <c>Setting.ApplyAndSave()</c>（OptionsUI 每次变更都会调用）
        /// 走 <c>AssetDatabase.SaveSpecificSetting(GetType().Name)</c>，而
        /// <c>AssetDatabase.GetTargetSetting</c> 只用<b>短类名</b>（不含命名空间）比对
        /// <c>fragment.source</c>，且<b>在首个命中即 break</b>。当多个 Mod 共用 <c>ModSettings</c>
        /// 类名时，若命中的不是自身 asset，UI 上的即时变更会写入其他配置，本 Mod 的值无法及时落盘，
        /// 只能依赖游戏正常退出时 <c>GameManager</c> 的 <c>SaveAllSettings()</c> 兜底
        /// （崩溃或强制退出即丢失）。</para>
        ///
        /// <para>此外，外部配置还原工具在 <c>OnLoad</c> 之后回写 <c>.coc</c> 也可能导致配置回退。
        /// 本方法仅记录短类名碰撞实况、不改变保存行为；每个进程只输出一次，作为长期诊断监控。</para>
        /// </summary>
        private static void ProbeSaveTargetCollision()
        {
            if (s_saveTargetProbed) return;
            s_saveTargetProbed = true;

            try
            {
                var prop = typeof(ModSetting).GetProperty("instances",
                    BindingFlags.NonPublic | BindingFlags.Static);
                var map = prop?.GetValue(null) as System.Collections.IDictionary;
                if (map == null)
                {
                    ModLog.Warn(Tag, "无法反射 ModSetting.instances，略过实时保存撞名探测");
                    return;
                }

                string myShortName = typeof(ModSettings).Name;
                var sameName = new List<string>();
                foreach (System.Collections.DictionaryEntry entry in map)
                {
                    if (!(entry.Value is ModSetting setting)) continue;
                    if (setting.GetType().Name == myShortName)
                    {
                        sameName.Add($"{setting.GetType().FullName} (id={entry.Key})");
                    }
                }

                if (sameName.Count > 1)
                {
                    ModLog.Warn(Tag,
                        $"实时保存目标有歧义：{sameName.Count} 个设置类共用短类名 '{myShortName}' " +
                        $"[{string.Join(" | ", sameName)}]。" +
                        "原版 SaveSpecificSetting 只用短类名比对且取第一个命中，" +
                        "OptionUI 的变更可能写进别的 Mod 的 .coc；" +
                        "本 Mod 的值将只靠游戏正常退出时的全量保存兜底。");
                }
                else
                {
                    ModLog.Ok(Tag,
                        $"设置类短类名 '{myShortName}' 在进程内唯一（共 {map.Count} 份 Mod 设置），" +
                        "实时保存目标无歧义");
                }
            }
            catch (Exception ex)
            {
                ModLog.Warn(Tag, $"实时保存撞名探测失败（非致命）: {ex.Message}");
            }
        }

        #endregion

        // === NoDogs 2.0 ===

        #region NoDogs

        private bool m_NoDogsOnStreet = false;
        private bool m_NoDogsGeneration = false;
        private bool m_NoDogsPurge = false;

        [SettingsUISection(kPerformanceToolTab, kNoDogsGroup)]
        public bool NoDogsOnStreet
        {
            get => m_NoDogsOnStreet;
            set => m_NoDogsOnStreet = value;
        }

        [SettingsUISection(kPerformanceToolTab, kNoDogsGroup)]
        public bool NoDogsGeneration
        {
            get => m_NoDogsGeneration;
            set => m_NoDogsGeneration = value;
        }

        [SettingsUISection(kPerformanceToolTab, kNoDogsGroup)]
        public bool NoDogsPurge
        {
            get => m_NoDogsPurge;
            set => m_NoDogsPurge = value;
        }

        [SettingsUISection(kPerformanceToolTab, kNoDogsGroup)]
        [SettingsUIButton]
        [SettingsUIConfirmation]
        public bool ApplyNoDogs
        {
            set { UpdateNoDogsSystemStates(); }
        }

        public void UpdateNoDogsSystemStates()
        {
            World world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated) return;

            ModLog.Info(Tag,
                $"NoDogs 2.0: OnStreet={m_NoDogsOnStreet}, Generation={m_NoDogsGeneration}, Purge={m_NoDogsPurge}");

            // 禁止外出：关闭 HouseholdPetSpawnSystem
            world.GetOrCreateSystemManaged<Game.Simulation.HouseholdPetSpawnSystem>()
                .Enabled = !m_NoDogsOnStreet;

            // 阻止生成 / 清除存量：通知 ECS 系统
            var patchSystem = world.GetExistingSystemManaged<MapExtPDX.EcoShared.P1_NoDogsPatchSystem>();
            if (patchSystem != null)
            {
                patchSystem.ApplySettings(m_NoDogsGeneration, m_NoDogsPurge);
            }

            // Purge 是一次性操作，执行后自动取消勾选
            if (m_NoDogsPurge)
            {
                m_NoDogsPurge = false;
            }

            ModLog.Patch(Tag, "NoDogs 2.0 补丁已应用 (全局并行)");
        }

        public int CurrentPetCount { get; set; } = 0;

        [SettingsUISection(kPerformanceToolTab, kNoDogsGroup)]
        public string DislayPetCount => $"Logical Pets Count: {CurrentPetCount}";

        [SettingsUISection(kPerformanceToolTab, kNoDogsGroup)]
        [SettingsUIButton]
        public bool RefreshPetCount
        {
            set
            {
                var patchSystem = World.DefaultGameObjectInjectionWorld
                    .GetExistingSystemManaged<MapExtPDX.EcoShared.P1_NoDogsPatchSystem>();
                if (patchSystem != null)
                {
                    CurrentPetCount = patchSystem.CountPets();
                }
            }
        }

        #endregion

        // === No Through-Traffic ===

        #region NoThroughTraffic

        private bool m_NoThroughTrafficSystem = false;

        [SettingsUISection(kPerformanceToolTab, kNoTrafficGroup)]
        public bool NoThroughTraffic
        {
            get => m_NoThroughTrafficSystem;
            set
            {
                if (m_NoThroughTrafficSystem != value)
                {
                    m_NoThroughTrafficSystem = value;

                    UpdateNoThroughTrafficSystemStates();
                }
            }
        }

        public void UpdateNoThroughTrafficSystemStates()
        {
            World world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated) return;

            bool enabled = !m_NoThroughTrafficSystem;
            ModLog.Info(Tag,
                $"TrafficSpawnerAISystem & RandomTrafficDispatchSystem Enabled={enabled}");
            world.GetOrCreateSystemManaged<Game.Simulation.TrafficSpawnerAISystem>()
                .Enabled = enabled;
            // 与 TrafficSpawnerAISystem 一并停用，避免旧档残留 RandomTrafficRequest 持续空转调度
            world.GetOrCreateSystemManaged<Game.Simulation.RandomTrafficDispatchSystem>()
                .Enabled = enabled;

            ModLog.Patch(Tag, "NoThroughTraffic 补丁已应用 (全局并行)");
        }

        /// <summary>
        /// 重新套用已打开的宠物与过境车流开关：启动时一次，之后每次读档开始前一次，
        /// 防止系统状态或预制体数值中途被改回去。
        /// <para>关着的开关一律不碰，以免把别处停用的系统又打开；也绝不触发一次性的“清除所有存量”。</para>
        /// </summary>
        internal void ReapplyEnabledToggles()
        {
            World world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated) return;

            if (m_NoDogsOnStreet)
                world.GetOrCreateSystemManaged<Game.Simulation.HouseholdPetSpawnSystem>().Enabled = false;

            if (m_NoDogsGeneration)
            {
                world.GetExistingSystemManaged<MapExtPDX.EcoShared.P1_NoDogsPatchSystem>()
                    ?.ApplySettings(preventGeneration: true, purgeExisting: false);
            }

            if (m_NoThroughTrafficSystem)
            {
                world.GetOrCreateSystemManaged<Game.Simulation.TrafficSpawnerAISystem>().Enabled = false;
                world.GetOrCreateSystemManaged<Game.Simulation.RandomTrafficDispatchSystem>().Enabled = false;
            }

            ModLog.Ok(Tag,
                $"已套用宠物与过境车流开关（只处理打开的）: NoDogsOnStreet={m_NoDogsOnStreet}, " +
                $"NoDogsGeneration={m_NoDogsGeneration}, NoThroughTraffic={m_NoThroughTrafficSystem}");
        }

        #endregion

        // === Editor Collision ===

        #region EditorCollisionMode

        /// <summary>
        /// 地形笔刷道路阻挡。
        /// 启用后，地形工具（升降/平整/坡度/平滑）的效果不会穿越道路传播，
        /// 道路自动成为地形编辑的边界。
        /// </summary>
        [SettingsUISection(kPerformanceToolTab, kEditorToolGroup)]
        public bool TerrainBrushRoadBlock { get; set; } = false;

        /// <summary>
        /// 道路阻挡宽度余量（米）。
        /// 在道路边缘两侧各扩展指定距离作为保护区。
        /// 值越大，道路附近受保护的区域越宽。
        /// 实时生效，无需重启。
        /// </summary>
        [SettingsUISection(kPerformanceToolTab, kEditorToolGroup)]
        [SettingsUISlider(min = 0f, max = 30f, step = 1f, scalarMultiplier = 1f,
            unit = Game.UI.Unit.kFloatSingleFraction)]
        [SettingsUIDisableByCondition(typeof(ModSettings), nameof(IsRoadBlockDisabled))]
        public float TerrainBrushRoadMargin { get; set; } = 4f;

        public bool IsRoadBlockDisabled => !TerrainBrushRoadBlock;

        /// <summary>
        /// 编辑器里放置物件时跳过校验的档位。
        /// 由 P2_EditorCollisionOverrideSystem 每帧读取，改后立即生效，因此编辑器内也可调，不限主菜单。
        /// </summary>
        [SettingsUISection(kPerformanceToolTab, kEditorToolGroup)]
        [SettingsUIDropdown(typeof(ModSettings), nameof(GetEditorCollisionSkipItems))]
        public EditorCollisionSkipMode EditorCollisionSkip { get; set; }

        public DropdownItem<int>[] GetEditorCollisionSkipItems()
        {
            return new DropdownItem<int>[]
            {
                new() { value = (int)EditorCollisionSkipMode.Off, displayName = "Off (Vanilla)" },
                new() { value = (int)EditorCollisionSkipMode.TreesOnly, displayName = "Trees Only" },
                new() { value = (int)EditorCollisionSkipMode.AllObjects, displayName = "All Objects" }
            };
        }

        #endregion

        // === In-Game UI 外观设置 ===

        #region InGameUI

        /// <summary>游戏内 UI 面板字体大小（已弃用，保留用于序列化兼容）</summary>
        [SettingsUIHidden]
        public int UIFontSize { get; set; } = 13;

        /// <summary>左侧菜单面板宽度（rem 单位）</summary>
        [SettingsUISection(kUITab, kInGameUIGroup)]
        [SettingsUISlider(min = 160, max = 320, step = 10, scalarMultiplier = 1, unit = Game.UI.Unit.kInteger)]
        public int UIMenuPanelWidth { get; set; } = 200;

        /// <summary>右侧详情面板宽度（rem 单位）</summary>
        [SettingsUISection(kUITab, kInGameUIGroup)]
        [SettingsUISlider(min = 200, max = 450, step = 10, scalarMultiplier = 1, unit = Game.UI.Unit.kInteger)]
        public int UIDetailPanelWidth { get; set; } = 220;

        /// <summary>左侧面板高度（rem 单位）</summary>
        [SettingsUISection(kUITab, kInGameUIGroup)]
        [SettingsUISlider(min = 300, max = 1000, step = 20, scalarMultiplier = 1, unit = Game.UI.Unit.kInteger)]
        public int UIPanelHeight { get; set; } = 1000;

        // --- Dashboard 默认展开区块 ---

        /// <summary>打开时默认展开“城市统计”区块</summary>
        [SettingsUISection(kUITab, kDashboardSectionsGroup)]
        public bool DashboardDefaultCityStats { get; set; } = true;

        /// <summary>打开时默认展开“住宅市场”区块</summary>
        [SettingsUISection(kUITab, kDashboardSectionsGroup)]
        public bool DashboardDefaultResidential { get; set; } = true;

        /// <summary>打开时默认展开“商业市场”区块</summary>
        [SettingsUISection(kUITab, kDashboardSectionsGroup)]
        public bool DashboardDefaultCommercial { get; set; } = true;

        /// <summary>打开时默认展开“人口活动”区块</summary>
        [SettingsUISection(kUITab, kDashboardSectionsGroup)]
        public bool DashboardDefaultActivity { get; set; } = true;

        /// <summary>打开时默认展开“其他”区块</summary>
        [SettingsUISection(kUITab, kDashboardSectionsGroup)]
        public bool DashboardDefaultMisc { get; set; } = true;

        #endregion

        public void UpdateLandValueRemakeSystemStates()
        {
        }

        // === Conflict Monitoring ===

        #region Conflict Monitoring

        // 以下四项显示在首页末尾的"兼容性与运行状态"组：系统状态含降级与待重启（模式改动也算），与所有玩家相关。
        // 为缩短首页：冲突警告没有内容时隐藏；刷新按钮只在游戏内起作用（ForceCheck 非游戏模式直接返回），主菜单隐藏

        /// <summary>启动时检测到的已知冲突 Mod 列表，由 ModConflictDetector 填充</summary>
        [SettingsUISection(kMapSizeModeTab, kStatusGroup)]
        public string DetectedConflictMods => _detectedConflictMods;
        internal string _detectedConflictMods = "Not scanned";

        /// <summary>冲突警告的默认值，表示没有警告；此时界面不显示"冲突警告"一项</summary>
        internal const string kNoConflictWarning = "None";

        /// <summary>冲突警告信息，由 Mod.OnLoadCore 经 ModConflictDetector 更新；没有警告时隐藏</summary>
        [SettingsUISection(kMapSizeModeTab, kStatusGroup)]
        [SettingsUIHideByCondition(typeof(ModSettings), nameof(IsConflictWarningEmpty))]
        public string ConflictWarning => _conflictWarning;
        internal string _conflictWarning = kNoConflictWarning;

        public bool IsConflictWarningEmpty => _conflictWarning == kNoConflictWarning;

        /// <summary>
        /// 系统状态报告概要。模式或经济分组已改动、要重启才生效时，前面加上"待重启"与差异摘要
        /// （对照 <see cref="AppliedConfig"/>：本会话按 OnLoad 时的配置运行）；
        /// 本会话处于降级状态时，最前面再加上降级标签（见 <see cref="MapExtHealth"/>）。
        /// </summary>
        [SettingsUISection(kMapSizeModeTab, kStatusGroup)]
        public string SystemStatusReport
        {
            get
            {
                string status = _systemStatusReport;
                string pending = AppliedConfig.Current?.DescribePendingRestart(this);
                if (pending != null) status = $"Restart pending ({pending}) | {status}";

                string health = MapExtHealth.StatusLabel;
                return health == null ? status : $"{health} | {status}";
            }
        }
        internal string _systemStatusReport = "Waiting...";

        /// <summary>InGame UI 悬停提示：列出已禁用/启用的系统组详情</summary>
        internal string _systemStatusTooltip = "";

        /// <summary>手动刷新状态按钮，触发 ConflictMonitoringSystem 即时检查；只在游戏内起作用，主菜单隐藏</summary>
        [SettingsUISection(kMapSizeModeTab, kStatusGroup)]
        [SettingsUIButton]
        [SettingsUIHideByCondition(typeof(ModSettings), nameof(IsInMainMenu))]
        public bool RefreshStatus
        {
            set
            {
                // 触发 ConflictMonitoringSystem 的即时检查
                var world = Unity.Entities.World.DefaultGameObjectInjectionWorld;
                var monitor = world?.GetExistingSystemManaged<MapExtPDX.MapExt.Core.ConflictMonitoringSystem>();
                if (monitor != null)
                {
                    monitor.ForceCheck();
                }
            }
        }

        #endregion

        // === 人口诊断 ===

        #region Population Diagnostics

        /// <summary>诊断数据缓存，由 RefreshPopDiag 按钮更新</summary>
        public string PopDiagData { get; set; } = "Click Refresh to run diagnostics.";

        /// <summary>诊断报告显示（计算属性，UI 在按钮点击后自动重新求值）</summary>
        [SettingsUISection(kDebugTab, kPopDiagGroup)]
        public string PopDiagReport => PopDiagData;

        /// <summary>刷新人口诊断数据</summary>
        [SettingsUISection(kDebugTab, kPopDiagGroup)]
        [SettingsUIButton]
        public bool RefreshPopDiag
        {
            set
            {
                var system = Unity.Entities.World.DefaultGameObjectInjectionWorld
                    ?.GetExistingSystemManaged<MapExtPDX.UI.PopulationDiagnosticSystem>();
                if (system != null)
                {
                    PopDiagData = system.RunDiagnostics();
                }
                else
                {
                    PopDiagData = "PopulationDiagnosticSystem not found.";
                }
            }
        }

        #endregion

        // === Debug ===
        // 开关LoadGame验证系统
        [SettingsUISection(kDebugTab, kDebugGroup)]
        public bool DisableLoadGameValidation { get; set; } = false;

        // 购车救援系统主开关（默认关闭；CS2 1.7.0f 临时停用并隐藏，保留键以兼容既有 .coc，待 master 修复后恢复）
        [SettingsUIHidden]
        [SettingsUISection(kDebugTab, kDebugGroup)]
        public bool EnableVehicleRescue { get; set; } = false;

        // 购车救援调试日志开关（随购车救援一并临时隐藏，保留键以兼容既有 .coc）
        [SettingsUIHidden]
        [SettingsUISection(kDebugTab, kDebugGroup)]
        [SettingsUIDisableByCondition(typeof(ModSettings), nameof(IsVehicleRescueDisabled))]
        public bool EnableRescueDebugLog { get; set; } = false;

        public bool IsVehicleRescueDisabled => !EnableVehicleRescue;

        /// <summary>幽靈車掃描報告緩存，由 ScanGhostVehicles 按鈕更新</summary>
        public string GhostVehicleScanData { get; set; } = "Click Scan to count ghost vehicles.";

        /// <summary>幽靈車掃描報告顯示（計算屬性，按鈕點擊後 UI 自動重新求值）</summary>
        [SettingsUISection(kDebugTab, kDebugGroup)]
        public string GhostVehicleScanReport => GhostVehicleScanData;

        /// <summary>掃描存量幽靈車（純唯讀統計，實際清理由救援系統低頻自動執行）</summary>
        [SettingsUISection(kDebugTab, kDebugGroup)]
        [SettingsUIButton]
        public bool ScanGhostVehicles
        {
            set
            {
                var system = Unity.Entities.World.DefaultGameObjectInjectionWorld
                    ?.GetExistingSystemManaged<MapExtPDX.EcoShared.P3_VehiclePurchaseRescueSystem>();
                GhostVehicleScanData = system != null
                    ? system.ScanGhostVehicles()
                    : "P3_VehiclePurchaseRescueSystem not found (load a game first).";
            }
        }

        // === Heightmap Export ===

        #region Heightmap Export

        /// <summary>
        /// 高度圖匯出方向。
        /// 遊戲內部高度圖行序與 PNG 檔案格式的行序約定相反，
        /// 實際所需方向以遊戲內實測為準；不確定時選 All 一次輸出四份比對。
        /// </summary>
        [SettingsUISection(kDebugTab, kDebugGroup)]
        [SettingsUIDropdown(typeof(ModSettings), nameof(GetHeightmapOrientationItems))]
        public HeightmapExportOrientation HeightmapExportDirection { get; set; }
            = HeightmapExportOrientation.Native;

        public DropdownItem<int>[] GetHeightmapOrientationItems()
        {
            return new DropdownItem<int>[]
            {
                new() { value = (int)HeightmapExportOrientation.Native, displayName = "Native (no transform)" },
                new() { value = (int)HeightmapExportOrientation.FlipVertical, displayName = "Flip Vertical (N-S)" },
                new() { value = (int)HeightmapExportOrientation.FlipHorizontal, displayName = "Flip Horizontal (E-W)" },
                new() { value = (int)HeightmapExportOrientation.Rotate180, displayName = "Rotate 180" },
                new() { value = (int)HeightmapExportOrientation.All, displayName = "All (4 files, for comparison)" },
            };
        }

        /// <summary>是否額外輸出原始 RAW（無檔頭 16-bit，供外部程式化處理；編輯器不接受此格式）。</summary>
        [SettingsUISection(kDebugTab, kDebugGroup)]
        public bool HeightmapExportRaw { get; set; } = false;

        /// <summary>匯出結果緩存，由 ExportHeightmap 按鈕更新</summary>
        public string HeightmapExportData { get; set; } = "Click Export to save the current heightmap.";

        /// <summary>匯出結果顯示（計算屬性，按鈕點擊後 UI 自動重新求值）</summary>
        [SettingsUISection(kDebugTab, kDebugGroup)]
        public string HeightmapExportReport => HeightmapExportData;

        /// <summary>
        /// 匯出當前地形高度圖為 16-bit PNG 至 <c>{UserData}/Heightmaps</c>，
        /// 可直接在地圖編輯器「匯入高度圖」中選用。
        /// </summary>
        [SettingsUISection(kDebugTab, kDebugGroup)]
        [SettingsUIButton]
        public bool ExportHeightmap
        {
            set
            {
                HeightmapExportData = MapExtPDX.MapExt.Tools.HeightmapExporter.Export(
                    HeightmapExportDirection, HeightmapExportRaw);
            }
        }

        #endregion

        // === CellMap Checksum ===

        #region CellMap Checksum

        /// <summary>CellMap 校验和导出结果，由 ExportCellMapChecksums 按钮更新；只存于内存，不写入设定文件</summary>
        private string m_CellMapChecksumData = "Click Export to log CellMap checksums.";

        /// <summary>CellMap 校验和导出结果显示（计算属性，按钮点击后 UI 自动重新求值）</summary>
        [SettingsUISection(kDebugTab, kDebugGroup)]
        public string CellMapChecksumReport => m_CellMapChecksumData;

        /// <summary>
        /// 把全部 CellMap（原版与 MapExt）的长度与哈希写入 MapExtPDX.log，
        /// 用于在不同 Mod 版本间比对同一存档的 CellMap 数据。
        /// </summary>
        [SettingsUISection(kDebugTab, kDebugGroup)]
        [SettingsUIButton]
        public bool ExportCellMapChecksums
        {
            set => m_CellMapChecksumData = MapExtPDX.MapExt.Tools.CellMapChecksumExporter.Export();
        }

        #endregion

        // === CellMap Stats ===

        #region CellMap Stats

        /// <summary>CellMap 统计导出结果，由 ExportCellMapStats 按钮更新；只存于内存，不写入设定文件</summary>
        private string m_CellMapStatsData = "Click Export to log CellMap statistics.";

        /// <summary>CellMap 统计导出结果显示（计算属性，按钮点击后 UI 自动重新求值）</summary>
        [SettingsUISection(kDebugTab, kDebugGroup)]
        public string CellMapStatsReport => m_CellMapStatsData;

        /// <summary>
        /// 把启用中的 CellMap 逐图层统计（非零格数、非零面积、最值、总和）与实际参数写入 MapExtPDX.log，
        /// 用于比较原版尺寸与扩展模式下同样布局的城市。
        /// </summary>
        [SettingsUISection(kDebugTab, kDebugGroup)]
        [SettingsUIButton]
        public bool ExportCellMapStats
        {
            set => m_CellMapStatsData = MapExtPDX.MapExt.Tools.CellMapStatsExporter.Export();
        }

        #endregion

        // === Registration Dump ===

        #region Registration Dump

        /// <summary>系统注册表导出结果，由 ExportRegistrationDump 按钮更新；只存于内存，不写入设定文件</summary>
        private string m_RegistrationDumpData = "Click Export to log the system registry.";

        /// <summary>系统注册表导出结果显示（计算属性，按钮点击后 UI 自动重新求值）</summary>
        [SettingsUISection(kDebugTab, kDebugGroup)]
        public string RegistrationDumpReport => m_RegistrationDumpData;

        /// <summary>
        /// 把 MapExt 系统的更新次序、启用状态与补丁清单写入 MapExtPDX.log，
        /// 用于在同一配置下逐行比对注册行为。
        /// </summary>
        [SettingsUISection(kDebugTab, kDebugGroup)]
        [SettingsUIButton]
        public bool ExportRegistrationDump
        {
            set => m_RegistrationDumpData = MapExtPDX.MapExt.Core.RegistrationDump.Export();
        }

        #endregion

        // === Defaults ===
        public override void SetDefaults()
        {
            // 设置默认的补丁模式
            PatchModeChoice = PatchModeSetting.ModeA;
            // 分辨率设置
            // 地形 8192 暂时禁用 — 水模拟与 8192 级联不兼容
            TerrainResolution = TerrainResolutionSetting.Vanilla_4096;
            WaterResolution = WaterResolutionSetting.Vanilla_2048;
            WaterSimQuality = WaterSimQualitySetting.Vanilla_EveryFrame;
            WaterTextureFormat = WaterTextureFormatSetting.High_RGBA32F;
            WaterAsyncCompute = false; // 已硬掛起：確定性不相容，見 ResolutionManager.WaterAsyncCompute
            WaterPauseFreeze = true;   // 暫停凍結：近零風險，預設開啟
            SnowSimFreeze = SnowSimFreezeSetting.Off; // 雪凍結：Auto 檔待遊戲內實測通過後再改為預設

            ShoppingMaxCost = 8000f;
            CompanyShoppingMaxCost = 200000f;
            LeisureMaxCost = 12000f;
            EmergencyMaxCost = 17000f;
            FindJobMaxCost = 200000f;
            FindHomeMaxCost = 200000f;
            FindSchoolElementaryMaxCost = 10000f;
            FindSchoolHighSchoolMaxCost = 17000f;
            FindSchoolCollegeMaxCost = 50000f;
            FindSchoolUniversityMaxCost = 100000f;
            JobSeekerCap = 1000;
            PathfindRequestCap = 4000;
            ShoppingTrafficReduction = 0.0004f;
            HouseholdResourceDemandMultiplier = 3.5f;
            HomeSeekerCap = 128;
            HomelessSeekerCap = 1280;
            ResourceSellerCandidateCap = 8;
            LeisureCandidateCap = 6;
            FindHomeCandidateCap = 5;
            LandValueEnvironmentEffect = 40;
            ServiceBonusCapMultiplier = 100;
            RentMultiplierResidential = 100;
            RentMultiplierCommercial = 100;
            RentMultiplierIndustrial = 100;
            LandValueFactorResidential = 100;
            LandValueFactorCommercial = 100;
            LandValueFactorIndustrial = 100;
            LevelFactorResidential = 100;
            LevelFactorCommercial = 100;
            LevelFactorIndustrial = 100;

            isEnableEconomyFix = true;
            EnableDemandEcoSystem = true;
            EnableJobSearchEcoSystem = true;
            EnableHouseholdPropertyEcoSystem = true;
            EnableResourceBuyerEcoSystem = true;
            EnableResidentAIEcoSystem = true;
            EnableDownstreamAIEcoSystem = true;
            EnableVehicleRescue = false;
            EnableRescueDebugLog = false;

            // 地形优化
            TerrainBufferPrealloc = true;
            TerrainCascadeThrottle = false; // 默认关闭：会导致远景级联与视口不同步→地形错位
            TerrainDownsampleThrottle = false; // 默認關閉：待遊戲內驗證背景地形無視覺回歸後再改預設
            EnableVanillaConversion = false; // 默认关闭：实验性功能
            DisableWorldBackdrop = false; // 默认关闭：不阻止已有存档的背景世界地图

            // UI 外观
            UIMenuPanelWidth = 200;
            UIDetailPanelWidth = 220;
            UIPanelHeight = 1000;

            // Dashboard 默认展开区块
            DashboardDefaultCityStats = true;
            DashboardDefaultResidential = true;
            DashboardDefaultCommercial = true;
            DashboardDefaultActivity = true;
            DashboardDefaultMisc = true;
        }

        // === Dropdown Helpers ===

        #region Dropdown Helpers

        public DropdownItem<int>[] GetPatchModeDropdownItems()
        {
            var items = new List<DropdownItem<int>>();
            foreach (PatchModeSetting mode in System.Enum.GetValues(typeof(PatchModeSetting)))
            {
                items.Add(new DropdownItem<int>
                {
                    value = (int)mode,
                    displayName = GetPatchModeDisplayName(mode)
                });
            }

            return items.ToArray();
        }

        private string GetPatchModeDisplayName(PatchModeSetting mode)
        {
            switch (mode)
            {
                case PatchModeSetting.ModeA: return "• ModeA 57km (4x4)";
                case PatchModeSetting.ModeB: return "• ModeB 28km (2x2)";
                case PatchModeSetting.ModeC: return "• ModeC 114km (8x8) (Not Recommended)";
                case PatchModeSetting.ModeD: return "• ModeD 43km (3x3) (Experimental)";
                case PatchModeSetting.None: return "• None 14km (Vanilla)";
                default: return mode.ToString();
            }
        }

        public DropdownItem<int>[] GetTerrainResolutionItems()
        {
            return new DropdownItem<int>[]
            {
                new DropdownItem<int>
                    { value = (int)TerrainResolutionSetting.Vanilla_4096, displayName = "4096×4096 (Vanilla)" },
            };
        }

        public DropdownItem<int>[] GetWaterResolutionItems()
        {
            return new DropdownItem<int>[]
            {
                new DropdownItem<int>
                    { value = (int)WaterResolutionSetting.Vanilla_2048, displayName = "2048×2048 (Vanilla)" },
            };
        }

        public DropdownItem<int>[] GetWaterSimQualityItems()
        {
            return new DropdownItem<int>[]
            {
                new DropdownItem<int>
                    { value = (int)WaterSimQualitySetting.Vanilla_EveryFrame, displayName = "Vanilla (Every Frame)" },
                new DropdownItem<int>
                    { value = (int)WaterSimQualitySetting.Reduced_NoBackdrop, displayName = "Reduced (No Backdrop)" },
                new DropdownItem<int>
                {
                    value = (int)WaterSimQualitySetting.Minimal_Every4Frames, displayName = "Minimal (Every 4 Frames)"
                },
                // Adaptive_EventDriven 已硬掛起：不下拉展示（列舉值仍保留，見 enum 註釋）
                new DropdownItem<int>
                    { value = (int)WaterSimQualitySetting.Paused_NoFlow, displayName = "Paused (No Flow)" },
            };
        }

        public DropdownItem<int>[] GetSnowSimFreezeItems()
        {
            return new DropdownItem<int>[]
            {
                new DropdownItem<int>
                    { value = (int)SnowSimFreezeSetting.Off, displayName = "Off (Vanilla)" },
                new DropdownItem<int>
                    { value = (int)SnowSimFreezeSetting.Auto, displayName = "Auto (Snow-free Seasons)" },
                new DropdownItem<int>
                    { value = (int)SnowSimFreezeSetting.Always, displayName = "Always Frozen" },
            };
        }

        public DropdownItem<int>[] GetWaterTextureFormatItems()
        {
            return new DropdownItem<int>[]
            {
                new DropdownItem<int>
                {
                    value = (int)WaterTextureFormatSetting.High_RGBA32F, displayName = "High - 32-bit HDR (Vanilla)"
                },
                new DropdownItem<int>
                {
                    value = (int)WaterTextureFormatSetting.Low_RGBA16F, displayName = "Low - 16-bit Float (-43% VRAM)"
                },
            };
        }

        #endregion
    }
}