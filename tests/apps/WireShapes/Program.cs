using Microsoft.Extensions.DependencyInjection;
using Spar;
using WireShapes;
using WireShapes.Library;

var app = SparApplication.Create(args, spar =>
{
    spar.Services.AddSingleton<Ledger>();
    spar.Services.AddSingleton<StreamMarks>();

    // Settings records (decision "M3b's decide-first questions", item 4), for the tests of the generated serializer.
    spar.Settings(new WireSettings("System", 50_000, Recent: [], Window: null));
    spar.Settings(new WireLayout(Width: 1000, Height: 700), s => s.Name("layout"));
    spar.Services.AddScoped<IRatesService, FixedRates>();

    // For runs of the executable (docs/evidence/m1b-startup.md): later launches' arguments on standard error, and,
    // when asked, the app's own start-up message instead of Spar's, so a run can check that Spar then shows none.
    spar.OnRelaunch((relaunch, services) =>
    {
        services.GetRequiredService<Launches>().Add($"relaunch {string.Join(" | ", relaunch.Arguments)}");
        Console.Error.WriteLine($"wireshapes: relaunch [{string.Join(" | ", relaunch.Arguments)}] in {relaunch.WorkingDirectory}");
    });

    // Links and files that open the app (docs/app-model.md 3.24), recorded for the test host's tests.
    spar.DeepLinks(d => d.Scheme("wireshapes"));
    spar.FileTypes(f => f.Add(".wire", "Wire shapes"));
    spar.Services.AddSingleton<Launches>();
    spar.OnOpen((request, services) => services.GetRequiredService<Launches>().Add(
        $"open {request.Link?.ToString() ?? string.Join(" | ", request.Files.Select(Path.GetFileName))} first={request.IsFirstLaunch}"));

    // Notifications (docs/app-model.md 3.26), which the test host records instead of showing, and their clicks.
    spar.Notifications();
    spar.OnNotification((click, services) => services.GetRequiredService<Launches>().Add(
        $"click {click.Id ?? "-"}/{click.Button ?? "-"} first={click.IsFirstLaunch}"));

    // The bare executable's own registration (docs/app-model.md 3.25), which the test host keeps in memory.
    spar.Registration(r => r.OnFirstStart());

    spar.OnStartupProblem(problem =>
    {
        if (Environment.GetEnvironmentVariable("WIRESHAPES_OWN_STARTUP_MESSAGE") != "1")
        {
            return false;
        }

        Console.Error.WriteLine($"wireshapes: own start-up message for {problem.Kind}, {problem.Component}, found {problem.Found ?? "none"}");
        return true;
    });
});
return app.Run();

namespace WireShapes
{
    public sealed record Item(string Name);

    /// <summary>The relaunches and opens the app received, in order.</summary>
    public sealed class Launches
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<string> _seen = new();

        public IReadOnlyList<string> Seen => [.. _seen];

        public void Add(string launch) => _seen.Enqueue(launch);
    }

    /// <summary>The other kinds of the wire-rules table; DateTime is left out, since its warning fails this build.</summary>
    public sealed record Kinds(
        byte B,
        sbyte Sb,
        short S,
        ushort Us,
        uint Ui,
        ulong Ul,
        float F,
        decimal M,
        char C,
        DateOnly Day,
        TimeOnly Time,
        TimeSpan Span,
        byte[] Data,
        byte[]? Maybe,
        IReadOnlyList<ulong?> Ids,
        decimal? Price,
        Priority Level);

    /// <summary>An enum travels as its member name.</summary>
    public enum Priority
    {
        Low,
        Normal,
        High,
    }

    /// <summary>Echoes the other kinds, so a test sees what their readers and writers do.</summary>
    [SparContract]
    public sealed class KindsService
    {
        [SparCommand]
        public Task<Kinds> EchoAsync(Kinds request) => Task.FromResult(request);

        /// <summary>A byte array is a scalar request: one base64 string.</summary>
        [SparCommand]
        public Task<int> LengthAsync(byte[] data) => Task.FromResult(data.Length);

        /// <summary>Parses a float, so a test can make the writer meet a value it must refuse.</summary>
        [SparCommand]
        public Task<float> SingleAsync(string text) => Task.FromResult(float.Parse(text, System.Globalization.CultureInfo.InvariantCulture));

        /// <summary>Casts an integer, so a test can make the writer meet a value that is no member.</summary>
        [SparCommand]
        public Task<Priority> PriorityAsync(int value) => Task.FromResult((Priority)value);
    }

    /// <summary>The app's implementation of the library's rates contract: two fixed rates.</summary>
    public sealed class FixedRates : IRatesService
    {
        public Task<Result<long, RateError>> RateAsync(string currency, CancellationToken cancellationToken) =>
            Task.FromResult<Result<long, RateError>>(currency switch
            {
                "EUR" => 100,
                "USD" => 92,
                _ => new RateError.Unknown(currency),
            });
    }

    public sealed record Shapes(
        string Text,
        string? Note,
        bool Flag,
        int Count,
        long Big,
        double Ratio,
        Guid Key,
        DateTimeOffset At,
        int? Maybe,
        IReadOnlyList<string> Tags,
        IReadOnlyList<string?> Cells,
        Item[] Items,
        Shapes? Parent);

    public closed record EchoError
    {
        public sealed record Refused(string Reason) : EchoError;

        public sealed record Empty : EchoError;
    }

    /// <summary>Echoes what it gets, so a test sees exactly what the serializers read and write.</summary>
    [SparContract]
    public sealed class EchoService
    {
        [SparCommand]
        public Task<Shapes> ShapesAsync(Shapes request) => Task.FromResult(request);

        [SparCommand]
        public Task<Result<Item, EchoError>> CheckAsync(Item request) => Task.FromResult<Result<Item, EchoError>>(request.Name switch
        {
            "" => new EchoError.Empty(),
            "no" => new EchoError.Refused("said no"),
            _ => request,
        });

        [SparCommand]
        public Task<double> RatioAsync(Item request) => Task.FromResult(double.Parse(request.Name, System.Globalization.CultureInfo.InvariantCulture));

        [SparCommand]
        public Task<long> BigAsync(Item request) => Task.FromResult(long.Parse(request.Name, System.Globalization.CultureInfo.InvariantCulture));

        /// <summary>Waits until the call is cancelled, so a test can abort a call that is running.</summary>
        [SparCommand]
        public async Task<Item> WaitAsync(Item request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return request;
        }
    }
}
