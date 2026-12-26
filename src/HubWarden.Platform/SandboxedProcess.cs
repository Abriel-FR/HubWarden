using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace HubWarden.Platform;

/// <summary>What a sandboxed program answered. <see cref="ExitCode"/> is null if it took too long and was stopped.</summary>
internal sealed record SandboxResult(int? ExitCode, byte[] Output);

/// <summary>
/// Runs one of our programs in an AppContainer that has no capability: no network, no file of the user, nothing to write to.
/// It can only read its input and write its output. A job also forbids it to start a program and limits its memory.
/// </summary>
internal static partial class SandboxedProcess
{
    // Windows keeps an empty folder of this name for the container, in %LOCALAPPDATA%\Packages.
    private const string ContainerName = "HubWarden.Reader";
    private const int AlreadyExists = unchecked((int)0x800700B7);

    private static readonly Lock ContainerLock = new();

    private const nuint MaxMemory = 512u * 1024 * 1024;
    private const int SecurityCapabilities = 0x20009;
    private const int HandleList = 0x20002;
    private const uint StartSuspended = 0x4;
    private const uint ExtendedStartupInfo = 0x80000;
    private const uint NoWindow = 0x08000000;
    private const uint UseStandardHandles = 0x100;
    private const uint HandleInherit = 1;

    private const int JobExtendedLimits = 9;
    private const int JobUserInterfaceLimits = 4;

    // One process, limited memory, no crash report (it could hold a piece of the document), ends with the app.
    private const uint JobLimits = 0x8 | 0x100 | 0x400 | 0x2000;
    private const uint AllUserInterfaceLimits = 0xFF; // Clipboard, other windows, desktop, display settings...

    /// <summary>
    /// Blocks until the program ends. Its own threads only: on a busy PC the shared ones can take seconds to come,
    /// and a good document would be taken for one that never ends.
    /// </summary>
    /// <exception cref="Win32Exception">The program could not be started.</exception>
    public static SandboxResult Run(string program, string arguments, ReadOnlyMemory<byte> input, int maxOutput, TimeSpan timeout, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (process, job, toProcess, fromProcess) = Start(program, arguments);
        using (process)
        using (job)
        using (toProcess)
        using (fromProcess)
        {
            byte[]? output = null;
            var writing = new Thread(() => Write(toProcess, input)) { IsBackground = true };
            var reading = new Thread(() =>
            {
                output = Read(fromProcess, maxOutput);
                if (output is null)
                {
                    TerminateJobObject(job, 1); // Said too much.
                }
            }) { IsBackground = true };
            writing.Start();
            reading.Start();

            using var ended = new ManualResetEvent(false) { SafeWaitHandle = new SafeWaitHandle(process.DangerousGetHandle(), false) };
            var inTime = WaitHandle.WaitAny([ended, cancellationToken.WaitHandle], timeout) == 0;
            if (!inTime)
            {
                TerminateJobObject(job, 1);
                ended.WaitOne();
            }

            // The pipes closed with the process: both threads end too.
            writing.Join();
            reading.Join();
            cancellationToken.ThrowIfCancellationRequested();
            Check(GetExitCodeProcess(process, out var exitCode));
            return new SandboxResult(inTime && output is not null ? exitCode : null, output ?? []);
        }
    }

    private static void Write(SafeFileHandle pipe, ReadOnlyMemory<byte> input)
    {
        try
        {
            using var stream = new FileStream(pipe, FileAccess.Write, 0);
            stream.Write(input.Span);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // It ended before reading everything: its exit code says why.
        }
    }

