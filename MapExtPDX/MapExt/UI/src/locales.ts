// locales.ts - MapExt 英/简/繁三语文本字典
// 使用游戏引擎内置的 activeLocale binding 检测语言

import { bindValue, useValue } from "cs2/api";

// 游戏内置 binding：返回 "en-US", "zh-HANS" 等
const activeLocale$ = bindValue<string>("app", "activeLocale");

export const locales = {
    en: {
        // === 核心参数 ===
        rentRes: "Multiplier for Residential rent calculation. 100% = vanilla equivalent. Lower values reduce rent across all residential buildings.",
        rentCom: "Multiplier for Commercial rent calculation. 100% = vanilla equivalent. Lower values help commercial businesses survive in high-land-value areas.",
        rentInd: "Multiplier for Industrial rent calculation. 100% = vanilla equivalent. Lower values help factories survive.",
        envFactor: "Controls how much environmental factors (attractiveness, telecom, pollution) affect road and background land values (active in all modes, including vanilla size; also affects park overlay district upkeep in CS2 1.7.0f). 0% still keeps the baseline and service cap (not identical to vanilla); 40% = default.",
        svcBonus: "Scales the upper limit of service coverage bonuses (healthcare, police, etc.) to land values.",
        shopMax: "Max travel cost citizens are willing to endure for shopping.\nRecommended: 14km/28km: 8000 | 57km/114km: 8000~12000",
        leisureMax: "Max travel cost citizens are willing to endure for leisure.\nRecommended: 14km/28km: 8000~12000 | 57km/114km: 12000~20000",
        reset: "Reset Defaults",
        panelTitle: "MapExt Dashboard",
        mapSizeLabel: "MapSize",
        rentControlTitle: "Rent Control",
        pathfindingTitle: "Pathfinding",
        shoppingLabel: "Shopping",
        leisureLabel: "Leisure",

        // === Dashboard ===
        dashboardTitle: "City Stats",
        totalHouseholds: "Households",
        rentedHouseholds: "Housed",
        homelessCount: "Homeless",
        movingAwayCount: "Moving Away",
        seekerHoused: "Seekers (Housed)",
        seekerHomeless: "Seekers (Homeless)",
        highRentBuildings: "High Rent Bldgs",
        petCount: "Pets",

        // === 扩展租金参数 ===
        lvFactorRes: "Land value contribution to residential rent. 100% = full contribution. Lower values decouple rent from land price.",
        lvFactorCom: "Land value contribution to commercial rent. 100% = full contribution.",
        lvFactorInd: "Land value contribution to industrial rent. 100% = full contribution.",
        levelFactorRes: "Building level contribution to residential rent. Higher-level buildings charge more rent at 100%.",
        levelFactorCom: "Building level contribution to commercial rent. 100% = vanilla scaling.",
        levelFactorInd: "Building level contribution to industrial rent. 100% = vanilla scaling.",

        // === Dashboard 扩展 ===
        residentialTitle: "Residential Market",
        commercialTitle: "Commercial Market",
        activityTitle: "Population Activity",
        resDensityLow: "Low",
        resDensityMed: "Medium",
        resDensityHigh: "High",
        resVacant: "Vacant",
        resTotal: "Total",
        resVacancyRate: "Vacancy",
        totalCommercial: "Active Shops",
        commercialPropertyless: "Seeking Property",
        shoppingCount: "Shopping",
        leisureCount: "Leisure",
        goingToWork: "Commuting",
        goingHome: "Returning Home",
        commuterCount: "Commuters",
        miscTitle: "Misc",

        // === 水体工具 ===
        waterToolsTitle: "Water Tools",
        seaLevelLabel: "Sea Level",
        seaLevelTip: "Current sea level height. Adjust and click Apply to reset water surface to this height.",
        seaLevelPrecise: "Height",
        applySeaLevel: "Apply Sea Level",
        resetWater: "Reset Water",
        waterSimSpeedLabel: "Water Sim Speed",
        waterSimPaused: "Paused",
        waterSimSpeedHint: "Higher values speed up water generation but increase GPU load. Use 1x for normal play.",
        lockSeaLevel: "Lock Sea Level",
        lockSeaLevelTip: "Lock sea level to prevent water simulation from changing it. The locked value updates when you set a new sea level.",

        // === Tooltips ===
        totalHouseholdsTip: "Total number of household entities in the city (both housed and homeless).",
        rentedHouseholdsTip: "Percentage of households that have successfully rented or owned a home. High rate indicates stable housing.",
        homelessCountTip: "Number of households without a home. They may cluster in parks. If high, try reducing residential rents or building lower density housing.",
        movingAwayCountTip: "Number of households currently leaving the city due to high living costs or lack of jobs.",
        seekerHousedTip: "Housed households currently searching for a better or cheaper home to move into.",
        seekerHomelessTip: "Homeless households actively searching for any vacant residential properties in the city.",
        highRentBuildingsTip: "Number of buildings currently displaying the 'High Rent' warning icon. Players can reduce Residential Rent Multiplier to help.",
        resDensityLowTip: "Vacant units / Total units (Vacancy Rate) for Low Density Residential zoning.",
        resDensityMedTip: "Vacant units / Total units (Vacancy Rate) for Medium Density Residential zoning.",
        resDensityHighTip: "Vacant units / Total units (Vacancy Rate) for High Density Residential zoning.",
        totalCommercialTip: "Total number of commercial companies that currently occupy a building.",
        commercialPropertylessTip: "Commercial companies that have spawned but cannot find a vacant building. Build more commercial zones.",
        shoppingCountTip: "Citizens currently traveling to shop or actively shopping.",
        leisureCountTip: "Citizens currently seeking or enjoying leisure activities (parks, landmarks, etc.).",
        goingToWorkTip: "Citizens currently traveling to their workplace.",
        goingHomeTip: "Citizens currently returning back to their residential homes.",
        commuterCountTip: "Workers commuting into your city from outside connections (highway, train, etc.).",
        petCountTip: "Total number of household pets in the city.",
        applySeaLevelTip: "Forces all water nodes to instantly adjust to the specified Sea Level.",
        resetWaterTip: "Resets the water simulation completely to clear up glitched waves or flooding.",
        mapSizeTip: "Playable map edge length (in meters) for the currently applied mode.",
        statusTip: "Indicates whether MapExt systems are running normally.",
        rentControlMenuTip: "Open Rent Control details to adjust residential, commercial and industrial rent multipliers.",
        pathfindingMenuTip: "Open Pathfinding details to adjust citizens' max travel cost limits for shopping and leisure.",
        waterToolsMenuTip: "Open Water Tools details to manage sea levels, lock sea height, or reset water.",

        // === Pathfinding Extended ===
        emergencyLabel: "Hospital/Crime",
        findJobLabel: "Find Job",
        findHomeLabel: "Find Home",
        findSchoolLabel: "School",
        emergencyMax: "Max pathfind cost for citizens seeking hospitals or committing crimes, and personal cars/taxis heading to emergency shelters.\nDefault: 17000 (max 200000)",
        findJobMax: "Max pathfind cost for citizens seeking employment and commuting to work (with related pathing groups enabled).\nHigher values allow longer commutes. Default: 200000",
        findHomeMax: "Max pathfind cost for all home-searching households (moving and homeless). With the related pathing groups enabled, it also applies to essential trips (home/school), moving away, and park overlay leisure trips.\nDefault: 200000",
        findSchoolMax: "Max pathfind cost for children finding an elementary school.\nDefault: 10000",
        pathfindingOptionHint: "More pathfinding options (Company Delivery, High School, College, University) are available in Options > 🅼 MapExt > EconomyEX > Pathfinding Cost Limits.",
        disabledByEcoMaster: "Inactive in this session: the Economy Master Switch is off. Enable it in Options and restart the game to take effect.",
        disabledNeedHouseholdProp: "Inactive in this session: \"Household, Property and Rent Systems\" is off or auto-disabled by a conflicting mod. Enable it in Options and restart the game to take effect.",
        disabledNeedResBuyerOrDownAI: "Inactive in this session: both \"Consumer and Service Pathing Systems\" and \"Vehicle AI and Pathfind Systems\" are off or auto-disabled. Enable at least one in Options and restart the game.",
        disabledNeedDownAI: "Inactive in this session: \"Vehicle AI and Pathfind Systems\" is off or auto-disabled by a conflicting mod. Enable it in Options and restart the game to take effect.",
        disabledNeedFindJobGroup: "Inactive in this session: none of the Job Search, Consumer & Service, Resident AI, or Vehicle AI groups are active. Enable at least one in Options and restart the game.",
        disabledNeedFindHomeGroup: "Inactive in this session: none of the Household & Rent, Consumer & Service, Resident AI, or Vehicle AI groups are active. Enable at least one in Options and restart the game.",

        // === 读档与开新城界面的模式提示 ===
        // 占位符：{SIZE} 尺寸标、{CURRENT} 本会话尺寸、{CONFIGURED} 设置里选的尺寸
        menuVanillaSaveTag: "{SIZE} (vanilla)",
        menuSaveMatch: "Matches current MapExt mode. Ready to load.",
        menuSaveConvertible: "Current MapExt mode is {CURRENT}. Click to convert.",
        menuSaveConvertibleWhenEnabled: "Doesn't match MapExt mode ({CURRENT}); can't load.",
        menuSaveMismatch: "Doesn't match MapExt mode ({CURRENT}); can't load.",
        menuSaveUnchecked: "Doesn't match MapExt mode ({CURRENT}); check off (may corrupt).",
        menuSaveDegradedConfirm: "MapExt partially failed; confirmation required.",
        menuSaveDegradedBlocked: "MapExt partially failed; can't load this save.",
        menuMapMatch: "Matches current MapExt mode. Ready to start.",
        menuMapConvertible: "Current MapExt mode is {CURRENT}. Click to convert.",
        menuMapStretched: "Current MapExt mode is {CURRENT}; terrain will stretch.",
        menuMapMismatch: "Doesn't match MapExt mode ({CURRENT}); can't start.",
        menuMapUnchecked: "Doesn't match MapExt mode ({CURRENT}); size check off.",
        menuMapUnknown: "MapExt can't read size from area; checked on load.",
        menuMapDegradedConfirm: "MapExt partially failed; confirmation required.",
        menuMapDegradedBlocked: "MapExt partially failed; vanilla map blocked.",
        menuHintEnableConversion: "Turn on \"⚠ Map Extension Conversion\" to convert.",
        menuRestartPending: "{CONFIGURED} selected (restart to apply); now {CURRENT}.",
    },
    zh: {
        // === 核心参数 ===
        rentRes: "住宅租金乘数（影响所有住宅租金计算）。100% 为原版倍率。降低可缓解高地价导致的高租金问题。",
        rentCom: "商业租金乘数。100% 为原版倍率。适当降低可帮助商铺在繁华地段生存。",
        rentInd: "工业租金乘数。100% 为原版倍率。",
        envFactor: "环境地价系数：控制地形吸引力、电信、污染等环境因素对道路与背景地价的影响比例（全模式含原版尺寸生效，CS2 1.7.0f 起同时影响公园叠加区维护费）。0% 仍保留基线与服务加成上限（不等效于原版）；40% 为默认推荐。",
        svcBonus: "服务加成上限乘数：调整医疗、警察等城市服务对地价的加成上限倍率。",
        shopMax: "市民购物寻路最大成本上限。值越高允许走得越远。\n推荐值：14km/28km 选 8000 | 57km/114km 选 8000~12000",
        leisureMax: "市民休闲观光寻路最大成本上限。值越高允许走得越远。\n推荐值：14km/28km 选 8000~12000 | 57km/114km 选 12000~20000",
        reset: "恢复默认值",
        panelTitle: "MapExt 控制面板",
        mapSizeLabel: "地图尺寸",
        rentControlTitle: "租金调控",
        pathfindingTitle: "寻路参数",
        shoppingLabel: "购物",
        leisureLabel: "休闲",

        // === Dashboard ===
        dashboardTitle: "城市统计",
        totalHouseholds: "总家庭",
        rentedHouseholds: "已租住",
        homelessCount: "无家可归",
        movingAwayCount: "正在搬离",
        seekerHoused: "找房（有房）",
        seekerHomeless: "找房（流浪）",
        highRentBuildings: "高租金建筑",
        petCount: "宠物",

        // === 扩展租金参数 ===
        lvFactorRes: "住宅地价贡献系数：控制地价在住宅租金公式中的占比。100% = 完全贡献，降低可使租金与地价脱钩。",
        lvFactorCom: "商业地价贡献系数：控制地价在商业租金公式中的占比。100% = 完全贡献。",
        lvFactorInd: "工业地价贡献系数：控制地价在工业租金公式中的占比。100% = 完全贡献。",
        levelFactorRes: "住宅等级贡献系数：建筑等级越高，租金在 100% 时越贵。降低可削弱升级对租金的影响。",
        levelFactorCom: "商业等级贡献系数：100% = 原版等级缩放。",
        levelFactorInd: "工业等级贡献系数：100% = 原版等级缩放。",

        // === Dashboard 扩展 ===
        residentialTitle: "住宅市场",
        commercialTitle: "商业市场",
        activityTitle: "人口活动",
        resDensityLow: "低密度",
        resDensityMed: "中密度",
        resDensityHigh: "高密度",
        resVacant: "空置",
        resTotal: "总数",
        resVacancyRate: "空置率",
        totalCommercial: "有店铺商家",
        commercialPropertyless: "等待入驻",
        shoppingCount: "购物中",
        leisureCount: "休闲中",
        goingToWork: "上班途中",
        goingHome: "回家途中",
        commuterCount: "外来通勤",
        miscTitle: "其他",

        // === 水体工具 ===
        waterToolsTitle: "水体工具",
        seaLevelLabel: "海平面",
        seaLevelTip: "当前海平面高度。调整后点击“应用海平面”将水面重置到此高度。",
        seaLevelPrecise: "精确高度",
        applySeaLevel: "应用海平面",
        resetWater: "重置水面",
        waterSimSpeedLabel: "水模拟速度",
        waterSimPaused: "已暂停",
        waterSimSpeedHint: "提高速度可加快水体生成，但会增加 GPU 负载。正常游玩请保持 1x。",
        lockSeaLevel: "锁定海平面",
        lockSeaLevelTip: "锁定海平面高度，防止水体模拟改变它。设置新海平面时锁定值会自动更新。",

        // === Tooltips ===
        totalHouseholdsTip: "城市中的总家庭数（包括已租住和无家可归的家庭）。",
        rentedHouseholdsTip: "已成功租住或拥有住房的家庭比例。高比例意味着大部分市民居有其屋。",
        homelessCountTip: "目前处于流浪状态的家庭数（可能聚集在公园）。过高时建议降低住宅租金或建设低密度住宅。",
        movingAwayCountTip: "当前因生活成本过高或找不到工作而正在搬离城市的家庭数。",
        seekerHousedTip: "已有住房但因为租金过高或想要换房而正在重新寻找住宅的家庭数。",
        seekerHomelessTip: "无家可归并正积极在城市中寻找空置住房的家庭数。",
        highRentBuildingsTip: "当前显示“租金过高”警告图标的建筑数量。可通过调低“住宅租金乘数”来改善。",
        resDensityLowTip: "低密度住宅的空置单元数 / 总单元数（以及空置率）。",
        resDensityMedTip: "中密度住宅的空置单元数 / 总单元数（以及空置率）。",
        resDensityHighTip: "高密度住宅的空置单元数 / 总单元数（以及空置率）。",
        totalCommercialTip: "当前已成功入驻建筑并处于营业状态的商业公司总数。",
        commercialPropertylessTip: "已成立但未能找到空置店铺的商业公司。建议规划更多商业区。",
        shoppingCountTip: "当前正在前往购物或正在商铺内采购的市民数量。",
        leisureCountTip: "当前正在寻找或正在享受休闲娱乐（公园、地标等）的市民数量。",
        goingToWorkTip: "当前正在前往工作岗位的上班族数量。",
        goingHomeTip: "当前正在返回住宅家中的市民数量。",
        commuterCountTip: "从外界交通（高速、火车等）通勤进入本市工作的外来务工人员数量。",
        petCountTip: "城市中所有家庭拥有的宠物总数。",
        applySeaLevelTip: "强制所有水体节点立即调整并对齐到指定的“海平面”高度。",
        resetWaterTip: "完全重置水体模拟，用以清除异常波浪、局部积水或突发洪水。",
        mapSizeTip: "当前已应用模式的可玩地图边长（米）。",
        statusTip: "显示 MapExt 扩展系统当前的运行状态是否正常。",
        rentControlMenuTip: "打开租金控制详情以调整住宅、商业和工业的租金乘数。",
        pathfindingMenuTip: "打开寻路参数详情以调整市民在购物和休闲时的最大出行意愿成本限制。",
        waterToolsMenuTip: "打开水体工具详情以调节、应用或锁定海平面及重置水面。",

        // === 寻路扩展 ===
        emergencyLabel: "就医/犯罪",
        findJobLabel: "找工作",
        findHomeLabel: "找房",
        findSchoolLabel: "找学校",
        emergencyMax: "市民生病就医、犯罪及私家车/出租车前往避难所的最大寻路成本上限。\n默认值：17000（上限 200000）",
        findJobMax: "市民找工作及上班通勤（启用相关寻路系统组后）的最大寻路成本上限。值越高允许更远的通勤距离。\n默认值：200000",
        findHomeMax: "全部找房家庭（含常规搬家与流浪家庭）的最大寻路成本上限；启用相关寻路系统组后，也用于回家、上学等刚需出行、搬离城市及公园叠加区休闲出行。\n默认值：200000",
        findSchoolMax: "孩子找小学的最大寻路成本。\n默认值：10000",
        pathfindingOptionHint: "更多寻路参数（公司货运、高中、学院(大专)、大学）请前往 选项 > 🅜 大地图 > 经济修复与优化 > 寻路成本上限 调节。",
        disabledByEcoMaster: "本次运行未生效：经济系统修复总开关已关闭。请在选项中开启并重启游戏后生效。",
        disabledNeedHouseholdProp: "本次运行未生效：“找房与租金系统组”未开启或因冲突模组自动停用。请在选项中开启并重启游戏后生效。",
        disabledNeedResBuyerOrDownAI: "本次运行未生效：“消费采购与服务覆盖寻路系统组”与“载具 AI 与寻路系统组”均未开启或已自动停用。请在选项中至少开启其一并重启游戏后生效。",
        disabledNeedDownAI: "本次运行未生效：“载具 AI 与寻路系统组”未开启或因冲突模组自动停用。请在选项中开启并重启游戏后生效。",
        disabledNeedFindJobGroup: "本次运行未生效：找工作、消费采购与服务覆盖、居民 AI 与载具 AI 系统组均未开启或已自动停用。请在选项中至少开启其一并重启游戏后生效。",
        disabledNeedFindHomeGroup: "本次运行未生效：找房与租金、消费采购与服务覆盖、居民 AI 与载具 AI 系统组均未开启或已自动停用。请在选项中至少开启其一并重启游戏后生效。",

        // === 读档与开新城界面的模式提示 ===
        menuVanillaSaveTag: "{SIZE}（原版）",
        menuSaveMatch: "符合 MapExt 当前模式设置，可直接加载。",
        menuSaveConvertible: "MapExt 当前模式为 {CURRENT}，点击可确认转换。",
        menuSaveConvertibleWhenEnabled: "与 MapExt 当前模式（{CURRENT}）不符，无法加载。",
        menuSaveMismatch: "与 MapExt 当前模式（{CURRENT}）不符，无法加载。",
        menuSaveUnchecked: "与 MapExt 当前模式（{CURRENT}）不符，已关闭检查（可能损档）。",
        menuSaveDegradedConfirm: "MapExt 本次加载不完整，加载前需确认。",
        menuSaveDegradedBlocked: "MapExt 本次加载不完整，暂无法加载。",
        menuMapMatch: "符合 MapExt 当前模式设置，可直接开始。",
        menuMapConvertible: "MapExt 当前模式为 {CURRENT}，点击可确认转换。",
        menuMapStretched: "MapExt 当前模式为 {CURRENT}，地形将被拉伸（可继续）。",
        menuMapMismatch: "与 MapExt 当前模式（{CURRENT}）不符，无法开始。",
        menuMapUnchecked: "与 MapExt 当前模式（{CURRENT}）不符，已关闭检查。",
        menuMapUnknown: "MapExt 无法按面积判断尺寸，进入后再检查地形。",
        menuMapDegradedConfirm: "MapExt 本次加载不完整，开始前需确认。",
        menuMapDegradedBlocked: "MapExt 本次加载不完整，原版地图暂不可用。",
        menuHintEnableConversion: "开启「⚠ 地图扩展转换」后可转换。",
        menuRestartPending: "已改选 {CONFIGURED}（重启游戏生效），当前仍为 {CURRENT}。",
    },
    zhHant: {
        // === 核心参数 ===
        rentRes: "住宅租金乘數（影響所有住宅租金計算）。100% 為原版倍率。降低可緩解高地價導致的高租金問題。",
        rentCom: "商業租金乘數。100% 為原版倍率。適當降低可幫助商鋪在繁華地段生存。",
        rentInd: "工業租金乘數。100% 為原版倍率。",
        envFactor: "環境地價係數：控制地形吸引力、電信、污染等環境因素對道路與背景地價的影響比例（全模式含原版尺寸生效，CS2 1.7.0f 起同時影響公園疊加區維護費）。0% 仍保留基線與服務加成上限（不等效於原版）；40% 為預設推薦。",
        svcBonus: "服務加成上限乘數：調整醫療、警察等城市服務對地價的加成上限倍率。",
        shopMax: "市民購物尋路最大成本上限。值越高允許走得越遠。\n推薦值：14km/28km 選 8000 | 57km/114km 選 8000~12000",
        leisureMax: "市民休閒觀光尋路最大成本上限。值越高允許走得越遠。\n推薦值：14km/28km 選 8000~12000 | 57km/114km 選 12000~20000",
        reset: "恢復預設值",
        panelTitle: "MapExt 控制面板",
        mapSizeLabel: "地圖尺寸",
        rentControlTitle: "租金調控",
        pathfindingTitle: "路徑參數",
        shoppingLabel: "購物",
        leisureLabel: "休閒",

        // === Dashboard ===
        dashboardTitle: "城市統計",
        totalHouseholds: "總家庭",
        rentedHouseholds: "已租住",
        homelessCount: "無家可歸",
        movingAwayCount: "正在搬離",
        seekerHoused: "找房（有房）",
        seekerHomeless: "找房（流浪）",
        highRentBuildings: "高租金建築",
        petCount: "寵物",

        // === 扩展租金参数 ===
        lvFactorRes: "住宅地價貢獻係數：控制地價在住宅租金公式中的占比。100% = 完全貢獻，降低可使租金與地價脫鉤。",
        lvFactorCom: "商業地價貢獻係數：控制地價在商業租金公式中的占比。100% = 完全貢獻。",
        lvFactorInd: "工業地價貢獻係數：控制地價在工業租金公式中的占比。100% = 完全貢獻。",
        levelFactorRes: "住宅等級貢獻係數：建築等級越高，租金在 100% 時越貴。降低可削弱升級對租金的影響。",
        levelFactorCom: "商業等級貢獻係數：100% = 原版等級縮放。",
        levelFactorInd: "工業等級貢獻係數：100% = 原版等級縮放。",

        // === Dashboard 扩展 ===
        residentialTitle: "住宅市場",
        commercialTitle: "商業市場",
        activityTitle: "人口活動",
        resDensityLow: "低密度",
        resDensityMed: "中密度",
        resDensityHigh: "高密度",
        resVacant: "空置",
        resTotal: "總數",
        resVacancyRate: "空置率",
        totalCommercial: "有店鋪商家",
        commercialPropertyless: "等待入駐",
        shoppingCount: "購物中",
        leisureCount: "休閒中",
        goingToWork: "上班途中",
        goingHome: "回家途中",
        commuterCount: "外來通勤",
        miscTitle: "其他",

        // === 水体工具 ===
        waterToolsTitle: "水體工具",
        seaLevelLabel: "海平面",
        seaLevelTip: "當前海平面高度。調整後點擊“套用海平面”將水面重置到此高度。",
        seaLevelPrecise: "精確高度",
        applySeaLevel: "套用海平面",
        resetWater: "重置水面",
        waterSimSpeedLabel: "水模擬速度",
        waterSimPaused: "已暫停",
        waterSimSpeedHint: "提高速度可加快水體生成，但會增加 GPU 負載。正常遊玩請保持 1x。",
        lockSeaLevel: "鎖定海平面",
        lockSeaLevelTip: "鎖定海平面高度，防止水體模擬改變它。設置新海平面時鎖定值會自動更新。",

        // === Tooltips ===
        totalHouseholdsTip: "城市中的家庭總數（包括已租屋與無家可歸的家庭）。",
        rentedHouseholdsTip: "已成功租屋或擁有住房的家庭比例。高比例代表大部分市民居有其屋。",
        homelessCountTip: "目前處於流浪狀態的家庭數（可能聚集在公園）。過高時建議調低住宅租金或建設低密度住宅。",
        movingAwayCountTip: "當前因生活成本過高或找不到工作而正在搬離城市的家庭數。",
        seekerHousedTip: "已有住房但因為租金過高或想換房而重新尋找住宅的家庭數。",
        seekerHomelessTip: "無家可歸並正積極在城市中尋找空置住房的家庭數。",
        highRentBuildingsTip: "當前顯示“租金過高”警示圖示的建築數量。玩家可調低“住宅租金乘數”以改善此狀況。",
        resDensityLowTip: "低密度住宅的空置單元數 / 總單元數（以及空置率）。",
        resDensityMedTip: "中密度住宅的空置單元數 / 總單元數（以及空置率）。",
        resDensityHighTip: "高密度住宅的空置單元數 / 總單元數（以及空置率）。",
        totalCommercialTip: "當前已成功入駐建築並處於營業狀態的商業公司總數。",
        commercialPropertylessTip: "已成立但未能找到合適店面的商業公司。建議規劃更多商業區。",
        shoppingCountTip: "當前正在前往購物或正在商店內採購的市民數量。",
        leisureCountTip: "當前正在尋找或正在享受休閒娛樂（公園、地標等）的市民數量。",
        goingToWorkTip: "當前正處於通勤前往工作單位途中的上班族數量。",
        goingHomeTip: "當前正在返回住宅家中的市民數量。",
        commuterCountTip: "從聯外交通（高速公路、火車等）通勤進入本市工作的外來勞工數量。",
        petCountTip: "城市中所有家庭擁有的寵物總數。",
        applySeaLevelTip: "強制所有水體節點立即調整並對齊到指定的“海平面”高度。",
        resetWaterTip: "完全重置水體模擬，用以清除異常波浪、局部積水或突發洪水。",
        mapSizeTip: "當前已套用模式的可玩地圖邊長（公尺）。",
        statusTip: "顯示 MapExt 擴充系統當前的運作狀態是否正常。",
        rentControlMenuTip: "打開租金控制詳情以調整住宅、商業和工業的租金乘數。",
        pathfindingMenuTip: "打開路徑參數詳情以調整市民在購物和休閒時的最大出行成本意願限制。",
        waterToolsMenuTip: "打開水體工具詳情以調節、套用或鎖定海平面及重置水面。",

        // === 尋路擴展 ===
        emergencyLabel: "就醫/犯罪",
        findJobLabel: "找工作",
        findHomeLabel: "找房",
        findSchoolLabel: "找學校",
        emergencyMax: "市民生病就醫、犯罪及私家車/計程車前往避難所的最大尋路成本上限。\n預設值：17000（上限 200000）",
        findJobMax: "市民找工作及上班通勤（啟用相關尋路系統組後）的最大尋路成本上限。值越高允許更遠的通勤距離。\n預設值：200000",
        findHomeMax: "全部找房家庭（含常規搬家與流浪家庭）的最大尋路成本上限；啟用相關尋路系統組後，也用於回家、上學等剛需出行、搬離城市及公園疊加區休閒出行。\n預設值：200000",
        findSchoolMax: "孩子找小學的最大尋路成本。\n預設值：10000",
        pathfindingOptionHint: "更多尋路參數（公司貨運、高中、學院(大專)、大學）請前往 選項 > 🄼 大地圖 > 經濟修復與最佳化 > 尋路成本上限 調節。",
        disabledByEcoMaster: "本次執行未生效：經濟系統修復總開關已關閉。請在選項中開啟並重新啟動遊戲後生效。",
        disabledNeedHouseholdProp: "本次執行未生效：「找房與租金系統組」未開啟或因衝突模組自動停用。請在選項中開啟並重新啟動遊戲後生效。",
        disabledNeedResBuyerOrDownAI: "本次執行未生效：「消費採購與服務覆蓋尋路系統組」與「載具 AI 與尋路系統組」均未開啟或已自動停用。請在選項中至少開啟其一並重新啟動遊戲後生效。",
        disabledNeedDownAI: "本次執行未生效：「載具 AI 與尋路系統組」未開啟或因衝突模組自動停用。請在選項中開啟並重新啟動遊戲後生效。",
        disabledNeedFindJobGroup: "本次執行未生效：找工作、消費採購與服務覆蓋、居民 AI 與載具 AI 系統組均未開啟或已自動停用。請在選項中至少開啟其一並重新啟動遊戲後生效。",
        disabledNeedFindHomeGroup: "本次執行未生效：找房與租金、消費採購與服務覆蓋、居民 AI 與載具 AI 系統組均未開啟或已自動停用。請在選項中至少開啟其一並重新啟動遊戲後生效。",

        // === 读档与开新城界面的模式提示 ===
        menuVanillaSaveTag: "{SIZE}（原版）",
        menuSaveMatch: "符合 MapExt 目前模式設定，可直接載入。",
        menuSaveConvertible: "MapExt 目前模式為 {CURRENT}，點擊可確認轉換。",
        menuSaveConvertibleWhenEnabled: "與 MapExt 目前模式（{CURRENT}）不符，無法載入。",
        menuSaveMismatch: "與 MapExt 目前模式（{CURRENT}）不符，無法載入。",
        menuSaveUnchecked: "與 MapExt 目前模式（{CURRENT}）不符，已關閉檢查（可能損檔）。",
        menuSaveDegradedConfirm: "MapExt 本次載入不完整，載入前需確認。",
        menuSaveDegradedBlocked: "MapExt 本次載入不完整，暫無法載入。",
        menuMapMatch: "符合 MapExt 目前模式設定，可直接開始。",
        menuMapConvertible: "MapExt 目前模式為 {CURRENT}，點擊可確認轉換。",
        menuMapStretched: "MapExt 目前模式為 {CURRENT}，地形將被拉伸（可繼續）。",
        menuMapMismatch: "與 MapExt 目前模式（{CURRENT}）不符，無法開始。",
        menuMapUnchecked: "與 MapExt 目前模式（{CURRENT}）不符，已關閉檢查。",
        menuMapUnknown: "MapExt 無法依面積判斷尺寸，進入後再檢查地形。",
        menuMapDegradedConfirm: "MapExt 本次載入不完整，開始前需確認。",
        menuMapDegradedBlocked: "MapExt 本次載入不完整，原版地圖暫不可用。",
        menuHintEnableConversion: "開啟「⚠ 地圖擴展轉換」後可轉換。",
        menuRestartPending: "已改選 {CONFIGURED}（重啟遊戲生效），目前仍為 {CURRENT}。",
    }
};

export type LocaleKey = keyof typeof locales.en;

/**
 * React Hook：返回当前语言对应的翻译函数。
 * 直接读取游戏引擎的 `app.activeLocale` binding，
 * 无需依赖 navigator.language 等浏览器 API。
 */
export function useTranslation() {
    const locale = useValue(activeLocale$);
    const lower = locale ? locale.toLowerCase() : "";
    let dict = locales.en;

    if (lower.startsWith("zh-hant") || lower.startsWith("zh-tw") || lower.startsWith("zh-hk")) {
        dict = locales.zhHant;
    } else if (lower.startsWith("zh")) {
        dict = locales.zh;
    }

    return (key: LocaleKey): string => dict[key];
}

/**
 * React Hook：返回当前语言是否为中文。
 * 供需要直接判断语言的组件使用（如分段选择器标签）。
 */
export function useIsZh(): boolean {
    const locale = useValue(activeLocale$);
    return !!(locale && locale.toLowerCase().startsWith("zh"));
}
