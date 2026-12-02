// Copyright (c) 2024 Noel2(Noel-leoN)
// Licensed under the MIT License.
// See LICENSE in the project root for full license information.
// When using this part of the code, please clearly credit MapExt2 and the author.

// 本文件同时编进开了可空检查的 MapExTools.Core，Mod 端默认没开：文件内自行打开，两边结果一致
#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;

namespace MapExtPDX
{
    /// <summary>存档 <c>modsEnabled</c> 里 MapExt 标签的情况。</summary>
    public enum SaveGateTagKind
    {
        /// <summary>没有以 <c>MapExt</c> 开头的条目：原版存档，判定值 −1。</summary>
        Vanilla,

        /// <summary>用过 MapExt 但没有模式值标签：旧版存档，按 CV=4 处理。</summary>
        Legacy,

        /// <summary>带 <c>MapEXT_CoreValue=</c> 标签，取标签后的整数。</summary>
        Tagged,

        /// <summary>有标签但解析不出整数：判定值 0，一律不符。</summary>
        Unparsable,
    }

    /// <summary>存档模式值与当前模式的比对，即闸门判定日志里的"结果"（<c>SaveValidationResult</c>）。</summary>
    public enum SaveGateCheck
    {
        /// <summary>模式相符，包括旧版存档在 57 km 模式下读。</summary>
        Match,

        /// <summary>原版存档，当前不是 None 模式。</summary>
        ModNotUsed,

        /// <summary>带标签（含无法解析的），与当前模式不符。</summary>
        CoreValueMismatch,

        /// <summary>旧版存档，当前不是 57 km 模式。</summary>
        LegacyMismatch,
    }

    /// <summary>界面判定：在菜单里点读档或开始之后会怎样，菜单提示按它着色。</summary>
    public enum SaveGateVerdict
    {
        /// <summary>直接载入（绿）。</summary>
        Match,

        /// <summary>弹转换确认（蓝）。</summary>
        Convertible,

        /// <summary>被拦下；开启"地图扩展转换"后可以转换（红）。</summary>
        ConvertibleWhenEnabled,

        /// <summary>原版地图在扩展模式下开新城：地形会被拉伸，先弹警告，可以继续（黄）。</summary>
        Stretched,

        /// <summary>模式不符，被拦下（红）。</summary>
        Mismatch,

        /// <summary>模式不符，但开了"禁止读档校验"，不拦、直接载入（黄）。</summary>
        Unchecked,

        /// <summary>地图面积推断不可信：放行，载入后按地形实际尺寸判定（灰）。</summary>
        Unknown,

        /// <summary>本会话降级：弹降级确认，可以继续（黄）。</summary>
        DegradedConfirm,

        /// <summary>本会话降级：被拦下（红）。</summary>
        DegradedBlocked,
    }

    /// <summary>界面判定的附加提示。</summary>
    public enum SaveGateHint
    {
        /// <summary>没有附加提示。</summary>
        None,

        /// <summary>开启"地图扩展转换"后可以转换。</summary>
        EnableConversion,
    }

    /// <summary>闸门动作，与 <c>SaveEntryGate</c> 的 <c>GateVerdict</c> 一一对应。</summary>
    public enum SaveGateAction
    {
        /// <summary>放行。</summary>
        Allow,

        /// <summary>拦下并说明（<see cref="SaveGateResult.Message"/>）。</summary>
        Block,

        /// <summary>弹转换确认（<see cref="SaveGateResult.Conversion"/>）。</summary>
        OfferConversion,

        /// <summary>降级确认：闸门消费到玩家刚给的确认就放行，否则弹框。</summary>
        ConfirmDegraded,

        /// <summary>拉伸警告：闸门消费到玩家刚给的确认就放行，否则弹框（只在菜单层）。</summary>
        StretchWarning,
    }

    /// <summary>拦下或警告时给玩家看的说明；文案键见 <see cref="SaveGateCore.GetMessageKey"/>，参数由闸门补上。</summary>
    public enum SaveGateMessage
    {
        /// <summary>没有说明。</summary>
        None,

