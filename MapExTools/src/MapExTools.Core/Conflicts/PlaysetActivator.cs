using System.Text.Json;
using MapExTools.Core.Game;
using MapExTools.Core.Paths;

namespace MapExTools.Core.Conflicts;

/// <summary>切换当前激活播放集的结果状态。</summary>
public enum PlaysetActivationStatus
{
    /// <summary>已成功切换激活播放集（在 <see cref="PlaysetActivator.Check"/> 中表示预检通过、可以写入）。</summary>
    Activated,

    /// <summary>目标播放集已经是当前激活项且本地保留状态正常，未写入文件。</summary>
    AlreadyActive,

    /// <summary>游戏正在运行，拒绝写入。</summary>
    GameRunning,

    /// <summary><c>playset_config_lock.json</c> 处于 5 分钟有效锁定期内或被外部程序独占占用。</summary>
    ConfigLocked,

    /// <summary><c>playset_config.json</c> 不存在。</summary>
    ConfigMissing,

    /// <summary><c>playset_config.json</c> 非合法 UTF-8 或 JSON 结构损坏。</summary>
    ConfigMalformed,

    /// <summary><c>playset_config.json</c> 的 <c>configVersion</c> 不是受支持的版本 1。</summary>
    UnsupportedConfigVersion,

    /// <summary>目标播放集在 <c>playset_config.json</c> 中不存在（或仅大小写不同的歧义项）。</summary>
    PlaysetNotFound,

    /// <summary>目标播放集 ID 不符合 PDX SDK 有效 ID 规则。</summary>
    InvalidPlaysetId,

    /// <summary>备份、写盘、原子替换或写后回读校验失败。</summary>
    WriteFailed,
}

/// <summary><see cref="PlaysetActivator"/> 预检或执行激活切换的结构化结果。</summary>
public sealed record PlaysetActivationResult(
    PlaysetActivationStatus Status,
    string? TargetPlaysetId = null,
    string? TargetPlaysetName = null,
    string? LockHolder = null,
    string? LockUpdatedAt = null,
    string? BackupPath = null,
    string? ErrorMessage = null)
{
    public bool IsSuccess => Status is PlaysetActivationStatus.Activated or PlaysetActivationStatus.AlreadyActive;
}

/// <summary>
/// 对齐 PDX SDK 2.5.0 规则的本地激活播放集切换器：
/// <list type="bullet">
/// <item>仅在游戏未运行且 <c>playset_config_lock.json</c> 未被其他程序锁定时允许写入；</item>
/// <item>仅改根级 <c>activePlaysetId</c>（写入目标项 <c>id</c> 原文）与目标项 <c>isOffdisk</c>（<c>true</c> 改 <c>false</c>），严禁改动 <c>modifiedAt</c>、<c>mods[]</c> 或 <c>playset_sync.json</c>；</item>
/// <item>复用 <see cref="PlaysetConfigFile"/> 按原文件 BOM 状态与 PDX SDK 紧凑无转义格式输出，写前复制 <c>.bak</c>，写 <c>.tmp</c> 回读校验后再原子替换并二次回读核对。</item>
/// </list>
/// </summary>
public static class PlaysetActivator
{
    public const int SupportedConfigVersion = PlaysetConfigFile.SupportedConfigVersion;

    /// <summary>游戏本体在 <c>PdxSdkPlatform.Initialize</c> 中注册的锁持有者名。</summary>
    public const string GameLockHolderName = PlaysetConfigFile.GameLockHolderName;

    /// <summary>PDX SDK <c>ModsLocalConfigurationService.LockTimeout</c>（5 分钟）。</summary>
    public static readonly TimeSpan LockTimeout = PlaysetConfigFile.LockTimeout;

    /// <summary>对齐 PDX SDK <c>PlaysetAndModExtensions.IsValidId</c>：非空白，且若可解析为整数则必须大于 0。</summary>
    public static bool IsValidSdkId(string? id) => PlaysetConfigFile.IsValidSdkId(id);

