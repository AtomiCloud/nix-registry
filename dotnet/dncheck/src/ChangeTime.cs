using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DnCheck;

/// <summary>When a file last changed in any way. Unlike the write time, `cp -p`, `git stash pop` or `touch` cannot set it to an older one.</summary>
internal static class ChangeTime
{
    /// <summary>File systems round their clock down by up to this much.</summary>
    public static readonly TimeSpan Step = TimeSpan.FromMilliseconds(20);

    /// <summary>The beginning of time for a file that is not there.</summary>
    public static DateTime Of(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            if (!File.Exists(path)) return DateTime.MinValue;
            using var file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return GetFileInformationByHandleEx(file, 0, out var basic, Marshal.SizeOf<Basic>()) ? DateTime.FromFileTimeUtc(basic.Change) : throw new IOException($"{path} has no change time");
        }
        // .NET has asked the system for it, but does not hand it out. A link and the file behind it each have their own.
        if (LinkStat(path, out var link) != 0) return DateTime.MinValue;
        if (Math.Abs(DateTimeOffset.FromUnixTimeSeconds(link.Write).UtcTicks - File.GetLastWriteTimeUtc(path).Ticks) > TimeSpan.TicksPerSecond && File.Exists(path)) throw new IOException($"{path} has no change time that dncheck can read");
        return Stat(path, out var target) == 0 && target.Changed > link.Changed ? target.Changed : link.Changed;
    }

    [DllImport("libSystem.Native", EntryPoint = "SystemNative_LStat")]
    private static extern int LinkStat([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out Status status);

    [DllImport("libSystem.Native", EntryPoint = "SystemNative_Stat")]
    private static extern int Stat([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out Status status);

    [DllImport("kernel32.dll")]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int kind, out Basic basic, int size);

    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct Status
    {
        [FieldOffset(40)]
        public long Write;

        [FieldOffset(56)]
        public long Change;

        [FieldOffset(64)]
        public long ChangeNanoseconds;

        public readonly DateTime Changed => DateTimeOffset.FromUnixTimeSeconds(this.Change).UtcDateTime.AddTicks(this.ChangeNanoseconds / 100);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Basic
    {
        public long Creation;
        public long Access;
        public long Write;
        public long Change;
        public uint Attributes;
    }
}
