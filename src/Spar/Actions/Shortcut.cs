namespace Spar;

/// <summary>
/// A C# action's shortcut (<c>docs/app-model.md</c> 6.4): the same on every OS, as a string such as
/// <c>"Ctrl+Shift+P"</c>, or one per OS, such as <c>new Shortcut(Windows: "Ctrl+Y", Linux: "Ctrl+Shift+Z")</c>, with
/// <see cref="Default"/> for an OS that has none of its own. The page runs it, as it runs a page action's: the build
/// reads it, so give it as a constant. Modifiers are Ctrl, Shift and Alt.
/// </summary>
public sealed record Shortcut(string? Windows = null, string? Linux = null, string? Default = null)
{
    /// <summary>The same shortcut on every OS.</summary>
    public static implicit operator Shortcut(string text) => new(Default: text);

    /// <summary>The shortcut on the OS the app runs on, or null when it has none there.</summary>
    internal string? ForThisOs => (OperatingSystem.IsWindows() ? Windows : OperatingSystem.IsLinux() ? Linux : null) ?? Default;
}
