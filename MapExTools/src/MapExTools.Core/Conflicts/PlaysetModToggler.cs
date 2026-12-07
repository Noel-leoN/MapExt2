using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using MapExTools.Core.Game;
using MapExTools.Core.Paths;

namespace MapExTools.Core.Conflicts;

/// <summary>批量启用/禁用播放集内模组的结果状态。</summary>
public enum ModToggleStatus
{
    /// <summary>已成功写入（在 <see cref="PlaysetModToggler.Check"/> 中表示预检通过且存在待改条目）。</summary>
    Applied,

    /// <summary>所有请求条目均已处于目标状态（或请求为空），未写入文件。</summary>
    NoChange,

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

    /// <summary>请求中有至少一个模组不在目标播放集的 <c>mods[]</c> 中（或来源不受支持），整批拒绝。</summary>
    ModNotInPlayset,

    /// <summary>备份、写盘、原子替换或写后回读校验失败。</summary>
    WriteFailed,
}

/// <summary>单个模组的启用/禁用请求（仅支持 <c>pdx_mods</c> 与 <c>local</c> 来源）。</summary>
public sealed record ModToggleRequest(string Source, string SourceId, bool Enable);

/// <summary>单条实际发生状态变更（或待变更）的模组记录。</summary>
public sealed record ModToggleChange(
    string Source,
    string SourceId,
    bool PreviousEnabled,
    bool NewEnabled,
    int AffectedEntryCount)
{
    public string PackageKey => $"{Source}:{SourceId}";
}

/// <summary><see cref="PlaysetModToggler"/> 预检或写入的结构化结果。</summary>
public sealed record ModToggleResult(
    ModToggleStatus Status,
    string? TargetPlaysetId = null,
    string? TargetPlaysetName = null,
    bool IsSubscribed = false,
    PlaysetSyncKind SyncKind = PlaysetSyncKind.LocalOnly,
    IReadOnlyList<ModToggleChange>? AppliedChanges = null,
    IReadOnlyList<PlaysetModRef>? MissingMods = null,
    string? WrittenModifiedAt = null,
    string? BackupPath = null,
    string? LockHolder = null,
    string? LockUpdatedAt = null,
    string? ErrorMessage = null)
{
    public bool IsSuccess => Status is ModToggleStatus.Applied or ModToggleStatus.NoChange;

    public IReadOnlyList<ModToggleChange> EffectiveAppliedChanges => AppliedChanges ?? [];

    public IReadOnlyList<PlaysetModRef> EffectiveMissingMods => MissingMods ?? [];
}

/// <summary>
/// 对齐 PDX SDK 2.5.0 同步规则的播放集模组启停写入器（D2 方案 A，规则 W1–W10）：
/// <list type="bullet">
/// <item>与 <see cref="PlaysetActivator"/> 共用 <see cref="PlaysetConfigFile"/> 前置护栏、备份与原子替换；</item>
/// <item>仅改匹配条目的 <c>isEnabled</c>（同模组重复条目一并修改），任一请求缺失则整批拒绝；</item>
/// <item>非订阅播放集且改到 <c>pdx_mods</c> 条目时，推后 <c>modifiedAt = max(nowUtc, lastSyncedAt + 10s)</c>（格式 <c>yyyy-MM-ddTHH:mm:ss.fffZ</c>）并写 <c>modifiedWith = "MapExTools"</c>；订阅播放集与纯 <c>local</c> 改动不碰时间戳；</item>
/// <item>严禁修改 <c>playset_sync.json</c>、<c>playset_config_lock.json</c> 或模组目录。</item>
/// </list>
/// </summary>
public static class PlaysetModToggler
{
    /// <summary>写入 <c>modifiedWith</c> 的工具标识（PDX SDK 只写不读，便于排障溯源）。</summary>
    public const string ModifiedWithValue = "MapExTools";

    /// <summary>推后 <c>modifiedAt</c> 相对 <c>lastSyncedAt</c> 的最小余量（10 秒 &gt; SDK 5 秒容差）。</summary>
    public static readonly TimeSpan ModifiedAtLeadMargin = TimeSpan.FromSeconds(10);

    /// <summary>只读预检（W1–W2 与 W8）：不写盘，供 CLI 在修改 <c>.coc</c> 前统一校验。</summary>
    public static ModToggleResult Check(
        UserDataPaths paths,
        string? targetPlaysetId,
        IReadOnlyList<ModToggleRequest> changes,
        Func<bool>? isGameRunning = null,
        DateTimeOffset? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(changes);
        return ValidateOnly(paths, targetPlaysetId, changes, isGameRunning ?? GameProcess.IsRunning, nowUtc ?? DateTimeOffset.UtcNow).Result;
    }

