using System.Text;
using MapExTools.Core.Backup;

namespace MapExTools.Tests.Backup;

/// <summary>设置文件的枚举、好坏判断与内容比较。</summary>
public sealed class SettingsFilesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "MapExTools.Tests", "SettingsFiles_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    private static string? Text(byte[]? content) => content == null ? null : Encoding.UTF8.GetString(content);

    private void Write(string relativePath, string text)
    {
        string path = Path.Combine(_root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    // === 好坏判断 ===

    [Theory]
    [InlineData("General\r\n{\n    \"a\": 1\n}\r\n")]
    [InlineData("A\r\n{\n}\r\nB\r\n{\n    \"b\": [1, {\"c\": 2}]\n}\r\n")]
    [InlineData("A\n{\"p\": \"C:\\\\dir\\\\\", \"q\": \"}\\\"{\"}")]
    [InlineData("\uFEFFA\n{\"名字\": \"城市\"}")]
    // 缺逗号、取值写错不算损坏：游戏切得出这个块，其余的设置照样有用
    [InlineData("A\n{\"a\": 1 \"b\": what}")]
    public void IsReadable_CompleteBlocks(string text)
    {
        Assert.True(SettingsFiles.IsReadable(Bytes(text)));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" \r\n\t")]
    [InlineData("\0\0\0\0")]
    [InlineData("General")]
    [InlineData("General\r\n{")]
    [InlineData("General\r\n{\n    \"a\": \"x}\r\n")]
    [InlineData("A\r\n{\n}\r\nB\r\n{\n    \"b\": 1\n")]
    public void IsReadable_EmptyOrHalfWritten_IsFalse(string text)
    {
        Assert.False(SettingsFiles.IsReadable(Bytes(text)));
    }

    [Fact]
    public void IsReadable_EveryTruncationOfSingleBlock_IsFalse()
    {
        const string text = "General\r\n{\n    \"path\": \"C:\\\\a}\\\"b\",\n    \"list\": [\n        {\"x\": 1}\n    ]\n}";
        Assert.True(SettingsFiles.IsReadable(Bytes(text)));

        for (int length = 0; length < text.Length; length++)
            Assert.False(SettingsFiles.IsReadable(Bytes(text[..length])), $"截到 {length} 个字符");
    }

    // === 内容比较 ===

    [Fact]
    public void SameSettings_IgnoresBlockOrder_ButNotValues()
    {
        byte[] ab = Bytes("A\r\n{\n    \"a\": 1\n}\r\nB\r\n{\n    \"b\": 2\n}\r\n");
        byte[] ba = Bytes("B\r\n{\n    \"b\": 2\n}\r\nA\r\n{\n    \"a\": 1\n}\r\n");
        byte[] changed = Bytes("B\r\n{\n    \"b\": 3\n}\r\nA\r\n{\n    \"a\": 1\n}\r\n");
        byte[] fewer = Bytes("A\r\n{\n    \"a\": 1\n}\r\n");

        Assert.True(SettingsFiles.SameSettings(ab, ba));
        Assert.False(SettingsFiles.SameSettings(ab, changed));
        Assert.False(SettingsFiles.SameSettings(ab, fewer));
    }

    // === 上次存档 ===

    [Theory]
    [InlineData("U\r\n{\n    \"lastSaveGameMetadata\": \"x\",\n    \"b\": 1\n}\r\n", "U\r\n{\n    \"b\": 1\n}\r\n")]
    [InlineData("U\r\n{\n    \"a\": 1,\n    \"lastSaveGameMetadata\": \"x\",\n    \"b\": 2\n}\r\n", "U\r\n{\n    \"a\": 1,\n    \"b\": 2\n}\r\n")]
    [InlineData("U\r\n{\n    \"a\": 1,\n    \"lastSaveGameMetadata\": \"x\"\n}\r\n", "U\r\n{\n    \"a\": 1\n}\r\n")]
    [InlineData("U\r\n{\n    \"lastSaveGameMetadata\": \"x\"\n}\r\n", "U\r\n{\n    \n}\r\n")]
    [InlineData("U\r\n{\n    \"a\": \"lastSaveGameMetadata\"\n}\r\n", "U\r\n{\n    \"a\": \"lastSaveGameMetadata\"\n}\r\n")]
    [InlineData("U\r\n{\n    \"a\": \n}\r\n", null)]
    public void WithoutLastSave_RemovesOnlyThatEntry(string text, string? expected)
    {
        Assert.Equal(expected, Text(SettingsFiles.WithoutLastSave(Bytes(text))));
    }

    // === 路径 ===

    [Theory]
    [InlineData("Settings.coc", true)]
    [InlineData("Image Overlay.coc", true)]
    [InlineData("ModsSettings/StarQ/A.coc", true)]
    [InlineData("modssettings/A.COC", true)]
    [InlineData("ModsSettings/A.json", false)]
    [InlineData("Mods/A.coc", false)]
    [InlineData("../Settings.coc", false)]
    [InlineData("ModsSettings/../../Settings.coc", false)]
    [InlineData("ModsSettings/..\\..\\Settings.coc", false)]
    [InlineData("/Settings.coc", false)]
    [InlineData("C:/Settings.coc", false)]
    [InlineData("C:Settings.coc", false)]
    [InlineData("ModsSettings//A.coc", false)]
    [InlineData("ModsSettings/A./A.coc", false)]
    [InlineData("ModsSettings/.old/A.coc", false)]
    [InlineData("~Settings.coc", false)]
    [InlineData(".coc", false)]
    [InlineData("", false)]
    public void IsSettingsPath(string path, bool expected)
    {
        Assert.Equal(expected, SettingsFiles.IsSettingsPath(path));
    }

    // === 读取 ===

    [Fact]
    public void Read_FindsRootAndModsSettings_WithState()
    {
        Write("Settings.coc", "A\n{}");
        Write("Editor.coc", "");
        Write("~old.coc", "A\n{}");
        Write("Settings.coc.bad", "A\n{");
        Write("ModsSettings/B/B.coc", "B\n{");
        Write("ModsSettings/B/Deep/C.COC", "C\n{}");
        Write("ModsSettings/B/data.json", "{}");
        Write("ModsSettings/.old/D.coc", "D\n{}");
        Write("Mods/E/E.coc", "E\n{}");
        Write("Saves/F.coc", "F\n{}");
        Write("Locked.coc", "L\n{}");

        using var locked = new FileStream(Path.Combine(_root, "Locked.coc"), FileMode.Open, FileAccess.Read, FileShare.None);
        IReadOnlyList<SettingsFile> files = SettingsFiles.Read(_root);

        Assert.Equal(
            [
                ("Editor.coc", SettingsFileState.Damaged),
                ("Locked.coc", SettingsFileState.Unreadable),
                ("ModsSettings/B/B.coc", SettingsFileState.Damaged),
                ("ModsSettings/B/Deep/C.COC", SettingsFileState.Good),
                ("Settings.coc", SettingsFileState.Good),
            ],
            files.Select(f => (f.RelativePath, f.State)));
        Assert.Equal("A\n{}", Text(files[^1].Content));
    }

    [Fact]
    public void Read_MissingRoot_IsEmpty()
    {
        Assert.Empty(SettingsFiles.Read(_root));
    }
}
