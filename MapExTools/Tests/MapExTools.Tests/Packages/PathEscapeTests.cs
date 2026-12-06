using MapExTools.Core.Packages;

namespace MapExTools.Tests.Packages;

/// <summary>游戏文件名双向转义（契约 W3，对照原版 PathEscapePolicy 与 EscapeUtils）。</summary>
public sealed class PathEscapeTests
{
    [Theory]
    [InlineData('\\', "%5C")]
    [InlineData('/', "%2F")]
    [InlineData(':', "%3A")]
    [InlineData('*', "%2A")]
    [InlineData('?', "%3F")]
    [InlineData('"', "%22")]
    [InlineData('<', "%3C")]
    [InlineData('>', "%3E")]
    [InlineData('|', "%7C")]
    [InlineData('.', "%2E")]
    [InlineData('%', "%25")]
    [InlineData('[', "%5B")]
    [InlineData(']', "%5D")]
    [InlineData('{', "%7B")]
    [InlineData('}', "%7D")]
    [InlineData('#', "%23")]
    public void EscapeAndUnescape_All16ReservedCharacters_RoundTrip(char reserved, string expectedEscaped)
    {
        string raw = reserved.ToString();
        string escaped = PathEscape.EscapeFileName(raw);

        Assert.Equal(expectedEscaped, escaped);
        Assert.Equal(raw, PathEscape.UnescapeFileName(escaped));
    }

    [Fact]
    public void ReservedCharacterTable_HasExactly16Characters()
    {
        Assert.Equal(16, PathEscape.FilenameReservedCharacters.Length);
        Assert.Equal(16, PathEscape.FilenameReservedCharacters.Distinct().Count());
    }

    [Theory]
    [InlineData("[57km] 测试城市 v1.2 #1", "%5B57km%5D 测试城市 v1%2E2 %231")]
    [InlineData("江城 🏙️ (2026)", "江城 🏙️ (2026)")]
    [InlineData("PlainName_01-23", "PlainName_01-23")]
    [InlineData("", "")]
    [InlineData("100% {alpha/beta}", "100%25 %7Balpha%2Fbeta%7D")]
    public void EscapeFileName_PreservesUnicodeAndEscapesOnlyReserved(string raw, string expected)
    {
        string escaped = PathEscape.EscapeFileName(raw);

        Assert.Equal(expected, escaped);
        Assert.Equal(raw, PathEscape.UnescapeFileName(escaped));
    }

    [Fact]
    public void UnescapeFileName_AcceptsLowercaseHex()
    {
        Assert.Equal("[57km] v1.2", PathEscape.UnescapeFileName("%5b57km%5d v1%2e2"));
    }

    [Theory]
    [InlineData("100%")]
    [InlineData("%5B57km%5D 100%")]
    [InlineData("%5B57km%5D %2")]
    [InlineData("%5B57km%5D %2G")]
    [InlineData("%5B57km%5D %G2")]
    [InlineData("%E4%B8%ZZ")]
    [InlineData("%E4%B8%")]
    public void UnescapeFileName_InvalidPercentSequence_ReturnsOriginalUntouched(string input)
    {
        Assert.Equal(input, PathEscape.UnescapeFileName(input));
    }

    [Theory]
    [InlineData("%E4%B8%AD%E6%96%87", "中文")]
    [InlineData("%F0%9F%98%80", "😀")]
    [InlineData("%E4%B8%AD%5B1%5D", "中[1]")]
    [InlineData("prefix_%C3%A9_suffix", "prefix_é_suffix")]
    public void UnescapeFileName_ValidUtf8PercentSequences_DecodesUtf8(string input, string expected)
    {
        Assert.Equal(expected, PathEscape.UnescapeFileName(input));
    }

    [Theory]
    [InlineData("%FF", "%FF")]
    [InlineData("%ff", "%FF")]
    [InlineData("%E4%B8", "%E4%B8")]
    [InlineData("%FF%E4%B8%AD%80", "%FF中%80")]
    [InlineData("%E4%E4%B8%AD", "%E4中")]
    public void UnescapeFileName_InvalidUtf8Bytes_ReEscapesInvalidBytesLikeGame(string input, string expected)
    {
        Assert.Equal(expected, PathEscape.UnescapeFileName(input));
    }

    [Fact]
    public void NullInput_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => PathEscape.EscapeFileName(null!));
        Assert.Throws<ArgumentNullException>(() => PathEscape.UnescapeFileName(null!));
    }
}
