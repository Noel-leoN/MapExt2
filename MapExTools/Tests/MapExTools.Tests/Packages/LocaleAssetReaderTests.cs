using System.Text;
using MapExTools.Core.Packages;

namespace MapExTools.Tests.Packages;

/// <summary>.loc 二进制格式读写与 12 种官方语言头部白名单（<c>LocaleAsset.Load/Save</c>，契约 W6 / W7.1）。</summary>
public sealed class LocaleAssetReaderTests
{
    [Fact]
    public void TryRead_ReadsLocaleIdAndEntries()
    {
        byte[] data = CokTestData.Locale("zh-HANS", new Dictionary<string, string>
        {
            ["Maps.MAP_TITLE[AFLAT57km]"] = "平原 57 公里",
            ["Maps.MAP_DESCRIPTION[AFLAT57km]"] = "说明",
        });

        LocaleAssetData? locale = LocaleAssetReader.TryRead(data);

        Assert.NotNull(locale);
        Assert.Equal("zh-HANS", locale.LocaleId);
        Assert.Equal("平原 57 公里", locale.Entries["Maps.MAP_TITLE[AFLAT57km]"]);
        Assert.Equal(2, locale.Entries.Count);
    }

    [Fact]
    public void TryRead_Truncated_ReturnsNull()
    {
        byte[] data = CokTestData.Locale("en-US", new Dictionary<string, string> { ["Maps.MAP_TITLE[A]"] = "Alpha" });

        Assert.Null(LocaleAssetReader.TryRead(data[..^8]));
        Assert.Null(LocaleAssetReader.TryRead([]));
    }

    [Fact]
    public void TryRead_NegativeCount_ReturnsNull()
    {
        byte[] data = CokTestData.Locale("en-US", new Dictionary<string, string>());
        // 条数字段在末尾索引计数（4 字节）之前
        data[^8] = 0xFF;
        data[^7] = 0xFF;
        data[^6] = 0xFF;
        data[^5] = 0xFF;

        Assert.Null(LocaleAssetReader.TryRead(data));
    }

    /// <summary>
    /// 2026-12-06 提取自 CS2 1.7.0f1 <c>Cities2_Data\Content\Game\Locale.cok</c>（与 11 个非空 DLC 及本地地图 0 差异）。
    /// </summary>
    [Theory]
    [InlineData("de-DE", "German", "44 65 75 74 73 63 68")]
    [InlineData("en-US", "English", "45 6E 67 6C 69 73 68")]
    [InlineData("es-ES", "Spanish", "45 73 70 61 C3 B1 6F 6C")]
    [InlineData("fr-FR", "French", "46 72 61 6E C3 A7 61 69 73")]
    [InlineData("it-IT", "Italian", "49 74 61 6C 69 61 6E 6F")]
    [InlineData("ja-JP", "Japanese", "E6 97 A5 E6 9C AC E8 AA 9E")]
    [InlineData("ko-KR", "Korean", "ED 95 9C EA B5 AD EC 96 B4")]
    [InlineData("pl-PL", "Polish", "50 6F 6C 73 6B 69")]
    [InlineData("pt-BR", "Portuguese", "50 6F 72 74 75 67 75 C3 AA 73 20 62 72 61 73 69 6C 65 69 72 6F")]
    [InlineData("ru-RU", "Russian", "D0 A0 D1 83 D1 81 D1 81 D0 BA D0 B8 D0 B9")]
    [InlineData("zh-HANS", "ChineseSimplified", "E6 B1 89 E8 AF AD")]
    [InlineData("zh-HANT", "ChineseTraditional", "E7 B9 81 E9 AB 94 E4 B8 AD E6 96 87")]
    public void OfficialLocales_MatchGameLocaleCokFixture(string localeId, string expectedSystemLanguage, string expectedUtf8Hex)
    {
        Assert.Equal(12, LocaleAssetReader.OfficialLocales.Count);
        Assert.True(LocaleAssetReader.TryGetOfficialHeader(localeId, out OfficialLocaleHeader? header));
        Assert.NotNull(header);
        Assert.Equal((ushort)1, header.Version);
        Assert.Equal(localeId, header.LocaleId);
        Assert.Equal(expectedSystemLanguage, header.SystemLanguage);
        Assert.Equal(expectedUtf8Hex, BitConverter.ToString(Encoding.UTF8.GetBytes(header.LocalizedName)).Replace('-', ' '));
    }

