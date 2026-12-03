using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Spar.Machine;

/// <summary>One engine process's kind (a <see cref="ProcessMemory"/> constant) and private memory, in bytes.</summary>
internal readonly record struct EngineProcess(string Kind, long Bytes);

/// <summary>A reading, filled again on every sample so a watch allocates nothing until it yields.</summary>
internal sealed class MemorySample
{
    public long AppBytes { get; set; }

    public List<EngineProcess> Engine { get; } = [];

    public long EngineBytes()
    {
        long total = 0;
        foreach (var process in Engine)
        {
            total += process.Bytes;
        }

        return total;
    }
}

/// <summary>Where the app's memory comes from: the processes themselves, or a test's fake. Any thread but a window's.</summary>
internal interface IMemorySource
{
    /// <summary>Fills <paramref name="sample"/> again, its engine list cleared first.</summary>
    void Read(MemorySample sample);
}

/// <summary>
/// A host's web-engine processes: WebView2's list on Windows, the app's WebKit children on Linux. The loopback host,
/// whose engine is a browser of its own, has none.
/// </summary>
internal interface IEngineProcesses
{
    /// <summary>Adds each engine process to <paramref name="into"/> (any thread but a window's; allocates nothing once warm).</summary>
    void Read(List<EngineProcess> into);
}

/// <summary>The real processes: the app's own from <see cref="AppProcessMemory"/>, then the host's engine.</summary>
internal sealed class HostMemory(IEngineProcesses? engine) : IMemorySource
{
    private readonly AppProcessMemory _app = new();

    public void Read(MemorySample sample)
    {
        sample.AppBytes = _app.Read();
        sample.Engine.Clear();
        engine?.Read(sample.Engine);
    }
}

/// <summary>
/// The private memory of a process (<c>docs/evidence/resource-usage</c>): on Windows the private working set of
/// <c>PROCESS_MEMORY_COUNTERS_EX2</c>, Task Manager's "Memory"; on Linux <c>statm</c>'s resident minus shared pages,
/// within 0.4 MB of <c>Private_Dirty</c>. Never <c>Process.PrivateMemorySize64</c>, which costs 3.2 ms on Windows and is
/// a virtual size of about 70 GB on Linux.
/// </summary>
internal static partial class PrivateMemory
{
    /// <summary><c>PROCESS_QUERY_LIMITED_INFORMATION</c>: enough for every WebView2 process, the sandboxed renderer included.</summary>
    private const uint QueryLimitedInformation = 0x1000;

    /// <summary>A process's handle for <see cref="OfWindowsProcess"/>, or null when it is gone or refused (Windows).</summary>
    public static SafeProcessHandle? OpenWindowsProcess(int processId)
    {
        var handle = OpenProcess(QueryLimitedInformation, 0, (uint)processId);
        if (!handle.IsInvalid)
        {
            return handle;
        }

        handle.Dispose();
        return null;
    }

    /// <summary>The private working set of a process (Windows); 0 when the process cannot be read, such as one that ended.</summary>
    public static long OfWindowsProcess(SafeHandle process)
    {
        var counters = new ProcessMemoryCountersEx2 { Size = (uint)Marshal.SizeOf<ProcessMemoryCountersEx2>() };
        return GetProcessMemoryInfo(process, ref counters, counters.Size) != 0 ? (long)counters.PrivateWorkingSetSize : 0;
    }

    /// <summary>The current process's private working set (Windows), through its pseudo-handle, which needs no closing.</summary>
    public static long OfCurrentWindowsProcess()
    {
        var counters = new ProcessMemoryCountersEx2 { Size = (uint)Marshal.SizeOf<ProcessMemoryCountersEx2>() };
        return GetCurrentProcessMemoryInfo(-1, ref counters, counters.Size) != 0 ? (long)counters.PrivateWorkingSetSize : 0;
    }

    /// <summary>A process's <c>statm</c>, kept open: each read from offset 0 is the kernel's newest (Linux). Null when it is gone.</summary>
    public static SafeFileHandle? OpenStatm(string processFolder)
    {
        try
        {
            return File.OpenHandle(Path.Combine(processFolder, "statm"));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Resident minus shared pages from a kept <c>statm</c> handle, in bytes (Linux); -1 when the process ended, so the
    /// caller finds its processes again.
    /// </summary>
    public static long OfStatm(SafeFileHandle statm)
    {
        Span<byte> text = stackalloc byte[128];
        int read;
        try
        {
            read = RandomAccess.Read(statm, text, 0);
        }
        catch (IOException)
        {
            return -1;
        }

        // "size resident shared text lib data dt", in pages.
        var fields = text[..read];
        if (!SkipField(ref fields) || !ReadField(ref fields, out var resident) || !ReadField(ref fields, out var shared))
        {
            return -1;
        }

        return Math.Max(0, resident - shared) * Environment.SystemPageSize;
    }

    private static bool SkipField(ref Span<byte> fields) => ReadField(ref fields, out _);

    private static bool ReadField(ref Span<byte> fields, out long value)
    {
        value = 0;
        var index = 0;
        while (index < fields.Length && fields[index] == (byte)' ')
        {
            index++;
        }

        var start = index;
        while (index < fields.Length && fields[index] is >= (byte)'0' and <= (byte)'9')
        {
            value = (value * 10) + (fields[index] - '0');
            index++;
        }

        fields = fields[index..];
        return index > start;
    }

    [LibraryImport("kernel32", SetLastError = true)]
    private static partial SafeProcessHandle OpenProcess(uint desiredAccess, int inheritHandle, uint processId);

    [LibraryImport("kernel32", EntryPoint = "K32GetProcessMemoryInfo")]
    private static partial int GetProcessMemoryInfo(SafeHandle process, ref ProcessMemoryCountersEx2 counters, uint size);

    [LibraryImport("kernel32", EntryPoint = "K32GetProcessMemoryInfo")]
    private static partial int GetCurrentProcessMemoryInfo(nint process, ref ProcessMemoryCountersEx2 counters, uint size);

    /// <summary><c>PROCESS_MEMORY_COUNTERS_EX2</c> (psapi.h): 96 bytes on 64-bit Windows.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessMemoryCountersEx2
    {
        public uint Size;
        public uint PageFaultCount;
        public nuint PeakWorkingSetSize;
        public nuint WorkingSetSize;
        public nuint QuotaPeakPagedPoolUsage;
        public nuint QuotaPagedPoolUsage;
        public nuint QuotaPeakNonPagedPoolUsage;
        public nuint QuotaNonPagedPoolUsage;
        public nuint PagefileUsage;
        public nuint PeakPagefileUsage;
        public nuint PrivateUsage;
        public nuint PrivateWorkingSetSize;
        public ulong SharedCommitUsage;
    }
}

/// <summary>The app's own process: on Linux its <c>statm</c> kept open for the app's life, on Windows nothing to keep.</summary>
internal sealed class AppProcessMemory
{
    private readonly SafeFileHandle? _statm = OperatingSystem.IsLinux() ? PrivateMemory.OpenStatm("/proc/self") : null;

    public long Read()
    {
        if (OperatingSystem.IsWindows())
        {
            return PrivateMemory.OfCurrentWindowsProcess();
        }

        return _statm is null ? 0 : Math.Max(0, PrivateMemory.OfStatm(_statm));
    }
}
