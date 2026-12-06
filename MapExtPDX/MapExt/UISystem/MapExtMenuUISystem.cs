// Copyright (c) 2024 Noel2(Noel-leoN)
// Licensed under the MIT License.
// See LICENSE in the project root for full license information.
// When using this part of the code, please clearly credit MapExt2 and the author.

using System;
using System.Collections.Generic;
using Colossal.UI.Binding;
using Game.Assets;
using Game.UI;
using Game.UI.Menu;
using MapExtPDX.MapExt.Core;
using MapExtPDX.SaveLoadSystem;
using UnityEngine;

namespace MapExtPDX.UI
{
    /// <summary>
    /// 读档、存盘与开新城界面的模式提示：给菜单列表里的每个存档和地图算好界面判定，前端只按 ID 查表渲染。
    ///
    /// <para><b>判定</b>：调用 <see cref="SaveGateCore"/>，与存档入口闸门是同一份规则；输入取 <see cref="SaveEntryGate.CurrentInput"/>，
    /// 按菜单入口的口径（非汇合点）。本类不碰转换请求、不消费玩家确认、不记判定日志。</para>
    ///
    /// <para><b>全模式</b>：不重写 <c>gameMode</c>，保持默认 <c>GameMode.All</c>。主菜单与局内暂停菜单共用同一套读档、开新城界面，
    /// 而 <see cref="MapExtUISystem"/> 是 <c>GameMode.Game</c>，在主菜单里不刷新。本类只读进程内状态与 <c>MenuUISystem</c> 的两个列表，
    /// 不访问城市实体。</para>
    ///
    /// <para><b>重算</b>：原版刷新列表是原地清空再填（<c>MenuHelpers.UpdateMeta</c>），列表引用不变。所以条数变化与界面刚订阅时立即重算，
    /// 另每秒兜底一次，覆盖存档后条数不变、设置开关变化的情况。按 ID 缓存判定依据（存档的 <c>modsEnabled</c>、地图的 <c>area</c>），
    /// 依据与输入都没变的项沿用上次判定；判定表没变就不推送（<c>RawValueBinding.Update</c> 不比较，每次都全量写出）。</para>
    /// </summary>
    public partial class MapExtMenuUISystem : UISystemBase
    {
        #region Constants

        private const string Tag = nameof(MapExtMenuUISystem);
        private const string kGroup = "mapext2Menu";

        /// <summary>兜底重算间隔（秒）。</summary>
        private const float kRefreshSeconds = 1f;

        #endregion

        #region Fields

        // 判定与提示按成员名输出：前端按名字匹配，不依赖成员顺序
        private static readonly Dictionary<int, string> s_VerdictNames = NamesByValue(typeof(SaveGateVerdict));
        private static readonly Dictionary<int, string> s_HintNames = NamesByValue(typeof(SaveGateHint));

        private RawValueBinding m_SaveVerdictsBinding;
        private RawValueBinding m_MapVerdictsBinding;

        private VerdictTable<SaveInfo, string[], SaveGateTag> m_SaveVerdicts;
        private VerdictTable<MapInfo, float, SaveGateMapInference> m_MapVerdicts;

        /// <summary>MenuUISystem 的两个列表绑定：只取一次并缓存，取不到的只记一次 Warn，对应界面不显示提示。</summary>
        private ValueBinding<List<SaveInfo>> m_SavesSource;
        private ValueBinding<List<MapInfo>> m_MapsSource;
        private bool m_SourcesResolved;

        private SaveGateInput m_LastInput;
        private int m_LastSaveCount = -1;
        private int m_LastMapCount = -1;
        private float m_NextRefreshTime;

        /// <summary>需要立即重算：刚创建，或界面刚订阅（没人订阅时不算）。</summary>
        private bool m_Stale = true;

        /// <summary>刷新出过异常：本会话停用，避免每帧刷错误日志。</summary>
        private bool m_Faulted;

        #endregion

        #region Lifecycle

