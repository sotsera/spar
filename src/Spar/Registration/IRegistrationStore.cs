namespace Spar.Registration;

/// <summary>
/// Where the bare executable's registration is written: the current user's registry on Windows, the user's data
/// folder on Linux, memory in the test host and in unit tests (decision "M4b's decide-first questions", item 8). The
/// methods are synchronous and quick; <see cref="AppRegistration"/> calls them off the UI thread, one at a time.
/// </summary>
internal interface IRegistrationStore
{
    /// <summary>Why this run cannot register at all, or null when it can.</summary>
    string? Unavailable { get; }

    /// <summary>The installer that registered the app (<c>MSIX</c>, <c>MSI</c>, <c>Flatpak</c>, a system package), or null.</summary>
    string? Installer { get; }

    /// <summary>The fingerprint of Spar's own registration, or null when the app has none.</summary>
    string? ReadFingerprint();

    /// <summary>Writes the registration, replacing an earlier one entirely.</summary>
    void Write(RegistrationPlan plan);

    /// <summary>Removes Spar's own registration; false when there was none.</summary>
    bool Remove();
}

/// <summary>A store that cannot register, with the reason the log and <see cref="IAppRegistration.State"/> give.</summary>
internal sealed class UnavailableRegistrationStore(string reason) : IRegistrationStore
{
    public string? Unavailable => reason;

    public string? Installer => null;

    public string? ReadFingerprint() => null;

    public void Write(RegistrationPlan plan) => throw new InvalidOperationException(reason);

    public bool Remove() => false;
}

/// <summary>
/// The test host's store, and unit tests': it keeps the plan written last in memory, so a test sees what the app
/// would register, and nothing reaches the machine.
/// </summary>
internal sealed class MemoryRegistrationStore : IRegistrationStore
{
    private readonly Lock _gate = new();
    private RegistrationPlan? _written;

    public string? Unavailable { get; init; }

    public string? Installer { get; init; }

    /// <summary>The registration written last, or null.</summary>
    public RegistrationPlan? Written
    {
        get
        {
            lock (_gate)
            {
                return _written;
            }
        }
    }

    /// <summary>How many times it was written.</summary>
    public int Writes { get; private set; }

    public string? ReadFingerprint() => Written?.Fingerprint;

    public void Write(RegistrationPlan plan)
    {
        lock (_gate)
        {
            _written = plan;
            Writes++;
        }
    }

    public bool Remove()
    {
        lock (_gate)
        {
            var had = _written is not null;
            _written = null;
            return had;
        }
    }
}
