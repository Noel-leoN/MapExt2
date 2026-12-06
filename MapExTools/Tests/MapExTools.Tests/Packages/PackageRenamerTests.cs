using System.Text;
using MapExTools.Core.Packages;
using MapExTools.Core.Paths;

namespace MapExTools.Tests.Packages;

/// <summary>存档外层安全改名与一键模式前缀（契约 W1–W5、W10）。</summary>
public sealed class PackageRenamerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "MapExTools.Tests", "Renamer_" + Guid.NewGuid().ToString("N"));
    private readonly UserDataPaths _paths;

    public PackageRenamerTests()
    {
        _paths = new UserDataPaths(_root);
        Directory.CreateDirectory(_paths.SavesDir);
        Directory.CreateDirectory(_paths.MapsDir);
    }

    public void Dispose()
    {
        if (!Directory.Exists(_root))
            return;
        foreach (string file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_root, recursive: true);
    }

    [Theory]
    [InlineData(null, SaveNameValidationError.Empty)]
    [InlineData("", SaveNameValidationError.Empty)]
    [InlineData("   ", SaveNameValidationError.Empty)]
    [InlineData("~autosave", SaveNameValidationError.LeadingTilde)]
    [InlineData("  ~leading", SaveNameValidationError.LeadingTilde)]
    [InlineData("CON", SaveNameValidationError.ReservedDeviceName)]
    [InlineData("con", SaveNameValidationError.ReservedDeviceName)]
    [InlineData("Prn", SaveNameValidationError.ReservedDeviceName)]
    [InlineData("AUX", SaveNameValidationError.ReservedDeviceName)]
    [InlineData("nul", SaveNameValidationError.ReservedDeviceName)]
    [InlineData("COM1", SaveNameValidationError.ReservedDeviceName)]
    [InlineData("com9", SaveNameValidationError.ReservedDeviceName)]
    [InlineData("LPT1", SaveNameValidationError.ReservedDeviceName)]
    [InlineData("lpt9", SaveNameValidationError.ReservedDeviceName)]
    [InlineData("COM0", SaveNameValidationError.ReservedDeviceName)]
    [InlineData("lpt0", SaveNameValidationError.ReservedDeviceName)]
    [InlineData("COM¹", SaveNameValidationError.ReservedDeviceName)]
    [InlineData("com²", SaveNameValidationError.ReservedDeviceName)]
    [InlineData("LPT³", SaveNameValidationError.ReservedDeviceName)]
    [InlineData("bad\0name", SaveNameValidationError.ControlCharacter)]
    [InlineData("bad\nname", SaveNameValidationError.ControlCharacter)]
    [InlineData("\tbad", SaveNameValidationError.ControlCharacter)]
    [InlineData("bad\x7Fname", SaveNameValidationError.ControlCharacter)]
    public void ValidateNewSaveName_RejectsInvalidInputs(string? input, SaveNameValidationError expected)
    {
        SaveNameValidationResult result = PackageRenamer.ValidateNewSaveName(input);
        Assert.False(result.IsValid);
        Assert.Equal(expected, result.Error);
    }

    [Fact]
    public void ValidateNewSaveName_Checks85CharAnd255EscapedCidLimits()
    {
        Assert.True(PackageRenamer.ValidateNewSaveName(new string('a', 85)).IsValid);
        Assert.Equal(SaveNameValidationError.TooLong, PackageRenamer.ValidateNewSaveName(new string('a', 86)).Error);

        // 83 个 '[' 转义后 249 字符 + ".cok.cid"(8) = 257 > 255
        SaveNameValidationResult escapedTooLong = PackageRenamer.ValidateNewSaveName(new string('[', 83));
        Assert.False(escapedTooLong.IsValid);
        Assert.Equal(SaveNameValidationError.EscapedFileNameTooLong, escapedTooLong.Error);

        // 82 个 '[' 转义后 246 字符 + ".cok.cid"(8) = 254 <= 255
        Assert.True(PackageRenamer.ValidateNewSaveName(new string('[', 82)).IsValid);

        // 首字符 '.' 会被转义为 %2E，不会产生隐藏文件；CON1 不是保留设备名
        SaveNameValidationResult leadingDot = PackageRenamer.ValidateNewSaveName(".hidden");
        Assert.True(leadingDot.IsValid);
        Assert.Equal("%2Ehidden", leadingDot.EscapedStem);
        Assert.True(PackageRenamer.ValidateNewSaveName("CON1").IsValid);
    }

    [Fact]
    public void RenameSave_EscapesReservedCharacters_MovesCid_AndPreservesTimestamp()
    {
        string savePath = CreateSave("Slot1/OldCity.cok", ["MapExt2", "MapEXT_CoreValue=4"], withCid: true);
        DateTime origTime = new(2025, 5, 10, 14, 30, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(savePath, origTime);

        PackageRenameResult result = PackageRenamer.RenameSave(_paths, savePath, "[57km] 测试城市 v1.2 #1", () => false);

        Assert.Equal(PackageRenameStatus.Succeeded, result.Status);
        Assert.True(result.HasCid);
        Assert.True(result.CidMoved);
        Assert.False(result.IsAutoSave);
        string expectedPath = Path.Combine(_paths.SavesDir, "Slot1", "%5B57km%5D 测试城市 v1%2E2 %231.cok");
        Assert.Equal(expectedPath, result.NewPath);
        Assert.False(File.Exists(savePath));
        Assert.False(File.Exists(savePath + ".cid"));
        Assert.True(File.Exists(expectedPath));
        Assert.True(File.Exists(expectedPath + ".cid"));
        Assert.Equal(origTime, File.GetLastWriteTimeUtc(expectedPath));
        Assert.Equal("[57km] 测试城市 v1.2 #1", CokPackageReader.Read(expectedPath, PackageFolder.Saves).Name);
    }

    [Fact]
    public void RenameSave_CaseOnly_MovesDirectlyForCokAndCid()
    {
        string savePath = CreateSave("city.cok", ["MapExt2", "MapEXT_CoreValue=4"], withCid: true);
        DateTime origTime = new(2025, 3, 1, 8, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(savePath, origTime);

        // 即便传入不同大小写的源路径，也应使用扫描器返回的磁盘真实大小写路径识别为仅大小写改名
        string differentCaseInput = Path.Combine(_paths.SavesDir, "City.cok");
        PackageRenameResult result = PackageRenamer.RenameSave(_paths, differentCaseInput, "City", () => false);

        Assert.Equal(PackageRenameStatus.Succeeded, result.Status);
        Assert.True(result.CidMoved);
        string[] actualNames = Directory.GetFiles(_paths.SavesDir).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray()!;
        Assert.Equal(["City.cok", "City.cok.cid"], actualNames);
        Assert.Equal(origTime, File.GetLastWriteTimeUtc(Path.Combine(_paths.SavesDir, "City.cok")));
    }

    [Fact]
    public void RenameSave_NoChanges_WhenOrdinalIdentical()
    {
        string savePath = CreateSave("SameName.cok", ["MapExt2", "MapEXT_CoreValue=4"], withCid: false);

        PackageRenameResult result = PackageRenamer.RenameSave(_paths, savePath, "  SameName  ", () => false);

        Assert.Equal(PackageRenameStatus.NoChanges, result.Status);
        Assert.Equal(savePath, result.NewPath);
    }

    [Fact]
    public void RenameSave_WithoutCid_MovesOnlyCok()
    {
        string savePath = CreateSave("NoCid.cok", [], withCid: false);

        PackageRenameResult result = PackageRenamer.RenameSave(_paths, savePath, "RenamedNoCid", () => false);

        Assert.Equal(PackageRenameStatus.Succeeded, result.Status);
        Assert.False(result.HasCid);
        Assert.False(result.CidMoved);
        Assert.True(File.Exists(Path.Combine(_paths.SavesDir, "RenamedNoCid.cok")));
        Assert.False(File.Exists(Path.Combine(_paths.SavesDir, "RenamedNoCid.cok.cid")));
    }

    [Fact]
    public void RenameSave_RejectsWhenTargetCokOrOrphanCidExists()
    {
        string src = CreateSave("Alpha.cok", [], withCid: true);
        _ = CreateSave("Beta.cok", [], withCid: false);
        Assert.Equal(PackageRenameStatus.TargetExists, PackageRenamer.RenameSave(_paths, src, "Beta", () => false).Status);

        // 仅存在孤立的 Gamma.cok.cid 时也必须拒绝
        File.WriteAllText(Path.Combine(_paths.SavesDir, "Gamma.cok.cid"), CokTestData.SaveGuid, Encoding.UTF8);
        Assert.Equal(PackageRenameStatus.TargetExists, PackageRenamer.RenameSave(_paths, src, "Gamma", () => false).Status);
        Assert.True(File.Exists(src));
        Assert.True(File.Exists(src + ".cid"));
    }

    [Fact]
    public void RenameSave_RollsBackCok_WhenCidMoveFails()
    {
        string src = CreateSave("LockedCid.cok", [], withCid: true);
        string srcCid = src + ".cid";

        using var lockStream = new FileStream(srcCid, FileMode.Open, FileAccess.Read, FileShare.Read);
        PackageRenameResult result = PackageRenamer.RenameSave(_paths, src, "AfterLock", () => false);

        Assert.Equal(PackageRenameStatus.IoError, result.Status);
        Assert.False(result.RollbackFailed);
        Assert.True(File.Exists(src));
        Assert.True(File.Exists(srcCid));
        Assert.False(File.Exists(Path.Combine(_paths.SavesDir, "AfterLock.cok")));
    }

    [Fact]
    public void RenameSave_RefusesWhenGameRunning_ReadOnly_OrOutsideScan()
    {
        string src = CreateSave("Guard.cok", [], withCid: true);
        Assert.Equal(PackageRenameStatus.GameRunning, PackageRenamer.RenameSave(_paths, src, "New", () => true).Status);

        File.SetAttributes(src, File.GetAttributes(src) | FileAttributes.ReadOnly);
        PackageRenameResult roRes = PackageRenamer.RenameSave(_paths, src, "New", () => false);
        Assert.Equal(PackageRenameStatus.InvalidSource, roRes.Status);
        Assert.Equal(PackageSourceError.ReadOnly, roRes.SourceError);
        File.SetAttributes(src, FileAttributes.Normal);

        File.SetAttributes(src + ".cid", File.GetAttributes(src + ".cid") | FileAttributes.ReadOnly);
        PackageRenameResult cidRoRes = PackageRenamer.RenameSave(_paths, src, "New", () => false);
        Assert.Equal(PackageRenameStatus.InvalidSource, cidRoRes.Status);
        Assert.Equal(PackageSourceError.CidReadOnly, cidRoRes.SourceError);
        File.SetAttributes(src + ".cid", FileAttributes.Normal);

        // 位于 .cache/Mods/ 下不在扫描结果中
        string cacheFile = Path.Combine(_paths.Root, ".cache", "Mods", "Sub.cok");
        CokBuilder.Save([]).Save(cacheFile);
        PackageRenameResult outside = PackageRenamer.RenameSave(_paths, cacheFile, "New", () => false);
        Assert.Equal(PackageRenameStatus.InvalidSource, outside.Status);
        Assert.Equal(PackageSourceError.NotInScan, outside.SourceError);

        // 位于 Maps/ 目录下的存档拒绝
        string inMaps = Path.Combine(_paths.MapsDir, "WrongFolder.cok");
        CokBuilder.Save([]).Save(inMaps);
        PackageRenameResult wrongFolder = PackageRenamer.RenameSave(_paths, inMaps, "New", () => false);
        Assert.Equal(PackageRenameStatus.InvalidSource, wrongFolder.Status);
        Assert.Equal(PackageSourceError.WrongFolder, wrongFolder.SourceError);

        // 损坏的包拒绝
        string corrupt = Path.Combine(_paths.SavesDir, "Bad.cok");
        File.WriteAllText(corrupt, "not a zip");
        PackageRenameResult badRes = PackageRenamer.RenameSave(_paths, corrupt, "New", () => false);
        Assert.Equal(PackageRenameStatus.InvalidSource, badRes.Status);
        Assert.Equal(PackageSourceError.HasProblem, badRes.SourceError);
    }

    [Fact]
    public void RenameSave_ReportsAutoSaveFlag()
    {
        string path = Path.Combine(_paths.SavesDir, "AutoSave01.cok");
        string json = CokTestData.SaveJson(["MapExt2", "MapEXT_CoreValue=4"]).Replace("\"autoSave\":false", "\"autoSave\":true");
        new CokBuilder()
            .Asset("City.SaveGameMetadata", CokTestData.Utf8WithBom(json), CokTestData.SaveGuid)
            .Asset("City.SaveGameData", [1, 2, 3], CokTestData.DataGuid)
            .Save(path);

        PackageRenameResult result = PackageRenamer.RenameSave(_paths, path, "AutoRenamed", () => false);

        Assert.Equal(PackageRenameStatus.Succeeded, result.Status);
        Assert.True(result.IsAutoSave);
    }

    [Theory]
    [InlineData(null, "[14km] MyCity")]
    [InlineData("MapEXT_CoreValue=1", "[14km] MyCity")]
    [InlineData("MapEXT_CoreValue=2", "[28km] MyCity")]
    [InlineData("MapEXT_CoreValue=3", "[43km] MyCity")]
    [InlineData("MapEXT_CoreValue=4", "[57km] MyCity")]
    [InlineData("MapEXT_CoreValue=8", "[114km] MyCity")]
    public void PrefixSaveMode_GeneratesExpectedPrefix_AndReplacesExistingIdempotently(string? tag, string expectedDisplay)
    {
        string[] mods = tag == null ? [] : ["MapExt2", tag];
        string src = CreateSave("%5B28km%5D MyCity.cok", mods, withCid: true);

        PackageRenameResult first = PackageRenamer.PrefixSaveMode(_paths, src, () => false);
        if (tag == "MapEXT_CoreValue=2")
        {
            Assert.Equal(PackageRenameStatus.NoChanges, first.Status);
            return;
        }

        Assert.Equal(PackageRenameStatus.Succeeded, first.Status);
        Assert.Equal(expectedDisplay, first.NewDisplayName);
        Assert.Equal(expectedDisplay, CokPackageReader.Read(first.NewPath!, PackageFolder.Saves).Name);

        // 再次调用幂等
        PackageRenameResult second = PackageRenamer.PrefixSaveMode(_paths, first.NewPath!, () => false);
        Assert.Equal(PackageRenameStatus.NoChanges, second.Status);
    }

    [Fact]
    public void PrefixSaveMode_RejectsUnknownModeAndOverflow()
    {
        string unparsable = CreateSave("BrokenTag.cok", ["MapExt2", "MapEXT_CoreValue=abc"], withCid: false);
        PackageRenameResult noMode = PackageRenamer.PrefixSaveMode(_paths, unparsable, () => false);
        Assert.Equal(PackageRenameStatus.InvalidSource, noMode.Status);
        Assert.Equal(PackageSourceError.NoTargetMode, noMode.SourceError);

        // 80 字符名 + "[57km] "(7) = 87 > 85，严禁静默截断
        string longName = new('x', 80);
        string longPath = CreateSave(longName + ".cok", ["MapExt2", "MapEXT_CoreValue=4"], withCid: false);
        PackageRenameResult tooLong = PackageRenamer.PrefixSaveMode(_paths, longPath, () => false);
        Assert.Equal(PackageRenameStatus.InvalidName, tooLong.Status);
        Assert.Equal(SaveNameValidationError.TooLong, tooLong.NameError);
        Assert.True(File.Exists(longPath));
    }

    private string CreateSave(string relativePath, string[] modsEnabled, bool withCid)
    {
        string full = Path.Combine(_paths.SavesDir, relativePath.Replace('/', Path.DirectorySeparatorChar));
        CokBuilder.Save(modsEnabled, withPreview: false).Save(full);
        if (withCid)
            File.WriteAllText(full + ".cid", CokTestData.SaveGuid, new UTF8Encoding(false));
        return full;
    }
}
