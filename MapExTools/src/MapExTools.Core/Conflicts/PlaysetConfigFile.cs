using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using MapExTools.Core.Paths;

namespace MapExTools.Core.Conflicts;

/// <summary><see cref="PlaysetConfigFile"/> 读取、校验或提交 <c>playset_config.json</c> 时的统一失败分类。</summary>
internal enum PlaysetConfigFailureKind
{
    None,
    GameRunning,
    InvalidPlaysetId,
    ConfigLocked,
    ConfigMissing,
    ConfigMalformed,
    UnsupportedConfigVersion,
    PlaysetNotFound,
    WriteFailed,
}

/// <summary>成功通过前置护栏（W1）并定位到目标播放集的配置文档快照。</summary>
internal sealed record LoadedPlaysetConfig(
    string ConfigPath,
    JsonObject Root,
    JsonObject TargetNode,
    string ExactTargetId,
    string TargetName,
    bool HasBom,
    int PlaysetCount,
    string? ActivePlaysetId);

/// <summary><see cref="PlaysetConfigFile.LoadForPlayset"/> 的返回结果。</summary>
internal sealed record PlaysetConfigLoadResult(
    PlaysetConfigFailureKind Failure,
    LoadedPlaysetConfig? Loaded = null,
    string? RequestedPlaysetId = null,
    string? LockHolder = null,
    string? LockUpdatedAt = null,
    string? ErrorMessage = null);

/// <summary><see cref="PlaysetConfigFile.Commit"/> 的返回结果。</summary>
internal sealed record PlaysetConfigCommitResult(
    PlaysetConfigFailureKind Failure,
    string? BackupPath = null,
    string? ErrorMessage = null);

/// <summary>
/// <c>playset_config.json</c> 共用写入管线（供 <see cref="PlaysetActivator"/> 与 <see cref="PlaysetModToggler"/> 复用）：
/// <list type="number">
/// <item>加载与校验：游戏进程、写锁（PDX SDK 5 分钟规则，游戏自身残留锁放行）、BOM 与严格 UTF-8、<c>configVersion == 1</c>、目标播放集定位；</item>
/// <item>提交与核对：落盘前复查游戏进程、覆盖复制 <c>.bak</c>、写紧凑无转义 <c>.tmp</c> 并执行核对委托、原子替换后再次读盘核对、<c>finally</c> 清理 <c>.tmp</c>。</item>
/// </list>
/// </summary>
internal static class PlaysetConfigFile
{
    public const int SupportedConfigVersion = 1;

    /// <summary>游戏本体在 <c>PdxSdkPlatform.Initialize</c> 中注册的锁持有者名。</summary>
    public const string GameLockHolderName = "Cities: Skylines II";

    /// <summary>PDX SDK <c>ModsLocalConfigurationService.LockTimeout</c>（5 分钟）。</summary>
    public static readonly TimeSpan LockTimeout = TimeSpan.FromMinutes(5);

    private static readonly UTF8Encoding s_strictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static readonly JsonSerializerOptions s_compactJsonOptions = new()
    {
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>对齐 PDX SDK <c>PlaysetAndModExtensions.IsValidId</c>：非空白，且若可解析为整数则必须大于 0。</summary>
    public static bool IsValidSdkId(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return false;
        if (int.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out int numeric))
            return numeric > 0;
        return true;
    }

