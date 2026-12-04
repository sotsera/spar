using System.Runtime.InteropServices;

namespace Probe;

[StructLayout(LayoutKind.Sequential)]
internal struct StartupInfo
{
    public uint Cb;
    public nint Reserved;
    public nint Desktop;
    public nint Title;
    public uint X, Y, XSize, YSize, XCountChars, YCountChars, FillAttribute, Flags;
    public ushort ShowWindow, Reserved2Count;
    public nint Reserved2;
    public nint StdInput, StdOutput, StdError;
}

[StructLayout(LayoutKind.Sequential)]
internal struct StartupInfoEx
{
    public StartupInfo StartupInfo;
    public nint AttributeList;
}

[StructLayout(LayoutKind.Sequential)]
internal struct ProcessInformation
{
    public nint Process, Thread;
    public uint ProcessId, ThreadId;
}

[StructLayout(LayoutKind.Sequential)]
internal struct BasicLimits
{
    public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
    public uint LimitFlags;
    public nuint MinimumWorkingSetSize, MaximumWorkingSetSize;
    public uint ActiveProcessLimit;
    public nuint Affinity;
    public uint PriorityClass, SchedulingClass;
}

[StructLayout(LayoutKind.Sequential)]
internal struct ExtendedLimits
{
    public BasicLimits Basic;
    public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount, ReadTransferCount, WriteTransferCount, OtherTransferCount;
    public nuint ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
}

[StructLayout(LayoutKind.Sequential)]
internal struct SecurityAttributes
{
    public uint Length;
    public nint Descriptor;
    public int InheritHandle;
}

internal static unsafe partial class Native
{
    public const uint CreateSuspended = 0x4;
    public const uint CreateUnicodeEnvironment = 0x400;
    public const uint ExtendedStartupInfoPresent = 0x80000;
    public const uint CreateBreakawayFromJob = 0x01000000;
    public const uint StartfUseStdHandles = 0x100;
    public const nuint AttributeHandleList = 0x20002;
    public const nuint AttributeJobList = 0x2000D;
    public const uint LimitBreakawayOk = 0x800;
    public const uint LimitKillOnJobClose = 0x2000;
    public const int ExtendedLimitInformation = 9;
    public const uint ProcessQueryLimitedInformation = 0x1000;

    [LibraryImport("kernel32.dll", SetLastError = true)]
    public static partial int CreateProcessW(
        char* application, char* commandLine, nint processAttributes, nint threadAttributes, int inheritHandles,
        uint flags, void* environment, char* directory, StartupInfoEx* startup, ProcessInformation* information);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    public static partial int InitializeProcThreadAttributeList(nint list, int count, int flags, nuint* size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    public static partial int UpdateProcThreadAttribute(nint list, uint flags, nuint attribute, void* value, nuint size, nint previous, nint returnSize);

    [LibraryImport("kernel32.dll")]
    public static partial void DeleteProcThreadAttributeList(nint list);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    public static partial nint CreateJobObjectW(nint attributes, nint name);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    public static partial int SetInformationJobObject(nint job, int infoClass, void* info, uint length);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    public static partial int AssignProcessToJobObject(nint job, nint process);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    public static partial int IsProcessInJob(nint process, nint job, int* result);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    public static partial uint ResumeThread(nint thread);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    public static partial int CloseHandle(nint handle);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    public static partial int CreatePipe(nint* read, nint* write, SecurityAttributes* attributes, uint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    public static partial int SetHandleInformation(nint handle, uint mask, uint flags);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    public static partial int GetExitCodeProcess(nint process, uint* code);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    public static partial uint WaitForSingleObject(nint handle, uint milliseconds);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    public static partial nint OpenProcess(uint access, int inherit, uint processId);

    [LibraryImport("kernel32.dll")]
    public static partial int GetPackageFamilyName(nint process, uint* length, char* name);

    [LibraryImport("kernel32.dll")]
    public static partial nint GetCurrentProcess();
}
