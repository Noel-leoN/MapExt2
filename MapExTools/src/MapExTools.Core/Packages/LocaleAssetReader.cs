using System.Text;

namespace MapExTools.Core.Packages;

/// <summary>一个 <c>.loc</c> 文件的只读摘要：语言 id（如 <c>zh-HANS</c>）与文案键值（宽容读取）。</summary>
public sealed record LocaleAssetData(string LocaleId, IReadOnlyDictionary<string, string> Entries);

/// <summary>官方语言的 <c>.loc</c> 文件头定义（取自 CS2 <c>1.7.0f1</c> <c>Cities2_Data\Content\Game\Locale.cok</c>）。</summary>
public sealed record OfficialLocaleHeader(
    string LocaleId,
    string SystemLanguage,
    string LocalizedName,
    ushort Version = 1);

/// <summary>严格解析 <c>.loc</c> 时的失败原因（异常文件只读不写，避免破坏原内容）。</summary>
public enum LocaleAssetReadError
{
    None,
    Truncated,
    InvalidUtf8,
    EntryCountOutOfRange,
    IndexCountOutOfRange,
    DuplicateEntryKey,
    DuplicateIndexKey,
    TrailingBytes,
    FormatError,
}

/// <summary>
/// 完整的 <c>.loc</c> 文档模型（对应 <c>LocaleAsset.Load/Save</c>）。
/// 词条与索引计数均按文件原顺序保存，确保未改动的条目写回后逐字节一致。
/// </summary>
public sealed record LocaleAssetDocument(
    ushort Version,
    string SystemLanguage,
    string LocaleId,
    string LocalizedName,
    IReadOnlyList<KeyValuePair<string, string>> Entries,
    IReadOnlyList<KeyValuePair<string, int>> IndexCounts);

/// <summary>严格解析 <c>.loc</c> 的结果。</summary>
public sealed record LocaleAssetReadResult(
    LocaleAssetDocument? Document,
    LocaleAssetReadError Error,
    string? Detail = null)
{
    public bool IsSuccess => Document != null && Error == LocaleAssetReadError.None;
}

/// <summary>
/// 读写游戏的 <c>.loc</c> 本地化资产（<c>LocaleAsset.Save</c> 用 <c>BinaryWriter</c> 写出）：
/// 版本 u16、系统语言名、语言 id、语言自称，再是 int32 条数与成对的键、值字符串，
/// 最后是 int32 索引计数条数与成对的键、int32 值。
/// 字符串采用 <c>BinaryWriter</c> 格式：7 位变长长度前缀加 UTF-8 字节。
/// </summary>
public static class LocaleAssetReader
{
    /// <summary>词条与索引计数条数的上限，超过即视为文件损坏，避免按坏长度分配内存。</summary>
    public const int MaxEntries = 1_000_000;

    /// <summary>官方 <c>.loc</c> 文件格式版本。</summary>
    public const ushort DefaultVersion = 1;

