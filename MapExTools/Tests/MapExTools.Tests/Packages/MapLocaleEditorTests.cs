using System.IO.Compression;
using System.Text;
using MapExTools.Core.Packages;
using MapExTools.Core.Paths;

namespace MapExTools.Tests.Packages;

/// <summary>本地地图 <c>.loc</c> 改写与 <c>.MapMetadata</c> 局部修补（契约 W1–W2、W6–W9、D7）。</summary>
public sealed class MapLocaleEditorTests : IDisposable
{
    private const string MapMetaGuid = "10000000000000000000000000000001";
    private const string MapDataGuid = "10000000000000000000000000000002";
    private const string EnLocGuid = "20000000000000000000000000000001";
    private const string ZhLocGuid = "20000000000000000000000000000002";
    private const string JaLocGuid = "20000000000000000000000000000003";
    private const string Area57Km = "3288334336"; // (14336 * 4)^2

    private readonly string _root = Path.Combine(Path.GetTempPath(), "MapExTools.Tests", "MapLoc_" + Guid.NewGuid().ToString("N"));
    private readonly UserDataPaths _paths;

    public MapLocaleEditorTests()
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

    // === PatchLocaleAssetsJson：5 种形态 + NaN / BOM / 换行 / 嵌套键保护 ===

    [Fact]
    public void PatchLocaleAssetsJson_MultilineArray_PreservesCrlfNaNAndIndent_AndDeduplicates()
    {
        string raw = "{\r\n"
                     + "    \"displayName\": \"River\",\r\n"
                     + "    \"cloudiness\": NaN,\r\n"
                     + "    \"nested\": { \"localeAssets\": [\"ignore\"] },\r\n"
                     + "    \"note\": \"literal \\\"localeAssets\\\": []\",\r\n"
                     + "    \"localeAssets\": [\r\n"
                     + $"        \"{EnLocGuid.ToUpperInvariant()}\"\r\n"
                     + "    ],\r\n"
                     + "    \"isPlayable\": true\r\n"
                     + "}";

        string patched = MapLocaleEditor.PatchLocaleAssetsJson(raw, [EnLocGuid, ZhLocGuid, ZhLocGuid.ToUpperInvariant()]);

        Assert.Contains("\"cloudiness\": NaN,", patched);
        Assert.Contains("\"nested\": { \"localeAssets\": [\"ignore\"] },", patched);
        Assert.Contains("\"note\": \"literal \\\"localeAssets\\\": []\",", patched);
        Assert.Contains($"        \"{EnLocGuid.ToUpperInvariant()}\",\r\n        \"{ZhLocGuid}\"\r\n    ]", patched);
        // 全是已存在 GUID 时返回原串
        Assert.Equal(raw, MapLocaleEditor.PatchLocaleAssetsJson(raw, [EnLocGuid]));
    }

    [Fact]
    public void PatchLocaleAssetsJson_SingleLineArray_EmptyArray_Null_AndMissingKey()
    {
        // 单行非空数组
        string single = $"{{\"displayName\":\"A\",\"cloudiness\":-Infinity,\"localeAssets\":[\"{EnLocGuid}\"]}}";
        string pSingle = MapLocaleEditor.PatchLocaleAssetsJson(single, [ZhLocGuid]);
        Assert.Equal($"{{\"displayName\":\"A\",\"cloudiness\":-Infinity,\"localeAssets\":[\"{EnLocGuid}\",\"{ZhLocGuid}\"]}}", pSingle);

        // 空数组（多行 LF）
        string emptyLf = "{\n    \"displayName\": \"A\",\n    \"cloudiness\": Infinity,\n    \"localeAssets\": []\n}";
        string pEmpty = MapLocaleEditor.PatchLocaleAssetsJson(emptyLf, [ZhLocGuid]);
        Assert.DoesNotContain("\r\n", pEmpty);
        Assert.Contains("\"cloudiness\": Infinity,", pEmpty);
        Assert.Contains($"\"localeAssets\": [\n        \"{ZhLocGuid}\"\n    ]", pEmpty);

        // null
        string nullJson = "{\"displayName\":\"A\",\"cloudiness\":NaN,\"localeAssets\":null}";
        string pNull = MapLocaleEditor.PatchLocaleAssetsJson(nullJson, [ZhLocGuid]);
        Assert.Equal($"{{\"displayName\":\"A\",\"cloudiness\":NaN,\"localeAssets\":[\"{ZhLocGuid}\"]}}", pNull);

        // 键缺失（含尾随逗号）
        string missing = "{\r\n    \"displayName\": \"A\",\r\n    \"buildableLand\": 1.0E+08,\r\n}";
        string pMissing = MapLocaleEditor.PatchLocaleAssetsJson(missing, [ZhLocGuid, JaLocGuid]);
        Assert.Contains("\"buildableLand\": 1.0E+08,", pMissing);
        Assert.Contains($"    \"localeAssets\": [\r\n        \"{ZhLocGuid}\",\r\n        \"{JaLocGuid}\"\r\n    ]", pMissing);
    }

