using System.Runtime.InteropServices;
using MapExtPDX;

namespace MapExTools.Core.Paths;

/// <summary>
/// 游戏用户数据目录（<c>{UserData}</c>）下的各个路径。根目录可以替换，供单元测试与命令行 <c>--user-data</c> 使用。
/// </summary>
public sealed class UserDataPaths
{
    private static readonly Guid s_folderIdLocalAppDataLow = new("A520A1A4-1780-4FF6-BD18-167343C5AF16");

    public UserDataPaths(string root)
    {
        Root = Path.GetFullPath(root);

        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        bool isDefault = string.Equals(
            Path.TrimEndingDirectorySeparator(Root),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(DefaultRoot)),
            StringComparison.OrdinalIgnoreCase);
        SettingsBackupDir = isDefault && localAppData.Length > 0
            ? Path.Combine(localAppData, "MapExTools", "SettingsBackups")
            : Combine(".MapExTools/SettingsBackups");
    }

    /// <summary>默认根目录：优先通过 Windows Known Folder <c>FOLDERID_LocalAppDataLow</c> 定位，取不到时退回 <c>%USERPROFILE%\AppData\LocalLow</c>。</summary>
    public static string DefaultRoot => Path.Combine(GetLocalAppDataLowDir(), "Colossal Order", "Cities Skylines II");

    public static UserDataPaths CreateDefault() => new(DefaultRoot);

    private static string GetLocalAppDataLowDir()
    {
        if (OperatingSystem.IsWindows() && TryGetKnownFolderPath(s_folderIdLocalAppDataLow, out string? localLow))
            return localLow;

        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow");
    }

    private static bool TryGetKnownFolderPath(Guid folderId, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? path)
    {
        path = null;
        IntPtr ptr = IntPtr.Zero;
        try
        {
            if (SHGetKnownFolderPath(in folderId, 0, IntPtr.Zero, out ptr) == 0 && ptr != IntPtr.Zero)
            {
                string? resolved = Marshal.PtrToStringUni(ptr);
                if (!string.IsNullOrWhiteSpace(resolved))
                {
                    path = resolved;
                    return true;
                }
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // 非桌面 Windows 环境退回默认拼接
        }
        finally
        {
            if (ptr != IntPtr.Zero)
                Marshal.FreeCoTaskMem(ptr);
        }

        return false;
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(in Guid rfid, uint dwFlags, IntPtr hToken, out IntPtr ppszPath);

    public string Root { get; }

    /// <summary>MapExt 的设定文件 <c>ModsSettings/MapExtPDX/MapExtPDX.coc</c>。</summary>
    public string CocFile => Combine(StartupKeys.CocRelativePath);

    /// <summary>工具与 Mod 共用的数据目录 <c>ModsData/MapExt2</c>。</summary>
    public string ToolDataDir => Combine("ModsData/MapExt2");

    /// <summary>工具配置 <c>ModsData/MapExt2/MapExTools.json</c>：与 exe 位置无关，覆盖 exe 升级不丢配置。</summary>
    public string ToolConfigFile => Combine("ModsData/MapExt2/MapExTools.json");

    /// <summary>
    /// 设置备份的存放目录：<c>%LOCALAPPDATA%\MapExTools\SettingsBackups</c>。不放在游戏用户目录里，因为游戏会把其中的
    /// .zip 当成资产包读取，玩家清空该目录排查问题时备份也会跟着丢。用 <c>--user-data</c> 指向别处时改放那里的
    /// <c>.MapExTools</c>（游戏跳过点开头的目录），不与平时的备份混在一起。
    /// </summary>
    public string SettingsBackupDir { get; }

    public string LogsDir => Combine("Logs");

    public string MapExtLog => Combine("Logs/MapExtPDX.log");

    /// <summary>游戏 <c>SceneFlow</c> 日志器的输出：命令行、启动配置、读档流程（不进 Player.log）。</summary>
    public string SceneFlowLog => Combine("Logs/SceneFlow.log");

    public string PlayerLog => Combine("Player.log");

    public string PlayerPrevLog => Combine("Player-prev.log");

    public string SavesDir => Combine("Saves");

    public string MapsDir => Combine("Maps");

    public string HeightmapsDir => Combine("Heightmaps");

    /// <summary>本地 Mod 目录。工具的 exe 不能放在这里，否则会被游戏当作 Mod 扫描。</summary>
    public string ModsDir => Combine("Mods");

    /// <summary>Paradox Mods 官方 Cities: Skylines II 订阅与播放集管理页。</summary>
    public const string ParadoxModsSubscriptionsUrl = "https://mods.paradoxplaza.com/subscriptions/cities_skylines_2";

    /// <summary>PDX SDK 本地模组与 Playset 配置缓存目录 <c>.cache/Mods</c>。</summary>
    public string ModsCacheDir => Combine(".cache/Mods");

    /// <summary>PDX SDK 播放集配置 <c>.cache/Mods/playset_config.json</c>（读取播放集与模组列表；切换当前播放集或启用/禁用播放集内模组时会带 <c>.bak</c> 备份原子写入）。</summary>
    public string PlaysetConfigFile => Combine(".cache/Mods/playset_config.json");

    /// <summary>PDX SDK 播放集配置写锁 <c>.cache/Mods/playset_config_lock.json</c>（只读检查，不修改）。</summary>
    public string PlaysetConfigLockFile => Combine(".cache/Mods/playset_config_lock.json");

    /// <summary>PDX SDK 播放集云同步元数据（含商店后端数字 ID）<c>.cache/Mods/playset_sync.json</c>（只读）。</summary>
    public string PlaysetSyncFile => Combine(".cache/Mods/playset_sync.json");

    /// <summary>PDX SDK 订阅与本地源存储根路径配置 <c>.cache/Mods/mod_directory.json</c>（只读）。</summary>
    public string ModsDirectoryFile => Combine(".cache/Mods/mod_directory.json");

    /// <summary>PDX SDK 模组商店显示名与版本号缓存 <c>.cache/Mods/pdx_mods_cache.json</c>（只读）。</summary>
    public string PdxModsCacheFile => Combine(".cache/Mods/pdx_mods_cache.json");

    /// <summary>下次启动的一次性参数：游戏启动时读取后删除。</summary>
    public string RunOnceFile => Combine("runOnce.txt");

    /// <summary>Skyve 的游戏内 Mod 记下的游戏路径与平台，找游戏的第三顺位（只读）。</summary>
    public string SkyveFolderSettings => Combine("ModsSettings/Skyve/FolderSettings.json");

    private string Combine(string relative) =>
        Path.GetFullPath(Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar)));
}
