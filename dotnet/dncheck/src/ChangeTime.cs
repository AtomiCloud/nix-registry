using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DnCheck;

/// <summary>What lies under a name.</summary>
internal enum Thing
{
    /// <summary>Something that is no file and no folder, or that cannot be looked at.</summary>
    Unknown,

    /// <summary>Nothing.</summary>
    Absent,

    /// <summary>A file.</summary>
    File,

    /// <summary>A folder.</summary>
    Folder,
}

/// <param name="Changed">Nobody can set this one back.</param>
internal readonly record struct Look(Thing Thing, long Size = 0, long Written = 0, long Changed = 0);

/// <summary>When a file or folder last changed in any way. Unlike the write time, `cp -p`, `git stash pop` or `touch` cannot set it to an older one.</summary>
internal static class ChangeTime
{
    /// <summary>File systems round their clock down by up to this much.</summary>
    public static readonly TimeSpan Step = TimeSpan.FromMilliseconds(20);

    /// <summary>What there is under this name, links followed by the system itself. What it does not say is unknown, and that is not the same as nothing being there.</summary>
    public static Look LookAt(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            using var file = CreateFile(LongName(path), 0x80, FileShare.ReadWrite | FileShare.Delete, 0, FileMode.Open, 0x02000000, 0);
            // No such file, no such folder, no such drive, or no name that a file can have.
            if (file.IsInvalid) return new(Marshal.GetLastPInvokeError() is 2 or 3 or 15 or 123 ? Thing.Absent : Thing.Unknown);
            return GetFileInformationByHandleEx(file, 1, out Standard standard, Marshal.SizeOf<Standard>()) && GetFileInformationByHandleEx(file, 0, out Basic basic, Marshal.SizeOf<Basic>())
                ? new(standard.IsFolder != 0 ? Thing.Folder : Thing.File, standard.Size, basic.Write, basic.Change) : new(Thing.Unknown);
        }
        // Not there, or below something that is no folder.
        if (Stat(path, out var status) != 0) return new(Marshal.GetLastPInvokeError() is 2 or 20 ? Thing.Absent : Thing.Unknown);
        return new((status.Mode & 0xF000) switch { 0x8000 => Thing.File, 0x4000 => Thing.Folder, _ => Thing.Unknown }, status.Size, (status.Write * 1_000_000_000) + status.WriteNanoseconds, (status.Change * 1_000_000_000) + status.ChangeNanoseconds);
    }

    /// <summary>Whether this same file also lies elsewhere, by a hard link. No, where dncheck cannot tell.</summary>
    public static bool HasOtherNames(string path)
    {
        if (new FileInfo(path) is not { Exists: true, LinkTarget: null }) return false;
        try
        {
            if (OperatingSystem.IsWindows())
            {
                using var file = Open(path);
                return GetFileInformationByHandleEx(file, 1, out Standard standard, Marshal.SizeOf<Standard>()) && standard.Names > 1;
            }
            // The two differ in their struct, and .NET hides this number.
            if (OperatingSystem.IsMacOS()) return (RuntimeInformation.ProcessArchitecture == Architecture.X64 ? MacStat64(path, out var mac) : MacStat(path, out mac)) == 0 && mac.Names > 1;
            return LinuxStat(-100, path, 0, 4, out var linux) == 0 && linux.Names > 1;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    /// <summary>The beginning of time for a file that is not there.</summary>
    public static DateTime Of(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            if (!Path.Exists(path)) return DateTime.MinValue;
            using var file = Open(path);
            return GetFileInformationByHandleEx(file, 0, out Basic basic, Marshal.SizeOf<Basic>()) ? DateTime.FromFileTimeUtc(basic.Change) : throw new IOException($"{path} has no change time");
        }
        // .NET has asked the system for it, but does not hand it out. A link and the file behind it each have their own.
        if (LinkStat(path, out var link) != 0) return DateTime.MinValue;
        if (Math.Abs(DateTimeOffset.FromUnixTimeSeconds(link.Write).UtcTicks - File.GetLastWriteTimeUtc(path).Ticks) > TimeSpan.TicksPerSecond && File.Exists(path)) throw new IOException($"{path} has no change time that dncheck can read");
        return Stat(path, out var target) == 0 && target.Changed > link.Changed ? target.Changed : link.Changed;
    }

    // Windows only, where .NET opens no folder. It asks for no more than the attributes, and allows every other use meanwhile.
    private static SafeFileHandle Open(string path)
    {
        var file = CreateFile(LongName(path), 0x80, FileShare.ReadWrite | FileShare.Delete, 0, FileMode.Open, 0x02000000, 0);
        return file.IsInvalid ? throw new IOException($"{path} cannot be opened: {Marshal.GetLastPInvokeErrorMessage()}") : file;
    }

    private static string LongName(string path) => path.Length < 248 || path.StartsWith(@"\\", StringComparison.Ordinal) ? path : @"\\?\" + Path.GetFullPath(path);

    [DllImport("libc.so.6", EntryPoint = "statx")]
    private static extern int LinuxStat(int folder, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags, uint wanted, out Linux status);

    [DllImport("libSystem.dylib", EntryPoint = "stat")]
    private static extern int MacStat([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out Mac status);

    [DllImport("libSystem.dylib", EntryPoint = "stat$INODE64")]
    private static extern int MacStat64([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out Mac status);

    [DllImport("libSystem.Native", EntryPoint = "SystemNative_LStat")]
    private static extern int LinkStat([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out Status status);

    [DllImport("libSystem.Native", EntryPoint = "SystemNative_Stat", SetLastError = true)]
    private static extern int Stat([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out Status status);

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string path, uint access, FileShare share, nint security, FileMode mode, uint flags, nint template);

    [DllImport("kernel32.dll")]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int kind, out Basic basic, int size);

    [DllImport("kernel32.dll")]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int kind, out Standard standard, int size);

    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct Linux
    {
        [FieldOffset(16)]
        public uint Names;
    }

    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct Mac
    {
        [FieldOffset(6)]
        public ushort Names;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct Standard
    {
        [FieldOffset(8)]
        public long Size;

        [FieldOffset(16)]
        public uint Names;

        [FieldOffset(21)]
        public byte IsFolder;
    }

    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct Status
    {
        [FieldOffset(4)]
        public int Mode;

        [FieldOffset(16)]
        public long Size;

        [FieldOffset(40)]
        public long Write;

        [FieldOffset(48)]
        public long WriteNanoseconds;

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
