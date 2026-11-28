using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Colossal.IO.AssetDatabase;
using HarmonyLib;
using SimpleRadio.Core;
using UnityEngine;

namespace SimpleRadio.Patches
{
    /// <summary>
    /// 拦截 AudioAsset.LoadAsync，根据文件扩展名动态选择正确的 AudioType 解码器，
    /// 并在加载失败或返回空音频时输出去重诊断，同时修正 <c>m_InstanceRefCount</c> 下溢。
    ///
    /// 原因：原版 LoadAsync 默认使用 AudioType.OGGVORBIS，
    /// 对 MP3/WAV 文件会导致解码失败或无声；且原版加载失败后 <c>ValidateQueue</c> 会调用
    /// <c>Unload()</c> 将未自增的 <c>m_InstanceRefCount</c> 减至 -1，导致该曲整局被静默跳过。
    ///
    /// 安全策略：
    /// - 仅拦截 SimpleRadio 注册的 AudioAsset（通过 tags 识别）
    /// - 非 SimpleRadio 的资源放行，不影响原版和其他 mod
    /// - 由 <c>Mod.OnLoad</c> <b>无条件</b>注册，不依赖其他 Mod 是否存在
    /// - Postfix 保持原 <c>__result</c> 任务引用不变，即使其他 Mod 的 Prefix 先返回 false 照样执行
    ///
    /// 其他 Mod 也 Prefix <c>LoadAsync</c> 时：都没设 <c>HarmonyPriority</c> 的 Prefix
    /// 先后顺序不保证，先 return false 的一方会让后面的 Prefix 全部跳过，
    /// 这时本 Mod 资产用哪个解码器取决于对方的实现。
    ///
    /// 刻意<b>不</b>标 <c>Priority.First</c>：抢先接管会改变别的 Mod 对其自身资产的
    /// 解码时序，而本 Mod 并无收益。
    /// </summary>
    [HarmonyPatch(typeof(AudioAsset), nameof(AudioAsset.LoadAsync))]
    public static class AudioLoadPatch
    {
        private static readonly FieldInfo s_refCountField =
            AccessTools.Field(typeof(AudioAsset), "m_InstanceRefCount");

        private static readonly object s_diagLock = new object();
        private static readonly HashSet<AudioAsset> s_warnedAssets = new HashSet<AudioAsset>();
        private static bool s_refCountMissingWarned;

        /// <summary>
        /// 清空本次电台加载周期的诊断去重集合，由 <see cref="StationLoader.InjectCustomStations"/> 调用。
        /// </summary>
        internal static void ResetDiagnostics()
        {
            lock (s_diagLock)
            {
                s_warnedAssets.Clear();
            }
        }

        [HarmonyPrefix]
        public static bool Prefix(AudioAsset __instance, ref Task<AudioClip> __result,
            bool useCached = true, bool streamAudio = true, AudioType audioType = AudioType.OGGVORBIS)
        {
            try
            {
                // --- 仅拦截 SimpleRadio 的 AudioAsset ---
                if (!IsSimpleRadioAsset(__instance)) return true;

                // --- 根据扩展名选择解码器 ---
                string ext = Path.GetExtension(__instance.path);
                AudioType correctType = AudioFormatHelper.GetAudioType(ext);

                // 如果已经是正确的类型，无需拦截
                if (correctType == audioType) return true;

                __result = __instance.LoadAsyncFile(useCached, streamAudio, correctType);
                return false;
            }
            catch (Exception e)
            {
                Mod.Logger.Error(e, "AudioLoadPatch.Prefix 失败，回退到原版");
                return true;
            }
        }

        [HarmonyPostfix]
        public static void Postfix(AudioAsset __instance, Task<AudioClip> __result, bool useCached = true)
        {
            try
            {
                if (__result == null || !IsSimpleRadioAsset(__instance)) return;

                // 保持 __result 引用不变，不吞掉 IsFaulted，确保原版 ValidateQueue 正常移除失败项
                if (__result.IsCompleted)
                {
                    ObserveLoadResult(__instance, __result, useCached);
                    return;
                }

                TaskScheduler scheduler = SynchronizationContext.Current != null
                    ? TaskScheduler.FromCurrentSynchronizationContext()
                    : TaskScheduler.Default;

                _ = __result.ContinueWith(
                    t => ObserveLoadResult(__instance, t, useCached),
                    CancellationToken.None,
                    TaskContinuationOptions.None,
                    scheduler);
            }
            catch (Exception e)
            {
                Mod.Logger.Warn(e, "AudioLoadPatch.Postfix 挂载诊断续体失败。");
            }
        }

