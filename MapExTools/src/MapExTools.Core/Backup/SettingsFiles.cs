using System.Text;
using MapExTools.Core.Coc;
using MapExTools.Core.Paths;

namespace MapExTools.Core.Backup;

/// <summary>一个设置文件的状态。</summary>
public enum SettingsFileState
{
    /// <summary>游戏读得出来。</summary>
    Good,

    /// <summary>已损坏：内容为空或只写了一半。游戏会整份丢弃，改用默认值。</summary>
    Damaged,

    /// <summary>暂时读不到（被占用或没有权限），好坏未知。</summary>
    Unreadable,
}

/// <summary>游戏用户目录里的一个设置文件。</summary>
/// <param name="RelativePath">相对游戏用户目录的路径，用 <c>/</c> 分隔，也是它在备份包里的名字。</param>
public sealed record SettingsFile(string RelativePath, SettingsFileState State, byte[] Content, DateTime LastWriteTime);

/// <summary>
/// 游戏与各模组的设置文件（.coc）：游戏用户目录根下的，以及 <c>ModsSettings</c> 里的。
/// </summary>
public static class SettingsFiles
{
    /// <summary>
    /// 游戏的 <c>UserState</c>：上次存档、看过的教程、新建地图时的选项。几乎每局都会变，但不是玩家调的设置。
    /// </summary>
    public const string UserStateFile = "UserState.coc";

    private const string Extension = ".coc";
    private const string ModsSettingsDir = "ModsSettings";
    private const string LastSaveKey = "lastSaveGameMetadata";

    private static readonly char[] s_invalidNameChars = Path.GetInvalidFileNameChars();

    public static bool IsUserState(string relativePath) =>
        string.Equals(relativePath, UserStateFile, StringComparison.OrdinalIgnoreCase);

    /// <summary>读出全部设置文件。跳过的目录和文件与游戏一致，见 <see cref="UserDataFiles"/>。</summary>
    public static IReadOnlyList<SettingsFile> Read(string userDataRoot)
    {
        ArgumentException.ThrowIfNullOrEmpty(userDataRoot);

        var paths = new List<string>();
        try
        {
            if (Directory.Exists(userDataRoot))
                paths.AddRange(Directory.EnumerateFiles(userDataRoot));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 与游戏一致：目录读不了就跳过
        }

        paths.AddRange(UserDataFiles.Enumerate(Path.Combine(userDataRoot, ModsSettingsDir), [Extension]));

        return paths
            .Select(path => (Path: path, Relative: Path.GetRelativePath(userDataRoot, path).Replace(Path.DirectorySeparatorChar, '/')))
            .Where(f => IsSettingsPath(f.Relative))
            .OrderBy(f => f.Relative, StringComparer.OrdinalIgnoreCase)
            .Select(f => ReadFile(f.Path, f.Relative))
            .ToList();
    }

    /// <summary>
    /// 这个相对路径是不是设置文件：只认用户目录根下与 <c>ModsSettings/</c> 里的 .coc。
    /// 恢复时玩家可以选任意 ZIP，条目名也用它检查，保证不会写到别处。
    /// </summary>
    public static bool IsSettingsPath(string relativePath)
    {
        ArgumentNullException.ThrowIfNull(relativePath);

        string[] parts = relativePath.Split('/');
        return parts[^1].EndsWith(Extension, StringComparison.OrdinalIgnoreCase)
            && (parts.Length == 1 || string.Equals(parts[0], ModsSettingsDir, StringComparison.OrdinalIgnoreCase))
            && parts.All(IsPlainName);
    }

    /// <summary>
    /// 游戏读不读得出这份内容。规则与游戏的 <c>COCParser</c> 相同：找到 <c>{</c> 后数到配对的 <c>}</c>，
    /// 到结尾还没配对就抛异常，整份丢弃。缺逗号、取值写错之类不在这里判断，免得误报其他模组的文件。
    /// <para>空文件游戏不报错，但没有可存的内容时它会删掉文件，留下空文件只能是没写完。</para>
    /// </summary>
    public static bool IsReadable(byte[] content)
    {
        string text = Decode(content);
        return !CocParser.IsBlank(text) && HasCompleteBlocks(text);
    }

