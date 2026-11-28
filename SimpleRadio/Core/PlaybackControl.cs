using System;
using System.Collections.Generic;
using System.Reflection;
using Colossal.IO.AssetDatabase;
using Game.Audio.Radio;
using HarmonyLib;
using Unity.Entities;
using static Game.Audio.Radio.Radio;

namespace SimpleRadio.Core
{
    /// <summary>
    /// 歌单点播控制：协调 <see cref="PlaylistOrder"/> 调整片段位置后，调用原版
    /// <see cref="Radio"/> 私有成员执行切歌与清队，并保护进行中的紧急广播。
    /// </summary>
    internal static class PlaybackControl
    {
        // === 反射成员缓存（首次加载类时解析，任一缺失则禁用点播） ===
        private static readonly MethodInfo s_finishCurrentClipMethod =
            AccessTools.Method(typeof(Radio), "FinishCurrentClip", Type.EmptyTypes);

        private static readonly MethodInfo s_clearQueueMethod =
            AccessTools.Method(typeof(Radio), "ClearQueue", new[] { typeof(bool) });

        private static readonly FieldInfo s_replayIndexField =
            AccessTools.Field(typeof(Radio), "m_ReplayIndex");

        private static readonly FieldInfo s_queueField =
            AccessTools.Field(typeof(Radio), "m_Queue");

        private static readonly bool s_reflectionReady =
            s_finishCurrentClipMethod != null
            && s_clearQueueMethod != null
            && s_replayIndexField != null
            && s_queueField != null;

        private static bool s_missingWarned;

        /// <summary>
        /// 点播当前 SimpleRadio 电台固定歌单中指定下标的曲目。
        /// </summary>
        /// <param name="radio">游戏当前的 Radio 实例</param>
        /// <param name="songIndex">对应 <see cref="PlaylistOrder.GetSongs"/> 的下标</param>
        /// <returns>是否成功调度点播</returns>
        internal static bool PlayClip(Radio radio, int songIndex)
        {
            if (!s_reflectionReady)
            {
                WarnReflectionMissing();
                return false;
            }

            if (radio == null) return false;

            RuntimeRadioChannel channel = radio.currentChannel;
            if (channel == null || channel.network != StationLoader.NetworkKey) return false;

            try
            {
                if (s_queueField.GetValue(radio) is not List<ClipInfo> queue) return false;

                bool IsRegularClipQueued(AudioAsset asset)
                {
                    if (asset == null) return false;

                    for (int i = 0; i < queue.Count; i++)
                    {
                        ClipInfo item = queue[i];
                        // 跳过紧急广播、紧急广播打断暂存续播曲（m_ResumeAtPosition >= 0），
                        // 以及 PreviousSong()/NextSong() 压入的历史回放曲（m_Replaying == true）
                        if (item.m_Emergency != Entity.Null) continue;
                        if (item.m_ResumeAtPosition >= 0) continue;
                        if (item.m_Replaying) continue;

                        if (ReferenceEquals(item.m_Asset, asset)) return true;
                    }

                    return false;
                }

                if (!PlaylistOrder.TryPrepareForPlayback(channel, songIndex, IsRegularClipQueued))
                {
                    return false;
                }

                // 紧急广播期间不打断当前广播，只清普通队列并重置回放指针；广播结束后原版自动接播目标曲
                if (!radio.hasEmergency)
                {
                    s_finishCurrentClipMethod.Invoke(radio, null);
                }

                s_clearQueueMethod.Invoke(radio, new object[] { false });
                s_replayIndexField.SetValue(radio, 0);
                return true;
            }
            catch (Exception e)
            {
                Mod.Logger.Error(e, $"歌单点播失败（index={songIndex}）");
                return false;
            }
        }

        private static void WarnReflectionMissing()
        {
            if (s_missingWarned) return;
            s_missingWarned = true;

            var missing = new List<string>(4);
            if (s_finishCurrentClipMethod == null) missing.Add("Radio.FinishCurrentClip()");
            if (s_clearQueueMethod == null) missing.Add("Radio.ClearQueue(bool)");
            if (s_replayIndexField == null) missing.Add("Radio.m_ReplayIndex");
            if (s_queueField == null) missing.Add("Radio.m_Queue");

            Mod.Logger.Warn($"找不到原版成员（{string.Join("、", missing)}），已禁用歌单点播功能。");
        }
    }
}
