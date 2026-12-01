using Spar.Machine;

namespace Spar.Loopback;

/// <summary>The machine's power and session events: every open document hears them, as a window's page does.</summary>
internal sealed partial class LoopbackHost
{
    private PageSystemEvents? _systemEvents;

    /// <summary>Listens on the app's hub from the host's start; the dispose stops it.</summary>
    private void ListenForSystemEvents(IServiceProvider services) =>
        _systemEvents = PageSystemEvents.Listen(
            services, systemEvent => SendEvent(SystemEventHub.PageEventName, SystemEventHub.PagePayload(systemEvent)));
}
