using System.Runtime.InteropServices;
using Spar.External;
using Spar.Windows.Interop;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Shell;

namespace Spar.Windows;

/// <summary>
/// Opening things outside the app on Windows (decision "M3e's decide-first questions", item 7): a link or a file through
/// <c>ShellExecuteEx</c> with no UI of its own (no "How do you want to open this file?" for a type without a program,
/// which answers <see cref="ShellError.NoHandler"/>); a file shown selected in its folder with
/// <c>SHOpenFolderAndSelectItems</c>; a folder opened in Explorer. Each call runs on an STA thread of its own: the shell
/// loads extensions and can take hundreds of milliseconds, never on a window's UI thread. Whether a file can run code is
/// Windows' own judgement, <c>AssocIsDangerous</c> (its list of types such as <c>.bat</c> and <c>.reg</c>, and types
/// registered as always unsafe).
/// </summary>
internal sealed class WindowsShell : INativeShell, IFileDanger
{
    /// <summary><c>ERROR_NO_ASSOCIATION</c>: no program is registered for the type.</summary>
    private const int NoAssociation = 1155;

    public string Origin => PageServer.Origin;

    public bool IsDangerous(string path)
    {
        var extension = Path.GetExtension(path);
        return extension.Length > 0 && PInvoke.AssocIsDangerous(extension);
    }

    public Task<Result<ShellError>> OpenUriAsync(string uri, CancellationToken cancellationToken) =>
        OnShellThread(() => Execute(uri, verb: null, "open the address"));

    public Task<Result<ShellError>> OpenFileAsync(string path, CancellationToken cancellationToken) =>
        OnShellThread(() => OpenFile(path));

    public Task<Result<ShellError>> RevealAsync(string path, bool isFolder, CancellationToken cancellationToken) =>
        OnShellThread(() => isFolder ? OpenFolder(path) : SelectInFolder(path));

    /// <summary>Runs <paramref name="work"/> on an STA thread of its own; the call's cancellation cannot stop the shell once asked.</summary>
    private static Task<Result<ShellError>> OnShellThread(Func<Result<ShellError>> work)
    {
        var done = new TaskCompletionSource<Result<ShellError>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                done.TrySetResult(work());
            }
            catch (Exception exception)
            {
                done.TrySetResult(new ShellError.Failed(exception.Message));
            }
        })
        {
            IsBackground = true,
            Name = "Spar shell",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    private static unsafe Result<ShellError> Execute(string target, string? verb, string what)
    {
        fixed (char* file = target)
        fixed (char* action = verb)
        {
            var info = new ShellExecute.Info
            {
                Size = (uint)sizeof(ShellExecute.Info),
                Mask = ShellExecute.MaskNoAsync | ShellExecute.MaskNoUi,
                Verb = action,
                File = file,
                Show = ShellExecute.ShowNormal,
            };
            if (ShellExecute.ShellExecuteEx(&info))
            {
                return Result.Success;
            }
        }

        var error = Marshal.GetLastPInvokeError();
        return error == NoAssociation
            ? new ShellError.NoHandler()
            : new ShellError.Failed($"Windows could not {what} (error {error}: {Marshal.GetPInvokeErrorMessage(error)})");
    }

    private static Result<ShellError> OpenFile(string path)
    {
        if (!File.Exists(path))
        {
            return new ShellError.Failed("the file no longer exists");
        }

        // Asked first: a type whose program is gone (Windows 11's Notepad missing in Windows Sandbox) still made
        // ShellExecuteEx succeed and start the "How do you want to open this?" chooser, even with no UI asked for.
        return HasProgram(Path.GetExtension(path)) ? Execute(path, verb: null, "open the file") : new ShellError.NoHandler();
    }

    /// <summary>
    /// Whether a program is registered for the type: its own (the "Unknown" fallback ignored), not the chooser
    /// (<c>OpenWith.exe</c>), and on disk.
    /// </summary>
    internal static bool HasProgram(string extension)
    {
        if (extension.Length == 0)
        {
            return false;
        }

        Span<char> buffer = stackalloc char[1024];
        uint length = (uint)buffer.Length;
        var found = PInvoke.AssocQueryString(
            ASSOCF.ASSOCF_INIT_IGNOREUNKNOWN | ASSOCF.ASSOCF_NOTRUNCATE, ASSOCSTR.ASSOCSTR_EXECUTABLE, extension, null, buffer, ref length);
        if (found.Failed || length == 0)
        {
            return false;
        }

        var end = buffer.IndexOf('\0');
        var program = Environment.ExpandEnvironmentVariables(new string(end < 0 ? buffer : buffer[..end]));

        // The association may name a program that is not there (Windows 11's Notepad in Windows Sandbox).
        return !string.Equals(Path.GetFileName(program), "OpenWith.exe", StringComparison.OrdinalIgnoreCase)
            && (!Path.IsPathRooted(program) || File.Exists(program));
    }

    private static Result<ShellError> OpenFolder(string path) =>
        Directory.Exists(path) ? Execute(path, "open", "open the folder") : new ShellError.Failed("the folder no longer exists");

    private static unsafe Result<ShellError> SelectInFolder(string path)
    {
        if (!File.Exists(path))
        {
            return new ShellError.Failed("the file no longer exists");
        }

        nint item;
        var parsed = ShellExecute.SHParseDisplayName(path, 0, &item, 0, null);
        if (parsed < 0)
        {
            return new ShellError.Failed($"Windows could not find the file (0x{parsed:X8})");
        }

        try
        {
            var shown = ShellExecute.SHOpenFolderAndSelectItems(item, 0, null, 0);
            return shown >= 0 ? Result.Success : new ShellError.Failed($"Windows could not show the file in its folder (0x{shown:X8})");
        }
        finally
        {
            Marshal.FreeCoTaskMem(item);
        }
    }
}
