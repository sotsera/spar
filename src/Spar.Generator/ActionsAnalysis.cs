using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Spar.Generator;

/// <summary>A C# action as the build read it: its id, its label and its shortcut per OS (null where it has none).</summary>
internal sealed record BackendActionName(string Id, string Label, string? Windows, string? Linux, string? Default);

/// <summary>What one <c>Create</c> call declares as C# actions, in order, and the located problems found reading it.</summary>
internal sealed record ActionsRead(IReadOnlyList<BackendActionName> Actions, IReadOnlyList<Diagnostic> Problems);

/// <summary>
/// Reads the C# actions <c>Program.cs</c> declares (<c>spar.Action&lt;TService&gt;(id, label, run, shortcut)</c>,
/// decision "M3e's decide-first questions", item 4) without running code, for the client step's
/// <c>@spar/app/actions</c> and the analyzer (SPAR108): each call a statement of its own directly in the
/// <c>SparApplication.Create</c> configuration, its id, label and shortcut constants. The shortcut is a string, the same
/// on every OS, or <c>new Shortcut(Windows: …, Linux: …, Default: …)</c> with constant arguments. The runtime's own
/// checks (a duplicate id) stay the start's.
/// </summary>
internal static class ActionsAnalysis
{
    /// <summary>The first <c>Create</c> call's actions in the compilation's sources; null when there is none.</summary>
    public static ActionsRead? Find(Compilation compilation, CancellationToken cancellationToken)
    {
        foreach (var tree in compilation.SyntaxTrees)
        {
            var model = compilation.GetSemanticModel(tree);
            foreach (var invocation in tree.GetRoot(cancellationToken).DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                if (PageSecurityAnalysis.IsCreate(invocation, model, cancellationToken))
                {
                    return Read(invocation, model, cancellationToken);
                }
            }
        }

        return null;
    }

    /// <summary>The actions one <c>Create</c> call's configuration declares; a value the build cannot read is reported.</summary>
    public static ActionsRead Read(InvocationExpressionSyntax create, SemanticModel model, CancellationToken cancellationToken)
    {
        var actions = new List<BackendActionName>();
        var problems = new List<Diagnostic>();
        if (create.ArgumentList.Arguments.Count != 2
            || create.ArgumentList.Arguments[1].Expression is not LambdaExpressionSyntax lambda
            || PageSecurityAnalysis.Parameter(lambda) is not { } spar)
        {
            return new ActionsRead(actions, problems);
        }

        foreach (var statement in PageSecurityAnalysis.TopLevel(lambda))
        {
            foreach (var call in PageSecurityAnalysis.Chain(statement, spar))
            {
                if (IsActionCall(call, model, cancellationToken)
                    && ActionOf(call, model, cancellationToken, problems) is { } action
                    && !actions.Any(other => other.Id == action.Id))
                {
                    actions.Add(action);
                }
            }
        }

        return new ActionsRead(actions, problems);
    }

    /// <summary>SPAR108 for an action's call that is not directly in the <c>Create</c> configuration.</summary>
    public static Diagnostic? MisplacedCall(InvocationExpressionSyntax invocation, SemanticModel model, CancellationToken cancellationToken)
    {
        if (!IsActionCall(invocation, model, cancellationToken) || PageSecurityAnalysis.IsDirectlyInCreate(invocation, model, cancellationToken))
        {
            return null;
        }

        var access = (MemberAccessExpressionSyntax)invocation.Expression;
        return Diagnostic.Create(Descriptors.BackendActions, access.Name.GetLocation(),
            "This spar.Action(…) call is not where the build reads it: write it as a statement of its own directly in the SparApplication.Create configuration, on its builder parameter; not inside a condition, a loop, a helper method or another lambda");
    }

    /// <summary>A <c>SparBuilder.Action&lt;TService&gt;(…)</c> call.</summary>
    private static bool IsActionCall(InvocationExpressionSyntax call, SemanticModel model, CancellationToken cancellationToken) =>
        call.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Action" }
        && PageSecurityAnalysis.MethodOf(call, model, cancellationToken) is { } method
        && method.ContainingType.ToDisplayString() == "Spar.SparBuilder";