        /// <summary><c>LOAD_VALIDATION.ModNotUsed</c>：原版存档，当前模式不能转换。</summary>
        ModNotUsed,

        /// <summary><c>VANILLA_CONVERT.EnableFirst</c>：原版存档，要先开启转换。</summary>
        EnableConversionFirst,

        /// <summary><c>LOAD_VALIDATION.Mismatch</c>：存档模式与当前模式不符。</summary>
        Mismatch,

        /// <summary><c>LOAD_VALIDATION.LegacyMismatch</c>：旧版存档，当前不是 57 km 模式。</summary>
        LegacyMismatch,

        /// <summary><c>SAVE_GATE.DegradedBlocked</c>：本会话降级，不提供转换。</summary>
        DegradedBlocked,

        /// <summary><c>SAVE_GATE.DegradedVanillaMap</c>：本会话降级，原版地图不能开新城。</summary>
        DegradedVanillaMap,

        /// <summary><c>SAVE_GATE.StretchBlocked</c>：原版地图会被拉伸，汇合点只拦不放。</summary>
        StretchBlocked,

        /// <summary><c>SAVE_GATE.StretchMessage</c>：拉伸警告，当前模式不能转换。</summary>
        StretchMessage,

        /// <summary><c>SAVE_GATE.StretchMessageConvertOff</c>：拉伸警告，开启转换后可以转换。</summary>
        StretchMessageConvertOff,

        /// <summary><c>SAVE_GATE.MapMismatch</c>：地图为其他模式制作。</summary>
        MapMismatch,
    }

    /// <summary>转换种类，与 <c>VanillaConversionState</c> 的 <c>ConversionKind</c> 一一对应。</summary>
    public enum SaveGateConversion
    {
        /// <summary>不转换。</summary>
        None,

        /// <summary>原版存档转到 57／28 km。</summary>
        VanillaSave,

        /// <summary>CV=1 存档转到 57／28 km。</summary>
        CoreValue1Save,

        /// <summary>28→57：ModeB 存档在 ModeA 下扩展。</summary>
        CoreValue2Save,

        /// <summary>原版地图在 57／28 km 下开新城。</summary>
        VanillaMapNewGame,
    }

    /// <summary>存档的模式标签。</summary>
    public sealed class SaveGateTag
    {
        public SaveGateTag(SaveGateTagKind kind, int coreValue, string? tagEntry = null)
        {
            Kind = kind;
            CoreValue = coreValue;
            TagEntry = tagEntry;
        }

        public SaveGateTagKind Kind { get; }

        /// <summary>判定值：原版为 −1，旧版为 4，标签解析失败为 0，其余为标签里的整数。</summary>
        public int CoreValue { get; }

        /// <summary>第一个模式值标签条目的原文（带标签与无法解析时才有），闸门记"无法解析"警告时用。</summary>
        public string? TagEntry { get; }
    }

    /// <summary>按地图面积推断的制作模式。</summary>
    public sealed class SaveGateMapInference
    {
        public SaveGateMapInference(double ratio, int coreValue, bool trusted)
        {
            Ratio = ratio;
            CoreValue = coreValue;
            Trusted = trusted;
        }

        /// <summary>面积与原版分块面积之比，约等于 CV²。</summary>
        public double Ratio { get; }

        /// <summary>比值开方后取整；不可信时也照填，供日志与界面显示；比值为 NaN 或无穷时为 0。</summary>
        public int CoreValue { get; }

        /// <summary>比值接近某个现行模式 CV 的平方（5% 容差）。</summary>
        public bool Trusted { get; }
    }

