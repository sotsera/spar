using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Spar.Generator;

/// <summary>The tray icon's path as the build read it, null when the app declares none, and the problems found.</summary>
internal sealed record TrayIconRead(string? Path, IReadOnlyList<Diagnostic> Problems);

/// <summary>
/// Reads the tray icon <c>Program.cs</c> names (<c>spar.Tray(t =&gt; t.Icon("assets/tray.png"))</c>, decision "M3e's
/// decide-first questions", item 8) without running code, for the build to embed the file: every
/// <c>TrayOptions.Icon</c> call of the app, wherever it sits, since an app may declare its tray only in some runs; its
/// path a constant, and the same in every call (SPAR109). Whether the file exists is the build's check.
/// </summary>
internal static class TrayIconAnalysis
{
    public static TrayIconRead Find(Compilation compilation, CancellationToken cancellationToken)
    {
        if (!PageSecurityAnalysis.IsApp(compilation, cancellationToken))
        {
            return new TrayIconRead(null, []);
        }

        string? path = null;
        var problems = new List<Diagnostic>();
        foreach (var tree in compilation.SyntaxTrees)
        {
            var model = compilation.GetSemanticModel(tree);
            foreach (var invocation in tree.GetRoot(cancellationToken).DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                if (Problem(invocation, model, cancellationToken, ref path) is { } problem)
                {
                    problems.Add(problem);
                }
            }
        }

        return new TrayIconRead(path, problems);
    }

    /// <summary>
    /// The problem of one <c>Icon</c> call, or null: the analyzer reports each as you type. <paramref name="path"/>
    /// keeps the first path read, which later calls must repeat.
    /// </summary>
    public static Diagnostic? Problem(InvocationExpressionSyntax invocation, SemanticModel model, CancellationToken cancellationToken, ref string? path)
    {
        if (!IsIconCall(invocation, model, cancellationToken))
        {
            return null;
        }

        var argument = invocation.ArgumentList.Arguments[0];
        if (model.GetConstantValue(argument.Expression, cancellationToken) is not { HasValue: true, Value: string text })
        {
            return Diagnostic.Create(Descriptors.TrayIcon, argument.GetLocation(),
                $"'{argument.Expression}' is not a constant: write the icon's path in the project itself, such as \"assets/tray.png\", or a const string");
        }

        if (path is not null && path != text)
        {
            return Diagnostic.Create(Descriptors.TrayIcon, argument.GetLocation(),
                $"The tray's icon is \"{path}\" elsewhere in the app: an app has one icon, so every Icon(…) call names the same file");
        }

        path = text;
        return null;
    }

    private static bool IsIconCall(InvocationExpressionSyntax call, SemanticModel model, CancellationToken cancellationToken) =>
        call.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Icon" }
        && call.ArgumentList.Arguments.Count == 1
        && PageSecurityAnalysis.MethodOf(call, model, cancellationToken) is { } method
        && method.ContainingType.ToDisplayString() == "Spar.TrayOptions";
}
