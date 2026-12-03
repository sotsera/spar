using Microsoft.Build.Framework;
using Spar.Sdk.Tasks.Icons;
using MSBuildTask = Microsoft.Build.Utilities.Task;

namespace Spar.Sdk.Tasks;

/// <summary>
/// The app's icon (decision "M4a's decide-first questions", item 2): <c>SparAppIcon</c>, a square PNG of at least
/// 256 px, checked and made into the executable's <c>.ico</c>. A file that is missing, not a PNG, not square or too
/// small fails with SPAR131 naming the property. The icon file is written only when its bytes change.
/// </summary>
[MSBuildMultiThreadableTask]
public sealed class SparAppIcon : MSBuildTask, IMultiThreadableTask
{
    public SparAppIcon()
        : this(TaskEnvironment.Fallback)
    {
    }

    public SparAppIcon(TaskEnvironment environment)
    {
        TaskEnvironment = environment;
    }

    public TaskEnvironment TaskEnvironment { get; set; }

    /// <summary><c>SparAppIcon</c> as the project writes it, relative to the project.</summary>
    [Required]
    public string Icon { get; set; } = "";

    /// <summary>Where the <c>.ico</c> goes.</summary>
    [Required]
    public string IconFile { get; set; } = "";

    public override bool Execute()
    {
        var path = TaskEnvironment.GetAbsolutePath(Icon);
        var image = Read(path);
        if (image is null)
        {
            return false;
        }

        var bytes = Icons.IconFile.Make(image);
        var target = TaskEnvironment.GetAbsolutePath(IconFile);
        if (File.Exists(target) && File.ReadAllBytes(target).AsSpan().SequenceEqual(bytes))
        {
            return true;
        }

        Directory.CreateDirectory(new AbsolutePath(Path.GetDirectoryName(target.Value)!));
        File.WriteAllBytes(target, bytes);
        Log.LogMessage(MessageImportance.Normal, "Spar: the app's icon, {0} sizes from {1}, in {2} ({3:N0} B).",
            Icons.IconFile.Sizes.Length, Icon, IconFile, bytes.Length);
        return true;
    }

    private RgbaImage? Read(AbsolutePath path)
    {
        if (!File.Exists(path))
        {
            return Fail(path, "is not in the project");
        }

        if (!string.Equals(Path.GetExtension(path.Value), ".png", StringComparison.OrdinalIgnoreCase))
        {
            return Fail(path, "is not a .png file; the app's icon is one square PNG, from which Spar makes each size and format");
        }

        RgbaImage image;
        try
        {
            image = PngReader.Read(File.ReadAllBytes(path));
        }
        catch (PngFormatException exception)
        {
            return Fail(path, $"cannot be read: {exception.Message}");
        }

        if (image.Width != image.Height)
        {
            return Fail(path, $"is {image.Width}×{image.Height} px; the app's icon must be square");
        }

        if (image.Width < Icons.IconFile.MinimumSource)
        {
            return Fail(path, $"is {image.Width}×{image.Height} px; the app's icon must be at least {Icons.IconFile.MinimumSource}×{Icons.IconFile.MinimumSource} px, the largest size the OS shows");
        }

        return image;
    }

    private RgbaImage? Fail(AbsolutePath path, string reason)
    {
        Log.LogError("Spar.App", "SPAR131", null, path.Value, 0, 0, 0, 0, "SparAppIcon '{0}' {1}.", Icon, reason);
        return null;
    }
}
