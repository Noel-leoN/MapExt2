// Copyright (c) 2024 Noel2(Noel-leoN)
// Licensed under the MIT License.
// See LICENSE in the project root for full license information.
// When using this part of the code, please clearly credit MapExt2 and the author.

// --- LOCALE ---

using Colossal;
using System.Collections.Generic;

namespace MapExtPDX
{
    public class LocaleEN : IDictionarySource
    {
        private readonly ModSettings m_Setting;

        public LocaleEN(ModSettings setting)
        {
            m_Setting = setting;
        }

        public IEnumerable<KeyValuePair<string, string>> ReadEntries(IList<IDictionaryEntryError> errors,
            Dictionary<string, int> indexCounts)
        {
            var entries = new Dictionary<string, string>
            {
                // ============================================================
                // Mod Title
                // ============================================================
                // 前导半角空格 (U+0020) 用于在游戏无 ICU 的 V8 localeCompare 下置顶（Cohtml nowrap 自动折叠不占宽）
                { m_Setting.GetSettingsLocaleID(), " 🅼 MapExt" },

                // ============================================================
                // Tab 1: MapSize
                // ============================================================
                { m_Setting.GetOptionTabLocaleID(ModSettings.kMapSizeModeTab), "MapSize" },

                // --- Group: Main MapSize Mode ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kMainModeGroup), "Main MapSize Mode" },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.PatchModeChoice)), "► Map Size Mode"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.PatchModeChoice)),
                    "⚠️ Changes require clicking the 'Apply Changes' button to take effect!\n\nMode List:\n - ModeA: 57km (4x4)  DEM:14m\n - ModeB: 28km (2x2)  DEM:7m\n - ModeC: 114km (8x8)  DEM:28m\n - ModeD: 43km (3x3)  DEM:10.5m (Experimental - Map size is not a power-of-two; some simulation systems may exhibit unexpected behavior)\n - Vanilla: 14km Vanilla(1x1) DEM:3.5m\n\nNotice:\n1. Extended map sizes suffer from lower DEM resolution, resulting in rougher graphics for mountains, ramps, and waterfronts. If you have high requirements for terrain smoothness, it is recommended to build a flatter map or use landscaping tools to mask areas.\n2. As map size increases, floating-point calculation deviation of the economic simulation data at the edges grows (causing false visuals). This is an unfixable engine limitation, especially noticeable in 114km mode. It is recommended to build active zones (Res/Com/Ind) in the center of the map.\n\n⚠️ [CRITICAL]: You MUST completely restart the game after clicking 'Apply Changes'. Until you restart, this session keeps running in the current mode, and saves made for the new mode cannot be loaded."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ModSettingCoreValue)),
                    "• Current Applied MapSize"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ModSettingCoreValue)),
                    "The currently selected and successfully applied map size. This size refers to the edge length of the map. Unit is in meters.\n⚠️ Warning: Although MapExt has loadgame validation to prevent loading wrong size game saves, Please BACKUP ALL of your GameSaves (Strongly recommend SKYVE) before Loading them with this mod!!! Otherwise, there is a risk that the save may be corrupted due to game crashes or other special reasons."
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ApplyPatchChanges)), "► Apply Changes" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ApplyPatchChanges)),
                    "Saves the selected map size mode. The new mode takes effect after a full restart of the game — MapExt applies the map size only once, at startup.\n\nUntil you restart, this session keeps running in the current mode, and saves made for the new mode cannot be loaded."
                },

                // --- Group: Terrain-Water Optimization (Beta) ---
                {
                    m_Setting.GetOptionGroupLocaleID(ModSettings.kTerrainWaterOptGroup),
                    "Terrain-Water Performance Optimization (Adjustable In-Game)"
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.TerrainBufferPrealloc)),
                    "Terrain Buffer Pre-allocation"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.TerrainBufferPrealloc)),
                    "Pre-allocates larger GPU StructuredBuffers on the first frame based on map scale multiplier, " +
                    "preventing runtime buffer reallocation stutter when many buildings/roads are visible.\n\n" +
                    "★ Recommended: ON for all large maps. No visual side effects.\n" +
                    "★ Tip: In-game changes apply the next time you load a save or start a new city."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.TerrainCascadeThrottle)),
                    "⚠ Update Distant Terrain Less Often (Experimental)"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.TerrainCascadeThrottle)),
                    "Reduces GPU load by updating distant terrain cascade layers every 4 frames instead of every frame.\n\n" +
                    "⚠ WARNING: May cause visible terrain offset/misalignment when moving the camera, " +
                    "because cascade viewport ranges update every frame but rendering is throttled.\n\n" +
                    "★ Recommended: OFF unless you experience severe GPU bottleneck on very large maps.\n" +
                    "★ Tip: Applies instantly, no restart required."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.TerrainDownsampleThrottle)),
                    "Downsample Backdrop Only When Needed"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.TerrainDownsampleThrottle)),
                    "Skips the per-frame backdrop heightmap downsample dispatch when the terrain cascade has not been redrawn.\n\n" +
                    "The game runs this compute dispatch every frame unconditionally, but its output can only change when the cascade " +
                    "is actually re-rendered. With a still camera and no terrain edits the result is identical every frame.\n\n" +
                    "Only affects saves that have a background world map. If you disabled the world backdrop, this does nothing.\n\n" +
                    "★ Recommended: ON if your save has a world backdrop. Small but consistent GPU saving.\n" +
                    "★ Tip: Applies instantly, no restart required."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.WaterSimQuality)),
                    "► Water Simulation Quality"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.WaterSimQuality)),
                    "Controls the CPU/GPU update frequency of the water system to improve frame rates on large maps.\n\n" +
                    " - Vanilla (Every Frame): Simulates every frame, highest quality but maximum performance cost.\n" +
                    " - Reduced (No Backdrop): Simulates every frame, but disables flow calculation in the distant backdrop.\n" +
                    " - Minimal (Every 4 Frames): Simulates once every 4 frames (skipping 3 frames), disables backdrop water simulation and flow blur. Massively reduces GPU requests, with only slightly noticeable water stuttering.\n" +
                    " - Paused (No Flow): Completely freezes water flow calculations (water will remain static).\n\n" +
                    "★ Tip: Applies instantly, no restart required."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.WaterAsyncCompute)),
                    "Water Async Compute (Suspended)"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.WaterAsyncCompute)),
                    "SUSPENDED and hidden. This option would have run the water simulation on a dedicated GPU compute queue, " +
                    "in parallel with the graphics pipeline.\n\n" +
                    "It was removed because of two defects that are NOT driver-dependent:\n" +
                    " - The water simulation's texture-clear step uses graphics commands, which an async compute queue rejects. " +
                    "The clear then silently does not happen, so the sea propagation texture keeps stale data — " +
                    "this corrupts water levels and shoreline boundaries when using the terrain brush or changing sea level.\n" +
                    " - The water texture is consumed the same frame by the water renderer, the snow simulation and the terrain system " +
                    "on the graphics queue, with no synchronization primitive anywhere in the base game.\n\n" +
                    "The setting key is kept only so existing configuration files stay readable; it is always OFF."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.WaterPauseFreeze)),
                    "Freeze Water Simulation While Paused"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.WaterPauseFreeze)),
                    "While the game is paused, the base game still dispatches the full water simulation GPU pipeline every rendered frame " +
                    "(with a zero timestep — no physics progress, pure waste).\n\n" +
                    "When enabled, the water simulation is frozen while paused and resumes automatically on unpause. " +
                    "Terrain changes (e.g. placing buildings) temporarily lift the freeze so the water surface can adapt first.\n\n" +
                    "★ Recommended: ON. Near-zero risk — water surface animation is driven by shader time and is not affected.\n" +
                    "★ Tip: Applies instantly, no restart required."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.SnowSimFreeze)),
                    "Freeze Snow Simulation"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.SnowSimFreeze)),
                    "The snow-depth simulation dispatches a full-map GPU pass every 4 simulation frames with no temperature gate — " +
                    "it keeps running even in summer with zero snow on the ground.\n\n" +
                    " - Off: vanilla behaviour, always simulating.\n" +
                    " - Auto: freezes only while the weather is clearly snow-free (well above freezing and no precipitation), " +
                    "and thaws automatically as soon as it gets cold or precipitation starts. No visible side effects.\n" +
                    " - Always: maximum saving, but snowfall never accumulates and existing snow never melts.\n\n" +
                    "★ Recommended: Auto — it reclaims the wasted summer dispatches without changing how snow behaves.\n" +
                    "★ Tip: Applies instantly, no restart required. The Dev Debug snow sim speed slider stays respected: " +
                    "any value you set there is restored on thaw."
                },

                // (hidden items - kept for serialization)
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.TerrainResolution)), "Terrain Resolution" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.TerrainResolution)),
                    "Terrain heightmap resolution for new maps. 8192 provides sharper terrain editing and rendering (especially noticeable with terrain brushes). " +
                    "Existing saves will keep their original resolution.\n" +
                    "⚠️ Restart required after change."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.WaterResolution)), "Water Simulation Resolution"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.WaterResolution)),
                    "Water simulation texture size. Lower values greatly reduce GPU/VRAM usage with minimal visual impact. " +
                    "512 or 256 recommended for large maps.\n" +
                    "⚠️ Changing this will reset water surfaces when loading old saves (rivers/lakes refill from sources).\n" +
                    "⚠️ Restart required after change."
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.VRAMEstimate)), "Estimated Terrain/Water VRAM" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.VRAMEstimate)),
                    "Approximate GPU memory usage for terrain cascade and water simulation textures at the selected resolutions."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.WaterTextureFormat)),
                    "Water Texture Precision (VRAM Opt)"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.WaterTextureFormat)),
                    "Forces the 32-bit float simulation textures to 16-bit, saving up to 43% of VRAM and theoretically halving the bandwidth overhead.\n\n" +
                    " - High (32-bit HDR): Lossless precision, consumes ~180MB VRAM.\n" +
                    " - Low (16-bit): Lossy precision, consumes ~105MB VRAM. Minor rippling artifacts might appear when depth exceeds 100 meters due to floating point truncation.\n\n" +
                    "⚠️ Restart Required."
                },

                // --- Group: Economy Overhaul ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kEcoGroup), "Economy Overhaul" },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.isEnableEconomyFix)),
                    "• Economy Logic and Perf. Optimization (Beta Master Switch)"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.isEnableEconomyFix)),
                    "(This patch is currently in the testing phase (Beta))\nFixes and optimizes the following systems to adapt to cities with populations in the millions:\n - Residential/Commercial/Industrial demand systems\n - Household home-search system\n - Household behavior system (consumer behavior adjustment)\n - Citizen job-search system\n - Rent calculation system\n - Resource procurement and service coverage pathfinding systems\n - Resident AI pathfinding optimization patch\n\n⚠️ [CRITICAL]: Changing this option requires a GAME RESTART to take effect safely. Otherwise, severe logical bugs will occur!"
                },

                // --- Group: Caution ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kNoteGroup), "Caution!" },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ModeChangeWarningMessage)),
                    "⚠️ Please completely RESTART THE GAME after applying ANY of the above settings!"
                },

                // ============================================================
                // Tab 2: EconomyEX
                // ============================================================
                { m_Setting.GetOptionTabLocaleID(ModSettings.kMiscTab), "EconomyEX" },

                // --- Group: Economy System Toggles ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kEcoSystemEnableGroup), "Economy System Toggles (Applies After Restart)" },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.EnableDemandEcoSystem)),
                    "├─ RCI Demand Systems"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.EnableDemandEcoSystem)),
                    "Optimizes Residential, Commercial, and Industrial demand calculation models for a smoother experience.\n\n⚠️ Restart Required."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.EnableJobSearchEcoSystem)),
                    "├─ Job Search Systems"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.EnableJobSearchEcoSystem)),
                    "Optimizes citizen job-search behavior and matching algorithms to improve efficiency.\n\nOverlaps with other mods that replace the same job-search system.\n⚠️ Restart Required."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.EnableHouseholdPropertyEcoSystem)),
                    "├─ Household, Property and Rent Systems"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.EnableHouseholdPropertyEcoSystem)),
                    "Optimizes household home-searching pathfinding; includes a realistic Land Value rework to make location values more reasonable; and heavily refactors the expensive rent adjustment mechanism.\n\n⚠️ Restart Required."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.EnableResourceBuyerEcoSystem)),
                    "├─ Consumer and Service Pathing Systems"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.EnableResourceBuyerEcoSystem)),
                    "Optimizes resource matching for citizen shopping and company restocking, greatly reducing performance overhead from extreme-distance pathfinding.\n\nIf a known conflicting mod that replaces the same system is detected, this group is turned off for this session.\n⚠️ Restart Required."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.EnableResidentAIEcoSystem)),
                    "└─ Resident AI Pathing"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.EnableResidentAIEcoSystem)),
                    "Spreads citizen pathfinding requests over several frames instead of handling them all in one, which can cause stutter in large cities. Commuting follows 'Max Find Job Pathfind Cost'; going home, going to school and moving away follow 'Max Find Home Pathfind Cost', so long trips on extended maps are no longer held to the vanilla limit.\n\nIf a known conflicting mod that replaces the same system is detected, this group is turned off for this session.\n⚠️ Restart Required."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.EnableDownstreamAIEcoSystem)),
                    "└─ Vehicle AI and Pathfind Systems"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.EnableDownstreamAIEcoSystem)),
                    "Replaces PersonalCarAI, TaxiAI, and FindSchoolSystem with modded versions that use configurable MaxCost limits per travel purpose (LeisureSystem temporarily falls back to vanilla in CS2 1.7.0f). Prevents vehicles from disappearing mid-route on extended maps due to pathfinding cost exceeding the hardcoded 17000 cap.\n\nIf a known conflicting mod that replaces the same system is detected, this group is turned off for this session.\n⚠️ Restart Required."
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ResetEcoSystemToggles)), "Reset" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ResetEcoSystemToggles)),
                    "Reset all economy system toggles to their default values."
                },
                {
                    m_Setting.GetOptionWarningLocaleID(nameof(ModSettings.ResetEcoSystemToggles)),
                    "Are you sure you want to reset all economy system toggles to defaults?"
                },
                // --- 首页顶部：推荐配套工具（不显示组名，使用 ValueField 居中并支持悬停说明）---
                // 注：说明中的“64”与 MapExTools StartupKeys 的受管键数一致，增删设置时需同步更新
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.CompanionToolTip)),
                    "★ MapExTools: more settings, full conflict checks (see mod page)"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.CompanionToolTip)),
                    "Optional free, open-source Windows companion app for MapExt.\n\n" +
                    "★ Edit all 64 MapExt settings offline before starting the game.\n" +
                    "★ Switch map size modes and playsets, toggle mods offline, and launch without the Paradox Launcher.\n" +
                    "★ Run full bytecode conflict pre-checks and experimental mod anomaly checks, inspect logs and heightmaps, rename .cok saves, and edit local map titles/descriptions.\n" +
                    "★ Not bundled here — download from GitHub Releases (see the GitHub link on the MapExt mod page)."
                },

                // --- 首页末尾：兼容性与运行状态 ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kStatusGroup), "Compatibility and Runtime Status" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.DetectedConflictMods)), "Detected Conflict Mods" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.DetectedConflictMods)),
                    "Lists known third-party mods detected at startup that may conflict with MapExt economy systems. Detected at launch, zero runtime cost."
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ConflictWarning)), "Conflict Warning" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ConflictWarning)),
                    "Detected conflicts with other mods that modify the same vanilla systems."
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.SystemStatusReport)), "System Status" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.SystemStatusReport)),
                    "Runtime status of this session: shows DEGRADED if a critical patch failed to apply, and \"Restart pending\" if the map size mode or economy groups were changed and need a restart; then the economy system replacement checks."
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.RefreshStatus)), "Refresh Status" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.RefreshStatus)),
                    "Click to manually refresh conflict detection and system status display."
                },

                // --- Group: Pathfinding Cost Limits ---
                {
                    m_Setting.GetOptionGroupLocaleID(ModSettings.kPathfindingGroup),
                    "Pathfinding Cost Limits (Adjustable In-Game)"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ShoppingMaxCost)), "Max Shopping Pathfind Cost" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ShoppingMaxCost)),
                    "Controls the maximum travel cost citizens are willing to endure for shopping (groceries, dining). A lower value makes citizens give up faster when shops are far, significantly reducing CPU load on large maps.\n" +
                    "★ Recommended values:\n" +
                    " - 14km / 28km: 8000\n" +
                    " - 57km / 114km: 8000 ~ 12000"
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.CompanyShoppingMaxCost)),
                    "Company Max Delivery Pathfind Cost"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.CompanyShoppingMaxCost)),
                    "Controls the maximum search distance when companies (factories/stores) attempt to restock materials via cargo delivery. A higher value (up to 200k) allows companies to search across the entire map, preventing extreme material shortages on large maps.\n" +
                    "★ Recommended values:\n" +
                    " - All Map Sizes: 200000"
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.LeisureMaxCost)),
                    "Max Leisure/Sightseeing Pathfind Cost"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.LeisureMaxCost)),
                    "Controls the maximum travel cost for the leisure trip leg when heading to a chosen destination (TripNeeded, PersonalCarAI, and TaxiAI; park overlay district targets relax to at least Find Home Max Cost). Since CS2 1.7.0f, leisure venue selection is handled by vanilla LeisureSystem with its dynamic TripPriority limit (default ~4250–12750), so this option only caps the trip leg after a destination is chosen.\n" +
                    "★ Recommended values:\n" +
                    " - 14km / 28km: 8000 ~ 12000\n" +
                    " - 57km / 114km: 12000 ~ 20000"
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.EmergencyMaxCost)),
                    "Max Hospital/Crime Pathfind Cost"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.EmergencyMaxCost)),
                    "Controls the maximum pathfind cost for citizens seeking hospitals (when sick/injured) or committing crimes, and for personal cars/taxis heading to emergency shelters (1000 ~ 200000).\n" +
                    "★ Tip: 17000 matches the vanilla baseline. Raise it on extended maps if hospitals or shelters are far from residential districts; lower it to encourage local coverage.\n" +
                    "★ Recommended values:\n" +
                    " - Default: 17000 (Max: 200000)"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.FindJobMaxCost)), "Max Find Job Pathfind Cost" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.FindJobMaxCost)),
                    "Controls how far citizens can search across the map for a job; with the related pathing groups enabled (Consumer and Service, Resident AI, Vehicle AI), it also applies to commuting to work. A higher value helps isolated towns on extended maps find workers.\n" +
                    "★ Recommended:\n" +
                    " - All Map Sizes: 200000 (Default)"
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.FindHomeMaxCost)), "Max Find Home Pathfind Cost"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.FindHomeMaxCost)),
                    "Controls the maximum search distance when citizens look for a new home. With the related pathing groups enabled (Consumer and Service, Resident AI, Vehicle AI), it also applies to essential trips (going home, going to school), moving away, and park overlay district leisure trips. Increasing this allows citizens to relocate across the entire extended map, preventing remote towns from being empty. Recommended to max it out.\n" +
                    "★ Recommended:\n" +
                    " - All Map Sizes: 200000"
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.FindSchoolElementaryMaxCost)),
                    "Max Elementary School Pathfind Cost"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.FindSchoolElementaryMaxCost)),
                    "Controls the maximum search range when Elementary students look for a school. Lowering this value forces them to enroll in nearby local schools only.\n" +
                    "★ Recommended:\n" +
                    " - All Map Sizes: 10000"
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.FindSchoolHighSchoolMaxCost)),
                    "Max High School Pathfind Cost"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.FindSchoolHighSchoolMaxCost)),
                    "Controls the maximum search range when High School students look for a school.\n" +
                    "★ Recommended:\n" +
                    " - All Map Sizes: 17000"
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.FindSchoolCollegeMaxCost)),
                    "Max College Pathfind Cost"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.FindSchoolCollegeMaxCost)),
                    "Controls the maximum search distance when connecting to a College.\n" +
                    "★ Recommended:\n" +
                    " - All Map Sizes: 50000"
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.FindSchoolUniversityMaxCost)),
                    "Max University Pathfind Cost"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.FindSchoolUniversityMaxCost)),
                    "Controls the maximum search range for Universities. If there is only one University center on a massive map, it is recommended to max this out to cover everyone.\n" +
                    "★ Recommended:\n" +
                    " - All Map Sizes: 100000 ~ 200000"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ResetPathfinding)), "Reset" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ResetPathfinding)),
                    "Reset all pathfinding cost limits to their default values."
                },
                {
                    m_Setting.GetOptionWarningLocaleID(nameof(ModSettings.ResetPathfinding)),
                    "Are you sure you want to reset all pathfinding parameters to defaults?"
                },

                // --- Group: Economy Behavior and Throughput ---
                {
                    m_Setting.GetOptionGroupLocaleID(ModSettings.kEcoBehaviorGroup),
                    "Economy Behavior and Throughput (Adjustable In-Game)"
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.JobSeekerCap)), "Job Search: Seeker Throughput"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.JobSeekerCap)),
                    "Maximum job seeker entities created per system update. Increase for larger populations.\n" +
                    "Higher values speed up employment matching but increase CPU load. Can be adjusted in-game.\n" +
                    "★ Recommended:\n" +
                    " - Under 500k pop: 200 ~ 500\n" +
                    " - 2M pop: 500 ~ 1000\n" +
                    " - Over 5M pop: 1000 ~ 3000"
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.PathfindRequestCap)),
                    "Job Search: Pathfind Throughput"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.PathfindRequestCap)),
                    "Maximum pathfinding requests processed per update. Typically 2~4x the Seeker Throughput.\n" +
                    "Higher values speed up job matching but increase pathfinding CPU load. Can be adjusted in-game.\n" +
                    "★ Recommended:\n" +
                    " - Under 500k pop: 1000 ~ 2000\n" +
                    " - 2M pop: 2000 ~ 4000\n" +
                    " - Over 5M pop: 4000 ~ 8000"
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ShoppingTrafficReduction)),
                    "Shopping Frequency Population Damping (×0.0001)"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ShoppingTrafficReduction)),
                    "[Hidden / Inactive in CS2 1.7.0f — household shopping aligns with vanilla 1.7.0f; retained for .coc compatibility, pending future evaluation]\n\n" +
                    "Controls how much city population suppresses per-household shopping probability. " +
                    "Formula: shopChance = 200 / sqrt(factor × population).\n" +
                    "Higher values mean faster probability decay as population grows, reducing commercial trade volume.\n\n" +
                    "★ Effect at different population scales (at default 0.0004):\n" +
                    " - 10k pop: shopChance ≈ 100% → almost every household shops\n" +
                    " - 100k pop: shopChance ≈ 32% → one-third of households shop\n" +
                    " - 1M pop: shopChance ≈ 10% → one-tenth of households shop\n" +
                    " - 5M pop: shopChance ≈ 4% → very few households shop\n\n" +
                    "★ Recommended by population scale:\n" +
                    " - Under 100k (small city): 0.0004 (default, same as vanilla)\n" +
                    " - 100k~500k (medium): 0.0003 ~ 0.0004\n" +
                    " - 500k~2M (large): 0.0002 ~ 0.0003\n" +
                    " - Over 2M (mega city): 0.0001 ~ 0.0002\n\n" +
                    "Can be adjusted in-game. Lower values encourage consumption and boost commercial revenue."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.HouseholdResourceDemandMultiplier)),
                    "Household Purchase Amount Multiplier"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.HouseholdResourceDemandMultiplier)),
                    "Multiplier for resource purchase amount per household shopping trip (CS2 1.7.0f mechanics).\n\n" +
                    "★ How it works:\n" +
                    " - Resource consumption is already compensated for the mod's update interval; 1.0 equals the vanilla single-trip purchase amount.\n" +
                    " - Raising this makes some households buy more per trip and shop less frequently, reducing shopping trips.\n" +
                    " - However, the minimum shop stock threshold required to fulfill an order (half of the household's demand) increases proportionally. Setting it too high can cause households to fail to find shops with enough stock.\n\n" +
                    "★ Indicators: If households often fail to buy goods despite stocked shops, lower this value toward 1.0.\n" +
                    "Takes effect in real time when adjusted in-game."
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.HomeSeekerCap)), "Home Search: Move Throughput" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.HomeSeekerCap)),
                    "Maximum households with existing homes processed per frame for relocation evaluation. " +
                    "Controls how fast the system processes move requests (updated every 16 frames).\n" +
                    "Higher values speed up relocation matching but increase single-frame CPU cost (FindPropertyJob is single-threaded).\n\n" +
                    "★ Recommended:\n" +
                    " - Under 500k pop: 64 ~ 128 (default)\n" +
                    " - 2M pop: 128 ~ 256\n" +
                    " - Over 5M pop: 256 ~ 512\n\n" +
                    "★ Indicators: If many households refuse to relocate despite better housing available, increase this value. " +
                    "If the game stutters, decrease it. Can be adjusted in-game."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.HomelessSeekerCap)),
                    "Home Search: Homeless Throughput"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.HomelessSeekerCap)),
                    "Maximum homeless households processed per frame for housing placement. " +
                    "Homeless families are prioritized over relocation requests.\n\n" +
                    "★ Recommended:\n" +
                    " - Under 500k pop: 640 ~ 1280 (default)\n" +
                    " - 2M pop: 1280 ~ 2560\n" +
                    " - Over 5M pop: 2560 ~ 5120\n\n" +
                    "★ Indicators: If large numbers of homeless remain despite vacant housing, increase this value. " +
                    "If mass homeless influx causes frame drops, decrease it. Can be adjusted in-game."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ResourceSellerCandidateCap)),
                    "Business Purchasing: Supplier Candidate Cap"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ResourceSellerCandidateCap)),
                    "Maximum number of qualified supplier candidates a business purchasing pathfind request collects from each entity chunk. " +
                    "Once the cap is reached, that chunk's scan exits early (Early Exit): instead of scoring every business in the chunk, it stops at this many. " +
                    "Because the scan runs in parallel across chunks, the total candidates handed to the A* engine is roughly this cap times the number of chunks — still far fewer than a full citywide scan.\n" +
                    "Lower values improve performance but may miss better-priced sources; higher values approach vanilla global-optimal sourcing at greater cost.\n\n" +
                    "★ Scarcity is safe: when qualified candidates are rare, the cap is never filled, so the full city is scanned anyway and no supplier is missed.\n\n" +
                    "★ Recommended:\n" +
                    " - Under 500k pop: 8 (default)\n" +
                    " - Over 2M pop: 5 ~ 8\n\n" +
                    "★ Indicators: If shops or factories struggle to restock despite available supply, increase this value. " +
                    "If large cities stutter during trade pathfinding, decrease it. Can be adjusted in-game."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.LeisureCandidateCap)),
                    "Leisure Search: Venue Candidate Cap"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.LeisureCandidateCap)),
                    "[Hidden / Inactive in CS2 1.7.0f — leisure pathfinding temporarily falls back to vanilla; retained for .coc compatibility, pending future evaluation]\n\n" +
                    "Maximum number of qualified leisure venue candidates a leisure pathfind request collects from each entity chunk. " +
                    "Once the cap is reached, that chunk's scan exits early (Early Exit) instead of scoring every venue in it. " +
                    "Because the scan runs in parallel across chunks, the total candidates handed to the A* engine is roughly this cap times the number of chunks.\n" +
                    "Most candidates have cost 0, so the A* engine ranks them by actual path distance; early exit causes almost no quality loss.\n\n" +
                    "★ Scarcity is safe: when qualified venues are rare, the cap is never filled, so the full city is scanned anyway and no venue is missed.\n\n" +
                    "★ Recommended:\n" +
                    " - Most cities: 6 (default)\n" +
                    " - Sparse/rural leisure layouts: 8 ~ 10\n\n" +
                    "★ Indicators: If citizens frequently fail to reach leisure venues in sparse areas, increase this value. " +
                    "If large cities stutter during leisure pathfinding, decrease it. Can be adjusted in-game."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.FindHomeCandidateCap)),
                    "Home Search: Property Candidate Cap"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.FindHomeCandidateCap)),
                    "Maximum number of qualified housing candidates a household collects from each entity chunk before that chunk's scan exits early (Early Exit). " +
                    "Because the scan runs in parallel across chunks, the total candidates handed to the A* engine is roughly this cap times the number of chunks. This mod's previous hardcoded value was 5.\n\n" +
                    "★ Performance vs. logic trade-off (important — differs from the Shopping/Leisure caps):\n" +
                    "Unlike leisure (where most candidates have cost 0), each housing candidate carries a real quality score (GetPropertyScore: rent affordability, pollution, services, crime, etc.). " +
                    "The cap decides how many scored candidates are handed to the A* engine. A LOWER cap exits sooner and costs less CPU, but the household picks from fewer options, so it may settle into a lower-scored (yet still affordable) home and is more likely to relocate again later. " +
                    "A HIGHER cap yields housing closer to the citywide optimum at greater per-request CPU cost.\n\n" +
                    "★ Note on map size: extended maps have MORE candidate housing, so a small cap there means choosing from a tiny fraction of the city. If anything, prefer keeping or slightly raising the cap on extended maps rather than lowering it.\n\n" +
                    "★ Scarcity is safe: when qualified housing is rare, the cap is never filled, so the full city is scanned anyway and no property is missed.\n\n" +
                    "★ Recommended: 5 (default, previous hardcoded default). Raise toward 8 ~ 10 for better housing-quality matching, lower toward 3 for maximum performance on weak hardware.\n\n" +
                    "★ Note: this is a per-request candidate cap, NOT the per-frame household throughput (see Home Search: Move / Homeless Throughput). Can be adjusted in-game."
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ResetEcoBehavior)), "Reset" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ResetEcoBehavior)),
                    "Reset all economy behavior and throughput parameters to their default values."
                },
                {
                    m_Setting.GetOptionWarningLocaleID(nameof(ModSettings.ResetEcoBehavior)),
                    "Are you sure you want to reset all economy behavior parameters to defaults?"
                },

                // ============================================================
                // Tab 3: Rent Control
                // ============================================================
                { m_Setting.GetOptionTabLocaleID(ModSettings.kRentControlTab), "Rent Control" },

                // --- Group: Land Value Factor ---
                {
                    m_Setting.GetOptionGroupLocaleID(ModSettings.kLandValueFactorGroup),
                    "Land Value Factors (Adjustable In-Game)"
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.LandValueEnvironmentEffect)),
                    "Environment Effect on Land Value"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.LandValueEnvironmentEffect)),
                    "Controls how much environmental factors (terrain attractiveness, telecom coverage, pollution penalties) affect road Edge land values and background grid land values.\n\n" +
                    "This land value system is active in all map size modes (including 14km vanilla size). Since CS2 1.7.0f, grid land values also factor into park overlay district upkeep in addition to building rents.\n\n" +
                    "★ Value Guide:\n" +
                    " - 0%: Removes environmental contribution, while still keeping the mod's baseline and service bonus cap (does NOT revert to the vanilla formula)\n" +
                    " - 40%: Balanced — keeps location differences while limiting excessive rent and park upkeep (DEFAULT)\n" +
                    " - 70%: High realism — noticeable land value and rent increase in prime locations\n" +
                    " - 100%: Full environmental contribution — may cause widespread high-rent warnings and higher park overlay upkeep\n\n" +
                    "Can be adjusted in-game. Changes take effect gradually as land values smooth over time."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ServiceBonusCapMultiplier)),
                    "Service Bonus Cap Multiplier"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ServiceBonusCapMultiplier)),
                    "Scales the upper limit of service coverage bonuses (healthcare, police, education, transit) to Edge land values.\n\n" +
                    "★ Value Guide:\n" +
                    " - 100%: Default mod cap\n" +
                    " - 50%: Halves the cap — reduces land value premium in service-dense areas\n" +
                    " - 200%: Doubles the cap — amplifies service location advantage\n\n" +
                    "Can be adjusted in-game."
                },

                // --- Group: Rent Formula ---
                {
                    m_Setting.GetOptionGroupLocaleID(ModSettings.kRentFormulaGroup),
                    "Rent Formula Tuning (Adjustable In-Game)"
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.RentMultiplierResidential)),
                    "Residential Rent Multiplier"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.RentMultiplierResidential)),
                    "Overall multiplier applied to all residential rent. 100% = vanilla equivalent. Lower values reduce rent across all residential buildings.\n\nCan be adjusted in-game."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.RentMultiplierCommercial)),
                    "Commercial Rent Multiplier"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.RentMultiplierCommercial)),
                    "Overall multiplier applied to all commercial rent. 100% = vanilla equivalent. Lower values help commercial businesses survive in high-land-value areas.\n\nCan be adjusted in-game."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.RentMultiplierIndustrial)),
                    "Industrial Rent Multiplier"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.RentMultiplierIndustrial)),
                    "Overall multiplier applied to all industrial rent. 100% = vanilla equivalent.\n\nCan be adjusted in-game."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.LandValueFactorResidential)),
                    "Residential: Land Value Contribution"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.LandValueFactorResidential)),
                    "Controls how strongly Edge land value affects residential rent. 0% = rent ignores land value entirely, 100% = vanilla formula weight.\n\nCan be adjusted in-game."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.LandValueFactorCommercial)),
                    "Commercial: Land Value Contribution"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.LandValueFactorCommercial)),
                    "Controls how strongly Edge land value affects commercial rent. Reducing this helps shops survive in premium locations.\n\nCan be adjusted in-game."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.LandValueFactorIndustrial)),
                    "Industrial: Land Value Contribution"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.LandValueFactorIndustrial)),
                    "Controls how strongly Edge land value affects industrial rent.\n\nCan be adjusted in-game."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.LevelFactorResidential)),
                    "Residential: Building Level Contribution"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.LevelFactorResidential)),
                    "Controls how much building level (upgrade tier) contributes to residential rent. Higher levels normally mean higher rent.\n\nCan be adjusted in-game."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.LevelFactorCommercial)),
                    "Commercial: Building Level Contribution"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.LevelFactorCommercial)),
                    "Controls how much building level contributes to commercial rent.\n\nCan be adjusted in-game."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.LevelFactorIndustrial)),
                    "Industrial: Building Level Contribution"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.LevelFactorIndustrial)),
                    "Controls how much building level contributes to industrial rent.\n\nCan be adjusted in-game."
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ResetRentControl)), "Reset" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ResetRentControl)),
                    "Reset all Rent Control parameters to their default values."
                },
                {
                    m_Setting.GetOptionWarningLocaleID(nameof(ModSettings.ResetRentControl)),
                    "Are you sure you want to reset all Rent Control parameters to defaults?"
                },

                // ============================================================
                // Tab 4: Perf. Tools
                // ============================================================
                { m_Setting.GetOptionTabLocaleID(ModSettings.kPerformanceToolTab), "Perf. Tools" },


                // --- Group: Save Conversion ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kSaveConvertGroup), "Save Conversion (Experimental)" },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.EnableVanillaConversion)),
                    "⚠ Map Extension Conversion (Experimental)"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.EnableVanillaConversion)),
                    "⚠ EXPERIMENTAL. When enabled, three kinds of sources can be extended to the current MapExt mode, each after a confirmation dialog:\n" +
                    " - Vanilla 14 km saves (including saves made by MapExt at 14 km) → 28 km or 57 km\n" +
                    " - New cities started on vanilla 14 km maps → 28 km or 57 km\n" +
                    " - MapExt 28 km saves → 57 km (57 km mode only)\n\n" +
                    "★ What happens during conversion:\n" +
                    " - Terrain heightmap synthesized: the original city stays in the center of the new map; the background terrain fills the rest, or flat land if there is none\n" +
                    " - Natural resources and ground water kept in the center; 28 km saves also keep ground and air pollution and soil water\n" +
                    " - Outside connections always stay at the old border; new ones can be added at the new edges with developer mode or a mod\n" +
                    " - Saves: all vehicles and residents cleared, all 529 map tiles unlocked; new cities: only the central 9 tiles are unlocked\n" +
                    " - The original save is never modified; the result is saved as a new save (SaveName_MapExtMode)\n\n" +
                    "★ Known Issues:\n" +
                    " - Water simulation may need manual adjustment via MapExt in-game panel\n" +
                    " - Simulation instability may occur in expanded areas\n\n" +
                    "★ Use at your own risk. Mutually exclusive with 'Disable World Backdrop Map' " +
                    "— enabling one greys out the other.\n" +
                    "⚠ Restart the game after conversion completes before playing the new save."
                },

                // --- Group: Terrain Performance ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kTerrainPerfGroup), "Terrain Performance" },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.DisableWorldBackdrop)),
                    "⚠ Disable World Backdrop Map"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.DisableWorldBackdrop)),
                    "Prevents the background world heightmap (Backdrop) from loading when opening an existing save.\n\n" +
                    "★ Performance Benefits:\n" +
                    " - Saves ~0.5-2ms GPU time per frame (DownSampleHeightMap compute dispatch eliminated)\n" +
                    " - Reduces ~37MB VRAM (downscaled textures and extra cascade slice not created)\n" +
                    " - Eliminates CPU main-thread stall waiting for GPU readback\n" +
                    " - Removes 1 cascade rendering layer (cascade[0] skipped)\n\n" +
                    "★ Side Effect: Terrain beyond the playable area becomes flat.\n\n" +
                    "⚠ [IMPORTANT]: If you SAVE with this enabled, world backdrop data will be PERMANENTLY LOST!\n" +
                    "★ Mutually exclusive with 'Map Extension Conversion' — enabling one greys out the other.\n" +
                    "★ Tip: Only affects saves with a world backdrop map. No restart needed — just reload the save."
                },

                // --- Group: NoDogs ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kNoDogsGroup), "NoDogs Control" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.NoDogsOnStreet)), "NoDogs: Disable OnStreet" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.NoDogsOnStreet)),
                    "Prevents pets from appearing on streets (disables spawning, rendering and pathfinding). Logical pet entities still exist in memory."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.NoDogsGeneration)),
                    "NoDogs: Prevent New Generation"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.NoDogsGeneration)),
                    "Blocks new household pet generation by zeroing spawn probability. Existing pets remain, but no new ones will be created for newly moved-in households."
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.NoDogsPurge)), "⚠ NoDogs: Purge All Existing" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.NoDogsPurge)),
                    "⚠ WARNING: Removes ALL existing pet entities from the save for maximum performance gain. After purging, existing households will NOT re-acquire pets. Only newly moved-in households will bring dogs (if generation is not blocked)."
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ApplyNoDogs)), "► Apply NoDogs Settings" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ApplyNoDogs)),
                    "Click to apply the above NoDogs checkbox selections. Changes will NOT take effect until this button is pressed."
                },
                {
                    m_Setting.GetOptionWarningLocaleID(nameof(ModSettings.ApplyNoDogs)),
                    "Apply NoDogs settings now? If 'Purge All Existing' is checked, all pets will be permanently removed from your save!"
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.DislayPetCount)), "Logical Pets Count" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.DislayPetCount)),
                    "Count of logical pet entities currently existing on the map."
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.RefreshPetCount)), "Refresh Pet Count" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.RefreshPetCount)),
                    "Click to recalculate the count of active pet entities. This is just for statistics and does not affect the game state."
                },

                // --- Group: No Through-Traffic ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kNoTrafficGroup), "Traffic Control" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.NoThroughTraffic)), "No Through-Traffic" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.NoThroughTraffic)),
                    "Disable Through-Traffic to reduce pathfinding calculation and traffic congestion. It'll take effect after the game has been running for a while."
                },

                // --- Group: Editor Tool ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kEditorToolGroup), "Editor Tool" },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.TerrainBrushRoadBlock)),
                    "Terrain Brush Road Block (Test)"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.TerrainBrushRoadBlock)),
                    "When enabled, terrain tools (raise/lower/level/slope/smooth) will not affect terrain on the other side of roads. " +
                    "Roads act as natural barriers for terrain editing, useful for shaping riverbanks along roads.\n\n" +
                    "★ Tip: Changes take effect immediately, no restart required."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.TerrainBrushRoadMargin)),
                    "Road Block Margin (m)"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.TerrainBrushRoadMargin)),
                    "Extra protection width on each side of the road edge. Higher values create a wider buffer zone around roads. " +
                    "Changes take effect immediately on the next brush stroke.\n\n" +
                    "★ Recommended: 1.0 ~ 4.0m for most roads."
                },

                // ============================================================
                // Tab 5: UI
                // ============================================================
                { m_Setting.GetOptionTabLocaleID(ModSettings.kUITab), "UI" },

                // --- Group: In-Game UI ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kInGameUIGroup), "In-Game UI Appearance" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.UIMenuPanelWidth)), "Menu Panel Width" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.UIMenuPanelWidth)),
                    "Controls the width of the left menu panel (in rem). Can also be adjusted by dragging the panel edge in-game. Default: 200. Range: 160~320."
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.UIDetailPanelWidth)), "Detail Panel Width" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.UIDetailPanelWidth)),
                    "Controls the width of the right detail panel (in rem). Can also be adjusted by dragging the panel edge in-game. Default: 220. Range: 200~450."
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.UIPanelHeight)), "Menu Panel Height" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.UIPanelHeight)),
                    "Controls the height of the left panel (in rem). Can also be adjusted by dragging the bottom edge in-game. Default: 1000. Range: 300~1000."
                },

                // --- Group: Dashboard Default Open Sections ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kDashboardSectionsGroup), "Dashboard Default Open Sections" },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.DashboardDefaultCityStats)),
                    "City Stats"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.DashboardDefaultCityStats)),
                    "When checked, the 'City Stats' section will be expanded by default when opening the dashboard."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.DashboardDefaultResidential)),
                    "Residential Market"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.DashboardDefaultResidential)),
                    "When checked, the 'Residential Market' section will be expanded by default."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.DashboardDefaultCommercial)),
                    "Commercial Market"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.DashboardDefaultCommercial)),
                    "When checked, the 'Commercial Market' section will be expanded by default."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.DashboardDefaultActivity)),
                    "Population Activity"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.DashboardDefaultActivity)),
                    "When checked, the 'Population Activity' section will be expanded by default."
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.DashboardDefaultMisc)), "Misc" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.DashboardDefaultMisc)),
                    "When checked, the 'Misc' section will be expanded by default."
                },

                // ============================================================
                // Tab 6: Debug
                // ============================================================
                { m_Setting.GetOptionTabLocaleID(ModSettings.kDebugTab), "Debug" },

                // --- Group: Population Diagnostics ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kPopDiagGroup), "Population Diagnostics" },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.PopDiagReport)), "Diagnostic Report" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.PopDiagReport)),
                    "Real-time snapshot of population health metrics:\n" +
                    " - Households: total resident households and housing rate\n" +
                    " - MovingAway: households currently leaving the city (silent deletion candidates)\n" +
                    " - Homeless: households without a home\n" +
                    " - Seekers: households actively searching for property (housed = upgrading/evicted, homeless = newly arrived)\n" +
                    " - HighRent Buildings: buildings with the high-rent warning flag\n\n" +
                    "Click 'Refresh' to update. This is a read-only diagnostic and does not affect the game state."
                },
                { m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.RefreshPopDiag)), "Refresh Diagnostics" },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.RefreshPopDiag)),
                    "Click to query the current ECS world for population health metrics. Results are displayed above."
                },

                // --- Group: Debug ---
                { m_Setting.GetOptionGroupLocaleID(ModSettings.kDebugGroup), "Debug" },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.DisableLoadGameValidation)),
                    "× Skip Map Size Check on Load"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.DisableLoadGameValidation)),
                    "⚠️ WARNING! Enabled by default (unchecked). LoadGame validation prevents loading saves with incorrect map size modes, which corrupts saves!\n" +
                    "Checking this will disable the validation. Only use this for special cases, such as unrecognised saves from older MapExt versions. Please ensure you've selected the correct 'Map Size Mode' before loading, or you might corrupt your save!\n" +
                    "Always backup your saves before using this feature."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.EnableCrashRecorder)),
                    "• Crash Recorder"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.EnableCrashRecorder)),
                    "Records what the game is doing, so that a crash can be traced to its cause. Useful when the game closes without any error message.\n\n" +
                    "★ Default: OFF. Takes effect immediately. While it stays on, every launch is recorded from the start.\n" +
                    "★ Each session writes two files to the Logs folder, MapExtCrashRecorder-<time>.log and .bin. The last 10 sessions are kept. When reporting a crash, send both files from the session that crashed.\n" +
                    "★ If the crash came from writing data to an object that no longer exists or is not ready, the record names the system at fault. For other crashes it only shows the last thing the game did.\n" +
                    "★ Read-only: your city and saves are not changed. It costs about 0.1 ms per frame, with occasional spikes of a few ms, so turn it off when you don't need it."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.EnableVehicleRescue)),
                    "• Enable Stuck Vehicle Rescue"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.EnableVehicleRescue)),
                    "Enables the vehicle rescue system that detects personal cars stuck without a parking lane (m_Lane == Null) and teleports them near the owner's home for re-parking.\n\n" +
                    "★ Also automatically cleans up pre-existing ghost vehicles in the save: cars with a home get rescued, orphaned cars (household gone) are safely deleted. Especially useful for older saves.\n" +
                    "★ Default: OFF. Use the 'Scan Ghost Vehicles' button below to check how many exist in your save first.\n" +
                    "★ Pure in-memory tracking — no custom components are written to entities or save files."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.EnableRescueDebugLog)),
                    "• Enable Stuck Vehicle Rescue Debug Log"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.EnableRescueDebugLog)),
                    "Enable printing logs whenever the stuck vehicle rescue system performs a rescue, retry, or deletion.\n★ Keep disabled under normal gameplay to avoid log file bloat."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.GhostVehicleScanReport)),
                    "Ghost Vehicle Scan Report"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.GhostVehicleScanReport)),
                    "Shows the result of the last scan: total ghost vehicles, rescuable count, and orphan count."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ScanGhostVehicles)),
                    "Scan Ghost Vehicles"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ScanGhostVehicles)),
                    "Scans the current save for personal cars stuck without a parking lane and reports the count. Read-only — no changes are made; automatic stuck vehicle rescue is temporarily paused in CS2 1.7.0f pending a fix."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.HeightmapExportDirection)),
                    "Heightmap Export Orientation"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.HeightmapExportDirection)),
                    "Row order transform applied to the exported PNG. The game's internal heightmap row order is the opposite of the PNG file convention, so the orientation that looks correct depends on your intended use.\n★ If unsure, pick \"All\" to write all four variants at once and compare them."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.HeightmapExportRaw)),
                    "Also Export 16-bit RAW (Headerless)"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.HeightmapExportRaw)),
                    "Additionally write a headerless 16-bit RAW file for external tooling.\n★ The Map Editor does NOT accept .raw — only the PNG can be imported back."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.HeightmapExportReport)),
                    "Heightmap Export Result"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.HeightmapExportReport)),
                    "Shows the result of the last export: file count, resolution, and target folder."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ExportHeightmap)),
                    "Export Heightmap"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ExportHeightmap)),
                    "Exports the current terrain heightmap as a 16-bit PNG into the Heightmaps folder, ready to pick in the Map Editor's Import Heightmap panel.\n★ Exports pure terrain only — buildings, roads and lot flattening are excluded, so re-importing will not bake them into the terrain.\n★ Requires a loaded map or save."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.CellMapChecksumReport)),
                    "CellMap Checksum Result"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.CellMapChecksumReport)),
                    "Shows the result of the last export: how many CellMaps were hashed and at which simulation frame. The per-map lengths and hashes are written to MapExtPDX.log."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ExportCellMapChecksums)),
                    "Export CellMap Checksums"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ExportCellMapChecksums)),
                    "Developer tool: writes the length and hash of every CellMap (vanilla and MapExt) to MapExtPDX.log, to check that the same save loads identical CellMap data across mod versions.\n★ Turn on the game's pause-after-loading option first, and export before the simulation advances.\n★ Requires a loaded save.\n★ A copy is also saved to ModsData/MapExt2/CellMapChecksum, which survives the log being overwritten on the next launch."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.CellMapStatsReport)),
                    "CellMap Statistics Result"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.CellMapStatsReport)),
                    "Shows the result of the last export: how many CellMaps were measured and at which simulation frame. The per-layer statistics are written to MapExtPDX.log."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ExportCellMapStats)),
                    "Export CellMap Statistics"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ExportCellMapStats)),
                    "Developer tool: for every active CellMap, writes each value field's non-zero cell count, non-zero area, minimum, maximum and sum to MapExtPDX.log, together with the pollution, happiness and attractiveness parameters in effect. Used to compare the same city layout at vanilla size and in an expanded mode.\n★ Pause the game before exporting, so every layer is taken from the same frame.\n★ Requires a loaded save.\n★ A copy is also saved to ModsData/MapExt2/CellMapStats, which survives the log being overwritten on the next launch."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.RegistrationDumpReport)),
                    "System Registry Result"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.RegistrationDumpReport)),
                    "Shows the result of the last export: how many update-order, enabled-state and patch lines were written. The full registry is written to MapExtPDX.log."
                },
                {
                    m_Setting.GetOptionLabelLocaleID(nameof(ModSettings.ExportRegistrationDump)),
                    "Export System Registry"
                },
                {
                    m_Setting.GetOptionDescLocaleID(nameof(ModSettings.ExportRegistrationDump)),
                    "Developer tool: writes the update order of MapExt systems in each phase, the enabled state of MapExt systems and of disabled vanilla systems, and every Harmony patch MapExt has applied to MapExtPDX.log, to compare registration behaviour across mod versions under the same settings.\n★ Export after entering a city — vanilla systems are re-disabled while a save loads.\n★ A copy is also saved to ModsData/MapExt2/RegistrationDump, which survives the log being overwritten on the next launch."
                },
            };
            return entries;
        }

        public void Unload()
        {
        }
    }
}