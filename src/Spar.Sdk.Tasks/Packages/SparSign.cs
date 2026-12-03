using System.Diagnostics;
using Microsoft.Build.Framework;
using MSBuildTask = Microsoft.Build.Utilities.Task;

namespace Spar.Sdk.Tasks.Packages;

/// <summary>
/// Runs the app's signing command, <c>SparSignCommand</c>, once per file (decision "M4a's decide-first questions",
/// item 6): <c>{file}</c> in it becomes the file's full path, in double quotes (a <c>"{file}"</c> the app quoted itself
/// keeps one pair). It runs through the system's shell (<c>cmd.exe</c> on Windows, <c>/bin/sh</c> on Linux) in the
/// project's folder. The command line is never logged, since it may carry a password; its output goes to the log at low
/// importance. A command that fails fails the publish with SPAR144, its exit code and its last lines.
/// </summary>
[MSBuildMultiThreadableTask]
public sealed class SparSign : MSBuildTask, IMultiThreadableTask
{
    public SparSign()
        : this(TaskEnvironment.Fallback)
    {
    }

    public SparSign(TaskEnvironment environment)
    {
        TaskEnvironment = environment;
    }

    public TaskEnvironment TaskEnvironment { get; set; }

    /// <summary><c>SparSignCommand</c>, with <c>{file}</c> where the file goes.</summary>
    [Required]
    public string Command { get; set; } = "";

    /// <summary>The files to sign, one command each, in order.</summary>
    [Required]
    public ITaskItem[] Files { get; set; } = [];

    /// <summary>The folder the command runs in: the project's.</summary>
    [Required]
    public string WorkingDirectory { get; set; } = "";

    /// <summary>The command for one file, <c>{file}</c> replaced by its quoted path.</summary>
    internal static string ForFile(string command, string file) =>
        command.Replace("\"{file}\"", "{file}", StringComparison.Ordinal).Replace("{file}", $"\"{file}\"", StringComparison.Ordinal);

    public override bool Execute()
    {
        if (!Command.Contains("{file}", StringComparison.Ordinal))
        {
            Log.LogError("Spar.App", "SPAR144", null, null, 0, 0, 0, 0,
                "SparSignCommand has no {{file}}: write it where the command takes the file to sign, such as: signtool sign /fd SHA256 /a {{file}}.");
            return false;
        }

        foreach (var item in Files)
        {
            var file = TaskEnvironment.GetAbsolutePath(item.ItemSpec);
            var clock = Stopwatch.StartNew();
            if (!Run(ForFile(Command, file.Value), file))
            {
                return false;
            }

            Log.LogMessage(MessageImportance.High, "Spar: signed {0} ({1:N0} ms).", file.Value, clock.ElapsedMilliseconds);
        }

        return true;
    }

    private bool Run(string command, AbsolutePath file)
    {
        var start = TaskEnvironment.GetProcessStartInfo();
        start.WorkingDirectory = TaskEnvironment.GetAbsolutePath(WorkingDirectory);
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        start.UseShellExecute = false;
        if (OperatingSystem.IsWindows())
        {
            start.FileName = "cmd.exe";
            start.Arguments = $"/d /s /c \"{command}\"";
        }
        else
        {
            start.FileName = "/bin/sh";
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add(command);
        }

        using var process = new Process { StartInfo = start };
        var output = new List<string>();
        process.OutputDataReceived += (_, line) => Collect(output, line.Data);
        process.ErrorDataReceived += (_, line) => Collect(output, line.Data);
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        process.WaitForExit();

        if (process.ExitCode == 0)
        {
            return true;
        }

        lock (output)
        {
            Log.LogError("Spar.App", "SPAR144", null, null, 0, 0, 0, 0,
                "SparSignCommand failed with exit code {0} for {1}:{2}{3}",
                process.ExitCode, file.Value, Environment.NewLine, string.Join(Environment.NewLine, output.TakeLast(20)));
        }

        return false;
    }

    private void Collect(List<string> output, string? line)
    {
        if (line is null)
        {
            return;
        }

        lock (output)
        {
            output.Add(line);
        }

        Log.LogMessage(MessageImportance.Low, line);
    }
}