    /// <summary>按 W1–W10 批量启用或禁用目标播放集中的模组。</summary>
    public static ModToggleResult Apply(
        UserDataPaths paths,
        string? targetPlaysetId,
        IReadOnlyList<ModToggleRequest> changes,
        Func<bool>? isGameRunning = null,
        DateTimeOffset? nowUtc = null) =>
        ApplyCore(paths, targetPlaysetId, changes, isGameRunning ?? GameProcess.IsRunning, nowUtc ?? DateTimeOffset.UtcNow, replaceFile: null);

    internal static ModToggleResult ApplyCore(
        UserDataPaths paths,
        string? targetPlaysetId,
        IReadOnlyList<ModToggleRequest> changes,
        Func<bool> isGameRunning,
        DateTimeOffset nowUtc,
        Action<string, string>? replaceFile)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentNullException.ThrowIfNull(isGameRunning);

        ValidatedTogglePlan plan = ValidateOnly(paths, targetPlaysetId, changes, isGameRunning, nowUtc);
        if (plan.Result.Status != ModToggleStatus.Applied || plan.Loaded == null)
            return plan.Result;

        LoadedPlaysetConfig loaded = plan.Loaded;
        string? writtenModifiedAt = null;
        try
        {
            foreach (PlannedModMutation mutation in plan.Mutations)
            {
                foreach (JsonObject entry in mutation.EntriesToUpdate)
                {
                    entry["isEnabled"] = mutation.NewEnabled;
                }
            }

            // W4 / W5 / W6：仅非订阅播放集且本批实际改到 pdx_mods 条目时推后 modifiedAt 并写 modifiedWith
            bool touchedPdxMod = plan.AppliedChanges.Any(c => c.Source == PlaysetModRef.PdxModsSource);
            if (!plan.IsSubscribed && touchedPdxMod)
            {
                DateTimeOffset targetTime = nowUtc.ToUniversalTime();
                if (plan.LastSyncedAtUtc is { } lastSynced)
                {
                    DateTimeOffset minAfterSync = lastSynced + ModifiedAtLeadMargin;
                    if (minAfterSync > targetTime)
                        targetTime = minAfterSync;
                }

                writtenModifiedAt = targetTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
                loaded.TargetNode["modifiedAt"] = writtenModifiedAt;
                loaded.TargetNode["modifiedWith"] = ModifiedWithValue;
            }
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            return new ModToggleResult(
                ModToggleStatus.ConfigMalformed,
                loaded.ExactTargetId,
                loaded.TargetName,
                plan.IsSubscribed,
                plan.SyncKind,
                ErrorMessage: ex.Message);
        }

        PlaysetConfigCommitResult commit = PlaysetConfigFile.Commit(
            loaded,
            isGameRunning,
            root => VerifyToggledRoot(
                root,
                loaded.ActivePlaysetId,
                loaded.PlaysetCount,
                loaded.ExactTargetId,
                plan.AppliedChanges,
                writtenModifiedAt),
            replaceFile);

