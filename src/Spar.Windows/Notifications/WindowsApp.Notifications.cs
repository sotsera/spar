using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Win32;
using Spar.Hosting;
using Spar.Notifications;
using Spar.Registration;
using Spar.Windows.Notifications;
using Spar.Windows.Registration;

namespace Spar.Windows;

/// <summary>
/// The app's notifications on Windows (<c>docs/app-model.md</c> 3.26): toasts under the process's AppUserModelID, and,
/// when <c>Program.cs</c> declares <c>spar.Notifications()</c>, the activator a click reaches, registered once the
/// services exist. A bare executable writes its toast keys for the current user at that point; a Development build
/// writes its own, under its own id, and removes them when it exits. A run whose <c>LOCALAPPDATA</c> was moved (a
/// black-box test's) shows no toast and writes nothing: a toast would leave its sender in Windows' settings.
/// </summary>
internal sealed partial class WindowsApp
{
    private WindowsToasts? _toasts;
    private ToastActivator? _activator;
    private ToastRegistration? _toastKeys;

    /// <summary>Why this run shows no toasts, or null.</summary>
    private static string? ToastsUnavailable() => RegistryRegistrationStore.MovedLocalAppData()
        ? "LOCALAPPDATA is not the user's own folder (a black-box test's data root): a toast would register its sender with Windows for good"
        : null;

    /// <summary>The toasts, for the services: before Spar's fallbacks, so a test's or the app's own replacement wins.</summary>
    private void AddNotifications(IServiceCollection services)
    {
        // A packaged app (the MSIX) shows toasts only under the AUMID Windows gave its process, PackageFamilyName!App.
        _toasts = new WindowsToasts(RegistryRegistrationStore.PackagedAppUserModelId() ?? _identity, ToastsUnavailable());
        services.TryAddSingleton<INativeNotifications>(_toasts);
    }

    /// <summary>
    /// Once the services exist, on the thread pool: the toast keys where no installer wrote them, then the activator.
    /// Nothing when the app declares no notifications, this run shows none, or a test replaced the toasts.
    /// </summary>
    private void StartNotifications(SparRunningApp running)
    {
        if (!_app.Builder.NotificationsDeclared || _toasts is not { Unavailable: null } toasts
            || !ReferenceEquals(running.Services.GetService<INativeNotifications>(), toasts))
        {
            return;
        }

        var name = running.Services.GetRequiredService<RegistrationSetup>().Name;
        var startedByClick = _app.Builder.Args is [OpenArguments.ToastActivated, ..];
        _ = Task.Run(() =>
        {
            try
            {
                WriteToastKeys(name);
                var activator = new ToastActivator(toasts.AppUserModelId, startedByClick, OnNotificationClicked, why => _log.Warn("A toast's click was dropped: " + why + "."));
                activator.Register(ToastActivatorId.For(_identity));
                _activator = activator;
                _log.Info("Toast activator registered.");
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException or System.Runtime.InteropServices.COMException)
            {
                _log.Warn($"Notifications' clicks will not reach the app: {exception.GetType().Name}: {exception.Message}");
            }
        });
    }

    /// <summary>The bare executable's toast keys, unless an MSIX or an MSI registered them.</summary>
    private void WriteToastKeys(string name)
    {
        if (RegistrationStore is RegistryRegistrationStore { Installer: { } installer })
        {
            _log.Info($"Toast keys left to the installer ({installer}).");
            return;
        }

        if (RegistryRegistrationStore.HasPackageIdentity())
        {
            return;
        }

        var keys = new ToastRegistration(_identity, ToastActivatorId.For(_identity), Registry.CurrentUser);
        var icon = ToastRegistration.WriteIcon(Path.Combine(_folders.DataRoot, ToastRegistration.IconFile));
        var display = SparDevelopment.IsSupported ? name + " (Development)" : name;
        if (keys.Write(Environment.ProcessPath ?? "", display, icon))
        {
            _log.Info("Toast keys written for the current user.");
        }

        // A Development build cleans its own keys at exit, as its tray icon's entry; an installed copy keeps its own.
        _toastKeys = SparDevelopment.IsSupported ? keys : null;
    }

    /// <summary>A click from the activator, on a COM thread: the main window comes forward, then the click joins the queue.</summary>
    private void OnNotificationClicked(NotificationActivation activation)
    {
        var ui = _ui;
        var window = _window;
        if (ui is not null && window is not null && !window.IsClosing)
        {
            ui.Post(() =>
            {
                if (!window.IsClosing)
                {
                    window.BringForward(0);
                }
            });
        }

        if (!_relaunches.AddNotification(activation))
        {
            _log.Warn("A toast's click arrived while the app was stopping and was dropped.");
        }
    }

    /// <summary>At exit: the activator first, so a later click starts a new process; then a Development build's keys.</summary>
    private void StopNotifications()
    {
        _activator?.Revoke();
        try
        {
            _toastKeys?.Remove();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            _log.Warn($"The Development build's toast keys were not removed: {exception.Message}");
        }
    }

    /// <summary><c>--spar-unregister</c>'s part for toasts: the keys and the icon file a bare executable wrote.</summary>
    private void UnregisterToasts()
    {
        if (ToastsUnavailable() is not null || RegistryRegistrationStore.HasPackageIdentity()
            || RegistrationStore is RegistryRegistrationStore { Installer: not null })
        {
            return;
        }

        try
        {
            if (new ToastRegistration(_identity, ToastActivatorId.For(_identity), Registry.CurrentUser).Remove())
            {
                _log.Info("Toast keys removed.");
            }

            File.Delete(Path.Combine(_folders.DataRoot, ToastRegistration.IconFile));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            _log.Warn($"The toast keys were not removed: {exception.Message}");
        }
    }
}
