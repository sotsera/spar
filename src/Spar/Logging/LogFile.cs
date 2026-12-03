using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Microsoft.Win32.SafeHandles;

namespace Spar.Logging;

/// <summary>
/// The app's log file (plan M1b, build step 7): <c>app.log</c> in the logs folder, written by a task of its own from a
/// bounded queue, so no caller, the window's UI thread included, waits for the disk. Every line of the app goes there:
/// the host's from its first moment, then, through <see cref="SparFileLoggerProvider"/>, every logger of the app's
/// services. Several processes of the app may append to it at once (a relaunch writes there too); each batch is one
/// append. A full queue drops the newest entries and counts them, and the next batch says how many.
/// <para>
/// The file rotates during the run (decision "M3f's decide-first questions", item 8): once it passes the rotation's
/// size, <c>app.log</c> becomes <c>app.1.log</c>, the others move up and the oldest goes. Only the process that holds
/// the single-instance lock rotates (<see cref="AllowRotation"/>), on this writer's task, never on a caller's thread.
/// Every process opens the file so it can be renamed while open; another process of the app keeps appending to the file
/// it opened, renamed under it, until it ends.
/// </para>
/// </summary>
internal sealed partial class LogFile
{
    /// <summary>The file's name in the logs folder.</summary>
    public const string FileName = "app.log";

    /// <summary>How many entries may wait for the disk; more are dropped and counted.</summary>
    public const int QueueLength = 10_000;

    /// <summary>How long a close waits for the last lines to reach the disk.</summary>
    public const int FlushLimitMilliseconds = 2_000;

    /// <summary>How many entries one write takes at most.</summary>
    private const int EntriesPerBatch = 512;

    // FILE_APPEND_DATA | SYNCHRONIZE without FILE_WRITE_DATA, the three share modes, OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL.
    private const uint AppendOnly = 0x0004 | 0x00100000;
    private const uint ShareAll = 0x1 | 0x2 | 0x4;
    private const uint OpenAlways = 4;
    private const uint AttributeNormal = 0x80;

    private readonly Channel<LogEntry> _entries;
    private readonly LogRotation _rotation;
    private readonly string _folder;
    private readonly Task _writer;
    private volatile bool _rotates;
    private long _dropped;
    private long _droppedWritten;
    private long _nextRotationSize;

