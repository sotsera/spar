using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace Spar.Upgrades;

/// <summary>
/// Upgrades and downgrades (decision "M4a's decide-first questions", item 7): the data root's <c>app-version.json</c>
/// holds the version that last ran there. Every host checks it once it holds the single instance and before the app's
/// services read any data: data from a newer version stops the start with exit code 12 unless the app calls
/// <c>spar.AllowDowngrade()</c>. Once the services exist, before any window, a newer version runs the app's
/// <c>spar.OnUpgrade</c> once, in a scope of its own; a hook that fails stops the start with exit code 11 and records
/// nothing, so the next start runs it again. Spar itself changes no data: the browser profile is kept as it is.
/// </summary>
internal sealed class AppUpgrade
{
    public const string FileName = "app-version.json";

    private readonly string _file;
    private readonly AppVersion? _recorded;
    private readonly AppVersion? _current;
    private readonly Func<AppVersion, AppVersion, IServiceProvider, ValueTask>? _hook;
    private readonly Action<string> _info;
    private readonly Action<string> _warn;
    private readonly bool _record;

    private AppUpgrade(
        string file,
        AppVersion? recorded,
        AppVersion? current,
        Func<AppVersion, AppVersion, IServiceProvider, ValueTask>? hook,
        bool record,
        StartupProblem? refusal,
        Action<string> info,
        Action<string> warn)
    {
        _file = file;
        _recorded = recorded;
        _current = current;
        _hook = hook;
        _record = record;
        Refusal = refusal;
        _info = info;
        _warn = warn;
    }

    /// <summary>Data a newer version wrote, which this version may not start on (exit code 12); null otherwise.</summary>
    public StartupProblem? Refusal { get; }

    /// <summary>Whether the app's upgrade hook runs at this start: the data's version is older and the app has a hook.</summary>
    public bool Due => _hook is not null && _recorded is not null && _current is not null && _current > _recorded;

    /// <summary>The check of a host's start: the app's version from its catalog, the hook and the downgrade choice from its builder.</summary>
    public static AppUpgrade Check(SparBuilder builder, string? appVersion, string dataRoot, Action<string> info, Action<string> warn) =>
        Check(dataRoot, appVersion, builder.UpgradeHandler, builder.DowngradeAllowed, info, warn);

    /// <summary>
    /// Reads the data root's record and compares it with this build's version. An unreadable record is set aside and
    /// counts as none; an app whose version cannot be read (not one to four numbers) records and checks nothing.
    /// </summary>
    public static AppUpgrade Check(
        string dataRoot,
        string? appVersion,
        Func<AppVersion, AppVersion, IServiceProvider, ValueTask>? hook,
        bool allowDowngrade,
        Action<string> info,
        Action<string> warn)
    {
        var file = Path.Combine(dataRoot, FileName);
        if (!AppVersion.TryParse(appVersion, out var current))
        {
            warn($"The app's version '{appVersion}' is not one Spar can compare, so upgrades and downgrades are not checked; give the project a Version such as 1.4.0.");
            return new AppUpgrade(file, null, null, null, record: false, refusal: null, info, warn);
        }

        var recorded = Read(file, warn);
        if (recorded is null)
        {
            return new AppUpgrade(file, null, current, hook, record: true, refusal: null, info, warn);
        }

        var order = current.CompareTo(recorded);
        if (order > 0)
        {
            return new AppUpgrade(file, recorded, current, hook, record: true, refusal: null, info, warn);
        }

        if (order == 0)
        {
            return new AppUpgrade(file, recorded, current, hook, record: false, refusal: null, info, warn);
        }

        if (allowDowngrade)
        {
            // The record stays the newer version's: its data is still the newer version's, so going back to that
            // version runs no upgrade again.
            info($"Data of version {recorded}; this is {current}, an older version the app allows (spar.AllowDowngrade()).");
            return new AppUpgrade(file, recorded, current, hook, record: false, refusal: null, info, warn);
        }

        var refusal = new StartupProblem(
            StartupProblemKind.NewerData,
            "The app's data",
            recorded.ToString(),
            null,
            $"The app's data in {dataRoot} was last used by version {recorded}, newer than this version, {current}, which may not read it. Start version {recorded} or later.",
            null);
        return new AppUpgrade(file, recorded, current, hook, record: false, refusal, info, warn);
    }

