namespace Spar.Registration;

/// <summary>
/// <c>--spar-unregister</c> (<c>docs/app-model.md</c> 3.25): the command line that removes the bare executable's own
/// registration, for Windows' installed apps entry, scripts and IT. The host runs it before anything else and exits
/// without a window, whether or not the app declares <c>spar.Registration(…)</c>; the executable and the app's data stay.
/// </summary>
internal static class Unregistration
{
    public const string Argument = "--spar-unregister";

    /// <summary>The exit code when the registration could not be removed.</summary>
    public const int FailedExitCode = 1;

    /// <summary>Whether the launch asks for removal: the argument alone.</summary>
    public static bool IsRequested(IReadOnlyList<string> arguments) => arguments is [Argument];

    /// <summary>Removes Spar's own registration; 0 when it was removed or there was none.</summary>
    public static int Run(IRegistrationStore store, Action<string> info, Action<string> warn)
    {
        if (store.Unavailable is { } unavailable)
        {
            warn($"{Argument}: nothing removed, this run cannot reach the app's registration: {unavailable}.");
            return FailedExitCode;
        }

        if (store.Installer is { } installer)
        {
            info($"{Argument}: nothing removed, the {installer} registered the app; its own removal applies.");
            return 0;
        }

        try
        {
            info(store.Remove() ? $"{Argument}: the app's registration was removed." : $"{Argument}: the app was not registered.");
            return 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            warn($"{Argument}: the registration could not be removed: {exception.Message}");
            return FailedExitCode;
        }
    }
}