    private LogFile(string folder, LogRotation rotation, int queueLength)
    {
        _entries = Channel.CreateBounded<LogEntry>(
            new BoundedChannelOptions(queueLength) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
        _rotation = rotation;
        _folder = folder;
        _nextRotationSize = rotation.Bytes;
        Path = System.IO.Path.Combine(folder, FileName);
        _writer = Task.Run(WriteAllAsync);
    }

    /// <summary>The file's full path.</summary>
    public string Path { get; }

    /// <summary>Entries dropped because the queue was full, since the file was opened.</summary>
    public long Dropped => Interlocked.Read(ref _dropped);

    /// <summary>Starts the writer; the folder is created by it, off the caller's thread. It rotates once allowed.</summary>
    public static LogFile Open(string folder, LogRotation rotation) => new(folder, rotation, QueueLength);

    /// <summary>The same with a queue of <paramref name="queueLength"/> entries, for the queue's own tests.</summary>
    internal static LogFile Open(string folder, int queueLength) => new(folder, LogRotation.Default, queueLength);

    /// <summary>The name of the <paramref name="index"/>th older file: <c>app.1.log</c>, <c>app.2.log</c>, …</summary>
    public static string RotatedName(int index) => $"app.{index}.log";

    /// <summary>
    /// Lets this process rotate the file: the one that holds the single-instance lock, or a test host, whose logs folder
    /// is its own. The next batch rotates a file already over the size. Returns the file.
    /// </summary>
    public LogFile AllowRotation()
    {
        _rotates = true;
        return this;
    }

    /// <summary>Queues one entry; never blocks and never throws. A full queue, or a closed file, drops it.</summary>
    public void Write(LogEntry entry)
    {
        if (!_entries.Writer.TryWrite(entry))
        {
            Interlocked.Increment(ref _dropped);
        }
    }

    /// <summary>Queues one entry logged now.</summary>
    public void Write(LogLevel level, string category, string message, Exception? exception = null) =>
        Write(new LogEntry(DateTime.UtcNow, level, category, message, exception));

    /// <summary>
    /// Ends the file: the entries queued so far are written, within <see cref="FlushLimitMilliseconds"/>. It waits on
    /// the calling thread: call it where nothing that draws waits (process exit, the shutdown watch's own thread).
    /// </summary>
    public void Close() => Close(TimeSpan.FromMilliseconds(FlushLimitMilliseconds));

    /// <summary>
    /// Ends the file, waiting at most <paramref name="limit"/> for the entries queued so far: at session end, where
    /// Windows may end the process as soon as <c>WM_ENDSESSION</c> returns, within what is left of its budget.
    /// </summary>
    public void Close(TimeSpan limit)
    {
        _entries.Writer.TryComplete();
        _ = _writer.Wait(limit > TimeSpan.Zero ? limit : TimeSpan.Zero);
    }

    /// <summary>Ends the file without blocking: completes once the queued entries are written, or at the limit.</summary>
    public async Task CloseAsync()
    {
        _entries.Writer.TryComplete();
        _ = await Task.WhenAny(_writer, Task.Delay(FlushLimitMilliseconds)).ConfigureAwait(false);
    }

    private async Task WriteAllAsync()
    {
        SafeFileHandle file;
        try
        {
            Directory.CreateDirectory(_folder);
            file = OpenForAppending(Path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // No log file: standard error still gets the host's lines, and the app keeps running.
            Console.Error.WriteLine($"spar warn: the log file {Path} cannot be opened: {exception.Message}");
            await DrainAsync().ConfigureAwait(false);
            return;
        }

        try
        {
            var batch = new StringBuilder();
            while (await _entries.Reader.WaitToReadAsync().ConfigureAwait(false))
            {
                batch.Clear();
                for (var count = 0; count < EntriesPerBatch && _entries.Reader.TryRead(out var entry); count++)
                {
                    LogLine.Append(batch, entry);
                }

                AppendDropped(batch);
                file = RotateWhenDue(file);
                Append(file, batch);
            }

            // Entries dropped after the last batch, the closing ones included.
            batch.Clear();
            AppendDropped(batch);
            if (batch.Length > 0)
            {
                Append(file, batch);
            }
        }
        finally
        {
            file.Dispose();
        }
    }

    /// <summary>
    /// Before a batch: when this process may rotate and the file has passed the size, closes it, moves the files up and
    /// opens a new <c>app.log</c>. The size is read from the file itself, so other processes' lines count too. A file
    /// another program holds without sharing deletion cannot be renamed: it is appended to, and tried again once it has
    /// grown by another tenth of the size.
    /// </summary>
    private SafeFileHandle RotateWhenDue(SafeFileHandle file)
    {
        if (!_rotates)
        {
            return file;
        }

        long length;
        try
        {
            length = new FileInfo(Path).Length;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return file;
        }

        if (length < _nextRotationSize)
        {
            return file;
        }

        file.Dispose();
        var moved = MoveUp();
        _nextRotationSize = moved ? _rotation.Bytes : length + Math.Max(_rotation.Bytes / 10, 1);
        try
        {
            return OpenForAppending(Path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The folder went away under the app: the lines of this batch are lost, the next batch tries again.
            Console.Error.WriteLine($"spar warn: the log file {Path} cannot be reopened after rotating: {exception.Message}");
            return new SafeFileHandle();
        }
    }

    /// <summary>
    /// <c>app.log</c> becomes <c>app.1.log</c>, each <c>app.N.log</c> becomes <c>app.N+1.log</c>, and the oldest beyond
    /// the rotation's file count is deleted. Returns whether the file moved.
    /// </summary>
    private bool MoveUp()
    {
        try
        {
            var older = _rotation.Files - 1;
            File.Delete(System.IO.Path.Combine(_folder, RotatedName(older)));
            for (var index = older - 1; index >= 1; index--)
            {
                var from = System.IO.Path.Combine(_folder, RotatedName(index));
                if (File.Exists(from))
                {
                    File.Move(from, System.IO.Path.Combine(_folder, RotatedName(index + 1)), overwrite: true);
                }
            }

            File.Move(Path, System.IO.Path.Combine(_folder, RotatedName(1)), overwrite: true);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>One line saying how many entries were dropped since the last such line, when any were.</summary>
    private void AppendDropped(StringBuilder batch)
    {
        var dropped = Dropped;
        var lost = dropped - _droppedWritten;
        if (lost <= 0)
        {
            return;
        }

        _droppedWritten = dropped;
        var message = $"{lost} log entries were dropped: the queue for the disk was full.";
        LogLine.Append(batch, new LogEntry(DateTime.UtcNow, LogLevel.Warning, "Spar.Log", message, null));
    }

    /// <summary>One write per batch, which the append-only handle puts whole at the end, whoever else appends.</summary>
    private static void Append(SafeFileHandle file, StringBuilder batch)
    {
        if (file.IsInvalid)
        {
            return;
        }

        var bytes = Encoding.UTF8.GetBytes(batch.ToString());
        try
        {
            var offset = OperatingSystem.IsWindows() ? 0 : RandomAccess.GetLength(file);
            RandomAccess.Write(file, bytes, offset);
        }
        catch (IOException)
        {
            // A full disk loses log lines, never the app.
        }
    }

    /// <summary>
    /// On Windows an append-only handle (<c>FILE_APPEND_DATA</c> without <c>FILE_WRITE_DATA</c>), shared for reading,
    /// writing and deletion, so another process may rename it while it is open. A <c>FileStream</c> opened with
    /// <c>FileMode.Append</c> writes at the position it tracks itself, so two processes appending at once overwrite each
    /// other's lines (measured: 2,001 of 4,000 lines left); with this handle Windows ignores the offset and appends.
    /// Elsewhere each write goes at the file's length (the Linux host, M1c, checks two writers).
    /// </summary>
    private static SafeFileHandle OpenForAppending(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            return File.OpenHandle(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        }

        var handle = CreateFile(path, AppendOnly, ShareAll, 0, OpenAlways, AttributeNormal, 0);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastPInvokeError();
            handle.Dispose();
            throw new IOException($"CreateFileW failed with error {error}.", Marshal.GetHRForLastWin32Error());
        }

        return handle;
    }

    private async Task DrainAsync()
    {
        while (await _entries.Reader.WaitToReadAsync().ConfigureAwait(false))
        {
            while (_entries.Reader.TryRead(out _))
            {
            }
        }
    }

    [LibraryImport("kernel32", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFile(
        string fileName,
        uint desiredAccess,
        uint shareMode,
        nint securityAttributes,
        uint creationDisposition,
        uint flagsAndAttributes,
        nint templateFile);
}

/// <summary>
/// How the log file rotates (<c>spar.Logging(l => l.Rotation(files, megabytes))</c>): how many files are kept,
/// <c>app.log</c> included, and the size that starts a new one.
/// </summary>
internal readonly record struct LogRotation(int Files, long Bytes)
{
    /// <summary>The default: 5 files of 10 MB.</summary>
    public static LogRotation Default => new(5, 10L * 1024 * 1024);
}
