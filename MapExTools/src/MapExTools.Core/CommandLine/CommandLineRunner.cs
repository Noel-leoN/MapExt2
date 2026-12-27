using System.ComponentModel;
using System.Globalization;
using MapExTools.Core.Backup;
using MapExTools.Core.Coc;
using MapExTools.Core.Config;
using MapExTools.Core.Conflicts;
using MapExTools.Core.Diagnostics;
using MapExTools.Core.Integrity;
using MapExTools.Core.Launch;
using MapExTools.Core.Localization;
using MapExTools.Core.Packages;
using MapExTools.Core.Paths;
using MapExtPDX.MapExt.Core;

namespace MapExTools.Core.CommandLine;

/// <summary>命令行的退出码，沿用开发版 <c>Set-MapExtStartup.ps1</c>。</summary>
public static class ExitCodes
{
    public const int Success = 0;

    /// <summary>出错，含设定文件格式有误、参数有误、切换播放集失败、启动失败。</summary>
    public const int Error = 1;

    /// <summary>游戏正在运行，未做任何改动。</summary>
    public const int GameRunning = 2;
}

/// <summary>命令行执行所需的环境：界面程序用真实的注册表与进程，单元测试换成假的。</summary>
public sealed class CommandLineContext
{
    public required UserDataPaths Paths { get; init; }

    /// <summary>工具配置，<c>--launch</c> 用其中的启动方式与参数。</summary>
    public required ToolConfig Config { get; init; }

    public required Func<bool> IsGameRunning { get; init; }

    public required Func<GameLocateResult> LocateGame { get; init; }

    public required GameLauncher Launcher { get; init; }
}

/// <summary>
/// 执行命令行：按选项改 <c>MapExtPDX.coc</c>、切换激活播放集、显示状态／播放集／模组列表与冲突报告、启动游戏。
/// 要写入设定、切换播放集或启动时先查游戏是否在运行，在运行就什么都不做、返回 2；所有播放集参数均在写盘前完成预检以防半截写盘；
/// 启动前先备份设置文件，有损坏而备份里有完好内容的就不启动；
/// 正常结果写 output，错误与警告写 error。逻辑都在这里，界面程序只负责接上控制台。
/// </summary>
public sealed class CommandLineRunner
{
    private readonly CommandLineContext _context;
    private readonly SettingsBackupService _backups;
    private readonly TextWriter _output;
    private readonly TextWriter _error;
    private readonly string _language;

    /// <param name="output">正常结果：已写入、已切换、状态、播放集、模组列表、冲突报告、已启动。</param>
    /// <param name="error">错误与警告（游戏在运行、设定文件有误、锁冲突、没能启动等）；为 null 时与 <paramref name="output"/> 合用一个。</param>
    public CommandLineRunner(CommandLineContext context, TextWriter output, string language, TextWriter? error = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(output);

        _context = context;
        _backups = new SettingsBackupService(context.Paths, context.IsGameRunning);
        _output = output;
        _error = error ?? output;
        _language = UiLanguage.Normalize(language) ?? UiLanguage.English;
    }

