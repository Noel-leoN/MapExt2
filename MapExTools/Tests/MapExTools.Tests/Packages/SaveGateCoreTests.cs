using MapExtPDX;
using Conditions = MapExTools.Tests.Packages.SaveGateReferenceModel.Conditions;
using Decision = MapExTools.Tests.Packages.SaveGateReferenceModel.Decision;

namespace MapExTools.Tests.Packages;

/// <summary>
/// 共享判定核心 <see cref="SaveGateCore"/>：界面 9 种判定、闸门动作与 G2 的 5 条边界规则（计划 Phase 1.1），
/// 以及与 <c>838d4e3</c> 闸门判定的等价性（Phase 1.2，基准见 <see cref="SaveGateReferenceModel"/>）。
/// </summary>
public sealed class SaveGateCoreTests
{
    private const double TileArea = 14336.0 * 14336.0;

    private static SaveGateInput Input(int current, bool conversion = false, bool validationDisabled = false,
        bool degraded = false, bool expansion = true, bool convergence = false) =>
        new(current, conversion, validationDisabled, degraded, expansion, convergence);

    private static SaveGateMapInference Map(double ratio) => SaveGateCore.InferMap((float)(ratio * TileArea));

    private static SaveGateResult Save(SaveGateTagKind kind, int savedCv, SaveGateInput input) =>
        SaveGateCore.EvaluateSave(new SaveGateTag(kind, savedCv), input);

    // === 存档分类 ===

    public static TheoryData<string?[]?, SaveGateTagKind, int, string?> ClassifyCases() => new()
    {
        { null, SaveGateTagKind.Vanilla, -1, null },
        { ["SomeOtherMod"], SaveGateTagKind.Vanilla, -1, null },
        // 空条目跳过（838d4e3 的闸门遇到空条目会抛异常）
        { [null, "MapExt2", null], SaveGateTagKind.Legacy, 4, null },
        { ["MapExt2", "MapEXT_CoreValue=8"], SaveGateTagKind.Tagged, 8, "MapEXT_CoreValue=8" },
        { ["MapEXT_CoreValue=2", "MapEXT_CoreValue=4"], SaveGateTagKind.Tagged, 2, "MapEXT_CoreValue=2" },
        { ["MapExt2", "MapEXT_CoreValue=-1"], SaveGateTagKind.Tagged, -1, "MapEXT_CoreValue=-1" },
        { ["MapExt2", "MapEXT_CoreValue=+4"], SaveGateTagKind.Tagged, 4, "MapEXT_CoreValue=+4" },
        // 只认整数：小数点与千分位都算无法解析
        { ["MapExt2", "MapEXT_CoreValue=4.0"], SaveGateTagKind.Unparsable, 0, "MapEXT_CoreValue=4.0" },
        { ["MapExt2", "MapEXT_CoreValue=1,000"], SaveGateTagKind.Unparsable, 0, "MapEXT_CoreValue=1,000" },
        { ["MapExt2", "MapEXT_CoreValue=4abc"], SaveGateTagKind.Unparsable, 0, "MapEXT_CoreValue=4abc" },
    };

    [Theory]
    [MemberData(nameof(ClassifyCases))]
    public void ClassifySave_KindValueAndTagEntry(string?[]? mods, SaveGateTagKind kind, int coreValue, string? tagEntry)
    {
        SaveGateTag tag = SaveGateCore.ClassifySave(mods);

        Assert.Equal(kind, tag.Kind);
        Assert.Equal(coreValue, tag.CoreValue);
        Assert.Equal(tagEntry, tag.TagEntry);
    }

    [Theory]
    [InlineData(SaveGateTagKind.Vanilla, -1, 1, SaveGateCheck.Match)]
    [InlineData(SaveGateTagKind.Vanilla, -1, 4, SaveGateCheck.ModNotUsed)]
    [InlineData(SaveGateTagKind.Legacy, 4, 4, SaveGateCheck.Match)]
    [InlineData(SaveGateTagKind.Legacy, 4, 2, SaveGateCheck.LegacyMismatch)]
    [InlineData(SaveGateTagKind.Tagged, 8, 8, SaveGateCheck.Match)]
    [InlineData(SaveGateTagKind.Tagged, 8, 4, SaveGateCheck.CoreValueMismatch)]
    [InlineData(SaveGateTagKind.Tagged, -1, 1, SaveGateCheck.CoreValueMismatch)]
    [InlineData(SaveGateTagKind.Unparsable, 0, 4, SaveGateCheck.CoreValueMismatch)]
    public void CheckSave(SaveGateTagKind kind, int savedCv, int currentCv, SaveGateCheck expected)
    {
        Assert.Equal(expected, SaveGateCore.CheckSave(new SaveGateTag(kind, savedCv), currentCv));
    }

    // === 读档：G2 判定表（校验开启、未降级、28→57 路由已挂上）===