    /// <summary>执行 W1 前置护栏并定位目标播放集（只读，不修改磁盘）。</summary>
    public static PlaysetConfigLoadResult LoadForPlayset(
        UserDataPaths paths,
        string? targetPlaysetId,
        Func<bool> isGameRunning,
        DateTimeOffset nowUtc)
    {
        // 护栏 ①：游戏进程在运行
        if (isGameRunning())
            return new PlaysetConfigLoadResult(PlaysetConfigFailureKind.GameRunning, RequestedPlaysetId: targetPlaysetId);

        string? requested = string.IsNullOrWhiteSpace(targetPlaysetId) ? null : targetPlaysetId.Trim();
        if (requested == null || !IsValidSdkId(requested))
            return new PlaysetConfigLoadResult(PlaysetConfigFailureKind.InvalidPlaysetId, RequestedPlaysetId: targetPlaysetId);

        // 护栏 ②：写锁判定（对齐 PDX SDK 2.5.0）
        if (CheckLock(paths.PlaysetConfigLockFile, nowUtc) is { } locked)
            return locked;

        // 护栏 ③：读取、严格 UTF-8 校验、configVersion == 1 与目标项定位
        string configPath = paths.PlaysetConfigFile;
        if (!File.Exists(configPath))
            return new PlaysetConfigLoadResult(PlaysetConfigFailureKind.ConfigMissing, RequestedPlaysetId: requested);

        byte[] rawBytes;
        try
        {
            using Stream fs = PlaysetModScanner.OpenSharedRead(configPath);
            using var ms = new MemoryStream();
            fs.CopyTo(ms);
            rawBytes = ms.ToArray();
        }
        catch (FileNotFoundException)
        {
            return new PlaysetConfigLoadResult(PlaysetConfigFailureKind.ConfigMissing, RequestedPlaysetId: requested);
        }
        catch (DirectoryNotFoundException)
        {
            return new PlaysetConfigLoadResult(PlaysetConfigFailureKind.ConfigMissing, RequestedPlaysetId: requested);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new PlaysetConfigLoadResult(PlaysetConfigFailureKind.WriteFailed, RequestedPlaysetId: requested, ErrorMessage: ex.Message);
        }

        bool hasBom = rawBytes.AsSpan().StartsWith(Encoding.UTF8.Preamble);
        int offset = hasBom ? Encoding.UTF8.Preamble.Length : 0;
        string text;
        try
        {
            text = s_strictUtf8.GetString(rawBytes, offset, rawBytes.Length - offset);
        }
        catch (DecoderFallbackException ex)
        {
            return new PlaysetConfigLoadResult(PlaysetConfigFailureKind.ConfigMalformed, RequestedPlaysetId: requested, ErrorMessage: ex.Message);
        }

        try
        {
            JsonNode? parsedNode = JsonNode.Parse(text);
            if (parsedNode is not JsonObject root)
            {
                return new PlaysetConfigLoadResult(
                    PlaysetConfigFailureKind.ConfigMalformed,
                    RequestedPlaysetId: requested,
                    ErrorMessage: "playset_config.json root is not a JSON object.");
            }

            if (!TryGetIntegerProperty(root, "configVersion", out int configVersion) || configVersion != SupportedConfigVersion)
            {
                return new PlaysetConfigLoadResult(PlaysetConfigFailureKind.UnsupportedConfigVersion, RequestedPlaysetId: requested);
            }

            if (root["playsets"] is not JsonArray playsets)
            {
                return new PlaysetConfigLoadResult(
                    PlaysetConfigFailureKind.ConfigMalformed,
                    RequestedPlaysetId: requested,
                    ErrorMessage: "playset_config.json is missing a valid playsets array.");
            }

            // 先按区分大小写精确匹配，找不到再按不区分大小写唯一匹配
            JsonObject? exactMatch = null;
            string? exactMatchId = null;
            var ciMatches = new List<(JsonObject Node, string RawId)>();

            foreach (JsonNode? item in playsets)
            {
                if (item is not JsonObject psObj || !TryGetStringProperty(psObj, "id", out string? rawId) || string.IsNullOrEmpty(rawId))
                    continue;

                if (string.Equals(rawId, requested, StringComparison.Ordinal))
                {
                    exactMatch = psObj;
                    exactMatchId = rawId;
                    break;
                }

                if (string.Equals(rawId, requested, StringComparison.OrdinalIgnoreCase))
                {
                    ciMatches.Add((psObj, rawId));
                }
            }

            JsonObject? targetNode = exactMatch ?? (ciMatches.Count == 1 ? ciMatches[0].Node : null);
            string? exactId = exactMatchId ?? (ciMatches.Count == 1 ? ciMatches[0].RawId : null);

            if (targetNode == null || exactId == null)
                return new PlaysetConfigLoadResult(PlaysetConfigFailureKind.PlaysetNotFound, RequestedPlaysetId: requested);

            if (!IsValidSdkId(exactId))
                return new PlaysetConfigLoadResult(PlaysetConfigFailureKind.InvalidPlaysetId, RequestedPlaysetId: exactId);

            string targetName = ExtractPlaysetName(targetNode, exactId);
            TryGetStringProperty(root, "activePlaysetId", out string? activeId);

            var loaded = new LoadedPlaysetConfig(
                configPath,
                root,
                targetNode,
                exactId,
                targetName,
                hasBom,
                playsets.Count,
                activeId);
            return new PlaysetConfigLoadResult(PlaysetConfigFailureKind.None, Loaded: loaded, RequestedPlaysetId: exactId);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            return new PlaysetConfigLoadResult(PlaysetConfigFailureKind.ConfigMalformed, RequestedPlaysetId: requested, ErrorMessage: ex.Message);
        }
    }