    [Fact]
    public void TryGetOfficialHeader_IsCaseInsensitive_AndRejectsNonOfficial()
    {
        Assert.True(LocaleAssetReader.TryCreateOfficialDocument("  zh-hans ", out LocaleAssetDocument? doc));
        Assert.NotNull(doc);
        Assert.Equal("zh-HANS", doc.LocaleId);
        Assert.Equal("ChineseSimplified", doc.SystemLanguage);
        Assert.Equal("汉语", doc.LocalizedName);
        Assert.Equal((ushort)1, doc.Version);
        Assert.Empty(doc.Entries);
        Assert.Empty(doc.IndexCounts);

        foreach (string bad in new[] { "", " ", "zh-CN", "zh-TW", "en-GB", "xx-YY", "pt-PT" })
        {
            Assert.False(LocaleAssetReader.TryGetOfficialHeader(bad, out _));
            Assert.False(LocaleAssetReader.TryCreateOfficialDocument(bad, out _));
        }
    }

    [Fact]
    public void TryReadStrict_AndWrite_ByteExactRoundTrip_WithNonEmptyIndexCounts()
    {
        byte[] raw = BuildRawLocale(
            version: 2,
            systemLanguage: "ChineseSimplified",
            localeId: "zh-HANS",
            localizedName: "汉语",
            entries:
            [
                new("Z.LastKey", "最后"),
                new("Maps.MAP_TITLE[MyMap]", "江城 57km"),
                new("A.FirstKey", "第一行\n第二行"),
            ],
            indexCounts:
            [
                new("Assets.NAME", 42),
                new("Chirper.MSG", 7),
            ]);

        LocaleAssetReadResult result = LocaleAssetReader.TryReadStrict(raw);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Document);
        Assert.Equal((ushort)2, result.Document.Version);
        Assert.Equal(["Z.LastKey", "Maps.MAP_TITLE[MyMap]", "A.FirstKey"], result.Document.Entries.Select(e => e.Key));
        Assert.Equal(["Assets.NAME", "Chirper.MSG"], result.Document.IndexCounts.Select(e => e.Key));

