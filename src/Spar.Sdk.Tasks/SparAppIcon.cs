using Microsoft.Build.Framework;
using Spar.Sdk.Tasks.Icons;
using MSBuildTask = Microsoft.Build.Utilities.Task;

namespace Spar.Sdk.Tasks;

/// <summary>
/// The app's icon (decision "M4a's decide-first questions", item 2): <c>SparAppIcon</c>, a square PNG of at least
/// 256 px, checked and made into the executable's <c>.ico</c>, and for an app that runs on Linux also into the 256 px
/// PNG the executable embeds for its own registration's desktop file (<c>docs/app-model.md</c> 3.25). A file that is
/// missing, not a PNG, not square or too small fails with SPAR131 naming the property. Each output is written only when
/// its bytes change.
/// </summary>
[MSBuildMultiThreadableTask]
public sealed class SparAppIcon : MSBuildTask, IMultiThreadableTask
{
    /// <summary>The side of the PNG a Linux executable embeds: the largest size a desktop shows an app's icon at.</summary>
    public const int LinuxSize = 256;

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

    /// <summary>Where the 256 px PNG a Linux executable embeds goes; empty for an app that does not run on Linux.</summary>
    public string PngFile { get; set; } = "";

    public override bool Execute()
    {
        var path = TaskEnvironment.GetAbsolutePath(Icon);
        var image = Read(path);
        if (image is null)
        {
            return false;
        }

        var bytes = Icons.IconFile.Make(image);
        if (WriteIfChanged(IconFile, bytes))
        {
            Log.LogMessage(MessageImportance.Normal, "Spar: the app's icon, {0} sizes from {1}, in {2} ({3:N0} B).",
                Icons.IconFile.Sizes.Length, Icon, IconFile, bytes.Length);
        }

        if (PngFile.Length == 0)
        {
            return true;
        }

        var png = PngWriter.Write(ImageScaler.Shrink(image, LinuxSize, LinuxSize));
        if (WriteIfChanged(PngFile, png))
        {
            Log.LogMessage(MessageImportance.Normal, "Spar: the app's icon for Linux, {0} px from {1}, in {2} ({3:N0} B).",
                LinuxSize, Icon, PngFile, png.Length);
        }

        return true;
    }

    /// <summary>Writes <paramref name="bytes"/> unless the file already holds them; true when it wrote.</summary>
    private bool WriteIfChanged(string file, byte[] bytes)
    {
        var target = TaskEnvironment.GetAbsolutePath(file);
        if (File.Exists(target) && File.ReadAllBytes(target).AsSpan().SequenceEqual(bytes))
        {
            return false;
        }

        Directory.CreateDirectory(new AbsolutePath(Path.GetDirectoryName(target.Value)!));
        File.WriteAllBytes(target, bytes);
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