    [Theory]
    // 原版存档：None 直接读；57／28 km 开了转换就转换，没开先要开启；其余模式拦下
    [InlineData(SaveGateTagKind.Vanilla, -1, 1, false, SaveGateVerdict.Match, SaveGateAction.Allow, SaveGateMessage.None, SaveGateConversion.None, 0, 0, SaveGateHint.None)]
    [InlineData(SaveGateTagKind.Vanilla, -1, 4, true, SaveGateVerdict.Convertible, SaveGateAction.OfferConversion, SaveGateMessage.None, SaveGateConversion.VanillaSave, -1, 4, SaveGateHint.None)]
    [InlineData(SaveGateTagKind.Vanilla, -1, 2, true, SaveGateVerdict.Convertible, SaveGateAction.OfferConversion, SaveGateMessage.None, SaveGateConversion.VanillaSave, -1, 2, SaveGateHint.None)]
    [InlineData(SaveGateTagKind.Vanilla, -1, 4, false, SaveGateVerdict.ConvertibleWhenEnabled, SaveGateAction.Block, SaveGateMessage.EnableConversionFirst, SaveGateConversion.None, 0, 0, SaveGateHint.EnableConversion)]
    [InlineData(SaveGateTagKind.Vanilla, -1, 8, true, SaveGateVerdict.Mismatch, SaveGateAction.Block, SaveGateMessage.ModNotUsed, SaveGateConversion.None, 0, 0, SaveGateHint.None)]
    [InlineData(SaveGateTagKind.Vanilla, -1, 3, false, SaveGateVerdict.Mismatch, SaveGateAction.Block, SaveGateMessage.ModNotUsed, SaveGateConversion.None, 0, 0, SaveGateHint.None)]
    // 旧版存档只在 57 km 下直接读
    [InlineData(SaveGateTagKind.Legacy, 4, 4, false, SaveGateVerdict.Match, SaveGateAction.Allow, SaveGateMessage.None, SaveGateConversion.None, 0, 0, SaveGateHint.None)]
    [InlineData(SaveGateTagKind.Legacy, 4, 2, true, SaveGateVerdict.Mismatch, SaveGateAction.Block, SaveGateMessage.LegacyMismatch, SaveGateConversion.None, 0, 0, SaveGateHint.None)]
    // 带标签：CV=1 存档在 57／28 km 下可转换
    [InlineData(SaveGateTagKind.Tagged, 3, 3, false, SaveGateVerdict.Match, SaveGateAction.Allow, SaveGateMessage.None, SaveGateConversion.None, 0, 0, SaveGateHint.None)]
    [InlineData(SaveGateTagKind.Tagged, 1, 4, true, SaveGateVerdict.Convertible, SaveGateAction.OfferConversion, SaveGateMessage.None, SaveGateConversion.CoreValue1Save, 1, 4, SaveGateHint.None)]
    [InlineData(SaveGateTagKind.Tagged, 1, 2, false, SaveGateVerdict.ConvertibleWhenEnabled, SaveGateAction.Block, SaveGateMessage.Mismatch, SaveGateConversion.None, 0, 0, SaveGateHint.EnableConversion)]
    [InlineData(SaveGateTagKind.Tagged, 1, 8, true, SaveGateVerdict.Mismatch, SaveGateAction.Block, SaveGateMessage.Mismatch, SaveGateConversion.None, 0, 0, SaveGateHint.None)]
    // 28→57 只在 57 km 下
    [InlineData(SaveGateTagKind.Tagged, 2, 4, true, SaveGateVerdict.Convertible, SaveGateAction.OfferConversion, SaveGateMessage.None, SaveGateConversion.CoreValue2Save, 2, 4, SaveGateHint.None)]
    [InlineData(SaveGateTagKind.Tagged, 2, 4, false, SaveGateVerdict.ConvertibleWhenEnabled, SaveGateAction.Block, SaveGateMessage.Mismatch, SaveGateConversion.None, 0, 0, SaveGateHint.EnableConversion)]
    [InlineData(SaveGateTagKind.Tagged, 2, 8, true, SaveGateVerdict.Mismatch, SaveGateAction.Block, SaveGateMessage.Mismatch, SaveGateConversion.None, 0, 0, SaveGateHint.None)]
    [InlineData(SaveGateTagKind.Tagged, 4, 2, true, SaveGateVerdict.Mismatch, SaveGateAction.Block, SaveGateMessage.Mismatch, SaveGateConversion.None, 0, 0, SaveGateHint.None)]
    [InlineData(SaveGateTagKind.Tagged, 16, 8, true, SaveGateVerdict.Mismatch, SaveGateAction.Block, SaveGateMessage.Mismatch, SaveGateConversion.None, 0, 0, SaveGateHint.None)]
    [InlineData(SaveGateTagKind.Unparsable, 0, 4, true, SaveGateVerdict.Mismatch, SaveGateAction.Block, SaveGateMessage.Mismatch, SaveGateConversion.None, 0, 0, SaveGateHint.None)]
    public void EvaluateSave_Table(SaveGateTagKind kind, int savedCv, int currentCv, bool conversion,
        SaveGateVerdict verdict, SaveGateAction action, SaveGateMessage message, SaveGateConversion kindOfConversion,
        int source, int target, SaveGateHint hint)
    {
        SaveGateResult result = Save(kind, savedCv, Input(currentCv, conversion));

        Assert.Equal(verdict, result.Verdict);
        Assert.Equal(action, result.Action);
        Assert.Equal(message, result.Message);
        Assert.Equal(kindOfConversion, result.Conversion);
        Assert.Equal(source, result.SourceCoreValue);
        Assert.Equal(target, result.TargetCoreValue);
        Assert.Equal(hint, result.Hint);
        Assert.False(result.IsModeMismatchIgnored);
    }

