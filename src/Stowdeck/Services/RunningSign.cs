using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace Stowdeck.Services;

/// <summary>
/// The sign that Stowdeck is running, in its window or its tray, and which folder it uses. Up to 2.3 Stowdeck read the
/// names once and later wrote all of them back, so nobody else may change them while such a version runs. From 2.4 on it
/// shows this sign, and then it's safe.
///
/// The sign is a small piece of named memory, so it goes when Stowdeck ends in any way and there's never an old one.
/// Its text is JSON: {"version":"2.4.0","shares":1,"pid":1234,"folder":"C:\\…"}. More fields may come.
/// </summary>
public sealed class RunningSign : IDisposable
{
    public const string SignName = @"Local\Stowdeck.Sign";
    /// <summary>Held by every version of Stowdeck's window and tray, with or without the sign.</summary>
    public const string InstanceName = @"Local\Stowdeck.Instance";
    /// <summary>The way of sharing described in <see cref="DataLock"/> and <see cref="SharedFile{T}"/>. A later, different one would have another number.</summary>
    public const int Shares = 1;
    private const int Size = 4096;

    public enum State
    {
        /// <summary>Stowdeck isn't running.</summary>
        NotRunning,
        /// <summary>It's running, uses this folder and shares it.</summary>
        SharesThisFolder,
        /// <summary>It's running without a sign: a version before 2.4.</summary>
        Older,
        /// <summary>It's running with another data folder.</summary>
        AnotherFolder,
        /// <summary>It's running, but its sign can't be read or understood (started as administrator, say, or a later version).</summary>
        Unclear,
    }

    private readonly MemoryMappedFile _memory;
    private RunningSign(MemoryMappedFile memory) => _memory = memory;

    /// <summary>Shows the sign for as long as the result isn't disposed. Only the one Stowdeck that has the window or tray does this. Null if it couldn't be shown.</summary>
    public static RunningSign? Show(string dataDir, string version, string name = SignName)
    {
        MemoryMappedFile? memory = null;
        try
        {
            var text = JsonSerializer.SerializeToUtf8Bytes(new { version, shares = Shares, pid = Environment.ProcessId, folder = Normal(dataDir) });
            if (text.Length > Size - 4) return null;
            // Somebody may still be reading the sign of the Stowdeck before this one: then it's written over.
            memory = MemoryMappedFile.CreateOrOpen(name, Size);
            using var view = memory.CreateViewAccessor();
            view.Write(0, 0);
            view.WriteArray(4, text, 0, text.Length);
            view.Write(0, text.Length); // last, so half a sign is never read
            return new RunningSign(memory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            memory?.Dispose();
            return null;
        }
    }

    /// <summary>
    /// Whether Stowdeck is running and how it uses <paramref name="dataDir"/>. For Stowdeck Building, under the lock and before
    /// every change. It's running for a moment before it shows its sign, so <see cref="State.Older"/> and
    /// <see cref="State.Unclear"/> are only said after <paramref name="patience"/>: a second, unless you say otherwise.
    /// </summary>
    public static State Look(string dataDir, string name = SignName, string instance = InstanceName, TimeSpan? patience = null)
    {
        long until = Environment.TickCount64 + (long)(patience ?? TimeSpan.FromSeconds(1)).TotalMilliseconds;
        while (true)
        {
            var state = LookOnce(dataDir, name, instance);
            if (state is not (State.Older or State.Unclear) || Environment.TickCount64 >= until) return state;
            Thread.Sleep(20);
        }
    }

    private static State LookOnce(string dataDir, string name, string instance)
    {
        try
        {
            using var memory = MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.Read);
            using var view = memory.CreateViewAccessor(0, Size, MemoryMappedFileAccess.Read);
            int length = view.ReadInt32(0);
            if (length is <= 0 or > Size - 4) return State.Unclear;
            var bytes = new byte[length];
            view.ReadArray(4, bytes, 0, length);
            using var sign = JsonDocument.Parse(bytes);
            if (!sign.RootElement.TryGetProperty("shares", out var shares) || !shares.TryGetInt32(out var way) || way != Shares) return State.Unclear;
            var folder = sign.RootElement.GetProperty("folder").GetString();
            return folder != null && SameFolder(folder, Normal(dataDir)) ? State.SharesThisFolder : State.AnotherFolder;
        }
        catch (FileNotFoundException) { } // no sign
        catch (Exception) { return State.Unclear; }

        // Only opened, never made, and let go at once: Stowdeck itself goes by whether this exists.
        try
        {
            if (!Mutex.TryOpenExisting(instance, out var running)) return State.NotRunning;
            running.Dispose();
            return State.Older;
        }
        catch (UnauthorizedAccessException) { return State.Unclear; } // it's there, but as administrator
        catch (IOException) { return State.Unclear; }
    }

    /// <summary>Why names and groups can't be changed from Stowdeck Building at the moment, in words to show, or null when they can.</summary>
    public static string? WhyNot(string dataDir) => WhyNot(Look(dataDir));

    internal static string? WhyNot(State state) => state switch
    {
        State.NotRunning or State.SharesThisFolder => null,
        State.Older => "The Stowdeck that's running is older than 2.4, and could write over this change. Update it, or exit it first (right-click its icon beside the clock, then Exit).",
        State.AnotherFolder => "Stowdeck is running with another data folder, so its names and groups aren't these ones. Exit it first to change these.",
        _ => "Stowdeck is running, but it can't be asked whether this change is safe. Exit it first (right-click its icon beside the clock, then Exit).",
    };

    private static string Normal(string folder) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));

    /// <summary>The same folder, also by way of a link or another spelling of the path: Windows knows it by a number.</summary>
    private static bool SameFolder(string a, string b) =>
        string.Equals(a, b, StringComparison.OrdinalIgnoreCase) || (NumberOf(a) is { } one && one == NumberOf(b));

    private static (uint Volume, uint High, uint Low)? NumberOf(string folder)
    {
        const uint anyShare = 7, openExisting = 3, folders = 0x02000000; // FILE_FLAG_BACKUP_SEMANTICS
        using var handle = CreateFileW(folder, 0, anyShare, IntPtr.Zero, openExisting, folders, IntPtr.Zero);
        return !handle.IsInvalid && GetFileInformationByHandle(handle, out var info) ? (info.Volume, info.IndexHigh, info.IndexLow) : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME Created, Used, Written;
        public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint how, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileInformation information);

    public void Dispose() => _memory.Dispose();
}
