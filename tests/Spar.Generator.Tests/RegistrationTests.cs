namespace Spar.Generator.Tests;

/// <summary>
/// The link schemes and file types <c>Program.cs</c> declares, as the build reads them for the packages
/// (<c>docs/app-model.md</c> 3.24): SPAR113 at its location for a call the build cannot read where it sits, a lambda
/// in another shape, a value that is not a constant, a value the rules refuse and a duplicate; nothing for the
/// readable shapes.
/// </summary>
public sealed class RegistrationTests
{
    private const string Usings = """
        using System;
        using Spar;

        """;

    [Fact]
    public async Task Constant_schemes_and_types_directly_in_Create_are_fine()
    {
        const string source = Usings + """
            const string Recipe = ".sqlrecipe";
            var app = SparApplication.Create(args, spar =>
            {
                spar.DeepLinks(d => d.Scheme("sqltool").Scheme("sqltool-beta"));
                spar.Notifications();
                spar.FileTypes(f =>
                {
                    f.Add(Recipe, "SQL Server recipe", t => t.Default());
                    f.Add(".sql", "SQL script", t => t.MimeType("application/sql").Default());
                    f.Add(".sqlplan", "Query plan", null);
                    f.Add(description: "Report", extension: ".sqlreport");
                });
            });
            return app.Run();
            """;

        Assert.Empty(await GeneratorHarness.AnalyzeAsync(source));
    }

    [Fact]
    public async Task A_call_the_build_cannot_read_where_it_sits_is_SPAR113_at_its_name()
    {
        const string source = Usings + """
            var app = SparApplication.Create(args, spar =>
            {
                if (args.Length > 0)
                {
                    spar.DeepLinks(d => d.Scheme("sqltool"));
                    spar.Notifications();
                }

                Register(spar);
            });
            return app.Run();

            static void Register(SparBuilder spar) => spar.FileTypes(f => f.Add(".sqlrecipe", "SQL Server recipe"));
            """;

        Assert.Equal(["SPAR113: DeepLinks", "SPAR113: Notifications", "SPAR113: FileTypes"], await GeneratorHarness.AnalyzeAsync(source));
    }

    [Fact]
    public async Task A_value_that_is_not_a_constant_or_that_the_rules_refuse_is_SPAR113_at_the_argument()
    {
        const string source = Usings + """
            var scheme = args[0];
            var app = SparApplication.Create(args, spar =>
            {
                spar.DeepLinks(d => d.Scheme(scheme).Scheme("https").Scheme("ms-settings").Scheme("Tool").Scheme("x"));
                spar.FileTypes(f => f
                    .Add(".exe", "Program")
                    .Add(".SQL", "Script")
                    .Add(".tar.gz", "Archive")
                    .Add(".ok", " padded ")
                    .Add(".mime", "Typed", t => t.MimeType("Application/SQL")));
            });
            return app.Run();
            """;

        Assert.Equal(
        [
            "SPAR113: scheme",
            "SPAR113: \"https\"",
            "SPAR113: \"ms-settings\"",
            "SPAR113: \"Tool\"",
            "SPAR113: \"x\"",
            "SPAR113: \".exe\"",
            "SPAR113: \".SQL\"",
            "SPAR113: \".tar.gz\"",
            "SPAR113: \" padded \"",
            "SPAR113: \"Application/SQL\"",
        ], await GeneratorHarness.AnalyzeAsync(source));
    }

    [Fact]
    public async Task A_duplicate_is_SPAR113_at_its_second_declaration()
    {
        const string source = Usings + """
            var app = SparApplication.Create(args, spar =>
            {
                spar.DeepLinks(d => d.Scheme("sqltool"));
                spar.DeepLinks(d => d.Scheme("sqltool"));
                spar.FileTypes(f => f.Add(".sqlrecipe", "Recipe").Add(".sqlrecipe", "Recipe again"));
            });
            return app.Run();
            """;

        Assert.Equal(["SPAR113: \"sqltool\"", "SPAR113: \".sqlrecipe\""], await GeneratorHarness.AnalyzeAsync(source));
    }

    [Fact]
    public async Task An_options_lambda_in_another_shape_is_SPAR113()
    {
        const string source = Usings + """
            Action<DeepLinkOptions> links = d => d.Scheme("sqltool");
            var app = SparApplication.Create(args, spar =>
            {
                spar.DeepLinks(links);
                spar.FileTypes(f =>
                {
                    if (args.Length > 0)
                    {
                        f.Add(".sqlrecipe", "Recipe");
                    }
                });
                spar.FileTypes(f => f.Add(".sql", "Script", t => Console.WriteLine(t)));
            });
            return app.Run();
            """;

        var problems = await GeneratorHarness.AnalyzeAsync(source);

        Assert.Equal(3, problems.Count);
        Assert.All(problems, problem => Assert.StartsWith("SPAR113: ", problem, StringComparison.Ordinal));
        Assert.Equal("SPAR113: links", problems[0]);
    }
}
