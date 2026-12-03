namespace Spar;

/// <summary>Why printing gave no output.</summary>
public closed record PrintError
{
    /// <summary>The user closed the print dialog without printing.</summary>
    public sealed record Dismissed : PrintError;

    /// <summary>The system has no printer to print on.</summary>
    public sealed record NoPrinter : PrintError;

    /// <summary>
    /// Printing cannot start: no print portal on this Linux desktop, the window is not open, or another of its dialogs
    /// is; the reason says which.
    /// </summary>
    public sealed record Unavailable(string Reason) : PrintError;

    /// <summary>The engine or the printer failed; the reason is theirs.</summary>
    public sealed record Failed(string Reason) : PrintError;

    /// <summary>The PDF was made but could not be written where it was asked for.</summary>
    public sealed record WriteFailed(FileAccessError Error) : PrintError;
}

/// <summary>The paper of a PDF.</summary>
public enum Paper
{
    /// <summary>ISO A4, 210 × 297 mm.</summary>
    A4,

    /// <summary>US Letter, 8.5 × 11 in.</summary>
    Letter,
}

/// <summary>The margins of a PDF.</summary>
public enum PdfMargins
{
    /// <summary>The engine's usual margins, about 1 cm.</summary>
    Default,

    /// <summary>No margins: the page's own CSS sets the space.</summary>
    None,
}

/// <summary>How a page is laid out as a PDF; the page's <c>@media print</c> styles apply.</summary>
public sealed record PdfOptions
{
    public Paper Paper { get; init; } = Paper.A4;

    public bool Landscape { get; init; }

    public PdfMargins Margins { get; init; } = PdfMargins.Default;

    /// <summary>Whether background colours and images are printed.</summary>
    public bool Background { get; init; } = true;
}

/// <summary>
/// Prints a window's page (<c>docs/app-model.md</c> 3.8); inject it. In a command it acts on the window whose page
/// called, elsewhere on the main window, and <see cref="IAppWindow.Printing"/> on the one chosen. The page uses
/// <c>print</c> from <c>@spar/app/sdk</c>, whose <c>print.show()</c> opens the system's print dialog. Under the test host
/// no dialog shows and no printer is used (<c>app.Printing</c>); a window of the test's own writes real PDFs.
/// </summary>
public interface IPrinting
{
    /// <summary>
    /// Writes the window's page as a PDF into <paramref name="destination"/>, as <paramref name="fileName"/> inside it,
    /// without a dialog: the PDF is made in Spar's cache folder, then written there safely (a temporary file beside the
    /// target, then a replace). The grant of the new file belongs to the same window as the folder's.
    /// </summary>
    Task<Result<FileGrant, PrintError>> ToPdfAsync(PdfOptions options, FolderGrant destination, string fileName, CancellationToken cancellationToken);
}
