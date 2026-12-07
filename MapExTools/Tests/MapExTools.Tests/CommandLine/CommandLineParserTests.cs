using MapExTools.Core.CommandLine;
using MapExTools.Core.Localization;
using MapExtPDX;

namespace MapExTools.Tests.CommandLine;

public class CommandLineParserTests
{
    private static CommandLineOptions Parse(params string[] args) => CommandLineParser.Parse(args);

    private static CommandLineException Fails(params string[] args) =>
        Assert.Throws<CommandLineException>(() => CommandLineParser.Parse(args));

    [Fact]
    public void NoArguments_OpensWindow()
    {
        CommandLineOptions options = Parse();
        Assert.False(options.IsCommandMode);
        Assert.Empty(options.Settings);
        Assert.Null(options.Language);
        Assert.Null(options.UserData);
        Assert.Null(options.GameProcess);
    }

    [Fact]
    public void ModifiersOnly_StillOpenWindow()
    {
        CommandLineOptions options = Parse("--lang", "zh", "--user-data=D:\\UD", "--GAME-PROCESS", "pwsh.exe");
        Assert.False(options.IsCommandMode);
        Assert.Equal(UiLanguage.SimplifiedChinese, options.Language);
        Assert.Equal(@"D:\UD", options.UserData);
        Assert.Equal("pwsh", options.GameProcess);
    }

    [Theory]
    [InlineData("--show")]
    [InlineData("--reset")]
    [InlineData("--launch")]
    [InlineData("--check-conflicts")]
    [InlineData("--check-integrity")]
    [InlineData("--list-playsets")]
    [InlineData("--list-mods")]
    [InlineData("--help")]
    [InlineData("-h")]
    [InlineData("-?")]
    [InlineData("/?")]
    [InlineData("--SHOW")]
    public void Flags_AreCommandMode(string flag)
    {
        Assert.True(Parse(flag).IsCommandMode);
    }

    [Fact]
    public void Flags_SetTheirProperty()
    {
        CommandLineOptions options = Parse("--show", "--reset", "--launch", "--check-conflicts", "--check-integrity", "--list-playsets", "--list-mods", "--playset", "MySet", "--activate-playset", "TargetSet", "--help");
        Assert.True(options.Show);
        Assert.True(options.Reset);
        Assert.True(options.Launch);
        Assert.True(options.CheckConflicts);
        Assert.True(options.CheckIntegrity);
        Assert.True(options.ListPlaysets);
        Assert.True(options.ListMods);
        Assert.Equal("MySet", options.Playset);
        Assert.Equal("TargetSet", options.ActivatePlayset);
        Assert.True(options.Help);
    }

    [Fact]
    public void CheckIntegrity_AllowsPlaysetTarget_AndRejectsValuesOrDuplicates()
    {
        CommandLineOptions opt = Parse("--check-integrity", "--playset", "MySet");
        Assert.True(opt.IsCommandMode);
        Assert.True(opt.CheckIntegrity);
        Assert.Equal("MySet", opt.Playset);

        Assert.Equal(CommandLineErrorKind.UnexpectedValue, Fails("--check-integrity=1").Kind);
        Assert.Equal(CommandLineErrorKind.Duplicate, Fails("--check-integrity", "--CHECK-INTEGRITY").Kind);
    }

    [Fact]
    public void ActivatePlayset_IsCommandMode_AndSupportsEqualsSyntax()
    {
        CommandLineOptions a = Parse("--activate-playset", "My Set");
        Assert.True(a.IsCommandMode);
        Assert.Equal("My Set", a.ActivatePlayset);

        CommandLineOptions b = Parse("--ACTIVATE-PLAYSET=ps-2");
        Assert.True(b.IsCommandMode);
        Assert.Equal("ps-2", b.ActivatePlayset);
    }

    [Theory]
    [InlineData("modeb", "ModeB")]
    [InlineData("ModeC", "ModeC")]
    [InlineData("NONE", "None")]
    [InlineData(" ModeD ", "ModeD")]
    public void Mode_IsCaseInsensitive_AndCanonical(string value, string expected)
    {
        Assert.Equal(expected, Parse("--mode", value).Settings[StartupKeys.ModeKey]);
        Assert.Equal(expected, Parse("--mode=" + value).Settings[StartupKeys.ModeKey]);
    }

    public static TheoryData<string, string> BoolOptions()
    {
        var data = new TheoryData<string, string>();
        foreach (SettingOption option in CommandLineParser.SettingOptions)
        {
            if (option.Key.Kind == StartupKeyKind.Bool)
                data.Add(option.Name, option.Key.Name);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(BoolOptions))]
    public void BoolOptions_OnOff(string option, string key)
    {
        Assert.Equal(true, Parse(option, "on").Settings[key]);
        Assert.Equal(false, Parse(option + "=OFF").Settings[key]);
        Assert.Equal(CommandLineErrorKind.InvalidValue, Fails(option, "true").Kind);
    }

