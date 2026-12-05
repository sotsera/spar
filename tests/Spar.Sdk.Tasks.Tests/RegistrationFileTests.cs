using Microsoft.Build.Framework;
using Spar.Generator;
using Spar.Sdk.Tasks.Packages;

namespace Spar.Sdk.Tasks.Tests;

/// <summary>
/// The link schemes and file types the client step reads from <c>Program.cs</c> and hands to the package steps
/// (<c>docs/app-model.md</c> 3.24): read in order, their file written and read back unchanged, a missing or foreign
/// file refused with the package's code, and the MIME types Linux lists for them.
/// </summary>
public sealed class RegistrationFileTests : IDisposable
{
    private static readonly RegistrationFacts Declared = new(
        ["sqltool", "sqltool-beta"],
        [
            new FileTypeRead(".sqlrecipe", "SQL Server [recipe]", IsDefault: true, MimeType: null),
            new FileTypeRead(".sql", "SQL script", IsDefault: false, MimeType: "application/sql"),
        ]);

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("spar-registration Äpp-");

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public void The_client_step_reads_the_schemes_and_types_in_the_order_declared()
    {
        var read = ClientHarness.ReadApp("""
            using Spar;

            var app = SparApplication.Create(args, spar =>
            {
                spar.FileTypes(f => f.Add(".sqlrecipe", "SQL Server recipe", t => t.Default()).Add(".sql", "SQL script", t => t.MimeType("application/sql")));
                spar.DeepLinks(d => d.Scheme("sqltool"));
                spar.Notifications();
            });
            return app.Run();
            """);

        Assert.Empty(read.Problems);
        Assert.True(read.Registration!.Notifications);
        Assert.Equal(["sqltool"], read.Registration.Schemes);
        Assert.Equal(
            [new FileTypeRead(".sqlrecipe", "SQL Server recipe", true, null), new FileTypeRead(".sql", "SQL script", false, "application/sql")],
            read.Registration.FileTypes);
    }

    [Fact]
    public void A_refused_value_stops_the_client_step_with_SPAR113()
    {
        var read = ClientHarness.ReadApp("""
            using Spar;

            var app = SparApplication.Create(args, spar => spar.DeepLinks(d => d.Scheme("http")));
            return app.Run();
            """);

        Assert.Equal(["SPAR113"], read.Problems.Select(p => p.Id));
    }

    [Fact]
    public void The_file_holds_a_line_per_scheme_and_type_and_reads_back_the_same()
    {
        var text = Declared.Write();

        Assert.Equal(
            "scheme\tsqltool\nscheme\tsqltool-beta\n" +
            "type\t.sqlrecipe\tdefault\t-\tSQL Server [recipe]\ntype\t.sql\topen-with\tapplication/sql\tSQL script\n",
            text);
        var back = RegistrationFacts.Parse(text)!;
        Assert.Equal(Declared.Schemes, back.Schemes);
        Assert.Equal(Declared.FileTypes, back.FileTypes);
        Assert.False(back.Notifications);
        Assert.Equal("", RegistrationFacts.None.Write());
        Assert.True(RegistrationFacts.Parse("")!.IsEmpty);
    }

    [Fact]
    public void Notifications_are_a_line_of_their_own_and_alone_make_the_facts_not_empty()
    {
        var notifications = RegistrationFacts.None with { Notifications = true };

        Assert.False(notifications.IsEmpty);
        Assert.Equal("notifications\n", notifications.Write());
        Assert.Equal("notifications\nscheme\tsqltool\nscheme\tsqltool-beta\n", (Declared with { Notifications = true, FileTypes = [] }).Write());
        Assert.True(RegistrationFacts.Parse("notifications\n")!.Notifications);
        Assert.Null(RegistrationFacts.Parse("notifications\tyes\n"));
    }

    [Theory]
    [InlineData("scheme\n")]
    [InlineData("type\t.a\tmaybe\t-\tA\n")]
    [InlineData("tray\tassets/tray.png\n")]
    public void A_line_the_step_does_not_write_is_refused(string text) =>
        Assert.Null(RegistrationFacts.Parse(text));

    [Fact]
    public void A_package_step_refuses_a_missing_or_foreign_file_with_its_code_and_takes_none_without_one()
    {
        var engine = new RecordingEngine();
        var log = new Microsoft.Build.Utilities.TaskLoggingHelper(engine, "Test");
        var foreign = Path.Combine(_folder.FullName, "foreign.txt");
        File.WriteAllText(foreign, "something else\n");

        var none = RegistrationFacts.Load(TaskEnvironment.Fallback, "", log, "SPAR147");
        var missing = RegistrationFacts.Load(TaskEnvironment.Fallback, Path.Combine(_folder.FullName, "missing.txt"), log, "SPAR147");
        var unreadable = RegistrationFacts.Load(TaskEnvironment.Fallback, foreign, log, "SPAR147");

        Assert.True(none!.IsEmpty);
        Assert.Null(missing);
        Assert.Null(unreadable);
        Assert.Equal(["SPAR147", "SPAR147"], engine.Errors.Select(e => e.Code));
        Assert.Contains("build the app before packaging it", engine.Errors[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Linux_lists_a_scheme_handler_per_scheme_and_a_MIME_type_per_file_type()
    {
        var types = Declared.PackageTypes("com.example.SqlTool");

        Assert.Equal(
            ["x-scheme-handler/sqltool", "x-scheme-handler/sqltool-beta", "application/x-com.example.sqltool-sqlrecipe", "application/sql"],
            LinuxRegistration.DesktopMimeTypes("com.example.SqlTool", Declared));
        Assert.Equal([true, false], types.Select(type => type.DefinesMimeType));
    }

    /// <summary>A file the package steps read, holding <see cref="Declared"/>.</summary>
    internal static string WriteDeclared(string folder)
    {
        var path = Path.Combine(folder, "spar-registration.txt");
        File.WriteAllText(path, Declared.Write());
        return path;
    }
}