    /// <summary>
    /// Once the services exist and before any window: the upgrade hook when <see cref="Due"/>, then the record. Returns
    /// the problem of a hook that failed (exit code 11), with nothing recorded; null when the start goes on.
    /// </summary>
    public StartupProblem? Complete(IServiceProvider services)
    {
        if (Due)
        {
            var (from, to) = (_recorded!, _current!);
            var clock = Stopwatch.StartNew();
            _info($"Upgrade from {from} to {to}: the app's upgrade hook runs.");
            try
            {
                // On the pool, so a hook's continuations never need the thread that waits for it.
                Task.Run(async () =>
                {
                    await using var scope = services.CreateAsyncScope();
                    await _hook!(from, to, scope.ServiceProvider);
                }).GetAwaiter().GetResult();
            }
            catch (Exception exception)
            {
                _warn($"Upgrade from {from} to {to} failed after {clock.ElapsedMilliseconds} ms: {exception}");
                return new StartupProblem(
                    StartupProblemKind.UpgradeFailed,
                    "The app's upgrade",
                    from.ToString(),
                    to.ToString(),
                    $"The upgrade of the app's data from version {from} to {to} failed: {exception.Message} The app did not start, and the next start runs the upgrade again.",
                    null);
            }

            _info($"Upgrade from {from} to {to} done in {clock.ElapsedMilliseconds} ms.");
        }

        if (_record)
        {
            Write(_file, _current!, _warn);
        }

        return null;
    }

    /// <summary>
    /// The app's services from <paramref name="build"/>, then <see cref="Complete"/>: a host's build on the pool. A
    /// failed upgrade disposes the services, so no singleton outlives it, and throws <see cref="StartupProblemException"/>.
    /// </summary>
    public SparRunningApp Build(Func<SparRunningApp> build)
    {
        var running = build();
        if (Complete(running.Services) is not { } problem)
        {
            return running;
        }

        try
        {
            running.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
        catch (Exception exception)
        {
            _warn($"The services of the failed upgrade did not dispose cleanly: {exception.Message}");
        }

        throw new StartupProblemException(problem);
    }

    /// <summary>
    /// When the upgrade is due, waits for the host's build so the hook ends before any window opens, and returns the
    /// problem of a hook that failed; null otherwise. Any other failure of the build is left in the task, where the
    /// host reports it as it reports every failed build.
    /// </summary>
    public StartupProblem? WaitWhenDue(Task<SparRunningApp> built)
    {
        if (!Due)
        {
            return null;
        }

        try
        {
            built.GetAwaiter().GetResult();
            return null;
        }
        catch (StartupProblemException failed)
        {
            return failed.Problem;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>The version in the record, or null without one; an unreadable record is set aside with a warning.</summary>
    internal static AppVersion? Read(string file, Action<string> warn)
    {
        byte[] bytes;
        try
        {
            if (!File.Exists(file))
            {
                return null;
            }

            bytes = File.ReadAllBytes(file);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            warn($"{file} cannot be read ({exception.Message}); the app starts as on new data.");
            return null;
        }

        if (Parse(bytes) is { } version)
        {
            return version;
        }

        SetAside(file, warn);
        return null;
    }

    /// <summary>Writes the record through a staged file, so a crash leaves the old one or the new one, never half.</summary>
    internal static void Write(string file, AppVersion version, Action<string> warn)
    {
        var staged = file + ".new";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            using (var stream = File.Create(staged))
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
            {
                writer.WriteStartObject();
                writer.WriteString("version", version.ToString());
                writer.WriteEndObject();
            }

            File.Move(staged, file, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            warn($"{file} cannot be written ({exception.Message}); the next start compares versions as on new data.");
        }
    }

    private static AppVersion? Parse(byte[] bytes)
    {
        try
        {
            var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { MaxDepth = 4 });
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            {
                return null;
            }

            AppVersion? version = null;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var isVersion = reader.ValueTextEquals("version"u8);
                reader.Read();
                if (isVersion && reader.TokenType == JsonTokenType.String && AppVersion.TryParse(reader.GetString(), out var read))
                {
                    version = read;
                }
                else
                {
                    reader.Skip();
                }
            }

            // The object is the whole file: anything after it (which Read reports by throwing) makes the record unreadable.
            return reader.TokenType == JsonTokenType.EndObject && !reader.Read() ? version : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void SetAside(string file, Action<string> warn)
    {
        var aside = $"{file}.unreadable-{DateTime.UtcNow:yyyyMMddHHmmss}";
        try
        {
            File.Move(file, aside, overwrite: true);
            warn($"{file} holds no version Spar can read; set aside as {Path.GetFileName(aside)}, and the app starts as on new data.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            warn($"{file} holds no version Spar can read and cannot be set aside ({exception.Message}); the app starts as on new data.");
        }
    }
}
