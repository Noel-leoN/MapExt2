// Copyright (c) 2024 Noel2(Noel-leoN)
// Licensed under the MIT License.
// See LICENSE in the project root for full license information.
// When using this part of the code, please clearly credit MapExt2 and the author.

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace MapExtPDX.MapExt.Tools.CrashRecording
{
    /// <summary>
    /// 循环记录最近 255 次命令缓冲回放。写在内存映射文件里：每次只是几次内存写入，游戏闪退后系统仍会把内容写回磁盘，
    /// 最后一条就是闪退前的最后一次回放（断电或系统死机时可能丢失）。
    ///
    /// <para><b>文件格式</b>（小端，共 64 KB；改动时同步读取脚本 <c>.agents/scripts/read_crash_record.py</c>）</para>
    /// <list type="bullet">
    /// <item>头 256 字节：魔数“ECBR”@0，版本@4，槽数@8，槽大小@12，开始时间（UTC 计时周期）@16，最后序号@24，
    /// 正常收尾为 1@28，当前工具与最近一次预览（UTF-8，以 0 结尾）@32。</item>
    /// <item>每槽 256 字节：序号@0，状态@4，画面帧@8，阶段@12，时间@16，录制链数@24，命令数@28，踩空数@32，来源系统编号@36，
    /// 来源系统名（UTF-8，以 0 结尾）@40。</item>
    /// </list>
    ///
    /// <para>本文件不引用 Unity，离线测试直接编译它。</para>
    /// </summary>
    internal static unsafe class PlaybackTrail
    {
        // === Constants ===

        #region Constants

        public const int SlotSize = 256;
        public const int Slots = 255;
        public const int FileSize = SlotSize * (Slots + 1);

        // 槽的状态
        public const int Playing = 1;
        public const int Done = 2;
        public const int Scanning = 3;

        // 命令数的特殊值
        public const int NotScanned = -1;
        public const int ScanFailed = -2;
        public const int TooManyCommands = -3;

        /// <summary>踩空数的特殊值：快速检查有疑点，但没有细查。</summary>
        public const int Doubtful = -1;

        private const int kMagic = 0x52424345; // "ECBR"
        private const int kVersion = 1;
        private const int kNoteOffset = 32;
        private const int kNameOffset = 40;
        private const int kNameSize = 96;

        // CreateFileW、CreateFileMappingW 与 MapViewOfFile 的参数
        private const uint kGenericReadWrite = 0xC0000000u;
        private const uint kShareAll = 7u;
        private const uint kCreateAlways = 2u;
        private const uint kAttributeNormal = 0x80u;
        private const uint kPageReadWrite = 4u;
        private const uint kMapReadWrite = 6u;

        #endregion

        // === Fields ===

        #region Fields

        /// <summary>读回来的最后一条记录。</summary>
        internal struct Tail
        {
            public bool ClosedNormally;
            public int Sequence;
            public int State;
            public int Frame;
            public int Phase;
            public int Findings;

            /// <summary>最后一条的时间；一次回放都没有时是开始记录的时间。</summary>
            public DateTime TimeUtc;

            public string System;
            public string Note;
        }

        private static readonly Dictionary<string, byte[]> s_Names = new Dictionary<string, byte[]>();
        private static byte* s_Base;
        private static byte* s_Slot;
        private static IntPtr s_File;
        private static IntPtr s_Map;
        private static int s_Sequence;

        #endregion

        // === Lifecycle ===

        #region Lifecycle

        /// <summary>新建一份循环记录。打不开时返回 false，其余方法随之变成空操作。</summary>
        public static bool Open(string path)
        {
            Close();
            s_File = CreateFileW(path, kGenericReadWrite, kShareAll, IntPtr.Zero, kCreateAlways, kAttributeNormal, IntPtr.Zero);
            if (s_File == new IntPtr(-1))
                return false;
            s_Map = CreateFileMappingW(s_File, IntPtr.Zero, kPageReadWrite, 0u, (uint)FileSize, null);
            if (s_Map == IntPtr.Zero)
            {
                CloseHandle(s_File);
                return false;
            }

            s_Base = (byte*)MapViewOfFile(s_Map, kMapReadWrite, 0u, 0u, new UIntPtr((uint)FileSize));
            if (s_Base == null)
            {
                CloseHandle(s_Map);
                CloseHandle(s_File);
                return false;
            }

            // 新文件映射出来全是 0，只写头
            s_Sequence = 0;
            *(int*)(s_Base + 4) = kVersion;
            *(int*)(s_Base + 8) = Slots;
            *(int*)(s_Base + 12) = SlotSize;
            *(long*)(s_Base + 16) = DateTime.UtcNow.Ticks;
            *(int*)s_Base = kMagic;
            return true;
        }

        /// <summary>正常收尾。没有走到这里的文件，下次启动时会被当作闪退留下的。</summary>
        public static void Close()
        {
            if (s_Base == null)
                return;
            *(int*)(s_Base + 28) = 1;
            UnmapViewOfFile((IntPtr)s_Base);
            s_Base = null;
            s_Slot = null;
            CloseHandle(s_Map);
            CloseHandle(s_File);
        }

        /// <summary>一次回放开始。先写内容、再写状态与最后序号，中途闪退也不会留下看似完整的半条记录。</summary>
        public static void Begin(int state, int frame, int phase, int chains, int systemId, string system)
        {
            if (s_Base == null)
                return;
            int sequence = ++s_Sequence;
            s_Slot = s_Base + SlotSize * (1 + (sequence - 1) % Slots);
            *(int*)(s_Slot + 4) = 0;
            *(int*)s_Slot = sequence;
            *(int*)(s_Slot + 8) = frame;
            *(int*)(s_Slot + 12) = phase;
            *(long*)(s_Slot + 16) = DateTime.UtcNow.Ticks;
            *(int*)(s_Slot + 24) = chains;
            *(int*)(s_Slot + 28) = NotScanned;
            *(int*)(s_Slot + 32) = 0;
            *(int*)(s_Slot + 36) = systemId;
            PutName(s_Slot + kNameOffset, system);
            *(int*)(s_Slot + 4) = state;
            *(int*)(s_Base + 24) = sequence;
        }

        /// <summary>扫描结束、即将真正回放。</summary>
        public static void Scanned(int commands, int findings)
        {
            if (s_Slot == null)
                return;
            *(int*)(s_Slot + 28) = commands;
            *(int*)(s_Slot + 32) = findings;
            *(int*)(s_Slot + 4) = Playing;
        }

        /// <summary>一次回放顺利结束。</summary>
        public static void End()
        {
            if (s_Slot != null)
                *(int*)(s_Slot + 4) = Done;
        }

        /// <summary>记下当前工具与最近一次预览的对象，过长时截断。</summary>
        public static void Note(string text)
        {
            if (s_Base == null)
                return;
            byte[] bytes = Encoding.UTF8.GetBytes(text ?? "");
            int length = Math.Min(bytes.Length, SlotSize - kNoteOffset - 1);
            for (int i = 0; i < length; i++)
                s_Base[kNoteOffset + i] = bytes[i];
            s_Base[kNoteOffset + length] = 0;
        }

        /// <summary>读一份已有循环记录的最后一条。不是本格式时返回 false；读文件出错时抛出异常。</summary>
        public static bool TryReadTail(string path, out Tail tail)
        {
            tail = default;
            byte[] data;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (stream.Length != FileSize)
                    return false;
                data = new byte[FileSize];
                int read = 0;
                while (read < FileSize)
                {
                    int got = stream.Read(data, read, FileSize - read);
                    if (got <= 0)
                        return false;
                    read += got;
                }
            }

            if (BitConverter.ToInt32(data, 0) != kMagic || BitConverter.ToInt32(data, 4) != kVersion)
                return false;
            tail.ClosedNormally = BitConverter.ToInt32(data, 28) != 0;
            tail.Note = ReadText(data, kNoteOffset, SlotSize - kNoteOffset);
            tail.Sequence = BitConverter.ToInt32(data, 24);
            tail.TimeUtc = new DateTime(BitConverter.ToInt64(data, 16), DateTimeKind.Utc);
            if (tail.Sequence <= 0)
                return true;

            int slot = SlotSize * (1 + (tail.Sequence - 1) % Slots);
            tail.State = BitConverter.ToInt32(data, slot + 4);
            tail.Frame = BitConverter.ToInt32(data, slot + 8);
            tail.Phase = BitConverter.ToInt32(data, slot + 12);
            tail.TimeUtc = new DateTime(BitConverter.ToInt64(data, slot + 16), DateTimeKind.Utc);
            tail.Findings = BitConverter.ToInt32(data, slot + 32);
            tail.System = ReadText(data, slot + kNameOffset, kNameSize);
            return true;
        }

        #endregion

        // === Helpers ===

        #region Helpers

        private static void PutName(byte* target, string name)
        {
            name = name ?? "";
            if (!s_Names.TryGetValue(name, out byte[] bytes))
            {
                byte[] all = Encoding.UTF8.GetBytes(name);
                bytes = new byte[kNameSize];
                Array.Copy(all, bytes, Math.Min(all.Length, kNameSize - 1));
                s_Names[name] = bytes;
            }

            fixed (byte* source = bytes)
            {
                for (int i = 0; i < kNameSize / 8; i++)
                    ((long*)target)[i] = ((long*)source)[i];
            }
        }

        /// <summary>读以 0 结尾的 UTF-8 文字；截断在半个字中间时去掉末尾的替换符。</summary>
        private static string ReadText(byte[] data, int offset, int size)
        {
            int length = 0;
            while (length < size && data[offset + length] != 0)
                length++;
            return Encoding.UTF8.GetString(data, offset, length).TrimEnd((char)0xFFFD);
        }

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateFileW(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateFileMappingW(IntPtr file, IntPtr security, uint protect, uint sizeHigh, uint sizeLow, string name);

        [DllImport("kernel32", SetLastError = true)]
        private static extern IntPtr MapViewOfFile(IntPtr map, uint access, uint offsetHigh, uint offsetLow, UIntPtr size);

        [DllImport("kernel32", SetLastError = true)]
        private static extern bool UnmapViewOfFile(IntPtr address);

        [DllImport("kernel32", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        #endregion
    }
}