    [Fact]
    public void SaveMapLocales_CreatesOfficialLocale_PreservesBomAndCrlf_AndRestoresTimestamp()
    {
        string rawJson = "{\r\n"
                         + "    \"displayName\": \"River57\",\r\n"
                         + "    \"cloudiness\": NaN,\r\n"
                         + $"    \"area\": {Area57Km},\r\n"
                         + "    \"localeAssets\": [\r\n"
                         + $"        \"{EnLocGuid}\"\r\n"
                         + "    ]\r\n"
                         + "}";
        string mapPath = Path.Combine(_paths.MapsDir, "River57.cok");
        byte[] mapData = [10, 20, 30, 40, 50, 60, 70, 80];
        new CokBuilder()
            .Asset("Sub/River57.MapMetadata", CokTestData.Utf8WithBom(rawJson), MapMetaGuid)
            .Asset("Sub/River57.MapData", mapData, MapDataGuid)
            .Asset("Sub/River57_en-US.loc", MakeOfficialLoc("en-US", ("Maps.MAP_TITLE[River57]", "River 57")), EnLocGuid)
            .Save(mapPath);

        DateTime origTime = new(2025, 4, 2, 10, 20, 30, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(mapPath, origTime);

        var edits = new Dictionary<string, MapLocaleEdit>
        {
            ["zh-hans"] = MapLocaleEdit.FromNullable("江城 57km", "第一行\n第二行"),
            ["ja-JP"] = MapLocaleEdit.FromNullable("", "   "), // 新语言双空，不创建
        };

        MapLocaleSaveResult result = MapLocaleEditor.SaveMapLocales(_paths, mapPath, edits, () => false);

        Assert.Equal(MapLocaleSaveStatus.Succeeded, result.Status);
        Assert.False(result.ClearedEnglishTitle);
        Assert.Equal(["zh-HANS"], result.ModifiedLocales);
        Assert.Equal(MapLocaleEditor.GetBackupPath(mapPath), result.BackupPath);
        Assert.True(File.Exists(result.BackupPath!));
        Assert.Equal(origTime, File.GetLastWriteTimeUtc(mapPath));

        // 备份文件以 '.' 开头，扫描器不会列出
        PackageScanResult rescan = PackageScanner.Scan(_paths, TestContext.Current.CancellationToken);
        Assert.Single(rescan.Packages);
        CokPackageInfo updated = rescan.Packages[0];
        Assert.Equal("江城 57km", updated.Map!.Titles["zh-HANS"]);
        Assert.Equal("第一行\n第二行", updated.Map.Descriptions["zh-HANS"]);
        Assert.False(updated.Map.Titles.ContainsKey("ja-JP"));

        // 核对新条目保留子目录、官方头部、无 BOM 32 位小写 .cid、.MapMetadata 保留 BOM 与 NaN
        using var fs = new FileStream(mapPath, FileMode.Open, FileAccess.Read);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Read);
        ZipArchiveEntry? zhEntry = zip.GetEntry("Sub/River57_zh-HANS.loc");
        ZipArchiveEntry? zhCid = zip.GetEntry("Sub/River57_zh-HANS.loc.cid");
        Assert.NotNull(zhEntry);
        Assert.NotNull(zhCid);
        Assert.Null(zip.GetEntry("Sub/River57_ja-JP.loc"));
        Assert.Equal(ZipCompressionMethod.Stored, zhEntry.CompressionMethod);
        Assert.Equal(new DateTime(2023, 10, 24), zhEntry.LastWriteTime.Date);

        byte[] zhBytes = ReadBytes(zhEntry);
        LocaleAssetDocument doc = LocaleAssetReader.TryReadStrict(zhBytes).Document!;
        Assert.Equal((ushort)1, doc.Version);
        Assert.Equal("ChineseSimplified", doc.SystemLanguage);
        Assert.Equal("zh-HANS", doc.LocaleId);
        Assert.Equal("汉语", doc.LocalizedName);
        Assert.Empty(doc.IndexCounts);

        byte[] cidBytes = ReadBytes(zhCid);
        Assert.Equal(32, cidBytes.Length);
        string cidText = Encoding.UTF8.GetString(cidBytes);
        Assert.Equal(cidText.ToLowerInvariant(), cidText);

        byte[] metaBytes = ReadBytes(zip.GetEntry("Sub/River57.MapMetadata")!);
        Assert.Equal((byte)0xEF, metaBytes[0]);
        Assert.Equal((byte)0xBB, metaBytes[1]);
        Assert.Equal((byte)0xBF, metaBytes[2]);
        string metaText = Encoding.UTF8.GetString(metaBytes, 3, metaBytes.Length - 3);
        Assert.Contains("\"cloudiness\": NaN,", metaText);
        Assert.Contains(cidText, metaText);
        Assert.Contains("\r\n", metaText);
    }

