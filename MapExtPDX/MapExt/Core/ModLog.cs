// Copyright (c) 2024 Noel2(Noel-leoN)
// Licensed under the MIT License.
// See LICENSE in the project root for full license information.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Colossal.Logging;
using Colossal.Logging.Diagnostics;

namespace MapExtPDX.MapExt.Core
{
    /// <summary>
    /// 全局统一日志门面。
    /// 所有系统/Patch 统一通过此类输出日志，确保格式一致性。
    /// 格式: [MapExt|Tag] Icon message
    /// </summary>
    public static class ModLog
    {
        private const string Tag = nameof(ModLog);

        #region 图标常量

        // 使用彩色 Emoji 图标，在日志查看器中更醒目
        private const string IconInfo  = "🔹";  // 普通信息
        private const string IconOk    = "✅";  // 成功/完成
        private const string IconWarn  = "⚠️";  // 警告
        private const string IconError = "❌";  // 错误
        private const string IconPatch = "🔧";  // 补丁操作
        private const string IconScan  = "🔍";  // 扫描/搜索
        private const string IconSwap  = "🔄";  // 替换
        private const string IconDebug = "🔸";  // DEBUG 级别

        #endregion

        #region 格式模板

        private static readonly object s_WriteLock = new object();
        private static readonly Encoding s_Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        private static bool s_NeedsAppend;

        // 写文件失败、改写到 Player.log 的条数与首条时间（受 s_WriteLock 保护）；恢复写入时先补一行提示
        private static int s_DivertedCount;
        private static DateTime s_FirstDivertedAt;

        /// <summary>
        /// 统一格式: [MapExt|tag] icon message
        /// </summary>
        private static string Fmt(string tag, string icon, string msg)
            => $"[MapExt|{tag}] {icon} {msg}";

        /// <summary>
        /// 直接以 <c>FileStream</c> 写入 <c>Logs/MapExtPDX.log</c>（对齐 Colossal 日志行头格式）。
        /// <para><b>为何绕过 <c>Colossal.Logging.UnityLogger</c></b>：
        /// 原版 <c>UnityLogger.Open()</c> 使用裸 <c>catch { Close(); }</c> 吞掉文件打开失败
        /// （杀毒软件扫描、云盘同步、外部独占锁、只读权限或磁盘满等），随后
        /// <c>Internal_WriteStream()</c> 未对 <c>m_StreamWriter</c> 判空即调用
        /// <c>SetSourceAndStd</c> 抛出 <c>NullReferenceException</c>；该异常又在
        /// <c>CustomLogHandler.LogFormat()</c> 内部被捕获并转发给 <c>LogException</c> →
        /// <c>ErrorDialogManager.OnException</c>（不检查 <c>showsErrorsInUI</c>），
        /// 因此外层 <c>try-catch</c> 与 <c>SetShowsErrorsInUI(false)</c> 均无法拦截 UI 红窗。</para>
        /// <para>进程内首次成功打开使用 <c>FileMode.Create</c>（保持每次启动覆盖旧日志的约定），
        /// 后续使用 <c>FileMode.Append</c>；共享模式为 <c>ReadWrite | Delete</c> 且写完即关，不常驻句柄。
        /// 仅复用 <see cref="Mod.Logger"/> 的 <c>logPath</c> 与 <c>isLevelEnabled</c>。</para>
        /// <para>无异常对象的 <c>Error</c> 在消息行后附调用方堆栈（对齐原版 <c>showsStackTraceAboveLevels</c>
        /// 默认为 <c>Error</c> 时的输出）。写文件失败的条目改写到 <c>Player.log</c> 并计数，
        /// 恢复写入时先补一行 <c>WARN</c> 提示，说明缺了多少条、从何时起。</para>
        /// </summary>
        private static void Write(Level level, string tag, string icon, string msg, Exception exception = null)
        {
            if (!IsLevelEnabled(level))
                return;

            string text = Fmt(tag, icon, msg);
            // 加锁前取栈，不延长持锁时间；带异常对象时异常自带堆栈，不再追加
            string callerStack = exception == null && level >= Level.Error ? CaptureCallerStack() : null;
            bool written = false;
            string logPath = ResolveLogPath();

            if (!string.IsNullOrEmpty(logPath))
            {
                lock (s_WriteLock)
                {
                    try
                    {
                        string dir = Path.GetDirectoryName(logPath);
                        if (!string.IsNullOrEmpty(dir))
                            Directory.CreateDirectory(dir);

                        FileMode mode = s_NeedsAppend ? FileMode.Append : FileMode.Create;
                        using (var stream = new FileStream(
                            logPath,
                            mode,
                            FileAccess.Write,
                            FileShare.ReadWrite | FileShare.Delete))
                        {
                            // 仅在真正打开成功后切为追加；若首条写入撞锁失败，后续首次成功仍覆盖上次启动日志
                            s_NeedsAppend = true;
                            using (var writer = new StreamWriter(stream, s_Utf8NoBom))
                            {
                                if (s_DivertedCount > 0)
                                {
                                    string since = s_FirstDivertedAt.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
                                    WriteHeader(writer, Level.Warn);
                                    writer.WriteLine(Fmt(Tag, IconWarn,
                                        $"此前有 {s_DivertedCount} 条日志（{since} 起）因本文件无法写入，已改写到 Player.log"));
                                }

                                WriteHeader(writer, level);
                                writer.WriteLine(text);
                                if (exception != null)
                                    writer.WriteLine(exception);
                                else if (callerStack != null)
                                    writer.Write(callerStack);   // 每帧一行，已含换行
                            }
                        }

                        s_DivertedCount = 0;
                        written = true;
                    }
                    catch
                    {
                        // I/O、权限或独占锁异常在此吸收：记入改写计数，释放文件锁后回退至 Player.log
                        if (s_DivertedCount++ == 0)
                            s_FirstDivertedAt = DateTime.Now;
                    }
                }
            }
            else
            {
                lock (s_WriteLock)
                {
                    // 日志路径暂不可用，同样计入改写计数，待恢复写入时一并提示
                    if (s_DivertedCount++ == 0)
                        s_FirstDivertedAt = DateTime.Now;
                }
            }

            if (!written || level >= Level.Warn)
                TryWriteToPlayerLog(level, text, exception, written ? null : callerStack);
        }

