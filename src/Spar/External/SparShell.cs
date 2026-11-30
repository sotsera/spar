using Spar.Hosting;

namespace Spar.External;

/// <summary>
/// The OS's own judgement of whether a file can run code when opened (decision "M3e's decide-first questions", item
/// 7): <c>AssocIsDangerous</c> on Windows; on Linux a file with an execute bit, a <c>.desktop</c> file, or an
/// executable's content type. The desktop hosts give theirs; the test host keeps the real one, so tests check the OS's
/// judgement while nothing opens.
/// </summary>
internal interface IFileDanger
{
    bool IsDangerous(string path);
}

/// <summary>
/// The host's opening of things outside the app (<c>ShellExecuteEx</c> and the shell's folder view on Windows; GIO's
/// default handler and the file manager's D-Bus interface on Linux), off any window's UI thread. The test host replaces
/// it with <c>app.Shell</c>, which opens nothing.
/// </summary>
internal interface INativeShell
{
    /// <summary>The app's own origin, whose pages never open outside the app.</summary>
    string Origin { get; }

    Task<Result<ShellError>> OpenUriAsync(string uri, CancellationToken cancellationToken);

    /// <summary>Opens the file with its default program; <see cref="ShellError.NoHandler"/> when none is registered.</summary>
    Task<Result<ShellError>> OpenFileAsync(string path, CancellationToken cancellationToken);

    /// <summary>Shows a file selected in its folder, or opens a folder.</summary>
    Task<Result<ShellError>> RevealAsync(string path, bool isFolder, CancellationToken cancellationToken);
}

/// <summary>A desktop host's shell and danger judge, which the test host takes the judge from.</summary>
internal interface IShellHost
{
    IFileDanger FileDanger { get; }

    INativeShell NativeShell { get; }
}

/// <summary>
/// Spar's <see cref="IShell"/>: the app's rules (<see cref="ShellOptions"/>, the link rules of the navigation lock),
/// then the host's shell. A host without one (a page in a browser during development) answers
/// <see cref="ShellError.Failed"/>.
/// </summary>
internal sealed class SparShell(ShellOptions options, INativeShell? native = null, IFileDanger? danger = null) : IShell
{
    private const string NoShell = "This host opens nothing outside the app (a page in a browser during development).";

    public async Task<Result<ShellError>> OpenExternalAsync(Uri uri, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (native is null)
        {
            return new ShellError.Failed(NoShell);
        }

        var address = uri.OriginalString;
        if (NavigationRules.ExternalRefusal(address, native.Origin) is { } refusal)
        {
            return new ShellError.NotAllowed(refusal);
        }

        return await native.OpenUriAsync(address, cancellationToken);
    }

    public async Task<Result<ShellError>> OpenAsync(FileGrant file, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (Refusal(file) is { } refusal)
        {
            return refusal;
        }

        return await native!.OpenFileAsync(file.Path, cancellationToken);
    }

    public async Task<Result<ShellError>> RevealAsync(FileGrant file, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (native is null)
        {
            return new ShellError.Failed(NoShell);
        }

        return file.IsValid
            ? await native.RevealAsync(file.Path, isFolder: false, cancellationToken)
            : new ShellError.NotAllowed("the grant expired");
    }

    public async Task<Result<ShellError>> RevealAsync(FolderGrant folder, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(folder);
        if (native is null)
        {
            return new ShellError.Failed(NoShell);
        }

        return folder.IsValid
            ? await native.RevealAsync(folder.Path, isFolder: true, cancellationToken)
            : new ShellError.NotAllowed("the grant expired");
    }

    /// <summary>Why the file may not open with its default program, or null when it may.</summary>
    private ShellError? Refusal(FileGrant file)
    {
        if (native is null)
        {
            return new ShellError.Failed(NoShell);
        }

        if (!file.IsValid)
        {
            return new ShellError.NotAllowed("the grant expired");
        }

        var extension = Path.GetExtension(file.Path).ToLowerInvariant();
        if (!options.Allowed.Contains(extension))
        {
            var type = extension.Length == 0 ? "files without an extension" : $"'{extension}' files";
            return new ShellError.NotAllowed($"{type} are not among the types this app opens (spar.Shell(s => s.AllowOpening(…)))");
        }

        if (!options.Dangerous.Contains(extension) && (danger?.IsDangerous(file.Path) ?? true))
        {
            return new ShellError.NotAllowed($"the system reports '{file.Name}' as a file that can run code");
        }

        return null;
    }
}