    private static BackendActionName? ActionOf(InvocationExpressionSyntax call, SemanticModel model, CancellationToken cancellationToken, List<Diagnostic> problems)
    {
        if (model.GetOperation(call, cancellationToken) is not IInvocationOperation operation)
        {
            return null;
        }

        string? id = null;
        string? label = null;
        (string? Windows, string? Linux, string? Default) shortcut = default;
        var readable = true;
        foreach (var argument in operation.Arguments)
        {
            switch (argument.Parameter?.Name)
            {
                case "id":
                    id = Text(argument, "the action's id itself, such as \"pauseMonitoring\", or a const string", problems);
                    readable &= id is not null;
                    break;
                case "label":
                    label = Text(argument, "the label itself, such as \"Pause monitoring\", or a const string", problems);
                    readable &= label is not null;
                    break;
                case "shortcut":
                    readable &= TryShortcut(argument, problems, out shortcut);
                    break;
            }
        }

        if (!readable || id is null || label is null)
        {
            return null;
        }

        if (!IsId(id))
        {
            var place = operation.Arguments.First(argument => argument.Parameter?.Name == "id").Syntax.GetLocation();
            problems.Add(Diagnostic.Create(Descriptors.BackendActions, place,
                $"'{id}' is not an action's id: camelCase ASCII letters and digits, starting with a lower-case letter, at most 64 characters"));
            return null;
        }

        return new BackendActionName(id, label, shortcut.Windows, shortcut.Linux, shortcut.Default);
    }

    /// <summary>The argument's constant string; a problem at its place when it is not one.</summary>
    private static string? Text(IArgumentOperation argument, string fix, List<Diagnostic> problems)
    {
        if (argument.Value.ConstantValue is { HasValue: true, Value: string text })
        {
            return text;
        }

        problems.Add(Diagnostic.Create(Descriptors.BackendActions, argument.Syntax.GetLocation(),
            $"'{argument.Syntax}' is not a constant: write {fix}"));
        return null;
    }

    /// <summary>
    /// The shortcut: left out or null, a constant string (an implicit conversion), or <c>new Shortcut(…)</c> whose
    /// arguments are constants or left out.
    /// </summary>
    private static bool TryShortcut(IArgumentOperation argument, List<Diagnostic> problems, out (string? Windows, string? Linux, string? Default) shortcut)
    {
        shortcut = default;
        var value = argument.Value;
        while (value is IConversionOperation { Operand: var operand } conversion && conversion.OperatorMethod is null)
        {
            value = operand;
        }

        if (argument.ArgumentKind == ArgumentKind.DefaultValue || value.ConstantValue is { HasValue: true, Value: null })
        {
            return true;
        }

        if (value is IConversionOperation { Operand.ConstantValue: { HasValue: true, Value: string text } })
        {
            shortcut = (null, null, text);
            return true;
        }

        if (value is IObjectCreationOperation creation && creation.Type?.ToDisplayString() == "Spar.Shortcut")
        {
            var read = true;
            foreach (var part in creation.Arguments)
            {
                if (part.ArgumentKind == ArgumentKind.DefaultValue || part.Value.ConstantValue is { HasValue: true, Value: null })
                {
                    continue;
                }

                if (part.Value.ConstantValue is not { HasValue: true, Value: string key })
                {
                    problems.Add(Diagnostic.Create(Descriptors.BackendActions, part.Syntax.GetLocation(),
                        $"'{part.Syntax}' is not a constant: write the shortcut itself, such as \"Ctrl+Shift+Z\", or a const string"));
                    read = false;
                    continue;
                }

                switch (part.Parameter?.Name)
                {
                    case "Windows":
                        shortcut.Windows = key;
                        break;
                    case "Linux":
                        shortcut.Linux = key;
                        break;
                    default:
                        shortcut.Default = key;
                        break;
                }
            }

            return read;
        }

        problems.Add(Diagnostic.Create(Descriptors.BackendActions, argument.Syntax.GetLocation(),
            $"'{argument.Syntax}' is not a shortcut the build can read: write a string such as \"Ctrl+Shift+P\", or new Shortcut(Windows: \"Ctrl+Y\", Linux: \"Ctrl+Shift+Z\") with constants"));
        return false;
    }

    private static bool IsId(string id) =>
        id.Length is > 0 and <= 64 && id[0] is >= 'a' and <= 'z' && id.All(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9');
}