    /// <summary>判定输入：本会话的模式、开关与状态。</summary>
    public sealed class SaveGateInput
    {
        public SaveGateInput(int currentCoreValue, bool conversionEnabled, bool validationDisabled,
            bool sessionDegraded, bool canExpand28To57, bool atConvergence)
        {
            CurrentCoreValue = currentCoreValue;
            ConversionEnabled = conversionEnabled;
            ValidationDisabled = validationDisabled;
            SessionDegraded = sessionDegraded;
            CanExpand28To57 = canExpand28To57;
            AtConvergence = atConvergence;
        }

        /// <summary>本会话生效的 CoreValue。</summary>
        public int CurrentCoreValue { get; }

        /// <summary>"地图扩展转换"已开启。</summary>
        public bool ConversionEnabled { get; }

        /// <summary>"禁止读档校验"已开启。</summary>
        public bool ValidationDisabled { get; }

        /// <summary>本会话有关键补丁集失败（<c>MapExtHealth.IsDegraded</c>）。</summary>
        public bool SessionDegraded { get; }

        /// <summary>28→57 的类型路由已挂上（<c>SaveExpansionTypeMapPatch.IsApplied</c>）。</summary>
        public bool CanExpand28To57 { get; }

        /// <summary>在汇合点 <c>GameManager.Load</c> 判定：原版地图只拦不放。只影响闸门动作，不影响界面判定。</summary>
        public bool AtConvergence { get; }

        /// <summary>降级只在扩展模式生效：这时加载会把错误尺寸的数据写进存档。</summary>
        public bool IsDegradedForExpandedLoad => SessionDegraded && CurrentCoreValue > SaveGateCore.NoneCoreValue;
    }

    /// <summary>一次判定的结果：界面判定与闸门动作。</summary>
    public sealed class SaveGateResult
    {
        private SaveGateResult(SaveGateVerdict verdict, SaveGateHint hint, SaveGateAction action, SaveGateMessage message,
            SaveGateConversion conversion, int sourceCoreValue, int targetCoreValue, bool isLegacyMatch, bool isModeMismatchIgnored)
        {
            Verdict = verdict;
            Hint = hint;
            Action = action;
            Message = message;
            Conversion = conversion;
            SourceCoreValue = sourceCoreValue;
            TargetCoreValue = targetCoreValue;
            IsLegacyMatch = isLegacyMatch;
            IsModeMismatchIgnored = isModeMismatchIgnored;
        }

        /// <summary>界面判定，按菜单入口的口径给出，与 <see cref="SaveGateInput.AtConvergence"/> 无关。</summary>
        public SaveGateVerdict Verdict { get; }

        public SaveGateHint Hint { get; }

        public SaveGateAction Action { get; }

        /// <summary>拦下（<see cref="SaveGateAction.Block"/>）与拉伸警告（<see cref="SaveGateAction.StretchWarning"/>）时的说明。</summary>
        public SaveGateMessage Message { get; }

        /// <summary><see cref="Message"/> 的文案键；没有说明时为 null。</summary>
        public string? MessageKey => SaveGateCore.GetMessageKey(Message);

        /// <summary>弹转换确认（<see cref="SaveGateAction.OfferConversion"/>）时的转换种类。</summary>
        public SaveGateConversion Conversion { get; }

        /// <summary>转换的源模式值；原版存档为 −1，不折算成 1。不转换时为 0。</summary>
        public int SourceCoreValue { get; }

        /// <summary>转换的目标模式值；不转换时为 0。</summary>
        public int TargetCoreValue { get; }

        /// <summary>没有模式值标签的旧版存档在 57 km 模式下放行：闸门放行前给它补上标签。降级确认通过后同样要补。</summary>
        public bool IsLegacyMatch { get; }

        /// <summary>模式不符，但开了"禁止读档校验"而放行（降级时还要确认）。</summary>
        public bool IsModeMismatchIgnored { get; }

        // --- 构造 ---