    [Fact]
    public void SaveMapLocales_ReusesOrphanLocale_AddsMissingCid_AndRegistersInMetadata()
    {
        string mapPath = Path.Combine(_paths.MapsDir, "Orphan.cok");
        byte[] orphanLoc = LocaleAssetReader.Write(new LocaleAssetDocument(
            1, "ChineseSimplified", "zh-HANS", "CustomKeepHeader",
            [new("Custom.Keep", "值"), new("Maps.MAP_TITLE[Orphan]", "旧标题")],
            [new("Keep.Idx", 5)]));
        new CokBuilder()
            .Asset("Orphan.MapMetadata", CokTestData.Utf8WithBom(CokTestData.MapJson("Orphan", Area57Km, [EnLocGuid])), MapMetaGuid)
            .Asset("Orphan.MapData", [1, 2, 3], MapDataGuid)
            .Asset("Orphan_en-US.loc", MakeOfficialLoc("en-US", ("Maps.MAP_TITLE[Orphan]", "Orphan EN")), EnLocGuid)
            .Raw("Orphan_legacy_zh.loc", orphanLoc) // 孤立且缺少 .cid
            .Save(mapPath);

        MapLocalesSnapshot snap = MapLocaleEditor.ReadAllLocales(mapPath);
        MapLocaleSlot zhSlot = snap.Locales.Single(l => l.LocaleId == "zh-HANS");
        Assert.True(zhSlot.IsOrphan);
        Assert.False(zhSlot.HasCid);
        Assert.True(zhSlot.IsEditable);

        MapLocaleSaveResult result = MapLocaleEditor.SaveMapLocales(
            _paths, mapPath,
            new Dictionary<string, MapLocaleEdit> { ["zh-HANS"] = MapLocaleEdit.FromNullable("新标题", null) },
            () => false);

        Assert.Equal(MapLocaleSaveStatus.Succeeded, result.Status);
        using var fs = new FileStream(mapPath, FileMode.Open, FileAccess.Read);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Read);
        // 原位复用 Orphan_legacy_zh.loc，没有另建 Orphan_zh-HANS.loc
        Assert.Null(zip.GetEntry("Orphan_zh-HANS.loc"));
        Assert.NotNull(zip.GetEntry("Orphan_legacy_zh.loc.cid"));
        LocaleAssetDocument doc = LocaleAssetReader.TryReadStrict(ReadBytes(zip.GetEntry("Orphan_legacy_zh.loc")!)).Document!;
        Assert.Equal("CustomKeepHeader", doc.LocalizedName); // 保留原头部
        Assert.Equal([new("Custom.Keep", "值"), new("Maps.MAP_TITLE[Orphan]", "新标题")], doc.Entries);
        Assert.Equal([new("Keep.Idx", 5)], doc.IndexCounts);

