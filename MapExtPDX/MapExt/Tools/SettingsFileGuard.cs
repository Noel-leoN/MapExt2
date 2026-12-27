// Copyright (c) 2024 Noel2(Noel-leoN)
// Licensed under the MIT License.
// See LICENSE in the project root for full license information.
// When using this part of the code, please clearly credit MapExt2 and the author.

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using System.Threading;
using Colossal.IO.AssetDatabase;
using HarmonyLib;
using MapExtPDX.MapExt.Core;

namespace MapExtPDX.MapExt.Tools
{
    /// <summary>
    /// 设置文件写入保护，不分地图尺寸，一直开启。
    ///
    /// <para><b>防什么</b>：原版保存设置时（<c>SaveSettingsHelper</c>），一打开 <c>.coc</c> 就把它清空，
    /// 全部内容拼完后才逐个写回，每写完一个还要等一帧。退出时要存几十个文件，这几秒里游戏被强行结束或闪退，
    /// 没轮到的文件就只剩 0 字节或半截，下次启动整份变回默认值，而且没有备份。</para>
    ///
    /// <para><b>怎么防</b>：只改 <c>FileSystemDataSource.GetWriteStream</c> 里打开文件的那一处调用。<c>.coc</c> 先收在内存里，
    /// 关闭时写进旁边的临时文件，再整体替换原文件：任何时刻被打断，磁盘上不是旧内容就是新内容。
    /// 内容与磁盘上相同时不写。查条目、建目录、写完后的登记都还是原版代码，写出的内容与原版逐字节相同。</para>
    ///
    /// <para><b>不管什么</b>：存档、地图、图片等其他文件也经过这处调用，一律原样交回原版；
    /// 符号链接与超长路径的设置文件同样交回原版。别的模组绕过游戏接口自己写的设置文件管不到。</para>
    ///
    /// <para><b>与自检的关系</b>：用独立的 Harmony ID，会话补丁快照只收 modes／global 两个 ID，不会把它当成问题。</para>
    /// </summary>
    internal static class SettingsFileGuard
    {
        private const string Tag = nameof(SettingsFileGuard);

        // === Constants ===

        #region Constants

        /// <summary>专用 Harmony ID，撤补丁时只按它撤下。</summary>
        internal const string HarmonyId = MapExtPDX.Mod.ModName + "_settingsguard";

        /// <summary>
        /// 临时文件后缀。游戏扫描用户目录时跳过不认识的扩展名，被打断后留下的临时文件不会当成设置读入，
        /// 下次保存同一份设置时覆盖掉。不用 <c>.tmp</c>：那是 MapExTools 写设置时用的。
        /// </summary>
        private const string kTempSuffix = ".new";

        /// <summary>不带长路径前缀时的路径长度上限。</summary>
        private const int kMaxPath = 259;

        // 目标正被别的程序读取（杀毒、备份工具）时稍等再试，最多等 125 毫秒
        private const int kReplaceAttempts = 6;
        private const int kRetryDelayMs = 25;

        // MoveFileExW 的参数与错误码
        private const uint kMoveReplaceExisting = 1u;
        private const int kErrorAccessDenied = 5;
        private const int kErrorSharingViolation = 32;
        private const int kErrorLockViolation = 33;

        #endregion

        // === Fields ===

        #region Fields

        private static Harmony s_Harmony;

        /// <summary>最近一次改写时找到的调用数，应为 1。</summary>
        private static int s_CallSites;

        /// <summary>同一时间只落盘一个文件，两次保存撞在一起时不会抢同一个临时文件。</summary>
        private static readonly object s_WriteLock = new object();

        /// <summary>已经提醒过的文件，每份每次启动只提醒一次。</summary>
        private static readonly HashSet<string> s_Reported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        #endregion

        // === Lifecycle ===

        #region Lifecycle

        /// <summary>挂上补丁。失败只写警告，设置照原版方式保存。</summary>
        public static void Install()
        {
            try
            {
                MethodInfo target = AccessTools.Method(typeof(FileSystemDataSource), nameof(FileSystemDataSource.GetWriteStream),
                    new[] { typeof(Colossal.Hash128) });
                if (target == null)
                    throw new MissingMethodException(nameof(FileSystemDataSource), nameof(FileSystemDataSource.GetWriteStream));

                s_CallSites = 0;
                s_Harmony = new Harmony(HarmonyId);
                s_Harmony.Patch(target, transpiler: new HarmonyMethod(typeof(SettingsFileGuard), nameof(ReplaceOpenCall)));
                if (s_CallSites != 1)
                    throw new InvalidOperationException($"打开文件的调用有 {s_CallSites} 处，应为 1 处");

                ModLog.Patch(Tag, "设置文件写入保护已开启：写完整份才替换原文件");
            }
            catch (Exception ex)
            {
                Uninstall();
                ModLog.Warn(Tag, $"设置文件写入保护没有装上，设置照原版方式保存: {ex.Message}");
            }
        }

        /// <summary>撤下补丁。游戏退出时先保存设置、后卸载模组，退出那次保存仍受保护。</summary>
        public static void Uninstall()
        {
            s_Harmony?.UnpatchAll(HarmonyId);
            s_Harmony = null;
        }

        #endregion

        // === Helpers ===

        #region Helpers

        // --- 补丁 ---

