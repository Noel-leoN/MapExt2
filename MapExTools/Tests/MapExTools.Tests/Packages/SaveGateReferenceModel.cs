using System.Globalization;

namespace MapExTools.Tests.Packages;

/// <summary>
/// <c>838d4e3</c> 上 <c>SaveEntryGate.EvaluateSave</c>／<c>EvaluateNewGame</c> 的判定逐字转写，是闸门改调
/// <c>SaveGateCore</c> 的等价性基准（计划 D5 = 方案 A、Phase 1.2）。只去掉日志、文案参数与 Unity 类型：
/// 设定、降级与补丁状态改为 <see cref="Conditions"/>，玩家确认改为 <see cref="Acks"/>，文案只记文案键。
/// 转换请求（<c>IsRequestedFor</c>／<c>DropStale</c>）留在闸门外壳、原样未动，不在比对范围。
///
/// <para>它记录的是改调核心之前的行为，<b>不要随核心一起改</b>。规则有意变更时，在等价性测试里单列差异并说明。</para>
/// </summary>
internal static class SaveGateReferenceModel
{
    /// <summary>838d4e3 的闸门从静态状态读到的值。</summary>
    /// <param name="CurrentCoreValue"><c>PatchManager.CurrentCoreValue</c>。</param>
    /// <param name="ConversionEnabled"><c>IsConversionEnabled</c>：<c>EnableVanillaConversion == true</c>。</param>
    /// <param name="ValidationDisabled"><c>DisableLoadGameValidation == true</c>。</param>
    /// <param name="SessionDegraded"><c>MapExtHealth.IsDegraded</c>。</param>
    /// <param name="ExpansionApplied"><c>SaveExpansionTypeMapPatch.IsApplied</c>。</param>
    /// <param name="AtConvergence"><c>entry == SaveEntry.Convergence</c>。</param>
    /// <param name="DegradedAckGiven">玩家刚对这个资产选了"仍要加载"：<c>ConsumeDegradedAck</c> 被调用时返回 true。</param>
    /// <param name="StretchAckGiven">玩家刚对这张地图选了"仍要继续"：<c>ConsumeStretchAck</c> 被调用时返回 true。</param>
    internal sealed record Conditions(
        int CurrentCoreValue,
        bool ConversionEnabled,
        bool ValidationDisabled,
        bool SessionDegraded,
        bool ExpansionApplied,
        bool AtConvergence,
        bool DegradedAckGiven,
        bool StretchAckGiven);

    /// <summary>闸门结论（<c>GateDecision</c>）与两种确认有没有被消费。</summary>
    /// <param name="Verdict"><c>GateVerdict</c> 的成员名。</param>
    /// <param name="MessageKey">拦下与拉伸警告的文案键。</param>
    /// <param name="ConversionKind"><c>ConversionKind</c> 的成员名。</param>
    /// <param name="StretchAckConsumed">拉伸确认被消费，即记下了 <c>s_StretchPromptedMapId</c>。</param>
    internal sealed record Decision(
        string Verdict,
        string? MessageKey,
        string? ConversionKind,
        int SourceCoreValue,
        int TargetCoreValue,
        bool IsLegacyMatch,
        bool DegradedAckConsumed,
        bool StretchAckConsumed);

    /// <summary>读档判定行里的"存档"判定值与"结果"，以及"无法解析模式值标签"警告里的条目。开了"禁止读档校验"时不记这一行。</summary>
    internal sealed record SaveLog(int SavedCoreValue, string Result, string? UnparsableEntry);

    /// <summary>开新城判定行里的比值、推断 CV 与可信，以及有没有记"模式不符，但已禁止读档校验，放行"。</summary>
    internal sealed record MapLog(double Ratio, int MapCoreValue, bool Trusted, bool MismatchIgnoredLogged);

    private enum SaveValidationResult
    {
        Success,
        ModNotUsed,
        CoreValueMismatch,
        LegacyMismatch,
    }

    // === 838d4e3 的常量 ===

    private const int LegacySaveCoreValue = 4;
    private const int NoneModeCoreValue = 1;
    private const int UntaggedVanillaCoreValue = -1;
    private const string ModIdentifier = "MapExt";
    private const string CoreValueKeyPrefix = "MapEXT_CoreValue=";
    private const double VanillaTileArea = 14336.0 * 14336.0;
    private const double AreaRatioTolerance = 0.05;

    // === EvaluateSave ===