        /// <summary>会放行的加载：降级时改为降级确认。</summary>
        internal static SaveGateResult Admit(SaveGateVerdict verdict, bool degraded, bool legacyMatch, bool mismatchIgnored) =>
            degraded
                ? new SaveGateResult(SaveGateVerdict.DegradedConfirm, SaveGateHint.None, SaveGateAction.ConfirmDegraded,
                    SaveGateMessage.None, SaveGateConversion.None, 0, 0, legacyMatch, mismatchIgnored)
                : new SaveGateResult(verdict, SaveGateHint.None, SaveGateAction.Allow,
                    SaveGateMessage.None, SaveGateConversion.None, 0, 0, legacyMatch, mismatchIgnored);

        internal static SaveGateResult Block(SaveGateVerdict verdict, SaveGateMessage message, SaveGateHint hint = SaveGateHint.None) =>
            new SaveGateResult(verdict, hint, SaveGateAction.Block, message, SaveGateConversion.None, 0, 0, false, false);

        internal static SaveGateResult Convert(SaveGateConversion conversion, int sourceCoreValue, int targetCoreValue) =>
            new SaveGateResult(SaveGateVerdict.Convertible, SaveGateHint.None, SaveGateAction.OfferConversion,
                SaveGateMessage.None, conversion, sourceCoreValue, targetCoreValue, false, false);

        internal static SaveGateResult Stretch(SaveGateMessage message, SaveGateHint hint) =>
            new SaveGateResult(SaveGateVerdict.Stretched, hint, SaveGateAction.StretchWarning, message,
                SaveGateConversion.None, 0, 0, false, false);
    }

    /// <summary>
    /// 存档入口闸门的判定规则。游戏内闸门（<c>SaveEntryGate</c>）、读档与开新城界面的模式提示，
    /// 以及外部工具 MapExTools（<c>SaveGateRules</c>）都调用这里，规则只有这一份。
    /// 只做判定、没有副作用：转换请求、玩家确认的消费、日志与文案参数都留在调用方。
    ///
    /// <para><b>判定顺序</b>：模式值（受"禁止读档校验"控制）→ 降级（不受该开关控制）。模式不符的直接拦下；
    /// 降级确认只对本来会放行的加载生效，降级时一律不提供转换。开新城的模式值按地图面积推断；
    /// 原版地图在扩展模式下的拉伸警告不受任何开关控制。</para>
    ///
    /// <para><b>界面判定</b>：颜色只表示"点了之后会怎样"，与闸门动作一一对应：放行为
    /// <see cref="SaveGateVerdict.Match"/>／<see cref="SaveGateVerdict.Unchecked"/>／<see cref="SaveGateVerdict.Unknown"/>，
    /// 降级时会放行的都改判 <see cref="SaveGateVerdict.DegradedConfirm"/>（包括面积不可信的地图）。</para>
    ///
    /// <para><b>同一份文件编进两个工程</b>：Mod（<c>MapExt2.csproj</c> 默认通配）与 <c>MapExTools.Core</c>
    /// （<c>Compile Include … Link</c>）。写法约束同 <see cref="StartupKeys"/>：C# 9 语法、只用 <c>net48</c> 也有的 API、
    /// 不引用 Unity／Colossal 程序集；不用 <c>record</c>、<c>init</c>（<c>net48</c> 没有 <c>IsExternalInit</c>）。</para>
    /// </summary>
    public static class SaveGateCore
    {
        #region Constants

        /// <summary>None 模式（原版 14 km）的 CoreValue。</summary>
        public const int NoneCoreValue = 1;

        /// <summary>28→57 扩展的源模式：ModeB 28 km。</summary>
        public const int ExpansionSourceCoreValue = 2;

        /// <summary>28→57 扩展的目标模式：ModeA 57 km。</summary>
        public const int ExpansionTargetCoreValue = 4;

        #endregion

        #region Public API

        /// <summary>转换只支持转到 57 km（CV=4）与 28 km（CV=2）。</summary>
        public static bool CanConvertTo(int coreValue) => coreValue == 4 || coreValue == 2;

