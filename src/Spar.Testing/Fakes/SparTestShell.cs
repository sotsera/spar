using System.Collections.Concurrent;
using Spar.External;

namespace Spar.Testing;

/// <summary>What the app would have opened outside itself under the test host (<see cref="SparTestShell.Opened"/>).</summary>
/// <param name="Kind"><c>link</c>, <c>file</c> (with its default program) or <c>reveal</c> (a file or a folder shown in Explorer or the file manager).</param>
/// <param name="Target">The address, or the full path.</param>
public sealed record SparTestOpening(string Kind, string Target);

/// <summary>
/// Opening things outside the app under the test host (<c>app.Shell</c>): nothing opens, so a test never starts a
/// browser or a program on the machine. What passed the app's rules (the links' rules, the declared file types, the OS's
/// own judgement of files that can run code, which stays real) is recorded in order, and succeeds unless the test queued
/// another answer for it.
/// </summary>
public sealed class SparTestShell : INativeShell
{
    private readonly ConcurrentQueue<ShellError> _answers = new();
    private readonly ConcurrentQueue<SparTestOpening> _opened = new();

    internal SparTestShell()
    {
    }

    /// <summary>Everything the app would have opened, in order.</summary>
    public IReadOnlyList<SparTestOpening> Opened => [.. _opened];

    string INativeShell.Origin => OperatingSystem.IsWindows() ? "https://app.localhost" : "spar://app";

    /// <summary>The next opening finds no program for its type (<see cref="ShellError.NoHandler"/>).</summary>
    public SparTestShell NoHandler()
    {
        _answers.Enqueue(new ShellError.NoHandler());
        return this;
    }

    /// <summary>The next opening fails, as when the OS cannot open it (<see cref="ShellError.Failed"/>).</summary>
    public SparTestShell Fail(string reason)
    {
        ArgumentException.ThrowIfNullOrEmpty(reason);
        _answers.Enqueue(new ShellError.Failed(reason));
        return this;
    }

    Task<Result<ShellError>> INativeShell.OpenUriAsync(string uri, CancellationToken cancellationToken) => Record("link", uri);

    Task<Result<ShellError>> INativeShell.OpenFileAsync(string path, CancellationToken cancellationToken) => Record("file", path);

    Task<Result<ShellError>> INativeShell.RevealAsync(string path, bool isFolder, CancellationToken cancellationToken) => Record("reveal", path);

    private Task<Result<ShellError>> Record(string kind, string target)
    {
        _opened.Enqueue(new SparTestOpening(kind, target));
        Result<ShellError> outcome = _answers.TryDequeue(out var answer) ? answer : Result.Success;
        return Task.FromResult(outcome);
    }
}
