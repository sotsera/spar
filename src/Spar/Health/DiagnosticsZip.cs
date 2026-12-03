using System.Runtime.InteropServices;
using System.Text.Json;
using Spar.Logging;

namespace Spar.Health;

/// <summary>
/// What <c>diagnostics.collect()</c> packs (decision "M3f's decide-first questions", item 10): the log files
/// (<c>logs/app.log</c> and the rotated ones), the crash records and the run mark (<c>crashes/</c>), the per-user
/// <c>logging.json</c> when there is one, and <c>about.json</c> (the app id and versions, the OS, the engine, the time,
/// and the size of each of the app's folders). Never the app's settings, <c>windows.json</c>, credentials or the browser
/// profile: only the files named here are read. A log being written meanwhile is read as it is; the lines appended
/// while it is read may or may not be in the zip.
/// </summary>
internal sealed class DiagnosticsZip(AppHealth health)
{
    public async Task WriteAsync(Stream output, CancellationToken cancellationToken)
    {
        var zip = new ZipWriter(output);
        var folders = health.Folders;

        foreach (var log in Files(folders.Logs, "app*.log"))
        {
            await AddFileAsync(zip, "logs/" + Path.GetFileName(log), log, cancellationToken);
        }

        foreach (var record in Files(folders.Crashes, "*.json"))
        {
            await AddFileAsync(zip, "crashes/" + Path.GetFileName(record), record, cancellationToken);
        }

        var logging = Path.Combine(folders.DataRoot, LoggingFile.FileName);
        if (File.Exists(logging))
        {
            await AddFileAsync(zip, LoggingFile.FileName, logging, cancellationToken);
        }

        await zip.AddAsync("about.json", About(), DateTime.UtcNow, cancellationToken);
        await zip.FinishAsync(cancellationToken);
    }

    /// <summary>The files of <paramref name="folder"/> matching <paramref name="pattern"/>, not its folders, by name.</summary>
    private static string[] Files(string folder, string pattern)
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }

        var files = Directory.GetFiles(folder, pattern, SearchOption.TopDirectoryOnly);
        Array.Sort(files, StringComparer.Ordinal);
        return files;
    }

    /// <summary>One file, opened so the app's own writers keep writing and the log can still be rotated meanwhile.</summary>
    private static async Task AddFileAsync(ZipWriter zip, string name, string path, CancellationToken cancellationToken)
    {
        FileStream source;
        try
        {
            source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 81_920, useAsync: true);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            // Rotated or pruned between the listing and now.
            return;
        }

        await using (source)
        {
            await zip.AddAsync(name, source, File.GetLastWriteTimeUtc(path), cancellationToken);
        }
    }

    private byte[] About()
    {
        var folders = health.Folders;
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString("appId", health.AppId);
            writer.WriteString("appVersion", health.AppVersion);
            writer.WriteString("sparVersion", health.SparVersion);
            writer.WriteString("os", health.Os);
            writer.WriteString("runtime", RuntimeInformation.FrameworkDescription);
            writer.WriteString("processArchitecture", RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant());
            if (health.EngineVersion is { } engine)
            {
                writer.WriteString("engine", engine);
            }

            writer.WriteString("collected", DateTimeOffset.UtcNow);
            writer.WriteStartObject("folderBytes");
            writer.WriteNumber("data", Size(folders.Data));
            writer.WriteNumber("logs", Size(folders.Logs));
            writer.WriteNumber("crashes", Size(folders.Crashes));
            writer.WriteNumber("cache", Size(folders.Cache));
            writer.WriteNumber("profile", Size(folders.Profile));
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return buffer.ToArray();
    }

    /// <summary>The bytes of every file under <paramref name="folder"/>, links not followed; 0 when it does not exist.</summary>
    private static long Size(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return 0;
        }

        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
        };
        long total = 0;
        try
        {
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", options))
            {
                total += file.Length;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A folder changing under the walk: its size so far.
        }

        return total;
    }
}