        CokPackageInfo reread = CokPackageReader.Read(mapPath, PackageFolder.Maps);
        Assert.Equal("新标题", reread.Map!.Titles["zh-HANS"]);
    }

    [Fact]
    public void SaveMapLocales_ClearingTitleDeletesKey_AndFlagsEnglishTitleWarning()
    {
        string mapPath = Path.Combine(_paths.MapsDir, "ClearTest.cok");
        new CokBuilder()
            .Asset("ClearTest.MapMetadata", CokTestData.Utf8WithBom(CokTestData.MapJson("ClearTest", Area57Km, [EnLocGuid])), MapMetaGuid)
            .Asset("ClearTest.MapData", [1], MapDataGuid)
            .Asset("ClearTest_en-US.loc", MakeOfficialLoc("en-US",
                ("Maps.MAP_TITLE[ClearTest]", "Old Title"),
                ("Maps.MAP_DESCRIPTION[ClearTest]", "Old Desc")), EnLocGuid)
            .Save(mapPath);

        MapLocaleSaveResult res = MapLocaleEditor.SaveMapLocales(
            _paths, mapPath,
            new Dictionary<string, MapLocaleEdit> { ["en-US"] = MapLocaleEdit.FromNullable("", "   ") },
            () => false);

        Assert.Equal(MapLocaleSaveStatus.Succeeded, res.Status);
        Assert.True(res.ClearedEnglishTitle);

        using var fs = new FileStream(mapPath, FileMode.Open, FileAccess.Read);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Read);
        LocaleAssetDocument doc = LocaleAssetReader.TryReadStrict(ReadBytes(zip.GetEntry("ClearTest_en-US.loc")!)).Document!;
        Assert.Empty(doc.Entries); // 删键而非写 ""
    }

    [Fact]
    public void SaveMapLocales_NormalizesCrlfAndLoneCrToLf()
    {
        string mapPath = Path.Combine(_paths.MapsDir, "Lines.cok");
        new CokBuilder()
            .Asset("Lines.MapMetadata", CokTestData.Utf8WithBom(CokTestData.MapJson("Lines", Area57Km, [EnLocGuid])), MapMetaGuid)
            .Asset("Lines.MapData", [1], MapDataGuid)
            .Asset("Lines_en-US.loc", MakeOfficialLoc("en-US", ("Maps.MAP_TITLE[Lines]", "Lines")), EnLocGuid)
            .Save(mapPath);

        // WPF 多行输入框按回车插入的是 \r\n；游戏文案统一用 \n
        MapLocaleSaveResult res = MapLocaleEditor.SaveMapLocales(
            _paths, mapPath,
            new Dictionary<string, MapLocaleEdit>
            {
                ["en-US"] = MapLocaleEdit.FromNullable("  New\r\ntitle  ", "Line one\r\nLine two\rLine three\nLine four"),
            },
            () => false);

        Assert.Equal(MapLocaleSaveStatus.Succeeded, res.Status);

        using var fs = new FileStream(mapPath, FileMode.Open, FileAccess.Read);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Read);
        LocaleAssetDocument doc = LocaleAssetReader.TryReadStrict(ReadBytes(zip.GetEntry("Lines_en-US.loc")!)).Document!;
        Assert.True(LocaleAssetReader.TryGetEntry(doc, "Maps.MAP_TITLE[Lines]", out string? title));
        Assert.Equal("New\ntitle", title);
        Assert.True(LocaleAssetReader.TryGetEntry(doc, "Maps.MAP_DESCRIPTION[Lines]", out string? desc));
        Assert.Equal("Line one\nLine two\nLine three\nLine four", desc);
    }

    [Fact]
    public void SaveMapLocales_RejectsMalformedLocale_UnsupportedLocale_ReadOnlyBackup_AndGameRunning()
    {
        string mapPath = Path.Combine(_paths.MapsDir, "Guards.cok");
        // 构造含重复键的异常 en-US.loc
        using var ms = new MemoryStream();
        using (var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
        {
            bw.Write((ushort)1);
            bw.Write("English");
            bw.Write("en-US");
            bw.Write("English");
            bw.Write(2);
            bw.Write("Maps.MAP_TITLE[Guards]");
            bw.Write("First");
            bw.Write("Maps.MAP_TITLE[Guards]");
            bw.Write("Second");
            bw.Write(0);
        }

        new CokBuilder()
            .Asset("Guards.MapMetadata", CokTestData.Utf8WithBom(CokTestData.MapJson("Guards", Area57Km, [EnLocGuid])), MapMetaGuid)
            .Asset("Guards.MapData", [1, 2], MapDataGuid)
            .Asset("Guards_en-US.loc", ms.ToArray(), EnLocGuid)
            .Save(mapPath);

        // 游戏运行中
        Assert.Equal(MapLocaleSaveStatus.GameRunning, MapLocaleEditor.SaveMapLocales(
            _paths, mapPath, new Dictionary<string, MapLocaleEdit> { ["zh-HANS"] = MapLocaleEdit.FromNullable("图", null) }, () => true).Status);

        // 异常 .loc 只读拒写
        MapLocaleSaveResult uneditable = MapLocaleEditor.SaveMapLocales(
            _paths, mapPath, new Dictionary<string, MapLocaleEdit> { ["en-US"] = MapLocaleEdit.FromNullable("New", null) }, () => false);
        Assert.Equal(MapLocaleSaveStatus.UneditableLocale, uneditable.Status);
        Assert.Equal(LocaleAssetReadError.DuplicateEntryKey, uneditable.LocaleError);

        // 非官方白名单语言拒绝
        MapLocaleSaveResult unsupported = MapLocaleEditor.SaveMapLocales(
            _paths, mapPath, new Dictionary<string, MapLocaleEdit> { ["xx-YY"] = MapLocaleEdit.FromNullable("New", null) }, () => false);
        Assert.Equal(MapLocaleSaveStatus.UnsupportedLocale, unsupported.Status);

        // 既有只读 .bak 提前拒绝
        string bakPath = MapLocaleEditor.GetBackupPath(mapPath);
        File.WriteAllText(bakPath, "old bak");
        File.SetAttributes(bakPath, FileAttributes.ReadOnly);
        MapLocaleSaveResult roBak = MapLocaleEditor.SaveMapLocales(
            _paths, mapPath, new Dictionary<string, MapLocaleEdit> { ["zh-HANS"] = MapLocaleEdit.FromNullable("图", null) }, () => false);
        Assert.Equal(MapLocaleSaveStatus.InvalidSource, roBak.Status);
        Assert.Equal(PackageSourceError.BackupReadOnly, roBak.SourceError);
    }

    [Fact]
    public void SaveMapLocales_KeepsOnlyLatestBackup_AndReportsSameDisplayName()
    {
        string map1 = Path.Combine(_paths.MapsDir, "Twin1.cok");
        string map2 = Path.Combine(_paths.MapsDir, "Twin2.cok");
        new CokBuilder()
            .Asset("Twin.MapMetadata", CokTestData.Utf8WithBom(CokTestData.MapJson("SharedName", Area57Km, [EnLocGuid])), MapMetaGuid)
            .Asset("Twin.MapData", [1, 2, 3], MapDataGuid)
            .Asset("Twin_en-US.loc", MakeOfficialLoc("en-US", ("Maps.MAP_TITLE[SharedName]", "V0")), EnLocGuid)
            .Save(map1);
        File.Copy(map1, map2);

        MapLocaleSaveResult r1 = MapLocaleEditor.SaveMapLocales(
            _paths, map1, new Dictionary<string, MapLocaleEdit> { ["en-US"] = MapLocaleEdit.FromNullable("V1", null) }, () => false);
        Assert.Equal(MapLocaleSaveStatus.Succeeded, r1.Status);
        Assert.Equal([map2], r1.SameDisplayNamePaths);
        Assert.Equal("V0", CokPackageReader.Read(r1.BackupPath!, PackageFolder.Maps).Map!.Titles["en-US"]);

        MapLocaleSaveResult r2 = MapLocaleEditor.SaveMapLocales(
            _paths, map1, new Dictionary<string, MapLocaleEdit> { ["en-US"] = MapLocaleEdit.FromNullable("V2", null) }, () => false);
        Assert.Equal(MapLocaleSaveStatus.Succeeded, r2.Status);
        Assert.Equal("V1", CokPackageReader.Read(r2.BackupPath!, PackageFolder.Maps).Map!.Titles["en-US"]);
        Assert.Single(Directory.GetFiles(_paths.MapsDir, "*.mapextools.bak"));
    }

    [Fact]
    public void SaveMapLocales_RecoversBackup_WhenReplaceFailsMidwayLikeWin32Error1177()
    {
        string mapPath = Path.Combine(_paths.MapsDir, "Midway.cok");
        new CokBuilder()
            .Asset("Midway.MapMetadata", CokTestData.Utf8WithBom(CokTestData.MapJson("Midway", Area57Km, [EnLocGuid])), MapMetaGuid)
            .Asset("Midway.MapData", [9, 8, 7], MapDataGuid)
            .Asset("Midway_en-US.loc", MakeOfficialLoc("en-US", ("Maps.MAP_TITLE[Midway]", "Original")), EnLocGuid)
            .Save(mapPath);

        MapLocaleSaveResult result = MapLocaleEditor.SaveMapLocalesCore(
            _paths,
            mapPath,
            new Dictionary<string, MapLocaleEdit> { ["en-US"] = MapLocaleEdit.FromNullable("Updated", null) },
            () => false,
            replaceAction: (tmp, target, backup) =>
            {
                // 模拟 ERROR_UNABLE_TO_MOVE_REPLACEMENT_2 (1177)：原文件已移至 backup，新文件仍在 tmp
                File.Move(target, backup, overwrite: true);
                throw new IOException("Simulated Win32 1177", unchecked((int)0x80070499));
            });

        Assert.Equal(MapLocaleSaveStatus.IoError, result.Status);
        Assert.True(result.BackupRestoredAfterFailure);
        Assert.True(File.Exists(mapPath));
        Assert.Equal("Original", CokPackageReader.Read(mapPath, PackageFolder.Maps).Map!.Titles["en-US"]);
        Assert.Empty(Directory.GetFiles(_paths.MapsDir, "*.tmp"));
    }

    [Fact]
    public void SaveMapLocales_KeepsTempFile_WhenReplaceAndRestoreBothFail()
    {
        string mapPath = Path.Combine(_paths.MapsDir, "DoubleFail.cok");
        new CokBuilder()
            .Asset("DoubleFail.MapMetadata", CokTestData.Utf8WithBom(CokTestData.MapJson("DoubleFail", Area57Km, [EnLocGuid])), MapMetaGuid)
            .Asset("DoubleFail.MapData", [9, 8, 7], MapDataGuid)
            .Asset("DoubleFail_en-US.loc", MakeOfficialLoc("en-US", ("Maps.MAP_TITLE[DoubleFail]", "Original")), EnLocGuid)
            .Save(mapPath);

        FileStream? lockBackup = null;
        try
        {
            MapLocaleSaveResult result = MapLocaleEditor.SaveMapLocalesCore(
                _paths,
                mapPath,
                new Dictionary<string, MapLocaleEdit> { ["en-US"] = MapLocaleEdit.FromNullable("Updated", null) },
                () => false,
                replaceAction: (tmp, target, backup) =>
                {
                    File.Move(target, backup, overwrite: true);
                    // 独占锁住 backup，模拟自动移回原路径也失败的极端情况
                    lockBackup = new FileStream(backup, FileMode.Open, FileAccess.Read, FileShare.Read);
                    throw new IOException("Simulated Win32 1177", unchecked((int)0x80070499));
                });

            Assert.Equal(MapLocaleSaveStatus.IoError, result.Status);
            Assert.False(result.BackupRestoredAfterFailure);
            Assert.NotNull(result.TempPath);
            Assert.True(File.Exists(result.TempPath!));
            Assert.NotNull(result.BackupPath);
            Assert.True(File.Exists(result.BackupPath!));
        }
        finally
        {
            lockBackup?.Dispose();
        }
    }

    [Fact]
    public void VerifyWrittenPackage_RejectsCrcMismatch_DeflateEntry_AndDuplicateCaseInsensitiveName()
    {
        string okPath = Path.Combine(_paths.MapsDir, "Ok.cok");
        new CokBuilder()
            .Asset("Ok.MapMetadata", CokTestData.Utf8WithBom(CokTestData.MapJson("Ok", Area57Km, [EnLocGuid])), MapMetaGuid)
            .Asset("Ok.MapData", [1, 2, 3, 4], MapDataGuid)
            .Asset("Ok_en-US.loc", MakeOfficialLoc("en-US", ("Maps.MAP_TITLE[Ok]", "OkTitle")), EnLocGuid)
            .Save(okPath);

        // CRC32 不符
        string? crcErr = MapLocaleEditor.VerifyWrittenPackage(
            okPath, "Ok", [new MapLocaleEditor.UnchangedEntryRecord("Ok.MapData", 4, 0xDEADBEEF)], []);
        Assert.NotNull(crcErr);
        Assert.Contains("CRC32", crcErr);

        // 非 Stored 条目
        string deflatePath = Path.Combine(_paths.MapsDir, "Deflate.cok");
        new CokBuilder()
            .Asset("Ok.MapMetadata", CokTestData.Utf8WithBom(CokTestData.MapJson("Ok", Area57Km, [EnLocGuid])), MapMetaGuid)
            .Asset("Ok.MapData", [1, 2, 3, 4], MapDataGuid, stored: false)
            .Asset("Ok_en-US.loc", MakeOfficialLoc("en-US", ("Maps.MAP_TITLE[Ok]", "OkTitle")), EnLocGuid)
            .Save(deflatePath);
        string? storedErr = MapLocaleEditor.VerifyWrittenPackage(deflatePath, "Ok", [], []);
        Assert.NotNull(storedErr);
        Assert.Contains("Stored", storedErr);

        // 大小写不敏感重名条目
        string dupPath = Path.Combine(_paths.MapsDir, "Dup.cok");
        new CokBuilder()
            .Asset("Ok.MapMetadata", CokTestData.Utf8WithBom(CokTestData.MapJson("Ok", Area57Km, [EnLocGuid])), MapMetaGuid)
            .Raw("extra.txt", [1])
            .Raw("EXTRA.TXT", [2])
            .Save(dupPath);
        string? dupErr = MapLocaleEditor.VerifyWrittenPackage(dupPath, "Ok", [], []);
        Assert.NotNull(dupErr);
        Assert.Contains("duplicate", dupErr);
    }

    private static byte[] MakeOfficialLoc(string localeId, params (string Key, string Value)[] entries)
    {
        Assert.True(LocaleAssetReader.TryCreateOfficialDocument(localeId, out LocaleAssetDocument? doc));
        foreach ((string key, string value) in entries)
            doc = LocaleAssetReader.WithKeyUpdated(doc!, key, value);
        return LocaleAssetReader.Write(doc!);
    }

    private static byte[] ReadBytes(ZipArchiveEntry entry)
    {
        using var ms = new MemoryStream();
        using Stream s = entry.Open();
        s.CopyTo(ms);
        return ms.ToArray();
    }
}