    public int Run(CommandLineOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _activationOutcomePrinted = false;

        if (options.Help)
        {
            _output.WriteLine(CommandLineText.Usage(_language));
            return ExitCodes.Success;
        }

        // 独立的存档／地图文件操作，不读写 MapExtPDX.coc
        if (options.HasPackageOperation)
            return RunPackageOperation(options);

        // 目标值：--reset 先铺默认值，单项选项覆盖其上
        var target = new Dictionary<string, object>(StringComparer.Ordinal);
        if (options.Reset)
        {
            foreach ((string key, object value) in CocSettingsManager.GetDefaultValues())
                target[key] = value;
        }

        foreach ((string key, object value) in options.Settings)
            target[key] = value;

        // 1. 任何写操作（设定、激活播放集、模组启停）或启动在游戏运行时立即拒绝，返回退出码 2
        if ((target.Count > 0 || options.Launch || options.ActivatePlayset != null || options.HasModToggle) && _context.IsGameRunning())
        {
            ErrorLine("Cli.GameRunning");
            return ExitCodes.GameRunning;
        }

        // 损坏的设置文件一旦启动游戏就会被默认值覆盖；命令行不能询问，备份里有完好内容时先不启动，请玩家到界面里恢复
        if (options.Launch && _backups.CheckDamage() is { Restorable.Count: > 0 } damage)
        {
            _error.WriteLine(SettingsBackupText.LaunchRefused(damage, _language));
            return ExitCodes.Error;
        }

        // 2. 统一前置校验：在写任何文件前，把 --activate-playset、--enable-mod/--disable-mod 与 --playset 的解析和锁/版本预检全部跑完，杜绝半截写盘
        string? activateTargetId = null;
        if (options.ActivatePlayset != null)
        {
            if (!TryResolveTargetPlayset(options.ActivatePlayset, forActivation: true, out activateTargetId, out _))
                return ExitCodes.Error;

            PlaysetActivationResult precheck = PlaysetActivator.Check(_context.Paths, activateTargetId, _context.IsGameRunning);
            if (!precheck.IsSuccess)
            {
                _error.WriteLine(ConflictText.FormatActivationResult(precheck, hasPendingMods: false, _language));
                return precheck.Status == PlaysetActivationStatus.GameRunning ? ExitCodes.GameRunning : ExitCodes.Error;
            }
        }

        string? resolvedInspectPlaysetId = null;
        bool inspectIsActive = false;
        if (options.Playset != null)
        {
            if (!TryResolveTargetPlayset(options.Playset, forActivation: options.HasModToggle, out resolvedInspectPlaysetId, out inspectIsActive))
                return ExitCodes.Error;
        }

        string? toggleTargetId = null;
        List<ModToggleRequest>? toggleRequests = null;
        ModToggleResult? togglePrecheck = null;
        if (options.HasModToggle)
        {
            toggleRequests = new List<ModToggleRequest>(options.EnableMods.Count + options.DisableMods.Count);
            foreach (string id in options.EnableMods)
                toggleRequests.Add(new ModToggleRequest(PlaysetModRef.PdxModsSource, id, Enable: true));
            foreach (string id in options.DisableMods)
                toggleRequests.Add(new ModToggleRequest(PlaysetModRef.PdxModsSource, id, Enable: false));

            if (options.Playset != null)
            {
                toggleTargetId = resolvedInspectPlaysetId;
            }
            else
            {
                PlaysetCatalogResult catalog = PlaysetModScanner.ListPlaysets(_context.Paths);
                if (!string.IsNullOrEmpty(catalog.ConfigError))
                {
                    ErrorLine("Conflicts.PlaysetReadError", catalog.ConfigError);
                    return ExitCodes.Error;
                }

                if (!catalog.ConfigExists)
                {
                    ErrorLine("Conflicts.Activate.Err.ConfigMissing");
                    return ExitCodes.Error;
                }

                if (string.IsNullOrWhiteSpace(catalog.ActivePlaysetId))
                {
                    ErrorLine("Cli.Toggle.NoActivePlayset");
                    return ExitCodes.Error;
                }

                toggleTargetId = catalog.ActivePlaysetId;
            }

            togglePrecheck = PlaysetModToggler.Check(_context.Paths, toggleTargetId, toggleRequests, _context.IsGameRunning);
            if (!togglePrecheck.IsSuccess)
            {
                _error.WriteLine(ConflictText.FormatToggleResult(togglePrecheck, _language));
                return togglePrecheck.Status == ModToggleStatus.GameRunning ? ExitCodes.GameRunning : ExitCodes.Error;
            }
        }

        if (options.Playset != null && options.Launch)
        {
            // 若同时激活了别的播放集，判断最终将要激活的是否就是 --playset 目标
            bool effectiveInspectIsActive = activateTargetId != null
                ? string.Equals(resolvedInspectPlaysetId, activateTargetId, StringComparison.Ordinal)
                : inspectIsActive;
            if (!effectiveInspectIsActive)
                ErrorLine(options.HasModToggle ? "Cli.Toggle.InactiveLaunchNote" : "Cli.Playset.ReadOnlyLaunchNote", options.Playset);
        }

        // 3. 读写 MapExtPDX.coc：仅当写设定、--reset、--show、--check-conflicts 或 --launch 时要求合法；
        // 纯 --list-playsets / --activate-playset 不读 .coc，纯 --list-mods 遇 .coc 损坏时降级跳过冲突定级
        bool strictCoc = target.Count > 0 || options.Reset || options.Show || options.CheckConflicts || options.Launch;
        var manager = new CocSettingsManager(_context.Paths.CocFile, _context.IsGameRunning);
        StartupSettingsState? state = null;

        if (strictCoc)
        {
            try
            {
                state = manager.Read();
                if (target.Count > 0)
                {
                    CocSaveResult result = manager.Save(state, target);
                    switch (result.Status)
                    {
                        case CocSaveStatus.GameRunning:
                            ErrorLine("Cli.GameRunning");
                            return ExitCodes.GameRunning;
                        case CocSaveStatus.NoChanges:
                            Line("Startup.NoChanges");
                            break;
                        default:
                            Line("Cli.Saved", StartupSettingsText.ChangeList(result.Changes, _language));
                            state = manager.Read();
                            break;
                    }
                }
            }
            catch (CocFormatException ex)
            {
                ErrorLine("Cli.FileError", ex.GetMessage(_language));
                if (options.Launch)
                    ErrorLine("Cli.LaunchRefusedCoc");
                return ExitCodes.Error;
            }
            catch (CocSaveException ex)
            {
                ErrorLine("Cli.Error", ex.GetMessage(_language));
                return ExitCodes.Error;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ErrorLine("Cli.Error", ex.Message);
                return ExitCodes.Error;
            }
        }
        else if (options.ListMods)
        {
            try
            {
                state = manager.Read();
            }
            catch (CocFormatException ex)
            {
                ErrorLine("Cli.Mods.CocSkippedWarning", ex.GetMessage(_language));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ErrorLine("Cli.Mods.CocSkippedWarning", ex.Message);
            }
        }

        GameLocateResult? cachedLocation = null;
        GameLocateResult GetLocation() => cachedLocation ??= _context.LocateGame();

        // 4. 执行播放集切换或模组启停（两者互斥；若失败直接返回，不继续启动游戏）
        PlaysetActivationResult? activationResult = null;
        if (activateTargetId != null)
        {
            activationResult = PlaysetActivator.Activate(_context.Paths, activateTargetId, _context.IsGameRunning);
            if (!activationResult.IsSuccess)
            {
                _error.WriteLine(ConflictText.FormatActivationResult(activationResult, hasPendingMods: false, _language));
                return activationResult.Status == PlaysetActivationStatus.GameRunning ? ExitCodes.GameRunning : ExitCodes.Error;
            }
        }

        if (toggleTargetId != null && toggleRequests != null)
        {
            // 写前读取快照，供逐项显示名与高风险影响分析使用（依赖分析需对比写前状态与胜出程序集）
            PlaysetScanResult? preToggleScan = null;
            if (togglePrecheck?.Status == ModToggleStatus.Applied)
            {
                try
                {
                    string? gameDir = TryGetGameDirQuietly(GetLocation);
                    preToggleScan = PlaysetModScanner.Scan(_context.Paths, gameDir, toggleTargetId);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or BadImageFormatException)
                {
                    // 仅影响显示名与影响提示，不阻断合法写入
                }
            }

            ModToggleResult toggleResult = PlaysetModToggler.Apply(_context.Paths, toggleTargetId, toggleRequests, _context.IsGameRunning);
            if (!toggleResult.IsSuccess)
            {
                _error.WriteLine(ConflictText.FormatToggleResult(toggleResult, _language));
                return toggleResult.Status == ModToggleStatus.GameRunning ? ExitCodes.GameRunning : ExitCodes.Error;
            }

            EmitModToggleOutcome(toggleResult, toggleRequests, preToggleScan);
        }

        // 5. MapEx 判定与诊断：
        // 有 --check-conflicts / --list-mods 且未另传 --playset 时，先做诊断扫描并复用其 Playset 判定输出激活结果与目标未启用 MapEx（或待下载）的警告（只扫一遍）；
        // 否则（无诊断，或 --playset 指向另一播放集）对激活目标单独跑轻量的 PlaysetModScanner.Scan（不解析方法体 IL）
        bool diagnosticsFailed = false;
        try
        {
            bool hasDiagScan = options.CheckConflicts || options.ListMods;
            bool reuseDiagForActivation = activationResult != null && hasDiagScan && resolvedInspectPlaysetId == null;

            ScannedModWorkspace? diagWorkspace = null;
            if (activationResult != null)
            {
                if (reuseDiagForActivation)
                {
                    GameLocateResult location = GetLocation();
                    diagWorkspace = ConflictAnalyzer.ScanWorkspace(_context.Paths, location.Game?.GameDir, resolvedInspectPlaysetId);
                    EmitActivationOutcomeAndWarnings(activationResult, diagWorkspace.Playset);
                }
                else
                {
                    string? gameDir = TryGetGameDirQuietly(GetLocation);
                    PlaysetScanResult activatedScan = PlaysetModScanner.Scan(_context.Paths, gameDir, activationResult.TargetPlaysetId);
                    EmitActivationOutcomeAndWarnings(activationResult, activatedScan);
                }
            }

            if (options.Show)
                WriteStatus(state!);

            if (options.ListPlaysets && !WritePlaysets())
                diagnosticsFailed = true;

            if (hasDiagScan)
            {
                ScannedModWorkspace ws = diagWorkspace
                    ?? ConflictAnalyzer.ScanWorkspace(_context.Paths, GetLocation().Game?.GameDir, resolvedInspectPlaysetId);

                if (!string.IsNullOrEmpty(ws.Playset.PlaysetConfigError))
                {
                    ErrorLine("Conflicts.PlaysetReadError", ws.Playset.PlaysetConfigError);
                    diagnosticsFailed = true;
                }

                ConflictReport? report = null;
                ConflictEvalSettings? evalSettings = null;
                if (state != null)
                {
                    evalSettings = ConflictEvalSettings.FromDictionary(state.GetAllValues());
                    report = ConflictAnalyzer.Evaluate(ws, evalSettings);
                }

                if (options.CheckConflicts && report != null && evalSettings != null)
                    WriteConflicts(report, evalSettings);

                if (options.ListMods)
                    WriteModList(ws, report);
            }

            if (options.CheckIntegrity)
            {
                if (hasDiagScan)
                    _output.WriteLine();

                ModIntegrityReport integrityReport = ModIntegrityScanner.Scan(
                    _context.Paths,
                    resolvedInspectPlaysetId);

                if (!hasDiagScan && !string.IsNullOrEmpty(integrityReport.PlaysetConfigError))
                {
                    ErrorLine("Conflicts.PlaysetReadError", integrityReport.PlaysetConfigError);
                    diagnosticsFailed = true;
                }

                WriteIntegrity(integrityReport);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or BadImageFormatException or ArgumentException or NotSupportedException or OverflowException)
        {
            // 若在复用诊断分支中定位游戏失败导致尚未打印激活成功消息，先补齐激活输出
            if (activationResult != null && !_activationOutcomePrinted)
                _output.WriteLine(ConflictText.FormatActivationResult(activationResult, hasPendingMods: false, _language));

            ErrorLine("Cli.Error", ex.Message);
            diagnosticsFailed = true;
        }

        // 6. 执行启动（诊断失败时仍启动，但 Launch 返回 GameRunning(2) 时以 2 为准不被 1 覆盖）
        int code = options.Launch ? Launch() : ExitCodes.Success;
        return code == ExitCodes.GameRunning ? code : diagnosticsFailed ? ExitCodes.Error : code;
    }

    private void EmitModToggleOutcome(
        ModToggleResult result,
        IReadOnlyList<ModToggleRequest> requests,
        PlaysetScanResult? preToggleScan)
    {
        _output.WriteLine(ConflictText.FormatToggleResult(result, _language));
        if (result.Status != ModToggleStatus.Applied)
            return;

        var namesByKey = new Dictionary<string, string>(StringComparer.Ordinal);
        if (preToggleScan != null)
        {
            foreach (PlaysetModListItem item in preToggleScan.EffectiveAllModItems)
                namesByKey.TryAdd(item.PackageKey, item.DisplayName);
        }

        foreach (ModToggleChange change in result.EffectiveAppliedChanges)
        {
            string modName = namesByKey.TryGetValue(change.PackageKey, out string? resolved)
                ? resolved
                : $"PDX:{change.SourceId}";
            string stateWord = Strings.Get(
                _language,
                change.NewEnabled ? "Conflicts.Toggle.EnabledWord" : "Conflicts.Toggle.DisabledWord");
            Line("Cli.Toggle.ItemLine", modName, change.SourceId, stateWord);
        }

        _output.WriteLine(ConflictText.FormatSyncNoticeAfterWrite(result, _language));

        if (preToggleScan != null)
        {
            ModToggleImpactReport impact = ModToggleImpact.Analyze(preToggleScan, requests);
            foreach (string warning in ConflictText.FormatImpactWarnings(impact, _language))
                _error.WriteLine(warning);
        }
    }

    private int RunPackageOperation(CommandLineOptions options)
    {
        if (options.RenameSave != null)
        {
            if (!TryResolvePackagePath(options.RenameSave, out string fullPath))
                return ExitCodes.Error;

            PackageRenameResult res = PackageRenamer.RenameSave(_context.Paths, fullPath, options.NewName ?? string.Empty, _context.IsGameRunning);
            return EmitRenameResult(res);
        }

        if (options.PrefixSaveMode != null)
        {
            if (!TryResolvePackagePath(options.PrefixSaveMode, out string fullPath))
                return ExitCodes.Error;

            PackageRenameResult res = PackageRenamer.PrefixSaveMode(_context.Paths, fullPath, _context.IsGameRunning);
            return EmitRenameResult(res);
        }

        if (options.EditMap != null)
        {
            if (!TryResolvePackagePath(options.EditMap, out string fullPath))
                return ExitCodes.Error;

            string localeId = options.MapLocale ?? _language;
            var edits = new Dictionary<string, MapLocaleEdit>(StringComparer.OrdinalIgnoreCase)
            {
                [localeId] = MapLocaleEdit.FromNullable(options.MapTitle, options.MapDesc),
            };
            MapLocaleSaveResult res = MapLocaleEditor.SaveMapLocales(_context.Paths, fullPath, edits, _context.IsGameRunning);
            string message = PackageEditText.FormatMapSaveResult(res, _context.Paths.Root, _language);
            if (res.Status == MapLocaleSaveStatus.GameRunning)
            {
                _error.WriteLine(message);
                return ExitCodes.GameRunning;
            }

            if (!res.IsSuccess)
            {
                _error.WriteLine(message);
                return ExitCodes.Error;
            }

            _output.WriteLine(message);
            if (res.Status == MapLocaleSaveStatus.Succeeded)
            {
                if (res.ClearedEnglishTitle)
                    ErrorLine("Saves.Edit.EnTitleClearedWarning");
                if (res.SameDisplayNamePaths is { Count: > 0 } same)
                    ErrorLine("Saves.Edit.SameMapNameWarning", same.Count);
            }

            return ExitCodes.Success;
        }

        return ExitCodes.Error;
    }

    private int EmitRenameResult(PackageRenameResult res)
    {
        string message = PackageEditText.FormatRenameResult(res, _context.Paths.Root, _language);
        if (res.Status == PackageRenameStatus.GameRunning)
        {
            _error.WriteLine(message);
            return ExitCodes.GameRunning;
        }

        if (!res.IsSuccess)
        {
            _error.WriteLine(message);
            return ExitCodes.Error;
        }

        _output.WriteLine(message);
        if (res.Status == PackageRenameStatus.Succeeded && res.IsAutoSave)
            ErrorLine("Saves.Edit.AutoSaveWarning");
        return ExitCodes.Success;
    }

    private bool TryResolvePackagePath(string rawPath, out string fullPath)
    {
        try
        {
            string trimmed = rawPath.Trim();
            fullPath = Path.IsPathRooted(trimmed)
                ? Path.GetFullPath(trimmed)
                : Path.GetFullPath(Path.Combine(_context.Paths.Root, trimmed));
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            ErrorLine("Cli.Error", ex.Message);
            fullPath = string.Empty;
            return false;
        }
    }

    private bool _activationOutcomePrinted;

    private void EmitActivationOutcomeAndWarnings(PlaysetActivationResult activation, PlaysetScanResult scan)
    {
        bool hasPendingMods = scan.Packages.Any(p => p.IsPendingCloudDownload);
        _output.WriteLine(ConflictText.FormatActivationResult(activation, hasPendingMods, _language));
        _activationOutcomePrinted = true;

        string targetName = activation.TargetPlaysetName ?? activation.TargetPlaysetId ?? "?";
        if (!scan.IsMapExtEnabledInTarget)
            ErrorLine("Cli.Activate.WarnNoMapEx", targetName);
        else if (scan.IsMapExtPendingDownloadInTarget)
            ErrorLine("Cli.Activate.WarnPendingMapEx", targetName);
    }

    private static string? TryGetGameDirQuietly(Func<GameLocateResult> getLocation)
    {
        try
        {
            return getLocation().Game?.GameDir;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }
    }

    private bool TryResolveTargetPlayset(string query, bool forActivation, out string? resolvedId, out bool isActive)
    {
        resolvedId = null;
        isActive = false;

        PlaysetCatalogResult catalog = PlaysetModScanner.ListPlaysets(_context.Paths);
        if (!string.IsNullOrEmpty(catalog.ConfigError))
        {
            ErrorLine("Conflicts.PlaysetReadError", catalog.ConfigError);
            return false;
        }

        if (!catalog.ConfigExists)
        {
            if (forActivation)
                ErrorLine("Conflicts.Activate.Err.ConfigMissing");
            else
                ErrorLine("Cli.Playset.NotFound", query, string.Empty);
            return false;
        }

        if (catalog.Playsets.Count == 0)
        {
            ErrorLine("Cli.Playset.NotFound", query, string.Empty);
            return false;
        }

        PlaysetLookupResult lookup = PlaysetModScanner.ResolvePlayset(catalog.Playsets, query);
        switch (lookup.Kind)
        {
            case PlaysetLookupKind.Matched when lookup.Match != null:
                resolvedId = lookup.Match.Id;
                isActive = lookup.Match.IsActive;
                return true;

            case PlaysetLookupKind.Ambiguous:
            {
                string candidates = string.Join(
                    ", ",
                    lookup.Candidates.Select(p => $"{p.Name} (ID: {p.Id})"));
                ErrorLine("Cli.Playset.Ambiguous", query, candidates);
                return false;
            }

            default:
            {
                string available = string.Join(
                    ", ",
                    catalog.Playsets.Select(p => $"{p.Name} ({p.Id})"));
                string hint = Format("Cli.Playset.AvailableHint", available);
                ErrorLine("Cli.Playset.NotFound", query, hint);
                return false;
            }
        }
    }

    // === 启动 ===

    private int Launch()
    {
        GameLocateResult location = _context.LocateGame();
        LaunchOptions options = _context.Config.Launch;
        LaunchChannel channel = options.Channel;

        if (location.MissingManualPath != null)
            ErrorLine("Launch.ManualMissing", location.MissingManualPath);

        // 直启与 -applaunch 时游戏同样会读 runOnce.txt；命令行不询问，照常启动并说明
        if (channel != LaunchChannel.RunOnce && RunOnceFile.ReadPending(_context.Launcher.RunOncePath) is { } pending)
            ErrorLine("Cli.RunOnceKept", pending);

        if (_context.Launcher.Check(location, channel) == LaunchBlock.None)
            BackUpSettings();

        // 直启模式下 Steam 未运行时不静默降级为 -applaunch，避免未配置 %command% 时意外调起 Paradox 启动器；
        // 由 Launcher.Launch 返回 LaunchBlock.SteamNotRunning 并报错退出
        try
        {
            LaunchResult result = _context.Launcher.Launch(location, options, channel);
            if (result.Block != LaunchBlock.None)
            {
                ErrorLine("Cli.NotLaunched", LaunchText.Block(result.Block, _language));
                return result.Block == LaunchBlock.GameRunning ? ExitCodes.GameRunning : ExitCodes.Error;
            }

            Line("Cli.Launched", LaunchText.ChannelShort(channel, _language),
                LaunchText.Command(channel, result.Request!.Arguments, _language));
            return ExitCodes.Success;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ErrorLine("Launch.Failed", ex.Message);
            return ExitCodes.Error;
        }
    }

    /// <summary>启动前备份设置文件；失败只提示，不影响启动。</summary>
    private void BackUpSettings()
    {
        try
        {
            if (SettingsBackupText.Created(_backups.Create(), _language) is { } note)
                _output.WriteLine(note);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ErrorLine("Backup.Failed", ex.Message);
        }
    }

    // === 状态、播放集与模组清单 ===

    /// <summary>当前设定、最近一次启动生效的配置、runOnce.txt、游戏位置与启动方式、游戏是否在运行。</summary>
    private void WriteStatus(StartupSettingsState state)
    {
        Line("Startup.File", _context.Paths.CocFile);
        foreach (StartupSettingValue setting in state.Settings)
        {
            string indent = setting.Key.EcoGroup ? "    " : "  ";
            string suffix = setting.InFile ? string.Empty : Strings.Get(_language, "Cli.Default");
            _output.WriteLine(indent + Format("Cli.Setting",
                StartupSettingsText.KeyLabel(setting.Key, _language),
                StartupSettingsText.Value(setting.Key, setting.Value, _language),
                suffix));
        }

        if (!state.Exists)
            Line("Startup.NoFile");
        else if (state.Block == null)
            Line("Startup.NoBlock");
        if (state.BlockCount > 1)
            Line("Startup.ExtraBlocks", state.BlockCount);
        if (StartupSettingsText.InvalidList(state, _language) is { } invalid)
            Line("Startup.Invalid", invalid);

        if (ReadApplied() is { } applied)
            Line("Startup.Applied", applied.Timestamp, applied.Raw);
        if (RunOnceFile.ReadPending(_context.Launcher.RunOncePath) is { } pending)
            Line("Launch.Status.RunOnce", pending);

        GameLocateResult location = _context.LocateGame();
        if (location.MissingManualPath != null)
            Line("Launch.ManualMissing", location.MissingManualPath);
        _output.WriteLine(LaunchText.Location(location, _language));

        LaunchOptions options = _context.Config.Launch;
        Line("Cli.LaunchMethod", LaunchText.ChannelName(options.Channel, _language));
        Line("Launch.Preview", LaunchText.Preview(options.Channel, options, _language));
        Line(_context.IsGameRunning() ? "Status.GameRunning" : "Status.GameNotRunning");
    }

    private bool WritePlaysets()
    {
        PlaysetCatalogResult catalog = PlaysetModScanner.ListPlaysets(_context.Paths);
        if (!string.IsNullOrEmpty(catalog.ConfigError))
        {
            ErrorLine("Conflicts.PlaysetReadError", catalog.ConfigError);
            return false;
        }

        if (!catalog.ConfigExists)
        {
            Line("Cli.Playsets.NoConfig", _context.Paths.PlaysetConfigFile);
            return true;
        }

        if (catalog.Playsets.Count == 0)
        {
            Line("Cli.Playsets.Empty");
            return true;
        }

        Line("Cli.Playsets.Header", catalog.Playsets.Count);
        string activeTag = Strings.Get(_language, "Cli.Playsets.ActiveTag");
        string offdiskTag = Strings.Get(_language, "Cli.Playsets.OffdiskTag");

        foreach (PlaysetSummary p in catalog.Playsets)
        {
            string backend = !string.IsNullOrWhiteSpace(p.BackendPlaysetId)
                ? Format("Cli.Playsets.BackendId", p.BackendPlaysetId)
                : string.Empty;
            Line(
                "Cli.Playsets.Row",
                p.Name,
                p.IsActive ? activeTag : string.Empty,
                p.IsOffdisk ? offdiskTag : string.Empty,
                p.Id,
                backend,
                p.EnabledModCount,
                p.TotalModCount);
        }

        return true;
    }

    private void WriteConflicts(ConflictReport report, ConflictEvalSettings evalSettings)
    {
        // 与模组列表与冲突预检页一致：摘要句以评估模式开头，另一类模式结果不同时补一行，再写扫描概况与提示
        _output.WriteLine(ConflictText.StatusBanner(report, _language).Value);
        if (ConflictText.CrossModeSummary(report, _language) is { } crossMode)
            _output.WriteLine(crossMode);
        _output.WriteLine(ConflictText.HeaderSummary(report, _language));
        if (ConflictText.OffdiskNote(report.Workspace.Playset, _language) is { } offdiskNote)
            _output.WriteLine(offdiskNote);
        if (ConflictText.MapExtMissingNote(report.Workspace.Playset, _language) is { } missingMapExt)
            _output.WriteLine(missingMapExt);

        foreach (ModConflictItem item in report.Items)
        {
            _output.WriteLine($"[{ConflictText.SeverityBadge(item.Severity, _language)}] {item.DisplayName} " +
                              $"{ConflictText.VersionLabel(item, _language)} · {ConflictText.SourceLabel(item, _language)}");
            foreach (ConflictFinding finding in item.Findings)
            {
                _output.WriteLine("  - " + ConflictText.DescribeFinding(finding, evalSettings, _language));
            }
        }
    }

    private void WriteIntegrity(ModIntegrityReport report)
    {
        _output.WriteLine(IntegrityText.StatusBanner(report, _language).Value);
        _output.WriteLine(IntegrityText.HeaderSummary(report, _language));
        _output.WriteLine(IntegrityText.ScopeNote(_language));

        foreach (ModIntegrityItem item in report.Items)
        {
            string ver = IntegrityText.VersionLabel(item);
            string verPart = string.IsNullOrEmpty(ver) ? string.Empty : " " + ver;
            _output.WriteLine($"[{IntegrityText.SeverityBadge(item.Severity, _language)}] {item.DisplayName}{verPart} · {IntegrityText.SourceLabel(item, _language)}");
            foreach (IntegrityFinding finding in item.Findings)
            {
                _output.WriteLine("  - " + IntegrityText.DescribeFinding(finding, _language));
            }
        }
    }

    private void WriteModList(ScannedModWorkspace ws, ConflictReport? report)
    {
        PlaysetScanResult playset = ws.Playset;
        IReadOnlyList<PlaysetModListItem> items = playset.EffectiveAllModItems;
        string name = playset.EffectivePlaysetName ?? Strings.Get(_language, "Conflicts.NoActivePlayset");
        int enabledCount = items.Count(m => m.IsEnabled);

        Line("Cli.Mods.Header", name, items.Count, enabledCount, ws.EnabledCodeModCount);
        if (items.Count == 0)
        {
            Line("Conflicts.Mods.Empty");
            return;
        }

        string localOrder = Strings.Get(_language, "Conflicts.Mods.OrderLocal");
        foreach (PlaysetModListItem m in items)
        {
            string orderTag = m.LoadOrder.HasValue
                ? "#" + m.LoadOrder.Value.ToString(CultureInfo.InvariantCulture)
                : localOrder;
            string ver = ConflictText.ModItemVersionLabel(m, _language);
            string verPart = string.IsNullOrEmpty(ver) ? string.Empty : " " + ver;
            string src = ConflictText.SourceLabel(m.Source, m.PdxModId, _language);
            string loadState = ConflictText.LoadStateLabel(m.LoadState, _language);

            string conflictPart = string.Empty;
            if (report != null && m.IsEnabled)
            {
                ConflictSeverity sev = report.GetPackageSeverity(m.PackageKey);
                if (sev != ConflictSeverity.None)
                    conflictPart = $" · [{ConflictText.SeverityBadge(sev, _language)}]";
            }

            _output.WriteLine($"  [{orderTag}] {m.DisplayName}{verPart} · {src} · {loadState}{conflictPart}");
        }
    }

    private AppliedConfigInfo? ReadApplied()
    {
        string log = _context.Paths.MapExtLog;
        try
        {
            return File.Exists(log) ? MapExtLogSummary.Parse(LogDiagnostics.ReadLines(log)).AppliedConfig : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // === 输出 ===

    private void Line(string key, params object[] args) =>
        _output.WriteLine(args.Length == 0 ? Strings.Get(_language, key) : Format(key, args));

    /// <summary>错误与警告：写到错误输出（界面程序接到 stderr）。</summary>
    private void ErrorLine(string key, params object[] args) =>
        _error.WriteLine(args.Length == 0 ? Strings.Get(_language, key) : Format(key, args));

    private string Format(string key, params object[] args) =>
        string.Format(CultureInfo.InvariantCulture, Strings.Get(_language, key), args);
}
