using System.Runtime.InteropServices;
using Spar.Hosting;
using Spar.Windows.Interop;

namespace Spar.Windows.SystemServices;

/// <summary>
/// <see cref="IPower.KeepAwake"/> on Windows (decision "M3f's decide-first questions", item 6): a power request per hold,
/// <c>PowerCreateRequest</c> with the reason as its simple string and <c>PowerRequestSystemRequired</c>, which keeps the
/// machine from idle sleep but not from a sleep the user asks for, and lets the display turn off. A request belongs to
/// the process, not to a thread, so a hold survives the <c>await</c>s of the work it covers. Any thread.
/// </summary>
internal sealed class WindowsPower(HostLog log) : Machine.INativePower
{
    private const nint InvalidHandle = -1;

    public unsafe IDisposable Hold(string reason)
    {
        SystemNotifications.ReasonContext context;
        nint request;
        fixed (char* text = reason)
        {
            context = new SystemNotifications.ReasonContext
            {
                Version = SystemNotifications.PowerRequestContextVersion,
                Flags = SystemNotifications.PowerRequestContextSimpleString,
                SimpleReasonString = text,
            };
            request = SystemNotifications.PowerCreateRequest(&context);
        }

        if (request == InvalidHandle)
        {
            log.Warn($"Keep awake: the power request could not be made (error {Marshal.GetLastPInvokeError()}); the machine may sleep.");
            return new Request(log, InvalidHandle, reason);
        }

        if (!SystemNotifications.PowerSetRequest(request, SystemNotifications.PowerRequestSystemRequired))
        {
            log.Warn($"Keep awake: the power request was refused (error {Marshal.GetLastPInvokeError()}); the machine may sleep.");
            _ = SystemNotifications.CloseHandle(request);
            return new Request(log, InvalidHandle, reason);
        }

        log.Info($"Keep awake: on ({reason}).");
        return new Request(log, request, reason);
    }

    /// <summary>One hold's request, cleared and closed by the first dispose.</summary>
    private sealed class Request(HostLog log, nint handle, string reason) : IDisposable
    {
        private nint _handle = handle;

        public void Dispose()
        {
            var handle = Interlocked.Exchange(ref _handle, InvalidHandle);
            if (handle == InvalidHandle)
            {
                return;
            }

            _ = SystemNotifications.PowerClearRequest(handle, SystemNotifications.PowerRequestSystemRequired);
            _ = SystemNotifications.CloseHandle(handle);
            log.Info($"Keep awake: off ({reason}).");
        }
    }
}
