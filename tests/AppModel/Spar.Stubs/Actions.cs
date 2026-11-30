namespace Spar;

/// <summary>A C# action's shortcut: the same on every OS, or one per OS.</summary>
public sealed record Shortcut(string? Windows = null, string? Linux = null, string? Default = null)
{
    public static implicit operator Shortcut(string text) => new(Default: text);
}

public sealed partial class SparBuilder
{
    private readonly List<string> _actions = [];

    internal IReadOnlyList<string> Actions => _actions;

    /// <summary>A C# action: the tray names it by id, the page gets it from @spar/app/actions, and its shortcut runs it.</summary>
    public SparBuilder Action<TService>(string id, string label, Action<TService> run, Shortcut? shortcut = null)
        where TService : notnull
    {
        ArgumentNullException.ThrowIfNull(run);
        _actions.Add($"{id} \"{label}\" {shortcut?.Default ?? shortcut?.Windows ?? "-"}");
        return this;
    }

    /// <summary>A C# action that runs asynchronously, with the call's cancellation.</summary>
    public SparBuilder Action<TService>(string id, string label, Func<TService, CancellationToken, Task> run, Shortcut? shortcut = null)
        where TService : notnull
    {
        ArgumentNullException.ThrowIfNull(run);
        _actions.Add($"{id} \"{label}\" {shortcut?.Default ?? shortcut?.Windows ?? "-"}");
        return this;
    }
}