    [Fact]
    public void EvaluateSave_LegacyMatchMarksTagging()
    {
        Assert.True(Save(SaveGateTagKind.Legacy, 4, Input(4)).IsLegacyMatch);
        Assert.False(Save(SaveGateTagKind.Tagged, 4, Input(4)).IsLegacyMatch);

        // 降级确认通过后同样要补标签
        SaveGateResult degraded = Save(SaveGateTagKind.Legacy, 4, Input(4, degraded: true));
        Assert.Equal(SaveGateAction.ConfirmDegraded, degraded.Action);
        Assert.True(degraded.IsLegacyMatch);
    }

    // === 开新城：G2 判定表（校验开启、未降级、菜单入口）===

    [Theory]
    [InlineData(16.0, 4, false, SaveGateVerdict.Match, SaveGateAction.Allow, SaveGateMessage.None, SaveGateConversion.None, 0, 0, SaveGateHint.None)]
    [InlineData(1.0, 1, false, SaveGateVerdict.Match, SaveGateAction.Allow, SaveGateMessage.None, SaveGateConversion.None, 0, 0, SaveGateHint.None)]
    // 原版地图在扩展模式：57／28 km 开了转换就转换，否则拉伸；57／28 km 没开转换时提示开启
    [InlineData(1.0, 4, true, SaveGateVerdict.Convertible, SaveGateAction.OfferConversion, SaveGateMessage.None, SaveGateConversion.VanillaMapNewGame, 1, 4, SaveGateHint.None)]
    [InlineData(1.0, 2, true, SaveGateVerdict.Convertible, SaveGateAction.OfferConversion, SaveGateMessage.None, SaveGateConversion.VanillaMapNewGame, 1, 2, SaveGateHint.None)]
    [InlineData(1.0, 4, false, SaveGateVerdict.Stretched, SaveGateAction.StretchWarning, SaveGateMessage.StretchMessageConvertOff, SaveGateConversion.None, 0, 0, SaveGateHint.EnableConversion)]
    [InlineData(1.0, 8, true, SaveGateVerdict.Stretched, SaveGateAction.StretchWarning, SaveGateMessage.StretchMessage, SaveGateConversion.None, 0, 0, SaveGateHint.None)]
    [InlineData(1.0, 3, false, SaveGateVerdict.Stretched, SaveGateAction.StretchWarning, SaveGateMessage.StretchMessage, SaveGateConversion.None, 0, 0, SaveGateHint.None)]
    // 为其他模式制作的地图拦下，包括 None 模式开扩展地图；地图没有 28→57
    [InlineData(64.0, 4, true, SaveGateVerdict.Mismatch, SaveGateAction.Block, SaveGateMessage.MapMismatch, SaveGateConversion.None, 0, 0, SaveGateHint.None)]
    [InlineData(16.0, 1, false, SaveGateVerdict.Mismatch, SaveGateAction.Block, SaveGateMessage.MapMismatch, SaveGateConversion.None, 0, 0, SaveGateHint.None)]
    [InlineData(4.0, 4, true, SaveGateVerdict.Mismatch, SaveGateAction.Block, SaveGateMessage.MapMismatch, SaveGateConversion.None, 0, 0, SaveGateHint.None)]
    // 面积不可信：放行，载入后按地形判
    [InlineData(256.0, 4, false, SaveGateVerdict.Unknown, SaveGateAction.Allow, SaveGateMessage.None, SaveGateConversion.None, 0, 0, SaveGateHint.None)]
    [InlineData(8.0, 2, true, SaveGateVerdict.Unknown, SaveGateAction.Allow, SaveGateMessage.None, SaveGateConversion.None, 0, 0, SaveGateHint.None)]
    public void EvaluateMap_Table(double ratio, int currentCv, bool conversion,
        SaveGateVerdict verdict, SaveGateAction action, SaveGateMessage message, SaveGateConversion kindOfConversion,
        int source, int target, SaveGateHint hint)
    {
        SaveGateResult result = SaveGateCore.EvaluateMap(Map(ratio), Input(currentCv, conversion));

        Assert.Equal(verdict, result.Verdict);
        Assert.Equal(action, result.Action);
        Assert.Equal(message, result.Message);
        Assert.Equal(kindOfConversion, result.Conversion);
        Assert.Equal(source, result.SourceCoreValue);
        Assert.Equal(target, result.TargetCoreValue);
        Assert.Equal(hint, result.Hint);
        Assert.False(result.IsLegacyMatch);
    }

