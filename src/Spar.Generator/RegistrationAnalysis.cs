using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Spar.Generator;

/// <summary>One file type as the build read it.</summary>
internal sealed record FileTypeRead(string Extension, string Description, bool IsDefault, string? MimeType);

/// <summary>The link schemes and file types one <c>Create</c> call declares, in order, and the located problems found reading them.</summary>
internal sealed record RegistrationRead(IReadOnlyList<string> Schemes, IReadOnlyList<FileTypeRead> FileTypes, IReadOnlyList<Diagnostic> Problems)
{
    /// <summary>Whether the configuration declares <c>spar.Notifications()</c>, for which the packages register a toast's activation.</summary>
    public bool Notifications { get; init; }
}

/// <summary>
/// Reads the link schemes, the file types and the notifications <c>Program.cs</c> declares (<c>spar.DeepLinks(d =&gt; d.Scheme("sqltool"))</c>,
/// <c>spar.FileTypes(f =&gt; f.Add(".sqlrecipe", "SQL Server recipe", t =&gt; t.Default()))</c>; decision "M4b's
/// decide-first questions", item 3) without running code, for every package to list them (SPAR113): each call a
/// statement of its own directly in the <c>SparApplication.Create</c> configuration, its lambda only chains of the
/// options' methods on its parameter, and every value a constant that <see cref="RegistrationRules"/> accepts.
/// </summary>
internal static class RegistrationAnalysis
{
    private const string DeepLinkOptions = "Spar.DeepLinkOptions";
    private const string FileTypesOptions = "Spar.FileTypesOptions";
    private const string FileTypeOptions = "Spar.FileTypeOptions";

    /// <summary>The first <c>Create</c> call's declarations in the compilation's sources; null when there is none.</summary>
    public static RegistrationRead? Find(Compilation compilation, CancellationToken cancellationToken)
    {
        foreach (var tree in compilation.SyntaxTrees)
        {
            var model = compilation.GetSemanticModel(tree);
            foreach (var invocation in tree.GetRoot(cancellationToken).DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                if (PageSecurityAnalysis.IsCreate(invocation, model, cancellationToken))
                {
                    var read = Read(invocation, model, cancellationToken);
                    var misplaced = Misplaced(compilation, cancellationToken);
                    return read with { Problems = [.. misplaced, .. read.Problems] };
                }
            }
        }

        return null;
    }

    /// <summary>What one <c>Create</c> call's configuration declares; a value that breaks a rule is reported and left out.</summary>
    public static RegistrationRead Read(InvocationExpressionSyntax create, SemanticModel model, CancellationToken cancellationToken)
    {
        var reader = new Reader(model, cancellationToken);
        if (create.ArgumentList.Arguments.Count == 2
            && create.ArgumentList.Arguments[1].Expression is LambdaExpressionSyntax lambda
            && PageSecurityAnalysis.Parameter(lambda) is { } spar)
        {
            foreach (var statement in PageSecurityAnalysis.TopLevel(lambda))
            {
                foreach (var call in PageSecurityAnalysis.Chain(statement, spar))
                {
                    reader.Builder(call);
                }
            }
        }

        return new RegistrationRead(reader.Schemes, reader.FileTypes, reader.Problems) { Notifications = reader.Notifications };
    }

    /// <summary>Every <c>DeepLinks</c> or <c>FileTypes</c> call of an app that sits where the build cannot read it.</summary>
    public static IEnumerable<Diagnostic> Misplaced(Compilation compilation, CancellationToken cancellationToken)
    {
        if (!PageSecurityAnalysis.IsApp(compilation, cancellationToken))
        {
            yield break;
        }

        foreach (var tree in compilation.SyntaxTrees)
        {
            var model = compilation.GetSemanticModel(tree);
            foreach (var invocation in tree.GetRoot(cancellationToken).DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                if (MisplacedCall(invocation, model, cancellationToken) is { } problem)
                {
                    yield return problem;
                }
            }
        }
    }