    /// <summary>
    /// 只读预检（护栏 ①–③）：检查游戏进程、写锁、<c>configVersion</c> 与目标项有效性，不写盘。
    /// <para>供 CLI 在写 <c>.coc</c> 前统一预检使用；严禁在 WPF UI 线程 <c>RefreshView()</c> 中同步调用。</para>
    /// </summary>
    public static PlaysetActivationResult Check(
        UserDataPaths paths,
        string? targetPlaysetId,
        Func<bool>? isGameRunning = null,
        DateTimeOffset? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        return ValidateOnly(paths, targetPlaysetId, isGameRunning ?? GameProcess.IsRunning, nowUtc ?? DateTimeOffset.UtcNow).Result;
    }

    /// <summary>在游戏关闭且无有效外部写锁时，原子切换 <c>playset_config.json</c> 的激活播放集。</summary>
    public static PlaysetActivationResult Activate(
        UserDataPaths paths,
        string? targetPlaysetId,
        Func<bool>? isGameRunning = null,
        DateTimeOffset? nowUtc = null) =>
        ActivateCore(paths, targetPlaysetId, isGameRunning ?? GameProcess.IsRunning, nowUtc ?? DateTimeOffset.UtcNow, replaceFile: null);

    internal static PlaysetActivationResult ActivateCore(
        UserDataPaths paths,
        string? targetPlaysetId,
        Func<bool> isGameRunning,
        DateTimeOffset nowUtc,
        Action<string, string>? replaceFile)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(isGameRunning);

        (PlaysetActivationResult preResult, LoadedPlaysetConfig? loaded) = ValidateOnly(paths, targetPlaysetId, isGameRunning, nowUtc);
        if (preResult.Status != PlaysetActivationStatus.Activated || loaded == null)
            return preResult;

        try
        {
            // 护栏 ④：最小写入——只改根级 activePlaysetId（目标项 id 原文）与目标项 isOffdisk（true -> false）
            loaded.Root["activePlaysetId"] = loaded.ExactTargetId;
            if (PlaysetConfigFile.TryGetBoolProperty(loaded.TargetNode, "isOffdisk", out bool isOffdisk) && isOffdisk)
            {
                loaded.TargetNode["isOffdisk"] = false;
            }
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            return new PlaysetActivationResult(
                PlaysetActivationStatus.ConfigMalformed,
                loaded.ExactTargetId,
                loaded.TargetName,
                ErrorMessage: ex.Message);
        }

        PlaysetConfigCommitResult commit = PlaysetConfigFile.Commit(
            loaded,
            isGameRunning,
            root => VerifyActivatedRoot(root, loaded.ExactTargetId, loaded.PlaysetCount),
            replaceFile);