    // === G2-1：未就绪与无效输入 ===

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    [InlineData(0f)]
    [InlineData(-1f)]
    public void Map_NonFiniteOrNonPositiveArea_IsUnknown(float area)
    {
        SaveGateMapInference inference = SaveGateCore.InferMap(area);

        Assert.False(inference.Trusted);
        Assert.Equal(0, inference.CoreValue);
        Assert.Equal(SaveGateVerdict.Unknown, SaveGateCore.EvaluateMap(inference, Input(4)).Verdict);
        Assert.Equal(SaveGateVerdict.Unknown, SaveGateCore.EvaluateMap(inference, Input(1)).Verdict);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(8)]
    public void Save_UnparsableTag_NeverMatchesAMode(int currentCv)
    {
        SaveGateTag tag = SaveGateCore.ClassifySave(["MapExt2", "MapEXT_CoreValue=abc"]);

        Assert.Equal(SaveGateVerdict.Mismatch, SaveGateCore.EvaluateSave(tag, Input(currentCv, conversion: true)).Verdict);
    }

    // === G2-2："禁止读档校验"的不对称语义 ===

    [Theory]
    // 存档：完全跳过校验与转换，开了转换也不出现 Convertible；旧版存档也不补标签
    [InlineData(SaveGateTagKind.Vanilla, -1, 4, false, SaveGateVerdict.Unchecked, SaveGateAction.Allow, true)]
    [InlineData(SaveGateTagKind.Tagged, 2, 4, false, SaveGateVerdict.Unchecked, SaveGateAction.Allow, true)]
    [InlineData(SaveGateTagKind.Tagged, 1, 2, false, SaveGateVerdict.Unchecked, SaveGateAction.Allow, true)]
    [InlineData(SaveGateTagKind.Tagged, 4, 4, false, SaveGateVerdict.Match, SaveGateAction.Allow, false)]
    [InlineData(SaveGateTagKind.Vanilla, -1, 1, false, SaveGateVerdict.Match, SaveGateAction.Allow, false)]
    [InlineData(SaveGateTagKind.Legacy, 4, 4, false, SaveGateVerdict.Match, SaveGateAction.Allow, false)]
    // 扩展模式下降级：一律降级确认
    [InlineData(SaveGateTagKind.Vanilla, -1, 4, true, SaveGateVerdict.DegradedConfirm, SaveGateAction.ConfirmDegraded, true)]
    [InlineData(SaveGateTagKind.Tagged, 4, 4, true, SaveGateVerdict.DegradedConfirm, SaveGateAction.ConfirmDegraded, false)]
    public void ValidationDisabled_Save_SkipsCheckAndConversion(SaveGateTagKind kind, int savedCv, int currentCv, bool degraded,
        SaveGateVerdict verdict, SaveGateAction action, bool mismatchIgnored)
    {
        SaveGateResult result = Save(kind, savedCv, Input(currentCv, conversion: true, validationDisabled: true, degraded: degraded));

        Assert.Equal(verdict, result.Verdict);
        Assert.Equal(action, result.Action);
        Assert.Equal(mismatchIgnored, result.IsModeMismatchIgnored);
        Assert.False(result.IsLegacyMatch);
        Assert.Equal(SaveGateConversion.None, result.Conversion);
    }

    [Theory]
    // 原版地图在扩展模式下完全不受它影响：依次为降级拦下、转换、拉伸
    [InlineData(4, true, true, SaveGateVerdict.DegradedBlocked, SaveGateAction.Block)]
    [InlineData(4, true, false, SaveGateVerdict.Convertible, SaveGateAction.OfferConversion)]
    [InlineData(4, false, false, SaveGateVerdict.Stretched, SaveGateAction.StretchWarning)]
    [InlineData(8, true, false, SaveGateVerdict.Stretched, SaveGateAction.StretchWarning)]
    public void ValidationDisabled_VanillaMap_IsUnaffected(int currentCv, bool conversion, bool degraded,
        SaveGateVerdict verdict, SaveGateAction action)
    {
        SaveGateResult on = SaveGateCore.EvaluateMap(Map(1.0), Input(currentCv, conversion, validationDisabled: false, degraded: degraded));
        SaveGateResult off = SaveGateCore.EvaluateMap(Map(1.0), Input(currentCv, conversion, validationDisabled: true, degraded: degraded));

        Assert.Equal(verdict, off.Verdict);
        Assert.Equal(action, off.Action);
        Assert.Equal(on.Verdict, off.Verdict);
        Assert.Equal(on.Message, off.Message);
        Assert.Equal(on.Hint, off.Hint);
    }