        byte[] written = LocaleAssetReader.Write(result.Document);
        Assert.Equal(raw, written);
    }

    [Fact]
    public void WithKeyUpdated_PreservesOrderOnReplaceRemoveAndAppend()
    {
        var doc = new LocaleAssetDocument(
            1, "English", "en-US", "English",
            [new("K1", "V1"), new("K2", "V2"), new("K3", "V3")],
            [new("Idx", 3)]);

        Assert.Same(doc, LocaleAssetReader.WithKeyUpdated(doc, "K2", "V2"));
        Assert.Same(doc, LocaleAssetReader.WithKeyUpdated(doc, "Missing", null));

        LocaleAssetDocument replaced = LocaleAssetReader.WithKeyUpdated(doc, "K2", "V2-new");
        Assert.Equal([new("K1", "V1"), new("K2", "V2-new"), new("K3", "V3")], replaced.Entries);

        LocaleAssetDocument removed = LocaleAssetReader.WithKeyUpdated(replaced, "K2", null);
        Assert.Equal([new("K1", "V1"), new("K3", "V3")], removed.Entries);

        LocaleAssetDocument appended = LocaleAssetReader.WithKeyUpdated(removed, "K4", "V4");
        Assert.Equal([new("K1", "V1"), new("K3", "V3"), new("K4", "V4")], appended.Entries);
        Assert.Equal(doc.IndexCounts, appended.IndexCounts);
    }

    [Fact]
    public void TryReadStrict_RejectsDuplicateEntryKey()
    {
        byte[] raw = BuildRawLocale(1, "English", "en-US", "English",
            [new("Maps.MAP_TITLE[A]", "One"), new("Maps.MAP_TITLE[A]", "Two")], []);

        LocaleAssetReadResult result = LocaleAssetReader.TryReadStrict(raw);

        Assert.False(result.IsSuccess);
        Assert.Equal(LocaleAssetReadError.DuplicateEntryKey, result.Error);
        // 宽容只读仍兼容后写覆盖
        LocaleAssetData? lenient = LocaleAssetReader.TryRead(raw);
        Assert.NotNull(lenient);
        Assert.Equal("Two", lenient.Entries["Maps.MAP_TITLE[A]"]);
    }

    [Fact]
    public void TryReadStrict_RejectsDuplicateIndexKey()
    {
        byte[] raw = BuildRawLocale(1, "English", "en-US", "English",
            [], [new("Idx", 1), new("Idx", 2)]);

        LocaleAssetReadResult result = LocaleAssetReader.TryReadStrict(raw);

        Assert.False(result.IsSuccess);
        Assert.Equal(LocaleAssetReadError.DuplicateIndexKey, result.Error);
    }

    [Fact]
    public void TryReadStrict_RejectsTrailingBytes()
    {
        byte[] raw = BuildRawLocale(1, "English", "en-US", "English", [], []);
        byte[] withTrailing = [.. raw, 0x00];

        LocaleAssetReadResult result = LocaleAssetReader.TryReadStrict(withTrailing);

        Assert.False(result.IsSuccess);
        Assert.Equal(LocaleAssetReadError.TrailingBytes, result.Error);
    }

    [Fact]
    public void TryReadStrict_RejectsInvalidUtf8()
    {
        using var ms = new MemoryStream();
        using (var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
        {
            bw.Write((ushort)1);
            bw.Write("English");
            bw.Write("en-US");
            bw.Write("English");
            bw.Write(1);
            bw.Write("Maps.MAP_TITLE[A]");
            // 长度 2 的非法 UTF-8 字节序列
            bw.Write((byte)2);
            bw.Write((byte)0xFF);
            bw.Write((byte)0xFE);
            bw.Write(0);
        }

        LocaleAssetReadResult result = LocaleAssetReader.TryReadStrict(ms.ToArray());

        Assert.False(result.IsSuccess);
        Assert.Equal(LocaleAssetReadError.InvalidUtf8, result.Error);
    }

    [Fact]
    public void TryReadStrict_RejectsNegativeOrHugeIndexCount()
    {
        byte[] neg = BuildRawLocale(1, "English", "en-US", "English", [], []);
        neg[^4] = 0xFF;
        neg[^3] = 0xFF;
        neg[^2] = 0xFF;
        neg[^1] = 0xFF;
        Assert.Equal(LocaleAssetReadError.IndexCountOutOfRange, LocaleAssetReader.TryReadStrict(neg).Error);

        using var ms = new MemoryStream();
        using (var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
        {
            bw.Write((ushort)1);
            bw.Write("English");
            bw.Write("en-US");
            bw.Write("English");
            bw.Write(0);
            bw.Write(LocaleAssetReader.MaxEntries + 1);
        }

        Assert.Equal(LocaleAssetReadError.IndexCountOutOfRange, LocaleAssetReader.TryReadStrict(ms.ToArray()).Error);
    }

    private static byte[] BuildRawLocale(
        ushort version,
        string systemLanguage,
        string localeId,
        string localizedName,
        IReadOnlyList<KeyValuePair<string, string>> entries,
        IReadOnlyList<KeyValuePair<string, int>> indexCounts)
    {
        using var ms = new MemoryStream();
        using (var bw = new BinaryWriter(ms, new UTF8Encoding(false), leaveOpen: true))
        {
            bw.Write(version);
            bw.Write(systemLanguage);
            bw.Write(localeId);
            bw.Write(localizedName);
            bw.Write(entries.Count);
            foreach (KeyValuePair<string, string> e in entries)
            {
                bw.Write(e.Key);
                bw.Write(e.Value);
            }

            bw.Write(indexCounts.Count);
            foreach (KeyValuePair<string, int> idx in indexCounts)
            {
                bw.Write(idx.Key);
                bw.Write(idx.Value);
            }
        }

        return ms.ToArray();
    }
}
