namespace Spar.Tests.Registration;

/// <summary>
/// The link schemes and file types <c>Program.cs</c> declares (<c>docs/app-model.md</c> 3.24), as the running app
/// records them: in the order declared, with "Open with" unless a type asks to be the default; a value the rules refuse,
/// and a duplicate, throw at once with the same rule the build's SPAR113 reports.
/// </summary>
public sealed class RegistrationOptionsTests
{
    [Fact]
    public void Schemes_and_types_are_recorded_in_the_order_declared()
    {
        var builder = SparBuilderFactory();

        builder
            .DeepLinks(d => d.Scheme("sqltool").Scheme("sql-tool.beta+1"))
            .FileTypes(f => f
                .Add(".sqlrecipe", "SQL Server recipe", t => t.Default())
                .Add(".sql", "SQL script", t => t.MimeType("application/sql"))
                .Add(".ps1", "PowerShell script"));

        Assert.Equal(["sqltool", "sql-tool.beta+1"], builder.DeepLinkOptions.Schemes);
        Assert.Equal(
        [
            new FileTypeDeclaration(".sqlrecipe", "SQL Server recipe", IsDefault: true, MimeType: null),
            new FileTypeDeclaration(".sql", "SQL script", IsDefault: false, MimeType: "application/sql"),
            new FileTypeDeclaration(".ps1", "PowerShell script", IsDefault: false, MimeType: null),
        ], builder.FileTypesOptions.Types);
    }

    [Theory]
    [InlineData("x", "is not a link scheme")]
    [InlineData("Tool", "is not a link scheme")]
    [InlineData("1tool", "is not a link scheme")]
    [InlineData("sql_tool", "is not a link scheme")]
    [InlineData("sqltool:", "is not a link scheme")]
    [InlineData("https", "the system or the browser owns")]
    [InlineData("ms-settings", "the system or the browser owns")]
    [InlineData("microsoft-edge", "the system or the browser owns")]
    [InlineData("spar", "the system or the browser owns")]
    public void A_scheme_the_rules_refuse_throws_with_the_rule(string scheme, string reason)
    {
        var options = SparBuilderFactory().DeepLinkOptions;

        var error = Assert.Throws<ArgumentException>(() => options.Scheme(scheme));

        Assert.Equal("scheme", error.ParamName);
        Assert.Contains(reason, error.Message, StringComparison.Ordinal);
        Assert.Empty(options.Schemes);
    }

    [Theory]
    [InlineData("sqlrecipe", "is not a file type")]
    [InlineData(".SQL", "is not a file type")]
    [InlineData(".tar.gz", "is not a file type")]
    [InlineData(".", "is not a file type")]
    [InlineData(".exe", "the system runs itself")]
    [InlineData(".lnk", "the system runs itself")]
    [InlineData(".desktop", "the system runs itself")]
    public void An_extension_the_rules_refuse_throws_with_the_rule(string extension, string reason)
    {
        var options = SparBuilderFactory().FileTypesOptions;

        var error = Assert.Throws<ArgumentException>(() => options.Add(extension, "A type"));

        Assert.Equal("extension", error.ParamName);
        Assert.Contains(reason, error.Message, StringComparison.Ordinal);
        Assert.Empty(options.Types);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" padded")]
    [InlineData("two\nlines")]
    [InlineData("tab\there")]
    public void A_description_that_is_not_one_trimmed_line_throws(string description)
    {
        var options = SparBuilderFactory().FileTypesOptions;

        var error = Assert.Throws<ArgumentException>(() => options.Add(".sqlrecipe", description));

        Assert.Equal("description", error.ParamName);
    }

    [Theory]
    [InlineData("application")]
    [InlineData("Application/SQL")]
    [InlineData("application/")]
    [InlineData("/sql")]
    [InlineData("application/sql; charset=utf-8")]
    public void A_MIME_type_the_rules_refuse_throws(string mimeType)
    {
        var options = SparBuilderFactory().FileTypesOptions;

        var error = Assert.Throws<ArgumentException>(() => options.Add(".sql", "SQL script", t => t.MimeType(mimeType)));

        Assert.Equal("mimeType", error.ParamName);
        Assert.Empty(options.Types);
    }

    [Fact]
    public void A_scheme_or_type_declared_twice_throws_and_names_it()
    {
        var builder = SparBuilderFactory();
        builder.DeepLinks(d => d.Scheme("sqltool"));
        builder.FileTypes(f => f.Add(".sqlrecipe", "Recipe"));

        var scheme = Assert.Throws<ArgumentException>(() => builder.DeepLinks(d => d.Scheme("sqltool")));
        var type = Assert.Throws<ArgumentException>(() => builder.FileTypes(f => f.Add(".sqlrecipe", "Recipe again")));

        Assert.Contains("'sqltool' is declared twice", scheme.Message, StringComparison.Ordinal);
        Assert.Contains("'.sqlrecipe' is declared twice", type.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_default_MIME_type_names_the_app_and_the_extension_in_lower_case() =>
        Assert.Equal(
            "application/x-com.example.sqltool-sqlrecipe",
            RegistrationRules.DefaultMimeType("com.Example.SqlTool", ".sqlrecipe"));

    private static SparBuilder SparBuilderFactory() => new([]);
}