    /// <summary>
    /// 序列化并原子落盘已修改的 <see cref="LoadedPlaysetConfig.Root"/>：
    /// 复查游戏进程 → 复制 <c>.bak</c> → 写 <c>.tmp</c> → 核对 → 原子替换 → 终检 → 清理 <c>.tmp</c>。
    /// </summary>
    public static PlaysetConfigCommitResult Commit(
        LoadedPlaysetConfig loaded,
        Func<bool> isGameRunning,
        Action<JsonElement> verifyRoot,
        Action<string, string>? replaceFile)
    {
        string serialized;
        try
        {
            serialized = loaded.Root.ToJsonString(s_compactJsonOptions);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            return new PlaysetConfigCommitResult(PlaysetConfigFailureKind.ConfigMalformed, ErrorMessage: ex.Message);
        }

        // 落盘前复查游戏进程，堵住读取与写盘之间的启动竞态
        if (isGameRunning())
            return new PlaysetConfigCommitResult(PlaysetConfigFailureKind.GameRunning);

        string configPath = loaded.ConfigPath;
        string backupPath = configPath + ".bak";
        string tempPath = configPath + ".tmp";
        var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: loaded.HasBom);

        try
        {
            File.Copy(configPath, backupPath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new PlaysetConfigCommitResult(PlaysetConfigFailureKind.WriteFailed, ErrorMessage: ex.Message);
        }

        try
        {
            File.WriteAllText(tempPath, serialized, encoding);
            VerifyFileOnDisk(tempPath, verifyRoot);

            if (replaceFile != null)
                replaceFile(tempPath, configPath);
            else
                File.Move(tempPath, configPath, overwrite: true);

            VerifyFileOnDisk(configPath, verifyRoot);
            return new PlaysetConfigCommitResult(PlaysetConfigFailureKind.None, BackupPath: backupPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            return new PlaysetConfigCommitResult(PlaysetConfigFailureKind.WriteFailed, BackupPath: backupPath, ErrorMessage: ex.Message);
        }
        finally
        {
            TryDeleteQuietly(tempPath);
        }
    }

    public static bool TryGetStringProperty(JsonObject obj, string propName, out string? value)
    {
        value = null;
        if (!obj.TryGetPropertyValue(propName, out JsonNode? node) || node is not JsonValue jv)
            return false;

        if (jv.TryGetValue(out string? s))
        {
            value = s;
            return true;
        }

        if (jv.TryGetValue(out long n))
        {
            value = n.ToString(CultureInfo.InvariantCulture);
            return true;
        }

        return false;
    }

    public static bool TryGetBoolProperty(JsonObject obj, string propName, out bool value)
    {
        value = false;
        return obj.TryGetPropertyValue(propName, out JsonNode? node) &&
               node is JsonValue jv &&
               jv.TryGetValue(out value);
    }

    public static string? GetOptionalElementString(JsonElement obj, string propName)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(propName, out JsonElement prop))
            return null;