        /// <summary>
        /// 把 <c>LongFile.OpenReadWrite</c> 换成 <see cref="OpenForWrite"/>。找不到时原样返回、不抛异常：
        /// 别的模组以后给同一方法挂补丁时，这里会重跑一次，抛异常会让对方的补丁失败。
        /// </summary>
        internal static IEnumerable<CodeInstruction> ReplaceOpenCall(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo open = AccessTools.Method(typeof(LongFile), nameof(LongFile.OpenReadWrite), new[] { typeof(string), typeof(Action) });
            MethodInfo replacement = AccessTools.Method(typeof(SettingsFileGuard), nameof(OpenForWrite));

            var code = new List<CodeInstruction>(instructions);
            s_CallSites = 0;
            foreach (CodeInstruction instruction in code)
            {
                if (open == null || !instruction.Calls(open))
                    continue;
                instruction.opcode = OpCodes.Call;
                instruction.operand = replacement;
                s_CallSites++;
            }

            return code;
        }

        /// <summary>代替原版的打开调用。存档、地图等所有写入都经过这里，不归本类管的必须原样放行。</summary>
        internal static Stream OpenForWrite(string path, Action completed)
        {
            return IsGuarded(path) ? new PendingFile(path, completed) : (Stream)LongFile.OpenReadWrite(path, completed);
        }

        private static bool IsGuarded(string path)
        {
            if (path == null || !path.EndsWith(SettingAsset.kExtension, StringComparison.OrdinalIgnoreCase))
                return false;
            if (path.Length + kTempSuffix.Length > kMaxPath)
                return false;

            try
            {
                // 玩家把设置文件链接到别处（如同步盘）时，整体替换会换掉链接本身
                var file = new FileInfo(path);
                return !file.Exists || (file.Attributes & FileAttributes.ReparsePoint) == 0;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>写入中的设置文件：内容只在内存里，关闭时落盘。没有正常关闭的不落盘，原文件不受影响。</summary>
        private sealed class PendingFile : MemoryStream
        {
            private readonly string m_Path;
            private readonly Action m_Completed;
            private bool m_Closed;

            public PendingFile(string path, Action completed)
            {
                m_Path = path;
                m_Completed = completed;
            }

            protected override void Dispose(bool disposing)
            {
                bool first = !m_Closed;
                m_Closed = true;
                try
                {
                    // 与原版相同：文件关好之后才登记，没写成就不登记
                    if (first && disposing && Commit(m_Path, GetBuffer(), (int)Length))
                        m_Completed?.Invoke();
                }
                finally
                {
                    base.Dispose(disposing);
                }
            }
        }

        // --- 落盘 ---

        /// <summary>把内容写到 <paramref name="path"/>，不抛异常：原版在一个循环里逐个关闭文件，抛出去会连累后面的。</summary>
        private static bool Commit(string path, byte[] data, int count)
        {
            string temp = path + kTempSuffix;
            lock (s_WriteLock)
            {
                try
                {
                    if (IsSameOnDisk(path, data, count))
                    {
                        // 上次被打断时可能留下了临时文件，这次不写就不会覆盖它
                        TryDelete(temp);
                        return true;
                    }
                }
                catch (Exception)
                {
                    // 读不了就当作不同，下面照常写
                }

                string reason;
                try
                {
                    // 玩家自己设成只读来固定设置的，不去绕过
                    var file = new FileInfo(path);
                    if (file.Exists && file.IsReadOnly)
                    {
                        Report(path, "文件是只读的，没有写入新的设置");
                        return false;
                    }

                    try
                    {
                        WriteThrough(temp, FileMode.Create, data, count);
                        ReplaceFile(temp, path);
                        return true;
                    }
                    catch (Exception)
                    {
                        TryDelete(temp);
                        throw;
                    }
                }
                catch (Exception ex)
                {
                    reason = ex.Message;
                }

                // 整体替换不成（目录不许新建文件、文件被占用等），退回直接写原文件
                try
                {
                    WriteThrough(path, FileMode.OpenOrCreate, data, count);
                    Report(path, $"无法整体替换（{reason}），已直接写入");
                    return true;
                }
                catch (Exception ex)
                {
                    Report(path, $"新的设置没有写入（{ex.Message}）");
                    return false;
                }
            }
        }

        private static bool IsSameOnDisk(string path, byte[] data, int count)
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length != count)
                return false;

            byte[] current = File.ReadAllBytes(path);
            if (current.Length != count)
                return false;
            for (int i = 0; i < count; i++)
            {
                if (current[i] != data[i])
                    return false;
            }

            return true;
        }

        /// <summary>
        /// 写完并要求系统落盘：替换之后马上断电或死机，文件也不会是空的。
        /// 先定长度再写，磁盘已满时在动到旧内容之前就会失败。
        /// </summary>
        private static void WriteThrough(string path, FileMode mode, byte[] data, int count)
        {
            // 允许别的程序同时读：直接写原文件时，它可能正被打开着
            using (var stream = new FileStream(path, mode, FileAccess.Write, FileShare.Read))
            {
                stream.SetLength(count);
                stream.Write(data, 0, count);
                stream.Flush(true);
            }
        }

        private static void ReplaceFile(string source, string target)
        {
            for (int attempt = 1; ; attempt++)
            {
                if (MoveFileExW(source, target, kMoveReplaceExisting))
                    return;

                int error = Marshal.GetLastWin32Error();
                bool busy = error == kErrorAccessDenied || error == kErrorSharingViolation || error == kErrorLockViolation;
                if (!busy || attempt == kReplaceAttempts)
                    throw new IOException($"系统错误 {error}");
                Thread.Sleep(kRetryDelayMs);
            }
        }

        private static void TryDelete(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception)
            {
                // 留下的临时文件无害，下次保存时覆盖
            }
        }

        private static void Report(string path, string message)
        {
            if (s_Reported.Add(path))
                ModLog.Warn(Tag, $"{Path.GetFileName(path)}: {message}");
        }

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool MoveFileExW(string source, string target, uint flags);

        #endregion
    }
}