        return commit.Failure switch
        {
            PlaysetConfigFailureKind.None => new ModToggleResult(
                ModToggleStatus.Applied,
                loaded.ExactTargetId,
                loaded.TargetName,
                plan.IsSubscribed,
                plan.SyncKind,
                AppliedChanges: plan.AppliedChanges,
                WrittenModifiedAt: writtenModifiedAt,
                BackupPath: commit.BackupPath),
            PlaysetConfigFailureKind.GameRunning => new ModToggleResult(
                ModToggleStatus.GameRunning,
                loaded.ExactTargetId,
                loaded.TargetName,
                plan.IsSubscribed,
                plan.SyncKind),
            PlaysetConfigFailureKind.ConfigMalformed => new ModToggleResult(
                ModToggleStatus.ConfigMalformed,
                loaded.ExactTargetId,
                loaded.TargetName,
                plan.IsSubscribed,
                plan.SyncKind,
                ErrorMessage: commit.ErrorMessage),
            _ => new ModToggleResult(
                ModToggleStatus.WriteFailed,
                loaded.ExactTargetId,
                loaded.TargetName,
                plan.IsSubscribed,
                plan.SyncKind,
                BackupPath: commit.BackupPath,
                ErrorMessage: commit.ErrorMessage),
        };
    }

    private sealed record PlannedModMutation(
        List<JsonObject> EntriesToUpdate,
        bool NewEnabled);

    private sealed record ValidatedTogglePlan(
        ModToggleResult Result,
        LoadedPlaysetConfig? Loaded = null,
        bool IsSubscribed = false,
        PlaysetSyncKind SyncKind = PlaysetSyncKind.LocalOnly,
        DateTimeOffset? LastSyncedAtUtc = null,
        IReadOnlyList<ModToggleChange>? AppliedChangesRaw = null,
        IReadOnlyList<PlannedModMutation>? MutationsRaw = null)
    {
        public IReadOnlyList<ModToggleChange> AppliedChanges => AppliedChangesRaw ?? [];
        public IReadOnlyList<PlannedModMutation> Mutations => MutationsRaw ?? [];
    }

    private static ValidatedTogglePlan ValidateOnly(
        UserDataPaths paths,
        string? targetPlaysetId,
        IReadOnlyList<ModToggleRequest> rawChanges,
        Func<bool> isGameRunning,
        DateTimeOffset nowUtc)
    {
        // 规范化并校验重复请求不自相矛盾（同 source + sourceId 给出不同 Enable 属于调用方错误）
        List<(PlaysetModRef Ref, bool Enable, bool ValidSource)> normalized = NormalizeRequests(rawChanges);

        PlaysetConfigLoadResult load = PlaysetConfigFile.LoadForPlayset(paths, targetPlaysetId, isGameRunning, nowUtc);
        if (load.Failure != PlaysetConfigFailureKind.None || load.Loaded == null)
        {
            return new ValidatedTogglePlan(MapLoadFailure(load));
        }

        LoadedPlaysetConfig loaded = load.Loaded;

        // 写入/预检时每次重新读取 playset_sync.json，不依赖扫描快照（Phase 1.2）
        Dictionary<string, PlaysetModScanner.PlaysetSyncInfo> syncInfos = PlaysetModScanner.ReadPlaysetSyncInfo(paths.PlaysetSyncFile);
        syncInfos.TryGetValue(loaded.ExactTargetId, out PlaysetModScanner.PlaysetSyncInfo? syncInfo);
        bool isImmutable = PlaysetConfigFile.TryGetBoolProperty(loaded.TargetNode, "isImmutable", out bool imm) && imm;
        PlaysetConfigFile.TryGetStringProperty(loaded.TargetNode, "modifiedAt", out string? existingModifiedRaw);
        DateTimeOffset? existingModifiedUtc = PlaysetModScanner.TryParseSdkTimestampUtc(existingModifiedRaw);
        PlaysetSyncKind syncKind = PlaysetModScanner.ComputeSyncKind(isImmutable, syncInfo, existingModifiedUtc);
        bool isSubscribed = syncKind == PlaysetSyncKind.Subscribed;

        // 校验 mods 节点结构
        JsonArray? modsArray = null;
        if (loaded.TargetNode.TryGetPropertyValue("mods", out JsonNode? modsNode) && modsNode != null)
        {
            if (modsNode is not JsonArray arr)
            {
                return new ValidatedTogglePlan(new ModToggleResult(
                    ModToggleStatus.ConfigMalformed,
                    loaded.ExactTargetId,
                    loaded.TargetName,
                    isSubscribed,
                    syncKind,
                    ErrorMessage: "playset.mods is not a JSON array."));
            }

            modsArray = arr;
        }

        if (normalized.Count == 0)
        {
            return new ValidatedTogglePlan(new ModToggleResult(
                ModToggleStatus.NoChange,
                loaded.ExactTargetId,
                loaded.TargetName,
                isSubscribed,
                syncKind));
        }

        // 建立 (normalizedSource, exactSourceId) -> 全部匹配条目列表（重复条目一并纳入，W2）
        var entriesByRef = new Dictionary<PlaysetModRef, List<JsonObject>>();
        if (modsArray != null)
        {
            foreach (JsonNode? item in modsArray)
            {
                if (item is not JsonObject modObj)
                    continue;
                if (!PlaysetConfigFile.TryGetStringProperty(modObj, "source", out string? rawSrc) ||
                    !PlaysetModRef.TryNormalizeSource(rawSrc, out string normSrc))
                {
                    continue;
                }

                if (!PlaysetConfigFile.TryGetStringProperty(modObj, "sourceId", out string? rawId) ||
                    string.IsNullOrEmpty(rawId))
                {
                    continue;
                }

                var key = new PlaysetModRef(normSrc, rawId);
                if (!entriesByRef.TryGetValue(key, out List<JsonObject>? list))
                {
                    list = [];
                    entriesByRef[key] = list;
                }

                list.Add(modObj);
            }
        }

        var missing = new List<PlaysetModRef>();
        var appliedChanges = new List<ModToggleChange>();
        var mutations = new List<PlannedModMutation>();

        foreach ((PlaysetModRef modRef, bool targetEnable, bool validSource) in normalized)
        {
            if (!validSource || !entriesByRef.TryGetValue(modRef, out List<JsonObject>? matchedEntries) || matchedEntries.Count == 0)
            {
                missing.Add(modRef);
                continue;
            }

            // 只要有任一条目 isEnabled 不是目标布尔值，就将全部需要更新的条目列入改动
            var toUpdate = new List<JsonObject>();
            foreach (JsonObject entry in matchedEntries)
            {
                bool hasBool = PlaysetConfigFile.TryGetBoolProperty(entry, "isEnabled", out bool currentVal);
                if (!hasBool || currentVal != targetEnable)
                {
                    toUpdate.Add(entry);
                }
            }

            if (toUpdate.Count > 0)
            {
                appliedChanges.Add(new ModToggleChange(
                    modRef.Source,
                    modRef.SourceId,
                    PreviousEnabled: !targetEnable,
                    NewEnabled: targetEnable,
                    AffectedEntryCount: toUpdate.Count));
                mutations.Add(new PlannedModMutation(toUpdate, targetEnable));
            }
        }

        if (missing.Count > 0)
        {
            return new ValidatedTogglePlan(new ModToggleResult(
                ModToggleStatus.ModNotInPlayset,
                loaded.ExactTargetId,
                loaded.TargetName,
                isSubscribed,
                syncKind,
                MissingMods: missing));
        }

        if (appliedChanges.Count == 0)
        {
            return new ValidatedTogglePlan(new ModToggleResult(
                ModToggleStatus.NoChange,
                loaded.ExactTargetId,
                loaded.TargetName,
                isSubscribed,
                syncKind));
        }

        return new ValidatedTogglePlan(
            new ModToggleResult(
                ModToggleStatus.Applied,
                loaded.ExactTargetId,
                loaded.TargetName,
                isSubscribed,
                syncKind,
                AppliedChanges: appliedChanges),
            loaded,
            isSubscribed,
            syncKind,
            syncInfo?.LastSyncedAtUtc,
            appliedChanges,
            mutations);
    }

    private static List<(PlaysetModRef Ref, bool Enable, bool ValidSource)> NormalizeRequests(IReadOnlyList<ModToggleRequest> rawChanges)
    {
        var result = new List<(PlaysetModRef Ref, bool Enable, bool ValidSource)>(rawChanges.Count);
        var seen = new Dictionary<PlaysetModRef, bool>();

        foreach (ModToggleRequest req in rawChanges)
        {
            ArgumentNullException.ThrowIfNull(req);
            bool validSource = PlaysetModRef.TryNormalizeSource(req.Source, out string normSource);
            string id = req.SourceId ?? string.Empty;
            bool validId = !string.IsNullOrWhiteSpace(id);
            var modRef = new PlaysetModRef(validSource ? normSource : (req.Source ?? string.Empty), id);

            if (!validSource || !validId)
            {
                if (!seen.ContainsKey(modRef))
                {
                    seen[modRef] = req.Enable;
                    result.Add((modRef, req.Enable, false));
                }

                continue;
            }

            if (seen.TryGetValue(modRef, out bool existingEnable))
            {
                if (existingEnable != req.Enable)
                    throw new ArgumentException($"Conflicting toggle requests for '{modRef.PackageKey}'.", nameof(rawChanges));
                continue;
            }

            seen[modRef] = req.Enable;
            result.Add((modRef, req.Enable, true));
        }

        return result;
    }

    private static ModToggleResult MapLoadFailure(PlaysetConfigLoadResult load) => load.Failure switch
    {
        PlaysetConfigFailureKind.GameRunning => new ModToggleResult(ModToggleStatus.GameRunning, load.RequestedPlaysetId),
        PlaysetConfigFailureKind.InvalidPlaysetId => new ModToggleResult(ModToggleStatus.InvalidPlaysetId, load.RequestedPlaysetId),
        PlaysetConfigFailureKind.ConfigLocked => new ModToggleResult(
            ModToggleStatus.ConfigLocked,
            LockHolder: load.LockHolder,
            LockUpdatedAt: load.LockUpdatedAt,
            ErrorMessage: load.ErrorMessage),
        PlaysetConfigFailureKind.ConfigMissing => new ModToggleResult(ModToggleStatus.ConfigMissing, load.RequestedPlaysetId),
        PlaysetConfigFailureKind.ConfigMalformed => new ModToggleResult(ModToggleStatus.ConfigMalformed, load.RequestedPlaysetId, ErrorMessage: load.ErrorMessage),
        PlaysetConfigFailureKind.UnsupportedConfigVersion => new ModToggleResult(ModToggleStatus.UnsupportedConfigVersion, load.RequestedPlaysetId),
        PlaysetConfigFailureKind.PlaysetNotFound => new ModToggleResult(ModToggleStatus.PlaysetNotFound, load.RequestedPlaysetId),
        _ => new ModToggleResult(ModToggleStatus.WriteFailed, load.RequestedPlaysetId, ErrorMessage: load.ErrorMessage),
    };

    private static void VerifyToggledRoot(
        JsonElement root,
        string? expectedActiveId,
        int expectedPlaysetCount,
        string targetPlaysetId,
        IReadOnlyList<ModToggleChange> expectedChanges,
        string? expectedModifiedAt)
    {
        string? actualActive = PlaysetConfigFile.GetOptionalElementString(root, "activePlaysetId");
        if (!string.Equals(actualActive, expectedActiveId, StringComparison.Ordinal))
            throw new InvalidDataException($"Verification failed: activePlaysetId expected '{expectedActiveId}', got '{actualActive}'.");

        if (!root.TryGetProperty("playsets", out JsonElement playsetsEl) ||
            playsetsEl.ValueKind != JsonValueKind.Array ||
            playsetsEl.GetArrayLength() != expectedPlaysetCount)
        {
            throw new InvalidDataException("Verification failed: playsets array count mismatch.");
        }

        JsonElement? targetEl = null;
        foreach (JsonElement ps in playsetsEl.EnumerateArray())
        {
            if (ps.ValueKind == JsonValueKind.Object &&
                string.Equals(PlaysetConfigFile.GetOptionalElementString(ps, "id"), targetPlaysetId, StringComparison.Ordinal))
            {
                targetEl = ps;
                break;
            }
        }

        if (targetEl is not { } target)
            throw new InvalidDataException($"Verification failed: target playset '{targetPlaysetId}' missing after write.");

        if (expectedModifiedAt != null)
        {
            string? actualModAt = PlaysetConfigFile.GetOptionalElementString(target, "modifiedAt");
            if (!string.Equals(actualModAt, expectedModifiedAt, StringComparison.Ordinal))
                throw new InvalidDataException($"Verification failed: modifiedAt expected '{expectedModifiedAt}', got '{actualModAt}'.");

            string? actualModWith = PlaysetConfigFile.GetOptionalElementString(target, "modifiedWith");
            if (!string.Equals(actualModWith, ModifiedWithValue, StringComparison.Ordinal))
                throw new InvalidDataException($"Verification failed: modifiedWith expected '{ModifiedWithValue}', got '{actualModWith}'.");
        }

        if (!target.TryGetProperty("mods", out JsonElement modsEl) || modsEl.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("Verification failed: target playset mods array missing after write.");

        var expectedMap = new Dictionary<PlaysetModRef, bool>(expectedChanges.Count);
        var matchCounts = new Dictionary<PlaysetModRef, int>(expectedChanges.Count);
        foreach (ModToggleChange change in expectedChanges)
        {
            var key = new PlaysetModRef(change.Source, change.SourceId);
            expectedMap[key] = change.NewEnabled;
            matchCounts[key] = 0;
        }

        foreach (JsonElement modEl in modsEl.EnumerateArray())
        {
            if (modEl.ValueKind != JsonValueKind.Object)
                continue;
            string? rawSrc = PlaysetConfigFile.GetOptionalElementString(modEl, "source");
            string? rawId = PlaysetConfigFile.GetOptionalElementString(modEl, "sourceId");
            if (!PlaysetModRef.TryNormalizeSource(rawSrc, out string normSrc) || string.IsNullOrEmpty(rawId))
                continue;

            var key = new PlaysetModRef(normSrc, rawId);
            if (!expectedMap.TryGetValue(key, out bool expectedEnabled))
                continue;

            if (!modEl.TryGetProperty("isEnabled", out JsonElement enEl) ||
                enEl.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
                enEl.GetBoolean() != expectedEnabled)
            {
                throw new InvalidDataException($"Verification failed: '{key.PackageKey}' isEnabled mismatch.");
            }

            matchCounts[key]++;
        }

        foreach ((PlaysetModRef key, int count) in matchCounts)
        {
            if (count == 0)
                throw new InvalidDataException($"Verification failed: '{key.PackageKey}' disappeared after write.");
        }
    }
}