        protected override void OnCreate()
        {
            base.OnCreate();

            m_SaveVerdicts = new VerdictTable<SaveInfo, string[], SaveGateTag>(
                save => save.id,
                save => save.modsEnabled,
                mods => SaveGateCore.ClassifySave(mods),
                (tag, input) => new MenuVerdict(tag.CoreValue, SaveGateCore.EvaluateSave(tag, input)));

            // 面积不可信时模式值记 0，前端显示"? km"：降级时这类地图判 DegradedConfirm，不能只看判定
            m_MapVerdicts = new VerdictTable<MapInfo, float, SaveGateMapInference>(
                map => map.id,
                map => map.area,
                area => SaveGateCore.InferMap(area),
                (inference, input) => new MenuVerdict(inference.Trusted ? inference.CoreValue : 0,
                    SaveGateCore.EvaluateMap(inference, input)));

            // 前端两个模式值默认 0，作为未就绪哨兵：本系统注册前不渲染任何提示
            AddUpdateBinding(new GetterValueBinding<int>(kGroup, "currentCoreValue", () => PatchManager.CurrentCoreValue));
            AddUpdateBinding(new GetterValueBinding<int>(kGroup, "configuredCoreValue", GetConfiguredCoreValue));
            AddBinding(m_SaveVerdictsBinding = new RawValueBinding(kGroup, "saveVerdicts", m_SaveVerdicts.Write));
            AddBinding(m_MapVerdictsBinding = new RawValueBinding(kGroup, "mapVerdicts", m_MapVerdicts.Write));

            ModLog.Ok(Tag, "MapExtMenuUISystem 已创建");
        }

        protected override void OnUpdate()
        {
            base.OnUpdate();
            if (m_Faulted) return;

            try
            {
                Refresh();
            }
            catch (Exception ex)
            {
                m_Faulted = true;
                ModLog.Error(Tag, ex, "刷新读档与开新城界面的模式提示出错，本会话停用这些提示");
                ClearVerdicts();
            }
        }

        #endregion

        #region Helpers

        private void Refresh()
        {
            if (!m_SourcesResolved) ResolveSources();

            // 读档、开新城界面都没订阅：不算；订阅时绑定先推一次现有表，下一帧再按最新状态重算
            if (!m_SaveVerdictsBinding.active && !m_MapVerdictsBinding.active)
            {
                m_Stale = true;
                return;
            }

            List<SaveInfo> saves = m_SavesSource?.value;
            List<MapInfo> maps = m_MapsSource?.value;
            int saveCount = saves?.Count ?? 0;
            int mapCount = maps?.Count ?? 0;
            // SystemBase 自带同名的 Time 属性（ECS 时间），这里要的是引擎实时时钟
            float now = UnityEngine.Time.realtimeSinceStartup;
            if (!m_Stale && now < m_NextRefreshTime && saveCount == m_LastSaveCount && mapCount == m_LastMapCount) return;

            m_Stale = false;
            m_NextRefreshTime = now + kRefreshSeconds;
            m_LastSaveCount = saveCount;
            m_LastMapCount = mapCount;

            SaveGateInput input = SaveEntryGate.CurrentInput();
            bool inputChanged = m_LastInput == null || !SameInput(input, m_LastInput);
            m_LastInput = input;

            bool savesChanged = m_SaveVerdicts.Rebuild(saves, input, inputChanged);
            bool mapsChanged = m_MapVerdicts.Rebuild(maps, input, inputChanged);
            if (savesChanged) m_SaveVerdictsBinding.Update();
            if (mapsChanged) m_MapVerdictsBinding.Update();

            if (savesChanged || mapsChanged)
                ModLog.Debug(Tag, $"判定表已更新：存档 {m_SaveVerdicts.Count} 项，地图 {m_MapVerdicts.Count} 项；" +
                                  $"CV={input.CurrentCoreValue}，转换={input.ConversionEnabled}，禁止校验={input.ValidationDisabled}，" +
                                  $"降级={input.SessionDegraded}，28→57={input.CanExpand28To57}");
        }