        /// <summary>
        /// 按存档的 <c>modsEnabled</c> 判定模式标签：没有以 <c>MapExt</c> 开头的条目（不分大小写）为原版；
        /// 有但没有 <c>MapEXT_CoreValue=</c> 条目（区分大小写）为旧版；取第一个标签后面的整数，解析不出为 0。
        /// 空条目跳过。
        /// </summary>
        public static SaveGateTag ClassifySave(IEnumerable<string?>? modsEnabled)
        {
            bool usesMod = false;
            string? tagEntry = null;
            if (modsEnabled != null)
            {
                foreach (string? entry in modsEnabled)
                {
                    if (entry == null) continue;
                    if (entry.StartsWith(StartupKeys.ModIdentifierPrefix, StringComparison.OrdinalIgnoreCase)) usesMod = true;
                    if (tagEntry == null && entry.StartsWith(StartupKeys.CoreValueTagPrefix, StringComparison.Ordinal)) tagEntry = entry;
                }
            }

            if (!usesMod) return new SaveGateTag(SaveGateTagKind.Vanilla, StartupKeys.UntaggedVanillaCoreValue);
            if (tagEntry == null) return new SaveGateTag(SaveGateTagKind.Legacy, StartupKeys.LegacySaveCoreValue);

            // 标签由本 Mod 以 ASCII 数字写出，按不变文化解析；样式同 int.TryParse(string)：允许首尾空白与正负号
            return int.TryParse(tagEntry.Substring(StartupKeys.CoreValueTagPrefix.Length), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out int coreValue)
                ? new SaveGateTag(SaveGateTagKind.Tagged, coreValue, tagEntry)
                : new SaveGateTag(SaveGateTagKind.Unparsable, StartupKeys.UnparsableCoreValue, tagEntry);
        }

        /// <summary>
        /// 按 <c>MapInfo.area</c> 推断地图的制作模式：面积 ÷ 14336² ≈ CV²，相对容差 5%，且 CV 须为现行模式之一。
        /// <c>MapInfo.area</c> 是分块几何面积，与原版 529 个分块总面积之比等于 CV²（地形起伏只带来约 0.006% 的漂移）；
        /// 它反映的是分块而不是地形，个别异常面积对应的 CV 不属于任何现行模式，判为不可信，交给载入后按地形实际尺寸判。
        /// 面积为 NaN、无穷或不大于 0 时不可信。
        /// </summary>
        public static SaveGateMapInference InferMap(float area)
        {
            double ratio = area / StartupKeys.VanillaTileArea;

            // 越界的浮点转整数结果随运行时而异（Mono 与 .NET 9 起不同），NaN 与无穷直接记 0
            if (double.IsNaN(ratio) || double.IsInfinity(ratio)) return new SaveGateMapInference(ratio, 0, false);

            int coreValue = (int)Math.Round(Math.Sqrt(Math.Max(ratio, 0d)));
            double square = (double)coreValue * coreValue;
            bool trusted = coreValue >= 1
                           && Math.Abs(ratio - square) <= StartupKeys.MapAreaRatioTolerance * square
                           && StartupKeys.IsKnownCoreValue(coreValue);
            return new SaveGateMapInference(ratio, coreValue, trusted);
        }

        /// <summary>存档模式值与当前模式的比对，不看任何开关。</summary>
        public static SaveGateCheck CheckSave(SaveGateTag tag, int currentCoreValue)
        {
            if (tag == null) throw new ArgumentNullException(nameof(tag));

            switch (tag.Kind)
            {
                case SaveGateTagKind.Vanilla:
                    // 原版存档只有 None 模式能直接读
                    return currentCoreValue == NoneCoreValue ? SaveGateCheck.Match : SaveGateCheck.ModNotUsed;
                case SaveGateTagKind.Legacy:
                    return tag.CoreValue == currentCoreValue ? SaveGateCheck.Match : SaveGateCheck.LegacyMismatch;
                default:
                    return tag.CoreValue == currentCoreValue ? SaveGateCheck.Match : SaveGateCheck.CoreValueMismatch;
            }
        }