        return commit.Failure switch
        {
            PlaysetConfigFailureKind.None => new PlaysetActivationResult(
                PlaysetActivationStatus.Activated,
                loaded.ExactTargetId,
                loaded.TargetName,
                BackupPath: commit.BackupPath),
            PlaysetConfigFailureKind.GameRunning => new PlaysetActivationResult(
                PlaysetActivationStatus.GameRunning,
                loaded.ExactTargetId,
                loaded.TargetName),
            PlaysetConfigFailureKind.ConfigMalformed => new PlaysetActivationResult(
                PlaysetActivationStatus.ConfigMalformed,
                loaded.ExactTargetId,
                loaded.TargetName,
                ErrorMessage: commit.ErrorMessage),
            _ => new PlaysetActivationResult(
                PlaysetActivationStatus.WriteFailed,
                loaded.ExactTargetId,
                loaded.TargetName,
                BackupPath: commit.BackupPath,
                ErrorMessage: commit.ErrorMessage),
        };
    }

    private static (PlaysetActivationResult Result, LoadedPlaysetConfig? Loaded) ValidateOnly(
        UserDataPaths paths,
        string? targetPlaysetId,
        Func<bool> isGameRunning,
        DateTimeOffset nowUtc)
    {
        PlaysetConfigLoadResult load = PlaysetConfigFile.LoadForPlayset(paths, targetPlaysetId, isGameRunning, nowUtc);
        if (load.Failure != PlaysetConfigFailureKind.None || load.Loaded == null)
        {
            return (MapLoadFailure(load), null);
        }

        LoadedPlaysetConfig loaded = load.Loaded;
        // 目标已是激活项（区分大小写一致）且 isOffdisk 不为 true 时不写盘
        bool isAlreadyActive = string.Equals(loaded.ActivePlaysetId, loaded.ExactTargetId, StringComparison.Ordinal);
        bool isTargetOffdisk = PlaysetConfigFile.TryGetBoolProperty(loaded.TargetNode, "isOffdisk", out bool offBool) && offBool;
        if (isAlreadyActive && !isTargetOffdisk)
        {
            return (new PlaysetActivationResult(PlaysetActivationStatus.AlreadyActive, loaded.ExactTargetId, loaded.TargetName), null);
        }

        return (new PlaysetActivationResult(PlaysetActivationStatus.Activated, loaded.ExactTargetId, loaded.TargetName), loaded);
    }

    private static PlaysetActivationResult MapLoadFailure(PlaysetConfigLoadResult load) => load.Failure switch
    {
        PlaysetConfigFailureKind.GameRunning => new PlaysetActivationResult(PlaysetActivationStatus.GameRunning, load.RequestedPlaysetId),
        PlaysetConfigFailureKind.InvalidPlaysetId => new PlaysetActivationResult(PlaysetActivationStatus.InvalidPlaysetId, load.RequestedPlaysetId),
        PlaysetConfigFailureKind.ConfigLocked => new PlaysetActivationResult(
            PlaysetActivationStatus.ConfigLocked,
            LockHolder: load.LockHolder,
            LockUpdatedAt: load.LockUpdatedAt,
            ErrorMessage: load.ErrorMessage),
        PlaysetConfigFailureKind.ConfigMissing => new PlaysetActivationResult(PlaysetActivationStatus.ConfigMissing, load.RequestedPlaysetId),
        PlaysetConfigFailureKind.ConfigMalformed => new PlaysetActivationResult(PlaysetActivationStatus.ConfigMalformed, load.RequestedPlaysetId, ErrorMessage: load.ErrorMessage),
        PlaysetConfigFailureKind.UnsupportedConfigVersion => new PlaysetActivationResult(PlaysetActivationStatus.UnsupportedConfigVersion, load.RequestedPlaysetId),
        PlaysetConfigFailureKind.PlaysetNotFound => new PlaysetActivationResult(PlaysetActivationStatus.PlaysetNotFound, load.RequestedPlaysetId),
        _ => new PlaysetActivationResult(PlaysetActivationStatus.WriteFailed, load.RequestedPlaysetId, ErrorMessage: load.ErrorMessage),
    };

    private static void VerifyActivatedRoot(JsonElement root, string expectedActiveId, int expectedPlaysetCount)
    {
        string? actualActive = root.TryGetProperty("activePlaysetId", out JsonElement activeEl) && activeEl.ValueKind == JsonValueKind.String
            ? activeEl.GetString()
            : null;
        if (!string.Equals(actualActive, expectedActiveId, StringComparison.Ordinal))
            throw new InvalidDataException($"Verification failed: activePlaysetId expected '{expectedActiveId}', got '{actualActive}'.");

        if (!root.TryGetProperty("playsets", out JsonElement playsetsEl) ||
            playsetsEl.ValueKind != JsonValueKind.Array ||
            playsetsEl.GetArrayLength() != expectedPlaysetCount)
        {
            throw new InvalidDataException("Verification failed: playsets array count mismatch.");
        }
    }
}