        /// <summary>取 MenuUISystem 的两个列表绑定，只取一次；系统还没创建时下一帧再取。</summary>
        private void ResolveSources()
        {
            MenuUISystem menu = World.GetExistingSystemManaged<MenuUISystem>();
            if (menu == null) return;

            m_SourcesResolved = true;
            m_SavesSource = SaveEntryGate.GetMenuSavesBinding(menu);
            m_MapsSource = SaveEntryGate.GetMenuMapsBinding(menu);

            if (m_SavesSource == null)
                ModLog.Warn(Tag, "取不到 MenuUISystem.m_SavesBinding（游戏更新后改名？），读档与存盘界面不显示模式提示");
            if (m_MapsSource == null)
                ModLog.Warn(Tag, "取不到 MenuUISystem.m_MapsBinding（游戏更新后改名？），开新城界面不显示模式提示");
            if (m_SavesSource != null && m_MapsSource != null)
                ModLog.Ok(Tag, "已取得菜单的存档与地图列表，读档与开新城界面的模式提示就绪");
        }

        /// <summary>停用时清空两张表，前端随之不再显示提示；推送失败只记 Warn。</summary>
        private void ClearVerdicts()
        {
            try
            {
                m_SaveVerdicts.Clear();
                m_MapVerdicts.Clear();
                m_SaveVerdictsBinding.Update();
                m_MapVerdictsBinding.Update();
            }
            catch (Exception ex)
            {
                ModLog.Warn(Tag, $"清空判定表失败：{ex.Message}");
            }
        }

        /// <summary>设置里选的模式（重启后生效）；设定还没加载时同本会话模式。</summary>
        private static int GetConfiguredCoreValue()
        {
            ModSettings settings = Mod.Instance?.CurrentSettings;
            return settings != null ? PatchManager.GetCoreValueForMode(settings.PatchModeChoice) : PatchManager.CurrentCoreValue;
        }

        private static bool SameInput(SaveGateInput a, SaveGateInput b) =>
            a.CurrentCoreValue == b.CurrentCoreValue
            && a.ConversionEnabled == b.ConversionEnabled
            && a.ValidationDisabled == b.ValidationDisabled
            && a.SessionDegraded == b.SessionDegraded
            && a.CanExpand28To57 == b.CanExpand28To57
            && a.AtConvergence == b.AtConvergence;

        private static Dictionary<int, string> NamesByValue(Type enumType)
        {
            var names = new Dictionary<int, string>();
            foreach (object value in Enum.GetValues(enumType))
                names[Convert.ToInt32(value)] = value.ToString();
            return names;
        }

        /// <summary>
        /// 一项的界面判定。模式值：存档为标签判定值（原版 −1、旧版 4、标签无法解析 0）；地图为面积推断的 CV，不可信时为 0。
        /// </summary>
        private readonly struct MenuVerdict : IEquatable<MenuVerdict>
        {
            private readonly int m_Mode;
            private readonly SaveGateVerdict m_Verdict;
            private readonly SaveGateHint m_Hint;

            public MenuVerdict(int mode, SaveGateResult result)
            {
                m_Mode = mode;
                m_Verdict = result.Verdict;
                m_Hint = result.Hint;
            }

            public bool Equals(MenuVerdict other) => m_Mode == other.m_Mode && m_Verdict == other.m_Verdict && m_Hint == other.m_Hint;

            public override bool Equals(object obj) => obj is MenuVerdict other && Equals(other);

            public override int GetHashCode() => (m_Mode * 397) ^ ((int)m_Verdict * 31) ^ (int)m_Hint;

            /// <summary>输出 <c>[模式值, 判定, 附加提示]</c>。</summary>
            public void Write(IJsonWriter writer)
            {
                writer.ArrayBegin(3u);
                writer.Write(m_Mode);
                writer.Write(s_VerdictNames[(int)m_Verdict]);
                writer.Write(s_HintNames[(int)m_Hint]);
                writer.ArrayEnd();
            }
        }

