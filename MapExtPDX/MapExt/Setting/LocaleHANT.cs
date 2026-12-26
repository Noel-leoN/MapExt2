// Copyright (c) 2024 Noel2(Noel-leoN)
// Licensed under the MIT License.
// See LICENSE in the project root for full license information.
// When using this part of the code, please clearly credit MapExt2 and the author.

// --- LOCALE ---

using Colossal;
using System.Collections.Generic;

namespace MapExtPDX
{
    public class LocaleHANT : IDictionarySource
    {
        private readonly ModSettings m_Setting;

        public LocaleHANT(ModSettings setting)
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
                { m_Setting.GetSettingsLocaleID(), " 🄼 大地圖" },

                // ============================================================
                // Tab 1: 地图尺寸
                // ============================================================
                { m_Setting.GetOptionTabLocaleID(ModSettings.kMapSizeModeTab), "地圖尺寸" },

                // --- Group: 地图尺寸模式 ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kMainModeGroup), "地圖尺寸模式" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.PatchModeChoice)), "► 地圖尺寸模式" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.PatchModeChoice)),
                    "⚠️ 變更模式後必須點擊「套用設定」按鈕生效！\n\n模式詳情:\n - ModeA: 57km (4x4) DEM:14m\n - ModeB: 28km (2x2) DEM:7m\n - ModeC: 114km (8x8) DEM:28m\n - ModeD: 43km (3x3) DEM:10.5m (實驗性 - 由於地圖尺寸非2的次方，部分模擬系統可能出現未知異常，請謹慎使用)\n - 純淨模式: 14km 原版(1x1) DEM:3.5m\n\n注意:\n1. 隨著地圖尺寸的增加，DEM地形解析度會相應降低，導致部分山地、水岸與坡道顯得粗糙。如果對地形平滑度要求較高，建議使用較為平坦的地圖或使用模組工具進行修飾。\n2. 由於遊戲底層的浮點精度限制，在地圖邊緣區域可能會出現模擬數據計算偏差（產生虛假的視覺效果），使用 114km 模式時尤為明顯。建議將城市活動中心（住/商/工）儘量建設在地圖中心區域。\n\n⚠️ 【重要警告】：點擊「套用設定」後必須完全重啟遊戲。重啟之前，本次遊戲仍按目前模式運行，為新模式製作的存檔也無法載入。"
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ModSettingCoreValue)),
                    "• 當前已套用地圖尺寸"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ModSettingCoreValue)),
                    "當前已選擇並成功套用的地圖尺寸。該尺寸指地圖邊長。單位為公尺。\n⚠️ 注意: 雖然本模組具有存檔驗證以防錯誤載入不同尺寸地圖存檔，但仍然強烈建議在使用本模組載入遊戲存檔前，請備份好您的所有遊戲存檔(推薦Skyve)，以防遊戲崩潰或各種奇特問題損壞存檔！大地圖製作不易，且行且珍惜。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ApplyPatchChanges)), "► 套用設定" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ApplyPatchChanges)),
                    "儲存所選的地圖尺寸模式，完全重啟遊戲後生效——MapExt 只在啟動時套用一次地圖尺寸。\n\n重啟之前，本次遊戲仍按目前模式運行，為新模式製作的存檔也無法載入。"
                },

                // --- Group: 地形-水体优化 (Beta) ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kTerrainWaterOptGroup), "地形-水體效能最佳化 (可於遊戲中即時調節)" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.TerrainBufferPrealloc)), "地形緩衝預分配" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.TerrainBufferPrealloc)),
                    "根據地圖倍率在首幀預分配更大的 GPU StructuredBuffer，" +
                    "避免大量建築/道路可見時執行階段動態擴容卡頓。\n\n" +
                    "★ 建議：大地圖全部開啟，無視覺副作用。\n" +
                    "★ 提示：遊戲內修改後，下次讀檔或開新城時生效。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.TerrainCascadeThrottle)), "⚠ 遠景地形降頻更新（實驗性）" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.TerrainCascadeThrottle)),
                    "透過將遠距地形級聯層每 4 幀更新一次（而非每幀）來降低 GPU 負載。\n\n" +
                    "⚠ 警告：移動相機時可能出現地形偏移/錯位，" +
                    "因為級聯視埠範圍每幀更新但渲染被降頻。\n\n" +
                    "★ 建議：除非在超大地圖上遇到嚴重 GPU 瓶頸，否則保持關閉。\n" +
                    "★ 提示：該選項即時生效無須重啟。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.TerrainDownsampleThrottle)), "背景地形按需降採樣" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.TerrainDownsampleThrottle)),
                    "當地形級聯未被重繪時，跳過每幀的背景高度圖降採樣 dispatch。\n\n" +
                    "原版每幀無條件執行這次 compute dispatch，但其輸出只在級聯實際重繪時才會改變——" +
                    "相機靜止且無地形修改時，逐幀結果完全相同。\n\n" +
                    "僅對有背景世界地圖的存檔有效；若已停用背景世界地圖，本選項無作用。\n\n" +
                    "★ 建議：存檔有背景世界地圖時開啟，GPU 收益小但穩定。\n" +
                    "★ 提示：該選項即時生效無須重啟。"
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.WaterSimQuality)),
                    "► 水體模擬品質"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.WaterSimQuality)),
                    "控制水系統 CPU 和 GPU 計算的更新頻率，以提升大地圖的更新率和遊戲速度。\n\n" +
                    " - Vanilla: 原版高精度：每幀排程計算，效果最好，消耗最大。\n" +
                    " - Reduced: 降低消耗：每幀計算並傳播水體，但關閉背景大地圖邊緣的水流計算。\n" +
                    " - Minimal: 極簡性能：每四幀模擬一次（跳過 3 幀），關閉背景水與水流模糊，將大幅降低 GPU 請求頻率，可能會有些微的水流卡頓。\n" +
                    " - Paused: 暫停流體：完全凍結水體流動計算（水面將靜止但水位不會出現大變化）。\n\n" +
                    "★ 提示：該選項即時生效無須重啟。"
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.WaterAsyncCompute)),
                    "水體 Async Compute（已掛起）"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.WaterAsyncCompute)),
                    "已掛起並隱藏。此選項原本讓水模擬走獨立的 GPU Compute 佇列，與圖形渲染管線並行執行。\n\n" +
                    "移除原因是兩個與顯示卡／驅動無關的缺陷：\n" +
                    " - 水模擬的紋理清除步驟用的是圖形指令，async compute 佇列會拒收。" +
                    "該次清除於是靜默不發生，海水傳播紋理保留了上一輪的殘留資料——" +
                    "使用地形筆刷或變更海平面時，會造成水位與海岸邊界錯誤。\n" +
                    " - 水紋理在同一幀還會被水面渲染、雪模擬與地形系統在圖形佇列側讀取，" +
                    "而原版全庫沒有任何跨佇列同步機制。\n\n" +
                    "設定鍵僅為讓既有設定檔仍可讀取而保留，實際恆為關閉。"
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.WaterPauseFreeze)),
                    "暫停時凍結水模擬"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.WaterPauseFreeze)),
                    "遊戲暫停時，原版仍會每幀空轉整條水模擬 GPU 管線（時間步長為 0，物理不推進，純屬浪費）。\n\n" +
                    "開啟後暫停即凍結水模擬，取消暫停自動恢復；放置建築等地形變更期間會自動讓行，待水面適應新地形後再凍結。\n\n" +
                    "★ 建議：保持開啟。近零風險——水面流動動畫由著色器時間驅動，不受影響。\n" +
                    "★ 提示：該選項即時生效無須重啟。"
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.SnowSimFreeze)),
                    "凍結雪模擬"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.SnowSimFreeze)),
                    "雪深模擬每 4 個模擬幀對全圖做一次 GPU 計算，且沒有溫度門檻——即使夏季無雪也照常執行。\n\n" +
                    " - Off: 原版行為，始終模擬。\n" +
                    " - Auto: 僅在明確無雪的天氣下凍結（氣溫明顯高於冰點且無降水），一旦轉冷或開始降水立即自動解凍，無可見副作用。\n" +
                    " - Always: 最省，但降雪不再積累、積雪不再消融。\n\n" +
                    "★ 建議：Auto — 在不改變積雪表現的前提下，省掉夏季空轉的全圖計算。\n" +
                    "★ 提示：該選項即時生效無須重啟。Dev Debug 面板的 snow sim speed 仍然有效：" +
                    "在那裡設定的數值會在解凍時恢復。"
                },

                // (隐藏项 - 保留用于序列化)
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.TerrainResolution)), "地形解析度" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.TerrainResolution)),
                    "新建地圖的地形高度圖解析度。8192 提供更精細的地形編輯和渲染（使用地形筆刷時尤為明顯）。" +
                    "已有存檔將保持其原始解析度。\n" +
                    "⚠️ 修改後需重啟遊戲。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.WaterResolution)), "水體模擬解析度" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.WaterResolution)),
                    "水體模擬紋理大小。較低的值可大幅降低 GPU/顯示記憶體佔用，視覺影響極小。" +
                    "大地圖建議使用 512 或 256。\n" +
                    "⚠️ 修改後載入舊存檔時水面將重設（河流和湖泊會從水源重新注水）。\n" +
                    "⚠️ 修改後需重啟遊戲。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.VRAMEstimate)), "地形/水體預估顯示記憶體佔用" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.VRAMEstimate)),
                    "當前解析度設定下地形級聯紋理和水體模擬紋理的大致 GPU 顯示記憶體佔用量。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.WaterTextureFormat)), "水模擬貼圖精度 (顯示記憶體優化)" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.WaterTextureFormat)),
                    "將原本 32 浮點的模擬通道數據強制壓縮到 16 浮點，省去高達 43% 的顯示記憶體佔用並將理論上的頻寬開銷減半，極大提升 GPU 模擬性能限制。\n\n" +
                    " - 原版 HDR (32-bit)：精度高無損，消耗約 180MB 顯示記憶體。 \n" +
                    " - 性能模式 (16-bit)：精度有損，消耗約 105MB 顯示記憶體。在水深大於 100 公尺時邊緣可能會因截斷出現計算波紋（通常很少見）。\n\n" +
                    "⚠️ 修改後需【重啟遊戲】或重新讀取存檔生效。"
                },

                // --- Group: 经济系统修复 ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kEcoGroup), "經濟系統修復" },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.isEnableEconomyFix)),
                    "• 經濟系統修復與效能最佳化（Beta 總開關）"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.isEnableEconomyFix)),
                    "【此修正檔目前處於測試階段 (Beta)】\n優化並修復以下系統，以適配百萬人口規模的巨型城市：\n - 住宅/商業/工業需求系統\n - 家庭找房系統\n - 家庭行為系統 (消費行為修正)\n - 市民尋找工作系統\n - 租金計算系統\n - 資源採購與服務覆蓋尋路系統\n - 居民 AI 尋路最佳化\n\n⚠️ 【重要】：變更此項設定後，【必須重啟遊戲】，否則不會生效並且會引發不可預知的 Bug！"
                },

                // --- Group: 警告 ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kNoteGroup), "警告" },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ModeChangeWarningMessage)),
                    "⚠️ 變更上述【任一】選項後，請務必【重啟遊戲】再讀取存檔！"
                },

                // ============================================================
                // Tab 2: EconomyEX
                // ============================================================
                { m_Setting.GetOptionTabLocaleID(ModSettings.kMiscTab), "經濟修復與最佳化" },

                // --- Group: 经济子系统开关 ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kEcoSystemEnableGroup), "經濟子系統開關 (重啟遊戲後生效)" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.EnableDemandEcoSystem)), "├─ RCI 需求調節系統組" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.EnableDemandEcoSystem)),
                    "優化居住、商業、工業需求計算模型，使之更平滑合理，並匹配百萬人口規模的巨型城市。\n\n⚠️ 修改後需重啟遊戲生效。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.EnableJobSearchEcoSystem)), "├─ 找工作系統組" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.EnableJobSearchEcoSystem)),
                    "優化市民找工作行為與匹配演算法，提升就業尋找效率。\n\n與其他修改同一求職系統的模組存在功能重疊。\n⚠️ 修改後需重啟遊戲生效。"
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.EnableHouseholdPropertyEcoSystem)),
                    "├─ 找房與租金系統組"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.EnableHouseholdPropertyEcoSystem)),
                    "優化家庭找房尋路計算；包含真實地價和租金計算（Land Value）重構，使之更加合理。\n\n⚠️ 修改後需重啟遊戲生效。"
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.EnableResourceBuyerEcoSystem)),
                    "├─ 消費採購與服務覆蓋尋路系統組"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.EnableResourceBuyerEcoSystem)),
                    "優化市民購物與企業採購的資源匹配，並優化服務覆蓋尋路，大幅降低超遠路程規劃產生的性能開銷。\n\n偵測到替換同一系統的已知衝突模組時，本分組在本次遊戲中自動停用。\n⚠️ 修改後需重啟遊戲生效。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.EnableResidentAIEcoSystem)), "└─ 居民 AI 尋路最佳化" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.EnableResidentAIEcoSystem)),
                    "把居民的尋路請求分攤到多幀處理，避免擠在同一幀造成卡頓；上班改依「找工作最高尋路成本」，回家、上學與搬離城市改依「找房搬家最高尋路成本」，大地圖上的遠距離出行不再受原版上限限制。\n\n偵測到替換同一系統的已知衝突模組時，本分組在本次遊戲中自動停用。\n⚠️ 修改後需重啟遊戲生效。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.EnableDownstreamAIEcoSystem)), "└─ 載具 AI 與尋路系統組" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.EnableDownstreamAIEcoSystem)),
                    "替換私家車 AI、計程車 AI 和找學校系統為可配置版本，按出行目的分級設定尋路成本上限（CS2 1.7.0f 起休閒系統暫退回原版引擎）。防止車輛在大地圖中因尋路成本超過原版硬編碼上限而在途中消失。\n\n偵測到替換同一系統的已知衝突模組時，本分組在本次遊戲中自動停用。\n⚠️ 修改後需重啟遊戲生效。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ResetEcoSystemToggles)), "重設" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ResetEcoSystemToggles)),
                    "將所有經濟子系統開關恢復為預設值。"
                },
                {
                    m_Setting.GetOptionWarningLocaleID(nameof(ModSettings.ResetEcoSystemToggles)),
                    "確認要將所有經濟子系統開關重設為預設值嗎？"
                },
                // --- 首页顶部：推荐配套工具（不显示组名，使用 ValueField 居中并支持悬停说明）---
                // 注：说明中的“64”与 MapExTools StartupKeys 的受管键数一致，增删设置时需同步更新
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.CompanionToolTip)), "★ 推薦使用MapExTools取得更多設定和更全衝突預檢(詳見Mod網頁)" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.CompanionToolTip)),
                    "可選的免費開源 Windows 配套桌面工具。\n\n" +
                    "★ 遊戲關閉時離線編輯全部 64 項 MapExt 設定。\n" +
                    "★ 切換地圖尺寸模式與播放集、離線啟用/停用模組，並跳過 Paradox 啟動器直啟遊戲。\n" +
                    "★ 執行完整位元組碼衝突預檢與異常模組檢查（實驗性），診斷日誌、檢視高度圖、重新命名 .cok 存檔及編輯本地地圖標題簡介。\n" +
                    "★ 不隨本模組打包——請前往 GitHub Releases 下載（詳見 MapExt 模組網頁的 GitHub 連結）。"
                },

                // --- 首页末尾：兼容性与运行状态 ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kStatusGroup), "相容性與執行狀態" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.DetectedConflictMods)), "偵測到的衝突Mod" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.DetectedConflictMods)),
                    "列出啟動時偵測到的已知第三方衝突Mod。啟動時一次性掃描，零執行時開銷。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ConflictWarning)), "衝突警告" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ConflictWarning)),
                    "偵測到的與其他模組修改相同原版系統的衝突資訊。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.SystemStatusReport)), "系統狀態" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.SystemStatusReport)),
                    "本次執行的狀態：關鍵修正未能完整套用時顯示 DEGRADED（降級）；地圖尺寸模式或經濟分組變更後需重啟才生效時顯示 Restart pending（待重啟）；其後是經濟替換系統的檢查結果。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.RefreshStatus)), "重新整理狀態" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.RefreshStatus)),
                    "點擊手動重新整理衝突偵測和系統狀態顯示。"
                },

                // --- Group: 寻路成本上限 ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kPathfindingGroup), "尋路成本上限 (可於遊戲中即時調節)" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ShoppingMaxCost)), "購物最高尋路成本" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ShoppingMaxCost)),
                    "控制市民為了買東西（如雜貨、餐飲）願意承受的最大出行成本。數值越低，市民在找不到商店時放棄得越快，能大幅降低大地圖下的 CPU 負擔。\n" +
                    "★ 建議值：\n" +
                    " - 14km / 28km： 8000\n" +
                    " - 57km / 114km：8000 ~ 12000"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.CompanyShoppingMaxCost)), "公司貨運最高尋路成本" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.CompanyShoppingMaxCost)),
                    "控制公司（工廠/商店）尋找材料並呼叫貨車送貨的最大搜尋範圍。由於公司補貨通常不局限於本地，極高數值（最大 20 萬）可允許公司在全圖範圍內尋找資源，防止在大地圖中出現材料荒。\n" +
                    "★ 建議值：\n" +
                    " - 全地圖通用：200000"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.LeisureMaxCost)), "休閒觀光最高尋路成本" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.LeisureMaxCost)),
                    "控制市民前往已選休閒目的地（公園、地標、觀光）時的出行段最高尋路成本（作用於出行生成、私家車 AI 與計程車 AI；公園疊加區目標放寬至不低於找房上限）。自 CS2 1.7.0f 起，休閒目的地選擇已退回原版系統並按出行優先級動態限定（預設約 4250～12750），本項只限制前往目的地的出行段。\n" +
                    "★ 建議值：\n" +
                    " - 14km / 28km： 8000 ~ 12000\n" +
                    " - 57km / 114km：12000 ~ 20000"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.EmergencyMaxCost)), "就醫/犯罪最高尋路成本" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.EmergencyMaxCost)),
                    "控制市民生病就醫、犯罪以及私家車/計程車前往避難所的最大尋路成本上限（1000 ~ 200000）。\n" +
                    "★ 提示：17000 對齊原版基線；擴展大地圖中若醫院或避難所距離居民區較遠可適當調高，希望限制在就近服務則可調低。\n" +
                    "★ 建議值：\n" +
                    " - 預設：17000（上限：200000）"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.FindJobMaxCost)), "找工作最高尋路成本" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.FindJobMaxCost)),
                    "控制市民尋找工作崗位的最大搜尋範圍上限；啟用相關尋路系統組（消費採購與服務覆蓋、居民 AI、載具 AI）後，也用於上班通勤尋路。該值越高，大地圖遠郊孤島小鎮越容易招到工人。\n" +
                    "★ 建議值：\n" +
                    " - 全地圖通用：200000（預設）"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.FindHomeMaxCost)), "找房搬家最高尋路成本" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.FindHomeMaxCost)),
                    "控制市民搬家找房時的最大搜尋範圍上限；啟用相關尋路系統組（消費採購與服務覆蓋、居民 AI、載具 AI）後，也用於回家、上學等剛需出行、搬離城市及公園疊加區休閒出行的尋路。提升此數值可讓市民跨越整張大地圖找房，避免偏遠新城無人入住，建議直接拉滿。\n" +
                    "★ 建議值：\n" +
                    " - 全地圖通用：200000"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.FindSchoolElementaryMaxCost)), "找小學最高尋路成本" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.FindSchoolElementaryMaxCost)),
                    "控制小學生尋找學校願意走的最遠路線開銷。較小的值能強迫小學生只能就近入學。\n" +
                    "★ 建議值：\n" +
                    " - 全地圖通用：10000"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.FindSchoolHighSchoolMaxCost)), "找高中最高尋路成本" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.FindSchoolHighSchoolMaxCost)),
                    "控制中學生尋找高中能夠跨越的最大路線開銷。\n" +
                    "★ 建議值：\n" +
                    " - 全地圖通用：17000"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.FindSchoolCollegeMaxCost)), "找學院最高尋路成本" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.FindSchoolCollegeMaxCost)),
                    "控制尋找學院(大專)級別的最大範圍。\n" +
                    "★ 建議值：\n" +
                    " - 全地圖通用：50000"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.FindSchoolUniversityMaxCost)), "找大學最高尋路成本" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.FindSchoolUniversityMaxCost)),
                    "控制尋找大學的最大範圍。如果是全圖唯一的大學城城邦，建議拉滿以覆蓋全圖每個角落。\n" +
                    "★ 建議值：\n" +
                    " - 全地圖通用：100000 ~ 200000"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ResetPathfinding)), "重設" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ResetPathfinding)),
                    "將所有尋路成本上限參數恢復為預設值。"
                },
                {
                    m_Setting.GetOptionWarningLocaleID(nameof(ModSettings.ResetPathfinding)),
                    "確認要將所有尋路參數重設為預設值嗎？"
                },

                // --- Group: 经济行为与吞吐量 ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kEcoBehaviorGroup), "經濟行為與吞吐量 (可於遊戲中即時調節)" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.JobSeekerCap)), "找工作系統：求職吞吐量" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.JobSeekerCap)),
                    "每次系統更新最多建立的求職者數量。城市人口越大可適當提高。\n" +
                    "較高的值加快就業尋找速度，但增加 CPU 負擔。可於遊戲中即時調節。\n" +
                    "★ 建議值：\n" +
                    " - 50萬以下人口：200 ~ 500\n" +
                    " - 200萬人口：500 ~ 1000\n" +
                    " - 500萬以上人口：1000 ~ 3000"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.PathfindRequestCap)), "找工作系統：尋路吞吐量" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.PathfindRequestCap)),
                    "每次尋路更新最多處理的求職尋路請求數量。通常為求職吞吐量的 2~4 倍。\n" +
                    "較高的值加快職缺匹配，但增加尋路系統的 CPU 負擔。可於遊戲中即時調節。\n" +
                    "★ 建議值：\n" +
                    " - 50萬以下人口：1000 ~ 2000\n" +
                    " - 200萬人口：2000 ~ 4000\n" +
                    " - 500萬以上人口：4000 ~ 8000"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ShoppingTrafficReduction)), "購物頻率人口衰減係數（×0.0001）" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ShoppingTrafficReduction)),
                    "[CS2 1.7.0f 暫未生效且已隱藏 — 家庭購物頻率已對齊官方 1.7.0f；保留鍵以相容舊設定，留待後續評估]\n\n" +
                    "控制城市人口對家庭購物機率的衰減影響。公式：shopChance = 200 / sqrt(係數 × 人口)。" +
                    "數值越大，高人口時購物機率越低，商業區交易量越少。\n\n" +
                    "★ 不同人口規模的效果對照：（以預設值 0.0004 為例）\n" +
                    " - 1萬人口：shopChance ≈ 100% → 幾乎每戶都購物\n" +
                    " - 10萬人口：shopChance ≈ 32% → 三分之一家庭購物\n" +
                    " - 100萬人口：shopChance ≈ 10% → 十分之一家庭購物\n" +
                    " - 500萬人口：shopChance ≈ 4% → 極少數家庭購物\n\n" +
                    "★ 按人口規模調節建議：\n" +
                    " - 10萬以下小城市：0.0004（預設，與原版一致）\n" +
                    " - 10萬~50萬中型城市：0.0003 ~ 0.0004\n" +
                    " - 50萬~200萬大型城市：0.0002 ~ 0.0003\n" +
                    " - 200萬以上超大城市：0.0001 ~ 0.0002\n\n" +
                    "可於遊戲中即時調節。降低此值可鼓勵消費、提升商業區收入。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.HouseholdResourceDemandMultiplier)), "家庭單次購物量倍率" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.HouseholdResourceDemandMultiplier)),
                    "每次家庭購物時的資源購買量倍率（CS2 1.7.0f 機制）。\n\n" +
                    "★ 作用機制：\n" +
                    " - 家庭日常資源消耗已按更新間隔補償，1.0 即原版單次購買量。\n" +
                    " - 調高此值會讓部分家庭單次買得更多、購物次數更少，進而減少購物出行頻次。\n" +
                    " - 但店鋪庫存門檻（需求量的一半）也會同步提高；設定過高會讓家庭找不到庫存足夠的商店。\n\n" +
                    "★ 觀察指標：若商店有貨但家庭頻繁買不到商品，請向 1.0 方向調低此值。\n" +
                    "遊戲中即時生效。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.HomeSeekerCap)), "找房系統：搬家吞吐量" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.HomeSeekerCap)),
                    "每幀最多處理的【已有住房但想搬家】的家庭數量。此參數控制系統每次更新(16幀/次)中評估搬家請求的速率。" +
                    "數值越大，搬家匹配越快，但單幀 CPU 開銷越高（FindPropertyJob 為單線程）。\n\n" +
                    "★ 調節建議：\n" +
                    " - 50萬以下人口：64 ~ 128（預設）\n" +
                    " - 200萬人口：128 ~ 256\n" +
                    " - 500萬以上人口：256 ~ 512\n\n" +
                    "★ 如何判斷：若城市中大量家庭不主動搬遷（明明有更好住房），說明吞吐量不足，請提高此值。" +
                    "若遊戲出現卡頓，請降低此值。可於遊戲中即時調節。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.HomelessSeekerCap)), "找房系統：流浪安置吞吐量" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.HomelessSeekerCap)),
                    "每幀最多處理的【無家可歸】家庭找房數量。流浪家庭的找房優先級高於搬家家庭。" +
                    "此參數決定無家可歸者被安置的速度。\n\n" +
                    "★ 調節建議：\n" +
                    " - 50萬以下人口：640 ~ 1280（預設）\n" +
                    " - 200萬人口：1280 ~ 2560\n" +
                    " - 500萬以上人口：2560 ~ 5120\n\n" +
                    "★ 如何判斷：若城市中大量流浪漢長期無法入住空置住宅，請提高此值。" +
                    "若大量流浪同時湧入導致更新率驟降，請降低此值。可於遊戲中即時調節。"
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ResourceSellerCandidateCap)),
                    "採購尋路：候選供應商上限"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ResourceSellerCandidateCap)),
                    "企業採購尋路（ResourceSeller）在每個實體區塊（chunk）中最多收集的合格候選供應商數量。" +
                    "湊滿即結束該區塊的掃描（Early Exit），不再為區塊內其餘企業逐一評分。" +
                    "掃描是跨區塊並行的，因此交給 A* 的候選總數約為「本上限 × 區塊數」，仍遠少於全城逐一評分，" +
                    "大城市下可降低尋路 Setup 階段的 CPU 開銷。\n\n" +
                    "★ 調節建議：\n" +
                    " - 效能優先：3 ~ 5（更激進的提前退出）\n" +
                    " - 平衡模式：8（預設）\n" +
                    " - 貼近原版：15 ~ 20（更接近全域最優貨源）\n\n" +
                    "★ 稀缺資源自帶保護：某資源全城僅少數供應商時，合格候選永遠湊不滿，" +
                    "系統會自然遍歷完全城，不會漏找稀缺貨源。\n" +
                    "★ 如何判斷：若商店／工廠頻繁缺貨（附近有貨源卻拿不到），請提高此值。" +
                    "若大城市尋路卡頓，請降低此值。可於遊戲中即時調節。"
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.LeisureCandidateCap)),
                    "休閒尋路：候選設施上限"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.LeisureCandidateCap)),
                    "[CS2 1.7.0f 暫未生效且已隱藏 — 休閒尋路已暫退回原版引擎；保留鍵以相容舊設定，留待後續評估]\n\n" +
                    "市民休閒尋路（Leisure）在每個實體區塊（chunk）中最多收集的合格休閒設施候選數量。" +
                    "湊滿即結束該區塊的掃描（Early Exit）。掃描是跨區塊並行的，" +
                    "因此交給 A* 的候選總數約為「本上限 × 區塊數」，仍遠少於全城逐一評分，" +
                    "大城市下可降低尋路 Setup 階段的 CPU 開銷。\n\n" +
                    "★ 調節建議：\n" +
                    " - 效能優先：3 ~ 4（更激進的提前退出）\n" +
                    " - 平衡模式：6（預設）\n" +
                    " - 貼近原版：10 ~ 15（更接近全域最優）\n\n" +
                    "★ 品質損失極低：多數休閒候選成本為 0，A* 引擎會以實際路徑距離排序挑選就近設施，" +
                    "提前退出幾乎不影響選擇品質。\n" +
                    "★ 稀缺設施自帶保護：某類型休閒設施稀少時，合格候選永遠湊不滿，" +
                    "系統會自然遍歷完全城，不會漏找。\n" +
                    "★ 如何判斷：若市民在休閒設施充足處卻頻繁找不到目標，請提高此值。" +
                    "若大城市尋路卡頓，請降低此值。可於遊戲中即時調節。"
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.FindHomeCandidateCap)),
                    "找房尋路：候選房產上限"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.FindHomeCandidateCap)),
                    "家庭找房尋路（FindHome）在每個實體區塊（chunk）中最多收集的合格候選房產數量。" +
                    "湊滿即結束該區塊的掃描（Early Exit）。掃描是跨區塊並行的，" +
                    "因此交給 A* 的候選總數約為「本上限 × 區塊數」，仍遠少於全城逐一評分。\n\n" +
                    "★ 與購物／休閒的關鍵差異：找房候選的成本是「房產綜合評分」（GetPropertyScore：地段、污染、服務覆蓋、租金等），" +
                    "並非同質的 0 值。因此本上限越小，家庭越可能住進「評分次優但仍可接受」的房產，" +
                    "而非全城最佳匹配——這是「效能 ↔ 居住品質匹配度」的直接取捨，與購物／休閒（多為 0 成本、可由 A* 距離兜底）不同。\n\n" +
                    "★ 效能面：此值主要影響單次找房迴圈的長度，而非整體效能量級（量級由「有無 Early Exit」決定，現有 Early Exit 已將全城掃描砍得很好）。" +
                    "調此值的邊際效能收益偏低，主要價值在於讓你依城市規模微調品質與吞吐的平衡。\n\n" +
                    "★ 調節建議：\n" +
                    " - 平衡（預設）：5\n" +
                    " - 追求居住品質／候選充足的大城市：8 ~ 12（收集更多候選，匹配更佳但單次開銷略增）\n" +
                    " - 效能優先：3 ~ 4（更早退出，可能略增搬家頻率）\n\n" +
                    "★ 稀缺保護：符合租金條件的房產稀少時，合格候選永遠湊不滿，系統會自然遍歷完全城，不會漏找。\n" +
                    "★ 如何判斷：若家庭頻繁住進遠處或明顯次優房、搬家過於頻繁，請提高此值。" +
                    "若大城市找房尋路卡頓，請降低此值。可於遊戲中即時調節。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ResetEcoBehavior)), "重設" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ResetEcoBehavior)),
                    "將所有經濟行為與吞吐量參數恢復為預設值。"
                },
                {
                    m_Setting.GetOptionWarningLocaleID(nameof(ModSettings.ResetEcoBehavior)),
                    "確認要將所有經濟行為參數重設為預設值嗎？"
                },

                // ============================================================
                // Tab 3: 租金管控
                // ============================================================
                { m_Setting.GetOptionTabLocaleID(ModSettings.kRentControlTab), "租金管控" },

                // --- Group: 地价因子 ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kLandValueFactorGroup), "地價因子 (可於遊戲中即時調節)" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.LandValueEnvironmentEffect)), "環境對地價的影響" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.LandValueEnvironmentEffect)),
                    "控制環境因子（地形吸引力、電信覆蓋、污染懲罰等）對道路 Edge 地價與網格背景地價的傳遞比例。\n\n" +
                    "本地價系統在全模式（含 14km 原版尺寸）下生效。自 CS2 1.7.0f 起，網格地價除影響建築租金外，還參與公園疊加區維護費計算。\n\n" +
                    "★ 係數參考：\n" +
                    " - 0%：關閉環境加減成，但仍保留本模組的地價基線與服務加成上限（不等效於原版公式）\n" +
                    " - 40%：平衡模式 — 保留地價差異化同時控制租金與公園維護費（預設推薦）\n" +
                    " - 70%：高真實感 — 黃金地段地價與租金明顯上漲\n" +
                    " - 100%：環境因子完全傳遞 — 可能出現大面積高租金警告與偏高的公園疊加區維護費\n\n" +
                    "可於遊戲中即時調節。地價變化會隨時間平滑過渡。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ServiceBonusCapMultiplier)), "服務加成上限乘數" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ServiceBonusCapMultiplier)),
                    "縮放服務覆蓋（醫療、警務、教育、交通）對 Edge 地價加成的上限。\n\n" +
                    "★ 係數參考：\n" +
                    " - 100%：Mod 預設上限\n" +
                    " - 50%：上限減半 — 降低服務密集區地價的溢價\n" +
                    " - 200%：上限翻倍 — 放大服務設施的區位優勢\n\n" +
                    "可於遊戲中即時調節。"
                },

                // --- Group: 租金公式 ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kRentFormulaGroup), "租金公式調節 (可於遊戲中即時調節)" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.RentMultiplierResidential)), "住宅租金總乘數" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.RentMultiplierResidential)),
                    "應用於所有住宅租金的總體乘數。100% = 等效原版公式。降低此值可全面降低住宅租金。\n\n可於遊戲中即時調節。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.RentMultiplierCommercial)), "商業租金總乘數" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.RentMultiplierCommercial)),
                    "應用於所有商業租金的總體乘數。100% = 等效原版公式。降低此值有助於商業在高地價區域生存。\n\n可於遊戲中即時調節。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.RentMultiplierIndustrial)), "工業租金總乘數" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.RentMultiplierIndustrial)),
                    "應用於所有工業租金的總體乘數。100% = 等效原版公式。\n\n可於遊戲中即時調節。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.LandValueFactorResidential)), "住宅：地價貢獻係數" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.LandValueFactorResidential)),
                    "控制 Edge 地價對住宅租金的影響強度。0% = 租金完全忽略地價，100% = 原版公式權重。\n\n可於遊戲中即時調節。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.LandValueFactorCommercial)), "商業：地價貢獻係數" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.LandValueFactorCommercial)),
                    "控制 Edge 地價對商業租金的影響強度。降低此值有助於商鋪在黃金地段生存。\n\n可於遊戲中即時調節。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.LandValueFactorIndustrial)), "工業：地價貢獻係數" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.LandValueFactorIndustrial)),
                    "控制 Edge 地價對工業租金的影響強度。\n\n可於遊戲中即時調節。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.LevelFactorResidential)), "住宅：等級貢獻係數" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.LevelFactorResidential)),
                    "控制建築等級（升級層級）對住宅租金的貢獻程度。等級越高通常租金越貴。\n\n可於遊戲中即時調節。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.LevelFactorCommercial)), "商業：等級貢獻係數" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.LevelFactorCommercial)),
                    "控制建築等級對商業租金的貢獻程度。\n\n可於遊戲中即時調節。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.LevelFactorIndustrial)), "工業：等級貢獻係數" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.LevelFactorIndustrial)),
                    "控制建築等級對工業租金的貢獻程度。\n\n可於遊戲中即時調節。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ResetRentControl)), "重設" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ResetRentControl)),
                    "將所有租金管控參數恢復為預設值。"
                },
                {
                    m_Setting.GetOptionWarningLocaleID(nameof(ModSettings.ResetRentControl)),
                    "確認要將所有租金管控參數重設為預設值嗎？"
                },

                // ============================================================
                // Tab 4: 性能工具
                // ============================================================
                { m_Setting.GetOptionTabLocaleID(ModSettings.kPerformanceToolTab), "效能工具" },

                // --- Group: 存档转换 ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kSaveConvertGroup), "存檔轉換 (實驗性)" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.EnableVanillaConversion)), "⚠ 地圖擴展轉換（實驗性）" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.EnableVanillaConversion)),
                    "⚠ 實驗性功能。啟用後，以下三種來源可以擴展到當前 MapExt 模式，轉換前都會彈框確認：\n" +
                    " - 原版 14 km 存檔（含 MapExt 在 14 km 下儲存的存檔）→ 28 km 或 57 km\n" +
                    " - 用原版 14 km 地圖開新城 → 28 km 或 57 km\n" +
                    " - MapExt 28 km 存檔 → 57 km（僅 57 km 模式）\n\n" +
                    "★ 轉換時執行的操作：\n" +
                    " - 合成地形高度圖：原城市留在新地圖中央，外圍由背景地形補齊，沒有背景時為平地\n" +
                    " - 自然資源與地下水保留在中央；28 km 存檔另保留地面與空氣污染、土壤含水量\n" +
                    " - 外部連接都保留在原邊界，可用開發者模式或 Mod 在新邊界補建\n" +
                    " - 存檔：清除車輛與居民，解鎖全部 529 格地圖分塊；開新城：只解鎖中央 9 格\n" +
                    " - 原存檔不會被修改，轉換結果自動另存為新檔（存檔名_MapExt模式）\n\n" +
                    "★ 已知問題：\n" +
                    " - 水體模擬可能需要轉換後透過 MapExt 遊戲內面板手動調整\n" +
                    " - 擴展區域可能出現模擬不穩定\n\n" +
                    "★ 使用風險自負。與「停用背景世界地圖」互斥——啟用其一，另一項會變灰不可選。\n" +
                    "⚠ 轉換完成後需重啟遊戲再遊玩新存檔。"
                },

                // --- Group: 地形性能 ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kTerrainPerfGroup), "地形性能" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.DisableWorldBackdrop)), "⚠ 停用背景世界地圖" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.DisableWorldBackdrop)),
                    "載入已有存檔時，阻止背景世界地圖（World Heightmap）生效。\n\n" +
                    "★ 性能收益：\n" +
                    " - 每幀節省約 0.5-2ms GPU 時間\n" +
                    " - 減少 ~37MB 顯示記憶體佔用\n" +
                    " - 消除 CPU 主執行緒同步阻塞等待 GPU 回讀\n\n" +
                    "★ 副作用：可玩區域外的遠景變為平坦地形。\n\n" +
                    "⚠ 開啟後儲存存檔，背景世界地圖數據將永久丟失！\n" +
                    "★ 與「地圖擴展轉換」互斥——啟用其一，另一項會變灰不可選。\n" +
                    "★ 提示：僅對包含背景世界地圖的存檔有效。無需重啟，重新載入存檔即可生效。"
                },

                // --- Group: NoDogs ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kNoDogsGroup), "寵物控制 (NoDogs)" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.NoDogsOnStreet)), "NoDogs：禁止外出" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.NoDogsOnStreet)),
                    "禁止寵物外出上街（關閉生成、渲染與尋路）。邏輯寵物實體仍存在於記憶體中。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.NoDogsGeneration)), "NoDogs：阻止新生成" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.NoDogsGeneration)),
                    "將新家庭的寵物生成機率歸零，阻止新移民攜帶寵物。已有寵物保留不變。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.NoDogsPurge)), "⚠ NoDogs：清除所有存量" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.NoDogsPurge)),
                    "⚠ 警告：移除存檔中所有已有寵物實體，最大化性能提升。清除後已有家庭不會再獲得寵物，只有新搬入的家庭才會自帶（若未阻止生成）。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ApplyNoDogs)), "► 套用 NoDogs 設定" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ApplyNoDogs)),
                    "點擊後上方勾選才會生效。未點擊此按鈕前，勾選不會對遊戲產生任何影響。"
                },
                {
                    m_Setting.GetOptionWarningLocaleID(nameof(ModSettings.ApplyNoDogs)),
                    "確認套用 NoDogs 設定？若勾選了「清除所有存量」，所有寵物將被永久移除！"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.DislayPetCount)), "當前邏輯寵物數" },
                { m_Setting.GetOptionDescLocaleID(nameof(ModSettings.DislayPetCount)), "地圖上當前的邏輯寵物實體數量統計。" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.RefreshPetCount)), "重新整理寵物統計" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.RefreshPetCount)),
                    "點擊以重新計算地圖上的活動寵物實體數量。這只是一個統計，對遊戲狀態無任何影響。"
                },

                // --- Group: 过境交通控制 ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kNoTrafficGroup), "過境交通控制" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.NoThroughTraffic)), "禁止過境交通" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.NoThroughTraffic)),
                    "禁止所有過境交通工具出現，降低尋路計算量和交通擁堵。 (可能需要執行一段時間生效)"
                },

                // --- Group: 编辑器工具 ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kEditorToolGroup), "編輯器工具" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.TerrainBrushRoadBlock)), "地形筆刷道路阻擋（測試）" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.TerrainBrushRoadBlock)),
                    "啟用後，地形工具（升降/平整/坡度/平滑）的效果不會穿越道路傳播到另一側。" +
                    "道路自動成為地形編輯的邊界，方便河岸修整。\n\n" +
                    "★ 提示：即時生效，無需重啟。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.TerrainBrushRoadMargin)), "道路阻擋寬度餘量（m）" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.TerrainBrushRoadMargin)),
                    "道路邊緣兩側的額外保護寬度。值越大，道路附近受保護的區域越寬。" +
                    "改變後下一筆立刻生效。\n\n" +
                    "★ 建議值：大多數道路 1.0 ~ 4.0m。"
                },

                // ============================================================
                // Tab 5: 界面
                // ============================================================
                { m_Setting.GetOptionTabLocaleID(ModSettings.kUITab), "介面" },

                // --- Group: 游戏内 UI 外观 ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kInGameUIGroup), "遊戲內 UI 外觀" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.UIMenuPanelWidth)), "左側選單面板寬度" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.UIMenuPanelWidth)),
                    "控制左側選單面板的寬度（rem 單位）。也可以在遊戲內透過拖曳面板邊緣調整。預設值：200，範圍：160~320。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.UIDetailPanelWidth)), "右側詳情面板寬度" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.UIDetailPanelWidth)),
                    "控制右側詳情面板的寬度（rem 單位）。也可以在遊戲內透過拖曳面板邊緣調整。預設值：220，範圍：200~450。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.UIPanelHeight)), "左側選單面板高度" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.UIPanelHeight)),
                    "控制左側面板的高度（rem 單位）。也可以在遊戲內透過拖曳面板底部調整。預設值：1000，範圍：300~1000。"
                },

                // --- Group: 仪表盘默认展开区块 ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kDashboardSectionsGroup), "儀表板預設展開區塊" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.DashboardDefaultCityStats)), "城市統計" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.DashboardDefaultCityStats)),
                    "勾選後，開啟儀表板時「城市統計」區塊將自動展開。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.DashboardDefaultResidential)), "住宅市場" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.DashboardDefaultResidential)),
                    "勾選後，開啟儀表板時「住宅市場」區塊將自動展開。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.DashboardDefaultCommercial)), "商業市場" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.DashboardDefaultCommercial)),
                    "勾選後，開啟儀表板時「商業市場」區塊將自動展開。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.DashboardDefaultActivity)), "人口活動" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.DashboardDefaultActivity)),
                    "勾選後，開啟儀表板時「人口活動」區塊將自動展開。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.DashboardDefaultMisc)), "其他" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.DashboardDefaultMisc)),
                    "勾選後，開啟儀表板時「其他」區塊將自動展開。"
                },

                // ============================================================
                // Tab 6: 开发者选项
                // ============================================================
                { m_Setting.GetOptionTabLocaleID(ModSettings.kDebugTab), "開發者選項" },

                // --- Group: 人口诊断 ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kPopDiagGroup), "人口診斷" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.PopDiagReport)), "診斷報告" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.PopDiagReport)),
                    "人口健康度即時快照：\n" +
                    " - Households：常駐家庭總數與住房率\n" +
                    " - MovingAway：正在離開城市的家庭（靜默刪除候選）\n" +
                    " - Homeless：當前無家可歸的家庭\n" +
                    " - Seekers：正在找房的家庭（housed = 升級/被驅逐，homeless = 新到達）\n" +
                    " - HighRent Buildings：高租金警告建築數\n\n" +
                    "點擊「重新整理」更新。此診斷僅讀取數據，不影響遊戲狀態。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.RefreshPopDiag)), "重新整理診斷" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.RefreshPopDiag)),
                    "點擊以查詢當前 ECS 世界中的人口健康度指標。結果顯示在上方。"
                },

                // --- Group: 开发者选项 ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kDebugGroup), "開發者選項" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.DisableLoadGameValidation)), "× 關閉讀檔尺寸檢查" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.DisableLoadGameValidation)),
                    "⚠️ 警告！預設(不勾選)為啟用遊戲讀取存檔驗證，以防止錯誤設定地圖尺寸模式而讀取不同尺寸的存檔造成損壞存檔！\n該選項勾選後將取消驗證，僅用於使用舊版 MapExt mod 特殊尺寸模式而無法正確識別的情況。使用舊版存檔請務必確認 '地圖尺寸模式' 是否設定正確，否則可能損壞存檔！\n務必在使用該功能前備份您的存檔"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.EnableCrashRecorder)), "• 閃退記錄器" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.EnableCrashRecorder)),
                    "記錄遊戲正在做什麼，閃退後用來查找原因。適合遊戲突然關閉、又沒有任何錯誤訊息的情況。\n\n" +
                    "★ 預設關閉，切換後立即生效。保持開啟時，每次啟動都從頭開始記錄。\n" +
                    "★ 每次執行在 Logs 資料夾寫兩個檔案：MapExtCrashRecorder-時間.log 與 .bin，只留最近 10 次。回報閃退時，請傳送閃退那一次的兩個檔案。\n" +
                    "★ 如果閃退是因為往已經不存在、或還沒準備好的物件裡寫資料，記錄會指出是哪個系統；其他閃退只能看到遊戲最後在做什麼。\n" +
                    "★ 只讀取，不改動城市和存檔。平均每幀約 0.1 毫秒，偶爾幾毫秒，不用時請關閉。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.EnableVehicleRescue)), "• 啟用卡住車輛救援" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.EnableVehicleRescue)),
                    "啟用卡住車輛救援系統：偵測市民私家車因停車位不足導致遺失（m_Lane == Null）的情況，將其傳送到車主住宅附近重新停放。\n\n" +
                    "★ 同時會自動清理存檔中已存在的存量幽靈車輛：有住宅者救援，無家可歸的孤兒車安全刪除（對舊存檔特別有用）。\n" +
                    "★ 預設關閉。可先用下方「掃描幽靈車輛」按鈕確認存檔中的規模。\n" +
                    "★ 純記憶體追蹤，不會向實體或存檔寫入任何自訂元件。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.EnableRescueDebugLog)), "• 啟用卡住車輛救援除錯日誌" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.EnableRescueDebugLog)),
                    "開啟後，卡住車輛救援系統在每次執行救援、重試或清理放棄邏輯時會列印日誌。\n★ 建議在大城市或穩定執行後保持關閉以防止日誌檔案膨脹。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.GhostVehicleScanReport)), "幽靈車輛掃描報告" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.GhostVehicleScanReport)),
                    "顯示最近一次掃描的統計結果：幽靈車總數、可救援數、孤兒車數。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ScanGhostVehicles)), "掃描幽靈車輛" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ScanGhostVehicles)),
                    "掃描目前存檔中停放失敗的幽靈私家車並統計數量。純唯讀操作，不做任何修改；自動卡住車輛救援在 CS2 1.7.0f 暫已停用，待修復後恢復。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.HeightmapExportDirection)), "高度圖匯出方向" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.HeightmapExportDirection)),
                    "匯出 PNG 時套用的行序變換。遊戲內部高度圖的行序與 PNG 檔案格式的約定相反，故正確方向取決於你的用途。\n★ 不確定時選「All」一次輸出四份變體再比對。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.HeightmapExportRaw)), "同時匯出 16 位元 RAW（無檔頭）" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.HeightmapExportRaw)),
                    "額外輸出一份無檔頭的 16-bit RAW，供外部工具程式化處理。\n★ 地圖編輯器不接受 .raw 格式，只有 PNG 能匯入回遊戲。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.HeightmapExportReport)), "高度圖匯出結果" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.HeightmapExportReport)),
                    "顯示最近一次匯出的結果：檔案數量、解析度與目標資料夾。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ExportHeightmap)), "匯出高度圖" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ExportHeightmap)),
                    "將當前地形高度圖匯出為 16-bit PNG 至 Heightmaps 資料夾，可直接在地圖編輯器的「匯入高度圖」面板中選用。\n★ 僅匯出純地形，不含建築、道路與地塊壓平，重新匯入不會把這些痕跡固化進地形。\n★ 需先載入地圖或存檔。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.CellMapChecksumReport)), "CellMap 校驗和結果" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.CellMapChecksumReport)),
                    "顯示最近一次匯出的結果：計算了多少張 CellMap、處於哪個模擬幀。各圖的長度與雜湊寫入 MapExtPDX.log。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ExportCellMapChecksums)), "匯出 CellMap 校驗和" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ExportCellMapChecksums)),
                    "開發者工具：把全部 CellMap（原版與 MapExt）的長度與雜湊寫入 MapExtPDX.log，用於確認同一存檔在不同 Mod 版本下讀出的 CellMap 資料一致。\n★ 先開啟遊戲的「載入後暫停」選項，在模擬推進前匯出。\n★ 需先載入存檔。\n★ 同時另存到 ModsData/MapExt2/CellMapChecksum，下次啟動遊戲覆蓋日誌後仍可取用。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.CellMapStatsReport)), "CellMap 統計結果" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.CellMapStatsReport)),
                    "顯示最近一次匯出的結果：統計了多少張 CellMap、處於哪個模擬幀。逐圖層統計寫入 MapExtPDX.log。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ExportCellMapStats)), "匯出 CellMap 統計" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ExportCellMapStats)),
                    "開發者工具：把每張啟用中的 CellMap 各數值欄位的非零格數、非零面積、最小值、最大值與總和寫入 MapExtPDX.log，並附上實際生效的污染、幸福度與吸引力參數，用於比較原版尺寸與擴展模式下同樣佈局的城市。\n★ 先暫停遊戲再匯出，各圖層取自同一幀。\n★ 需先載入存檔。\n★ 同時另存到 ModsData/MapExt2/CellMapStats，下次啟動遊戲覆蓋日誌後仍可取用。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.RegistrationDumpReport)), "系統註冊表結果" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.RegistrationDumpReport)),
                    "顯示最近一次匯出的結果：寫出了多少行更新次序、啟用狀態和補丁。完整註冊表寫入 MapExtPDX.log。"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ExportRegistrationDump)), "匯出系統註冊表" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ExportRegistrationDump)),
                    "開發者工具：把 MapExt 系統在各更新階段中的次序、MapExt 系統與被停用原版系統的啟用狀態，以及 MapExt 掛上的全部 Harmony 補丁寫入 MapExtPDX.log，用於在相同設定下比對不同 Mod 版本的註冊行為。\n★ 進入城市後再匯出：原版系統在讀檔過程中才會被重新停用。\n★ 同時另存到 ModsData/MapExt2/RegistrationDump，下次啟動遊戲覆蓋日誌後仍可取用。"
                },
            };
            return entries;
        }

        public void Unload()
        {
        }
    }
}
