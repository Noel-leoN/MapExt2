// Copyright (c) 2024 Noel2(Noel-leoN)
// Licensed under the MIT License.

using Colossal.UI.Binding;
using Game;
using Game.Objects;
using Game.Simulation;
using Game.UI;
using MapExtPDX.MapExt.Core;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace MapExtPDX.UI
{
    /// <summary>
    /// 🎛️ [MOD] MapExt 游戏内 UI 中央控制器
    /// 继承 UISystemBase，通过 ValueBinding / GetterValueBinding / TriggerBinding 实现前端双向实时调参。
    /// 功能分组：面板开关与只读状态、租金与地价参数、寻路成本上限、Dashboard 城市统计指标、
    /// 面板尺寸与默认展开偏好、水体工具与海平面锁定。
    /// 面板关闭时跳过 ValueBinding 的反向同步脏检查；GetterValueBinding 仍由 base.OnUpdate 每帧轮询，
    /// 但 getter 均为字段读取或缓存值，无实体扫描与分配开销。
    /// </summary>
    public partial class MapExtUISystem : UISystemBase
    {
        #region Constants

        private const string Tag = nameof(MapExtUISystem);
        private const string kGroup = "mapext";

        /// <summary>WaterSourceData.m_ConstantDepth == 2 表示海水源（Sea Water Source，反編譯 WaterSourceData 語意）。</summary>
        private const int kSeaWaterSourceType = 2;

        #endregion

        #region Fields — 面板状态

        private ValueBinding<bool> m_PanelOpen;
        private ValueBinding<bool> m_ConfigOpen;
        private ValueBinding<bool> m_DashboardOpen;

        #endregion

        #region Fields — 租金核心参数 (5 value + 5 trigger = 10)

        private ValueBinding<int> m_RentMultRes;
        private ValueBinding<int> m_RentMultCom;
        private ValueBinding<int> m_RentMultInd;
        private ValueBinding<int> m_LandValueEnvEffect;
        private ValueBinding<int> m_ServiceBonusCap;

        #endregion

        #region Fields — 寻路核心参数 (2 value + 2 trigger = 4) + 扩展 (4 value + 4 trigger = 8)

        private ValueBinding<float> m_ShoppingMaxCost;
        private ValueBinding<float> m_LeisureMaxCost;
        private ValueBinding<float> m_EmergencyMaxCost;
        private ValueBinding<float> m_FindJobMaxCost;
        private ValueBinding<float> m_FindHomeMaxCost;
        private ValueBinding<float> m_FindSchoolElemMaxCost;

        #endregion

        #region Fields — 扩展租金公式参数 (6 value + 6 trigger = 12)

        private ValueBinding<int> m_LvFactorRes;
        private ValueBinding<int> m_LvFactorCom;
        private ValueBinding<int> m_LvFactorInd;
        private ValueBinding<int> m_LevelFactorRes;
        private ValueBinding<int> m_LevelFactorCom;
        private ValueBinding<int> m_LevelFactorInd;

        #endregion

        #region Fields — UI 外观参数

        private ValueBinding<int> m_UIMenuWidth;
        private ValueBinding<int> m_UIDetailWidth;
        private ValueBinding<int> m_UIPanelHeight;

        #endregion

        #region Fields — Q2 系统引用

        private Q2_CityStatsSystem m_Q2System;

        #endregion

        #region Fields — 水体工具与海平面锁定

        private WaterSystem m_WaterSystem;
        private ValueBinding<bool> m_WaterToolsOpen;
        private EntityQuery m_WaterSourceQuery;

        // --- 海平面锁定 ---
        private ValueBinding<bool> m_SeaLevelLocked;
        private float m_LockedSeaLevelValue;
        private bool m_SeaLevelDiagLogged = false;

        // --- 效能快取 ---
        /// <summary>舊存檔海平面回退查詢的快取（避免每幀掃描 WaterSourceData 實體）。</summary>
        private float m_FallbackSeaLevel;
        private bool m_FallbackSeaLevelCached = false;
        /// <summary>MapSizeInfo 字串快取（CurrentCoreValue 在一場會話中不變，避免每幀字串插值）。</summary>
        private string m_MapSizeInfoCache;

        #endregion

        #region Lifecycle

        public override GameMode gameMode => GameMode.Game;

        /// <summary>
        /// 每次加载新游戏/Editor 时调用（World 不重建，OnCreate 不再执行）。
        /// 重置所有会话级状态，避免跨会话残留导致 UI 横跳。
        /// </summary>
        protected override void OnGamePreload(Colossal.Serialization.Entities.Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);

            m_SeaLevelDiagLogged = false;
            // 快取失效：新會話重新計算
            m_FallbackSeaLevelCached = false;
            m_MapSizeInfoCache = null;
            // 懒加载引用在 OnUpdate 中重新获取
            m_WaterSystem = null;
            m_Q2System = null;
        }

        protected override void OnCreate()
        {
            base.OnCreate();

            // 创建水源查询（用于从 WaterSourceData 实体中读取实际海平面）
            m_WaterSourceQuery = GetEntityQuery(
                ComponentType.ReadOnly<WaterSourceData>(),
                ComponentType.ReadOnly<Game.Objects.Transform>());

            var s = Mod.Instance.Settings;

            // === 面板状态 Bindings (6) ===
            AddBinding(m_PanelOpen = new ValueBinding<bool>(kGroup, "PanelOpen", false));
            AddBinding(new TriggerBinding<bool>(kGroup, "SetPanelOpen", v => m_PanelOpen.Update(v)));

            AddBinding(m_ConfigOpen = new ValueBinding<bool>(kGroup, "ConfigOpen", false));
            AddBinding(new TriggerBinding<bool>(kGroup, "SetConfigOpen", v => m_ConfigOpen.Update(v)));

            // --- Dashboard 折叠状态 ---
            AddBinding(m_DashboardOpen = new ValueBinding<bool>(kGroup, "DashboardOpen", false));
            AddBinding(new TriggerBinding<bool>(kGroup, "SetDashboardOpen", v =>
            {
                m_DashboardOpen.Update(v);
                // 联动控制 Q2 系统的启停
                if (m_Q2System != null)
                    m_Q2System.Enabled = v;
            }));

            // === 只读信息 (GetterValueBinding，自动脏检查) ===
            AddUpdateBinding(new GetterValueBinding<string>(
                kGroup, "MapSizeInfo",
                () => m_MapSizeInfoCache ??= $"{PatchManager.CurrentCoreValue * 14336}m"));

            AddUpdateBinding(new GetterValueBinding<string>(
                kGroup, "SystemStatus",
                () => Mod.Instance?.Settings?.SystemStatusReport ?? "N/A"));

            AddUpdateBinding(new GetterValueBinding<string>(
                kGroup, "SystemStatusTooltip",
                () => Mod.Instance?.Settings?._systemStatusTooltip ?? ""));

            // === 本会话已生效的经济分组状态（供 HUD 滑块置灰判定，只读 AppliedConfig 快照） ===
            AddUpdateBinding(new GetterValueBinding<bool>(
                kGroup, "AppliedEcoFix",
                () => AppliedConfig.Current?.EconomyFix ?? false));
            AddUpdateBinding(new GetterValueBinding<bool>(
                kGroup, "AppliedHouseholdProperty",
                () => AppliedConfig.Current?.HouseholdProperty ?? false));
            AddUpdateBinding(new GetterValueBinding<bool>(
                kGroup, "AppliedJobSearch",
                () => AppliedConfig.Current?.JobSearch ?? false));
            AddUpdateBinding(new GetterValueBinding<bool>(
                kGroup, "AppliedResourceBuyer",
                () => AppliedConfig.Current?.ResourceBuyer ?? false));
            AddUpdateBinding(new GetterValueBinding<bool>(
                kGroup, "AppliedResidentAI",
                () => AppliedConfig.Current?.ResidentAI ?? false));
            AddUpdateBinding(new GetterValueBinding<bool>(
                kGroup, "AppliedDownstreamAI",
                () => AppliedConfig.Current?.DownstreamAI ?? false));

            // === 租金核心参数 Bindings (10) ===
            // --- 住宅租金乘数 ---
            AddBinding(m_RentMultRes = new ValueBinding<int>(kGroup, "RentMultRes", s.RentMultiplierResidential));
            AddBinding(new TriggerBinding<int>(kGroup, "SetRentMultRes", v =>
            {
                Mod.Instance.Settings.RentMultiplierResidential = v;
                m_RentMultRes.Update(v);
            }));

            // --- 商业租金乘数 ---
            AddBinding(m_RentMultCom = new ValueBinding<int>(kGroup, "RentMultCom", s.RentMultiplierCommercial));
            AddBinding(new TriggerBinding<int>(kGroup, "SetRentMultCom", v =>
            {
                Mod.Instance.Settings.RentMultiplierCommercial = v;
                m_RentMultCom.Update(v);
            }));

            // --- 工业租金乘数 ---
            AddBinding(m_RentMultInd = new ValueBinding<int>(kGroup, "RentMultInd", s.RentMultiplierIndustrial));
            AddBinding(new TriggerBinding<int>(kGroup, "SetRentMultInd", v =>
            {
                Mod.Instance.Settings.RentMultiplierIndustrial = v;
                m_RentMultInd.Update(v);
            }));

            // --- 环境地价系数 ---
            AddBinding(m_LandValueEnvEffect = new ValueBinding<int>(kGroup, "LandValueEnv", s.LandValueEnvironmentEffect));
            AddBinding(new TriggerBinding<int>(kGroup, "SetLandValueEnv", v =>
            {
                Mod.Instance.Settings.LandValueEnvironmentEffect = v;
                m_LandValueEnvEffect.Update(v);
            }));

            // --- 服务加成系数 ---
            AddBinding(m_ServiceBonusCap = new ValueBinding<int>(kGroup, "ServiceBonus", s.ServiceBonusCapMultiplier));
            AddBinding(new TriggerBinding<int>(kGroup, "SetServiceBonus", v =>
            {
                Mod.Instance.Settings.ServiceBonusCapMultiplier = v;
                m_ServiceBonusCap.Update(v);
            }));

            // === 寻路核心参数 Bindings (4) ===
            // --- 购物寻路上限 ---
            AddBinding(m_ShoppingMaxCost = new ValueBinding<float>(kGroup, "ShopMaxCost", s.ShoppingMaxCost));
            AddBinding(new TriggerBinding<float>(kGroup, "SetShopMaxCost", v =>
            {
                Mod.Instance.Settings.ShoppingMaxCost = v;
                m_ShoppingMaxCost.Update(v);
            }));

            // --- 休闲寻路上限 ---
            AddBinding(m_LeisureMaxCost = new ValueBinding<float>(kGroup, "LeisureMaxCost", s.LeisureMaxCost));
            AddBinding(new TriggerBinding<float>(kGroup, "SetLeisureMaxCost", v =>
            {
                Mod.Instance.Settings.LeisureMaxCost = v;
                m_LeisureMaxCost.Update(v);
            }));

            // === 寻路扩展参数 Bindings (8) ===
            // --- 急诊寻路上限 ---
            AddBinding(m_EmergencyMaxCost = new ValueBinding<float>(kGroup, "EmergencyMaxCost", s.EmergencyMaxCost));
            AddBinding(new TriggerBinding<float>(kGroup, "SetEmergencyMaxCost", v =>
            {
                Mod.Instance.Settings.EmergencyMaxCost = v;
                m_EmergencyMaxCost.Update(v);
            }));

            // --- 找工作寻路上限 ---
            AddBinding(m_FindJobMaxCost = new ValueBinding<float>(kGroup, "FindJobMaxCost", s.FindJobMaxCost));
            AddBinding(new TriggerBinding<float>(kGroup, "SetFindJobMaxCost", v =>
            {
                Mod.Instance.Settings.FindJobMaxCost = v;
                m_FindJobMaxCost.Update(v);
            }));

            // --- 找房寻路上限 ---
            AddBinding(m_FindHomeMaxCost = new ValueBinding<float>(kGroup, "FindHomeMaxCost", s.FindHomeMaxCost));
            AddBinding(new TriggerBinding<float>(kGroup, "SetFindHomeMaxCost", v =>
            {
                Mod.Instance.Settings.FindHomeMaxCost = v;
                m_FindHomeMaxCost.Update(v);
            }));

            // --- 找小学寻路上限 ---
            AddBinding(m_FindSchoolElemMaxCost = new ValueBinding<float>(kGroup, "FindSchoolElemMaxCost", s.FindSchoolElementaryMaxCost));
            AddBinding(new TriggerBinding<float>(kGroup, "SetFindSchoolElemMaxCost", v =>
            {
                Mod.Instance.Settings.FindSchoolElementaryMaxCost = v;
                m_FindSchoolElemMaxCost.Update(v);
            }));

            // === 扩展租金公式参数 Bindings (12) ===
            // --- 地价贡献系数 ---
            AddBinding(m_LvFactorRes = new ValueBinding<int>(kGroup, "LvFactorRes", s.LandValueFactorResidential));
            AddBinding(new TriggerBinding<int>(kGroup, "SetLvFactorRes", v =>
            {
                Mod.Instance.Settings.LandValueFactorResidential = v;
                m_LvFactorRes.Update(v);
            }));

            AddBinding(m_LvFactorCom = new ValueBinding<int>(kGroup, "LvFactorCom", s.LandValueFactorCommercial));
            AddBinding(new TriggerBinding<int>(kGroup, "SetLvFactorCom", v =>
            {
                Mod.Instance.Settings.LandValueFactorCommercial = v;
                m_LvFactorCom.Update(v);
            }));

            AddBinding(m_LvFactorInd = new ValueBinding<int>(kGroup, "LvFactorInd", s.LandValueFactorIndustrial));
            AddBinding(new TriggerBinding<int>(kGroup, "SetLvFactorInd", v =>
            {
                Mod.Instance.Settings.LandValueFactorIndustrial = v;
                m_LvFactorInd.Update(v);
            }));

            // --- 等级贡献系数 ---
            AddBinding(m_LevelFactorRes = new ValueBinding<int>(kGroup, "LevelFactorRes", s.LevelFactorResidential));
            AddBinding(new TriggerBinding<int>(kGroup, "SetLevelFactorRes", v =>
            {
                Mod.Instance.Settings.LevelFactorResidential = v;
                m_LevelFactorRes.Update(v);
            }));

            AddBinding(m_LevelFactorCom = new ValueBinding<int>(kGroup, "LevelFactorCom", s.LevelFactorCommercial));
            AddBinding(new TriggerBinding<int>(kGroup, "SetLevelFactorCom", v =>
            {
                Mod.Instance.Settings.LevelFactorCommercial = v;
                m_LevelFactorCom.Update(v);
            }));

            AddBinding(m_LevelFactorInd = new ValueBinding<int>(kGroup, "LevelFactorInd", s.LevelFactorIndustrial));
            AddBinding(new TriggerBinding<int>(kGroup, "SetLevelFactorInd", v =>
            {
                Mod.Instance.Settings.LevelFactorIndustrial = v;
                m_LevelFactorInd.Update(v);
            }));

            // === UI 外观参数 (6: 3 value + 3 trigger) ===
            // --- 面板宽度持久化 ---
            AddBinding(m_UIMenuWidth = new ValueBinding<int>(kGroup, "UIMenuWidth", s.UIMenuPanelWidth));
            AddBinding(new TriggerBinding<int>(kGroup, "SetUIMenuWidth", v =>
            {
                Mod.Instance.Settings.UIMenuPanelWidth = v;
                m_UIMenuWidth.Update(v);
            }));

            AddBinding(m_UIDetailWidth = new ValueBinding<int>(kGroup, "UIDetailWidth", s.UIDetailPanelWidth));
            AddBinding(new TriggerBinding<int>(kGroup, "SetUIDetailWidth", v =>
            {
                Mod.Instance.Settings.UIDetailPanelWidth = v;
                m_UIDetailWidth.Update(v);
            }));

            AddBinding(m_UIPanelHeight = new ValueBinding<int>(kGroup, "UIPanelHeight", s.UIPanelHeight));
            AddBinding(new TriggerBinding<int>(kGroup, "SetUIPanelHeight", v =>
            {
                Mod.Instance.Settings.UIPanelHeight = v;
                m_UIPanelHeight.Update(v);
            }));

            // --- Dashboard 默认展开区块（只读 GetterValueBinding，从 Settings 读取） ---
            AddUpdateBinding(new GetterValueBinding<bool>(kGroup, "DashDefaultCityStats",
                () => Mod.Instance?.Settings?.DashboardDefaultCityStats ?? true));
            AddUpdateBinding(new GetterValueBinding<bool>(kGroup, "DashDefaultResidential",
                () => Mod.Instance?.Settings?.DashboardDefaultResidential ?? true));
            AddUpdateBinding(new GetterValueBinding<bool>(kGroup, "DashDefaultCommercial",
                () => Mod.Instance?.Settings?.DashboardDefaultCommercial ?? true));
            AddUpdateBinding(new GetterValueBinding<bool>(kGroup, "DashDefaultActivity",
                () => Mod.Instance?.Settings?.DashboardDefaultActivity ?? true));
            AddUpdateBinding(new GetterValueBinding<bool>(kGroup, "DashDefaultMisc",
                () => Mod.Instance?.Settings?.DashboardDefaultMisc ?? true));

            // === Dashboard 只读指标 (8 GetterValueBinding) ===
            // 注意：Q2 系统在 SystemReplacer.Apply() 中注册，此时可能尚未创建
            // m_Q2System 通过 OnUpdate 懒加载获取，GetterValueBinding lambda 每次读取字段当前值

            AddUpdateBinding(new GetterValueBinding<int>(kGroup, "TotalHouseholds",
                () => m_Q2System?.TotalHouseholds ?? 0));
            AddUpdateBinding(new GetterValueBinding<int>(kGroup, "RentedHouseholds",
                () => m_Q2System?.RentedHouseholds ?? 0));
            AddUpdateBinding(new GetterValueBinding<int>(kGroup, "HomelessCount",
                () => m_Q2System?.HomelessCount ?? 0));
            AddUpdateBinding(new GetterValueBinding<int>(kGroup, "MovingAwayCount",
                () => m_Q2System?.MovingAwayCount ?? 0));
            AddUpdateBinding(new GetterValueBinding<int>(kGroup, "SeekerHousedCount",
                () => m_Q2System?.SeekerHousedCount ?? 0));
            AddUpdateBinding(new GetterValueBinding<int>(kGroup, "SeekerHomelessCount",
                () => m_Q2System?.SeekerHomelessCount ?? 0));
            AddUpdateBinding(new GetterValueBinding<int>(kGroup, "HighRentBuildingCount",
                () => m_Q2System?.HighRentBuildingCount ?? 0));
            AddUpdateBinding(new GetterValueBinding<int>(kGroup, "PetCount",
                () => m_Q2System?.PetCount ?? 0));

            // === Dashboard 扩展指标 (13 GetterValueBinding) ===
            // --- 住宅空置率（从 CountResidentialPropertySystem 缓存读取） ---
            AddUpdateBinding(new GetterValueBinding<int>(kGroup, "FreeResLow",
                () => m_Q2System?.FreeResLow ?? 0));
            AddUpdateBinding(new GetterValueBinding<int>(kGroup, "FreeResMed",
                () => m_Q2System?.FreeResMed ?? 0));
            AddUpdateBinding(new GetterValueBinding<int>(kGroup, "FreeResHigh",
                () => m_Q2System?.FreeResHigh ?? 0));
            AddUpdateBinding(new GetterValueBinding<int>(kGroup, "TotalResLow",
                () => m_Q2System?.TotalResLow ?? 0));
            AddUpdateBinding(new GetterValueBinding<int>(kGroup, "TotalResMed",
                () => m_Q2System?.TotalResMed ?? 0));
            AddUpdateBinding(new GetterValueBinding<int>(kGroup, "TotalResHigh",
                () => m_Q2System?.TotalResHigh ?? 0));

            // --- 商业活动（从 CountCompanyDataSystem 缓存读取） ---
            AddUpdateBinding(new GetterValueBinding<int>(kGroup, "TotalCommercial",
                () => m_Q2System?.TotalCommercial ?? 0));
            AddUpdateBinding(new GetterValueBinding<int>(kGroup, "CommercialPropertyless",
                () => m_Q2System?.CommercialPropertyless ?? 0));

            // --- 人口活动（从 ResidentPurposeCounterSystem 缓存读取） ---
            AddUpdateBinding(new GetterValueBinding<int>(kGroup, "ShoppingCount",
                () => m_Q2System?.ShoppingCount ?? 0));
            AddUpdateBinding(new GetterValueBinding<int>(kGroup, "LeisureCount",
                () => m_Q2System?.LeisureCount ?? 0));
            AddUpdateBinding(new GetterValueBinding<int>(kGroup, "GoingToWorkCount",
                () => m_Q2System?.GoingToWorkCount ?? 0));
            AddUpdateBinding(new GetterValueBinding<int>(kGroup, "GoingHomeCount",
                () => m_Q2System?.GoingHomeCount ?? 0));

            // --- 通勤者 ---
            AddUpdateBinding(new GetterValueBinding<int>(kGroup, "CommuterCount",
                () => m_Q2System?.CommuterCount ?? 0));

            // === 重置按钮 Triggers (2) ===
            AddBinding(new TriggerBinding(kGroup, "ResetRentControl", () =>
            {
                var settings = Mod.Instance.Settings;
                // 租金与寻路核心参数
                settings.RentMultiplierResidential = 100;
                settings.RentMultiplierCommercial = 100;
                settings.RentMultiplierIndustrial = 100;
                settings.LandValueEnvironmentEffect = 40;
                settings.ServiceBonusCapMultiplier = 100;
                // 扩展租金参数
                settings.LandValueFactorResidential = 100;
                settings.LandValueFactorCommercial = 100;
                settings.LandValueFactorIndustrial = 100;
                settings.LevelFactorResidential = 100;
                settings.LevelFactorCommercial = 100;
                settings.LevelFactorIndustrial = 100;

                // 同步 ValueBindings — 核心参数
                m_RentMultRes.Update(100);
                m_RentMultCom.Update(100);
                m_RentMultInd.Update(100);
                m_LandValueEnvEffect.Update(40);
                m_ServiceBonusCap.Update(100);
                // 同步 ValueBindings — 扩展租金参数
                m_LvFactorRes.Update(100);
                m_LvFactorCom.Update(100);
                m_LvFactorInd.Update(100);
                m_LevelFactorRes.Update(100);
                m_LevelFactorCom.Update(100);
                m_LevelFactorInd.Update(100);
            }));

            AddBinding(new TriggerBinding(kGroup, "ResetPathfinding", () =>
            {
                var settings = Mod.Instance.Settings;
                settings.ShoppingMaxCost = 8000f;
                settings.LeisureMaxCost = 12000f;
                settings.EmergencyMaxCost = 17000f;
                settings.FindJobMaxCost = 200000f;
                settings.FindHomeMaxCost = 200000f;
                settings.FindSchoolElementaryMaxCost = 10000f;

                m_ShoppingMaxCost.Update(8000f);
                m_LeisureMaxCost.Update(12000f);
                m_EmergencyMaxCost.Update(17000f);
                m_FindJobMaxCost.Update(200000f);
                m_FindHomeMaxCost.Update(200000f);
                m_FindSchoolElemMaxCost.Update(10000f);
            }));

            // === 水体工具 Bindings (8) ===
            // --- 面板展开状态 ---
            AddBinding(m_WaterToolsOpen = new ValueBinding<bool>(kGroup, "WaterToolsOpen", false));
            AddBinding(new TriggerBinding<bool>(kGroup, "SetWaterToolsOpen", v => m_WaterToolsOpen.Update(v)));

            // --- 海平面值（優先讀 WaterSystem.SeaLevel，屬性≈0 的舊存檔回退到 WaterSourceData 海水源，結果快取）---
            AddUpdateBinding(new GetterValueBinding<float>(kGroup, "SeaLevel",
                () => GetActualSeaLevel()));

            // --- 设置海平面值（修改属性，SeaLevel setter 会自动调用 UpdateSeaLevel） ---
            // 注意：滑块拖动时高频触发，不可在此写日志（Colossal 日志系统会 NRE）
            AddBinding(new TriggerBinding<float>(kGroup, "SetSeaLevel", v =>
            {
                if (m_WaterSystem != null && m_WaterSystem.Loaded)
                {
                    m_WaterSystem.SeaLevel = v;
                    // 锁定状态下同步更新锁定目标值，避免下一帧 OnUpdate 回写旧值
                    if (m_SeaLevelLocked.value)
                        m_LockedSeaLevelValue = v;
                }
            }));

            // --- 应用海平面（GPU 重置水面至海平面高度） ---
            AddBinding(new TriggerBinding(kGroup, "ApplySeaLevel", () =>
            {
                if (m_WaterSystem != null)
                {
                    m_WaterSystem.ResetToSealevel();
                    ModLog.Ok(Tag, $"海平面已应用: {m_WaterSystem.SeaLevel:F1}m");
                }
            }));

            // --- 重置水面（清除所有水面，从水源重新模拟） ---
            AddBinding(new TriggerBinding(kGroup, "ResetWater", () =>
            {
                if (m_WaterSystem != null)
                {
                    m_WaterSystem.Restart();
                    // 水面重建後海水源可能變動，失效回退快取
                    m_FallbackSeaLevelCached = false;
                    ModLog.Ok(Tag, "水面已重置，将从水源重新模拟");
                }
            }));

            // --- [DISABLED] 水模拟速度 Bindings ---
            // 因原版 Simulate() 每帧强制 speed=1 与 Mod 持久化回写冲突导致 UI 横跳，暂时禁用。
            // 保留 binding 名称（前端仍有引用），但使用固定值避免错误。
            AddUpdateBinding(new GetterValueBinding<int>(kGroup, "WaterSimSpeed",
                () => m_WaterSystem?.WaterSimSpeed ?? 1));
            AddBinding(new TriggerBinding<int>(kGroup, "SetWaterSimSpeed", v =>
            {
                // 暂不处理：原版 Simulate() 会覆盖任何手动设定值
            }));

            // === 海平面锁定 Bindings (3) ===
            AddBinding(m_SeaLevelLocked = new ValueBinding<bool>(kGroup, "SeaLevelLocked", false));
            AddBinding(new TriggerBinding<bool>(kGroup, "SetSeaLevelLocked", v =>
            {
                m_SeaLevelLocked.Update(v);
                if (v && m_WaterSystem != null && m_WaterSystem.Loaded)
                {
                    // 锁定时记录当前海平面值
                    m_LockedSeaLevelValue = m_WaterSystem.SeaLevel;
                    ModLog.Ok(Tag, $"海平面已锁定: {m_LockedSeaLevelValue:F1}m");
                }
                else if (!v)
                {
                    ModLog.Info(Tag, "海平面锁定已解除");
                }
            }));

            // 锁定海平面目标值的只读回显（锁定态修改目标值在 SetSeaLevel 处理）
            AddUpdateBinding(new GetterValueBinding<float>(kGroup, "LockedSeaLevel",
                () => m_LockedSeaLevelValue));

            ModLog.Ok(Tag, "MapExtUISystem 已创建");
        }

        #endregion

        #region System Loop

        protected override void OnUpdate()
        {
            // === 系统懒加载（OnCreate 时尚未注册） ===
            if (m_Q2System == null)
                m_Q2System = World.GetExistingSystemManaged<Q2_CityStatsSystem>();
            if (m_WaterSystem == null)
                m_WaterSystem = World.GetExistingSystemManaged<WaterSystem>();

            // GetterValueBinding 的自动更新由 base.OnUpdate() 处理
            base.OnUpdate();

            // === 海平面锁定：在 base.OnUpdate 后强制回写 ===
            if (m_SeaLevelLocked.value && m_WaterSystem != null && m_WaterSystem.Loaded)
            {
                float current = m_WaterSystem.SeaLevel;
                if (System.Math.Abs(current - m_LockedSeaLevelValue) > 0.01f)
                {
                    m_WaterSystem.SeaLevel = m_LockedSeaLevelValue;
                }
            }

            // === SeaLevel 诊断日志（延迟到 Loaded=true 后才输出）===
            if (!m_SeaLevelDiagLogged && m_WaterSystem != null && m_WaterSystem.Loaded)
            {
                m_SeaLevelDiagLogged = true;
                float actualSL = GetActualSeaLevel();
                ModLog.Info(Tag, $"[Diag] WaterSystem.Loaded=True, " +
                    $"SeaLevel(property)={m_WaterSystem.SeaLevel:F2}m, " +
                    $"SeaLevel(actual)={actualSL:F2}m, " +
                    $"WaterSimSpeed={m_WaterSystem.WaterSimSpeed}");
            }

            // === UI 外观参数脏检查（无论面板是否打开都必须同步） ===
            var s = Mod.Instance.Settings;

            if (m_UIMenuWidth.value != s.UIMenuPanelWidth)
                m_UIMenuWidth.Update(s.UIMenuPanelWidth);

            if (m_UIDetailWidth.value != s.UIDetailPanelWidth)
                m_UIDetailWidth.Update(s.UIDetailPanelWidth);

            if (m_UIPanelHeight.value != s.UIPanelHeight)
                m_UIPanelHeight.Update(s.UIPanelHeight);

            // 面板关闭时跳过调参脏检查（零开销）
            if (!m_PanelOpen.value) return;

            // === 反向同步：检测 Options UI 是否修改了值 ===

            // --- 租金核心参数 ---
            if (m_RentMultRes.value != s.RentMultiplierResidential)
                m_RentMultRes.Update(s.RentMultiplierResidential);

            if (m_RentMultCom.value != s.RentMultiplierCommercial)
                m_RentMultCom.Update(s.RentMultiplierCommercial);

            if (m_RentMultInd.value != s.RentMultiplierIndustrial)
                m_RentMultInd.Update(s.RentMultiplierIndustrial);

            if (m_LandValueEnvEffect.value != s.LandValueEnvironmentEffect)
                m_LandValueEnvEffect.Update(s.LandValueEnvironmentEffect);

            if (m_ServiceBonusCap.value != s.ServiceBonusCapMultiplier)
                m_ServiceBonusCap.Update(s.ServiceBonusCapMultiplier);

            // --- 寻路核心参数 ---
            if (m_ShoppingMaxCost.value != s.ShoppingMaxCost)
                m_ShoppingMaxCost.Update(s.ShoppingMaxCost);

            if (m_LeisureMaxCost.value != s.LeisureMaxCost)
                m_LeisureMaxCost.Update(s.LeisureMaxCost);

            // --- 寻路扩展参数 ---
            if (m_EmergencyMaxCost.value != s.EmergencyMaxCost)
                m_EmergencyMaxCost.Update(s.EmergencyMaxCost);

            if (m_FindJobMaxCost.value != s.FindJobMaxCost)
                m_FindJobMaxCost.Update(s.FindJobMaxCost);

            if (m_FindHomeMaxCost.value != s.FindHomeMaxCost)
                m_FindHomeMaxCost.Update(s.FindHomeMaxCost);

            if (m_FindSchoolElemMaxCost.value != s.FindSchoolElementaryMaxCost)
                m_FindSchoolElemMaxCost.Update(s.FindSchoolElementaryMaxCost);

            // --- 扩展租金参数 ---
            if (m_LvFactorRes.value != s.LandValueFactorResidential)
                m_LvFactorRes.Update(s.LandValueFactorResidential);

            if (m_LvFactorCom.value != s.LandValueFactorCommercial)
                m_LvFactorCom.Update(s.LandValueFactorCommercial);

            if (m_LvFactorInd.value != s.LandValueFactorIndustrial)
                m_LvFactorInd.Update(s.LandValueFactorIndustrial);

            if (m_LevelFactorRes.value != s.LevelFactorResidential)
                m_LevelFactorRes.Update(s.LevelFactorResidential);

            if (m_LevelFactorCom.value != s.LevelFactorCommercial)
                m_LevelFactorCom.Update(s.LevelFactorCommercial);

            if (m_LevelFactorInd.value != s.LevelFactorIndustrial)
                m_LevelFactorInd.Update(s.LevelFactorIndustrial);
        }

        #endregion

        #region Helpers

        /// <summary>
        /// 获取实际海平面高度。
        /// 優先使用 WaterSystem.SeaLevel（引擎控制值，使用者修改後立即生效）；
        /// 當屬性 ≈ 0（舊存檔無 NewWaterSources 格式標籤、未反序列化此欄位）時，
        /// 回退為查詢 WaterSourceData 海水源 (m_ConstantDepth == 2) 的 Transform.y 最小值。
        /// 回退查詢結果會快取（水源不變時無需每幀掃描），ResetWater / 新會話時失效重查。
        /// </summary>
        private float GetActualSeaLevel()
        {
            if (m_WaterSystem == null) return 0f;

            float propertyValue = m_WaterSystem.SeaLevel;
            if (propertyValue > 0.01f)
                return propertyValue;

            // --- 舊存檔回退（結果快取，避免每幀 ToEntityArray 分配與實體掃描） ---
            if (m_FallbackSeaLevelCached)
                return m_FallbackSeaLevel;

            float result = 0f;
            if (!m_WaterSourceQuery.IsEmptyIgnoreFilter)
            {
                var entities = m_WaterSourceQuery.ToEntityArray(Allocator.Temp);
                float minSeaLevel = float.MaxValue;
                bool found = false;

                for (int i = 0; i < entities.Length; i++)
                {
                    var src = EntityManager.GetComponentData<WaterSourceData>(entities[i]);
                    if (src.m_ConstantDepth == kSeaWaterSourceType)
                    {
                        var transform = EntityManager.GetComponentData<Game.Objects.Transform>(entities[i]);
                        minSeaLevel = math.min(minSeaLevel, transform.m_Position.y);
                        found = true;
                    }
                }
                entities.Dispose();

                if (found)
                    result = minSeaLevel;
            }

            m_FallbackSeaLevel = result;
            m_FallbackSeaLevelCached = true;
            return result;
        }

        #endregion
    }
}
