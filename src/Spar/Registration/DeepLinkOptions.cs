namespace Spar;

/// <summary>
/// The link schemes that open the app (<c>docs/app-model.md</c> 3.24), declared in <c>Program.cs</c> with
/// <c>spar.DeepLinks(d =&gt; d.Scheme("sqltool"))</c>. The build reads them for every package, so each is a constant.
/// </summary>
public sealed class DeepLinkOptions
{
    private readonly List<string> _schemes = [];

    internal DeepLinkOptions()
    {
    }

    /// <summary>The declared schemes, in the order declared.</summary>
    internal IReadOnlyList<string> Schemes => _schemes;

    /// <summary>
    /// A scheme whose links open the app, without the ':': lower-case ASCII, a letter then letters, digits, '+', '-'
    /// or '.', 2 to 63 characters. Schemes the system or the browser owns (<c>http</c>, <c>file</c>, <c>mailto</c>,
    /// <c>ms-…</c> and others) are refused. Any web page can open a link with it, so what a link asks for is the app's
    /// to check.
    /// </summary>
    public DeepLinkOptions Scheme(string scheme)
    {
        ArgumentNullException.ThrowIfNull(scheme);
        if (RegistrationRules.SchemeProblem(scheme) is { } problem)
        {
            throw new ArgumentException(problem + ".", nameof(scheme));
        }

        if (_schemes.Contains(scheme))
        {
            throw new ArgumentException($"The scheme '{scheme}' is declared twice.", nameof(scheme));
        }

        _schemes.Add(scheme);
        return this;
    }
}
