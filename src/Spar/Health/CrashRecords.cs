using System.Globalization;
using System.Text.Json;

namespace Spar.Health;

/// <summary>
/// The crashes folder (decisions "M3f's decide-first questions", item 9, and "M3f: the system-services spike's
/// proposals", items 1 and 2): one JSON file per crash record, the 10 newest kept, and <c>run.json</c>, the mark a
/// run leaves. The mark says when the run started and whether it ended cleanly; it stays after a clean end, so the next
/// start knows which records are new to it.
/// </summary>
internal sealed class CrashRecords(string folder)
{
    /// <summary>How many records are kept; older ones are deleted at start.</summary>
    public const int Kept = 10;

    /// <summary>The mark's file name.</summary>
    public const string MarkName = "run.json";

    /// <summary>The prefix of every record's file name, which sorts by time.</summary>
    public const string RecordPrefix = "crash-";

    /// <summary>What the record of a run that ended unexpectedly says instead of an exception.</summary>
    public const string UnexpectedEnd =
        "The app ended unexpectedly: a native fault, a stack overflow, Environment.FailFast or a killed process; no exception was recorded.";

    public string Folder => folder;

    /// <summary>
    /// Writes one record, synchronously: it runs as the process ends, where nothing may wait for another thread. A
    /// failure to write is swallowed; the crash goes on as .NET ends it.
    /// </summary>
    public string? Write(CrashRecord record, string runId)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var stamp = record.At.UtcDateTime.ToString("yyyyMMdd'T'HHmmssfff'Z'", CultureInfo.InvariantCulture);
            var path = Path.Combine(folder, $"{RecordPrefix}{stamp}-{runId}.json");
            using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
            using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
            WriteRecord(writer, record, runId);
            writer.Flush();
            stream.Flush(flushToDisk: true);
            return path;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The records in the folder, newest first; unreadable files are skipped.</summary>
    public IReadOnlyList<(CrashRecord Record, string RunId)> Read()
    {
        var records = new List<(CrashRecord, string)>();
        foreach (var path in RecordFiles().Reverse())
        {
            if (TryRead(path) is { } record)
            {
                records.Add(record);
            }
        }

        return records;
    }

    /// <summary>Deletes all but the <see cref="Kept"/> newest records.</summary>
    public void Prune()
    {
        var files = RecordFiles().ToArray();
        for (var index = 0; index < files.Length - Kept; index++)
        {
            try
            {
                File.Delete(files[index]);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Kept for the next start to try again.
            }
        }
    }

    /// <summary>The mark the previous run left, or null when there is none or it cannot be read.</summary>
    public RunMark? ReadMark()
    {
        try
        {
            var bytes = File.ReadAllBytes(Path.Combine(folder, MarkName));
            using var document = JsonDocument.Parse(bytes);
            var root = document.RootElement;
            var runId = root.GetProperty("runId").GetString() ?? "";
            var started = root.GetProperty("started").GetDateTimeOffset();
            var ended = root.GetProperty("ended").GetBoolean();
            var appVersion = root.TryGetProperty("appVersion", out var app) ? app.GetString() ?? "" : "";
            var sparVersion = root.TryGetProperty("sparVersion", out var spar) ? spar.GetString() ?? "" : "";
            var os = root.TryGetProperty("os", out var system) ? system.GetString() ?? "" : "";
            return new RunMark(runId, started, ended, appVersion, sparVersion, os);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException
            or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    /// <summary>Writes this run's mark: started, not yet ended.</summary>
    public void WriteMark(RunMark mark)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, MarkName);
            var temporary = path + ".tmp";
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();
                writer.WriteString("runId", mark.RunId);
                writer.WriteString("started", mark.Started);
                writer.WriteBoolean("ended", mark.Ended);
                writer.WriteString("appVersion", mark.AppVersion);
                writer.WriteString("sparVersion", mark.SparVersion);
                writer.WriteString("os", mark.Os);
                writer.WriteEndObject();
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Without a mark the next start cannot tell an unexpected end; the run goes on.
        }
    }

    /// <summary>The record files, oldest first (their names start with the UTC time).</summary>
    public IEnumerable<string> RecordFiles()
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }

        var files = Directory.GetFiles(folder, RecordPrefix + "*.json");
        Array.Sort(files, StringComparer.Ordinal);
        return files;
    }

    private static void WriteRecord(Utf8JsonWriter writer, CrashRecord record, string runId)
    {
        writer.WriteStartObject();
        writer.WriteString("at", record.At);
        writer.WriteString("runId", runId);
        writer.WriteString("kind", record.EndedUnexpectedly ? "endedUnexpectedly" : "exception");
        writer.WriteString("exception", record.Exception);
        if (record.Details is { } details)
        {
            writer.WriteString("details", details);
        }

        if (record.Thread is { } thread)
        {
            writer.WriteString("thread", thread);
        }

        writer.WriteString("appVersion", record.AppVersion);
        writer.WriteString("sparVersion", record.SparVersion);
        writer.WriteString("os", record.OsVersion);
        if (record.EngineVersion is { } engine)
        {
            writer.WriteString("engine", engine);
        }

        writer.WriteEndObject();
    }

    private static (CrashRecord, string)? TryRead(string path)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(path));
            var root = document.RootElement;
            var record = new CrashRecord(
                root.GetProperty("at").GetDateTimeOffset(),
                root.GetProperty("exception").GetString() ?? "",
                Optional(root, "appVersion") ?? "",
                Optional(root, "os") ?? "")
            {
                EndedUnexpectedly = Optional(root, "kind") == "endedUnexpectedly",
                Details = Optional(root, "details"),
                Thread = Optional(root, "thread"),
                SparVersion = Optional(root, "sparVersion") ?? "",
                EngineVersion = Optional(root, "engine"),
            };
            return (record, Optional(root, "runId") ?? "");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException
            or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    private static string? Optional(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}

/// <summary>What a run leaves in <c>run.json</c>: its id, its start, and whether it ended cleanly.</summary>
internal sealed record RunMark(string RunId, DateTimeOffset Started, bool Ended, string AppVersion, string SparVersion, string Os);
