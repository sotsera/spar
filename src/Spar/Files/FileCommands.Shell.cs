using Microsoft.Extensions.DependencyInjection;
using Spar.Runtime;

namespace Spar.Files;

/// <summary>
/// The page's opening of things outside the app (<c>docs/app-model.md</c> 6.6), under the host's contract <c>spar</c>,
/// through the app's <see cref="IShell"/>: <c>openExternal</c> (<c>{"url","activation"}</c>; refused unless the page
/// sent it during a user's action, the page-level limit of plan 3c's level 3), <c>openWithDefaultApp</c>
/// (<c>{"grant"}</c>, a file grant of this window) and <c>reveal</c> (<c>{"grant"}</c>, a file or a folder grant). The
/// errors are <c>notAllowed</c> with its reason, <c>noHandler</c> and <c>failed</c> with its reason.
/// </summary>
internal sealed partial class FileCommands
{
    public const string OpenExternal = "openExternal";
    public const string OpenWithDefaultApp = "openWithDefaultApp";
    public const string Reveal = "reveal";

    private static bool IsShellCommand(string command) => command is OpenExternal or OpenWithDefaultApp or Reveal;

    private async Task<SparOutcome> ShellAsync(string command, FileRequest request, CancellationToken cancellationToken)
    {
        var shell = dispatcher.Services.GetRequiredService<IShell>();
        Result<ShellError> outcome;
        switch (command)
        {
            case OpenExternal:
                var url = request.RequiredString("url");
                if (request.Boolean("activation") is not true)
                {
                    return ShellError(new ShellError.NotAllowed("a link opens outside the app only during a user's action, such as a click"));
                }

                if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
                {
                    return ShellError(new ShellError.NotAllowed("the address is not an absolute URL"));
                }

                outcome = await shell.OpenExternalAsync(uri, cancellationToken);
                break;
            case OpenWithDefaultApp:
                if (Grant(request) is not FileGrant file)
                {
                    return Invalid("openWithDefaultApp takes a file grant of this window.");
                }

                outcome = await shell.OpenAsync(file, cancellationToken);
                break;
            default:
                switch (Grant(request))
                {
                    case FileGrant revealed:
                        outcome = await shell.RevealAsync(revealed, cancellationToken);
                        break;
                    case FolderGrant folder:
                        outcome = await shell.RevealAsync(folder, cancellationToken);
                        break;
                    default:
                        return Invalid("reveal takes a file or folder grant of this window.");
                }

                break;
        }

        return outcome.IsSuccess ? Value(writer => writer.WriteNullValue()) : ShellError(outcome.Error);
    }

    private static SparOutcome ShellError(ShellError error) => SparOutcome.FromError(FileRequest.Json(writer =>
    {
        writer.WriteStartObject();
        switch (error)
        {
            case Spar.ShellError.NotAllowed refused:
                writer.WriteString("code", "notAllowed");
                writer.WriteString("reason", refused.Reason);
                break;
            case Spar.ShellError.NoHandler:
                writer.WriteString("code", "noHandler");
                break;
            case Spar.ShellError.Failed failed:
                writer.WriteString("code", "failed");
                writer.WriteString("reason", failed.Reason);
                break;
        }

        writer.WriteEndObject();
    }));
}