    /// <returns>Null if the program said too much, or if its answer could not be read.</returns>
    private static byte[]? Read(SafeFileHandle pipe, int max)
    {
        try
        {
            using var stream = new FileStream(pipe, FileAccess.Read, 0);
            using var output = new MemoryStream();
            var buffer = new byte[8192];
            while (stream.Read(buffer) is var read and > 0)
            {
                output.Write(buffer, 0, read);
                if (output.Length > max)
                {
                    return null;
                }
            }

            return output.ToArray();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

// The calls to Windows.
internal static unsafe partial class SandboxedProcess
{
    private static (SafeProcessHandle Process, SafeFileHandle Job, SafeFileHandle ToProcess, SafeFileHandle FromProcess) Start(string program, string arguments)
    {
        void* container = null;
        void* attributes = null;
        var job = CreateLimitedJob();
        SafeFileHandle? childInput = null, toProcess = null, fromProcess = null, childOutput = null;
        try
        {
            (childInput, toProcess) = NewPipe(childReads: true);
            (fromProcess, childOutput) = NewPipe(childReads: false);
            container = GetContainer();

            nuint size = 0;
            _ = InitializeProcThreadAttributeList(null, 2, 0, &size);
            attributes = NativeMemory.Alloc(size);
            Check(InitializeProcThreadAttributeList(attributes, 2, 0, &size));
            var capabilities = new Capabilities { Container = container }; // None.
            Check(UpdateProcThreadAttribute(attributes, 0, SecurityCapabilities, &capabilities, (nuint)sizeof(Capabilities), null, null));
            var handles = stackalloc nint[] { childInput.DangerousGetHandle(), childOutput.DangerousGetHandle() };
            Check(UpdateProcThreadAttribute(attributes, 0, HandleList, handles, (nuint)(2 * sizeof(nint)), null, null));

            var startup = new StartupInfo
            {
                Size = (uint)sizeof(StartupInfo),
                Flags = UseStandardHandles,
                Input = handles[0],
                Output = handles[1],
                Error = handles[1],
                Attributes = attributes,
            };
            var command = $"\"{program}\" {arguments}\0".ToCharArray();
            ProcessInfo started;
            fixed (char* line = command)
            {
                Check(CreateProcess(
                    program, line, null, null, true, StartSuspended | ExtendedStartupInfo | NoWindow, null, Path.GetDirectoryName(program), &startup, &started));
            }

            var process = new SafeProcessHandle(started.Process, true);
            using var thread = new SafeFileHandle(started.Thread, true);
            if (!AssignProcessToJobObject(job, process) || ResumeThread(thread) == uint.MaxValue)
            {
                var error = Marshal.GetLastPInvokeError();
                TerminateProcess(process, 1); // Never runs without its limits.
                process.Dispose();
                throw new Win32Exception(error);
            }

            return (process, job, toProcess, fromProcess);
        }
        catch
        {
            job.Dispose();
            toProcess?.Dispose();
            fromProcess?.Dispose();
            throw;
        }
        finally
        {
            childInput?.Dispose();
            childOutput?.Dispose();
            if (attributes is not null)
            {
                DeleteProcThreadAttributeList(attributes);
                NativeMemory.Free(attributes);
            }

            if (container is not null)
            {
                FreeSid(container);
            }
        }
    }

    /// <summary>Identity of the container. Windows refuses to start a program in a container that was never registered.</summary>
    private static void* GetContainer()
    {
        // The very first registration takes a moment: a program started meanwhile would fail.
        lock (ContainerLock)
        {
            void* container;
            var result = CreateAppContainerProfile(ContainerName, "HubWarden document reader", "Reads documents without any access to the PC", null, 0, &container);
            if (result == AlreadyExists)
            {
                result = DeriveAppContainerSidFromAppContainerName(ContainerName, &container);
            }

            return result >= 0 ? container : throw new Win32Exception(result);
        }
    }

    private static SafeFileHandle CreateLimitedJob()
    {
        var job = CreateJobObject(null, null);
        try
        {
            Check(!job.IsInvalid);
            var limits = new ExtendedLimits { Flags = JobLimits, ActiveProcesses = 1, ProcessMemory = MaxMemory };
            Check(SetInformationJobObject(job, JobExtendedLimits, &limits, (uint)sizeof(ExtendedLimits)));
            var userInterface = AllUserInterfaceLimits;
            Check(SetInformationJobObject(job, JobUserInterfaceLimits, &userInterface, sizeof(uint)));
            return job;
        }
        catch
        {
            job.Dispose();
            throw;
        }
    }

    private static (SafeFileHandle Read, SafeFileHandle Write) NewPipe(bool childReads)
    {
        Check(CreatePipe(out var read, out var write, null, 0));
        Check(SetHandleInformation(childReads ? read : write, HandleInherit, HandleInherit));
        return (read, write);
    }

    private static void Check(bool ok)
    {
        if (!ok)
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Capabilities
    {
        public void* Container;
        public void* List;
        public uint Count;
        public uint Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfo
    {
        public uint Size;
        public nint Reserved1;
        public nint Desktop;
        public nint Title;
        public uint X;
        public uint Y;
        public uint Width;
        public uint Height;
        public uint CharactersX;
        public uint CharactersY;
        public uint Fill;
        public uint Flags;
        public ushort Show;
        public ushort Reserved2;
        public nint Reserved3;
        public nint Input;
        public nint Output;
        public nint Error;
        public void* Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo
    {
        public nint Process;
        public nint Thread;
        public uint ProcessId;
        public uint ThreadId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits
    {
        public long ProcessTime;
        public long JobTime;
        public uint Flags;
        public nuint MinWorkingSet;
        public nuint MaxWorkingSet;
        public uint ActiveProcesses;
        public nuint Affinity;
        public uint Priority;
        public uint Scheduling;
        public fixed ulong Io[6];
        public nuint ProcessMemory;
        public nuint JobMemory;
        public nuint PeakProcessMemory;
        public nuint PeakJobMemory;
    }

    [LibraryImport("userenv.dll", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int CreateAppContainerProfile(string name, string displayName, string description, void* capabilities, uint count, void** sid);

    [LibraryImport("userenv.dll", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int DeriveAppContainerSidFromAppContainerName(string name, void** sid);

    [LibraryImport("advapi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial void* FreeSid(void* sid);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool InitializeProcThreadAttributeList(void* list, int count, uint flags, nuint* size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UpdateProcThreadAttribute(void* list, uint flags, nuint attribute, void* value, nuint size, void* previous, nuint* returned);

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial void DeleteProcThreadAttributeList(void* list);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreatePipe(out SafeFileHandle read, out SafeFileHandle write, void* security, uint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetHandleInformation(SafeFileHandle handle, uint mask, uint flags);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateProcessW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateProcess(
        string program, char* commandLine, void* processSecurity, void* threadSecurity, [MarshalAs(UnmanagedType.Bool)] bool inheritHandles, uint flags,
        void* environment, string? folder, StartupInfo* startup, ProcessInfo* process);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateJobObjectW", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial SafeFileHandle CreateJobObject(void* security, char* name);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetInformationJobObject(SafeFileHandle job, int kind, void* information, uint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AssignProcessToJobObject(SafeFileHandle job, SafeProcessHandle process);

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TerminateJobObject(SafeFileHandle job, uint exitCode);

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TerminateProcess(SafeProcessHandle process, uint exitCode);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint ResumeThread(SafeFileHandle thread);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetExitCodeProcess(SafeProcessHandle process, out int exitCode);
}
