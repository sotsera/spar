using Microsoft.Extensions.DependencyInjection;
using Spar.Runtime;

namespace Spar;

/// <summary>The app's notification-area icon (<c>docs/app-model.md</c> 3.5; decision "M3e's decide-first questions", item 8).</summary>
public sealed partial class SparBuilder
{
    /// <summary>The name under which the build embeds the tray's icon in the app's assembly.</summary>
    internal const string TrayIconResource = "Spar.TrayIcon";

    /// <summary>The tray as <c>Program.cs</c> declared it, or null without <see cref="Tray"/>.</summary>
    internal TrayOptions? TrayOptions { get; private set; }

    /// <summary>
    /// A notification-area icon: its icon (a PNG of the app's, embedded by the build, so give its path as a constant),
    /// its tooltip, what a click does and its menu, whose items run built-in actions, C# actions by id, or handlers with a
    /// service from the app's container. App services change it through <see cref="ITray"/>. Declared once.
    /// </summary>
    public SparBuilder Tray(Action<TrayOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        if (TrayOptions is not null)
        {
            throw new InvalidOperationException("The tray is declared twice; an app has one tray, declared in one spar.Tray(…) call.");
        }

        var options = new TrayOptions(Actions);
        configure(options);
        TrayOptions = options;
        Services.AddSingleton(options);
        return this;
    }

    /// <summary>
    /// Checks the tray once <c>Program.cs</c> configured the app: it has an icon, which the build embedded; its menu
    /// names declared actions; and only the main window, with a tray, closes to it.
    /// </summary>
    internal void ResolveTray(SparCatalog catalog)
    {
        foreach (var (kind, options) in WindowKinds)
        {
            if (options.HidesToTray)
            {
                throw new InvalidOperationException($"Window kind '{kind}' closes to the tray; only the main window does: spar.Window(w => w.CloseToTray()).");
            }
        }

        if (TrayOptions is not { } tray)
        {
            if (MainWindow.HidesToTray)
            {
                throw new InvalidOperationException("The main window closes to the tray, and the app declares none: add spar.Tray(t => t.Icon(\"assets/tray.png\")…).");
            }

            return;
        }

        if (tray.IconPath is null)
        {
            throw new InvalidOperationException("The tray has no icon: give it a PNG of the app's, as in spar.Tray(t => t.Icon(\"assets/tray.png\")).");
        }

        TrayIcons.SparTray.Resolve(tray, Actions);
        tray.IconPng = ReadIcon(catalog) ?? tray.IconPng;
        if (tray.IconPng.IsEmpty)
        {
            throw new InvalidOperationException($"The tray's icon '{tray.IconPath}' is not in the app: Spar.Sdk embeds it when the app builds, so build the app with Spar.Sdk and keep the file in the project.");
        }
    }

    private static byte[]? ReadIcon(SparCatalog catalog)
    {
        using var stream = catalog.AppAssembly?.GetManifestResourceStream(TrayIconResource);
        if (stream is null)
        {
            return null;
        }

        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }
}