    [Theory]
    [InlineData(false, SaveGateVerdict.Unchecked, SaveGateAction.Allow)]
    [InlineData(true, SaveGateVerdict.DegradedConfirm, SaveGateAction.ConfirmDegraded)]
    public void ValidationDisabled_OtherModeMap_IsAdmitted(bool degraded, SaveGateVerdict verdict, SaveGateAction action)
    {
        SaveGateResult result = SaveGateCore.EvaluateMap(Map(64.0), Input(4, validationDisabled: true, degraded: degraded));

        Assert.Equal(verdict, result.Verdict);
        Assert.Equal(action, result.Action);
        Assert.True(result.IsModeMismatchIgnored);
    }

    // === G2-3：降级的红黄二分，只在扩展模式生效 ===

    public static TheoryData<string, SaveGateVerdict, SaveGateMessage> DegradedCases() => new()
    {
        // 开了转换的可转换存档与任何原版地图：拦下（红）
        { "vanilla-save", SaveGateVerdict.DegradedBlocked, SaveGateMessage.DegradedBlocked },
        { "cv1-save", SaveGateVerdict.DegradedBlocked, SaveGateMessage.DegradedBlocked },
        { "cv2-save", SaveGateVerdict.DegradedBlocked, SaveGateMessage.DegradedBlocked },
        { "vanilla-map", SaveGateVerdict.DegradedBlocked, SaveGateMessage.DegradedVanillaMap },
        // 本来会放行的：降级确认（黄），包括面积不可信的地图
        { "match-save", SaveGateVerdict.DegradedConfirm, SaveGateMessage.None },
        { "match-map", SaveGateVerdict.DegradedConfirm, SaveGateMessage.None },
        { "untrusted-map", SaveGateVerdict.DegradedConfirm, SaveGateMessage.None },
        // 本来就拦下的：照旧
        { "mismatch-save", SaveGateVerdict.Mismatch, SaveGateMessage.Mismatch },
        { "mismatch-map", SaveGateVerdict.Mismatch, SaveGateMessage.MapMismatch },
    };

    [Theory]
    [MemberData(nameof(DegradedCases))]
    public void Degraded_InExpandedMode(string item, SaveGateVerdict verdict, SaveGateMessage message)
    {
        SaveGateResult result = EvaluateItem(item, Input(4, conversion: true, degraded: true));

        Assert.Equal(verdict, result.Verdict);
        Assert.Equal(message, result.Message);
        Assert.Equal(SaveGateConversion.None, result.Conversion);
    }

    [Theory]
    [InlineData("vanilla-save", SaveGateVerdict.Match)]
    [InlineData("vanilla-map", SaveGateVerdict.Match)]
    [InlineData("untrusted-map", SaveGateVerdict.Unknown)]
    [InlineData("mismatch-map", SaveGateVerdict.Mismatch)]
    public void Degraded_InNoneMode_HasNoEffect(string item, SaveGateVerdict verdict)
    {
        Assert.Equal(verdict, EvaluateItem(item, Input(1, conversion: true, degraded: true)).Verdict);
    }

    private static SaveGateResult EvaluateItem(string item, SaveGateInput input) => item switch
    {
        "vanilla-save" => Save(SaveGateTagKind.Vanilla, -1, input),
        "cv1-save" => Save(SaveGateTagKind.Tagged, 1, input),
        "cv2-save" => Save(SaveGateTagKind.Tagged, 2, input),
        "match-save" => Save(SaveGateTagKind.Tagged, input.CurrentCoreValue, input),
        "mismatch-save" => Save(SaveGateTagKind.Tagged, 8, input),
        "vanilla-map" => SaveGateCore.EvaluateMap(Map(1.0), input),
        "match-map" => SaveGateCore.EvaluateMap(Map((double)input.CurrentCoreValue * input.CurrentCoreValue), input),
        "untrusted-map" => SaveGateCore.EvaluateMap(Map(256.0), input),
        "mismatch-map" => SaveGateCore.EvaluateMap(Map(input.CurrentCoreValue == 1 ? 16.0 : 64.0), input),
        _ => throw new ArgumentOutOfRangeException(nameof(item), item, null),
    };

    // === G2-4：28→57 要路由已挂上 ===

    [Theory]
    [InlineData(true, true, SaveGateVerdict.Convertible, SaveGateHint.None)]
    [InlineData(true, false, SaveGateVerdict.ConvertibleWhenEnabled, SaveGateHint.EnableConversion)]
    [InlineData(false, true, SaveGateVerdict.Mismatch, SaveGateHint.None)]
    [InlineData(false, false, SaveGateVerdict.Mismatch, SaveGateHint.None)]
    public void Expansion_RequiresAppliedRoute(bool expansion, bool conversion, SaveGateVerdict verdict, SaveGateHint hint)
    {
        SaveGateResult result = Save(SaveGateTagKind.Tagged, 2, Input(4, conversion, expansion: expansion));

        Assert.Equal(verdict, result.Verdict);
        Assert.Equal(hint, result.Hint);
    }