    /// <summary>判定一次读档。<paramref name="modsEnabled"/> 不能含空条目：原文对空条目会抛 NullReferenceException。</summary>
    public static Decision EvaluateSave(string?[]? modsEnabled, Conditions c, out SaveLog? log)
    {
        var acks = new Acks(c);
        log = null;

        int currentCV = c.CurrentCoreValue;
        bool legacyMatch = false;
        if (!c.ValidationDisabled)
        {
            SaveValidationResult result = ValidateSave(modsEnabled, currentCV, out int savedCV, out legacyMatch, out string? unparsableEntry);
            log = new SaveLog(savedCV, result.ToString(), unparsableEntry);

            switch (result)
            {
                case SaveValidationResult.ModNotUsed:
                    if (!CanConvertTo(currentCV))
                        return acks.Block("LOAD_VALIDATION.ModNotUsed");
                    if (!c.ConversionEnabled)
                        return acks.Block("VANILLA_CONVERT.EnableFirst");
                    return IsDegradedForExpandedLoad(c)
                        ? acks.Block("SAVE_GATE.DegradedBlocked")
                        : acks.Conversion("VanillaSave", UntaggedVanillaCoreValue, currentCV);

                case SaveValidationResult.CoreValueMismatch:
                    if (savedCV == NoneModeCoreValue && CanConvertTo(currentCV) && c.ConversionEnabled)
                    {
                        return IsDegradedForExpandedLoad(c)
                            ? acks.Block("SAVE_GATE.DegradedBlocked")
                            : acks.Conversion("CoreValue1Save", NoneModeCoreValue, currentCV);
                    }

                    if (c.ConversionEnabled && CanExpand(c, savedCV, currentCV))
                    {
                        return IsDegradedForExpandedLoad(c)
                            ? acks.Block("SAVE_GATE.DegradedBlocked")
                            : acks.Conversion("CoreValue2Save", savedCV, currentCV);
                    }

                    return acks.Block("LOAD_VALIDATION.Mismatch");

                case SaveValidationResult.LegacyMismatch:
                    return acks.Block("LOAD_VALIDATION.LegacyMismatch");
            }
        }

        if (IsDegradedForExpandedLoad(c) && !acks.ConsumeDegradedAck())
            return acks.Degraded();

        return acks.Allow(legacyMatch);
    }

    private static SaveValidationResult ValidateSave(string?[]? mods, int currentCV,
        out int savedCV, out bool legacyMatch, out string? unparsableEntry)
    {
        legacyMatch = false;
        unparsableEntry = null;

        // 1. 存档里没有本 Mod：原版存档，只有 None 模式能直接读
        if (mods == null || !mods.Any(m => m!.StartsWith(ModIdentifier, StringComparison.OrdinalIgnoreCase)))
        {
            savedCV = UntaggedVanillaCoreValue;
            if (currentCV == NoneModeCoreValue) return SaveValidationResult.Success;
            return SaveValidationResult.ModNotUsed;
        }

        // 2. 用过本 Mod 但没有模式值标签：旧版存档，按 57 km 处理。原文 StartsWith(string) 即按当前文化比较
        string? entry = mods.FirstOrDefault(m => m!.StartsWith(CoreValueKeyPrefix, StringComparison.CurrentCulture));
        if (string.IsNullOrEmpty(entry))
        {
            savedCV = LegacySaveCoreValue;
            if (currentCV == LegacySaveCoreValue)
            {
                legacyMatch = true;
                return SaveValidationResult.Success;
            }

            return SaveValidationResult.LegacyMismatch;
        }

        // 3. 带标签：与当前模式比较；解析失败也算不符。原文 int.TryParse(string, out int) 即 NumberStyles.Integer 加当前文化
        if (!int.TryParse(entry.Substring(CoreValueKeyPrefix.Length), NumberStyles.Integer, CultureInfo.CurrentCulture, out savedCV))
        {
            unparsableEntry = entry;
            savedCV = 0;
        }

        if (savedCV == currentCV) return SaveValidationResult.Success;
        return SaveValidationResult.CoreValueMismatch;
    }

    // === EvaluateNewGame ===