        /// <summary>
        /// 判定一次读档。"禁止读档校验"开启时整段跳过模式校验与转换，只剩降级确认，旧版存档也不补标签。
        /// <list type="bullet">
        /// <item>原版存档：None 模式直接读；57／28 km 下开了转换就转换，没开先要开启；其余模式拦下；</item>
        /// <item>CV=1 存档：57／28 km 下开了转换就转换；CV=2 存档：57 km 下 28→57 路由已挂上且开了转换就扩展；
        /// 这两种没开转换时按模式不符拦下，界面标"开启转换后可转换"；</item>
        /// <item>旧版存档只在 57 km 下直接读，并补上标签；其余不符的一律拦下。</item>
        /// </list>
        /// 降级时转换改为拦下，会放行的改为降级确认。
        /// </summary>
        public static SaveGateResult EvaluateSave(SaveGateTag tag, SaveGateInput input)
        {
            if (tag == null) throw new ArgumentNullException(nameof(tag));
            if (input == null) throw new ArgumentNullException(nameof(input));

            int current = input.CurrentCoreValue;
            bool degraded = input.IsDegradedForExpandedLoad;
            SaveGateCheck check = CheckSave(tag, current);

            if (input.ValidationDisabled)
            {
                bool ignored = check != SaveGateCheck.Match;
                return SaveGateResult.Admit(ignored ? SaveGateVerdict.Unchecked : SaveGateVerdict.Match, degraded, false, ignored);
            }

            switch (check)
            {
                case SaveGateCheck.ModNotUsed:
                    if (!CanConvertTo(current))
                        return SaveGateResult.Block(SaveGateVerdict.Mismatch, SaveGateMessage.ModNotUsed);
                    if (!input.ConversionEnabled)
                        return SaveGateResult.Block(SaveGateVerdict.ConvertibleWhenEnabled, SaveGateMessage.EnableConversionFirst,
                            EnableConversionHint(degraded));
                    return degraded
                        ? DegradedBlock()
                        : SaveGateResult.Convert(SaveGateConversion.VanillaSave, StartupKeys.UntaggedVanillaCoreValue, current);

                case SaveGateCheck.CoreValueMismatch:
                {
                    bool fromNone = tag.CoreValue == NoneCoreValue && CanConvertTo(current);
                    bool expand = input.CanExpand28To57 && tag.CoreValue == ExpansionSourceCoreValue && current == ExpansionTargetCoreValue;
                    if (input.ConversionEnabled && fromNone)
                        return degraded ? DegradedBlock() : SaveGateResult.Convert(SaveGateConversion.CoreValue1Save, NoneCoreValue, current);
                    if (input.ConversionEnabled && expand)
                        return degraded ? DegradedBlock() : SaveGateResult.Convert(SaveGateConversion.CoreValue2Save, tag.CoreValue, current);

                    // 开了转换才能转的档：游戏按模式不符拦下；28→57 路由没挂上时同样按模式不符拦下
                    return fromNone || expand
                        ? SaveGateResult.Block(SaveGateVerdict.ConvertibleWhenEnabled, SaveGateMessage.Mismatch, EnableConversionHint(degraded))
                        : SaveGateResult.Block(SaveGateVerdict.Mismatch, SaveGateMessage.Mismatch);
                }

                case SaveGateCheck.LegacyMismatch:
                    return SaveGateResult.Block(SaveGateVerdict.Mismatch, SaveGateMessage.LegacyMismatch);

                default:
                    return SaveGateResult.Admit(SaveGateVerdict.Match, degraded, tag.Kind == SaveGateTagKind.Legacy, false);
            }
        }

