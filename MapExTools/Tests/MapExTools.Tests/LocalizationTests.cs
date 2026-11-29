using System.Globalization;
using System.Text.RegularExpressions;
using MapExTools.Core.Localization;

namespace MapExTools.Tests;

public partial class LocalizationTests
{
    [GeneratedRegex(@"\{(\d+)[^}]*\}")]
    private static partial Regex PlaceholderRegex();

    public static TheoryData<string> AllKeys()
    {
        var data = new TheoryData<string>();
        foreach (string key in Strings.Keys)
            data.Add(key);
        return data;
    }

    [Theory]
    [MemberData(nameof(AllKeys))]
    public void EveryKey_HasThreeNonEmptyVersionsWithSamePlaceholders(string key)
    {
        IReadOnlyList<string> values = Strings.GetAll(key);
        Assert.Equal(UiLanguage.All.Count, values.Count);
        Assert.All(values, v => Assert.False(string.IsNullOrWhiteSpace(v)));

        string Placeholders(string s) => string.Join(",", PlaceholderRegex().Matches(s).Select(m => m.Groups[1].Value).Order());
        string english = Placeholders(values[0]);
        Assert.All(values, v => Assert.Equal(english, Placeholders(v)));
    }

    [Fact]
    public void Get_UnknownKey_ReturnsKey()
    {
        Assert.Equal("No.Such.Key", Strings.Get(UiLanguage.English, "No.Such.Key"));
    }

    [Fact]
    public void Get_UnknownLanguage_FallsBackToEnglish()
    {
        Assert.Equal(Strings.Get(UiLanguage.English, "Tab.Logs"), Strings.Get("fr-FR", "Tab.Logs"));
    }

    [Fact]
    public void Get_LanguageIsCaseInsensitive()
    {
        Assert.Equal(Strings.Get(UiLanguage.SimplifiedChinese, "Tab.Logs"), Strings.Get("zh-hans", "Tab.Logs"));
        Assert.Equal(Strings.Get(UiLanguage.TraditionalChinese, "Tab.Logs"), Strings.Get("ZH-HANT", "Tab.Logs"));
        Assert.Equal(1, UiLanguage.IndexOf("zh-hans"));
        Assert.Equal(2, UiLanguage.IndexOf("zh-hant"));
    }