        /// <summary>
        /// 写行头 <c>[yyyy-MM-dd HH:mm:ss,fff] [LEVEL]  </c>，与原版 <c>DateTimeFormatter</c> 加默认两格缩进一致。
        /// </summary>
        private static void WriteHeader(StreamWriter writer, Level level)
        {
            writer.Write('[');
            writer.Write(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss,fff", CultureInfo.InvariantCulture));
            writer.Write("] [");
            writer.Write(level.name);
            writer.Write("]  ");
        }

        /// <summary>
        /// 取调用方堆栈，格式与原版 ERROR 条目附带的堆栈相同。
        /// 复用原版 <c>StackTraceHelper.ExtractStackTrace</c>：<c>skipFrames: 1</c> 跳过它自身，
        /// <c>startAfter</c> 跳过栈顶所有 <see cref="ModLog"/> 帧，从业务调用方开始输出，不受 JIT 内联影响。
        /// </summary>
        private static string CaptureCallerStack()
        {
            try
            {
                string stack = StackTraceHelper.ExtractStackTrace(1, typeof(ModLog));
                return string.IsNullOrEmpty(stack) ? null : stack;
            }
            catch
            {
                // 取栈失败不影响日志本身
                return null;
            }
        }

        private static bool IsLevelEnabled(Level level)
        {
            try
            {
                var logger = Mod.Logger;
                return logger == null || logger.isLevelEnabled(level);
            }
            catch
            {
                // Logger 状态异常时默认放行，避免丢失诊断日志
                return true;
            }
        }

        private static string ResolveLogPath()
        {
            try
            {
                string path = Mod.Logger?.logPath;
                if (!string.IsNullOrEmpty(path))
                    return path;
            }
            catch
            {
                // 回退至 LogManager 默认日志目录
            }

            try
            {
                string dir = LogManager.kDefaultLogPath;
                if (!string.IsNullOrEmpty(dir))
                    return Path.Combine(dir, $"{Mod.ModName}.log");
            }
            catch
            {
                // 极端初始化或退出阶段无法读取默认路径
            }

            return null;
        }

        /// <summary>
        /// <c>Player.log</c> 输出出口（用于直写失败降级，以及 <c>Warn</c>/<c>Error</c> 常态镜像）：
        /// 走 <c>UnityEngine.Debug.Log</c>（不经过 <c>Internal_WriteStream</c>）。
        /// 降级时连同调用方堆栈一起写出；常态镜像只带异常，堆栈已写在 <c>MapExtPDX.log</c>。
        /// 切勿改用 <c>LogType.Error</c>：无 <c>ILog</c> 参数时会以 <c>log = null</c> 触发
        /// <c>ErrorDialogManager.OnWarnOrHigher</c>，从而弹出 UI 红窗。
        /// </summary>
        private static void TryWriteToPlayerLog(Level level, string text, Exception exception, string callerStack)
        {
            try
            {
                string line = $"[{Mod.ModName}] [{level.name}]  {text}";
                if (exception != null)
                    line += $"\n{exception}";
                else if (callerStack != null)
                    line += $"\n{callerStack.TrimEnd()}";
                UnityEngine.Debug.Log(line);
            }
            catch
            {
                // 静默丢弃，确保日志故障不扩散至调用方
            }
        }

        #endregion

        #region 标准日志方法

        /// <summary>普通信息</summary>
        public static void Info(string tag, string msg)
            => Write(Level.Info, tag, IconInfo, msg);

        /// <summary>成功/完成</summary>
        public static void Ok(string tag, string msg)
            => Write(Level.Info, tag, IconOk, msg);

        /// <summary>补丁操作</summary>
        public static void Patch(string tag, string msg)
            => Write(Level.Info, tag, IconPatch, msg);

        /// <summary>扫描/搜索操作</summary>
        public static void Scan(string tag, string msg)
            => Write(Level.Info, tag, IconScan, msg);

        /// <summary>替换操作</summary>
        public static void Swap(string tag, string msg)
            => Write(Level.Info, tag, IconSwap, msg);

        /// <summary>警告</summary>
        public static void Warn(string tag, string msg)
            => Write(Level.Warn, tag, IconWarn, msg);

        /// <summary>错误</summary>
        public static void Error(string tag, string msg)
            => Write(Level.Error, tag, IconError, msg);

        /// <summary>错误（含异常）</summary>
        public static void Error(string tag, Exception e, string msg)
            => Write(Level.Error, tag, IconError, msg, e);

        /// <summary>
        /// 调试明细（仅 Debug 构建编译）。以 Info 级写出：Colossal 日志默认级别为 Info，Debug 级不会写盘。
        /// </summary>
        [System.Diagnostics.Conditional("DEBUG")]
        public static void Debug(string tag, string msg)
            => Write(Level.Info, tag, IconDebug, msg);

        #endregion

        #region 分组报告

        /// <summary>
        /// 输出一个带标题的分组报告块。
        /// 用于 PatchSet3 等需要输出多行汇总的场景。
        /// </summary>
        public static void Report(string tag, string title, Action<ReportBuilder> build)
        {
            if (!IsLevelEnabled(Level.Info))
                return;

            var rb = new ReportBuilder();
            build(rb);

            var sb = new StringBuilder();
            sb.AppendLine();
            sb.AppendLine($"┌─── {title} ───");
            foreach (var line in rb.Lines)
                sb.AppendLine($"│ {line}");
            sb.Append($"└─── {rb.Lines.Count} entries ───");

            Write(Level.Info, tag, IconOk, sb.ToString());
        }

        /// <summary>
        /// Report 构建器，用于在 lambda 中添加行
        /// </summary>
        public class ReportBuilder
        {
            internal readonly List<string> Lines = new List<string>();

            /// <summary>添加一行自由文本</summary>
            public void Add(string line) => Lines.Add(line);

            /// <summary>添加 key: value 格式的统计行</summary>
            public void Stat(string key, object value) => Lines.Add($"{key}: {value}");

            /// <summary>添加带替换图标的条目</summary>
            public void Item(string detail) => Lines.Add($"  {IconSwap} {detail}");
        }

        #endregion

        #region 工具方法

        // 正则: 匹配 [[完整程序集限定名]] 格式的泛型参数，提取短名称
        // 例: CellMapSystem`1[[Game.Simulation.AirPollution, Game, Version=...]] → CellMapSystem<AirPollution>
        private static readonly Regex GenericArgRegex = new Regex(
            @"`\d+\[\[([^,\]]+)(?:,[^\]]*)\]\]",
            RegexOptions.Compiled);

        /// <summary>
        /// 将 .NET 反射产生的冗长泛型类型名缩短为可读形式。
        /// <para>
        /// 例: "Game.Simulation.CellMapSystem`1[[Game.Simulation.AirPollution, Game, Version=0.0.0.0, ...]]"
        /// → "CellMapSystem&lt;AirPollution&gt;"
        /// </para>
        /// </summary>
        public static string ShortenTypeName(string fullName)
        {
            if (string.IsNullOrEmpty(fullName)) return fullName;

            // 1. 替换泛型参数 [[FullyQualified, Assembly, ...]] → <ShortName>
            string result = GenericArgRegex.Replace(fullName, m =>
            {
                string qualifiedName = m.Groups[1].Value; // e.g. "Game.Simulation.AirPollution"
                int lastDot = qualifiedName.LastIndexOf('.');
                string shortName = lastDot >= 0 ? qualifiedName.Substring(lastDot + 1) : qualifiedName;
                return $"<{shortName}>";
            });

            // 2. 去掉命名空间前缀 (保留最后一个 . 后面的部分)
            //    但要避免截断 "::" 分隔的方法名部分
            int colonIdx = result.IndexOf("::", StringComparison.Ordinal);
            if (colonIdx > 0)
            {
                string typePart = result.Substring(0, colonIdx);
                string methodPart = result.Substring(colonIdx); // "::MethodName"
                int lastDot = typePart.LastIndexOf('.');
                if (lastDot >= 0) typePart = typePart.Substring(lastDot + 1);
                result = typePart + methodPart;
            }
            else
            {
                int lastDot = result.LastIndexOf('.');
                if (lastDot >= 0) result = result.Substring(lastDot + 1);
            }

            return result;
        }

        #endregion
    }
}
