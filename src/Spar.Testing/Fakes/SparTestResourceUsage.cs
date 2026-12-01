using Spar.Machine;

namespace Spar.Testing;

/// <summary>
/// The app's memory under the test host (<c>app.ResourceUsage</c>): the machine's processes are never read, so a test
/// sees the memory it sets, 0 with no engine process until then. <see cref="IResourceUsage.WatchMemory"/> reads it on
/// each tick, so a set value reaches a watch at its next tick; with a fake <see cref="TimeProvider"/>
/// (<c>o.Time(…)</c>), when the test advances it. Disk usage is the real size of the test's own folders.
/// </summary>
public sealed class SparTestResourceUsage : IMemorySource
{
    private Reading _reading = new(0, []);

    internal SparTestResourceUsage()
    {
    }

    /// <summary>Sets the app process's and the engine's private memory, in bytes, as the next sample reads them.</summary>
    public void Set(long appBytes, params IReadOnlyList<ProcessMemory> engine)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(appBytes);
        ArgumentNullException.ThrowIfNull(engine);
        Volatile.Write(ref _reading, new Reading(appBytes, [.. engine]));
    }

    void IMemorySource.Read(MemorySample sample)
    {
        var reading = Volatile.Read(ref _reading);
        sample.AppBytes = reading.AppBytes;
        sample.Engine.Clear();
        foreach (var process in reading.Engine)
        {
            sample.Engine.Add(new EngineProcess(process.Kind, process.Bytes));
        }
    }

    private sealed record Reading(long AppBytes, ProcessMemory[] Engine);
}