    [Theory]
    [InlineData("zh-HANS", "zh-HANS")]
    [InlineData("ZH-hant", "zh-HANT")]
    [InlineData(" en-us ", "en-US")]
    [InlineData("zh-CN", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Normalize(string? input, string? expected)
    {
        Assert.Equal(expected, UiLanguage.Normalize(input));
    }

    [Theory]
    [InlineData("zh-CN", "zh-HANS")]
    [InlineData("zh-SG", "zh-HANS")]
    [InlineData("zh-Hans", "zh-HANS")]
    [InlineData("zh-TW", "zh-HANT")]
    [InlineData("zh-HK", "zh-HANT")]
    [InlineData("zh-MO", "zh-HANT")]
    [InlineData("zh-Hant", "zh-HANT")]
    [InlineData("zh", "zh-HANS")]
    [InlineData("en-GB", "en-US")]
    [InlineData("ja-JP", "en-US")]
    public void FromCulture(string culture, string expected)
    {
        Assert.Equal(expected, UiLanguage.FromCulture(CultureInfo.GetCultureInfo(culture)));
    }

    // === 文案守卫（界面文案整改计划 Phase 4.3）===
    // 逐键检查三语文案。设置项名称（Startup.Key.*）照抄游戏内原文（D3-B），不在检查范围。
    // 已知、待后续阶段修正的条目列在 s_pendingExceptions（键名＋词）；修正后要从名单里删掉。

    private const string SettingNamePrefix = "Startup.Key.";

    private static readonly string[] s_hansForbidden =
        ["「", "」", "『", "』", "知情", "落盘", "工作设定", "薄包", "档头", "会话", "仅只读", "用户配置目录", "文件夹", "设定", "Playset"];

    private static readonly string[] s_hantForbidden = ["優化", "性能", "報錯", "校驗", "響應", "代碼", "補丁", "“", "”"];

    /// <summary>英文里不应出现的中文标点；…—–×·●→ 属英文常规排版符号，不在其列。</summary>
    private const string EnglishForbiddenPunctuation = "，。；：？！（）【】「」『』“”‘’、～";

    private static readonly HashSet<(string Key, string Word)> s_pendingExceptions =
    [
        // Phase 3.5：检出说明改写
        ("Integrity.Find.HarmonyWrongTfm", "薄包"),
        // Phase 3.6：冲突预检去术语
        ("Conflicts.OffdiskNote", "落盘"),
        // Phase 5.4：会话 → 本次运行
        ("Logs.Summary", "会话"),
        ("Logs.Applied", "会话"),
        ("Logs.AppliedMissing", "会话"),
        ("Logs.Conflicts.AutoDisabled", "会话"),
        ("Logs.GateNone", "会话"),
        ("Conflicts.Find.UnpatchAllDispose", "会话"),
        // Phase 6.1：繁中大陆用语
        ("Launch.Block.SteamNotRunning", "報錯"),
        ("Launch.ConfirmSteamFallback", "報錯"),
        ("Conflicts.Find.CrossPhaseSchedule", "報錯"),
        ("Conflicts.Impact.CrossPhase", "報錯"),
        ("Cli.Usage.Footer", "代碼"),
        ("Options.Cat.Performance", "性能"),
        ("Options.Group.TerrainWater", "優化"),
        ("Startup.Tip.isEnableEconomyFix", "優化"),
        ("Startup.Tip.EnableJobSearchEcoSystem", "優化"),
        ("Startup.Tip.EnableHouseholdPropertyEcoSystem", "優化"),
        ("Startup.Tip.EnableResourceBuyerEcoSystem", "優化"),
        ("Startup.Tip.EmergencyMaxCost", "響應"),
        ("Conflicts.Find.ReplacedSystemPatch", "補丁"),
        ("Conflicts.Find.HarmonyOverlap", "補丁"),
        ("Conflicts.Find.UnpatchAllHard", "補丁"),
        ("Conflicts.Find.UnpatchAllCallback", "補丁"),
        ("Conflicts.Impact.UnpatchAll", "補丁"),
        ("Conflicts.Activate.ConfirmPendingMapEx", "校驗"),
        ("Integrity.Find.HarmonyUnofficial", "校驗"),
    ];

    [Fact]
    public void Copy_SimplifiedChinese_UsesUnifiedTermsAndPunctuation() =>
        AssertNoForbiddenWords(UiLanguage.IndexOf(UiLanguage.SimplifiedChinese), s_hansForbidden);

    [Fact]
    public void Copy_TraditionalChinese_AvoidsMainlandTermsAndCurlyQuotes() =>
        AssertNoForbiddenWords(UiLanguage.IndexOf(UiLanguage.TraditionalChinese), s_hantForbidden);

    [Fact]
    public void Copy_English_HasNoCjkCharactersOrFullWidthPunctuation()
    {
        var violations = new List<string>();
        foreach (string key in CheckedKeys())
        {
            string english = Strings.GetAll(key)[UiLanguage.IndexOf(UiLanguage.English)];
            foreach (char c in english)
            {
                if (!IsCjkOrFullWidth(c))
                    continue;
                violations.Add($"{key}: {c}");
                break;
            }
        }

        if (violations.Count > 0)
            Assert.Fail("英文文案出现中日韩字符或全角标点：" + Environment.NewLine + string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void Copy_AllLanguages_AvoidLargerMap()
    {
        List<string> violations = Strings.Keys
            .Where(key => Strings.GetAll(key).Any(v => v.Contains("Larger Map", StringComparison.OrdinalIgnoreCase)))
            .ToList();

        if (violations.Count > 0)
            Assert.Fail("文案出现 Larger Map：" + string.Join("、", violations));
    }

    [Fact]
    public void Copy_PendingExceptions_AreStillNeeded()
    {
        var keys = new HashSet<string>(Strings.Keys, StringComparer.Ordinal);
        List<string> stale = s_pendingExceptions
            .Where(e => !keys.Contains(e.Key) || Strings.GetAll(e.Key).All(v => !v.Contains(e.Word, StringComparison.Ordinal)))
            .Select(e => $"{e.Key}: {e.Word}")
            .ToList();

        if (stale.Count > 0)
            Assert.Fail("以下例外已经修正，请从 s_pendingExceptions 删除：" + string.Join("、", stale));
    }

    private static IEnumerable<string> CheckedKeys() =>
        Strings.Keys.Where(key => !key.StartsWith(SettingNamePrefix, StringComparison.Ordinal));

    private static void AssertNoForbiddenWords(int languageIndex, string[] forbidden)
    {
        var violations = new List<string>();
        foreach (string key in CheckedKeys())
        {
            string value = Strings.GetAll(key)[languageIndex];
            foreach (string word in forbidden)
            {
                if (value.Contains(word, StringComparison.Ordinal) && !s_pendingExceptions.Contains((key, word)))
                    violations.Add($"{key}: {word}");
            }
        }

        if (violations.Count > 0)
            Assert.Fail("文案出现禁用写法：" + Environment.NewLine + string.Join(Environment.NewLine, violations));
    }

    /// <summary>中日韩符号与假名（U+3000–U+30FF）、统一表意文字（U+4E00–U+9FFF）、全角 ASCII（U+FF01–U+FF5E）或中文标点。</summary>
    private static bool IsCjkOrFullWidth(char c) =>
        (int)c is (>= 0x3000 and <= 0x30FF) or (>= 0x4E00 and <= 0x9FFF) or (>= 0xFF01 and <= 0xFF5E)
        || EnglishForbiddenPunctuation.Contains(c);
}
