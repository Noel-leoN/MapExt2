using System.IO;
using System.Windows;
using MapExTools.Core.Backup;
using MapExTools.Core.Config;
using MapExTools.Core.Game;
using MapExTools.Core.Launch;
using MapExTools.Core.Paths;

namespace MapExTools.Services;

/// <summary>主程序共用的服务与当前配置。</summary>
public sealed class AppServices
{
    public AppServices(UserDataPaths paths, ToolConfigService configService, ToolConfig config, bool configReadOnly = false)
    {
        Paths = paths;
        ConfigService = configService;
        Config = config;
        ConfigReadOnly = configReadOnly;
        Launcher = CreateLauncher(paths);
        SettingsBackups = new SettingsBackupService(paths, GameProcess.IsRunning);
        Coc = new CocSession(paths);
        RefreshGameLocation();
        Conflicts = new ConflictScanService(paths, Coc, () => GameLocation.Game?.GameDir);
        Integrity = new IntegrityScanService(paths);
    }

    public UserDataPaths Paths { get; }

    public ToolConfigService ConfigService { get; }

    public ToolConfig Config { get; }

    /// <summary>启动读取配置失败（如文件被占用或无权限）时为 true：本次会话跳过写回，避免用默认值覆盖原文件。</summary>
    public bool ConfigReadOnly { get; }

    /// <summary>启动游戏。</summary>
    public GameLauncher Launcher { get; }

    /// <summary>游戏与各模组设置文件的备份与恢复。</summary>
    public SettingsBackupService SettingsBackups { get; }

    /// <summary>窗口级共享的 MapExtPDX.coc 配置状态与待保存副本。</summary>
    public CocSession Coc { get; }

    /// <summary>后台只读模组冲突预检服务（v1.1）。</summary>
    public ConflictScanService Conflicts { get; }

    /// <summary>独立按需异常模组检查服务（v1.2，不自动启动、不挂轮询）。</summary>
    public IntegrityScanService Integrity { get; }

    /// <summary>游戏与 Steam 的位置。启动时找一次；打开启动页、改手动路径、点启动时重找。</summary>
    public GameLocateResult GameLocation { get; private set; } = GameLocateResult.None;

    public GameLocateResult RefreshGameLocation()
    {
        string? before = GameLocation.Game?.GameDir;
        GameLocation = LocateGame(Paths, Config);
        if (!string.Equals(before, GameLocation.Game?.GameDir, StringComparison.OrdinalIgnoreCase))
        {
            Conflicts?.TriggerScan();
        }

        return GameLocation;
    }

    /// <summary>按配置里的手动路径、注册表里的 Steam、Skyve 的记录找游戏；命令行也用它。</summary>
    public static GameLocateResult LocateGame(UserDataPaths paths, ToolConfig config) =>
        GameLocator.Locate(new GameLocatorInput(config.GameExePath, SteamRegistry.GetSteamDirCandidates(), paths.SkyveFolderSettings));

    public static GameLauncher CreateLauncher(UserDataPaths paths) =>
        new(paths.RunOnceFile, GameProcess.IsRunning, SteamRegistry.IsSteamRunning);

    /// <summary>保存当前配置；启动读盘失败时本次会话跳过写入，写盘失败时弹窗说明，不抛出。</summary>
    public bool TrySaveConfig(Window? owner)
    {
        if (ConfigReadOnly)
            return false;

        try
        {
            ConfigService.Save(Config);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            string text = Loc.Instance.Format("Config.SaveFailed", ex.Message);
            if (owner != null)
                MessageBox.Show(owner, text, Loc.Instance["App.Title"], MessageBoxButton.OK, MessageBoxImage.Warning);
            else
                MessageBox.Show(text, Loc.Instance["App.Title"], MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
    }

    /// <summary>静默保存当前配置（用于关窗写回窗口几何）：遵守 <see cref="ConfigReadOnly"/>，写盘失败不弹窗拦截关窗。</summary>
    public bool TrySaveConfigSilent()
    {
        if (ConfigReadOnly)
            return false;

        try
        {
            ConfigService.Save(Config);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
