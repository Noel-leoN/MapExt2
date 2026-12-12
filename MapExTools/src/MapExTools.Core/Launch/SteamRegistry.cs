using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security;
using Microsoft.Win32;

namespace MapExTools.Core.Launch;

/// <summary>本机 Steam 客户端的运行与登录状态。</summary>
public enum SteamClientState
{
    /// <summary>未检测到 <c>steam.exe</c> 进程。</summary>
    NotRunning,

    /// <summary><c>steam.exe</c> 正在运行，但尚未检测到已登录的用户会话（可能仍在启动、更新或等待登录）。</summary>
    StartingOrLoggedOut,

    /// <summary><c>steam.exe</c> 正在运行，且 <c>ActiveProcess</c> 指向存活进程并有非 0 的 <c>ActiveUser</c>。</summary>
    Ready,
}

/// <summary>从注册表找 Steam 目录，以及检查 Steam 是否在运行及登录就绪。</summary>
[SupportedOSPlatform("windows")]
public static class SteamRegistry
{
    private const string ActiveProcessSubKey = @"Software\Valve\Steam\ActiveProcess";

    /// <summary>
    /// 候选的 Steam 目录，按优先级：当前用户的 <c>HKCU\Software\Valve\Steam\SteamPath</c>（与 Skyve 相同，
    /// 值是全小写加正斜杠），再是安装程序写的 <c>HKLM\SOFTWARE\WOW6432Node\Valve\Steam\InstallPath</c>。
    /// </summary>
    public static IReadOnlyList<string> GetSteamDirCandidates()
    {
        var dirs = new List<string>();
        Add(dirs, Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath");
        Add(dirs, Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath");
        return dirs;
    }

    /// <summary>Steam 客户端（<c>steam.exe</c>）是否在运行。直启 Steam 版游戏时它必须在后台。</summary>
    public static bool IsSteamRunning()
    {
        Process[] processes = Process.GetProcessesByName("steam");
        try
        {
            return processes.Length > 0;
        }
        finally
        {
            foreach (Process p in processes)
                p.Dispose();
        }
    }

    /// <summary>
    /// 检查 Steam 运行与登录就绪状态：先核对存活的 <c>steam.exe</c> 进程，再对照
    /// <c>HKCU\Software\Valve\Steam\ActiveProcess</c> 的 <c>pid</c> 与 <c>ActiveUser</c> 判定是否已完成登录。
    /// 仅用于非阻断提示，不影响离线模式玩家直启。
    /// </summary>
    public static SteamClientState GetSteamState()
    {
        Process[] processes = Process.GetProcessesByName("steam");
        var pids = new HashSet<int>();
        bool hasProcess;
        try
        {
            hasProcess = processes.Length > 0;
            foreach (Process p in processes)
            {
                try
                {
                    pids.Add(p.Id);
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
                {
                    // 进程在采样间隙退出或无权读取 PID 时跳过，仍保留 hasProcess = true
                }
            }
        }
        finally
        {
            foreach (Process p in processes)
                p.Dispose();
        }

        if (!hasProcess)
            return SteamClientState.NotRunning;
        if (pids.Count == 0)
            return SteamClientState.StartingOrLoggedOut;

        ReadActiveProcess(out object? activePid, out object? activeUser);
        return EvaluateActiveProcess(pids, activePid, activeUser);
    }

    /// <summary>根据当前存活的 <c>steam</c> 进程 PID 与注册表 <c>ActiveProcess</c> 键值计算状态（纯逻辑，便于单元测试）。</summary>
    internal static SteamClientState EvaluateActiveProcess(
        IReadOnlyCollection<int> runningSteamPids,
        object? activePidValue,
        object? activeUserValue)
    {
        ArgumentNullException.ThrowIfNull(runningSteamPids);

        if (runningSteamPids.Count == 0)
            return SteamClientState.NotRunning;

        if (TryReadDword(activePidValue, out uint activePid)
            && activePid != 0
            && runningSteamPids.Contains(unchecked((int)activePid))
            && TryReadDword(activeUserValue, out uint activeUser)
            && activeUser != 0)
        {
            return SteamClientState.Ready;
        }

        return SteamClientState.StartingOrLoggedOut;
    }

    /// <summary>
    /// 读取 <c>REG_DWORD</c> 为无符号 32 位整数：.NET 将 <c>REG_DWORD</c> 装箱为有符号 <see cref="int"/>，
    /// 高位 Steam3 AccountID 可能表现为负数，须按位还原为 <see cref="uint"/> 判非 0。
    /// </summary>
    internal static bool TryReadDword(object? value, out uint result)
    {
        switch (value)
        {
            case int i:
                result = unchecked((uint)i);
                return true;
            case uint u:
                result = u;
                return true;
            case long l when l is >= int.MinValue and <= uint.MaxValue:
                result = unchecked((uint)l);
                return true;
            default:
                result = 0;
                return false;
        }
    }

    private static void ReadActiveProcess(out object? activePid, out object? activeUser)
    {
        activePid = null;
        activeUser = null;
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(ActiveProcessSubKey);
            if (key == null)
                return;
            activePid = key.GetValue("pid");
            activeUser = key.GetValue("ActiveUser");
        }
        catch (Exception ex) when (ex is SecurityException or IOException or UnauthorizedAccessException)
        {
            // 读不了注册表时按未就绪提示处理，不阻断启动
        }
    }

    private static void Add(List<string> dirs, RegistryKey hive, string subKey, string name)
    {
        try
        {
            using RegistryKey? key = hive.OpenSubKey(subKey);
            if (key?.GetValue(name) is string value && !string.IsNullOrWhiteSpace(value))
                dirs.Add(value);
        }
        catch (Exception ex) when (ex is SecurityException or IOException or UnauthorizedAccessException)
        {
            // 读不了就跳过，按下一个来源找
        }
    }
}
