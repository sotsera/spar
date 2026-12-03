using Microsoft.Extensions.DependencyInjection;
using Spar.Actions;

namespace Spar;

/// <summary>The app's C# actions (<c>docs/app-model.md</c> 6.4; decision "M3e's decide-first questions", item 4).</summary>
public sealed partial class SparBuilder
{
    /// <summary>The C# actions declared so far, and the tray items' ids, which share their names.</summary>
    internal SparActions Actions { get; } = new();

    /// <summary>
    /// A C# action: an id, a label and what it runs, with a service from the app's container, and an optional shortcut.
    /// The page gets it as <c>backendActions.&lt;id&gt;</c> from <c>@spar/app/actions</c>, to put in its menus, and its
    /// shortcut runs it while a window has the focus; the tray names it with <c>.Item(id)</c>. The build reads the id,
    /// the label and the shortcut, so give them as constants, in a statement of its own directly in
    /// <c>SparApplication.Create</c>. An id declared twice, or a page action's id, fails the start.
    /// </summary>
    public SparBuilder Action<TService>(string id, string label, Action<TService> run, Shortcut? shortcut = null)
        where TService : notnull
    {
        ArgumentNullException.ThrowIfNull(run);
        Actions.Add(new SparAction(id, label, shortcut, (services, _) =>
        {
            run(services.GetRequiredService<TService>());
            return Task.CompletedTask;
        }));
        return this;
    }

    /// <summary>
    /// A C# action that runs asynchronously, with the call's cancellation: a page that goes away cancels the token, which
    /// does not prove the work stopped. Otherwise as <see cref="Action{TService}(string, string, System.Action{TService}, Shortcut?)"/>.
    /// </summary>
    public SparBuilder Action<TService>(string id, string label, Func<TService, CancellationToken, Task> run, Shortcut? shortcut = null)
        where TService : notnull
    {
        ArgumentNullException.ThrowIfNull(run);
        Actions.Add(new SparAction(id, label, shortcut, (services, cancellationToken) => run(services.GetRequiredService<TService>(), cancellationToken)));
        return this;
    }
}
