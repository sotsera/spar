using System.Security.Cryptography;
using System.Text;
using Microsoft.Build.Framework;
using MSBuildTask = Microsoft.Build.Utilities.Task;

namespace Spar.Sdk.Tasks.Packages;

/// <summary>
/// Writes each file's SHA-256 beside it, in <c>&lt;file&gt;.sha256</c>, as <c>sha256sum</c> writes it: the lowercase hash,
/// two spaces, the file's name, and one LF, so <c>sha256sum -c</c> reads it on any OS.
/// </summary>
[MSBuildMultiThreadableTask]
public sealed class SparChecksum : MSBuildTask, IMultiThreadableTask
{
    public SparChecksum()
        : this(TaskEnvironment.Fallback)
    {
    }

    public SparChecksum(TaskEnvironment environment)
    {
        TaskEnvironment = environment;
    }

    public TaskEnvironment TaskEnvironment { get; set; }

    /// <summary>The files to hash.</summary>
    [Required]
    public ITaskItem[] Files { get; set; } = [];

    public override bool Execute()
    {
        foreach (var item in Files)
        {
            var file = TaskEnvironment.GetAbsolutePath(item.ItemSpec);
            File.WriteAllBytes(new AbsolutePath($"{file.Value}.sha256"), Encoding.UTF8.GetBytes(Line(file)));
        }

        return true;
    }

    /// <summary>The checksum line of one file.</summary>
    internal static string Line(AbsolutePath file)
    {
        using var stream = File.OpenRead(file);
        var hash = Convert.ToHexStringLower(SHA256.HashData(stream));
        return $"{hash}  {Path.GetFileName(file.Value)}\n";
    }
}