        private static void ObserveLoadResult(AudioAsset asset, Task<AudioClip> task, bool useCached)
        {
            try
            {
                if (task.IsFaulted || task.IsCanceled)
                {
                    // 读取 Exception 标记已观察，防止触发 UnobservedTaskException
                    Exception ex = task.Exception?.GetBaseException();

                    // 仅当 useCached == true 时补回 1，抵消原版 ValidateQueue 随后调用 Unload() 的减 1
                    if (useCached)
                    {
                        CompensateRefCount(asset);
                    }

                    bool shouldWarn;
                    lock (s_diagLock)
                    {
                        shouldWarn = s_warnedAssets.Add(asset);
                    }

                    if (shouldWarn)
                    {
                        string fileName = SafeFileName(asset);
                        string reason = ex != null
                            ? $"{ex.GetType().Name}: {ex.Message}"
                            : "任务已取消";
                        Mod.Logger.Warn(
                            $"音频加载失败（已自动跳过）: '{fileName}' — {reason}。" +
                            "可能原因：文件损坏、音频编码不受支持（如 .ogg 内为 Opus 而非 Vorbis），或路径含 #/+/%xx 特殊字符。");
                    }
                    return;
                }

                if (task.Status == TaskStatus.RanToCompletion)
                {
                    AudioClip clip = task.Result;
                    // useCached == true 时若在途请求期间因切台/点播被 ClearQueue → Unload() 取消，
                    // 原版 AudioAsset.LoadAsyncFile 会跳过 GetContent 并正常返回 null（此时非文件故障）；
                    // 若真正进入 GetContent 且返回 null，原版紧随其后的 newInstance.hideFlags 会抛 NRE 走 IsFaulted。
                    // 因此仅在返回 0 采样音频（如 Opus）或非缓存路径返回 null 时告警，且严禁修改 m_InstanceRefCount。
                    if ((clip != null && clip.samples == 0) || (!useCached && clip == null))
                    {
                        bool shouldWarn;
                        lock (s_diagLock)
                        {
                            shouldWarn = s_warnedAssets.Add(asset);
                        }

                        if (shouldWarn)
                        {
                            string fileName = SafeFileName(asset);
                            Mod.Logger.Warn(
                                $"音频加载结果为空（无可用采样）: '{fileName}'。" +
                                "请检查文件是否为空、损坏，或使用了不受支持的编码格式（如 Opus 编码的 .ogg）。");
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Mod.Logger.Warn(e, "处理音频加载诊断结果失败。");
            }
        }

        private static void CompensateRefCount(AudioAsset asset)
        {
            if (s_refCountField == null)
            {
                if (!s_refCountMissingWarned)
                {
                    s_refCountMissingWarned = true;
                    Mod.Logger.Warn("找不到 AudioAsset.m_InstanceRefCount，加载失败的曲目在本局内可能无法在修复后自动恢复。");
                }
                return;
            }

            lock (s_diagLock)
            {
                int current = (int)s_refCountField.GetValue(asset);
                s_refCountField.SetValue(asset, current + 1);
            }
        }

        private static string SafeFileName(AudioAsset asset)
        {
            try
            {
                if (!string.IsNullOrEmpty(asset?.path))
                {
                    return Path.GetFileName(asset.path);
                }
            }
            catch (ArgumentException)
            {
                // 忽略非法路径字符异常，退回 asset.name
            }
            return asset?.name ?? "(unknown)";
        }

        /// <summary>
        /// 通过 tags 判断是否为 SimpleRadio 注册的 AudioAsset。
        /// </summary>
        private static bool IsSimpleRadioAsset(AudioAsset asset)
        {
            try
            {
                var tags = asset.tags;
                if (tags == null) return false;

                foreach (var tag in tags)
                {
                    if (tag != null && tag.Contains(StationLoader.NetworkKey))
                        return true;
                }
            }
            catch { /* tags 读取失败，视为非 SimpleRadio 资源 */ }

            return false;
        }
    }
}
