namespace Spar;

/// <summary>Why something could not be opened outside the app.</summary>
public closed record ShellError
{
    /// <summary>
    /// Refused by the app's rules: a link that is not <c>http</c>, <c>https</c>, <c>mailto</c> or <c>tel</c>, or has
    /// credentials; a page's call made outside a user's action; a file type the app did not declare, or one the OS
    /// reports as able to run code; a grant that expired.
    /// </summary>
    public sealed record NotAllowed(string Reason) : ShellError;

    /// <summary>No program is registered for this file type.</summary>
    public sealed record NoHandler : ShellError;

    /// <summary>The OS could not open it, or this host opens nothing outside the app (a page in a browser during development).</summary>
    public sealed record Failed(string Reason) : ShellError;
}

/// <summary>
/// Opens links, files and folders outside the app (<c>docs/app-model.md</c> 6.6): the system browser or mail program
/// for a link, a file's default program, and Explorer or the file manager for a file or a folder. Injectable; the work
/// never runs on a window's UI thread. Under the test host nothing opens: <c>app.Shell</c> records what would have.
/// </summary>
public interface IShell
{
    /// <summary>
    /// Opens a link with the system's handler: <c>http</c>, <c>https</c>, <c>mailto</c> and <c>tel</c>, never with
    /// credentials in the address, at most 2,048 characters. C#'s own calls need no user action; the page's do.
    /// </summary>
    Task<Result<ShellError>> OpenExternalAsync(Uri uri, CancellationToken cancellationToken);

    /// <summary>
    /// Opens a granted file with its default program: only the types declared with
    /// <see cref="ShellOptions.AllowOpening"/>, and not one the OS reports as able to run code unless declared with
    /// <see cref="ShellOptions.AllowDangerous"/>.
    /// </summary>
    Task<Result<ShellError>> OpenAsync(FileGrant file, CancellationToken cancellationToken);

    /// <summary>Shows a granted file in its folder, selected, in Explorer or the file manager.</summary>
    Task<Result<ShellError>> RevealAsync(FileGrant file, CancellationToken cancellationToken);

    /// <summary>Opens a granted folder in Explorer or the file manager.</summary>
    Task<Result<ShellError>> RevealAsync(FolderGrant folder, CancellationToken cancellationToken);
}