        /// <summary>
        /// 一张判定表（存档或地图）：按 ID 缓存判定依据与分类结果，依据与输入都没变的项沿用上次判定。
        /// 两张字典轮换使用，稳定状态下不分配。同一 ID 出现多次时取第一个，与原版按 ID 查找（<c>List.Find</c>）一致。
        /// </summary>
        /// <typeparam name="TItem">列表项：<see cref="SaveInfo"/> 或 <see cref="MapInfo"/>。</typeparam>
        /// <typeparam name="TBasis">判定依据：存档的 <c>modsEnabled</c>（按引用比较）、地图的 <c>area</c>。</typeparam>
        /// <typeparam name="TClass">依据的分类结果：存档标签或地图推断。</typeparam>
        private sealed class VerdictTable<TItem, TBasis, TClass> where TItem : class
        {
            private struct Entry
            {
                public TBasis Basis;
                public TClass Classified;
                public MenuVerdict Verdict;
            }

            private readonly Func<TItem, string> m_GetId;
            private readonly Func<TItem, TBasis> m_GetBasis;
            private readonly Func<TBasis, TClass> m_Classify;
            private readonly Func<TClass, SaveGateInput, MenuVerdict> m_Evaluate;
            private readonly EqualityComparer<TBasis> m_BasisComparer = EqualityComparer<TBasis>.Default;

            private Dictionary<string, Entry> m_Current = new Dictionary<string, Entry>();
            private Dictionary<string, Entry> m_Next = new Dictionary<string, Entry>();

            public VerdictTable(Func<TItem, string> getId, Func<TItem, TBasis> getBasis, Func<TBasis, TClass> classify,
                Func<TClass, SaveGateInput, MenuVerdict> evaluate)
            {
                m_GetId = getId;
                m_GetBasis = getBasis;
                m_Classify = classify;
                m_Evaluate = evaluate;
            }

            public int Count => m_Current.Count;

            /// <summary>按当前列表与输入重建；返回判定表是否有变化（有变化才需要推送）。</summary>
            public bool Rebuild(List<TItem> items, SaveGateInput input, bool inputChanged)
            {
                m_Next.Clear();
                bool changed = false;
                if (items != null)
                {
                    for (int i = 0; i < items.Count; i++)
                    {
                        TItem item = items[i];
                        if (item == null) continue;
                        string id = m_GetId(item);
                        if (string.IsNullOrEmpty(id) || m_Next.ContainsKey(id)) continue;

                        TBasis basis = m_GetBasis(item);
                        bool known = m_Current.TryGetValue(id, out Entry entry);
                        if (known && m_BasisComparer.Equals(entry.Basis, basis))
                        {
                            if (inputChanged)
                            {
                                MenuVerdict verdict = m_Evaluate(entry.Classified, input);
                                if (!verdict.Equals(entry.Verdict))
                                {
                                    entry.Verdict = verdict;
                                    changed = true;
                                }
                            }
                        }
                        else
                        {
                            TClass classified = m_Classify(basis);
                            MenuVerdict verdict = m_Evaluate(classified, input);
                            if (!known || !verdict.Equals(entry.Verdict)) changed = true;
                            entry = new Entry { Basis = basis, Classified = classified, Verdict = verdict };
                        }

                        m_Next.Add(id, entry);
                    }
                }

                // 新增与判定变化上面已记；条数不同说明有项被移走
                if (m_Next.Count != m_Current.Count) changed = true;

                Dictionary<string, Entry> previous = m_Current;
                m_Current = m_Next;
                m_Next = previous;
                return changed;
            }

            public void Clear()
            {
                m_Current.Clear();
                m_Next.Clear();
            }

            /// <summary>输出 <c>{ id: [模式值, 判定, 附加提示] }</c>；写法同原版 <c>JsonWriterExtensions</c> 的字典：键、值交替写出。</summary>
            public void Write(IJsonWriter writer)
            {
                writer.MapBegin((uint)m_Current.Count);
                foreach (KeyValuePair<string, Entry> pair in m_Current)
                {
                    writer.Write(pair.Key);
                    pair.Value.Verdict.Write(writer);
                }

                writer.MapEnd();
            }
        }

        #endregion
    }
}