    // === G2-5：降级时不提示"开启转换" ===

    [Theory]
    [InlineData("vanilla-save")]
    [InlineData("cv1-save")]
    [InlineData("cv2-save")]
    public void Degraded_ConvertibleWhenEnabled_HasNoHint(string item)
    {
        SaveGateResult normal = EvaluateItem(item, Input(4));
        SaveGateResult degraded = EvaluateItem(item, Input(4, degraded: true));

        Assert.Equal(SaveGateVerdict.ConvertibleWhenEnabled, normal.Verdict);
        Assert.Equal(SaveGateHint.EnableConversion, normal.Hint);
        Assert.Equal(SaveGateVerdict.ConvertibleWhenEnabled, degraded.Verdict);
        Assert.Equal(SaveGateHint.None, degraded.Hint);
        Assert.Equal(SaveGateAction.Block, degraded.Action);
    }

    // === 汇合点 ===

    [Theory]
    // 原版地图只拦不放；界面判定仍按菜单口径
    [InlineData(true, false, SaveGateVerdict.Convertible, SaveGateMessage.StretchBlocked, SaveGateHint.None)]
    [InlineData(false, false, SaveGateVerdict.Stretched, SaveGateMessage.StretchBlocked, SaveGateHint.EnableConversion)]
    [InlineData(true, true, SaveGateVerdict.DegradedBlocked, SaveGateMessage.DegradedVanillaMap, SaveGateHint.None)]
    public void Convergence_VanillaMap_OnlyBlocks(bool conversion, bool degraded, SaveGateVerdict verdict, SaveGateMessage message, SaveGateHint hint)
    {
        SaveGateResult result = SaveGateCore.EvaluateMap(Map(1.0), Input(4, conversion, degraded: degraded, convergence: true));

        Assert.Equal(SaveGateAction.Block, result.Action);
        Assert.Equal(verdict, result.Verdict);
        Assert.Equal(message, result.Message);
        Assert.Equal(hint, result.Hint);
    }

    [Fact]
    public void Convergence_DoesNotAffectSaves()
    {
        // 读档在汇合点照常给转换，由闸门外壳改为"请从菜单转换"
        SaveGateResult result = Save(SaveGateTagKind.Vanilla, -1, Input(4, conversion: true, convergence: true));

        Assert.Equal(SaveGateAction.OfferConversion, result.Action);
    }

    // === 文案键 ===

    [Theory]
    [InlineData(SaveGateMessage.None, null)]
    [InlineData(SaveGateMessage.ModNotUsed, "LOAD_VALIDATION.ModNotUsed")]
    [InlineData(SaveGateMessage.EnableConversionFirst, "VANILLA_CONVERT.EnableFirst")]
    [InlineData(SaveGateMessage.Mismatch, "LOAD_VALIDATION.Mismatch")]
    [InlineData(SaveGateMessage.LegacyMismatch, "LOAD_VALIDATION.LegacyMismatch")]
    [InlineData(SaveGateMessage.DegradedBlocked, "SAVE_GATE.DegradedBlocked")]
    [InlineData(SaveGateMessage.DegradedVanillaMap, "SAVE_GATE.DegradedVanillaMap")]
    [InlineData(SaveGateMessage.StretchBlocked, "SAVE_GATE.StretchBlocked")]
    [InlineData(SaveGateMessage.StretchMessage, "SAVE_GATE.StretchMessage")]
    [InlineData(SaveGateMessage.StretchMessageConvertOff, "SAVE_GATE.StretchMessageConvertOff")]
    [InlineData(SaveGateMessage.MapMismatch, "SAVE_GATE.MapMismatch")]
    public void GetMessageKey(SaveGateMessage message, string? key)
    {
        Assert.Equal(key, SaveGateCore.GetMessageKey(message));
    }

    [Fact]
    public void GetMessageKey_CoversEveryMessage()
    {
        string?[] keys = Enum.GetValues<SaveGateMessage>().Where(m => m != SaveGateMessage.None).Select(SaveGateCore.GetMessageKey).ToArray();

        // 不用 DoesNotContain(null, …)：xUnit v3 会把 null 当成空 Span，永远判为"找到"
        Assert.All(keys, key => Assert.False(string.IsNullOrEmpty(key)));
        Assert.Distinct(keys);
    }

    // === 穷举输入（等价性与判定一致性共用）===

