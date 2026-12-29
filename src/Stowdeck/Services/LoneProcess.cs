using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Stowdeck.Services;

/// <summary>
/// Runs a program that can't start another one, whatever it's told to: it begins inside a Windows job that allows one
/// process and ends with Stowdeck. It has no console or window, and nothing to read. Only <see cref="LaunchGuard"/>
/// uses this, for its read-only git queries. Throws if Windows can't do it: the program then doesn't run at all.
/// </summary>
internal static class LoneProcess
{
    /// <param name="ExitCode">Null if it was ended because its time was up.</param>
    /// <param name="WantedAnother">It tried to start another program (Windows refused), so what it says may be wrong.</param>
    internal sealed record Result(int ProcessId, int? ExitCode, string StdOut, bool WantedAnother);

    internal static Result Run(ProcessStartInfo psi, TimeSpan timeout)
    {
        using var job = CreateJobObjectW(0, null);
        var limits = new byte[144]; // JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        BitConverter.GetBytes(ActiveProcessLimit | DieOnUnhandledException | KillOnJobClose).CopyTo(limits, 16);
        BitConverter.GetBytes(1).CopyTo(limits, 40); // processes
        if (job.IsInvalid || !SetInformationJobObject(job, 9, limits, limits.Length)) throw new Win32Exception();
        using var news = CreateIoCompletionPort(-1, 0, 0, 1); // where Windows says that it refused a second one
        var port = new byte[16]; // JOBOBJECT_ASSOCIATE_COMPLETION_PORT
        BitConverter.GetBytes((long)news.DangerousGetHandle()).CopyTo(port, 8);
        if (news.IsInvalid || !SetInformationJobObject(job, 7, port, port.Length)) throw new Win32Exception();

        using var output = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable, PipeSize);
        using var error = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable, PipeSize);
        using var nothing = File.OpenHandle("NUL", FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Inheritable);
        using var process = Start(psi, job, nothing.DangerousGetHandle(), output.ClientSafePipeHandle.DangerousGetHandle(),
            error.ClientSafePipeHandle.DangerousGetHandle(), out int id);
        output.DisposeLocalCopyOfClientHandle();
        error.DisposeLocalCopyOfClientHandle();

        // It's alone in its job, so when it has ended it has said everything: what's in the pipes then is the rest. The end of
        // the pipes says nothing: a terminal that Stowdeck opened at the same moment may have been given them too, and keep them.
        var said = new MemoryStream();
        var buffer = new byte[64 * 1024];
        long began = Stopwatch.GetTimestamp();
        for (bool more = true; ;)
        {
            bool ended = WaitForSingleObject(process, more ? 0u : 10u) == 0; // asked before looking into the pipes
            more = Take(output, buffer, said) | Take(error, buffer, Stream.Null);
            if (ended && !more) break;
            if (ended || Stopwatch.GetElapsedTime(began) < timeout) continue;
            TerminateJobObject(job, 1); // our own child only
            return new Result(id, null, "", false);
        }

        if (!GetExitCodeProcess(process, out int exit)) throw new Win32Exception();
        bool refused = false;
        while (GetQueuedCompletionStatus(news, out uint message, out _, out _, 0)) refused |= message == ActiveProcessLimitReached;
        return new Result(id, exit, Encoding.UTF8.GetString(said.GetBuffer(), 0, (int)said.Length), refused);
    }

    /// <summary>Takes what's in the pipe now, without waiting for more. False if it's empty.</summary>
    private static bool Take(AnonymousPipeServerStream pipe, byte[] buffer, Stream to)
    {
        if (!PeekNamedPipe(pipe.SafePipeHandle, 0, 0, 0, out int there, 0) || there == 0) return false; // false as well when it's empty and closed
        int n = pipe.Read(buffer, 0, Math.Min(there, buffer.Length));
        to.Write(buffer, 0, n);
        return n > 0;
    }

    private static SafeProcessHandle Start(ProcessStartInfo psi, SafeFileHandle job, nint input, nint output, nint error, out int id)
    {
        var line = new StringBuilder(Quoted(psi.FileName));
        foreach (var a in psi.ArgumentList) line.Append(' ').Append(Quoted(a));
        var environment = string.Concat(psi.Environment.Where(e => e.Value != null).OrderBy(e => e.Key, StringComparer.OrdinalIgnoreCase)
            .Select(e => $"{e.Key}={e.Value}\0")) + "\0";
        nint size = 0;
        InitializeProcThreadAttributeList(0, 2, 0, ref size);
        var list = Marshal.AllocHGlobal(size);
        var jobs = GCHandle.Alloc(new[] { job.DangerousGetHandle() }, GCHandleType.Pinned);
        var handles = GCHandle.Alloc(new[] { input, output, error }, GCHandleType.Pinned);
        bool begun = false;
        try
        {
            begun = InitializeProcThreadAttributeList(list, 2, 0, ref size);
            // in the job from its first moment, and with these three handles of ours and no others
            if (!begun || !UpdateProcThreadAttribute(list, 0, AttributeJobList, jobs.AddrOfPinnedObject(), nint.Size, 0, 0) ||
                !UpdateProcThreadAttribute(list, 0, AttributeHandleList, handles.AddrOfPinnedObject(), nint.Size * 3, 0, 0))
                throw new Win32Exception();
            var how = new StartupInfoEx { Size = Marshal.SizeOf<StartupInfoEx>(), Flags = UseStdHandles, Input = input, Output = output, Error = error, List = list };
            if (!CreateProcessW(psi.FileName, line, 0, 0, true, DetachedProcess | UnicodeEnvironment | ExtendedStartupInfo, environment,
                    psi.WorkingDirectory, ref how, out var made))
                throw new Win32Exception();
            CloseHandle(made.Thread);
            id = made.ProcessId;
            return new SafeProcessHandle(made.Process, ownsHandle: true);
        }
        finally
        {
            if (begun) DeleteProcThreadAttributeList(list);
            Marshal.FreeHGlobal(list);
            jobs.Free();
            handles.Free();
        }
    }

    /// <summary>One argument, written so that the program gets exactly this text (CommandLineToArgvW's rules).</summary>
    internal static string Quoted(string arg)
    {
        if (arg.Length > 0 && !arg.Any(c => c is ' ' or '\t' or '\n' or '\v' or '"')) return arg;
        var sb = new StringBuilder("\"");
        int slashes = 0;
        foreach (char c in arg)
        {
            if (c == '\\') { slashes++; continue; }
            sb.Append('\\', c == '"' ? slashes * 2 + 1 : slashes).Append(c);
            slashes = 0;
        }
        return sb.Append('\\', slashes * 2).Append('"').ToString();
    }

    private const int PipeSize = 1024 * 1024; // so that it seldom has to wait for us
    private const int ActiveProcessLimit = 0x8, DieOnUnhandledException = 0x400, KillOnJobClose = 0x2000;
    private const uint ActiveProcessLimitReached = 3; // JOB_OBJECT_MSG_ACTIVE_PROCESS_LIMIT
    private const int UseStdHandles = 0x100, DetachedProcess = 0x8, UnicodeEnvironment = 0x400, ExtendedStartupInfo = 0x80000;
    private const nint AttributeHandleList = 0x20002, AttributeJobList = 0x2000D;

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfoEx
    {
        public int Size;
        public nint Reserved, Desktop, Title;
        public int X, Y, Width, Height, Columns, Rows, Fill, Flags;
        public short Display, More;
        public nint Reserved2, Input, Output, Error, List;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public nint Process, Thread;
        public int ProcessId, ThreadId;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern SafeFileHandle CreateJobObjectW(nint security, string? name);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(SafeFileHandle job, int kind, byte[] info, int size);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeFileHandle CreateIoCompletionPort(nint file, nint port, nuint key, int threads);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetQueuedCompletionStatus(SafeFileHandle port, out uint message, out nuint key, out nint about, uint milliseconds);
    [DllImport("kernel32.dll")]
    private static extern bool PeekNamedPipe(SafePipeHandle pipe, nint buffer, int size, nint read, out int available, nint left);
    [DllImport("kernel32.dll")]
    private static extern bool TerminateJobObject(SafeFileHandle job, uint exitCode);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool InitializeProcThreadAttributeList(nint list, int count, int flags, ref nint size);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool UpdateProcThreadAttribute(nint list, int flags, nint attribute, nint value, nint size, nint previous, nint returned);
    [DllImport("kernel32.dll")]
    private static extern void DeleteProcThreadAttributeList(nint list);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern bool CreateProcessW(string program, StringBuilder commandLine, nint process, nint thread, bool inherit, int flags,
        string environment, string directory, ref StartupInfoEx startup, out ProcessInformation made);
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(SafeProcessHandle process, uint milliseconds);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetExitCodeProcess(SafeProcessHandle process, out int exitCode);
}