    /// <summary>判定一次开新城。</summary>
    public static Decision EvaluateNewGame(float area, Conditions c, out MapLog log)
    {
        int currentCV = c.CurrentCoreValue;
        bool trusted = InferMapCoreValue(area, out double ratio, out int mapCV);
        bool mismatchIgnored = false;
        Decision decision = Decide();
        log = new MapLog(ratio, mapCV, trusted, mismatchIgnored);
        return decision;

        Decision Decide()
        {
            var acks = new Acks(c);
            if (trusted && mapCV != currentCV)
            {
                if (mapCV == NoneModeCoreValue)
                {
                    // 原版地图、当前为扩展模式：地形会被拉伸
                    if (IsDegradedForExpandedLoad(c))
                        return acks.Block("SAVE_GATE.DegradedVanillaMap");

                    if (c.AtConvergence)
                        return acks.Block("SAVE_GATE.StretchBlocked");

                    if (CanConvertTo(currentCV) && c.ConversionEnabled)
                        return acks.Conversion("VanillaMapNewGame", NoneModeCoreValue, currentCV);

                    if (!acks.ConsumeStretchAck())
                    {
                        string key = CanConvertTo(currentCV) ? "SAVE_GATE.StretchMessageConvertOff" : "SAVE_GATE.StretchMessage";
                        return acks.Stretch(key);
                    }

                    // s_StretchPromptedMapId = map.id：随拉伸确认的消费一起记下
                }
                else if (!c.ValidationDisabled)
                {
                    return acks.Block("SAVE_GATE.MapMismatch");
                }
                else
                {
                    mismatchIgnored = true;
                }
            }

            if (IsDegradedForExpandedLoad(c) && !acks.ConsumeDegradedAck())
                return acks.Degraded();

            return acks.Allow(false);
        }
    }

    private static bool InferMapCoreValue(float area, out double ratio, out int mapCV)
    {
        ratio = area / VanillaTileArea;
        mapCV = (int)Math.Round(Math.Sqrt(Math.Max(ratio, 0d)));
        double square = (double)mapCV * mapCV;
        return mapCV >= 1 && Math.Abs(ratio - square) <= AreaRatioTolerance * square && IsKnownCoreValue(mapCV);
    }

    // === Helpers ===

    private static bool IsDegradedForExpandedLoad(Conditions c) => c.SessionDegraded && c.CurrentCoreValue > NoneModeCoreValue;

    private static bool CanConvertTo(int coreValue) => coreValue == 4 || coreValue == 2;

    /// <summary><c>SaveExpansionTypeMapPatch.CanExpand</c>：补丁已挂上、存档是 CV=2、当前是 CV=4。</summary>
    private static bool CanExpand(Conditions c, int savedCoreValue, int currentCoreValue) =>
        c.ExpansionApplied && savedCoreValue == 2 && currentCoreValue == 4;

    /// <summary><c>PatchManager.IsKnownCoreValue</c>：遍历 <c>PatchModeSetting</c> 经 <c>GetCoreValueForMode</c> 得到的 4、2、8、3、1。</summary>
    private static bool IsKnownCoreValue(int coreValue) => coreValue is 4 or 2 or 8 or 3 or 1;

    /// <summary>
    /// 玩家刚给的两种确认。原文只在判定走到那一步时才调用 <c>ConsumeXxxAck</c>，有效的确认被消费后作废；
    /// 这里记下有没有被消费，与结论一起比对。
    /// </summary>
    private sealed class Acks(Conditions c)
    {
        private bool _degradedAvailable = c.DegradedAckGiven;
        private bool _stretchAvailable = c.StretchAckGiven;
        private bool _degradedConsumed;
        private bool _stretchConsumed;

        public bool ConsumeDegradedAck()
        {
            bool valid = _degradedAvailable;
            if (valid)
            {
                _degradedAvailable = false;
                _degradedConsumed = true;
            }

            return valid;
        }

        public bool ConsumeStretchAck()
        {
            bool valid = _stretchAvailable;
            if (valid)
            {
                _stretchAvailable = false;
                _stretchConsumed = true;
            }

            return valid;
        }

        public Decision Allow(bool legacyMatch) => Make("Allow", null, null, 0, 0, legacyMatch);

        public Decision Block(string messageKey) => Make("Block", messageKey, null, 0, 0, false);

        public Decision Conversion(string kind, int sourceCoreValue, int targetCoreValue) =>
            Make("OfferConversion", null, kind, sourceCoreValue, targetCoreValue, false);

        public Decision Degraded() => Make("ConfirmDegraded", null, null, 0, 0, false);

        public Decision Stretch(string messageKey) => Make("StretchWarning", messageKey, null, 0, 0, false);

        private Decision Make(string verdict, string? messageKey, string? kind, int source, int target, bool legacyMatch) =>
            new(verdict, messageKey, kind, source, target, legacyMatch, _degradedConsumed, _stretchConsumed);
    }
}