    private static readonly string?[]?[] SaveDomain =
    [
        null,
        [],
        ["SomeOtherMod", "Anarchy"],
        ["MapExt2"],
        ["mapext2"],
        ["MapExt2", "mapext_corevalue=8"],
        ["MapExt2", "MapEXT_CoreValue=-1"],
        ["MapExt2", "MapEXT_CoreValue=0"],
        ["MapExt2", "MapEXT_CoreValue=1"],
        ["MapExt2", "MapEXT_CoreValue=2"],
        ["MapExt2", "MapEXT_CoreValue=3"],
        ["MapExt2", "MapEXT_CoreValue=4"],
        ["MapExt2", "MapEXT_CoreValue=8"],
        ["MapExt2", "MapEXT_CoreValue=16"],
        ["MapExt2", "MapEXT_CoreValue= 4 "],
        ["MapEXT_CoreValue=2", "MapEXT_CoreValue=4"],
        ["MapExt2", "MapEXT_CoreValue=abc"],
        ["MapExt2", "MapEXT_CoreValue="],
    ];

    /// <summary>各现行模式、容差内外、不属于现行模式、不大于 0、极大值，以及 NaN 与无穷。</summary>
    private static readonly float[] MapAreaDomain =
    [
        .. new[] { 1, 4, 9, 16, 64, 16 * 1.049, 16 * 0.951, 16 * 1.06, 8, 25, 256, 0, -4 }.Select(r => (float)(r * TileArea)),
        float.MaxValue, float.NaN, float.PositiveInfinity, float.NegativeInfinity,
    ];

    /// <summary>当前 CV 取 0（未就绪）与各现行模式；7 个开关与状态全组合。</summary>
    private static IEnumerable<Conditions> AllConditions()
    {
        foreach (int current in new[] { 0, 1, 2, 3, 4, 8 })
        {
            for (int bits = 0; bits < 1 << 7; bits++)
            {
                yield return new Conditions(current, Bit(bits, 0), Bit(bits, 1), Bit(bits, 2), Bit(bits, 3), Bit(bits, 4),
                    Bit(bits, 5), Bit(bits, 6));
            }
        }

        static bool Bit(int bits, int index) => (bits & (1 << index)) != 0;
    }

    private static SaveGateInput ToInput(Conditions c) =>
        new(c.CurrentCoreValue, c.ConversionEnabled, c.ValidationDisabled, c.SessionDegraded, c.ExpansionApplied, c.AtConvergence);

    /// <summary>
    /// 按 <c>SaveEntryGate</c> 外壳的写法，把核心结果连同确认的消费换成闸门结论：
    /// 降级确认与拉伸警告只在走到这一步时才消费确认，消费到就放行。
    /// </summary>
    private static Decision ViaGateShell(SaveGateResult result, Conditions c)
    {
        switch (result.Action)
        {
            case SaveGateAction.Block:
                return new Decision("Block", result.MessageKey, null, 0, 0, false, false, false);
            case SaveGateAction.OfferConversion:
                return new Decision("OfferConversion", null, result.Conversion.ToString(), result.SourceCoreValue, result.TargetCoreValue,
                    false, false, false);
            case SaveGateAction.ConfirmDegraded:
                return c.DegradedAckGiven
                    ? new Decision("Allow", null, null, 0, 0, result.IsLegacyMatch, true, false)
                    : new Decision("ConfirmDegraded", null, null, 0, 0, false, false, false);
            case SaveGateAction.StretchWarning:
                return c.StretchAckGiven
                    ? new Decision("Allow", null, null, 0, 0, false, false, true)
                    : new Decision("StretchWarning", result.MessageKey, null, 0, 0, false, false, false);
            default:
                return new Decision("Allow", null, null, 0, 0, result.IsLegacyMatch, false, false);
        }
    }

    /// <summary>结论的种类，用来确认穷举覆盖了闸门的每一种结论。</summary>
    private static string Signature(Decision d) =>
        $"{d.Verdict}:{d.MessageKey ?? d.ConversionKind}{(d.IsLegacyMatch ? "+legacy" : "")}" +
        $"{(d.DegradedAckConsumed ? "+degradedAck" : "")}{(d.StretchAckConsumed ? "+stretchAck" : "")}";

    private static string Describe(string?[]? mods) => mods == null ? "null" : "[" + string.Join(", ", mods) + "]";

    // === 等价性：核心＋闸门外壳 ≡ 838d4e3 的闸门（Phase 1.2）===

