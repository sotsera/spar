using Microsoft.Extensions.Logging;

namespace Spar.Registration;

/// <summary>
/// The bare executable's own registration (<c>docs/app-model.md</c> 3.25; decision "The bare executable registers
/// itself only when the app opts in"). At start, off the UI thread: nothing without <c>spar.Registration(…)</c>, where an
/// installer registered the app, or where this run cannot; a registration that no longer matches the executable's path
/// or the declarations is written again; and with <see cref="RegistrationOptions.OnFirstStart"/> the app registers on
/// the first start that finds no record of an earlier one in its data root, so a removal is never undone silently.
/// One operation at a time; a failure is logged, never thrown at start.
/// </summary>
internal sealed class AppRegistration : IAppRegistration
{
    /// <summary>The record, in the data root, that the app registered once: removal leaves it, so no later start registers again.</summary>
    internal const string FirstStartFile = "registration-first-start";

    private static readonly Action<ILogger, string, Exception?> Written = LoggerMessage.Define<string>(
        LogLevel.Information, new EventId(50, "RegistrationWritten"), "The app registered itself for the current user ({Reason})");

    private static readonly Action<ILogger, string, Exception?> Skipped = LoggerMessage.Define<string>(
        LogLevel.Information, new EventId(51, "RegistrationSkipped"), "The app's own registration is skipped: {Reason}");

    private static readonly Action<ILogger, Exception?> Removed = LoggerMessage.Define(
        LogLevel.Information, new EventId(52, "RegistrationRemoved"), "The app's own registration was removed");

    private static readonly Action<ILogger, Exception?> Failed = LoggerMessage.Define(
        LogLevel.Warning, new EventId(53, "RegistrationFailed"), "The app's own registration could not be written");

    private readonly RegistrationSetup _setup;
    private readonly IRegistrationStore _store;
    private readonly string _dataRoot;
    private readonly string _executable;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public AppRegistration(RegistrationSetup setup, IRegistrationStore store, string dataRoot, string executable, ILogger logger)
    {
        _setup = setup;
        _store = store;
        _dataRoot = dataRoot;
        _executable = executable;
        _logger = logger;
    }

    public AppRegistrationState State => Unavailable() is not null
        ? AppRegistrationState.Unavailable
        : _store.Installer is not null
            ? AppRegistrationState.Installed
            : _store.ReadFingerprint() is not null ? AppRegistrationState.Registered : AppRegistrationState.NotRegistered;

    private string FirstStartPath => Path.Combine(_dataRoot, FirstStartFile);

    /// <summary>What the host runs once the services exist; it completes when the registration is settled.</summary>
    public Task StartAsync() => Task.Run(async () =>
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            Settle();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException or InvalidOperationException)
        {
            Failed(_logger, exception);
        }
        finally
        {
            _gate.Release();
        }
    });

    public async Task RegisterAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            RequireAvailable("registered");
            await Task.Run(() => Write("asked by the app"), CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task RemoveAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            RequireAvailable("removed");
            var removed = await Task.Run(_store.Remove, CancellationToken.None).ConfigureAwait(false);
            if (removed)
            {
                Removed(_logger, null);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private void Settle()
    {
        if (_setup.Options is null)
        {
            return;
        }

        if (Unavailable() is { } unavailable)
        {
            Skipped(_logger, unavailable, null);
            return;
        }

        if (_store.Installer is { } installer)
        {
            Skipped(_logger, $"the {installer} registered the app", null);
            return;
        }

        var plan = _setup.Plan(_executable);
        if (_store.ReadFingerprint() is { } fingerprint)
        {
            if (fingerprint != plan.Fingerprint)
            {
                Write("the executable moved, or what the app declares changed");
            }

            return;
        }

        if (!_setup.Options.RegistersOnFirstStart)
        {
            return;
        }

        if (File.Exists(FirstStartPath))
        {
            Skipped(_logger, "it was removed after an earlier start registered it", null);
            return;
        }

        Write("its first start");
    }

    private void Write(string reason)
    {
        _store.Write(_setup.Plan(_executable));
        Directory.CreateDirectory(_dataRoot);
        File.WriteAllText(FirstStartPath, DateTimeOffset.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture) + "\n");
        Written(_logger, reason, null);
    }

    private void RequireAvailable(string action)
    {
        if (Unavailable() is { } unavailable)
        {
            throw new InvalidOperationException($"The app cannot be {action} here: {unavailable}.");
        }

        if (_store.Installer is { } installer)
        {
            throw new InvalidOperationException($"The app cannot be {action} here: the {installer} registered it, and removing that is the installer's.");
        }
    }

    private string? Unavailable() => _setup.Options is null
        ? "the app does not declare spar.Registration(…)"
        : _store.Unavailable;
}