        return prop.ValueKind switch
        {
            JsonValueKind.String => prop.GetString(),
            JsonValueKind.Number => prop.GetRawText(),
            _ => null,
        };
    }

    private static PlaysetConfigLoadResult? CheckLock(string lockPath, DateTimeOffset nowUtc)
    {
        if (!File.Exists(lockPath))
            return null;

        byte[] lockBytes;
        try
        {
            using Stream fs = PlaysetModScanner.OpenSharedRead(lockPath);
            using var ms = new MemoryStream();
            fs.CopyTo(ms);
            lockBytes = ms.ToArray();
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 锁文件正被外部程序独占占用，保守按被锁拒绝
            return new PlaysetConfigLoadResult(
                PlaysetConfigFailureKind.ConfigLocked,
                ErrorMessage: ex.Message);
        }

        try
        {
            ReadOnlyMemory<byte> jsonBytes = lockBytes.AsSpan().StartsWith(Encoding.UTF8.Preamble)
                ? lockBytes.AsMemory(Encoding.UTF8.Preamble.Length)
                : lockBytes;
            using JsonDocument doc = JsonDocument.Parse(jsonBytes);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return null;

            // 对齐 SDK ModConfigurationMapper.ParseConfigLock：configVersion <= 0 或缺失视为无效锁（未锁）
            if (!root.TryGetProperty("configVersion", out JsonElement verEl) ||
                verEl.ValueKind != JsonValueKind.Number ||
                !verEl.TryGetInt32(out int lockVer) ||
                lockVer <= 0)
            {
                return null;
            }

            string? lockHolder = root.TryGetProperty("lockHolder", out JsonElement holderEl) && holderEl.ValueKind == JsonValueKind.String
                ? holderEl.GetString()
                : null;

            // 护栏 ① 已确认游戏未在运行；持有者为游戏本体（崩溃残留锁）按 SDK "自己的锁" 放行
            if (string.Equals(lockHolder, GameLockHolderName, StringComparison.Ordinal))
                return null;

            string? updatedRaw = root.TryGetProperty("updatedAt", out JsonElement updEl) && updEl.ValueKind == JsonValueKind.String
                ? updEl.GetString()
                : null;
            if (string.IsNullOrWhiteSpace(updatedRaw) ||
                !DateTimeOffset.TryParse(updatedRaw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out DateTimeOffset updatedAt))
            {
                return null;
            }

            // 距今不足 5 分钟（含 updatedAt 晚于当前时间的负差值）视为锁定中
            TimeSpan elapsed = nowUtc - updatedAt.ToUniversalTime();
            if (elapsed < LockTimeout)
            {
                return new PlaysetConfigLoadResult(
                    PlaysetConfigFailureKind.ConfigLocked,
                    LockHolder: string.IsNullOrWhiteSpace(lockHolder) ? null : lockHolder.Trim(),
                    LockUpdatedAt: updatedRaw.Trim());
            }

            return null;
        }
        catch (JsonException)
        {
            // 锁文件损坏无法解析按 SDK 行为视为未锁
            return null;
        }
    }

    private static void VerifyFileOnDisk(string path, Action<JsonElement> verifyRoot)
    {
        using Stream fs = PlaysetModScanner.OpenSharedRead(path);
        using JsonDocument doc = JsonDocument.Parse(fs);
        JsonElement root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Written playset_config.json root is not a JSON object.");

        verifyRoot(root);
    }

    private static string ExtractPlaysetName(JsonObject playsetNode, string fallbackId)
    {
        if (playsetNode["presentation"] is JsonObject pres &&
            TryGetStringProperty(pres, "name", out string? name) &&
            !string.IsNullOrWhiteSpace(name))
        {
            return name.Trim();
        }

        return fallbackId;
    }

    private static bool TryGetIntegerProperty(JsonObject obj, string propName, out int value)
    {
        value = 0;
        if (!obj.TryGetPropertyValue(propName, out JsonNode? node) || node is not JsonValue jv)
            return false;

        return jv.TryGetValue(out value);
    }

    private static void TryDeleteQuietly(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 清理临时文件失败不掩盖主错误
        }
    }
}
