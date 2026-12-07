using System.Text;
using System.Text.Json;
using MapExTools.Core.Conflicts;
using MapExTools.Core.Localization;
using MapExTools.Core.Paths;

namespace MapExTools.Tests.Conflicts;

public sealed class PlaysetModTogglerTests : IDisposable
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

    private readonly string _tempRoot;
    private readonly UserDataPaths _paths;

    public PlaysetModTogglerTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "MapExTools_ModTogglerTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_tempRoot, ".cache", "Mods"));
        _paths = new UserDataPaths(_tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
            Directory.Delete(_tempRoot, recursive: true);
    }

    private void WriteConfig(string json, bool withBom = false)
    {
        Directory.CreateDirectory(_paths.ModsCacheDir);
        File.WriteAllText(_paths.PlaysetConfigFile, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: withBom));
    }

    private void WriteSync(string json)
    {
        Directory.CreateDirectory(_paths.ModsCacheDir);
        File.WriteAllText(_paths.PlaysetSyncFile, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private void WriteLock(string json)
    {
        Directory.CreateDirectory(_paths.ModsCacheDir);
        File.WriteAllText(_paths.PlaysetConfigLockFile, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    [Fact]
    public void Apply_OwnedInSyncPdxMod_AdvancesModifiedAtToNow_WritesModifiedWith_PreservesFormatAndSyncFile()
    {
        const string input =
            "{\"configVersion\":1,\"activePlaysetId\":\"ps-1\",\"rootExtra\":123,\"playsets\":[" +
            "{\"id\":\"ps-1\",\"modifiedAt\":\"2026-12-07T11:00:00.000Z\",\"modifiedWith\":\"Game\",\"isOffdisk\":false,\"isImmutable\":false," +
            "\"extraField\":\"中文保留\",\"presentation\":{\"name\":\"主力方案\"}," +
            "\"mods\":[{\"source\":\"pdx_mods\",\"sourceId\":\"86944\",\"sourceVersion\":\"10\",\"isEnabled\":true,\"modExtra\":true}," +
            "{\"source\":\"local\",\"sourceId\":\"MyPack\",\"isEnabled\":false}]}" +
            "]}";
        const string syncJson =
            "{\"playsets\":[{\"id\":\"ps-1\",\"backends\":[{\"id\":\"pdx_mods\",\"playsetId\":\"9001\",\"lastSyncedAt\":\"2026-12-07T11:00:00.000Z\"}]}]}";
        WriteConfig(input, withBom: false);
        WriteSync(syncJson);
        byte[] syncBefore = File.ReadAllBytes(_paths.PlaysetSyncFile);

        ModToggleResult res = PlaysetModToggler.Apply(
            _paths,
            "PS-1",
            [new ModToggleRequest("PDX_MODS", "86944", Enable: false)],
            () => false,
            s_now);

        Assert.Equal(ModToggleStatus.Applied, res.Status);
        Assert.True(res.IsSuccess);
        Assert.Equal("ps-1", res.TargetPlaysetId);
        Assert.Equal("主力方案", res.TargetPlaysetName);
        Assert.False(res.IsSubscribed);
        Assert.Equal(PlaysetSyncKind.InSync, res.SyncKind);
        Assert.Equal("2026-12-07T12:00:00.000Z", res.WrittenModifiedAt);
        Assert.Single(res.EffectiveAppliedChanges);
        Assert.Equal(_paths.PlaysetConfigFile + ".bak", res.BackupPath);
        Assert.True(File.Exists(res.BackupPath!));
        Assert.False(File.Exists(_paths.PlaysetConfigFile + ".tmp"));
        Assert.Equal(input, File.ReadAllText(res.BackupPath!, Encoding.UTF8));

        // playset_sync.json 字节完全未变（W7）
        Assert.Equal(syncBefore, File.ReadAllBytes(_paths.PlaysetSyncFile));

        // 无 BOM、紧凑输出、中文不转义、未知字段与顺序保留（W10）
        byte[] raw = File.ReadAllBytes(_paths.PlaysetConfigFile);
        Assert.False(raw.AsSpan().StartsWith(Encoding.UTF8.Preamble));
        string written = Encoding.UTF8.GetString(raw);
        Assert.DoesNotContain('\n', written);
        Assert.Contains("中文保留", written, StringComparison.Ordinal);
        Assert.Contains("主力方案", written, StringComparison.Ordinal);
        Assert.True(written.IndexOf("\"rootExtra\":123", StringComparison.Ordinal) < written.IndexOf("\"playsets\":[", StringComparison.Ordinal));

        using JsonDocument doc = JsonDocument.Parse(written);
        JsonElement ps = doc.RootElement.GetProperty("playsets")[0];
        Assert.Equal("2026-12-07T12:00:00.000Z", ps.GetProperty("modifiedAt").GetString());
        Assert.Equal("MapExTools", ps.GetProperty("modifiedWith").GetString());
        Assert.False(ps.GetProperty("mods")[0].GetProperty("isEnabled").GetBoolean());
        Assert.Equal("10", ps.GetProperty("mods")[0].GetProperty("sourceVersion").GetString());
        Assert.True(ps.GetProperty("mods")[0].GetProperty("modExtra").GetBoolean());
        Assert.False(ps.GetProperty("mods")[1].GetProperty("isEnabled").GetBoolean());
    }

    [Fact]
    public void Apply_LastSyncedAtInFuture_AdvancesModifiedAtToLastSyncedPlus10Seconds()
    {
        const string input =
            "{\"configVersion\":1,\"activePlaysetId\":\"ps-1\",\"playsets\":[" +
            "{\"id\":\"ps-1\",\"modifiedAt\":\"2026-12-07T12:05:00.000Z\",\"mods\":[{\"source\":\"pdx_mods\",\"sourceId\":\"100\",\"isEnabled\":false}]}" +
            "]}";
        // 本机时钟比 lastSyncedAt 慢 5 分钟
        const string syncJson =
            "{\"playsets\":[{\"id\":\"ps-1\",\"backends\":[{\"id\":\"pdx_mods\",\"playsetId\":\"42\",\"lastSyncedAt\":\"2026-12-07T12:05:00.500Z\"}]}]}";
        WriteConfig(input);
        WriteSync(syncJson);

        ModToggleResult res = PlaysetModToggler.Apply(
            _paths, "ps-1", [new ModToggleRequest("pdx_mods", "100", true)], () => false, s_now);

        Assert.Equal(ModToggleStatus.Applied, res.Status);
        Assert.Equal("2026-12-07T12:05:10.500Z", res.WrittenModifiedAt);
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(_paths.PlaysetConfigFile));
        Assert.Equal("2026-12-07T12:05:10.500Z", doc.RootElement.GetProperty("playsets")[0].GetProperty("modifiedAt").GetString());
    }

    [Theory]
    [InlineData(false)] // playset_sync.json 缺失
    [InlineData(true)]  // lastSyncedAt 为 null
    public void Apply_MissingOrNullLastSyncedAt_UsesNowUtc(bool writeNullLastSynced)
    {
        const string input =
            "{\"configVersion\":1,\"activePlaysetId\":\"ps-1\",\"playsets\":[" +
            "{\"id\":\"ps-1\",\"modifiedAt\":\"2026-12-01T00:00:00.000Z\",\"mods\":[{\"source\":\"pdx_mods\",\"sourceId\":\"100\",\"isEnabled\":false}]}" +
            "]}";
        WriteConfig(input);
        if (writeNullLastSynced)
        {
            WriteSync("{\"playsets\":[{\"id\":\"ps-1\",\"backends\":[{\"id\":\"pdx_mods\",\"playsetId\":\"42\",\"lastSyncedAt\":null}]}]}");
        }

        ModToggleResult res = PlaysetModToggler.Apply(
            _paths, "ps-1", [new ModToggleRequest("pdx_mods", "100", true)], () => false, s_now);

        Assert.Equal(ModToggleStatus.Applied, res.Status);
        Assert.Equal(writeNullLastSynced ? PlaysetSyncKind.OutOfSync : PlaysetSyncKind.LocalOnly, res.SyncKind);
        Assert.Equal("2026-12-07T12:00:00.000Z", res.WrittenModifiedAt);
    }

    [Theory]
    [InlineData(true, false)]  // follow 非空
    [InlineData(false, true)]  // isImmutable == true
    public void Apply_SubscribedPlayset_DoesNotTouchModifiedAtOrModifiedWith(bool hasFollow, bool isImmutable)
    {
        string input =
            "{\"configVersion\":1,\"activePlaysetId\":\"ps-sub\",\"playsets\":[" +
            "{\"id\":\"ps-sub\",\"modifiedAt\":\"2026-11-01T00:00:00.000Z\",\"modifiedWith\":\"Original\"," +
            $"\"isImmutable\":{(isImmutable ? "true" : "false")}," +
            "\"mods\":[{\"source\":\"pdx_mods\",\"sourceId\":\"100\",\"isEnabled\":true}]}]}";
        WriteConfig(input);
        if (hasFollow)
        {
            WriteSync("{\"playsets\":[{\"id\":\"ps-sub\",\"backends\":[{\"id\":\"pdx_mods\",\"playsetId\":\"77\",\"follow\":{\"version\":\"1\"}}]}]}");
        }

        ModToggleResult res = PlaysetModToggler.Apply(
            _paths, "ps-sub", [new ModToggleRequest("pdx_mods", "100", false)], () => false, s_now);

        Assert.Equal(ModToggleStatus.Applied, res.Status);
        Assert.True(res.IsSubscribed);
        Assert.Equal(PlaysetSyncKind.Subscribed, res.SyncKind);
        Assert.Null(res.WrittenModifiedAt);

        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(_paths.PlaysetConfigFile));
        JsonElement ps = doc.RootElement.GetProperty("playsets")[0];
        Assert.Equal("2026-11-01T00:00:00.000Z", ps.GetProperty("modifiedAt").GetString());
        Assert.Equal("Original", ps.GetProperty("modifiedWith").GetString());
        Assert.False(ps.GetProperty("mods")[0].GetProperty("isEnabled").GetBoolean());
    }

    [Fact]
    public void Apply_LocalSourceOnly_DoesNotTouchModifiedAtOrModifiedWith()
    {
        const string input =
            "{\"configVersion\":1,\"activePlaysetId\":\"ps-1\",\"playsets\":[" +
            "{\"id\":\"ps-1\",\"modifiedAt\":\"2026-11-15T08:00:00.000Z\",\"modifiedWith\":\"Game\"," +
            "\"mods\":[{\"source\":\"pdx_mods\",\"sourceId\":\"100\",\"isEnabled\":true}," +
            "{\"source\":\"local\",\"sourceId\":\"MyLocal\",\"isEnabled\":true}]}]}";
        WriteConfig(input);
        WriteSync("{\"playsets\":[{\"id\":\"ps-1\",\"backends\":[{\"id\":\"pdx_mods\",\"playsetId\":\"1\",\"lastSyncedAt\":\"2026-11-15T08:00:00.000Z\"}]}]}");

        ModToggleResult res = PlaysetModToggler.Apply(
            _paths, "ps-1", [new ModToggleRequest("local", "MyLocal", false)], () => false, s_now);

        Assert.Equal(ModToggleStatus.Applied, res.Status);
        Assert.False(res.IsSubscribed);
        Assert.Null(res.WrittenModifiedAt);

        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(_paths.PlaysetConfigFile));
        JsonElement ps = doc.RootElement.GetProperty("playsets")[0];
        Assert.Equal("2026-11-15T08:00:00.000Z", ps.GetProperty("modifiedAt").GetString());
        Assert.Equal("Game", ps.GetProperty("modifiedWith").GetString());
        Assert.False(ps.GetProperty("mods")[1].GetProperty("isEnabled").GetBoolean());
    }

    [Fact]
    public void Apply_DuplicateEntries_UpdatesAllOccurrencesAndPreservesBom()
    {
        const string input =
            "{\"configVersion\":1,\"activePlaysetId\":\"ps-1\",\"playsets\":[" +
            "{\"id\":\"ps-1\",\"mods\":[" +
            "{\"source\":\"pdx_mods\",\"sourceId\":\"86944\",\"isEnabled\":true}," +
            "{\"source\":\"pdx_mods\",\"sourceId\":\"86944\",\"isEnabled\":false}," +
            "{\"source\":\"pdx_mods\",\"sourceId\":\"99999\",\"isEnabled\":true}" +
            "]}]}";
        WriteConfig(input, withBom: true);

        ModToggleResult res = PlaysetModToggler.Apply(
            _paths, "ps-1", [new ModToggleRequest("pdx_mods", "86944", true)], () => false, s_now);

        Assert.Equal(ModToggleStatus.Applied, res.Status);
        ModToggleChange change = Assert.Single(res.EffectiveAppliedChanges);
        Assert.Equal(1, change.AffectedEntryCount);

        byte[] raw = File.ReadAllBytes(_paths.PlaysetConfigFile);
        Assert.True(raw.AsSpan().StartsWith(Encoding.UTF8.Preamble));
        using JsonDocument doc = JsonDocument.Parse(raw.AsMemory(Encoding.UTF8.Preamble.Length));
        JsonElement mods = doc.RootElement.GetProperty("playsets")[0].GetProperty("mods");
        Assert.True(mods[0].GetProperty("isEnabled").GetBoolean());
        Assert.True(mods[1].GetProperty("isEnabled").GetBoolean());
    }

    [Fact]
    public void Apply_NoChange_DoesNotWriteOrCreateBak()
    {
        const string input =
            "{\"configVersion\":1,\"activePlaysetId\":\"ps-1\",\"playsets\":[" +
            "{\"id\":\"ps-1\",\"modifiedAt\":\"2026-11-01T00:00:00.000Z\",\"mods\":[{\"source\":\"pdx_mods\",\"sourceId\":\"100\",\"isEnabled\":true}]}" +
            "]}";
        WriteConfig(input);
        byte[] before = File.ReadAllBytes(_paths.PlaysetConfigFile);

        ModToggleResult res = PlaysetModToggler.Apply(
            _paths, "ps-1", [new ModToggleRequest("pdx_mods", "100", true)], () => false, s_now);

        Assert.Equal(ModToggleStatus.NoChange, res.Status);
        Assert.True(res.IsSuccess);
        Assert.False(File.Exists(_paths.PlaysetConfigFile + ".bak"));
        Assert.Equal(before, File.ReadAllBytes(_paths.PlaysetConfigFile));
    }

    [Fact]
    public void Apply_MissingMod_RejectsWholeBatchWithoutTouchingDisk()
    {
        const string input =
            "{\"configVersion\":1,\"activePlaysetId\":\"ps-1\",\"playsets\":[" +
            "{\"id\":\"ps-1\",\"mods\":[{\"source\":\"pdx_mods\",\"sourceId\":\"100\",\"isEnabled\":true}]}" +
            "]}";
        WriteConfig(input);
        byte[] before = File.ReadAllBytes(_paths.PlaysetConfigFile);

        ModToggleResult res = PlaysetModToggler.Apply(
            _paths,
            "ps-1",
            [
                new ModToggleRequest("pdx_mods", "100", false),
                new ModToggleRequest("pdx_mods", "404", true),
            ],
            () => false,
            s_now);

        Assert.Equal(ModToggleStatus.ModNotInPlayset, res.Status);
        Assert.False(res.IsSuccess);
        Assert.Equal(new PlaysetModRef("pdx_mods", "404"), Assert.Single(res.EffectiveMissingMods));
        Assert.False(File.Exists(_paths.PlaysetConfigFile + ".bak"));
        Assert.Equal(before, File.ReadAllBytes(_paths.PlaysetConfigFile));
    }

    [Fact]
    public void Apply_SourceIdIsCaseSensitive()
    {
        const string input =
            "{\"configVersion\":1,\"activePlaysetId\":\"ps-1\",\"playsets\":[" +
            "{\"id\":\"ps-1\",\"mods\":[{\"source\":\"local\",\"sourceId\":\"MyPack\",\"isEnabled\":true}]}" +
            "]}";
        WriteConfig(input);

        ModToggleResult res = PlaysetModToggler.Apply(
            _paths, "ps-1", [new ModToggleRequest("local", "mypack", false)], () => false, s_now);

        Assert.Equal(ModToggleStatus.ModNotInPlayset, res.Status);
    }

    [Fact]
    public void Apply_Guardrails_RejectGameRunningLockVersionMalformedNotFoundAmbiguous()
    {
        const string valid =
            "{\"configVersion\":1,\"activePlaysetId\":\"ps-1\",\"playsets\":[" +
            "{\"id\":\"ps-1\",\"mods\":[{\"source\":\"pdx_mods\",\"sourceId\":\"100\",\"isEnabled\":true}]}," +
            "{\"id\":\"dup\",\"mods\":[]},{\"id\":\"DUP\",\"mods\":[]}]}";
        WriteConfig(valid);

        // 游戏运行中
        Assert.Equal(ModToggleStatus.GameRunning,
            PlaysetModToggler.Apply(_paths, "ps-1", [new ModToggleRequest("pdx_mods", "100", false)], () => true, s_now).Status);

        // 外部有效写锁（锁文件字节不被修改）
        const string lockJson = "{\"configVersion\":1,\"lockHolder\":\"OtherTool\",\"updatedAt\":\"2026-12-07T11:58:00.000Z\"}";
        WriteLock(lockJson);
        byte[] lockBefore = File.ReadAllBytes(_paths.PlaysetConfigLockFile);
        ModToggleResult lockedRes = PlaysetModToggler.Apply(_paths, "ps-1", [new ModToggleRequest("pdx_mods", "100", false)], () => false, s_now);
        Assert.Equal(ModToggleStatus.ConfigLocked, lockedRes.Status);
        Assert.Equal("OtherTool", lockedRes.LockHolder);
        Assert.Equal(lockBefore, File.ReadAllBytes(_paths.PlaysetConfigLockFile));
        File.Delete(_paths.PlaysetConfigLockFile);

        // 不存在 & 大小写歧义
        Assert.Equal(ModToggleStatus.PlaysetNotFound,
            PlaysetModToggler.Check(_paths, "missing", [new ModToggleRequest("pdx_mods", "100", false)], () => false, s_now).Status);
        Assert.Equal(ModToggleStatus.PlaysetNotFound,
            PlaysetModToggler.Check(_paths, "Dup", [new ModToggleRequest("pdx_mods", "100", false)], () => false, s_now).Status);
        Assert.Equal(ModToggleStatus.InvalidPlaysetId,
            PlaysetModToggler.Check(_paths, "0", [new ModToggleRequest("pdx_mods", "100", false)], () => false, s_now).Status);

        // configVersion != 1
        WriteConfig("{\"configVersion\":2,\"playsets\":[]}");
        Assert.Equal(ModToggleStatus.UnsupportedConfigVersion,
            PlaysetModToggler.Check(_paths, "ps-1", [new ModToggleRequest("pdx_mods", "100", false)], () => false, s_now).Status);

        // 损坏 JSON
        WriteConfig("{not-json");
        Assert.Equal(ModToggleStatus.ConfigMalformed,
            PlaysetModToggler.Check(_paths, "ps-1", [new ModToggleRequest("pdx_mods", "100", false)], () => false, s_now).Status);

        // 缺失文件
        File.Delete(_paths.PlaysetConfigFile);
        Assert.Equal(ModToggleStatus.ConfigMissing,
            PlaysetModToggler.Check(_paths, "ps-1", [new ModToggleRequest("pdx_mods", "100", false)], () => false, s_now).Status);
    }

    [Fact]
    public void ApplyCore_ReplaceFailure_ReturnsWriteFailedAndCleansTmp()
    {
        const string input =
            "{\"configVersion\":1,\"activePlaysetId\":\"ps-1\",\"playsets\":[" +
            "{\"id\":\"ps-1\",\"mods\":[{\"source\":\"pdx_mods\",\"sourceId\":\"100\",\"isEnabled\":true}]}" +
            "]}";
        WriteConfig(input);

        ModToggleResult res = PlaysetModToggler.ApplyCore(
            _paths,
            "ps-1",
            [new ModToggleRequest("pdx_mods", "100", false)],
            () => false,
            s_now,
            replaceFile: (_, _) => throw new IOException("simulated move failure"));

        Assert.Equal(ModToggleStatus.WriteFailed, res.Status);
        Assert.False(File.Exists(_paths.PlaysetConfigFile + ".tmp"));
        Assert.True(File.Exists(_paths.PlaysetConfigFile + ".bak"));
        Assert.Equal(input, File.ReadAllText(_paths.PlaysetConfigFile));
        Assert.Contains("simulated move failure", ConflictText.FormatToggleResult(res, UiLanguage.English), StringComparison.Ordinal);
    }

    [Fact]
    public void Apply_ConflictingDuplicateRequests_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            PlaysetModToggler.Check(
                _paths,
                "ps-1",
                [new ModToggleRequest("pdx_mods", "100", true), new ModToggleRequest("PDX_MODS", "100", false)],
                () => false,
                s_now));
    }

    [Fact]
    public void PlaysetModRef_TryParsePackageKey_AcceptsPdxAndLocalOnly()
    {
        Assert.True(PlaysetModRef.TryParsePackageKey("pdx_mods:107939", out PlaysetModRef pdx));
        Assert.Equal("pdx_mods", pdx.Source);
        Assert.Equal("107939", pdx.SourceId);

        Assert.True(PlaysetModRef.TryParsePackageKey("LOCAL:MyPack", out PlaysetModRef loc));
        Assert.Equal("local", loc.Source);
        Assert.Equal("MyPack", loc.SourceId);

        Assert.False(PlaysetModRef.TryParsePackageKey("user_mods:MyLocalFolder", out _));
        Assert.False(PlaysetModRef.TryParsePackageKey("pdx_mods:", out _));
        Assert.False(PlaysetModRef.TryParsePackageKey(null, out _));
    }

    [Fact]
    public void FormatSyncNoticeAfterWrite_DistinguishesLocalOnlySubscribedLocalModsOnlyAndCloud()
    {
        var localOnly = new ModToggleResult(ModToggleStatus.Applied, SyncKind: PlaysetSyncKind.LocalOnly, WrittenModifiedAt: "2026-12-07T12:00:00.000Z");
        Assert.Contains("Local-only", ConflictText.FormatSyncNoticeAfterWrite(localOnly, UiLanguage.English), StringComparison.Ordinal);

        var subscribed = new ModToggleResult(ModToggleStatus.Applied, IsSubscribed: true, SyncKind: PlaysetSyncKind.Subscribed, WrittenModifiedAt: null);
        Assert.Contains("Subscribed", ConflictText.FormatSyncNoticeAfterWrite(subscribed, UiLanguage.English), StringComparison.Ordinal);

        var localModsOnly = new ModToggleResult(ModToggleStatus.Applied, SyncKind: PlaysetSyncKind.InSync, WrittenModifiedAt: null);
        Assert.Contains("local-source", ConflictText.FormatSyncNoticeAfterWrite(localModsOnly, UiLanguage.English), StringComparison.Ordinal);

        var outOfSync = new ModToggleResult(ModToggleStatus.Applied, SyncKind: PlaysetSyncKind.OutOfSync, WrittenModifiedAt: "2026-12-07T12:00:00.000Z");
        Assert.Contains("unsynced", ConflictText.FormatSyncNoticeAfterWrite(outOfSync, UiLanguage.English), StringComparison.Ordinal);
    }
}
