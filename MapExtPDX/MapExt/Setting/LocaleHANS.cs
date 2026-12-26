// Copyright (c) 2024 Noel2(Noel-leoN)
// Licensed under the MIT License.
// See LICENSE in the project root for full license information.
// When using this part of the code, please clearly credit MapExt2 and the author.

// --- LOCALE ---

using Colossal;
using System.Collections.Generic;

namespace MapExtPDX
{
    public class LocaleHANS : IDictionarySource
    {
        private readonly ModSettings m_Setting;

        public LocaleHANS(ModSettings setting)
        {
            m_Setting = setting;
        }

        public IEnumerable<KeyValuePair<string, string>> ReadEntries(IList<IDictionaryEntryError> errors,
            Dictionary<string, int> indexCounts)
        {
            var entries = new Dictionary<string, string>
            {
                // ============================================================
                // Mod 标题
                // ============================================================
                // 前导半角空格 (U+0020) 用于在游戏无 ICU 的 V8 localeCompare 下置顶（Cohtml nowrap 自动折叠不占宽）
                { m_Setting.GetSettingsLocaleID(), " 🅜 大地图" },

                // ============================================================
                // Tab 1: 地图尺寸
                // ============================================================
                { m_Setting.GetOptionTabLocaleID(ModSettings.kMapSizeModeTab), "地图尺寸" },

                // --- Group: 地图尺寸模式 ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kMainModeGroup), "地图尺寸模式" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.PatchModeChoice)), "► 地图尺寸模式" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.PatchModeChoice)),
                    "⚠️ 改变模式后必须点击“应用设置”按钮生效！\n\n模式详情:\n - ModeA: 57km (4x4) DEM:14m\n - ModeB: 28km (2x2) DEM:7m\n - ModeC: 114km (8x8) DEM:28m\n - ModeD: 43km (3x3) DEM:10.5m (实验性 - 由于地图尺寸非2的次方，部分模拟系统可能出现未知异常，请谨慎使用)\n - 纯净模式: 14km 原版(1x1) DEM:3.5m\n\n注意:\n1. 随着地图尺寸的增加，DEM地形分辨率会相应降低，导致部分山地、水岸与坡道显得粗糙。如果对地形平滑度要求较高，建议使用较为平坦的地图或使用模组工具进行修饰。\n2. 由于游戏底层的浮点精度限制，在地图边缘区域可能会出现模拟数据计算偏差（产生虚假的视觉效果），使用 114km 模式时尤为明显。建议将城市活动中心（住/商/工）尽量建设在地图中心区域。\n\n⚠️ 【重要警告】：点击“应用设置”后必须完全重启游戏。重启之前，本次游戏仍按当前模式运行，为新模式制作的存档也无法加载。"
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ModSettingCoreValue)),
                    "• 当前已应用地图尺寸"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ModSettingCoreValue)),
                    "当前已选择并成功应用的地图尺寸。该尺寸指地图边长。单位为米。\n⚠️ 注意: 虽然本mod具有存档验证以防错误加载不同尺寸地图存档，但仍然强烈建议在使用本Mod加载游戏存档前，请备份好您的所有游戏存档(推荐Skyve)，以防游戏崩溃或各种奇特问题坏档！大地图制作不易，且行且珍惜。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ApplyPatchChanges)), "► 应用设置" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ApplyPatchChanges)),
                    "保存所选的地图尺寸模式，完全重启游戏后生效——MapExt 只在启动时应用一次地图尺寸。\n\n重启之前，本次游戏仍按当前模式运行，为新模式制作的存档也无法加载。"
                },

                // --- Group: 地形-水体优化 (Beta) ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kTerrainWaterOptGroup), "地形-水体性能优化 (可于游戏中实时调节)" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.TerrainBufferPrealloc)), "地形缓冲预分配" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.TerrainBufferPrealloc)),
                    "根据地图倍率在首帧预分配更大的 GPU StructuredBuffer，" +
                    "避免大量建筑/道路可见时运行时动态扩容卡顿。\n\n" +
                    "★ 建议：大地图全部开启，无视觉副作用。\n" +
                    "★ 提示：游戏内修改后，下次读档或开新城时生效。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.TerrainCascadeThrottle)), "⚠ 远景地形降频更新（实验性）" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.TerrainCascadeThrottle)),
                    "通过将远距地形级联层每4帧更新一次（而非每帧）来降低 GPU 负载。\n\n" +
                    "⚠ 警告：移动相机时可能出现地形偏移/错位，" +
                    "因为级联视口范围每帧更新但渲染被降频。\n\n" +
                    "★ 建议：除非在超大地图上遇到严重 GPU 瓶颈，否则保持关闭。\n" +
                    "★ 提示：该选项即时生效无须重启。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.TerrainDownsampleThrottle)), "背景地形按需降采样" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.TerrainDownsampleThrottle)),
                    "当地形级联未被重绘时，跳过每帧的背景高度图降采样 dispatch。\n\n" +
                    "原版每帧无条件执行这次 compute dispatch，但其输出只在级联实际重绘时才会改变——" +
                    "相机静止且无地形修改时，逐帧结果完全相同。\n\n" +
                    "仅对有背景世界地图的存档有效；若已停用背景世界地图，本选项无作用。\n\n" +
                    "★ 建议：存档有背景世界地图时开启，GPU 收益小但稳定。\n" +
                    "★ 提示：该选项即时生效无须重启。"
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.WaterSimQuality)),
                    "► 水体模拟质量"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.WaterSimQuality)),
                    "控制水系统 CPU 和 GPU 计算的更新频率，以提升大地图的帧率和游戏速度。\n\n" +
                    " - Vanilla: 原版高精度：每帧调度计算，效果最好，消耗最大。\n" +
                    " - Reduced: 降低消耗：每帧计算并传播水体，但关闭背景大地图边缘的水流计算。\n" +
                    " - Minimal: 极简性能：每四帧模拟一次（跳过 3 帧），关闭背景水与水流模糊，将大幅度降低 GPU 请求频率，可能会有极不明显的水流卡顿。\n" +
                    " - Paused: 暂停流体：完全冻结水体流动计算（水面将静止但水位不会出现大变化）。\n\n" +
                    "★ 提示：该选项即时生效无须重启。"
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.WaterAsyncCompute)),
                    "水体 Async Compute（已挂起）"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.WaterAsyncCompute)),
                    "已挂起并隐藏。此选项原本让水模拟走独立的 GPU Compute 队列，与图形渲染管线并行执行。\n\n" +
                    "移除原因是两个与显卡／驱动无关的缺陷：\n" +
                    " - 水模拟的纹理清除步骤用的是图形指令，async compute 队列会拒收。" +
                    "该次清除于是静默不发生，海水传播纹理保留了上一轮的残留数据——" +
                    "使用地形笔刷或变更海平面时，会造成水位与海岸边界错误。\n" +
                    " - 水纹理在同一帧还会被水面渲染、雪模拟与地形系统在图形队列侧读取，" +
                    "而原版全库没有任何跨队列同步机制。\n\n" +
                    "设置键仅为让既有配置文件仍可读取而保留，实际恒为关闭。"
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.WaterPauseFreeze)),
                    "暂停时冻结水模拟"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.WaterPauseFreeze)),
                    "游戏暂停时，原版仍会每帧空转整条水模拟 GPU 管线（时间步长为 0，物理不推进，纯属浪费）。\n\n" +
                    "开启后暂停即冻结水模拟，取消暂停自动恢复；放置建筑等地形变更期间会自动让行，待水面适应新地形后再冻结。\n\n" +
                    "★ 建议：保持开启。近零风险——水面流动动画由着色器时间驱动，不受影响。\n" +
                    "★ 提示：该选项即时生效无须重启。"
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.SnowSimFreeze)),
                    "冻结雪模拟"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.SnowSimFreeze)),
                    "雪深模拟每 4 个模拟帧对全图做一次 GPU 计算，且没有温度门槛——即使夏季无雪也照常执行。\n\n" +
                    " - Off: 原版行为，始终模拟。\n" +
                    " - Auto: 仅在明确无雪的天气下冻结（气温明显高于冰点且无降水），一旦转冷或开始降水立即自动解冻，无可见副作用。\n" +
                    " - Always: 最省，但降雪不再积累、积雪不再消融。\n\n" +
                    "★ 建议：Auto — 在不改变积雪表现的前提下，省掉夏季空转的全图计算。\n" +
                    "★ 提示：该选项即时生效无须重启。Dev Debug 面板的 snow sim speed 仍然有效：" +
                    "在那里设定的数值会在解冻时恢复。"
                },

                // (隐藏项 - 保留用于序列化)
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.TerrainResolution)), "地形分辨率" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.TerrainResolution)),
                    "新建地图的地形高度图分辨率。8192 提供更精细的地形编辑和渲染（使用地形笔刷时尤为明显）。" +
                    "已有存档将保持其原始分辨率。\n" +
                    "⚠️ 修改后需重启游戏。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.WaterResolution)), "水体模拟分辨率" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.WaterResolution)),
                    "水体模拟纹理大小。较低的值可大幅降低GPU/显存占用，视觉影响极小。" +
                    "大地图建议使用 512 或 256。\n" +
                    "⚠️ 修改后加载旧存档时水面将重置（河流和湖泊会从水源重新注水）。\n" +
                    "⚠️ 修改后需重启游戏。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.VRAMEstimate)), "地形/水体预估显存占用" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.VRAMEstimate)),
                    "当前分辨率设置下地形级联纹理和水体模拟纹理的大致GPU显存占用量。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.WaterTextureFormat)), "水模拟贴图精度 (VRAM 优化)" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.WaterTextureFormat)),
                    "将原本 32 浮点的模拟通道数据强制压缩到 16 浮点，省去高达 43% 的显存占用并将理论上的带宽开销减半，极大提升 GPU 模拟性能限制。\n\n" +
                    " - 原版 HDR (32-bit)：精度高无损，消耗约 180MB 显存。 \n" +
                    " - 性能模式 (16-bit)：精度有损，消耗约 105MB 显存。在水深大于 100 米时边缘可能会因截断出现计算波纹（通常很少见）。\n\n" +
                    "⚠️ 修改后需【重启游戏】或重新读取存档生效。"
                },

                // --- Group: 经济系统修复 ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kEcoGroup), "经济系统修复" },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.isEnableEconomyFix)),
                    "• 经济系统修复与性能优化（Beta 总开关）"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.isEnableEconomyFix)),
                    "【此补丁目前处于测试阶段 (Beta)】\n优化并修复以下系统，以适配百万人口规模的巨型城市：\n - 住宅/商业/工业需求系统\n - 家庭找房系统\n - 家庭行为系统 (消费行为修正)\n - 市民寻找工作系统\n - 租金计算系统\n - 资源采购与服务覆盖寻路系统\n - 居民 AI 寻路优化\n\n⚠️ 【重要】：更改此项设置后，【必须重启游戏】，否则不会生效并且会引发不可预知的 Bug！"
                },

                // --- Group: 警告 ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kNoteGroup), "警告" },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ModeChangeWarningMessage)),
                    "⚠️ 更改上述【任一】选项后，请务必【重启游戏】再读取存档！"
                },

                // ============================================================
                // Tab 2: EconomyEX
                // ============================================================
                { m_Setting.GetOptionTabLocaleID(ModSettings.kMiscTab), "经济修复与优化" },

                // --- Group: 经济子系统开关 ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kEcoSystemEnableGroup), "经济子系统开关 (重启游戏后生效)" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.EnableDemandEcoSystem)), "├─ RCI 需求调节系统组" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.EnableDemandEcoSystem)),
                    "优化居住、商业、工业需求计算模型，使之更平滑合理，并匹配百万人口规模的巨型城市。\n\n⚠️ 修改后需重启游戏生效。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.EnableJobSearchEcoSystem)), "├─ 找工作系统组" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.EnableJobSearchEcoSystem)),
                    "优化市民找工作行为与匹配算法，提升就业匹配效率。\n\n与其他修改同一求职系统的 Mod 存在功能重叠。\n⚠️ 修改后需重启游戏生效。"
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.EnableHouseholdPropertyEcoSystem)),
                    "├─ 找房与租金系统组"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.EnableHouseholdPropertyEcoSystem)),
                    "优化家庭找房寻路计算；包含真实地价和租金计算（Land Value）重构，使之更加合理。\n\n⚠️ 修改后需重启游戏生效。"
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.EnableResourceBuyerEcoSystem)),
                    "├─ 消费采购与服务覆盖寻路系统组"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.EnableResourceBuyerEcoSystem)),
                    "优化市民购物与企业采购的资源匹配，并优化服务覆盖寻路，大幅降低超远路程规划产生的性能开销。\n\n检测到替换同一系统的已知冲突 Mod 时，本分组在本次游戏中自动停用。\n⚠️ 修改后需重启游戏生效。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.EnableResidentAIEcoSystem)), "└─ 居民 AI 寻路优化" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.EnableResidentAIEcoSystem)),
                    "把居民的寻路请求分摊到多帧处理，避免挤在同一帧造成卡顿；上班改按“找工作最高寻路成本”，回家、上学和搬离城市改按“找房搬家最高寻路成本”，大地图上的远距离出行不再受原版上限限制。\n\n检测到替换同一系统的已知冲突 Mod 时，本分组在本次游戏中自动停用。\n⚠️ 修改后需重启游戏生效。"
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.EnableDownstreamAIEcoSystem)),
                    "└─ 载具 AI 与寻路系统组"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.EnableDownstreamAIEcoSystem)),
                    "替换私家车AI、出租车AI和找学校系统为可配置版本，按出行目的分级设置寻路成本上限（CS2 1.7.0f 起休闲系统暂退回原版引擎）。防止车辆在大地图中因寻路成本超过原版硬编码上限而在途中消失。\n\n检测到替换同一系统的已知冲突 Mod 时，本分组在本次游戏中自动停用。\n⚠️ 修改后需重启游戏生效。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ResetEcoSystemToggles)), "重置" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ResetEcoSystemToggles)),
                    "将所有经济子系统开关恢复为默认值。"
                },
                {
                    m_Setting.GetOptionWarningLocaleID(nameof(ModSettings.ResetEcoSystemToggles)),
                    "确认要将所有经济子系统开关重置为默认值吗？"
                },
                // --- 首页顶部：推荐配套工具（不显示组名，使用 ValueField 居中并支持悬停说明）---
                // 注：说明中的“64”与 MapExTools StartupKeys 的受管键数一致，增删设置时需同步更新
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.CompanionToolTip)), "★ 推荐使用MapExTools获取更多设置和更全冲突预检(详见Mod网页)" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.CompanionToolTip)),
                    "可选的免费开源 Windows 配套桌面工具。\n\n" +
                    "★ 游戏关闭时离线编辑全部 64 项 MapExt 设置。\n" +
                    "★ 切换地图尺寸模式与播放集、离线启用/禁用模组，并跳过 Paradox 启动器直启游戏。\n" +
                    "★ 执行完整字节码冲突预检与异常模组检查（实验性），诊断日志、查看高度图、重命名 .cok 存档及编辑本地地图标题简介。\n" +
                    "★ 不随本模组打包——请前往 GitHub Releases 下载（详见 MapExt 模组网页的 GitHub 链接）。"
                },

                // --- 首页末尾：兼容性与运行状态 ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kStatusGroup), "兼容性与运行状态" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.DetectedConflictMods)), "检测到的冲突Mod" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.DetectedConflictMods)),
                    "列出启动时检测到的已知第三方冲突Mod。启动时一次性扫描，零运行时开销。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ConflictWarning)), "冲突警告" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ConflictWarning)),
                    "检测到的与其他Mod修改相同原版系统的冲突信息。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.SystemStatusReport)), "系统状态" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.SystemStatusReport)),
                    "本次运行的状态：关键补丁未能完整挂上时显示 DEGRADED（降级）；地图尺寸模式或经济分组改动后需重启才生效时显示 Restart pending（待重启）；其后是经济替换系统的检查结果。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.RefreshStatus)), "刷新状态" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.RefreshStatus)),
                    "点击手动刷新冲突检测和系统状态显示。"
                },

                // --- Group: 寻路成本上限 ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kPathfindingGroup), "寻路成本上限 (可于游戏中实时调节)" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ShoppingMaxCost)), "购物最高寻路成本" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ShoppingMaxCost)),
                    "控制市民为了买东西（如杂货、餐饮）愿意承受的最大出行成本。数值越低，市民在找不到商店时放弃得越快，能大幅降低大地图下的CPU负担。\n" +
                    "★ 建议值：\n" +
                    " - 14km / 28km： 8000\n" +
                    " - 57km / 114km：8000 ~ 12000"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.CompanyShoppingMaxCost)), "公司货运最高寻路成本" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.CompanyShoppingMaxCost)),
                    "控制公司（工厂/商店）寻找材料并呼叫货车送货的最大搜索范围。由于公司补货通常不局限于本地，极高数值（最大20万）可允许公司在全图范围内寻找资源，防止在大地图中出现材料荒。\n" +
                    "★ 建议值：\n" +
                    " - 全地图通用：200000"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.LeisureMaxCost)), "休闲观光最高寻路成本" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.LeisureMaxCost)),
                    "控制市民前往已选休闲目的地（公园、地标、观光）时的出行段最高寻路成本（作用于出行生成、私家车 AI 与出租车 AI；公园叠加区目标放宽至不低于找房上限）。自 CS2 1.7.0f 起，休闲目的地选择已退回原版系统并按出行优先级动态限定（默认约 4250～12750），本项只限制前往目的地的出行段。\n" +
                    "★ 建议值：\n" +
                    " - 14km / 28km： 8000 ~ 12000\n" +
                    " - 57km / 114km：12000 ~ 20000"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.EmergencyMaxCost)), "就医/犯罪最高寻路成本" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.EmergencyMaxCost)),
                    "控制市民生病就医、犯罪以及私家车/出租车前往避难所的最大寻路成本上限（1000 ~ 200000）。\n" +
                    "★ 提示：17000 对齐原版基线；扩展大地图中若医院或避难所距离居民区较远可适当调高，希望限制在就近服务则可调低。\n" +
                    "★ 建议值：\n" +
                    " - 默认：17000（上限：200000）"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.FindJobMaxCost)), "找工作最高寻路成本" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.FindJobMaxCost)),
                    "控制市民寻找工作岗位的最大搜索范围上限；启用相关寻路系统组（消费采购与服务覆盖、居民 AI、载具 AI）后，也用于上班通勤寻路。该值越高，大地图远郊孤岛小镇越容易招到工人。\n" +
                    "★ 建议值：\n" +
                    " - 全地图通用：200000（默认）"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.FindHomeMaxCost)), "找房搬家最高寻路成本" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.FindHomeMaxCost)),
                    "控制市民搬家找房时的最大搜索范围上限；启用相关寻路系统组（消费采购与服务覆盖、居民 AI、载具 AI）后，也用于回家、上学等刚需出行、搬离城市及公园叠加区休闲出行的寻路。提升此数值可让市民跨越整张大地图找房，避免偏远新城无人入住，建议直接拉满。\n" +
                    "★ 建议值：\n" +
                    " - 全地图通用：200000"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.FindSchoolElementaryMaxCost)), "找小学最高寻路成本" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.FindSchoolElementaryMaxCost)),
                    "控制小学生寻找学校愿意走的最远路线开销。较小的值能强迫小学生只能就近入学。\n" +
                    "★ 建议值：\n" +
                    " - 全地图通用：10000"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.FindSchoolHighSchoolMaxCost)), "找高中最高寻路成本" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.FindSchoolHighSchoolMaxCost)),
                    "控制中学生寻找高中能够跨越的最大路线开销。\n" +
                    "★ 建议值：\n" +
                    " - 全地图通用：17000"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.FindSchoolCollegeMaxCost)), "找学院最高寻路成本" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.FindSchoolCollegeMaxCost)),
                    "控制寻找学院(大专)级别的最大范围。\n" +
                    "★ 建议值：\n" +
                    " - 全地图通用：50000"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.FindSchoolUniversityMaxCost)), "找大学最高寻路成本" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.FindSchoolUniversityMaxCost)),
                    "控制寻找大学的最大范围。如果是全图唯一的大学城城邦，建议拉满以覆盖全图每个角落。\n" +
                    "★ 建议值：\n" +
                    " - 全地图通用：100000 ~ 200000"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ResetPathfinding)), "重置" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ResetPathfinding)),
                    "将所有寻路成本上限参数恢复为默认值。"
                },
                {
                    m_Setting.GetOptionWarningLocaleID(nameof(ModSettings.ResetPathfinding)),
                    "确认要将所有寻路参数重置为默认值吗？"
                },

                // --- Group: 经济行为与吞吐量 ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kEcoBehaviorGroup), "经济行为与吞吐量 (可于游戏中实时调节)" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.JobSeekerCap)), "找工作系统：求职吞吐量" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.JobSeekerCap)),
                    "每次系统更新最多创建的求职者数量。城市人口越大可适当提高。\n" +
                    "较高的值加快就业匹配速度，但增加 CPU 负担。可于游戏中实时调节。\n" +
                    "★ 建议值：\n" +
                    " - 50万以下人口：200 ~ 500\n" +
                    " - 200万人口：500 ~ 1000\n" +
                    " - 500万以上人口：1000 ~ 3000"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.PathfindRequestCap)), "找工作系统：寻路吞吐量" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.PathfindRequestCap)),
                    "每次寻路更新最多处理的求职寻路请求数量。通常为求职吞吐量的 2~4 倍。\n" +
                    "较高的值加快岗位匹配，但增加寻路系统的 CPU 负担。可于游戏中实时调节。\n" +
                    "★ 建议值：\n" +
                    " - 50万以下人口：1000 ~ 2000\n" +
                    " - 200万人口：2000 ~ 4000\n" +
                    " - 500万以上人口：4000 ~ 8000"
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ShoppingTrafficReduction)),
                    "购物频率人口衰减系数（×0.0001）"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ShoppingTrafficReduction)),
                    "[CS2 1.7.0f 暂未生效且已隐藏 — 家庭购物频率已对齐官方 1.7.0f；保留键以兼容旧配置，留待后续评估]\n\n" +
                    "控制城市人口对家庭购物概率的衰减影响。公式：shopChance = 200 / sqrt(系数 × 人口)。" +
                    "数值越大，高人口时购物概率越低，商业区交易量越少。\n\n" +
                    "★ 不同人口规模的效果对照：（以默认值 0.0004 为例）\n" +
                    " - 1万人口：shopChance ≈ 100% → 几乎每户都购物\n" +
                    " - 10万人口：shopChance ≈ 32% → 三分之一家庭购物\n" +
                    " - 100万人口：shopChance ≈ 10% → 十分之一家庭购物\n" +
                    " - 500万人口：shopChance ≈ 4% → 极少数家庭购物\n\n" +
                    "★ 按人口规模调节建议：\n" +
                    " - 10万以下小城市：0.0004（默认，与原版一致）\n" +
                    " - 10万~50万中型城市：0.0003 ~ 0.0004\n" +
                    " - 50万~200万大型城市：0.0002 ~ 0.0003\n" +
                    " - 200万以上超大城市：0.0001 ~ 0.0002\n\n" +
                    "可于游戏中实时调节。降低此值可鼓励消费、提升商业区收入。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.HouseholdResourceDemandMultiplier)), "家庭单次购物量倍率" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.HouseholdResourceDemandMultiplier)),
                    "每次家庭购物时的资源购买量倍率（CS2 1.7.0f 机制）。\n\n" +
                    "★ 作用机制：\n" +
                    " - 家庭日常资源消耗已按更新间隔补偿，1.0 即原版单次购买量。\n" +
                    " - 调高此值会让部分家庭单次买得更多、购物次数更少，从而减少购物出行频次。\n" +
                    " - 但店铺库存门槛（需求量的一半）也会同步提高；设置过高会让家庭找不到库存足够的商店。\n\n" +
                    "★ 观察指标：若商店有货但家庭频繁买不到商品，请向 1.0 方向调低此值。\n" +
                    "游戏中实时生效。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.HomeSeekerCap)), "找房系统：搬家吞吐量" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.HomeSeekerCap)),
                    "每帧最多处理的【已有住房但想搬家】的家庭数量。此参数控制系统每次更新(16帧/次)中评估搬家请求的速率。" +
                    "数值越大，搬家匹配越快，但单帧CPU开销越高（FindPropertyJob 为单线程）。\n\n" +
                    "★ 调节建议：\n" +
                    " - 50万以下人口：64 ~ 128（默认）\n" +
                    " - 200万人口：128 ~ 256\n" +
                    " - 500万以上人口：256 ~ 512\n\n" +
                    "★ 如何判断：若城市中大量家庭不主动搬迁（明明有更好住房），说明吞吐量不足，请提高此值。" +
                    "若游戏出现顿卡，请降低此值。可于游戏中实时调节。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.HomelessSeekerCap)), "找房系统：流浪安置吞吐量" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.HomelessSeekerCap)),
                    "每帧最多处理的【无家可归】家庭找房数量。流浪家庭的找房优先级高于搬家家庭。" +
                    "此参数决定无家可归者被安置的速度。\n\n" +
                    "★ 调节建议：\n" +
                    " - 50万以下人口：640 ~ 1280（默认）\n" +
                    " - 200万人口：1280 ~ 2560\n" +
                    " - 500万以上人口：2560 ~ 5120\n\n" +
                    "★ 如何判断：若城市中大量流浪汉长期无法入住空置住宅，请提高此值。" +
                    "若大量流浪同时涌入导致帧率骤降，请降低此值。可于游戏中实时调节。"
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ResourceSellerCandidateCap)),
                    "企业采购：候选供应商上限"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ResourceSellerCandidateCap)),
                    "企业采购寻路（ResourceSeller）在每个实体区块（chunk）中最多收集的合格候选供应商数量。" +
                    "凑满即提前退出该区块的扫描（Early Exit），不再为区块内每家企业打分。\n" +
                    "由于扫描按区块并行，最终交给 A* 引擎的候选总数约为“本上限 × 区块数”，仍远少于全城扫描。\n\n" +
                    "值越小性能越好但可能错过较优货源；值越大越贴近原版全局最优但开销越高。\n" +
                    "★ 稀缺资源自带保护：合格候选稀少时永远凑不满，自然遍历完全城，不会漏找。\n\n" +
                    "★ 调节建议：\n" +
                    " - 大城市/低配：3 ~ 6\n" +
                    " - 平衡：8（默认）\n" +
                    " - 贴近原版：12 ~ 20\n\n" +
                    "★ 如何判断：若商店/工厂频繁缺货，请提高此值；若采购寻路造成顿卡，请降低此值。可于游戏中实时调节。"
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.LeisureCandidateCap)),
                    "休闲寻路：候选设施上限"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.LeisureCandidateCap)),
                    "[CS2 1.7.0f 暂未生效且已隐藏 — 休闲寻路已暂退回原版引擎；保留键以兼容旧配置，留待后续评估]\n\n" +
                    "休闲寻路（Leisure）在每个实体区块（chunk）中最多收集的合格候选休闲设施数量。" +
                    "凑满即提前退出该区块的扫描（Early Exit），不再为区块内每处设施打分。\n" +
                    "由于扫描按区块并行，最终交给 A* 引擎的候选总数约为“本上限 × 区块数”。\n\n" +
                    "多数候选 cost=0，A* 端以实际路径距离排序，提前退出几乎无质量损失；\n" +
                    "★ 稀缺设施自带保护：合格候选稀少时永远凑不满，自然遍历完全城，不会漏找。\n\n" +
                    "★ 调节建议：\n" +
                    " - 大城市/低配：3 ~ 5\n" +
                    " - 平衡：6（默认）\n" +
                    " - 贴近原版：10 ~ 15\n\n" +
                    "★ 如何判断：若市民频繁找不到休闲去处（尤其休闲设施稀疏区域），请提高此值；若休闲寻路造成顿卡，请降低此值。可于游戏中实时调节。"
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.FindHomeCandidateCap)),
                    "找房寻路：候选房屋上限"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.FindHomeCandidateCap)),
                    "家庭找房（FindHome）在每个实体区块（chunk）中最多收集的合格候选房屋数量。" +
                    "凑满即提前退出该区块的扫描（Early Exit）。\n" +
                    "由于扫描按区块并行，最终交给 A* 引擎的候选总数约为“本上限 × 区块数”。本 Mod 此前硬编码为 5。\n\n" +
                    "★ 性能与逻辑的取舍（与购物/休闲不同，务必理解）：\n" +
                    "找房候选的 cost 是 GetPropertyScore（房屋质量综合评分），并非同质的 cost=0。" +
                    "因此本上限直接影响居住质量匹配度——值越小，家庭越可能入住评分较低（但仍可接受）的房屋，" +
                    "可能略微增加日后搬家频率；值越大越接近全局最优选房，但单次找房 CPU 开销越高。\n\n" +
                    "这与购物/休闲不同：后者多数候选 cost=0 由 A* 距离兜底，提前退出几乎无损失；" +
                    "而找房提前退出损失的是“可能评分更高的房屋”，属真实的质量取舍。\n\n" +
                    "★ 稀缺保护：合格候选稀少时永远凑不满，自然遍历完全城，不会漏找。\n\n" +
                    "★ 调节建议：\n" +
                    " - 平衡（默认）：5 —— 零行为变化，与原 Mod 硬编码一致\n" +
                    " - 大城市/低配：3 ~ 4 —— 更激进，可能略降选房质量\n" +
                    " - 重视选房质量：8 ~ 15 —— 更接近全局最优，开销略增\n\n" +
                    "★ 如何判断：若家庭频繁搬家或入住明显劣质房屋，请提高此值；若大城市找房造成顿卡，请降低此值。可于游戏中实时调节。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ResetEcoBehavior)), "重置" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ResetEcoBehavior)),
                    "将所有经济行为与吞吐量参数恢复为默认值。"
                },
                {
                    m_Setting.GetOptionWarningLocaleID(nameof(ModSettings.ResetEcoBehavior)),
                    "确认要将所有经济行为参数重置为默认值吗？"
                },

                // ============================================================
                // Tab 3: 租金管控
                // ============================================================
                { m_Setting.GetOptionTabLocaleID(ModSettings.kRentControlTab), "租金管控" },

                // --- Group: 地价因子 ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kLandValueFactorGroup), "地价因子 (可于游戏中实时调节)" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.LandValueEnvironmentEffect)), "环境对地价的影响" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.LandValueEnvironmentEffect)),
                    "控制环境因子（地形吸引力、电信覆盖、污染惩罚等）对道路 Edge 地价与网格背景地价的传递比例。\n\n" +
                    "本地价系统在全模式（含 14km 原版尺寸）下生效。自 CS2 1.7.0f 起，网格地价除影响建筑租金外，还参与公园叠加区维护费计算。\n\n" +
                    "★ 系数参考：\n" +
                    " - 0%：关闭环境加减成，但仍保留本 Mod 的地价基线与服务加成上限（不等效于原版公式）\n" +
                    " - 40%：平衡模式 — 保留地价差异化同时控制租金与公园维护费（默认推荐）\n" +
                    " - 70%：高真实感 — 黄金地段地价与租金明显上涨\n" +
                    " - 100%：环境因子完全传递 — 可能出现大面积高租金警告与偏高的公园叠加区维护费\n\n" +
                    "可于游戏中实时调节。地价变化会随时间平滑过渡。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ServiceBonusCapMultiplier)), "服务加成上限乘数" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ServiceBonusCapMultiplier)),
                    "缩放服务覆盖（医疗、警务、教育、交通）对 Edge 地价加成的上限。\n\n" +
                    "★ 系数参考：\n" +
                    " - 100%：Mod 默认上限\n" +
                    " - 50%：上限减半 — 降低服务密集区的地价溢价\n" +
                    " - 200%：上限翻倍 — 放大服务设施的区位优势\n\n" +
                    "可于游戏中实时调节。"
                },

                // --- Group: 租金公式 ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kRentFormulaGroup), "租金公式调节 (可于游戏中实时调节)" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.RentMultiplierResidential)), "住宅租金总乘数" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.RentMultiplierResidential)),
                    "应用于所有住宅租金的总体乘数。100% = 等效原版公式。降低此值可全面降低住宅租金。\n\n可于游戏中实时调节。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.RentMultiplierCommercial)), "商业租金总乘数" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.RentMultiplierCommercial)),
                    "应用于所有商业租金的总体乘数。100% = 等效原版公式。降低此值有助于商业在高地价区域生存。\n\n可于游戏中实时调节。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.RentMultiplierIndustrial)), "工业租金总乘数" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.RentMultiplierIndustrial)),
                    "应用于所有工业租金的总体乘数。100% = 等效原版公式。\n\n可于游戏中实时调节。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.LandValueFactorResidential)), "住宅：地价贡献系数" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.LandValueFactorResidential)),
                    "控制 Edge 地价对住宅租金的影响强度。0% = 租金完全忽略地价，100% = 原版公式权重。\n\n可于游戏中实时调节。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.LandValueFactorCommercial)), "商业：地价贡献系数" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.LandValueFactorCommercial)),
                    "控制 Edge 地价对商业租金的影响强度。降低此值有助于商铺在黄金地段生存。\n\n可于游戏中实时调节。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.LandValueFactorIndustrial)), "工业：地价贡献系数" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.LandValueFactorIndustrial)),
                    "控制 Edge 地价对工业租金的影响强度。\n\n可于游戏中实时调节。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.LevelFactorResidential)), "住宅：等级贡献系数" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.LevelFactorResidential)),
                    "控制建筑等级（升级层级）对住宅租金的贡献程度。等级越高通常租金越贵。\n\n可于游戏中实时调节。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.LevelFactorCommercial)), "商业：等级贡献系数" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.LevelFactorCommercial)),
                    "控制建筑等级对商业租金的贡献程度。\n\n可于游戏中实时调节。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.LevelFactorIndustrial)), "工业：等级贡献系数" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.LevelFactorIndustrial)),
                    "控制建筑等级对工业租金的贡献程度。\n\n可于游戏中实时调节。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ResetRentControl)), "重置" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ResetRentControl)),
                    "将所有租金管控参数恢复为默认值。"
                },
                {
                    m_Setting.GetOptionWarningLocaleID(nameof(ModSettings.ResetRentControl)),
                    "确认要将所有租金管控参数重置为默认值吗？"
                },

                // ============================================================
                // Tab 4: 性能工具
                // ============================================================
                { m_Setting.GetOptionTabLocaleID(ModSettings.kPerformanceToolTab), "性能工具" },


                // --- Group: 存档转换 ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kSaveConvertGroup), "存档转换 (实验性)" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.EnableVanillaConversion)), "⚠ 地图扩展转换（实验性）" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.EnableVanillaConversion)),
                    "⚠ 实验性功能。启用后，以下三种来源可以扩展到当前 MapExt 模式，转换前都会弹框确认：\n" +
                    " - 原版 14 km 存档（含 MapExt 在 14 km 下保存的存档）→ 28 km 或 57 km\n" +
                    " - 用原版 14 km 地图开新城 → 28 km 或 57 km\n" +
                    " - MapExt 28 km 存档 → 57 km（仅 57 km 模式）\n\n" +
                    "★ 转换时执行的操作：\n" +
                    " - 合成地形高度图：原城市留在新地图中央，外围由背景地形补齐，没有背景时为平地\n" +
                    " - 自然资源与地下水保留在中央；28 km 存档另保留地面与空气污染、土壤含水量\n" +
                    " - 外部连接都保留在原边界，可用开发者模式或 Mod 在新边界补建\n" +
                    " - 存档：清除车辆与居民，解锁全部 529 格地图分块；开新城：只解锁中央 9 格\n" +
                    " - 原存档不会被修改，转换结果自动另存为新档（存档名_MapExt模式）\n\n" +
                    "★ 已知问题：\n" +
                    " - 水体模拟可能需要转换后通过 MapExt 游戏内面板手动调整\n" +
                    " - 扩展区域可能出现模拟不稳定\n\n" +
                    "★ 使用风险自负。与“禁用背景世界地图”互斥——启用其一，另一项会变灰不可选。\n" +
                    "⚠ 转换完成后需重启游戏再游玩新存档。"
                },

                // --- Group: 地形性能 ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kTerrainPerfGroup), "地形性能" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.DisableWorldBackdrop)), "⚠ 禁用背景世界地图" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.DisableWorldBackdrop)),
                    "加载已有存档时，阻止背景世界地图（World Heightmap）生效。\n\n" +
                    "★ 性能收益：\n" +
                    " - 每帧节省约 0.5-2ms GPU 时间\n" +
                    " - 减少 ~37MB 显存占用\n" +
                    " - 消除 CPU 主线程同步阻塞等待 GPU 回读\n\n" +
                    "★ 副作用：可玩区域外的远景变为平坦地形。\n\n" +
                    "⚠ 开启后保存存档，背景世界地图数据将永久丢失！\n" +
                    "★ 与“地图扩展转换”互斥——启用其一，另一项会变灰不可选。\n" +
                    "★ 提示：仅对包含背景世界地图的存档有效。无需重启，重新加载存档即可生效。"
                },

                // --- Group: NoDogs ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kNoDogsGroup), "宠物控制 (NoDogs)" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.NoDogsOnStreet)), "NoDogs：禁止外出" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.NoDogsOnStreet)),
                    "禁止宠物外出上街（关闭生成、渲染与寻路）。逻辑宠物实体仍存在于内存中。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.NoDogsGeneration)), "NoDogs：阻止新生成" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.NoDogsGeneration)),
                    "将新家庭的宠物生成概率归零，阻止新移民携带宠物。已有宠物保留不变。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.NoDogsPurge)), "⚠ NoDogs：清除所有存量" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.NoDogsPurge)),
                    "⚠ 警告：移除存档中所有已有宠物实体，最大化性能提升。清除后已有家庭不会再获得宠物，只有新搬入的家庭才会自带（若未阻止生成）。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ApplyNoDogs)), "► 应用 NoDogs 设置" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ApplyNoDogs)),
                    "点击后上方勾选才会生效。未点击此按钮前，勾选不会对游戏产生任何影响。"
                },
                {
                    m_Setting.GetOptionWarningLocaleID(nameof(ModSettings.ApplyNoDogs)),
                    "确认应用 NoDogs 设置？若勾选了“清除所有存量”，所有宠物将被永久移除！"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.DislayPetCount)), "当前逻辑宠物数" },
                { m_Setting.GetOptionDescLocaleID(nameof(ModSettings.DislayPetCount)), "地图上当前的逻辑宠物实体数量统计。" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.RefreshPetCount)), "刷新宠物统计" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.RefreshPetCount)),
                    "点击以重新计算地图上的活动宠物实体数量。这只是一个统计，对游戏状态无任何影响。"
                },

                // --- Group: 过境交通控制 ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kNoTrafficGroup), "过境交通控制" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.NoThroughTraffic)), "禁止过境交通" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.NoThroughTraffic)),
                    "禁止所有过境交通工具出现，降低寻路计算量和交通拥堵。(可能需要运行一段时间生效)"
                },

                // --- Group: 编辑器工具 ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kEditorToolGroup), "编辑器工具" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.TerrainBrushRoadBlock)), "地形笔刷道路阻挡（测试）" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.TerrainBrushRoadBlock)),
                    "启用后，地形工具（升降/平整/坡度/平滑）的效果不会穿越道路传播到另一侧。" +
                    "道路自动成为地形编辑的边界，方便河岸修整。\n\n" +
                    "★ 提示：即时生效，无需重启。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.TerrainBrushRoadMargin)), "道路阻挡宽度余量（m）" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.TerrainBrushRoadMargin)),
                    "道路边缘两侧的额外保护宽度。值越大，道路附近受保护的区域越宽。" +
                    "改变后下一笔立刻生效。\n\n" +
                    "★ 建议值：大多数道路 1.0 ~ 4.0m。"
                },

                // ============================================================
                // Tab 5: 界面
                // ============================================================
                { m_Setting.GetOptionTabLocaleID(ModSettings.kUITab), "界面" },

                // --- Group: 游戏内 UI 外观 ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kInGameUIGroup), "游戏内 UI 外观" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.UIMenuPanelWidth)), "左侧菜单面板宽度" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.UIMenuPanelWidth)),
                    "控制左侧菜单面板的宽度（rem 单位）。也可以在游戏内通过拖拽面板边缘调整。默认值：200，范围：160~320。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.UIDetailPanelWidth)), "右侧详情面板宽度" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.UIDetailPanelWidth)),
                    "控制右侧详情面板的宽度（rem 单位）。也可以在游戏内通过拖拽面板边缘调整。默认值：220，范围：200~450。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.UIPanelHeight)), "左侧菜单面板高度" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.UIPanelHeight)),
                    "控制左侧面板的高度（rem 单位）。也可以在游戏内通过拖拽面板底部调整。默认值：1000，范围：300~1000。"
                },

                // --- Group: 仪表盘默认展开区块 ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kDashboardSectionsGroup), "仪表盘默认展开区块" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.DashboardDefaultCityStats)), "城市统计" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.DashboardDefaultCityStats)),
                    "勾选后，打开仪表盘时“城市统计”区块将自动展开。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.DashboardDefaultResidential)), "住宅市场" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.DashboardDefaultResidential)),
                    "勾选后，打开仪表盘时“住宅市场”区块将自动展开。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.DashboardDefaultCommercial)), "商业市场" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.DashboardDefaultCommercial)),
                    "勾选后，打开仪表盘时“商业市场”区块将自动展开。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.DashboardDefaultActivity)), "人口活动" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.DashboardDefaultActivity)),
                    "勾选后，打开仪表盘时“人口活动”区块将自动展开。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.DashboardDefaultMisc)), "其他" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.DashboardDefaultMisc)),
                    "勾选后，打开仪表盘时“其他”区块将自动展开。"
                },

                // ============================================================
                // Tab 6: 开发者选项
                // ============================================================
                { m_Setting.GetOptionTabLocaleID(ModSettings.kDebugTab), "开发者选项" },

                // --- Group: 人口诊断 ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kPopDiagGroup), "人口诊断" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.PopDiagReport)), "诊断报告" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.PopDiagReport)),
                    "人口健康度实时快照：\n" +
                    " - Households：常驻家庭总数与住房率\n" +
                    " - MovingAway：正在离开城市的家庭（静默删除候选）\n" +
                    " - Homeless：当前无家可归的家庭\n" +
                    " - Seekers：正在找房的家庭（housed = 升级/被驱逐，homeless = 新到达）\n" +
                    " - HighRent Buildings：高租金警告建筑数\n\n" +
                    "点击“刷新”更新。此诊断仅读取数据，不影响游戏状态。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.RefreshPopDiag)), "刷新诊断" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.RefreshPopDiag)),
                    "点击以查询当前 ECS 世界中的人口健康度指标。结果显示在上方。"
                },

                // --- Group: 开发者选项 ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kDebugGroup), "开发者选项" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.DisableLoadGameValidation)), "× 关闭读档尺寸检查" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.DisableLoadGameValidation)),
                    "⚠️ 警告！默认(不勾选)为启用游戏读取存档验证，以防止错误设置地图尺寸模式而读取不同尺寸的存档造成坏档！\n该选项勾选后将取消验证，仅用于使用旧版MapExt mod特殊尺寸模式而无法正确识别的情况。使用旧版存档请务必确认'地图尺寸模式'是否设置正确，否则可能坏档！\n务必在使用该功能前备份您的存档"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.EnableCrashRecorder)), "• 闪退记录器" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.EnableCrashRecorder)),
                    "记录游戏正在做什么，闪退后用来查找原因。适合游戏突然关闭、又没有任何报错的情况。\n\n" +
                    "★ 默认关闭，开关后立即生效。保持开启时，每次启动都从头开始记录。\n" +
                    "★ 每次运行在 Logs 文件夹写两个文件：MapExtCrashRecorder-时间.log 与 .bin，只留最近 10 次。反馈闪退时，请发送闪退那一次的两个文件。\n" +
                    "★ 如果闪退是因为往已经不存在、或还没准备好的对象里写数据，记录会指出是哪个系统；其他闪退只能看到游戏最后在做什么。\n" +
                    "★ 只读取，不改动城市和存档。平均每帧约 0.1 毫秒，偶尔几毫秒，不用时请关闭。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.EnableVehicleRescue)), "• 启用卡住车辆救援" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.EnableVehicleRescue)),
                    "启用卡住车辆救援系统：检测市民私家车因停车位不足导致丢失（m_Lane == Null）的情况，将其传送到车主住宅附近重新停放。\n\n" +
                    "★ 同时会自动清理存档中已存在的存量幽灵车辆：有住宅者救援，无家可归的孤儿车安全删除（对旧存档特别有用）。\n" +
                    "★ 默认关闭。可先用下方“扫描幽灵车辆”按钮确认存档中的规模。\n" +
                    "★ 纯内存追踪，不会向实体或存档写入任何自定义组件。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.EnableRescueDebugLog)), "• 启用卡住车辆救援调试日志" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.EnableRescueDebugLog)),
                    "开启后，卡住车辆救援系统在每次执行救援、重试或清理放弃逻辑时会打印日志。\n★ 建议在大城市或稳定运行后保持关闭以防止日志文件膨胀。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.GhostVehicleScanReport)), "幽灵车辆扫描报告" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.GhostVehicleScanReport)),
                    "显示最近一次扫描的统计结果：幽灵车总数、可救援数、孤儿车数。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ScanGhostVehicles)), "扫描幽灵车辆" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ScanGhostVehicles)),
                    "扫描当前存档中停放失败的幽灵私家车并统计数量。纯只读操作，不做任何修改；自动卡住车辆救援在 CS2 1.7.0f 暂已停用，待修复后恢复。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.HeightmapExportDirection)), "高度图导出方向" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.HeightmapExportDirection)),
                    "导出 PNG 时应用的行序变换。游戏内部高度图的行序与 PNG 文件格式的约定相反，故正确方向取决于你的用途。\n★ 不确定时选“All”一次输出四份变体再比对。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.HeightmapExportRaw)), "同时导出 16 位 RAW（无文件头）" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.HeightmapExportRaw)),
                    "额外输出一份无文件头的 16-bit RAW，供外部工具程序化处理。\n★ 地图编辑器不接受 .raw 格式，只有 PNG 能导入回游戏。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.HeightmapExportReport)), "高度图导出结果" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.HeightmapExportReport)),
                    "显示最近一次导出的结果：文件数量、分辨率与目标文件夹。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ExportHeightmap)), "导出高度图" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ExportHeightmap)),
                    "将当前地形高度图导出为 16-bit PNG 至 Heightmaps 文件夹，可直接在地图编辑器的“导入高程图”面板中选用。\n★ 仅导出纯地形，不含建筑、道路与地块压平，重新导入不会把这些痕迹固化进地形。\n★ 需先加载地图或存档。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.CellMapChecksumReport)), "CellMap 校验和结果" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.CellMapChecksumReport)),
                    "显示最近一次导出的结果：计算了多少张 CellMap、处于哪个模拟帧。各图的长度与哈希写入 MapExtPDX.log。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ExportCellMapChecksums)), "导出 CellMap 校验和" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ExportCellMapChecksums)),
                    "开发者工具：把全部 CellMap（原版与 MapExt）的长度与哈希写入 MapExtPDX.log，用于确认同一存档在不同 Mod 版本下读出的 CellMap 数据一致。\n★ 先开启游戏的“加载后暂停”选项，在模拟推进前导出。\n★ 需先加载存档。\n★ 同时另存到 ModsData/MapExt2/CellMapChecksum，下次启动游戏覆盖日志后仍可取用。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.CellMapStatsReport)), "CellMap 统计结果" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.CellMapStatsReport)),
                    "显示最近一次导出的结果：统计了多少张 CellMap、处于哪个模拟帧。逐图层统计写入 MapExtPDX.log。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ExportCellMapStats)), "导出 CellMap 统计" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ExportCellMapStats)),
                    "开发者工具：把每张启用中的 CellMap 各数值字段的非零格数、非零面积、最小值、最大值与总和写入 MapExtPDX.log，并附上实际生效的污染、幸福度与吸引力参数，用于比较原版尺寸与扩展模式下同样布局的城市。\n★ 先暂停游戏再导出，各图层取自同一帧。\n★ 需先加载存档。\n★ 同时另存到 ModsData/MapExt2/CellMapStats，下次启动游戏覆盖日志后仍可取用。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.RegistrationDumpReport)), "系统注册表结果" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.RegistrationDumpReport)),
                    "显示最近一次导出的结果：写出了多少行更新次序、启用状态和补丁。完整注册表写入 MapExtPDX.log。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ExportRegistrationDump)), "导出系统注册表" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ExportRegistrationDump)),
                    "开发者工具：把 MapExt 系统在各更新阶段中的次序、MapExt 系统与被禁用原版系统的启用状态，以及 MapExt 挂上的全部 Harmony 补丁写入 MapExtPDX.log，用于在相同设定下比对不同 Mod 版本的注册行为。\n★ 进入城市后再导出：原版系统在读档过程中才会被重新禁用。\n★ 同时另存到 ModsData/MapExt2/RegistrationDump，下次启动游戏覆盖日志后仍可取用。"
                },
            };
            return entries;
        }

        public void Unload()
        {
        }
    }
}