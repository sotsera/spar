using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Probe;

internal enum LaunchMode
{
    /// <summary>Explorer's <c>shell:AppsFolder\&lt;family&gt;!App</c>: the Start menu's activation.</summary>
    Shell,

    /// <summary><c>CreateProcess</c> with nothing added.</summary>
    Plain,

    /// <summary>In a new job at creation (<c>PROC_THREAD_ATTRIBUTE_JOB_LIST</c>), kill on close: the fixture's job.</summary>
    Job,

    /// <summary>In a new job at creation, with no limits.</summary>
    JobWithoutLimits,

    /// <summary>In a new job at creation, kill on close and breakaway allowed.</summary>
    JobBreakawayOk,

    /// <summary>Two inherited pipes through <c>PROC_THREAD_ATTRIBUTE_HANDLE_LIST</c>, as the fixture's output.</summary>
    Handles,

    /// <summary>An explicit environment block (the probe's own), as the fixture passes one.</summary>
    Environment,

    HandlesAndEnvironment,

    /// <summary>All the fixture does: the job list, the handle list and the environment block.</summary>
    Fixture,

    /// <summary>Created suspended with no attribute, then assigned to the kill-on-close job and resumed.</summary>
    AssignAfter,
}

internal sealed class Launch(LaunchMode mode) : IDisposable
{
    public LaunchMode Mode { get; } = mode;
    public bool Started { get; set; }
    public int Error { get; set; }
    public nint Process { get; set; }
    public nint Job { get; set; }
    public uint ProcessId { get; set; }
    public string Package { get; set; } = "";
    public string InJob { get; set; } = "";
    public string Extra { get; set; } = "";

    public string Describe() => Started
        ? $"[{Mode}] pid {ProcessId} package {Package} in-job {InJob}{Extra}"
        : $"[{Mode}] error {Error} (0x{Error:X8}){Extra}";

    public async Task<int?> WaitForExit(TimeSpan limit)
    {
        if (Process == 0)
        {
            return null;
        }

        var deadline = DateTime.UtcNow + limit;
        while (Native.WaitForSingleObject(Process, 0) != 0)
        {
            if (DateTime.UtcNow >= deadline)
            {
                return null;
            }

            await Task.Delay(100);
        }

        return ExitCode(Process);
    }

    private static unsafe int ExitCode(nint process)
    {
        uint code;
        Native.GetExitCodeProcess(process, &code);
        return (int)code;
    }

    public void Dispose()
    {
        if (Process != 0)
        {
            Native.CloseHandle(Process);
        }

        if (Job != 0)
        {
            Native.CloseHandle(Job);
        }
    }
}

internal static unsafe class Launcher
{
    public static Launch Start(LaunchMode mode, string executable, string family, string[] arguments)
    {
        return mode == LaunchMode.Shell ? Shell(family) : Create(mode, executable, arguments);
    }

    public static string InJob(nint process)
    {
        int result;
        return Native.IsProcessInJob(process, 0, &result) != 0 ? (result != 0).ToString() : $"error {Marshal.GetLastPInvokeError()}";
    }

    public static string Family(nint process)
    {
        uint length = 256;
        var buffer = stackalloc char[256];
        var error = Native.GetPackageFamilyName(process, &length, buffer);
        return error == 0 ? new string(buffer) : $"none ({error})";
    }

    private static Launch Shell(string family)
    {
        var launch = new Launch(LaunchMode.Shell);
        var before = System.Diagnostics.Process.GetProcessesByName("Notebook").Select(process => process.Id).ToHashSet();
        System.Diagnostics.Process.Start(new ProcessStartInfo("explorer.exe", $@"shell:AppsFolder\{family}!App") { UseShellExecute = false })?.Dispose();

        // The new Notebook process, as the shell started it: its identity and job, read while it runs.
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            var started = System.Diagnostics.Process.GetProcessesByName("Notebook").FirstOrDefault(process => !before.Contains(process.Id));
            if (started is not null)
            {
                launch.Started = true;
                launch.ProcessId = (uint)started.Id;
                launch.Process = Native.OpenProcess(Native.ProcessQueryLimitedInformation | 0x00100000, 0, launch.ProcessId);
                launch.Package = Family(launch.Process);
                launch.InJob = InJob(launch.Process);
                return launch;
            }

            Thread.Sleep(50);
        }