        /// <summary>
        /// 判定一次开新城。
        /// <list type="bullet">
        /// <item>面积不可信：放行，载入后按地形实际尺寸判；</item>
        /// <item>原版地图而当前为扩展模式：拉伸是事实警告，不受任何开关影响。降级时拦下；汇合点只拦；
        /// 菜单层在 57／28 km 且开了转换时给转换，其余给拉伸警告；</item>
        /// <item>为其他模式制作的地图（包括 None 模式开扩展地图）：按模式不符拦下，开了"禁止读档校验"时放行。</item>
        /// </list>
        /// 降级时会放行的改为降级确认。
        /// </summary>
        public static SaveGateResult EvaluateMap(SaveGateMapInference map, SaveGateInput input)
        {
            if (map == null) throw new ArgumentNullException(nameof(map));
            if (input == null) throw new ArgumentNullException(nameof(input));

            int current = input.CurrentCoreValue;
            bool degraded = input.IsDegradedForExpandedLoad;

            if (!map.Trusted) return SaveGateResult.Admit(SaveGateVerdict.Unknown, degraded, false, false);
            if (map.CoreValue == current) return SaveGateResult.Admit(SaveGateVerdict.Match, degraded, false, false);

            if (map.CoreValue == NoneCoreValue)
            {
                bool canConvert = CanConvertTo(current);
                bool convertible = canConvert && input.ConversionEnabled;
                if (degraded)
                    return SaveGateResult.Block(SaveGateVerdict.DegradedBlocked, SaveGateMessage.DegradedVanillaMap);

                // 汇合点不提供转换与"仍要继续"；界面判定仍按菜单口径
                SaveGateHint hint = canConvert && !convertible ? SaveGateHint.EnableConversion : SaveGateHint.None;
                if (input.AtConvergence)
                    return SaveGateResult.Block(convertible ? SaveGateVerdict.Convertible : SaveGateVerdict.Stretched,
                        SaveGateMessage.StretchBlocked, hint);

                return convertible
                    ? SaveGateResult.Convert(SaveGateConversion.VanillaMapNewGame, NoneCoreValue, current)
                    : SaveGateResult.Stretch(canConvert ? SaveGateMessage.StretchMessageConvertOff : SaveGateMessage.StretchMessage, hint);
            }

            return input.ValidationDisabled
                ? SaveGateResult.Admit(SaveGateVerdict.Unchecked, degraded, false, true)
                : SaveGateResult.Block(SaveGateVerdict.Mismatch, SaveGateMessage.MapMismatch);
        }

        /// <summary>说明的文案键；<see cref="SaveGateMessage.None"/> 为 null。</summary>
        public static string? GetMessageKey(SaveGateMessage message)
        {
            switch (message)
            {
                case SaveGateMessage.ModNotUsed: return "LOAD_VALIDATION.ModNotUsed";
                case SaveGateMessage.EnableConversionFirst: return "VANILLA_CONVERT.EnableFirst";
                case SaveGateMessage.Mismatch: return "LOAD_VALIDATION.Mismatch";
                case SaveGateMessage.LegacyMismatch: return "LOAD_VALIDATION.LegacyMismatch";
                case SaveGateMessage.DegradedBlocked: return "SAVE_GATE.DegradedBlocked";
                case SaveGateMessage.DegradedVanillaMap: return "SAVE_GATE.DegradedVanillaMap";
                case SaveGateMessage.StretchBlocked: return "SAVE_GATE.StretchBlocked";
                case SaveGateMessage.StretchMessage: return "SAVE_GATE.StretchMessage";
                case SaveGateMessage.StretchMessageConvertOff: return "SAVE_GATE.StretchMessageConvertOff";
                case SaveGateMessage.MapMismatch: return "SAVE_GATE.MapMismatch";
                default: return null;
            }
        }

        #endregion

        #region Helpers

        private static SaveGateResult DegradedBlock() =>
            SaveGateResult.Block(SaveGateVerdict.DegradedBlocked, SaveGateMessage.DegradedBlocked);

        /// <summary>降级时不提示"开启转换"：开了也会被降级拦下。</summary>
        private static SaveGateHint EnableConversionHint(bool degraded) =>
            degraded ? SaveGateHint.None : SaveGateHint.EnableConversion;

        #endregion
    }
}