    /// <summary>SPAR113 for a <c>DeepLinks</c>, <c>FileTypes</c> or <c>Notifications</c> call that is not directly in the <c>Create</c> configuration.</summary>
    public static Diagnostic? MisplacedCall(InvocationExpressionSyntax invocation, SemanticModel model, CancellationToken cancellationToken)
    {
        if (BuilderCall(invocation, model, cancellationToken) is not { } name
            || PageSecurityAnalysis.IsDirectlyInCreate(invocation, model, cancellationToken))
        {
            return null;
        }

        var access = (MemberAccessExpressionSyntax)invocation.Expression;
        return Diagnostic.Create(Descriptors.Registration, access.Name.GetLocation(),
            $"This spar.{name}(…) call is not where the build reads it: write it as a statement of its own directly in the SparApplication.Create configuration, on its builder parameter; not inside a condition, a loop, a helper method or another lambda");
    }

    /// <summary>The name of a <c>SparBuilder.DeepLinks</c>, <c>FileTypes</c> or <c>Notifications</c> call, or null.</summary>
    private static string? BuilderCall(InvocationExpressionSyntax call, SemanticModel model, CancellationToken cancellationToken) =>
        call.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "DeepLinks" or "FileTypes" or "Notifications" } access
        && OwnerOf(call, model, cancellationToken) == "Spar.SparBuilder"
            ? access.Name.Identifier.ValueText
            : null;

    private static string? OwnerOf(InvocationExpressionSyntax call, SemanticModel model, CancellationToken cancellationToken) =>
        PageSecurityAnalysis.MethodOf(call, model, cancellationToken)?.ContainingType.ToDisplayString();

    /// <summary>Collects one configuration's schemes, file types and problems.</summary>
    private sealed class Reader(SemanticModel model, CancellationToken cancellationToken)
    {
        public List<string> Schemes { get; } = [];

        public List<FileTypeRead> FileTypes { get; } = [];

        public List<Diagnostic> Problems { get; } = [];

        public bool Notifications { get; private set; }

        /// <summary>One call of the configuration's chains; only <c>DeepLinks</c>, <c>FileTypes</c> and <c>Notifications</c> are read here.</summary>
        public void Builder(InvocationExpressionSyntax call)
        {
            var name = BuilderCall(call, model, cancellationToken);
            if (name is null)
            {
                return;
            }

            if (name == "Notifications")
            {
                Notifications = true;
                return;
            }

            if (OptionCalls(call, name == "DeepLinks" ? DeepLinkOptions : FileTypesOptions) is not { } calls)
            {
                return;
            }

            foreach (var option in calls)
            {
                if (name == "DeepLinks")
                {
                    Scheme(option);
                }
                else
                {
                    FileType(option);
                }
            }
        }

        private void Scheme(InvocationExpressionSyntax call)
        {
            if (Constant(Argument(call, 0, "scheme"), "the scheme itself, such as \"sqltool\"") is not { } scheme)
            {
                return;
            }

            if (RegistrationRules.SchemeProblem(scheme) is { } problem)
            {
                Report(Argument(call, 0, "scheme")!, problem);
            }
            else if (Schemes.Contains(scheme))
            {
                Report(Argument(call, 0, "scheme")!, $"The scheme '{scheme}' is declared twice");
            }
            else
            {
                Schemes.Add(scheme);
            }
        }

        private void FileType(InvocationExpressionSyntax call)
        {
            var extensionArgument = Argument(call, 0, "extension");
            var descriptionArgument = Argument(call, 1, "description");
            var extension = Constant(extensionArgument, "the extension itself, such as \".sqlrecipe\"");
            var description = Constant(descriptionArgument, "the description itself, such as \"SQL Server recipe\"");
            var options = Options(Argument(call, 2, "configure"));
            if (extension is null || description is null || options is null)
            {
                return;
            }

            if (RegistrationRules.ExtensionProblem(extension) is { } problem)
            {
                Report(extensionArgument!, problem);
            }
            else if (FileTypes.Any(type => type.Extension == extension))
            {
                Report(extensionArgument!, $"The file type '{extension}' is declared twice");
            }
            else if (RegistrationRules.DescriptionProblem(description) is { } descriptionProblem)
            {
                Report(descriptionArgument!, descriptionProblem);
            }
            else
            {
                FileTypes.Add(new FileTypeRead(extension, description, options.Value.IsDefault, options.Value.MimeType));
            }
        }

        /// <summary>
        /// A file type's options: none, <c>null</c>, or a lambda of chains of <c>Default()</c> and
        /// <c>MimeType(…)</c> on its parameter. Null after reporting a shape or a value the build cannot read.
        /// </summary>
        private (bool IsDefault, string? MimeType)? Options(ArgumentSyntax? argument)
        {
            if (argument is null || argument.Expression.IsKind(SyntaxKind.NullLiteralExpression))
            {
                return (false, null);
            }

            if (OptionCalls(argument.Expression, FileTypeOptions) is not { } calls)
            {
                return null;
            }

            var isDefault = false;
            string? mimeType = null;
            foreach (var call in calls)
            {
                var method = ((MemberAccessExpressionSyntax)call.Expression).Name.Identifier.ValueText;
                if (method == "Default")
                {
                    isDefault = true;
                    continue;
                }

                var mimeArgument = Argument(call, 0, "mimeType");
                if (Constant(mimeArgument, "the MIME type itself, such as \"application/sql\"") is not { } value)
                {
                    return null;
                }

                if (RegistrationRules.MimeTypeProblem(value) is { } problem)
                {
                    Report(mimeArgument!, problem);
                    return null;
                }

                mimeType = value;
            }

            return (isDefault, mimeType);
        }

        /// <summary>
        /// The calls an options lambda makes: the lambda passed as <paramref name="node"/> or as the call's first
        /// argument, whose statements are chains of <paramref name="owner"/>'s methods on its parameter. Null after
        /// reporting any other shape.
        /// </summary>
        private List<InvocationExpressionSyntax>? OptionCalls(SyntaxNode node, string owner)
        {
            var expression = node is InvocationExpressionSyntax call ? call.ArgumentList.Arguments.FirstOrDefault()?.Expression : (ExpressionSyntax)node;
            if (expression is not LambdaExpressionSyntax lambda || PageSecurityAnalysis.Parameter(lambda) is not { } parameter)
            {
                Report(expression ?? node, "The build reads only a lambda here, such as d => d.Scheme(\"sqltool\") or t => t.Default(), not a method or a delegate variable");
                return null;
            }

            if (lambda.Block is { } block && block.Statements.Any(statement => statement is not ExpressionStatementSyntax))
            {
                Report(lambda, "The build reads only chains of the options' calls in this lambda: no conditions, loops or variables");
                return null;
            }

            var calls = new List<InvocationExpressionSyntax>();
            foreach (var statement in PageSecurityAnalysis.TopLevel(lambda))
            {
                var chain = PageSecurityAnalysis.Chain(statement, parameter);
                if (chain.Count == 0 || chain.Any(link => OwnerOf(link, model, cancellationToken) != owner))
                {
                    Report(statement, $"The build reads only calls of {parameter.Identifier.ValueText}'s own methods here, chained on {parameter.Identifier.ValueText}, with constants");
                    return null;
                }

                calls.AddRange(chain);
            }

            return calls;
        }

        /// <summary>A call's argument by its parameter's position or by its name; null when it is not given.</summary>
        private static ArgumentSyntax? Argument(InvocationExpressionSyntax call, int position, string name)
        {
            var arguments = call.ArgumentList.Arguments;
            var named = arguments.FirstOrDefault(argument => argument.NameColon?.Name.Identifier.ValueText == name);
            if (named is not null)
            {
                return named;
            }

            return position < arguments.Count && arguments[position].NameColon is null ? arguments[position] : null;
        }

        private string? Constant(ArgumentSyntax? argument, string example)
        {
            if (argument is null)
            {
                return null;
            }

            if (model.GetConstantValue(argument.Expression, cancellationToken) is { HasValue: true, Value: string text })
            {
                return text;
            }

            Report(argument, $"'{argument.Expression}' is not a constant: write {example}, or a const string");
            return null;
        }

        private void Report(SyntaxNode node, string message) =>
            Problems.Add(Diagnostic.Create(Descriptors.Registration, node.GetLocation(), message));
    }
}
