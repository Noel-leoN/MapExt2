using System.Text;

namespace MapExTools.Core.Packages;

/// <summary>
/// 游戏文件名双向转义（纯托管实现，对照 CS2 <c>FileSystemDataSource.PathEscapePolicy</c> 与
/// <c>EscapeUtils</c> 的 <c>EscapeStrategy.Filename</c> 策略）。
/// </summary>
public static class PathEscape
{
    /// <summary>
    /// <c>EscapeStrategy.Filename</c> 的 16 个保留字符（与原版 <c>kReservedFileNameCharacters</c> 一致）。
    /// </summary>
    public const string FilenameReservedCharacters = "\\/:*?\"<>|.%[]{}#";

    private const string HexUpper = "0123456789ABCDEF";

    /// <summary>
    /// 用于反转义非 ASCII 字节块的 UTF-8 解码器：无效字节以空串替换，随后由对齐步骤重新转回大写 <c>%XX</c>，
    /// 与游戏 <c>EscapeUtils.UnescapeString</c>／<c>MatchUTF8Sequence</c> 保持一致。
    /// </summary>
    private static readonly Encoding s_utf8EmptyFallback = Encoding.GetEncoding(
        Encoding.UTF8.CodePage,
        new EncoderReplacementFallback(string.Empty),
        new DecoderReplacementFallback(string.Empty));

    /// <summary>
    /// 按游戏 <c>EscapeStrategy.Filename</c> 规则转义文件名：仅将 16 个 ASCII 保留字符编码为大写 <c>%XX</c>，
    /// 其余字符（含中文与 Emoji 等非 ASCII 字符）原样保留。
    /// </summary>
    public static string EscapeFileName(string input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Length == 0)
            return string.Empty;

        int firstReserved = -1;
        for (int i = 0; i < input.Length; i++)
        {
            if (IsFilenameReserved(input[i]))
            {
                firstReserved = i;
                break;
            }
        }

        if (firstReserved < 0)
            return input;

        var sb = new StringBuilder(input.Length + 8);
        sb.Append(input, 0, firstReserved);
        for (int i = firstReserved; i < input.Length; i++)
        {
            char c = input[i];
            if (IsFilenameReserved(c))
                AppendEscapedByte(sb, (byte)c);
            else
                sb.Append(c);
        }

        return sb.ToString();
    }

    /// <summary>
    /// 反转义游戏文件名。遇到任意非法或残缺的 <c>%</c> 序列时，整串原样返回，不做部分解码
    /// （与游戏 <c>PathEscapePolicy.Unescape</c> 捕获 <c>UriFormatException</c> 后返回原串一致）。
    /// </summary>
    public static string UnescapeFileName(string input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Length == 0)
            return string.Empty;

        int firstPercent = input.IndexOf('%');
        if (firstPercent < 0)
            return input;

        var sb = new StringBuilder(input.Length);
        sb.Append(input, 0, firstPercent);

        byte[]? utf8Buffer = null;
        int i = firstPercent;
        while (i < input.Length)
        {
            char c = input[i];
            if (c != '%')
            {
                sb.Append(c);
                i++;
                continue;
            }

            if (!TryReadHexByte(input, i, out byte firstByte))
                return input;

            if (firstByte <= 0x7F)
            {
                sb.Append((char)firstByte);
                i += 3;
                continue;
            }

            // 连续收集 >= 0x80 的 %XX 字节块，按 UTF-8 解码并对齐保留无效字节
            utf8Buffer ??= new byte[(input.Length - i) / 3 + 1];
            int byteCount = 0;
            utf8Buffer[byteCount++] = firstByte;
            i += 3;

            while (i < input.Length && input[i] == '%')
            {
                if (!TryReadHexByte(input, i, out byte nextByte))
                    return input;

                if (nextByte < 0x80)
                    break;

                utf8Buffer[byteCount++] = nextByte;
                i += 3;
            }

            AppendDecodedUtf8Block(sb, utf8Buffer, byteCount);
        }

        return sb.ToString();
    }

    private static bool IsFilenameReserved(char c) =>
        c <= 0x7F && FilenameReservedCharacters.IndexOf(c) >= 0;

    private static void AppendEscapedByte(StringBuilder sb, byte value)
    {
        sb.Append('%');
        sb.Append(HexUpper[(value >> 4) & 0xF]);
        sb.Append(HexUpper[value & 0xF]);
    }

    private static bool TryReadHexByte(string s, int percentIndex, out byte value)
    {
        if (percentIndex + 2 >= s.Length)
        {
            value = 0;
            return false;
        }

        int hi = HexValue(s[percentIndex + 1]);
        int lo = HexValue(s[percentIndex + 2]);
        if (hi < 0 || lo < 0)
        {
            value = 0;
            return false;
        }

        value = (byte)((hi << 4) | lo);
        return true;
    }

    private static int HexValue(char c) => c switch
    {
        >= '0' and <= '9' => c - '0',
        >= 'A' and <= 'F' => c - 'A' + 10,
        >= 'a' and <= 'f' => c - 'a' + 10,
        _ => -1,
    };

    /// <summary>
    /// 将连续非 ASCII 字节块按 UTF-8 解码，并将无法组成合法 UTF-8 序列的原始字节重新编码为大写 <c>%XX</c>
    /// （对照原版 <c>EscapeUtils.MatchUTF8Sequence</c>）。
    /// </summary>
    private static void AppendDecodedUtf8Block(StringBuilder sb, byte[] bytes, int byteCount)
    {
        string decoded = s_utf8EmptyFallback.GetString(bytes, 0, byteCount);
        Span<byte> charBytes = stackalloc byte[4];
        int bytePos = 0;

        for (int ci = 0; ci < decoded.Length; ci++)
        {
            bool isSurrogatePair = char.IsHighSurrogate(decoded[ci]) && ci + 1 < decoded.Length && char.IsLowSurrogate(decoded[ci + 1]);
            int charLen = isSurrogatePair ? 2 : 1;
            int expectedLen = Encoding.UTF8.GetBytes(decoded.AsSpan(ci, charLen), charBytes);

            while (bytePos < byteCount)
            {
                if (bytes[bytePos] != charBytes[0])
                {
                    AppendEscapedByte(sb, bytes[bytePos++]);
                    continue;
                }

                int matched = 0;
                while (matched < expectedLen && bytePos + matched < byteCount && bytes[bytePos + matched] == charBytes[matched])
                    matched++;

                if (matched == expectedLen)
                    break;

                for (int k = 0; k < matched; k++)
                    AppendEscapedByte(sb, bytes[bytePos++]);
            }

            bytePos += expectedLen;
            sb.Append(decoded[ci]);
            if (isSurrogatePair)
            {
                sb.Append(decoded[ci + 1]);
                ci++;
            }
        }

        while (bytePos < byteCount)
            AppendEscapedByte(sb, bytes[bytePos++]);
    }
}