    private static readonly UTF8Encoding s_utf8Lenient = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);
    private static readonly UTF8Encoding s_utf8Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// 12 种官方语言白名单与精确头部（2026-12-06 提取自 CS2 <c>1.7.0f1</c> <c>Game\Locale.cok</c>，
    /// 与 11 个非空 DLC <c>Locale.cok</c> 及本地编辑器保存的地图 0 差异）。
    /// 新建 <c>.loc</c> 仅允许使用此白名单，防止污染游戏全局语言菜单或触发 <c>LocalizationManager.AddLocale</c> 异常。
    /// </summary>
    public static IReadOnlyList<OfficialLocaleHeader> OfficialLocales { get; } =
    [
        new("de-DE", "German", "Deutsch"),
        new("en-US", "English", "English"),
        new("es-ES", "Spanish", "Español"),
        new("fr-FR", "French", "Français"),
        new("it-IT", "Italian", "Italiano"),
        new("ja-JP", "Japanese", "日本語"),
        new("ko-KR", "Korean", "한국어"),
        new("pl-PL", "Polish", "Polski"),
        new("pt-BR", "Portuguese", "Português brasileiro"),
        new("ru-RU", "Russian", "Русский"),
        new("zh-HANS", "ChineseSimplified", "汉语"),
        new("zh-HANT", "ChineseTraditional", "繁體中文"),
    ];

    private static readonly Dictionary<string, OfficialLocaleHeader> s_officialById =
        OfficialLocales.ToDictionary(h => h.LocaleId, StringComparer.OrdinalIgnoreCase);

    /// <summary>按 <c>localeId</c>（不分大小写）查询官方语言白名单头部。</summary>
    public static bool TryGetOfficialHeader(string? localeId, out OfficialLocaleHeader? header)
    {
        if (string.IsNullOrWhiteSpace(localeId))
        {
            header = null;
            return false;
        }

        return s_officialById.TryGetValue(localeId.Trim(), out header);
    }

    /// <summary>为官方语言创建一份空的 <c>.loc</c> 文档（<c>version = 1</c>，空词条与空 <c>indexCounts</c>）。</summary>
    public static bool TryCreateOfficialDocument(string? localeId, out LocaleAssetDocument? document)
    {
        if (!TryGetOfficialHeader(localeId, out OfficialLocaleHeader? header) || header == null)
        {
            document = null;
            return false;
        }

        document = new LocaleAssetDocument(
            header.Version,
            header.SystemLanguage,
            header.LocaleId,
            header.LocalizedName,
            [],
            []);
        return true;
    }

    /// <summary>宽容解析 <c>.loc</c> 的语言 id 与词条（列表展示用）；格式不对时返回 null。</summary>
    public static LocaleAssetData? TryRead(ReadOnlySpan<byte> data)
    {
        try
        {
            using var stream = new MemoryStream(data.ToArray(), writable: false);
            using var reader = new BinaryReader(stream, s_utf8Lenient);
            reader.ReadUInt16();
            reader.ReadString(); // 系统语言名，如 ChineseSimplified
            string localeId = reader.ReadString();
            reader.ReadString(); // 语言自称

            int count = reader.ReadInt32();
            if (count < 0 || count > MaxEntries)
                return null;

            var entries = new Dictionary<string, string>(Math.Min(count, 1024), StringComparer.Ordinal);
            for (int i = 0; i < count; i++)
            {
                string key = reader.ReadString();
                entries[key] = reader.ReadString(); // 与游戏一致：重复的键以后一个为准
            }

            return new LocaleAssetData(localeId, entries);
        }
        catch (Exception ex) when (ex is EndOfStreamException or IOException or FormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// 严格解析完整 <c>.loc</c>（编辑与回读自检用）：
    /// 拒绝非法 UTF-8、重复词条键、重复索引键、越界计数与尾部多余字节，以保证往返逐字节一致。
    /// </summary>
    public static LocaleAssetReadResult TryReadStrict(ReadOnlySpan<byte> data)
    {
        try
        {
            using var stream = new MemoryStream(data.ToArray(), writable: false);
            using var reader = new BinaryReader(stream, s_utf8Strict);

            ushort version = reader.ReadUInt16();
            string systemLanguage = reader.ReadString();
            string localeId = reader.ReadString();
            string localizedName = reader.ReadString();
            if (string.IsNullOrWhiteSpace(localeId))
                return new LocaleAssetReadResult(null, LocaleAssetReadError.FormatError, "empty localeId");

            int entryCount = reader.ReadInt32();
            if (entryCount < 0 || entryCount > MaxEntries)
                return new LocaleAssetReadResult(null, LocaleAssetReadError.EntryCountOutOfRange, entryCount.ToString());

            var entries = new List<KeyValuePair<string, string>>(Math.Min(entryCount, 1024));
            var seenEntryKeys = new HashSet<string>(Math.Min(entryCount, 1024), StringComparer.Ordinal);
            for (int i = 0; i < entryCount; i++)
            {
                string key = reader.ReadString();
                string value = reader.ReadString();
                if (!seenEntryKeys.Add(key))
                    return new LocaleAssetReadResult(null, LocaleAssetReadError.DuplicateEntryKey, key);
                entries.Add(new KeyValuePair<string, string>(key, value));
            }

            int indexCount = reader.ReadInt32();
            if (indexCount < 0 || indexCount > MaxEntries)
                return new LocaleAssetReadResult(null, LocaleAssetReadError.IndexCountOutOfRange, indexCount.ToString());

            var indexCounts = new List<KeyValuePair<string, int>>(Math.Min(indexCount, 256));
            var seenIndexKeys = new HashSet<string>(Math.Min(indexCount, 256), StringComparer.Ordinal);
            for (int i = 0; i < indexCount; i++)
            {
                string key = reader.ReadString();
                int value = reader.ReadInt32();
                if (!seenIndexKeys.Add(key))
                    return new LocaleAssetReadResult(null, LocaleAssetReadError.DuplicateIndexKey, key);
                indexCounts.Add(new KeyValuePair<string, int>(key, value));
            }

            long remaining = stream.Length - stream.Position;
            if (remaining != 0)
                return new LocaleAssetReadResult(null, LocaleAssetReadError.TrailingBytes, remaining.ToString());

            var doc = new LocaleAssetDocument(version, systemLanguage, localeId, localizedName, entries, indexCounts);
            return new LocaleAssetReadResult(doc, LocaleAssetReadError.None);
        }
        catch (DecoderFallbackException ex)
        {
            return new LocaleAssetReadResult(null, LocaleAssetReadError.InvalidUtf8, ex.Message);
        }
        catch (ArgumentException ex)
        {
            return new LocaleAssetReadResult(null, LocaleAssetReadError.InvalidUtf8, ex.Message);
        }
        catch (EndOfStreamException ex)
        {
            return new LocaleAssetReadResult(null, LocaleAssetReadError.Truncated, ex.Message);
        }
        catch (Exception ex) when (ex is FormatException or IOException)
        {
            return new LocaleAssetReadResult(null, LocaleAssetReadError.FormatError, ex.Message);
        }
    }

    /// <summary>按 <c>LocaleAsset.Save</c> 二进制格式写出完整 <c>.loc</c>，保留原版本、头部与条目顺序。</summary>
    public static byte[] Write(LocaleAssetDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(document.SystemLanguage);
        ArgumentException.ThrowIfNullOrWhiteSpace(document.LocaleId);
        ArgumentNullException.ThrowIfNull(document.LocalizedName);
        ArgumentNullException.ThrowIfNull(document.Entries);
        ArgumentNullException.ThrowIfNull(document.IndexCounts);

        if (document.Entries.Count > MaxEntries)
            throw new ArgumentOutOfRangeException(nameof(document), $"entry count exceeds {MaxEntries}");
        if (document.IndexCounts.Count > MaxEntries)
            throw new ArgumentOutOfRangeException(nameof(document), $"indexCounts count exceeds {MaxEntries}");

        var seenEntries = new HashSet<string>(document.Entries.Count, StringComparer.Ordinal);
        foreach (KeyValuePair<string, string> entry in document.Entries)
        {
            ArgumentNullException.ThrowIfNull(entry.Key);
            ArgumentNullException.ThrowIfNull(entry.Value);
            if (!seenEntries.Add(entry.Key))
                throw new ArgumentException($"duplicate entry key: {entry.Key}", nameof(document));
        }

        var seenIndices = new HashSet<string>(document.IndexCounts.Count, StringComparer.Ordinal);
        foreach (KeyValuePair<string, int> item in document.IndexCounts)
        {
            ArgumentNullException.ThrowIfNull(item.Key);
            if (!seenIndices.Add(item.Key))
                throw new ArgumentException($"duplicate index key: {item.Key}", nameof(document));
        }

        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, s_utf8Strict, leaveOpen: true))
        {
            writer.Write(document.Version);
            writer.Write(document.SystemLanguage);
            writer.Write(document.LocaleId);
            writer.Write(document.LocalizedName);

            writer.Write(document.Entries.Count);
            foreach (KeyValuePair<string, string> entry in document.Entries)
            {
                writer.Write(entry.Key);
                writer.Write(entry.Value);
            }

            writer.Write(document.IndexCounts.Count);
            foreach (KeyValuePair<string, int> item in document.IndexCounts)
            {
                writer.Write(item.Key);
                writer.Write(item.Value);
            }
        }

        return stream.ToArray();
    }

    /// <summary>在有序词条列表中查找键（序数区分大小写）。</summary>
    public static bool TryGetEntry(LocaleAssetDocument document, string key, out string? value)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(key);

        foreach (KeyValuePair<string, string> entry in document.Entries)
        {
            if (string.Equals(entry.Key, key, StringComparison.Ordinal))
            {
                value = entry.Value;
                return true;
            }
        }

        value = null;
        return false;
    }

    /// <summary>
    /// 返回更新单个键后的新文档：<paramref name="value"/> 为 <c>null</c> 时删键；
    /// 非 <c>null</c> 且键已存在时原位替换以保持顺序；不存在时追加到末尾。
    /// 若无变化则直接返回原实例。
    /// </summary>
    public static LocaleAssetDocument WithKeyUpdated(LocaleAssetDocument document, string key, string? value)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(key);

        int existingIndex = -1;
        for (int i = 0; i < document.Entries.Count; i++)
        {
            if (string.Equals(document.Entries[i].Key, key, StringComparison.Ordinal))
            {
                existingIndex = i;
                break;
            }
        }

        if (value == null)
        {
            if (existingIndex < 0)
                return document;

            var removed = new List<KeyValuePair<string, string>>(document.Entries.Count - 1);
            for (int i = 0; i < document.Entries.Count; i++)
            {
                if (i != existingIndex)
                    removed.Add(document.Entries[i]);
            }

            return document with { Entries = removed };
        }

        if (existingIndex >= 0)
        {
            if (string.Equals(document.Entries[existingIndex].Value, value, StringComparison.Ordinal))
                return document;

            var replaced = new List<KeyValuePair<string, string>>(document.Entries);
            replaced[existingIndex] = new KeyValuePair<string, string>(key, value);
            return document with { Entries = replaced };
        }

        var appended = new List<KeyValuePair<string, string>>(document.Entries.Count + 1);
        appended.AddRange(document.Entries);
        appended.Add(new KeyValuePair<string, string>(key, value));
        return document with { Entries = appended };
    }
}