        launch.Started = true;
        launch.Extra = " (no new Notebook process seen in 10 s)";
        return launch;
    }

    private static Launch Create(LaunchMode mode, string executable, string[] arguments)
    {
        var launch = new Launch(mode);
        var useJob = mode is LaunchMode.Job or LaunchMode.JobWithoutLimits or LaunchMode.JobBreakawayOk or LaunchMode.Fixture;
        var useHandles = mode is LaunchMode.Handles or LaunchMode.HandlesAndEnvironment or LaunchMode.Fixture;
        var useEnvironment = mode is LaunchMode.Environment or LaunchMode.HandlesAndEnvironment or LaunchMode.Fixture;
        var assignAfter = mode == LaunchMode.AssignAfter;

        if (useJob || assignAfter)
        {
            var limits = mode switch
            {
                LaunchMode.JobWithoutLimits => 0u,
                LaunchMode.JobBreakawayOk => Native.LimitKillOnJobClose | Native.LimitBreakawayOk,
                _ => Native.LimitKillOnJobClose,
            };
            launch.Job = CreateJob(limits);
        }

        nint outputRead = 0, outputWrite = 0, errorRead = 0, errorWrite = 0;
        if (useHandles)
        {
            Pipe(out outputRead, out outputWrite);
            Pipe(out errorRead, out errorWrite);
        }

        var attributeCount = (useJob ? 1 : 0) + (useHandles ? 1 : 0);
        nint list = 0;
        nuint size = 0;
        if (attributeCount > 0)
        {
            Native.InitializeProcThreadAttributeList(0, attributeCount, 0, &size);
            list = (nint)NativeMemory.Alloc(size);
            Check(Native.InitializeProcThreadAttributeList(list, attributeCount, 0, &size), "InitializeProcThreadAttributeList");
        }

        var job = launch.Job;
        var inherited = stackalloc nint[2] { outputWrite, errorWrite };
        try
        {
            if (useJob)
            {
                Check(Native.UpdateProcThreadAttribute(list, 0, Native.AttributeJobList, &job, (nuint)sizeof(nint), 0, 0), "job list");
            }

            if (useHandles)
            {
                Check(Native.UpdateProcThreadAttribute(list, 0, Native.AttributeHandleList, inherited, (nuint)(2 * sizeof(nint)), 0, 0), "handle list");
            }

            var startup = new StartupInfoEx();
            startup.StartupInfo.Cb = (uint)(list != 0 ? sizeof(StartupInfoEx) : sizeof(StartupInfo));
            startup.AttributeList = list;
            if (useHandles)
            {
                startup.StartupInfo.Flags = Native.StartfUseStdHandles;
                startup.StartupInfo.StdOutput = outputWrite;
                startup.StartupInfo.StdError = errorWrite;
            }

            var flags = list != 0 ? Native.ExtendedStartupInfoPresent : 0;
            flags |= assignAfter ? Native.CreateSuspended : 0;
            flags |= useEnvironment ? Native.CreateUnicodeEnvironment : 0;
            var commandLine = $"\"{executable}\"" + string.Concat(arguments.Select(argument => " " + argument)) + "\0";
            var block = useEnvironment ? EnvironmentBlock() : null;
            var directory = Path.GetTempPath() + "\0";

            ProcessInformation information;
            fixed (char* application = executable + "\0")
            fixed (char* command = commandLine)
            fixed (char* variables = block)
            fixed (char* folder = directory)
            {
                var ok = Native.CreateProcessW(
                    application, command, 0, 0, useHandles ? 1 : 0, flags, useEnvironment ? variables : null, folder, &startup, &information);
                if (ok == 0)
                {
                    launch.Error = Marshal.GetLastPInvokeError();
                    return launch;
                }
            }

            launch.Started = true;
            launch.Process = information.Process;
            launch.ProcessId = information.ProcessId;
            if (assignAfter)
            {
                var assigned = Native.AssignProcessToJobObject(launch.Job, information.Process);
                launch.Extra = assigned != 0 ? " assigned" : $" assign failed {Marshal.GetLastPInvokeError()}";
                Native.ResumeThread(information.Thread);
            }

            Native.CloseHandle(information.Thread);
            launch.Package = Family(information.Process);
            launch.InJob = InJob(information.Process);
            return launch;
        }
        finally
        {
            if (list != 0)
            {
                Native.DeleteProcThreadAttributeList(list);
                NativeMemory.Free((void*)list);
            }

            foreach (var handle in new[] { outputWrite, errorWrite })
            {
                if (handle != 0)
                {
                    Native.CloseHandle(handle);
                }
            }

            // The read ends are drained, as the fixture's readers do, so the app never blocks on a full pipe.
            foreach (var handle in new[] { outputRead, errorRead })
            {
                if (handle != 0)
                {
                    var stream = new FileStream(new Microsoft.Win32.SafeHandles.SafeFileHandle(handle, ownsHandle: true), FileAccess.Read, 1, isAsync: false);
                    new Thread(() =>
                    {
                        try
                        {
                            stream.CopyTo(Stream.Null);
                        }
                        catch (IOException)
                        {
                        }
                    }) { IsBackground = true }.Start();
                }
            }
        }
    }

    private static nint CreateJob(uint flags)
    {
        var job = Native.CreateJobObjectW(0, 0);
        var limits = new ExtendedLimits();
        limits.Basic.LimitFlags = flags;
        Check(Native.SetInformationJobObject(job, Native.ExtendedLimitInformation, &limits, (uint)sizeof(ExtendedLimits)), "SetInformationJobObject");
        return job;
    }

    private static void Pipe(out nint read, out nint write)
    {
        var attributes = new SecurityAttributes { Length = (uint)sizeof(SecurityAttributes), InheritHandle = 1 };
        nint r, w;
        Check(Native.CreatePipe(&r, &w, &attributes, 0), "CreatePipe");
        Native.SetHandleInformation(r, 1, 0);
        read = r;
        write = w;
    }

    private static string EnvironmentBlock()
    {
        var text = new StringBuilder();
        foreach (var entry in System.Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>()
            .OrderBy(entry => (string)entry.Key, StringComparer.OrdinalIgnoreCase))
        {
            text.Append((string)entry.Key).Append('=').Append((string?)entry.Value).Append('\0');
        }

        return text.Append('\0').ToString();
    }

    private static void Check(int result, string what)
    {
        if (result == 0)
        {
            throw new InvalidOperationException($"{what} failed ({Marshal.GetLastPInvokeError()}).");
        }
    }
}