    [Fact]
    public void SettingOptions_CoverEveryStartupKeyInOrder()
    {
        Assert.Equal(StartupKeys.Keys.Select(k => k.Name), CommandLineParser.SettingOptions.Select(o => o.Key.Name));
        Assert.Equal(CommandLineParser.SettingOptions.Count, CommandLineParser.SettingOptions.Select(o => o.Name).Distinct().Count());
    }

    [Fact]
    public void SeveralSettings()
    {
        CommandLineOptions options = Parse("--mode", "ModeB", "--demand", "off", "--disable-load-game-validation=on");
        Assert.True(options.IsCommandMode);
        Assert.Equal(3, options.Settings.Count);
        Assert.Equal(false, options.Settings["EnableDemandEcoSystem"]);
        Assert.Equal(true, options.Settings["DisableLoadGameValidation"]);
    }

    [Theory]
    [InlineData("en", "en-US")]
    [InlineData("EN-us", "en-US")]
    [InlineData("zh-CN", "zh-HANS")]
    [InlineData("zh-hans", "zh-HANS")]
    [InlineData("zh-TW", "zh-HANT")]
    [InlineData("ZH-HANT", "zh-HANT")]
    [InlineData("fr", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void NormalizeLanguage(string? value, string? expected)
    {
        Assert.Equal(expected, CommandLineParser.NormalizeLanguage(value));
    }

    [Theory]
    [InlineData(CommandLineErrorKind.Unknown, "--foo")]
    [InlineData(CommandLineErrorKind.Unknown, "foo")]
    [InlineData(CommandLineErrorKind.Unknown, "-x")]
    [InlineData(CommandLineErrorKind.Unknown, "--")]
    [InlineData(CommandLineErrorKind.MissingValue, "--mode")]
    [InlineData(CommandLineErrorKind.MissingValue, "--mode", "--show")]
    [InlineData(CommandLineErrorKind.MissingValue, "--user-data")]
    [InlineData(CommandLineErrorKind.InvalidValue, "--mode", "ModeX")]
    [InlineData(CommandLineErrorKind.InvalidValue, "--mode=")]
    [InlineData(CommandLineErrorKind.InvalidValue, "--demand", "maybe")]
    [InlineData(CommandLineErrorKind.InvalidValue, "--lang", "fr")]
    [InlineData(CommandLineErrorKind.InvalidValue, "--user-data", " ")]
    [InlineData(CommandLineErrorKind.InvalidValue, "--game-process", @"C:\x\pwsh.exe")]
    [InlineData(CommandLineErrorKind.InvalidValue, "--game-process", ".exe")]
    [InlineData(CommandLineErrorKind.UnexpectedValue, "--show=1")]
    [InlineData(CommandLineErrorKind.UnexpectedValue, "--launch=yes")]
    [InlineData(CommandLineErrorKind.UnexpectedValue, "--check-conflicts=1")]
    [InlineData(CommandLineErrorKind.UnexpectedValue, "--list-playsets=1")]
    [InlineData(CommandLineErrorKind.UnexpectedValue, "--list-mods=1")]
    [InlineData(CommandLineErrorKind.MissingValue, "--playset")]
    [InlineData(CommandLineErrorKind.InvalidValue, "--playset", "   ")]
    [InlineData(CommandLineErrorKind.MissingValue, "--activate-playset")]
    [InlineData(CommandLineErrorKind.InvalidValue, "--activate-playset", "   ")]
    [InlineData(CommandLineErrorKind.InvalidValue, "--activate-playset=")]
    [InlineData(CommandLineErrorKind.RequiresOption, "--playset", "OtherSet")]
    [InlineData(CommandLineErrorKind.RequiresOption, "--playset", "OtherSet", "--launch")]
    [InlineData(CommandLineErrorKind.RequiresOption, "--playset", "OtherSet", "--mode", "ModeA")]
    [InlineData(CommandLineErrorKind.Duplicate, "--mode", "ModeA", "--MODE", "ModeB")]
    [InlineData(CommandLineErrorKind.Duplicate, "--show", "--show")]
    [InlineData(CommandLineErrorKind.Duplicate, "--check-conflicts", "--check-conflicts")]
    [InlineData(CommandLineErrorKind.Duplicate, "--playset", "A", "--playset", "B", "--list-mods")]
    [InlineData(CommandLineErrorKind.Duplicate, "--activate-playset", "A", "--activate-playset", "B")]
    public void Errors(CommandLineErrorKind kind, params string[] args)
    {
        Assert.Equal(kind, Fails(args).Kind);
    }

    [Fact]
    public void ErrorMessage_IsLocalized_AndNamesTheOption()
    {
        CommandLineException ex = Fails("--mode", "ModeX");
        Assert.Equal("--mode", ex.Option);
        Assert.Equal("ModeX", ex.Value);
        Assert.Equal("Invalid value for --mode: 'ModeX'", ex.Message);
        Assert.Equal("选项 --mode 的取值无效：'ModeX'", ex.GetMessage(UiLanguage.SimplifiedChinese));
        Assert.Equal("不认识的选项：--Foo", Fails("--Foo").GetMessage(UiLanguage.SimplifiedChinese));
    }

    [Fact]
    public void PeekOptions_FindsLanguageAndUserDataInBadArguments()
    {
        Assert.Equal(("zh-HANT", @"D:\UD"), CommandLineParser.PeekOptions(["--mode", "ModeX", "--LANG=zh-tw", "--user-data", @"D:\UD"]));
        Assert.Equal((null, null), CommandLineParser.PeekOptions(["--lang", "fr", "--user-data"]));
        Assert.Equal(("zh-HANS", null), CommandLineParser.PeekOptions(["--user-data", "--lang", "zh"]));
        Assert.Equal(((string?)null, (string?)null), CommandLineParser.PeekOptions([]));
    }

    [Fact]
    public void PackageOperations_ParseValidOptions_IncludingEmptyAndLeadingDashValues()
    {
        CommandLineOptions rename = CommandLineParser.Parse(["--rename-save", "Saves/a.cok", "--new-name=--foo", "--lang", "zh", "--user-data", @"D:\UD", "--game-process", "NoGame"]);
        Assert.True(rename.IsCommandMode);
        Assert.True(rename.HasPackageOperation);
        Assert.Equal("Saves/a.cok", rename.RenameSave);
        Assert.Equal("--foo", rename.NewName);

        CommandLineOptions prefix = CommandLineParser.Parse(["--prefix-save-mode", "Saves/a.cok"]);
        Assert.True(prefix.IsCommandMode);
        Assert.Equal("Saves/a.cok", prefix.PrefixSaveMode);

        // 区分未传（null）与显式空串（""）
        CommandLineOptions editClear = CommandLineParser.Parse(["--edit-map", "Maps/m.cok", "--map-title="]);
        Assert.True(editClear.IsCommandMode);
        Assert.Equal("Maps/m.cok", editClear.EditMap);
        Assert.Null(editClear.MapLocale);
        Assert.Equal(string.Empty, editClear.MapTitle);
        Assert.Null(editClear.MapDesc);

        CommandLineOptions editEmptyArg = CommandLineParser.Parse(["--edit-map", "Maps/m.cok", "--map-locale", "en-US", "--map-desc", ""]);
        Assert.Equal("en-US", editEmptyArg.MapLocale);
        Assert.Null(editEmptyArg.MapTitle);
        Assert.Equal(string.Empty, editEmptyArg.MapDesc);

        // --help 优先不报依赖或互斥错误
        Assert.True(CommandLineParser.Parse(["--help", "--rename-save", "a.cok", "--show"]).Help);
    }

    [Theory]
    [InlineData(CommandLineErrorKind.RequiresOption, "--rename-save", "Saves/a.cok")]
    [InlineData(CommandLineErrorKind.RequiresOption, "--new-name", "Foo")]
    [InlineData(CommandLineErrorKind.RequiresOption, "--edit-map", "Maps/m.cok")]
    [InlineData(CommandLineErrorKind.RequiresOption, "--edit-map", "Maps/m.cok", "--map-locale", "en-US")]
    [InlineData(CommandLineErrorKind.RequiresOption, "--map-locale", "en-US")]
    [InlineData(CommandLineErrorKind.RequiresOption, "--map-title", "T")]
    [InlineData(CommandLineErrorKind.RequiresOption, "--map-desc", "D")]
    [InlineData(CommandLineErrorKind.MutuallyExclusive, "--rename-save", "a.cok", "--new-name", "b", "--prefix-save-mode", "a.cok")]
    [InlineData(CommandLineErrorKind.MutuallyExclusive, "--rename-save", "a.cok", "--new-name", "b", "--edit-map", "m.cok", "--map-title", "T")]
    [InlineData(CommandLineErrorKind.MutuallyExclusive, "--prefix-save-mode", "a.cok", "--edit-map", "m.cok", "--map-title", "T")]
    [InlineData(CommandLineErrorKind.MutuallyExclusive, "--rename-save", "a.cok", "--new-name", "b", "--show")]
    [InlineData(CommandLineErrorKind.MutuallyExclusive, "--rename-save", "a.cok", "--new-name", "b", "--reset")]
    [InlineData(CommandLineErrorKind.MutuallyExclusive, "--rename-save", "a.cok", "--new-name", "b", "--mode", "ModeA")]
    [InlineData(CommandLineErrorKind.MutuallyExclusive, "--prefix-save-mode", "a.cok", "--launch")]
    [InlineData(CommandLineErrorKind.MutuallyExclusive, "--prefix-save-mode", "a.cok", "--activate-playset", "Default")]
    [InlineData(CommandLineErrorKind.MutuallyExclusive, "--edit-map", "m.cok", "--map-title", "T", "--check-conflicts")]
    [InlineData(CommandLineErrorKind.MutuallyExclusive, "--edit-map", "m.cok", "--map-title", "T", "--check-integrity")]
    [InlineData(CommandLineErrorKind.MutuallyExclusive, "--edit-map", "m.cok", "--map-title", "T", "--list-playsets")]
    [InlineData(CommandLineErrorKind.MutuallyExclusive, "--edit-map", "m.cok", "--map-title", "T", "--list-mods")]
    [InlineData(CommandLineErrorKind.MissingValue, "--rename-save", "a.cok", "--new-name", "--foo")]
    [InlineData(CommandLineErrorKind.InvalidValue, "--rename-save", "   ", "--new-name", "b")]
    [InlineData(CommandLineErrorKind.InvalidValue, "--map-locale", " ", "--edit-map", "m.cok", "--map-title", "T")]
    public void PackageOperations_Errors(CommandLineErrorKind kind, params string[] args)
    {
        Assert.Equal(kind, Fails(args).Kind);
    }

    [Fact]
    public void ModToggle_RepeatableCommaSeparated_DedupesAndCombinesWithPlaysetAndSettings()
    {
        CommandLineOptions opts = CommandLineParser.Parse(
        [
            "--playset", "Main",
            "--enable-mod", "100, 200",
            "--enable-mod=200,300",
            "--disable-mod", "400",
            "--disable-mod", "500,400",
            "--mode", "ModeA",
            "--launch",
        ]);

        Assert.True(opts.IsCommandMode);
        Assert.True(opts.HasModToggle);
        Assert.Equal("Main", opts.Playset);
        Assert.Equal(["100", "200", "300"], opts.EnableMods);
        Assert.Equal(["400", "500"], opts.DisableMods);
        Assert.True(opts.Launch);
        Assert.Equal("ModeA", opts.Settings["PatchModeChoice"]);
    }

    [Theory]
    [InlineData(CommandLineErrorKind.InvalidValue, "--enable-mod", "0")]
    [InlineData(CommandLineErrorKind.InvalidValue, "--enable-mod", "01")]
    [InlineData(CommandLineErrorKind.InvalidValue, "--enable-mod", "-5")]
    [InlineData(CommandLineErrorKind.InvalidValue, "--enable-mod", "abc")]
    [InlineData(CommandLineErrorKind.InvalidValue, "--enable-mod", "100,")]
    [InlineData(CommandLineErrorKind.InvalidValue, "--disable-mod", ",100")]
    [InlineData(CommandLineErrorKind.InvalidValue, "--disable-mod", "   ")]
    [InlineData(CommandLineErrorKind.InvalidValue, "--enable-mod", "100", "--disable-mod", "100")]
    [InlineData(CommandLineErrorKind.InvalidValue, "--enable-mod", "10,20", "--disable-mod", "30,20")]
    [InlineData(CommandLineErrorKind.MutuallyExclusive, "--enable-mod", "100", "--activate-playset", "Main")]
    [InlineData(CommandLineErrorKind.MutuallyExclusive, "--disable-mod", "100", "--activate-playset", "Main")]
    [InlineData(CommandLineErrorKind.MutuallyExclusive, "--enable-mod", "100", "--rename-save", "Saves/a.cok", "--new-name", "b")]
    [InlineData(CommandLineErrorKind.MutuallyExclusive, "--disable-mod", "100", "--prefix-save-mode", "Saves/a.cok")]
    [InlineData(CommandLineErrorKind.MutuallyExclusive, "--enable-mod", "100", "--edit-map", "Maps/m.cok", "--map-title", "T")]
    public void ModToggle_Errors(CommandLineErrorKind kind, params string[] args)
    {
        CommandLineException ex = Fails(args);
        Assert.Equal(kind, ex.Kind);
        Assert.False(string.IsNullOrWhiteSpace(ex.GetMessage(UiLanguage.SimplifiedChinese)));
    }
}
