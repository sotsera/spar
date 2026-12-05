using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Spar.Runtime;

namespace Spar.Registration;

/// <summary>
/// What the bare executable's registration would write (<c>docs/app-model.md</c> 3.25), from what <c>Program.cs</c>
/// declared: null <see cref="Options"/> when the app does not opt in. Registered as a singleton by the builder.
/// </summary>
internal sealed record RegistrationSetup(
    RegistrationOptions? Options,
    string AppId,
    string Name,
    string? Company,
    string Version,
    IReadOnlyList<string> Schemes,
    IReadOnlyList<FileTypeDeclaration> FileTypes)
{
    /// <summary>The setup of an app, its name, publisher and version read from the app's assembly.</summary>
    public static RegistrationSetup For(SparBuilder builder, SparCatalog catalog)
    {
        var assembly = catalog.AppAssembly;
        var assemblyName = assembly?.GetName().Name;
        var name = assembly?.GetCustomAttribute<AssemblyProductAttribute>()?.Product is { Length: > 0 } product ? product : assemblyName ?? builder.AppId;

        // The SDK gives Company the assembly's name when the project sets none: that is no publisher.
        var company = assembly?.GetCustomAttribute<AssemblyCompanyAttribute>()?.Company;
        if (string.IsNullOrWhiteSpace(company) || company == assemblyName)
        {
            company = null;
        }

        var version = catalog.AppVersion ?? assembly?.GetName().Version?.ToString() ?? "";
        var metadata = version.IndexOf('+', StringComparison.Ordinal);
        return new RegistrationSetup(
            builder.RegistrationChoice,
            builder.AppId,
            name,
            company,
            metadata < 0 ? version : version[..metadata],
            builder.DeepLinkOptions.Schemes,
            builder.FileTypesOptions.Types);
    }

    /// <summary>The plan for the executable at <paramref name="executable"/>.</summary>
    public RegistrationPlan Plan(string executable) => new(this, executable, Options?.HasInstalledAppsEntry ?? false);
}

/// <summary>
/// What one registration writes: the setup, the executable it starts, and whether Windows' installed apps list it. Its
/// <see cref="Fingerprint"/> changes with anything written, so a moved executable or a new declaration is written again.
/// </summary>
internal sealed record RegistrationPlan(RegistrationSetup Setup, string Executable, bool InstalledAppsEntry)
{
    /// <summary>
    /// The version of what Spar writes: a change to it registers every app again on its next start. 2: the Linux desktop
    /// file names the app's icon, which the registration writes into the user's icon theme.
    /// </summary>
    private const int Layout = 2;

    public string Fingerprint
    {
        get
        {
            var text = new StringBuilder();
            text.Append("layout=").Append(Layout).Append('\n');
            text.Append("executable=").Append(Executable).Append('\n');
            text.Append("name=").Append(Setup.Name).Append('\n');
            text.Append("company=").Append(Setup.Company).Append('\n');
            text.Append("version=").Append(Setup.Version).Append('\n');
            text.Append("entry=").Append(InstalledAppsEntry).Append('\n');
            foreach (var scheme in Setup.Schemes)
            {
                text.Append("scheme=").Append(scheme).Append('\n');
            }

            foreach (var type in Setup.FileTypes)
            {
                text.Append("type=").Append(type.Extension).Append('|').Append(type.Description).Append('|')
                    .Append(type.IsDefault).Append('|').Append(type.MimeType).Append('\n');
            }

            return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
        }
    }
}
