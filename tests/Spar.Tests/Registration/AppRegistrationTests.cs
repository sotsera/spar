using Microsoft.Extensions.Logging.Abstractions;
using Spar.Registration;

namespace Spar.Tests.Registration;

/// <summary>
/// The bare executable's own registration (<c>docs/app-model.md</c> 3.25) against a store in memory: nothing without
/// <c>spar.Registration(…)</c>; the first start registers with <c>OnFirstStart()</c>, a later start after a removal does
/// not; a moved executable or a changed declaration is written again; an installer's registration and a run that cannot
/// register are left alone; <c>--spar-unregister</c> removes it.
/// </summary>
public sealed class AppRegistrationTests : IDisposable
{
    private const string Executable = @"C:\Tools\SqlTool.exe";

    private readonly string _dataRoot = Directory.CreateTempSubdirectory("spar-registration-").FullName;

    public void Dispose() => Directory.Delete(_dataRoot, recursive: true);

    [Fact]
    public async Task Without_the_opt_in_nothing_is_written_and_registering_throws()
    {
        var store = new MemoryRegistrationStore();
        var registration = Create(store, options: null);

        await registration.StartAsync();

        Assert.Equal(AppRegistrationState.Unavailable, registration.State);
        Assert.Null(store.Written);
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => registration.RegisterAsync(TestContext.Current.CancellationToken));
        Assert.Contains("spar.Registration", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_first_start_registers_and_a_start_after_a_removal_does_not()
    {
        var store = new MemoryRegistrationStore();
        var first = Create(store, Options(onFirstStart: true));
        Assert.Equal(AppRegistrationState.NotRegistered, first.State);

        await first.StartAsync();
        Assert.Equal(AppRegistrationState.Registered, first.State);
        Assert.Equal(Executable, store.Written!.Executable);

        await first.RemoveAsync(TestContext.Current.CancellationToken);
        Assert.Equal(AppRegistrationState.NotRegistered, first.State);

        var later = Create(store, Options(onFirstStart: true));
        await later.StartAsync();
        Assert.Equal(AppRegistrationState.NotRegistered, later.State);

        // The user's own choice still registers it.
        await later.RegisterAsync(TestContext.Current.CancellationToken);
        Assert.Equal(AppRegistrationState.Registered, later.State);
    }

    [Fact]
    public async Task Without_OnFirstStart_only_the_app_registers_it()
    {
        var store = new MemoryRegistrationStore();
        var registration = Create(store, Options(onFirstStart: false));

        await registration.StartAsync();
        Assert.Equal(AppRegistrationState.NotRegistered, registration.State);

        await registration.RegisterAsync(TestContext.Current.CancellationToken);
        Assert.Equal(AppRegistrationState.Registered, registration.State);
        Assert.Equal(1, store.Writes);
    }

    [Fact]
    public async Task A_moved_executable_or_a_new_declaration_is_written_again_and_an_unchanged_one_is_not()
    {
        var store = new MemoryRegistrationStore();
        await Create(store, Options(onFirstStart: false)).RegisterAsync(TestContext.Current.CancellationToken);

        await Create(store, Options(onFirstStart: false)).StartAsync();
        Assert.Equal(1, store.Writes);

        await Create(store, Options(onFirstStart: false), executable: @"D:\Portable\SqlTool.exe").StartAsync();
        Assert.Equal((2, @"D:\Portable\SqlTool.exe"), (store.Writes, store.Written!.Executable));

        await Create(store, Options(onFirstStart: false), executable: @"D:\Portable\SqlTool.exe", schemes: ["sqltool", "sqltool-beta"]).StartAsync();
        Assert.Equal(3, store.Writes);
        Assert.Equal(["sqltool", "sqltool-beta"], store.Written!.Setup.Schemes);
    }

    [Fact]
    public async Task An_installers_registration_is_left_alone()
    {
        var store = new MemoryRegistrationStore { Installer = "MSI" };
        var registration = Create(store, Options(onFirstStart: true));

        await registration.StartAsync();

        Assert.Equal(AppRegistrationState.Installed, registration.State);
        Assert.Null(store.Written);
        await Assert.ThrowsAsync<InvalidOperationException>(() => registration.RemoveAsync(TestContext.Current.CancellationToken));
        Assert.Equal(0, Unregistration.Run(store, _ => { }, _ => { }));
    }

    [Fact]
    public async Task A_run_that_cannot_register_leaves_everything_and_unregistering_fails()
    {
        var store = new UnavailableRegistrationStore("LOCALAPPDATA is not the user's own folder");
        var registration = Create(store, Options(onFirstStart: true));

        await registration.StartAsync();

        Assert.Equal(AppRegistrationState.Unavailable, registration.State);
        Assert.False(File.Exists(Path.Combine(_dataRoot, AppRegistration.FirstStartFile)));
        var warnings = new List<string>();
        Assert.Equal(Unregistration.FailedExitCode, Unregistration.Run(store, _ => { }, warnings.Add));
        Assert.Contains("LOCALAPPDATA", Assert.Single(warnings), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Spar_unregister_removes_the_registration_alone_on_the_command_line()
    {
        var store = new MemoryRegistrationStore();
        await Create(store, Options(onFirstStart: true)).StartAsync();
        var lines = new List<string>();

        Assert.True(Unregistration.IsRequested(["--spar-unregister"]));
        Assert.False(Unregistration.IsRequested(["--spar-unregister", "--other"]));
        Assert.False(Unregistration.IsRequested(["--other", "--spar-unregister"]));
        Assert.Equal(0, Unregistration.Run(store, lines.Add, lines.Add));
        Assert.Equal(0, Unregistration.Run(store, lines.Add, lines.Add));

        Assert.Null(store.Written);
        Assert.Equal(["--spar-unregister: the app's registration was removed.", "--spar-unregister: the app was not registered."], lines);
    }

    [Fact]
    public void The_fingerprint_follows_what_is_written()
    {
        var setup = Setup(Options(onFirstStart: true), ["sqltool"]);
        var entry = setup with { Options = Options(onFirstStart: true, entry: true) };

        Assert.Equal(setup.Plan(Executable).Fingerprint, setup.Plan(Executable).Fingerprint);
        Assert.NotEqual(setup.Plan(Executable).Fingerprint, setup.Plan(@"C:\Other\SqlTool.exe").Fingerprint);
        Assert.NotEqual(setup.Plan(Executable).Fingerprint, entry.Plan(Executable).Fingerprint);
        Assert.NotEqual(setup.Plan(Executable).Fingerprint, (setup with { Version = "2.0.0" }).Plan(Executable).Fingerprint);
    }

    private static RegistrationOptions Options(bool onFirstStart, bool entry = false)
    {
        var options = new RegistrationOptions();
        if (onFirstStart)
        {
            options.OnFirstStart();
        }

        if (entry)
        {
            options.InstalledAppsEntry();
        }

        return options;
    }

    private static RegistrationSetup Setup(RegistrationOptions? options, IReadOnlyList<string>? schemes = null) => new(
        options,
        "com.example.SqlTool",
        "SQL Tool",
        "Example Ltd",
        "1.0.0",
        schemes ?? ["sqltool"],
        [new FileTypeDeclaration(".sqlrecipe", "SQL Server recipe", IsDefault: true, MimeType: null)]);

    private AppRegistration Create(IRegistrationStore store, RegistrationOptions? options, string executable = Executable, IReadOnlyList<string>? schemes = null) =>
        new(Setup(options, schemes), store, _dataRoot, executable, NullLogger.Instance);
}