    [Fact]
    public void Gate_Save_MatchesReferenceModel()
    {
        var failures = new List<string>();
        var covered = new HashSet<string>();
        foreach (string?[]? mods in SaveDomain)
        {
            foreach (Conditions c in AllConditions())
            {
                Decision expected = SaveGateReferenceModel.EvaluateSave(mods, c, out SaveGateReferenceModel.SaveLog? expectedLog);
                covered.Add(Signature(expected));

                SaveGateTag tag = SaveGateCore.ClassifySave(mods);
                SaveGateResult result = SaveGateCore.EvaluateSave(tag, ToInput(c));
                Decision actual = ViaGateShell(result, c);

                // 判定行：外壳在校验开启时按核心的分类与比对记录，"结果"取 SaveValidationResult 的成员名
                SaveGateCheck check = SaveGateCore.CheckSave(tag, c.CurrentCoreValue);
                SaveGateReferenceModel.SaveLog? actualLog = c.ValidationDisabled
                    ? null
                    : new SaveGateReferenceModel.SaveLog(tag.CoreValue, check == SaveGateCheck.Match ? "Success" : check.ToString(),
                        tag.Kind == SaveGateTagKind.Unparsable ? tag.TagEntry : null);

                if (expected != actual || expectedLog != actualLog)
                    failures.Add($"{Describe(mods)} {c}：期望 {expected} {expectedLog}，实际 {actual} {actualLog}");
            }
        }

        Assert.Empty(failures);
        Assert.Superset(new HashSet<string>
        {
            "Allow:", "Allow:+legacy", "Allow:+degradedAck", "Allow:+legacy+degradedAck", "ConfirmDegraded:",
            "Block:LOAD_VALIDATION.ModNotUsed", "Block:VANILLA_CONVERT.EnableFirst", "Block:SAVE_GATE.DegradedBlocked",
            "Block:LOAD_VALIDATION.Mismatch", "Block:LOAD_VALIDATION.LegacyMismatch",
            "OfferConversion:VanillaSave", "OfferConversion:CoreValue1Save", "OfferConversion:CoreValue2Save",
        }, covered);
    }

    [Fact]
    public void Gate_NewGame_MatchesReferenceModel()
    {
        var failures = new List<string>();
        var covered = new HashSet<string>();
        foreach (float area in MapAreaDomain)
        {
            foreach (Conditions c in AllConditions())
            {
                Decision expected = SaveGateReferenceModel.EvaluateNewGame(area, c, out SaveGateReferenceModel.MapLog expectedLog);
                covered.Add(Signature(expected));

                SaveGateMapInference inference = SaveGateCore.InferMap(area);
                SaveGateResult result = SaveGateCore.EvaluateMap(inference, ToInput(c));
                Decision actual = ViaGateShell(result, c);

                // 判定行的推断 CV：面积为 NaN 或无穷时核心有意记 0（838d4e3 是越界浮点转整数的结果，随运行时而异），只比其余字段
                var actualLog = new SaveGateReferenceModel.MapLog(inference.Ratio,
                    float.IsFinite(area) ? inference.CoreValue : expectedLog.MapCoreValue, inference.Trusted, result.IsModeMismatchIgnored);

                if (expected != actual || expectedLog != actualLog)
                    failures.Add($"{area:E4} {c}：期望 {expected} {expectedLog}，实际 {actual} {actualLog}");
            }
        }

        Assert.Empty(failures);
        Assert.Superset(new HashSet<string>
        {
            "Allow:", "Allow:+degradedAck", "Allow:+stretchAck", "ConfirmDegraded:",
            "Block:SAVE_GATE.DegradedVanillaMap", "Block:SAVE_GATE.StretchBlocked", "Block:SAVE_GATE.MapMismatch",
            "OfferConversion:VanillaMapNewGame", "StretchWarning:SAVE_GATE.StretchMessage", "StretchWarning:SAVE_GATE.StretchMessageConvertOff",
        }, covered);
    }

    // === 界面判定与菜单入口的闸门动作一一对应（颜色只表示"点了之后会怎样"）===

    [Fact]
    public void Verdict_FollowsMenuAction()
    {
        var failures = new List<string>();
        foreach (Conditions c in AllConditions().Where(c => !c.AtConvergence && !c.DegradedAckGiven && !c.StretchAckGiven))
        {
            SaveGateInput input = ToInput(c);
            foreach (string?[]? mods in SaveDomain)
                Check(SaveGateCore.EvaluateSave(SaveGateCore.ClassifySave(mods), input), $"{Describe(mods)} {c}");
            foreach (float area in MapAreaDomain)
                Check(SaveGateCore.EvaluateMap(SaveGateCore.InferMap(area), input), $"{area:E4} {c}");
        }

        Assert.Empty(failures);

        void Check(SaveGateResult result, string context)
        {
            SaveGateAction action = result.Verdict switch
            {
                SaveGateVerdict.Match or SaveGateVerdict.Unchecked or SaveGateVerdict.Unknown => SaveGateAction.Allow,
                SaveGateVerdict.Convertible => SaveGateAction.OfferConversion,
                SaveGateVerdict.Stretched => SaveGateAction.StretchWarning,
                SaveGateVerdict.DegradedConfirm => SaveGateAction.ConfirmDegraded,
                _ => SaveGateAction.Block,
            };
            bool hintAllowed = result.Hint == SaveGateHint.None
                               || result.Verdict is SaveGateVerdict.ConvertibleWhenEnabled or SaveGateVerdict.Stretched;
            if (result.Action != action || !hintAllowed)
                failures.Add($"{context}：判定 {result.Verdict}、提示 {result.Hint}，动作 {result.Action}");
        }
    }
}
