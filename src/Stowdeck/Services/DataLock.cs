using System.IO;

namespace Stowdeck.Services;

/// <summary>Another program has the lock, or the file, for longer than anybody waits. Nothing was changed.</summary>
public sealed class SharedFileBusyException(string message, Exception? inner = null) : IOException(message, inner);

/// <summary>
/// The one lock for everything Stowdeck and Stowdeck Building both write in the data folder: names, groups and the marks
/// for terminals being opened. Whoever changes one of them holds it from reading the file to having written it, so no
/// change is made to an old copy.
///
/// It's a file in the folder itself, <see cref="FileName"/>, held open with no sharing. So it belongs to the folder
/// however its path is spelt, and Windows lets go of it when a program ends in any way. It stays empty and is never
/// deleted: whether it's there says nothing, only whether it's held.
///
/// Reading needs no lock. Don't take it twice in one place: the second would wait for the first.
/// </summary>
public sealed class DataLock : IDisposable
{
    public const string FileName = "shared.lock";

    /// <summary>Nobody waits longer than this, for the lock and the change together: names are changed on a window's own thread.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(2);

    private readonly FileStream _file;
    private DataLock(FileStream file) => _file = file;

    /// <summary>
    /// Takes the lock, making the folder if it isn't there. Null if somebody else has it for all of
    /// <paramref name="patience"/>. Throws if the file can't be opened for any other reason (no rights, no disk).
    /// </summary>
    public static DataLock? TryTake(string dataDir, TimeSpan? patience = null)
    {
        long until = Environment.TickCount64 + (long)(patience ?? Patience).TotalMilliseconds;
        Directory.CreateDirectory(dataDir);
        var path = Path.Combine(dataDir, FileName);
        for (int wait = 2; ; wait = Math.Min(wait + 1, 8))
        {
            bool busy;
            try
            {
                // Reading is enough to keep everybody else out, and works even if the file was made read-only.
                return new DataLock(new FileStream(path, FileMode.OpenOrCreate, FileAccess.Read, FileShare.None, 1));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                busy = IsInUse(ex);
                if (Environment.TickCount64 >= until)
                {
                    if (busy) return null;
                    throw;
                }
            }
            Thread.Sleep(Random.Shared.Next(1, wait + 1)); // not in step with the others who wait
        }
    }

    /// <summary>Somebody has the file open right now (a sharing or lock violation), as opposed to it being out of reach.</summary>
    internal static bool IsInUse(Exception ex) => ex is IOException && (ex.HResult & 0xFFFF) is 32 or 33;

    public void Dispose() => _file.Dispose();
}