    /// <summary>两份内容里的设置是否相同。文件里有多个块时，游戏每次写出的块次序都可能不同，所以按块名排好再比。</summary>
    public static bool SameSettings(byte[] left, byte[] right) =>
        left.AsSpan().SequenceEqual(right) || string.Equals(Normalize(left), Normalize(right), StringComparison.Ordinal);

    /// <summary>
    /// 去掉 <see cref="UserStateFile"/> 里记着的上次存档。备份总比最近的存档旧，照搬回去的话，
    /// 主菜单的"继续游戏"会悄悄读进更早的存档；没有这一项时只是不显示"继续游戏"。内容解析不了时返回 null。
    /// </summary>
    public static byte[]? WithoutLastSave(byte[] content)
    {
        string text = Decode(content);
        try
        {
            foreach (CocBlock block in CocParser.ParseBlocks(text))
            {
                IReadOnlyList<CocEntry> entries = CocParser.ParseEntries(text, block);
                for (int i = 0; i < entries.Count; i++)
                {
                    if (entries[i].Key != LastSaveKey)
                        continue;

                    // 连同一个逗号去掉：后面还有别的项时删到下一项开头，是最后一项时从上一项末尾删起
                    int start = i > 0 && i == entries.Count - 1 ? entries[i - 1].End : entries[i].KeyStart;
                    int end = i < entries.Count - 1 ? entries[i + 1].KeyStart : entries[i].End;
                    return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text.Remove(start, end - start));
                }
            }
        }
        catch (CocFormatException)
        {
            return null;
        }

        return content;
    }

    private static SettingsFile ReadFile(string path, string relativePath)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            byte[] content = buffer.ToArray();
            return new SettingsFile(relativePath, IsReadable(content) ? SettingsFileState.Good : SettingsFileState.Damaged,
                content, File.GetLastWriteTime(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new SettingsFile(relativePath, SettingsFileState.Unreadable, [], default);
        }
    }

    /// <summary>普通的文件或目录名：不含路径符号，不是 <c>.</c>／<c>..</c>，也不是游戏会跳过的名字。</summary>
    private static bool IsPlainName(string name) =>
        name.Length > 0 && !UserDataFiles.IsSkipped(name) && name.IndexOfAny(s_invalidNameChars) < 0 && name[^1] is not (' ' or '.');

    /// <summary>与游戏一样用 <see cref="StreamReader"/> 的默认方式解码（UTF-8，认 BOM）。</summary>
    private static string Decode(byte[] content)
    {
        using var reader = new StreamReader(new MemoryStream(content));
        return reader.ReadToEnd();
    }

    private static bool HasCompleteBlocks(string text)
    {
        int i = 0;
        while (true)
        {
            while (i < text.Length && CocParser.IsWhitespace(text[i]))
                i++;
            if (i >= text.Length)
                return true;

            i = text.IndexOf('{', i);
            if (i < 0)
                return false;

            i++;
            int depth = 1;
            bool inString = false;
            bool escaped = false;
            for (; i < text.Length && depth > 0; i++)
            {
                char c = text[i];

                // 游戏跳过空白时不清除转义标记，照做才能与它的结果一致
                if (CocParser.IsWhitespace(c))
                    continue;

                if (c == '{' && !inString)
                    depth++;
                else if (c == '}' && !inString)
                    depth--;
                else if (c == '"' && !escaped)
                    inString = !inString;
                escaped = c == '\\' && !escaped;
            }

            if (depth > 0)
                return false;
        }
    }

    private static string Normalize(byte[] content)
    {
        string text = Decode(content);
        try
        {
            return string.Join('\n', CocParser.ParseBlocks(text)
                .Select(b => b.Name + text[b.Open..(b.Close + 1)])
                .Order(StringComparer.Ordinal));
        }
        catch (CocFormatException)
        {
            return text;
        }
    }
}
